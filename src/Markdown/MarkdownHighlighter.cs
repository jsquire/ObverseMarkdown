using System.Text.RegularExpressions;

namespace Squire.Obverse;

/// <summary>
///   Produces syntax highlighting spans for Markdown source, line by line, so the
///   editor can color text without a full parse.
/// </summary>
///
public static partial class MarkdownHighlighter
{
    /// <summary>
    ///   Tokenizes Markdown source into highlight spans.
    /// </summary>
    ///
    /// <param name="text">The source, with <c>\r</c>, <c>\n</c>, or <c>\r\n</c> line endings.</param>
    ///
    /// <returns>Spans in document order. Later spans take precedence where they overlap.</returns>
    ///
    public static IReadOnlyList<MarkdownToken> Tokenize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var tokens = new List<MarkdownToken>();
        var fence = default(string);
        var position = 0;

        while (position <= text.Length)
        {
            var end = text.IndexOfAny(['\r', '\n'], position);
            var lineEnd = end < 0 ? text.Length : end;
            var line = text.AsSpan(position, lineEnd - position);

            if (fence is not null)
            {
                var match = FencePattern().Match(line.ToString());

                if (match.Success && match.Groups[2].Value.StartsWith(fence, StringComparison.Ordinal) && string.IsNullOrWhiteSpace(match.Groups[3].Value))
                {
                    tokens.Add(new(position, line.Length, MarkdownTokenKind.CodeFence));
                    fence = null;
                }
                else if (line.Length > 0)
                {
                    tokens.Add(new(position, line.Length, MarkdownTokenKind.Code));
                }
            }
            else
            {
                fence = TokenizeLine(line.ToString(), position, tokens);
            }

            if (end < 0)
            {
                break;
            }

            position = end + (text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? 2 : 1);
        }

        return tokens;
    }

    private static string? TokenizeLine(string line, int offset, List<MarkdownToken> tokens)
    {
        var fence = FencePattern().Match(line);

        if (fence.Success && !(fence.Groups[2].Value[0] == '`' && fence.Groups[3].Value.Contains('`', StringComparison.Ordinal)))
        {
            tokens.Add(new(offset, line.Length, MarkdownTokenKind.CodeFence));
            return fence.Groups[2].Value;
        }

        if (HeadingPattern().IsMatch(line))
        {
            tokens.Add(new(offset, line.Length, MarkdownTokenKind.Heading));
            return null;
        }

        if (RulePattern().IsMatch(line))
        {
            tokens.Add(new(offset, line.Length, MarkdownTokenKind.Rule));
            return null;
        }

        var start = 0;
        var quote = QuotePattern().Match(line);

        if (quote.Success)
        {
            tokens.Add(new(offset, line.Length, MarkdownTokenKind.Quote));
            start = quote.Length;
        }

        var list = ListPattern().Match(line, start);

        if (list.Success)
        {
            tokens.Add(new(offset + list.Groups[1].Index, list.Groups[1].Length, MarkdownTokenKind.ListMarker));

            if (list.Groups[2].Success)
            {
                tokens.Add(new(offset + list.Groups[2].Index, list.Groups[2].Length, MarkdownTokenKind.ListMarker));
            }
        }

        TokenizeInline(line, offset, tokens);
        return null;
    }

    private static void TokenizeInline(string line, int offset, List<MarkdownToken> tokens)
    {
        var masked = new bool[line.Length];

        foreach (Match match in CodeSpanPattern().Matches(line))
        {
            Array.Fill(masked, true, match.Index, match.Length);
        }

        void AddUnmasked(Match match, int index, int length, MarkdownTokenKind kind)
        {
            if (!masked[match.Index] && length > 0)
            {
                tokens.Add(new(offset + index, length, kind));
            }
        }

        foreach (Match match in HtmlPattern().Matches(line))
        {
            AddUnmasked(match, match.Index, match.Length, MarkdownTokenKind.Html);
        }

        foreach (Match match in StrongPattern().Matches(line))
        {
            AddUnmasked(match, match.Index, match.Length, MarkdownTokenKind.Strong);
        }

        foreach (Match match in EmphasisPattern().Matches(line))
        {
            AddUnmasked(match, match.Index, match.Length, MarkdownTokenKind.Emphasis);
        }

        foreach (Match match in StrikePattern().Matches(line))
        {
            AddUnmasked(match, match.Index, match.Length, MarkdownTokenKind.Strikethrough);
        }

        foreach (Match match in LinkPattern().Matches(line))
        {
            AddUnmasked(match, match.Groups["text"].Index, match.Groups["text"].Length, MarkdownTokenKind.LinkText);
            AddUnmasked(match, match.Groups["url"].Index, match.Groups["url"].Length, MarkdownTokenKind.LinkUrl);
        }

        foreach (Match match in BareUrlPattern().Matches(line))
        {
            AddUnmasked(match, match.Index, match.Length, MarkdownTokenKind.LinkUrl);
        }

        foreach (Match match in CodeSpanPattern().Matches(line))
        {
            tokens.Add(new(offset + match.Index, match.Length, MarkdownTokenKind.Code));
        }
    }

    [GeneratedRegex(@"^( {0,3})(`{3,}|~{3,})(.*)$")]
    private static partial Regex FencePattern();

    [GeneratedRegex(@"^ {0,3}#{1,6}(\s|$)")]
    private static partial Regex HeadingPattern();

    [GeneratedRegex(@"^ {0,3}([-*_])( *\1){2,} *$")]
    private static partial Regex RulePattern();

    [GeneratedRegex(@"^( {0,3}> ?)+")]
    private static partial Regex QuotePattern();

    [GeneratedRegex(@"\G\s*([-+*]|\d{1,9}[.)])(?=\s)(?:\s+(\[[ xX]\]))?")]
    private static partial Regex ListPattern();

    [GeneratedRegex(@"(`+)(?!`).*?(?<!`)\1(?!`)")]
    private static partial Regex CodeSpanPattern();

    [GeneratedRegex(@"<!--.*?-->|</?[A-Za-z][A-Za-z0-9-]*(?:\s[^<>]*)?/?>")]
    private static partial Regex HtmlPattern();

    [GeneratedRegex(@"(\*\*|__)(?=\S)(.+?)(?<=\S)\1")]
    private static partial Regex StrongPattern();

    [GeneratedRegex(@"(?<![*\w])\*(?=[^\s*])(.+?)(?<=[^\s*])\*(?!\*)|(?<![_\w])_(?=[^\s_])(.+?)(?<=[^\s_])_(?![_\w])")]
    private static partial Regex EmphasisPattern();

    [GeneratedRegex(@"~~(?=\S)(.+?)(?<=\S)~~")]
    private static partial Regex StrikePattern();

    [GeneratedRegex(@"!?(?<text>\[[^\]]*\])(?<url>\([^)\s]*(?:\s+""[^""]*"")?\)|\[[^\]]*\])?")]
    private static partial Regex LinkPattern();

    [GeneratedRegex(@"<?(?:https?://|mailto:|www\.)[^\s<>()]+>?")]
    private static partial Regex BareUrlPattern();
}

/// <summary>The kind of highlight span.</summary>
public enum MarkdownTokenKind
{
    /// <summary>An ATX heading line.</summary>
    Heading,

    /// <summary>Strong emphasis.</summary>
    Strong,

    /// <summary>Emphasis.</summary>
    Emphasis,

    /// <summary>Strikethrough.</summary>
    Strikethrough,

    /// <summary>Inline code or fenced code content.</summary>
    Code,

    /// <summary>A code fence line.</summary>
    CodeFence,

    /// <summary>Link or image text in brackets.</summary>
    LinkText,

    /// <summary>A link destination or bare URL.</summary>
    LinkUrl,

    /// <summary>A list marker or task box.</summary>
    ListMarker,

    /// <summary>A block quote line.</summary>
    Quote,

    /// <summary>A thematic break.</summary>
    Rule,

    /// <summary>Raw HTML or a comment.</summary>
    Html,
}

/// <summary>
///   A highlight span.
/// </summary>
///
/// <param name="Start">The start offset in UTF-16 code units.</param>
/// <param name="Length">The length in UTF-16 code units.</param>
/// <param name="Kind">The kind of span.</param>
///
public readonly record struct MarkdownToken(int Start, int Length, MarkdownTokenKind Kind);
