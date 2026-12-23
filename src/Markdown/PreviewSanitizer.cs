using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using Ganss.Xss;

namespace Squire.Obverse;

/// <summary>
///   Rebuilds rendered HTML from the preview allowlists. Disallowed markup is turned into literal text,
///   resource and link URLs are checked by <see cref="UrlPolicy"/>, and HtmlSanitizer runs last as a backstop.
/// </summary>
///
internal sealed partial class PreviewSanitizer
{
    /// <summary>The attribute that marks app-built markup. It is never present in the output.</summary>
    public const string TrustAttribute = "data-obv-trust";

    private const string DocumentPrefix = "https://" + UrlPolicy.DocumentHost + "/";

    private static readonly FrozenSet<string> DocumentElements = FrozenSet.Create(StringComparer.Ordinal,
    [
        "h1", "h2", "h3", "h4", "h5", "h6", "h7", "h8", "p", "br", "hr", "div", "span",
        "b", "i", "strong", "em", "s", "strike", "tt", "small", "mark", "sub", "sup", "u", "ins", "del",
        "code", "pre", "kbd", "samp", "var", "blockquote", "q", "ol", "ul", "li", "dl", "dt", "dd",
        "table", "thead", "tbody", "tfoot", "tr", "td", "th", "caption", "a", "img", "details", "summary",
        "figure", "figcaption", "ruby", "rt", "rp", "abbr", "cite", "dfn", "time", "wbr", "bdo",
        "picture", "source", "video", "audio",
    ]);

    private static readonly FrozenSet<string> TrustedOnlyElements = FrozenSet.Create(StringComparer.Ordinal, ["section", "input"]);

    private static readonly FrozenSet<string> EncodedSubtrees = FrozenSet.Create(StringComparer.Ordinal,
    [
        "script", "style", "textarea", "title", "xmp", "noscript", "noembed", "noframes", "iframe", "plaintext", "template", "svg", "math",
    ]);

    private static readonly FrozenSet<string> VoidElements = FrozenSet.Create(StringComparer.Ordinal,
    [
        "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr",
    ]);

    private static readonly FrozenSet<string> TrustedClasses = FrozenSet.Create(StringComparer.Ordinal,
    [
        "markdown-alert", "markdown-alert-note", "markdown-alert-tip", "markdown-alert-important", "markdown-alert-warning",
        "markdown-alert-caution", "markdown-alert-title", "contains-task-list", "task-list-item", "task-list-item-checkbox",
        "markdown-heading", "heading-element", "anchor", "octicon", "octicon-link", "footnotes", "data-footnote-backref", "sr-only",
    ]);

    private static readonly FrozenSet<string> BlockAlignElements = FrozenSet.Create(StringComparer.Ordinal,
    [
        "p", "div", "h1", "h2", "h3", "h4", "h5", "h6", "table", "td", "th", "tr", "thead", "tbody", "tfoot", "caption",
    ]);

    private static readonly FrozenSet<string> CellElements = FrozenSet.Create(StringComparer.Ordinal, ["td", "th", "tr", "thead", "tbody", "tfoot"]);

    private static readonly FrozenSet<string> ImageTypes = FrozenSet.Create(StringComparer.Ordinal,
    [
        "image/png", "image/jpeg", "image/gif", "image/webp", "image/avif", "image/svg+xml",
    ]);

    private static readonly FrozenSet<string> MediaTypes = FrozenSet.Create(StringComparer.Ordinal,
    [
        "video/mp4", "video/webm", "video/quicktime", "audio/mpeg", "audio/ogg", "audio/wav", "audio/mp4",
    ]);

    private static readonly FrozenSet<string> OutputAttributes = FrozenSet.Create(StringComparer.Ordinal,
    [
        "dir", "lang", "title", "aria-label", "aria-hidden", "align", "valign", "width", "height", "hspace", "vspace", "border",
        "cellpadding", "cellspacing", "summary", "colspan", "rowspan", "scope", "abbr", "nowrap", "noshade", "clear", "start",
        "type", "compact", "value", "open", "datetime", "href", "name", "src", "alt", "srcset", "media", "loop", "muted",
        "playsinline", "controls", "preload", "hidden", "class", "id", "checked", "disabled", "data-footnotes", "data-footnote-ref",
        "data-footnote-backref", "aria-describedby", "role", "data-obv-link", "data-obv-src", "data-obv-poster", "data-obv-media",
    ]);

    private readonly Lock _gate = new();
    private readonly HtmlSanitizer _backstop = CreateBackstop();

    /// <summary>
    ///   Sanitizes rendered HTML.
    /// </summary>
    ///
    /// <param name="html">The renderer output, including any raw HTML from the document.</param>
    /// <param name="nonce">The value that marks trusted markup for this render.</param>
    /// <param name="options">The resource loading options.</param>
    ///
    /// <returns>The safe HTML, its link table, and the hosts that need approval.</returns>
    ///
    public RenderResult Sanitize(string html, string nonce, RenderOptions options)
    {
        ArgumentNullException.ThrowIfNull(html);
        ArgumentException.ThrowIfNullOrEmpty(nonce);
        ArgumentNullException.ThrowIfNull(options);

        var document = new HtmlParser().ParseDocument("<!DOCTYPE html><html><head></head><body>" + html);
        var body = document.Body ?? throw new InvalidOperationException("The parsed document has no body.");
        var pass = new Pass(document, nonce, options);

        pass.ProcessChildren(body);

        lock (_gate)
        {
            _backstop.SanitizeDom(document, body);
        }

        return new RenderResult(body.InnerHtml, pass.Links, pass.BlockedHosts);
    }

    private static HtmlSanitizer CreateBackstop()
    {
        var options = new HtmlSanitizerOptions
        {
            AllowedTags = new HashSet<string>(DocumentElements.Concat(TrustedOnlyElements), StringComparer.OrdinalIgnoreCase),
            AllowedAttributes = new HashSet<string>(OutputAttributes, StringComparer.OrdinalIgnoreCase),
            AllowedSchemes = new HashSet<string>(["https", "http", "mailto"], StringComparer.OrdinalIgnoreCase),
            UriAttributes = new HashSet<string>(["href", "src"], StringComparer.OrdinalIgnoreCase),
        };

        return new HtmlSanitizer(options) { KeepChildNodes = true };
    }

    private sealed class Pass(IHtmlDocument document, string nonce, RenderOptions options)
    {
        private readonly string _marker = MarkdownRenderer.TrustMarker(nonce);
        private readonly Dictionary<IElement, ResourceDecision> _blockedSources = [];

        public List<LinkTarget> Links { get; } = [];

        public HashSet<string> BlockedHosts { get; } = new(StringComparer.Ordinal);

        public void ProcessChildren(INode parent)
        {
            foreach (var child in parent.ChildNodes.ToArray())
            {
                ProcessNode(child);
            }
        }

        private void ProcessNode(INode node)
        {
            switch (node)
            {
                case IText:
                    return;

                case IComment comment:
                    Replace(comment, "<!--" + comment.Data + "-->");
                    return;

                case IElement element:
                    ProcessElement(element);
                    return;

                default:
                    node.Parent?.RemoveChild(node);
                    return;
            }
        }

        private void ProcessElement(IElement element)
        {
            var isHtml = element.NamespaceUri == NamespaceNames.HtmlUri;
            var trusted = isHtml && element.GetAttribute(TrustAttribute) == nonce;
            var name = element.LocalName;

            if (!isHtml || EncodedSubtrees.Contains(name))
            {
                Replace(element, element.OuterHtml.Replace(_marker, string.Empty, StringComparison.Ordinal));
                return;
            }

            element.RemoveAttribute(TrustAttribute);

            var allowed = DocumentElements.Contains(name) || (trusted && TrustedOnlyElements.Contains(name));

            if (allowed && name == "source")
            {
                allowed = element.ParentElement?.LocalName is "picture" or "video" or "audio";
            }

            if (!allowed)
            {
                Unwrap(element);
                return;
            }

            var attributes = element.Attributes.Select(attribute => (attribute.Name, attribute.NamespaceUri, attribute.Value)).ToArray();

            foreach (var attribute in attributes)
            {
                element.RemoveAttribute(attribute.Name);
            }

            foreach (var (attributeName, attributeNamespace, value) in attributes)
            {
                if (attributeNamespace is null && FilterAttribute(name, attributeName, value, trusted) is { } kept)
                {
                    element.SetAttribute(attributeName, kept);
                }
            }

            switch (name)
            {
                case "a":
                    ProcessAnchor(element, attributes);
                    break;

                case "img":
                    ProcessImage(element, attributes);
                    return;

                case "source":
                    ProcessSource(element, attributes);
                    break;

                case "video" or "audio":
                    ProcessMedia(element, attributes);
                    return;

                case "td" or "th" when trusted && GetValue(attributes, "style") is { } style
                    && TableAlignPattern().Match(style) is { Success: true } match:
                    element.SetAttribute("align", match.Groups[1].Value);
                    break;

                case "input":
                    element.SetAttribute("type", "checkbox");
                    element.SetAttribute("disabled", string.Empty);
                    break;
            }

            ProcessChildren(element);
        }

        private void ProcessAnchor(IElement element, (string Name, string? NamespaceUri, string Value)[] attributes)
        {
            if (GetValue(attributes, "name") is { Length: > 0 and <= 256 } anchorName && !anchorName.Any(char.IsWhiteSpace))
            {
                element.SetAttribute("name", "user-content-" + anchorName);
            }

            if (GetValue(attributes, "href") is not { } href || UrlPolicy.ParseLink(href) is not { } target)
            {
                return;
            }

            var value = target.Kind switch
            {
                LinkKind.Fragment => "#user-content-" + Uri.UnescapeDataString(target.Value),
                LinkKind.LocalFile => target.Value,
                _ => target.Url,
            };

            element.SetAttribute("href", value);
            element.SetAttribute("data-obv-link", Links.Count.ToString(CultureInfo.InvariantCulture));
            Links.Add(target);
        }

        private void ProcessImage(IElement element, (string Name, string? NamespaceUri, string Value)[] attributes)
        {
            var source = GetValue(attributes, "src") ?? string.Empty;
            var decision = UrlPolicy.ParseImage(source, options.IsHostAllowed);

            if (CanLoad(decision))
            {
                element.SetAttribute("src", decision.Url!);
                return;
            }

            var alt = element.GetAttribute("alt") ?? string.Empty;
            var reason = DescribeBlocked(decision, "Image");
            var placeholder = CreatePlaceholder(alt, $"{reason}: {(alt.Length > 0 ? alt : source)}");

            element.Parent!.ReplaceChild(placeholder, element);
        }

        private void ProcessSource(IElement element, (string Name, string? NamespaceUri, string Value)[] attributes)
        {
            if (element.ParentElement!.LocalName == "picture")
            {
                if (GetValue(attributes, "srcset") is { } srcset && CanonicalizeSourceSet(srcset) is { } canonical)
                {
                    element.SetAttribute("srcset", canonical);
                }

                if (GetValue(attributes, "media") is { } media
                    && WhitespacePattern().Replace(media.Trim().ToLowerInvariant(), " ") is "(prefers-color-scheme: light)" or "(prefers-color-scheme: dark)")
                {
                    element.SetAttribute("media", WhitespacePattern().Replace(media.Trim().ToLowerInvariant(), " "));
                }

                if (GetValue(attributes, "type") is { } imageType && ImageTypes.Contains(imageType.Trim().ToLowerInvariant()))
                {
                    element.SetAttribute("type", imageType.Trim().ToLowerInvariant());
                }

                return;
            }

            if (GetValue(attributes, "type") is { } mediaType && MediaTypes.Contains(mediaType.Trim().ToLowerInvariant()))
            {
                element.SetAttribute("type", mediaType.Trim().ToLowerInvariant());
            }

            if (GetValue(attributes, "src") is { } src)
            {
                var decision = UrlPolicy.ParseMedia(src, options.IsHostAllowed);

                if (CanLoad(decision))
                {
                    element.SetAttribute("data-obv-src", decision.Url!);
                }
                else if (decision.Url is not null)
                {
                    _blockedSources.TryAdd(element.ParentElement!, decision);
                }
            }
        }

        private void ProcessMedia(IElement element, (string Name, string? NamespaceUri, string Value)[] attributes)
        {
            var kind = element.LocalName == "video" ? "Video" : "Audio";
            var blocked = ResourceDecision.Invalid;

            if (GetValue(attributes, "src") is { } src)
            {
                var decision = UrlPolicy.ParseMedia(src, options.IsHostAllowed);

                if (CanLoad(decision))
                {
                    element.SetAttribute("data-obv-src", decision.Url!);
                }
                else
                {
                    blocked = decision;
                }
            }

            if (kind == "Video" && GetValue(attributes, "poster") is { } poster)
            {
                var decision = UrlPolicy.ParseImage(poster, options.IsHostAllowed);

                if (CanLoad(decision))
                {
                    element.SetAttribute("data-obv-poster", decision.Url!);
                }
            }

            element.SetAttribute("controls", string.Empty);
            element.SetAttribute("preload", "none");
            element.SetAttribute("hidden", string.Empty);
            element.SetAttribute("data-obv-media", string.Empty);

            ProcessChildren(element);

            if (element.HasAttribute("data-obv-src") || element.Children.Any(child => child.LocalName == "source" && child.HasAttribute("data-obv-src")))
            {
                return;
            }

            if (blocked.Url is null && _blockedSources.TryGetValue(element, out var source))
            {
                blocked = source;
            }

            var label = element.GetAttribute("aria-label") ?? element.GetAttribute("title") ?? string.Empty;
            var placeholder = CreatePlaceholder(label, $"{DescribeBlocked(blocked, kind)}: {(blocked.Url ?? kind.ToLowerInvariant())}");
            element.Parent!.ReplaceChild(placeholder, element);
        }

        private string? CanonicalizeSourceSet(string srcset)
        {
            var candidates = new List<string>();

            foreach (var candidate in srcset.Split(','))
            {
                var parts = candidate.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

                if (parts.Length is 0 or > 2 || (parts.Length == 2 && !DescriptorPattern().IsMatch(parts[1])))
                {
                    return null;
                }

                var decision = UrlPolicy.ParseImage(parts[0], options.IsHostAllowed);

                if (!CanLoad(decision))
                {
                    DescribeBlocked(decision, "Image");
                    return null;
                }

                candidates.Add(parts.Length == 2 ? decision.Url + " " + parts[1] : decision.Url!);
            }

            return candidates.Count > 0 ? string.Join(", ", candidates) : null;
        }

        private bool CanLoad(ResourceDecision decision) =>
            decision is { IsAllowed: true, Url: { } url }
            && (options.LoadRemoteImages || url.StartsWith(DocumentPrefix, StringComparison.Ordinal) || IsLoopback(url));

        private string DescribeBlocked(ResourceDecision decision, string kind)
        {
            switch (decision)
            {
                case { BlockedHost: { } host } when options.LoadRemoteImages:
                    BlockedHosts.Add(host);
                    return $"{kind} from {host} not loaded";

                case { Url: not null }:
                    return $"Remote {kind.ToLowerInvariant()} turned off";

                default:
                    return $"{kind} location not allowed";
            }
        }

        private IElement CreatePlaceholder(string label, string text)
        {
            var placeholder = document.CreateElement("span");
            placeholder.SetAttribute("class", "obv-blocked");
            placeholder.SetAttribute("role", "img");
            placeholder.SetAttribute("aria-label", label);
            placeholder.TextContent = text;
            return placeholder;
        }

        private void Unwrap(IElement element)
        {
            var parent = element.Parent!;
            var children = element.ChildNodes.ToArray();

            parent.InsertBefore(document.CreateTextNode(StartTag(element)), element);

            foreach (var child in children)
            {
                parent.InsertBefore(child, element);
            }

            if (!VoidElements.Contains(element.LocalName))
            {
                parent.InsertBefore(document.CreateTextNode($"</{element.LocalName}>"), element);
            }

            parent.RemoveChild(element);

            foreach (var child in children)
            {
                ProcessNode(child);
            }
        }

        private void Replace(INode node, string text) =>
            node.Parent!.ReplaceChild(document.CreateTextNode(text), node);

        private static string StartTag(IElement element)
        {
            var text = new StringBuilder("<").Append(element.LocalName);

            foreach (var attribute in element.Attributes)
            {
                if (attribute.Name == TrustAttribute)
                {
                    continue;
                }

                text.Append(' ').Append(attribute.Name);

                if (attribute.Value.Length > 0)
                {
                    text.Append("=\"").Append(attribute.Value).Append('"');
                }
            }

            return text.Append('>').ToString();
        }
    }

    private static string? FilterAttribute(string element, string name, string value, bool trusted)
    {
        var lower = value.Trim().ToLowerInvariant();

        return name switch
        {
            "dir" => lower is "ltr" or "rtl" or "auto" ? lower : null,
            "lang" when element == "pre" && trusted => LanguagePattern().IsMatch(value) ? value : null,
            "lang" => LangPattern().IsMatch(value) ? value : null,
            "title" or "aria-label" => value.Length <= 512 ? value : null,
            "aria-hidden" => lower is "true" or "false" ? lower : null,
            "align" when element == "img" => lower is "left" or "right" or "top" or "middle" or "bottom" or "baseline" ? lower : null,
            "align" when BlockAlignElements.Contains(element) => lower is "left" or "right" or "center" or "justify" ? lower : null,
            "valign" when CellElements.Contains(element) => lower is "top" or "middle" or "bottom" or "baseline" ? lower : null,
            "width" or "height" when element is "img" or "table" or "td" or "th" or "video" => SizePattern().IsMatch(value) ? value : null,
            "hspace" or "vspace" when element == "img" => SmallNumberPattern().IsMatch(value) ? value : null,
            "border" when element is "img" or "table" => SmallNumberPattern().IsMatch(value) ? value : null,
            "cellpadding" or "cellspacing" when element == "table" => SmallNumberPattern().IsMatch(value) ? value : null,
            "summary" when element == "table" => value,
            "colspan" when element is "td" or "th" => InRange(value, 1, 1000),
            "rowspan" when element is "td" or "th" => InRange(value, 0, 65534),
            "scope" when element == "th" => lower is "row" or "col" or "rowgroup" or "colgroup" ? lower : null,
            "abbr" when element == "th" => value,
            "nowrap" when element is "td" or "th" => string.Empty,
            "noshade" when element == "hr" => string.Empty,
            "clear" when element == "br" => lower is "left" or "right" or "all" or "both" or "none" ? lower : null,
            "start" when element == "ol" => IntegerPattern().IsMatch(value) ? value : null,
            "type" when element == "ol" => value is "1" or "a" or "A" or "i" or "I" ? value : null,
            "compact" when element is "ol" or "ul" => string.Empty,
            "value" when element == "li" => IntegerPattern().IsMatch(value) ? value : null,
            "open" when element == "details" => string.Empty,
            "datetime" when element is "time" or "ins" or "del" => DateTimePattern().IsMatch(value) ? value : null,
            "alt" when element == "img" => value,
            "loop" or "muted" when element is "video" or "audio" => string.Empty,
            "playsinline" when element == "video" => string.Empty,
            "class" when trusted => FilterClasses(value),
            "id" when trusted => IdPattern().IsMatch(value) ? value : null,
            "checked" when trusted && element == "input" => string.Empty,
            "data-footnotes" when trusted && element == "section" => string.Empty,
            "data-footnote-ref" or "data-footnote-backref" when trusted && element == "a" => string.Empty,
            "aria-describedby" when trusted && value == "obv-footnote-label" => value,
            _ => null,
        };
    }

    private static string? FilterClasses(string value)
    {
        var kept = value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(TrustedClasses.Contains).ToArray();
        return kept.Length > 0 ? string.Join(' ', kept) : null;
    }

    private static string? InRange(string value, int minimum, int maximum) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= minimum && number <= maximum
            ? number.ToString(CultureInfo.InvariantCulture)
            : null;

    private static string? GetValue((string Name, string? NamespaceUri, string Value)[] attributes, string name)
    {
        foreach (var attribute in attributes)
        {
            if (attribute.NamespaceUri is null && attribute.Name == name)
            {
                return attribute.Value;
            }
        }

        return null;
    }

    private static bool IsLoopback(string url) =>
        url.StartsWith("http://localhost", StringComparison.Ordinal)
        || url.StartsWith("https://localhost", StringComparison.Ordinal)
        || url.StartsWith("http://127.0.0.1", StringComparison.Ordinal)
        || url.StartsWith("https://127.0.0.1", StringComparison.Ordinal);

    [GeneratedRegex(@"^[A-Za-z0-9_+#.\-]{1,64}$")]
    private static partial Regex LanguagePattern();

    [GeneratedRegex(@"^[A-Za-z0-9\-]{1,35}$")]
    private static partial Regex LangPattern();

    [GeneratedRegex(@"^[0-9]{1,5}%?$")]
    private static partial Regex SizePattern();

    [GeneratedRegex(@"^[0-9]{1,4}$")]
    private static partial Regex SmallNumberPattern();

    [GeneratedRegex(@"^-?[0-9]{1,9}$")]
    private static partial Regex IntegerPattern();

    [GeneratedRegex(@"^[0-9TZ:+.\- ]{1,64}$")]
    private static partial Regex DateTimePattern();

    [GeneratedRegex(@"^(?:user-content-|obv-)[^\s]{1,300}$")]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"^text-align:\s*(left|center|right);?$")]
    private static partial Regex TableAlignPattern();

    [GeneratedRegex(@"^(?:[0-9]+(?:\.[0-9]+)?x|[0-9]+w)$")]
    private static partial Regex DescriptorPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespacePattern();
}
