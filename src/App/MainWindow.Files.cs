using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace Squire.Obverse.App;

/// <summary>
///   Document file handling.
/// </summary>
///
public sealed partial class MainWindow
{
    private static readonly string[] MarkdownExtensions = [".md", ".markdown", ".mdown", ".mkd", ".txt"];
    private string? _filePath;
    private string _savedText = string.Empty;
    private TextFormat _format = TextFormat.Default;
    private FileSystemWatcher? _watcher;
    private bool _isExternalChangePending;

    private async Task LoadDocumentAsync(string path, DocumentBuffer? buffer = null)
    {
        string? text = null;
        var format = TextFormat.Default;

        try
        {
            (text, format) = await TextFile.ReadAsync(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException && buffer is not null)
        {
            // A kept buffer outlives a deleted file, so its text is restored and saving recreates the file.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            buffer?.Dispose();
            await ShowDialogAsync("Can't open file", $"{path}\n\n{ex.Message}", "OK", null, null);
            return;
        }

        if (_isClosed)
        {
            return;
        }

        // Unsaved text in the outgoing document was already saved or discarded by the caller.
        if (!IsDirty)
        {
            _buffer?.Delete();
        }

        // The window takes ownership before any prompt, so closing during the prompt releases the buffer.
        ReleaseBuffer();
        _isLoading = true;
        _buffer = buffer ?? DocumentBuffer.TryAcquire(DocumentBuffer.DefaultFolder, path);

        if (ReferenceEquals(buffer, _pendingBuffer))
        {
            _pendingBuffer = null;
        }

        var restored = await TakeRestorableTextAsync(_buffer, text);
        _isLoading = false;

        if (_isClosed)
        {
            return;
        }

        _filePath = path;
        _format = format;
        _savedText = text ?? string.Empty;
        SetEditorText(restored ?? _savedText);

        if (restored is not null)
        {
            SetStatusMessage("Restored unsaved changes", isWarning: false);
        }

        ImageInfoBar.IsOpen = false;
        _dismissedHosts.Clear();
        StartWatching();

        _settings.AddRecentFile(path);
        _settings.Save();
        RebuildRecentFilesMenu();
        JumpList.Update(_settings.RecentFiles);
        UpdateTitle();
        UpdateStatus();

        if (_isPreview)
        {
            ReloadPreview();
        }
    }

    private async Task OpenWithPickerAsync()
    {
        if (!await ConfirmDiscardAsync())
        {
            return;
        }

        var picker = new FileOpenPicker(AppWindow.Id);

        foreach (var extension in MarkdownExtensions)
        {
            picker.FileTypeFilter.Add(extension);
        }

        var result = await picker.PickSingleFileAsync();

        if (result is not null)
        {
            await LoadDocumentAsync(result.Path);
        }
    }

    private async Task OpenPathAsync(string path)
    {
        if (await ConfirmDiscardAsync())
        {
            await LoadDocumentAsync(path);
        }
    }

    private async Task<bool> SaveAsync()
    {
        if (_filePath is null)
        {
            return await SaveAsAsync();
        }

        return await WriteDocumentAsync(_filePath);
    }

    private async Task<bool> SaveAsAsync()
    {
        var picker = new FileSavePicker(AppWindow.Id)
        {
            SuggestedFileName = _filePath is null ? "Untitled" : Path.GetFileNameWithoutExtension(_filePath),
            DefaultFileExtension = ".md",
        };

        picker.FileTypeChoices.Add("Markdown", [".md", ".markdown"]);
        picker.FileTypeChoices.Add("Text", [".txt"]);

        var result = await picker.PickSaveFileAsync();

        if (result is null)
        {
            return false;
        }

        if (!await WriteDocumentAsync(result.Path))
        {
            return false;
        }

        if (!string.Equals(_filePath, result.Path, StringComparison.OrdinalIgnoreCase))
        {
            // The buffer is keyed by path, so text typed during the save moves to a buffer for the new path.
            _buffer?.Delete();
            ReleaseBuffer();
            _filePath = result.Path;
            FlushBuffer();
            _dismissedHosts.Clear();
            StartWatching();
            _settings.AddRecentFile(result.Path);
            _settings.Save();
            RebuildRecentFilesMenu();
            JumpList.Update(_settings.RecentFiles);
            ReloadPreview();
        }

        UpdateTitle();
        return true;
    }

    private async Task<bool> WriteDocumentAsync(string path)
    {
        var text = _lastText;

        try
        {
            await TextFile.WriteAsync(path, text, _format);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await ShowDialogAsync("Can't save file", $"{path}\n\n{ex.Message}", "OK", null, null);
            return false;
        }

        _savedText = text;
        UpdateTitle();
        FlushBuffer();
        return true;
    }

    private async Task<bool> ConfirmDiscardAsync()
    {
        if (!IsDirty)
        {
            return true;
        }

        var name = _filePath is null ? "Untitled" : Path.GetFileName(_filePath);
        var result = await ShowDialogAsync("Obverse Markdown", $"Do you want to save changes to {name}?", "Save", "Don't save", "Cancel");

        return result switch
        {
            ContentDialogResult.Primary => await SaveAsync(),
            ContentDialogResult.Secondary => DiscardAndContinue(),
            _ => false,
        };

        bool DiscardAndContinue()
        {
            _ = DiscardBuffer();
            return true;
        }
    }

    private void StartWatching()
    {
        StopWatching();

        if (_filePath is null || Path.GetDirectoryName(_filePath) is not { } folder)
        {
            return;
        }

        try
        {
            _watcher = new FileSystemWatcher(folder, Path.GetFileName(_filePath))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
            };

            _watcher.Changed += OnWatchedFileChanged;
            _watcher.Created += OnWatchedFileChanged;
            _watcher.Renamed += OnWatchedFileChanged;
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            _watcher?.Dispose();
            _watcher = null;
        }
    }

    /// <summary>
    ///   Stops watching the open file for external changes.
    /// </summary>
    ///
    public void Dispose() => StopWatching();

    private void StopWatching()
    {
        _watcher?.Dispose();
        _watcher = null;
    }

    private void OnWatchedFileChanged(object sender, FileSystemEventArgs args) =>
        DispatcherQueue.TryEnqueue(() => _ = OnExternalChangeAsync());

    private async Task OnExternalChangeAsync()
    {
        if (_isExternalChangePending || _filePath is not { } path)
        {
            return;
        }

        _isExternalChangePending = true;

        try
        {
            // Writers often raise several events, so wait for them to settle.
            await Task.Delay(300);

            string text;
            TextFormat format;

            try
            {
                (text, format) = await TextFile.ReadAsync(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return;
            }

            if (string.Equals(text, _savedText, StringComparison.Ordinal) || !string.Equals(path, _filePath, StringComparison.Ordinal))
            {
                return;
            }

            var message = IsDirty
                ? $"{Path.GetFileName(path)} was changed by another program. Reload it and lose your changes?"
                : $"{Path.GetFileName(path)} was changed by another program. Reload it?";

            if (await ShowDialogAsync("Obverse Markdown", message, "Reload", null, "Keep mine") == ContentDialogResult.Primary)
            {
                _format = format;
                _savedText = text;
                SetEditorText(text);

                if (_isPreview)
                {
                    RenderPreview();
                }
            }
            else
            {
                // Keeping the current text means it no longer matches the file.
                _savedText = text;
                UpdateTitle();
                ScheduleBufferWrite();
            }
        }
        finally
        {
            _isExternalChangePending = false;
        }
    }

    private void RebuildRecentFilesMenu()
    {
        RecentFilesMenu.Items.Clear();

        foreach (var path in _settings.RecentFiles)
        {
            var item = new MenuFlyoutItem { Text = path, Tag = path };
            item.Click += OnRecentFileClicked;
            RecentFilesMenu.Items.Add(item);
        }

        if (RecentFilesMenu.Items.Count == 0)
        {
            RecentFilesMenu.Items.Add(new MenuFlyoutItem { Text = "No recent files", IsEnabled = false });
        }
    }

    private void OnRecentFileClicked(object sender, RoutedEventArgs args)
    {
        if (sender is MenuFlyoutItem { Tag: string path })
        {
            _ = OpenPathAsync(path);
        }
    }

    private void OnRootDragOver(object sender, DragEventArgs args)
    {
        args.AcceptedOperation = args.DataView.Contains(StandardDataFormats.StorageItems)
            ? DataPackageOperation.Copy
            : DataPackageOperation.None;
    }

    private async void OnRootDrop(object sender, DragEventArgs args)
    {
        if (!args.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        var deferral = args.GetDeferral();
        IReadOnlyList<IStorageItem> items;

        try
        {
            items = await args.DataView.GetStorageItemsAsync();
        }
        finally
        {
            deferral.Complete();
        }

        // Only the first file is used, and only to open it. Nothing is ever inserted into the document.
        if (items is [StorageFile file, ..] && MarkdownExtensions.Contains(Path.GetExtension(file.Path), StringComparer.OrdinalIgnoreCase))
        {
            await OpenPathAsync(file.Path);
        }
    }
}
