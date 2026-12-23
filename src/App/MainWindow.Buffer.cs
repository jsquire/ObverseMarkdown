using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;

namespace Squire.Obverse.App;

/// <summary>
///   Recovery buffer handling, which keeps unsaved text across closing the window and crashes.
/// </summary>
///
public sealed partial class MainWindow
{
    private static readonly TimeSpan BufferIdleDelay = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan BufferMaxDelay = TimeSpan.FromMilliseconds(500);
    private readonly DispatcherQueueTimer _bufferTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
    private readonly List<DocumentBuffer> _offeredBuffers = [];
    private long _bufferPendingSince;
    private DocumentBuffer? _buffer;
    private DocumentBuffer? _pendingBuffer;
    private bool _isClosed;
    private bool _isLoading;

    private void InitializeBuffer()
    {
        _bufferTimer.Interval = BufferIdleDelay;
        _bufferTimer.IsRepeating = false;
        _bufferTimer.Tick += (_, _) => StoreBuffer(inBackground: true);
    }

    /// <summary>
    ///   Writes the buffer after typing pauses, and at least once per <see cref="BufferMaxDelay" /> while typing continues.
    /// </summary>
    ///
    private void ScheduleBufferWrite()
    {
        var now = Environment.TickCount64;

        if (_bufferPendingSince == 0)
        {
            _bufferPendingSince = now;
        }
        else if (now - _bufferPendingSince >= (long)BufferMaxDelay.TotalMilliseconds)
        {
            StoreBuffer(inBackground: true);
            return;
        }

        _bufferTimer.Stop();
        _bufferTimer.Start();
    }

    /// <summary>
    ///   Writes any pending buffer change now.
    /// </summary>
    ///
    /// <param name="inBackground"><c>true</c> to write on a background thread, or <c>false</c> when the process may not get another chance.</param>
    ///
    internal void FlushPendingBuffer(bool inBackground)
    {
        if (_bufferPendingSince != 0 && !_isClosed)
        {
            StoreBuffer(inBackground);
        }
    }

    /// <summary>
    ///   Writes unsaved text to the buffer now, or removes the buffer when nothing is unsaved.
    /// </summary>
    ///
    /// <returns><c>true</c> if no unsaved text would be lost by closing the window.</returns>
    ///
    private bool FlushBuffer() => StoreBuffer(inBackground: false);

    private bool StoreBuffer(bool inBackground)
    {
        _bufferTimer.Stop();
        _bufferPendingSince = 0;

        // While a document loads, the editor still shows the outgoing text, which the caller already saved or discarded.
        if (_isLoading)
        {
            return true;
        }

        if (!IsDirty)
        {
            if (inBackground)
            {
                _ = _buffer?.DeleteInBackgroundAsync();
            }
            else
            {
                _buffer?.Delete();
            }

            return true;
        }

        if (_buffer is null)
        {
            // Text another window kept for this file must not be overwritten unseen, so that buffer is left for the next launch.
            var acquired = DocumentBuffer.TryAcquire(DocumentBuffer.DefaultFolder, _filePath);

            if (acquired?.Read() is not null)
            {
                acquired.Dispose();
                return false;
            }

            _buffer = acquired;
        }

        if (_buffer is null)
        {
            return false;
        }

        // Strings are immutable, so the background write works on a stable snapshot of the text.
        if (inBackground)
        {
            _ = _buffer.WriteInBackgroundAsync(_lastText, _savedText);
            return true;
        }

        return _buffer.Write(_lastText, _savedText);
    }

    /// <summary>
    ///   Asks, one document at a time, whether to restore text kept for saved documents. Declined text stays kept and
    ///   is restored automatically when that document is opened.
    /// </summary>
    ///
    private async Task OfferKeptBuffersAsync()
    {
        while (_offeredBuffers.Count > 0 && !_isClosed)
        {
            var buffer = _offeredBuffers[0];
            _offeredBuffers.RemoveAt(0);

            var path = buffer.DocumentPath!;
            var message = $"Unsaved changes to {Path.GetFileName(path)} were kept when its window closed.\n\n{path}\n\nDo you want to restore them? Discarding can't be undone.";
            var result = await ShowDialogAsync("Obverse Markdown", message, "Restore", "Discard", "Not now");

            if (_isClosed)
            {
                buffer.Dispose();
                break;
            }

            switch (result)
            {
                case ContentDialogResult.Primary when _filePath is null && _buffer is null && !IsDirty:
                    await LoadDocumentAsync(path, buffer);
                    break;

                case ContentDialogResult.Primary:
                    App.Current.OpenWindow(path, buffer);
                    break;

                case ContentDialogResult.Secondary:
                    if (!buffer.Delete())
                    {
                        SetStatusMessage("Couldn't remove the kept changes. They will be offered again next time.", isWarning: true);
                    }

                    buffer.Dispose();
                    break;

                default:
                    buffer.Dispose();
                    break;
            }
        }
    }

    private void ReleaseOfferedBuffers()
    {
        foreach (var buffer in _offeredBuffers)
        {
            buffer.Dispose();
        }

        _offeredBuffers.Clear();
    }

    private bool DiscardBuffer()
    {
        _bufferTimer.Stop();
        _bufferPendingSince = 0;
        return _buffer?.Delete() ?? true;
    }

    private void ReleaseBuffer()
    {
        _bufferTimer.Stop();
        _bufferPendingSince = 0;
        _buffer?.Dispose();
        _buffer = null;
    }

    /// <summary>
    ///   Returns the text kept in a buffer, asking first when the document file changed after the buffer was written.
    /// </summary>
    ///
    /// <param name="buffer">The buffer, or <c>null</c> if there is none.</param>
    /// <param name="diskText">The document file's text, or <c>null</c> for an untitled or missing file.</param>
    ///
    /// <returns>The text to restore, or <c>null</c> to keep the file's text.</returns>
    ///
    private async Task<string?> TakeRestorableTextAsync(DocumentBuffer? buffer, string? diskText)
    {
        if (buffer?.Read() is not { } content)
        {
            return null;
        }

        if (diskText is not null)
        {
            if (string.Equals(content.Text, diskText, StringComparison.Ordinal))
            {
                buffer.Delete();
                return null;
            }

            if (!string.Equals(content.BaseHash, DocumentBuffer.HashText(diskText), StringComparison.Ordinal))
            {
                var name = Path.GetFileName(buffer.DocumentPath);
                var message = $"{name} was changed by another program after your unsaved changes were kept. Which version do you want?";

                // Only an explicit choice drops the kept text. Dismissing the dialog keeps it.
                if (await ShowDialogAsync("Obverse Markdown", message, "Keep my changes", "Use the file", null) == ContentDialogResult.Secondary)
                {
                    if (!buffer.Delete())
                    {
                        SetStatusMessage("Couldn't remove the kept changes. They will be offered again next time.", isWarning: true);
                    }

                    return null;
                }
            }
        }

        return content.Text;
    }

    private async Task RestoreUntitledBufferAsync(DocumentBuffer buffer)
    {
        _buffer = buffer;
        _pendingBuffer = null;

        if (await TakeRestorableTextAsync(buffer, null) is { } text && !_isClosed)
        {
            SetEditorText(text);
            SetStatusMessage("Restored unsaved changes", isWarning: false);
        }
    }

    private async Task DiscardChangesAsync()
    {
        if (!IsDirty)
        {
            return;
        }

        var name = _filePath is null ? "Untitled" : Path.GetFileName(_filePath);

        if (await ShowDialogAsync("Obverse Markdown", $"Discard unsaved changes to {name}? This can't be undone.", "Discard", null, "Cancel") != ContentDialogResult.Primary)
        {
            return;
        }

        SetEditorText(_savedText);

        if (!DiscardBuffer())
        {
            SetStatusMessage("Couldn't remove the kept changes. They will be offered again next time.", isWarning: true);
        }

        if (_isPreview)
        {
            RenderPreview();
        }
    }
}
