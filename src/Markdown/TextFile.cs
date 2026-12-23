using System.Text;

namespace Squire.Obverse;

/// <summary>
///   Reads and writes text documents, preserving their encoding and line endings.
/// </summary>
///
public static class TextFile
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    ///   Reads a document and normalizes its line endings to <c>\n</c>.
    /// </summary>
    ///
    /// <param name="path">The file path.</param>
    /// <param name="cancellationToken">The token used to cancel the read.</param>
    ///
    /// <returns>The normalized text and the format needed to write it back.</returns>
    ///
    public static async Task<(string Text, TextFormat Format)> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        var (text, encoding) = Decode(bytes);
        var lineEnding = DetectLineEnding(text);

        return (NormalizeLineEndings(text), new TextFormat(encoding, lineEnding));
    }

    /// <summary>
    ///   Writes a document, converting <c>\n</c> to the format's line ending.
    /// </summary>
    ///
    /// <param name="path">The file path.</param>
    /// <param name="text">The text, with any line endings.</param>
    /// <param name="format">The encoding and line ending to write.</param>
    /// <param name="cancellationToken">The token used to cancel the write.</param>
    ///
    /// <returns>A task that completes when the file is written.</returns>
    ///
    public static async Task WriteAsync(string path, string text, TextFormat format, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(format);

        var normalized = NormalizeLineEndings(text);

        if (format.LineEnding != "\n")
        {
            normalized = normalized.Replace("\n", format.LineEnding, StringComparison.Ordinal);
        }

        var preamble = format.Encoding.GetPreamble();
        var body = format.Encoding.GetBytes(normalized);
        var temporaryPath = path + ".obverse-saving";

        await using (var stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true))
        {
            await stream.WriteAsync(preamble, cancellationToken).ConfigureAwait(false);
            await stream.WriteAsync(body, cancellationToken).ConfigureAwait(false);
        }

        File.Move(temporaryPath, path, overwrite: true);
    }

    /// <summary>
    ///   Converts <c>\r\n</c> and lone <c>\r</c> to <c>\n</c>.
    /// </summary>
    ///
    /// <param name="text">The text.</param>
    ///
    /// <returns>The normalized text.</returns>
    ///
    public static string NormalizeLineEndings(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
    }

    private static (string Text, Encoding Encoding) Decode(byte[] bytes)
    {
        if (bytes is [0xEF, 0xBB, 0xBF, ..])
        {
            return (Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }

        if (bytes is [0xFF, 0xFE, ..])
        {
            return (Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2), Encoding.Unicode);
        }

        if (bytes is [0xFE, 0xFF, ..])
        {
            return (Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2), Encoding.BigEndianUnicode);
        }

        try
        {
            return (StrictUtf8.GetString(bytes), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        catch (DecoderFallbackException)
        {
            // Latin-1 maps every byte to one character, so legacy files round-trip without loss.
            return (Encoding.Latin1.GetString(bytes), Encoding.Latin1);
        }
    }

    private static string DetectLineEnding(string text)
    {
        var index = text.IndexOfAny(['\r', '\n']);

        if (index < 0 || text[index] == '\n')
        {
            return "\n";
        }

        return index + 1 < text.Length && text[index + 1] == '\n' ? "\r\n" : "\r";
    }
}

/// <summary>
///   The encoding and line ending of a document on disk.
/// </summary>
///
/// <param name="Encoding">The encoding, including whether it writes a byte order mark.</param>
/// <param name="LineEnding">The line ending sequence.</param>
///
public sealed record TextFormat(Encoding Encoding, string LineEnding)
{
    /// <summary>The format for new documents. UTF-8 without a byte order mark, and LF line endings.</summary>
    public static readonly TextFormat Default = new(new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), "\n");

    /// <summary>Gets a short display name for the encoding.</summary>
    public string EncodingName => Encoding switch
    {
        UTF8Encoding when Encoding.GetPreamble().Length > 0 => "UTF-8 with BOM",
        UTF8Encoding => "UTF-8",
        UnicodeEncoding when Encoding.CodePage == 1201 => "UTF-16 BE",
        UnicodeEncoding => "UTF-16 LE",
        _ => "Western (Latin-1)",
    };

    /// <summary>Gets a short display name for the line ending.</summary>
    public string LineEndingName => LineEnding switch
    {
        "\r\n" => "CRLF",
        "\r" => "CR",
        _ => "LF",
    };
}
