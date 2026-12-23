using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Markdig;
using Markdig.Extensions.Alerts;
using Markdig.Extensions.AutoIdentifiers;
using Markdig.Extensions.EmphasisExtras;
using Markdig.Extensions.Emoji;
using Markdig.Extensions.Footnotes;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Helpers;
using Markdig.Parsers;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Renderers.Html.Inlines;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Squire.Obverse;

/// <summary>
///   Renders GitHub Flavored Markdown with Markdig and sanitizes the result for the preview.
/// </summary>
///
/// <remarks>
///   Markup that the app builds from constants (alerts, heading anchors, footnotes, task lists, and
///   code block languages) is marked with a random per-render value, so the sanitizer can tell it
///   apart from anything a document could write.
/// </remarks>
///
public sealed class MarkdownRenderer : IMarkdownRenderer
{
    private static readonly Lazy<EmojiMapping> Emoji = new(LoadEmoji);
    private readonly MarkdownPipeline _pipeline = CreatePipeline();
    private readonly PreviewSanitizer _sanitizer = new();

    /// <inheritdoc />
    public RenderResult Render(string markdown, RenderOptions options)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        ArgumentNullException.ThrowIfNull(options);

        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var document = Markdig.Markdown.Parse(markdown, _pipeline);
        MarkTrusted(document, nonce);

        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        var renderer = new HtmlRenderer(writer);
        _pipeline.Setup(renderer);
        ConfigureRenderer(renderer, nonce);
        renderer.Render(document);
        writer.Flush();

        return _sanitizer.Sanitize(writer.ToString(), nonce, options);
    }

    internal static string TrustMarker(string nonce) => $" {PreviewSanitizer.TrustAttribute}=\"{nonce}\"";

    private static MarkdownPipeline CreatePipeline()
    {
        var builder = new MarkdownPipelineBuilder();

        // Markdig accepts any [!KIND]. GitHub supports five kinds and renders anything else as a quote.
        builder.InlineParsers.Insert(0, new GitHubAlertInlineParser());

        return builder
            .UseAlertBlocks()
            .UsePipeTables(new PipeTableOptions { UseGfmRules = true })
            .UseTaskLists()
            .UseFootnotes()
            .UseAutoLinks()
            .UseAutoIdentifiers(AutoIdentifierOptions.GitHub)
            .UseEmphasisExtras(EmphasisExtraOptions.Strikethrough | EmphasisExtraOptions.Subscript)
            .UseEmojiAndSmiley(Emoji.Value)
            .Build();
    }

    private static EmojiMapping LoadEmoji()
    {
        using var stream = typeof(MarkdownRenderer).Assembly.GetManifestResourceStream("Squire.Obverse.emoji.txt")
            ?? throw new InvalidOperationException("The emoji resource is missing.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var shortcodes = new Dictionary<string, string>(StringComparer.Ordinal);

        while (reader.ReadLine() is { } line)
        {
            var tab = line.IndexOf('\t', StringComparison.Ordinal);

            if (tab > 0)
            {
                shortcodes[$":{line[..tab]}:"] = line[(tab + 1)..];
            }
        }

        return new EmojiMapping(shortcodes, new Dictionary<string, string>(StringComparer.Ordinal));
    }

    private static void MarkTrusted(MarkdownDocument document, string nonce)
    {
        foreach (var node in document.Descendants())
        {
            switch (node)
            {
                case TaskList taskList:
                    taskList.GetAttributes().AddClass("task-list-item-checkbox");
                    taskList.GetAttributes().AddProperty(PreviewSanitizer.TrustAttribute, nonce);
                    break;

                case AlertBlock or TableCell:
                case ListBlock or ListItemBlock when node.TryGetAttributes()?.Classes is { Count: > 0 }:
                    node.GetAttributes().AddProperty(PreviewSanitizer.TrustAttribute, nonce);
                    break;
            }
        }
    }

    private static void ConfigureRenderer(HtmlRenderer renderer, string nonce)
    {
        renderer.ObjectRenderers.Replace<HeadingRenderer>(new TrustedHeadingRenderer(nonce));
        renderer.ObjectRenderers.Replace<CodeBlockRenderer>(new TrustedCodeBlockRenderer(nonce));
        renderer.ObjectRenderers.Replace<HtmlFootnoteGroupRenderer>(new TrustedFootnoteGroupRenderer(nonce));
        renderer.ObjectRenderers.Replace<HtmlFootnoteLinkRenderer>(new TrustedFootnoteLinkRenderer(nonce));

        var marker = TrustMarker(nonce);

        if (renderer.ObjectRenderers.FindExact<AlertBlockRenderer>() is { } alerts)
        {
            alerts.RenderKind = (html, kind) =>
            {
                var name = kind.ToString();
                var title = name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name[1..].ToLowerInvariant();

                html.Write("<p class=\"markdown-alert-title\"").Write(marker).Write('>');
                html.WriteEscape(title);
                html.WriteLine("</p>");
            };
        }

        if (renderer.ObjectRenderers.FindExact<EmphasisInlineRenderer>() is { } emphasis)
        {
            // GitHub strikes through text in single or double tildes.
            emphasis.GetTag = inline => inline.DelimiterChar == '~' ? "del" : EmphasisInlineRenderer.GetDefaultTag(inline);
        }
    }

    private static string GetPlainText(ContainerInline? container)
    {
        var text = new StringBuilder();

        if (container is not null)
        {
            foreach (var inline in container.Descendants<Inline>())
            {
                switch (inline)
                {
                    case LiteralInline literal:
                        text.Append(literal.Content.AsSpan());
                        break;

                    case CodeInline code:
                        text.Append(code.Content);
                        break;

                    case LineBreakInline:
                        text.Append(' ');
                        break;
                }
            }
        }

        return text.ToString();
    }

    private static string GetFootnoteLabel(Footnote footnote)
    {
        var label = (footnote.Label ?? footnote.Order.ToString(CultureInfo.InvariantCulture)).TrimStart('^');
        var builder = new StringBuilder(label.Length);

        foreach (var character in label)
        {
            builder.Append(char.IsWhiteSpace(character) ? '-' : character);
        }

        return builder.ToString();
    }

    private static string GetReferenceSuffix(FootnoteLink link)
    {
        var position = 0;

        foreach (var candidate in link.Footnote.Links)
        {
            if (!candidate.IsBackLink)
            {
                position++;

                if (candidate.Index == link.Index)
                {
                    break;
                }
            }
        }

        return position > 1 ? "-" + position.ToString(CultureInfo.InvariantCulture) : string.Empty;
    }

    private sealed class GitHubAlertInlineParser : AlertInlineParser
    {
        private static readonly string[] Kinds = ["NOTE", "TIP", "IMPORTANT", "WARNING", "CAUTION"];

        public override bool Match(InlineProcessor processor, ref StringSlice slice)
        {
            var text = slice.Text.AsSpan(slice.Start, slice.Length);
            var end = text.IndexOf(']');

            if (end < 3 || text[1] != '!')
            {
                return false;
            }

            var kind = text[2..end];

            foreach (var candidate in Kinds)
            {
                if (kind.Equals(candidate, StringComparison.OrdinalIgnoreCase))
                {
                    return base.Match(processor, ref slice);
                }
            }

            return false;
        }
    }

    private sealed class TrustedHeadingRenderer(string nonce) : HtmlObjectRenderer<HeadingBlock>
    {
        private readonly string _marker = TrustMarker(nonce);

        protected override void Write(HtmlRenderer renderer, HeadingBlock obj)
        {
            var level = Math.Clamp(obj.Level, 1, 6).ToString(CultureInfo.InvariantCulture);
            var id = obj.TryGetAttributes()?.Id;

            renderer.EnsureLine();
            renderer.Write("<div class=\"markdown-heading\"").Write(_marker).Write('>');
            renderer.Write("<h").Write(level).Write(" class=\"heading-element\"").Write(_marker).Write('>');
            renderer.WriteLeafInline(obj);
            renderer.Write("</h").Write(level).Write('>');

            if (!string.IsNullOrEmpty(id))
            {
                renderer.Write("<a id=\"user-content-").WriteEscape(id).Write("\" class=\"anchor\" aria-label=\"Permalink: ");
                renderer.WriteEscape(GetPlainText(obj.Inline)).Write("\" href=\"#").WriteEscape(id).Write('"').Write(_marker).Write('>');
                renderer.Write("<span aria-hidden=\"true\" class=\"octicon octicon-link\"").Write(_marker).Write("></span></a>");
            }

            renderer.WriteLine("</div>");
        }
    }

    private sealed class TrustedCodeBlockRenderer(string nonce) : HtmlObjectRenderer<CodeBlock>
    {
        private readonly string _marker = TrustMarker(nonce);

        protected override void Write(HtmlRenderer renderer, CodeBlock obj)
        {
            renderer.EnsureLine();
            renderer.Write("<pre");

            if (obj is FencedCodeBlock { Info: { Length: > 0 } language })
            {
                renderer.Write(" lang=\"").WriteEscape(language).Write('"').Write(_marker);
            }

            renderer.Write("><code>");
            renderer.WriteLeafRawLines(obj, true, true);
            renderer.WriteLine("</code></pre>");
        }
    }

    private sealed class TrustedFootnoteGroupRenderer(string nonce) : HtmlObjectRenderer<FootnoteGroup>
    {
        private readonly string _marker = TrustMarker(nonce);

        protected override void Write(HtmlRenderer renderer, FootnoteGroup obj)
        {
            renderer.EnsureLine();
            renderer.Write("<section class=\"footnotes\" data-footnotes").Write(_marker).Write('>');
            renderer.Write("<h2 id=\"obv-footnote-label\" class=\"sr-only\"").Write(_marker).WriteLine(">Footnotes</h2>");
            renderer.WriteLine("<ol>");

            foreach (var child in obj)
            {
                if (child is Footnote footnote)
                {
                    renderer.Write("<li id=\"user-content-fn-").WriteEscape(GetFootnoteLabel(footnote)).Write('"').Write(_marker).WriteLine(">");
                    renderer.WriteChildren(footnote);
                    renderer.WriteLine("</li>");
                }
            }

            renderer.WriteLine("</ol>");
            renderer.WriteLine("</section>");
        }
    }

    private sealed class TrustedFootnoteLinkRenderer(string nonce) : HtmlObjectRenderer<FootnoteLink>
    {
        private readonly string _marker = TrustMarker(nonce);

        protected override void Write(HtmlRenderer renderer, FootnoteLink obj)
        {
            var label = GetFootnoteLabel(obj.Footnote);
            var suffix = GetReferenceSuffix(obj);
            var order = obj.Footnote.Order.ToString(CultureInfo.InvariantCulture);

            if (obj.IsBackLink)
            {
                renderer.Write("<a href=\"#fnref-").WriteEscape(label + suffix).Write("\" class=\"data-footnote-backref\" data-footnote-backref aria-label=\"Back to reference ");
                renderer.WriteEscape(order + suffix).Write('"').Write(_marker).Write(">\u21A9</a>");
                return;
            }

            renderer.Write("<sup").Write(_marker).Write("><a href=\"#fn-").WriteEscape(label).Write("\" id=\"user-content-fnref-").WriteEscape(label + suffix);
            renderer.Write("\" data-footnote-ref aria-describedby=\"obv-footnote-label\"").Write(_marker).Write('>').Write(order).Write("</a></sup>");
        }
    }
}
