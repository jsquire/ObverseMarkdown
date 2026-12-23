namespace Squire.Obverse;

/// <summary>
///   Converts Markdown to sanitized preview HTML.
/// </summary>
///
public interface IMarkdownRenderer
{
    /// <summary>
    ///   Renders Markdown to HTML that is safe to insert into the preview page.
    /// </summary>
    ///
    /// <param name="markdown">The Markdown source.</param>
    /// <param name="options">The resource loading options.</param>
    ///
    /// <returns>The HTML and the link table that backs it.</returns>
    ///
    RenderResult Render(string markdown, RenderOptions options);
}

/// <summary>
///   Options that control how a document's resources are rendered.
/// </summary>
///
/// <param name="LoadRemoteImages">Whether remote images may load at all.</param>
/// <param name="IsHostAllowed">Returns whether the user approved a remote image host.</param>
///
public sealed record RenderOptions(bool LoadRemoteImages, Func<string, bool> IsHostAllowed);

/// <summary>
///   The result of rendering a document.
/// </summary>
///
/// <param name="Html">The sanitized HTML.</param>
/// <param name="Links">The link table. Each link in the HTML carries its index as <c>data-obv-link</c>.</param>
/// <param name="BlockedHosts">Remote image hosts that need approval.</param>
///
public sealed record RenderResult(string Html, IReadOnlyList<LinkTarget> Links, IReadOnlyCollection<string> BlockedHosts);
