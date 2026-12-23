using System.Text.RegularExpressions;

namespace Squire.Obverse;

/// <summary>
///   Computes word count and reading time for Markdown source.
/// </summary>
///
public static partial class DocumentStatistics
{
    /// <summary>
    ///   The reading rate, from Medium's published average adult reading speed.
    /// </summary>
    ///
    /// <seealso href="https://help.medium.com/hc/en-us/articles/214991667-Read-time" />
    ///
    public const int WordsPerMinute = 265;

    /// <summary>
    ///   Counts the words a reader would see, ignoring Markdown syntax, link destinations, and HTML tags.
    /// </summary>
    ///
    /// <param name="markdown">The Markdown source.</param>
    ///
    /// <returns>The number of words.</returns>
    ///
    public static int CountWords(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);

        var visible = LinkDestinationPattern().Replace(markdown, "]");
        visible = HtmlTagPattern().Replace(visible, " ");

        return WordPattern().Count(visible);
    }

    /// <summary>
    ///   Estimates reading time in whole minutes, rounding up, with a minimum of one minute for non-empty text.
    /// </summary>
    ///
    /// <param name="wordCount">The number of words.</param>
    ///
    /// <returns>The estimated minutes.</returns>
    ///
    public static int GetReadingMinutes(int wordCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(wordCount);
        return (wordCount + WordsPerMinute - 1) / WordsPerMinute;
    }

    [GeneratedRegex(@"\]\([^)]*\)")]
    private static partial Regex LinkDestinationPattern();

    [GeneratedRegex(@"<[^<>]+>")]
    private static partial Regex HtmlTagPattern();

    [GeneratedRegex(@"[\p{L}\p{N}][\p{L}\p{N}'’_-]*")]
    private static partial Regex WordPattern();
}
