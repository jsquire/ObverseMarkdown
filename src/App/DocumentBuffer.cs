using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Squire.Obverse.App;

/// <summary>
///   Unsaved document text kept on disk so it survives closing a window and crashes. The document file is
///   only ever written by an explicit save.
/// </summary>
///
/// <remarks>
///   Each buffer is owned by one window through an exclusive lock file, so other windows and processes never
///   restore or overwrite it. The operating system releases the lock when the process ends, including after a crash.
/// </remarks>
///
internal sealed partial class DocumentBuffer : IDisposable
{
    private const int CurrentVersion = 1;
    private readonly FileStream _lock;
    private readonly string _dataPath;
    private readonly Lock _gate = new();
    private long _issuedSequence;
    private long _appliedSequence;
    private bool _isDisposed;

    /// <summary>Gets the default folder for buffers.</summary>
    public static string DefaultFolder { get; } = Path.Combine(AppSettings.DataDirectory, "buffers");

    /// <summary>Gets the full path of the document, or <c>null</c> for an untitled document.</summary>
    public string? DocumentPath { get; private set; }

    private DocumentBuffer(FileStream lockStream, string dataPath, string? documentPath)
    {
        _lock = lockStream;
        _dataPath = dataPath;
        DocumentPath = documentPath;
    }

    /// <summary>
    ///   Reads the stored content.
    /// </summary>
    ///
    /// <returns>The content, or <c>null</c> if nothing valid is stored.</returns>
    ///
    public BufferContent? Read()
    {
        var content = ReadContent();
        return content is not null && string.Equals(content.Path, DocumentPath, StringComparison.OrdinalIgnoreCase) ? content : null;
    }

    /// <summary>
    ///   Stores unsaved text, replacing any earlier content atomically.
    /// </summary>
    ///
    /// <param name="text">The unsaved text.</param>
    /// <param name="savedText">The text last read from or written to the document file.</param>
    ///
    /// <returns><c>true</c> if the text was stored.</returns>
    ///
    public bool Write(string text, string savedText) => Write(text, savedText, ReserveSequence());

    /// <summary>
    ///   Stores unsaved text on a background thread. A later write or delete always wins, even if it finishes first.
    /// </summary>
    ///
    /// <param name="text">The unsaved text.</param>
    /// <param name="savedText">The text last read from or written to the document file.</param>
    ///
    /// <returns><c>true</c> if the text was stored or superseded by a later operation.</returns>
    ///
    public Task<bool> WriteInBackgroundAsync(string text, string savedText)
    {
        var sequence = ReserveSequence();
        return Task.Run(() => Write(text, savedText, sequence));
    }

    /// <summary>
    ///   Removes the stored content while keeping ownership of the buffer.
    /// </summary>
    ///
    /// <returns><c>true</c> if no stored content remains.</returns>
    ///
    public bool Delete() => Delete(ReserveSequence());

    /// <summary>
    ///   Removes the stored content on a background thread. A later write or delete always wins, even if it finishes first.
    /// </summary>
    ///
    /// <returns><c>true</c> if no stored content remains or the removal was superseded by a later operation.</returns>
    ///
    public Task<bool> DeleteInBackgroundAsync()
    {
        var sequence = ReserveSequence();
        return Task.Run(() => Delete(sequence));
    }

    /// <summary>
    ///   Releases ownership. Stored content stays on disk for the next launch, and pending background writes are dropped.
    /// </summary>
    ///
    public void Dispose()
    {
        lock (_gate)
        {
            _isDisposed = true;
            _lock.Dispose();
        }
    }

    private bool Write(string text, string savedText, long sequence)
    {
        lock (_gate)
        {
            if (_isDisposed)
            {
                return false;
            }

            if (!TryApply(sequence))
            {
                return true;
            }

            var content = new BufferContent
            {
                Version = CurrentVersion,
                Path = DocumentPath,
                Text = text,
                BaseHash = DocumentPath is null ? null : HashText(savedText),
            };

            var temporary = _dataPath + ".tmp";

            try
            {
                // Flushing to disk before the rename keeps the kept text through a system crash or power loss, not only an app crash.
                using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(stream, content, BufferJsonContext.Default.BufferContent);
                    stream.Flush(flushToDisk: true);
                }

                File.Move(temporary, _dataPath, overwrite: true);
                return true;
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    private bool Delete(long sequence)
    {
        lock (_gate)
        {
            if (!TryApply(sequence))
            {
                return true;
            }

            try
            {
                File.Delete(_dataPath);
                return true;
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    private bool TryApply(long sequence)
    {
        // Operations are numbered on the UI thread, so a lower number means a newer state is already stored.
        if (sequence <= _appliedSequence)
        {
            return false;
        }

        _appliedSequence = sequence;
        return true;
    }

    /// <summary>
    ///   Takes ownership of the buffer for a document.
    /// </summary>
    ///
    /// <param name="folder">The buffer folder.</param>
    /// <param name="documentPath">The document's full path, or <c>null</c> for a new untitled buffer.</param>
    ///
    /// <returns>The buffer, or <c>null</c> if another window owns it or the folder can't be used.</returns>
    ///
    public static DocumentBuffer? TryAcquire(string folder, string? documentPath)
    {
        var id = documentPath is null ? "u-" + Guid.NewGuid().ToString("N") : CreateFileId(documentPath);
        return TryOpen(folder, id, documentPath);
    }

    /// <summary>
    ///   Takes ownership of every stored buffer that no running window owns, oldest first.
    /// </summary>
    ///
    /// <param name="folder">The buffer folder.</param>
    ///
    /// <returns>The buffers. Unreadable buffers are left on disk and not returned.</returns>
    ///
    public static List<DocumentBuffer> AcquireOrphans(string folder)
    {
        var buffers = new List<DocumentBuffer>();
        FileInfo[] files;

        try
        {
            var directory = new DirectoryInfo(folder);
            files = directory.Exists ? directory.GetFiles("*.json") : [];
        }
        catch (IOException)
        {
            return buffers;
        }
        catch (UnauthorizedAccessException)
        {
            return buffers;
        }

        foreach (var file in files.OrderBy(file => file.LastWriteTimeUtc))
        {
            var id = Path.GetFileNameWithoutExtension(file.Name);

            if (!IdPattern().IsMatch(id) || TryOpen(folder, id, null) is not { } buffer)
            {
                continue;
            }

            var content = buffer.ReadContent();
            var path = content?.Path;
            var isUntitled = id.StartsWith("u-", StringComparison.Ordinal);

            var isValid = content is not null && (isUntitled
                ? path is null
                : path is not null && Path.IsPathFullyQualified(path) && string.Equals(id, CreateFileId(path), StringComparison.Ordinal));

            if (isValid)
            {
                buffer.DocumentPath = path;
                buffers.Add(buffer);
            }
            else
            {
                buffer.Dispose();
            }
        }

        return buffers;
    }

    /// <summary>
    ///   Computes the hash used to detect whether a document file changed after its buffer was written.
    /// </summary>
    ///
    /// <param name="text">The text.</param>
    ///
    /// <returns>The lowercase hexadecimal SHA-256 hash of the UTF-8 text.</returns>
    ///
    public static string HashText(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private long ReserveSequence() => Interlocked.Increment(ref _issuedSequence);

    private BufferContent? ReadContent()
    {
        try
        {
            if (!File.Exists(_dataPath))
            {
                return null;
            }

            var content = JsonSerializer.Deserialize(File.ReadAllText(_dataPath), BufferJsonContext.Default.BufferContent);
            return content is { Version: CurrentVersion, Text: not null } ? content : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string CreateFileId(string documentPath) =>
        "f-" + HashText(Path.GetFullPath(documentPath).ToUpperInvariant())[..32];

    private static DocumentBuffer? TryOpen(string folder, string id, string? documentPath)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var lockStream = new FileStream(Path.Combine(folder, id + ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            return new DocumentBuffer(lockStream, Path.Combine(folder, id + ".json"), documentPath);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    [GeneratedRegex("^[fu]-[0-9a-f]{32}$")]
    private static partial Regex IdPattern();
}

/// <summary>
///   The stored form of a <see cref="DocumentBuffer" />.
/// </summary>
///
internal sealed class BufferContent
{
    /// <summary>Gets or sets the format version.</summary>
    public int Version { get; set; }

    /// <summary>Gets or sets the document's full path, or <c>null</c> for an untitled document.</summary>
    public string? Path { get; set; }

    /// <summary>Gets or sets the unsaved text.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>Gets or sets the hash of the document file's text when the buffer was written.</summary>
    public string? BaseHash { get; set; }
}

[JsonSerializable(typeof(BufferContent))]
internal sealed partial class BufferJsonContext : JsonSerializerContext;
