using NUnit.Framework;

namespace Squire.Obverse.Tests;

/// <summary>
///   The suite of tests for the <see cref="MarkdownRenderer"/> class.
/// </summary>
///
[TestFixture]
public class MarkdownRendererTests
{
    /// <summary>
    ///   Renders Markdown with the supplied options or the default test options.
    /// </summary>
    ///
    /// <param name="markdown">The Markdown source to render.</param>
    /// <param name="options">The render options, or <c>null</c> to use the test defaults.</param>
    ///
    /// <returns>The rendered HTML and associated metadata.</returns>
    ///
    private static RenderResult Render(string markdown, RenderOptions? options = null) =>
        new MarkdownRenderer().Render(markdown, options ?? new RenderOptions(true, _ => false));

    /// <summary>
    ///   Verifies functionality of the Render method.
    /// </summary>
    ///
    [Test]
    public void HeadingGetsGitHubAnchorWithPrefixedId()
    {
        var result = Render("# Café *x* & y");

        Assert.That(result.Html, Does.Contain("<h1 class=\"heading-element\">Café <em>x</em> &amp; y</h1>"), "Rendered HTML should contain \"<h1 class=\\\"heading-element\\\">Café <em>x</em> &amp; y</h1>\".");
        Assert.That(result.Html, Does.Contain("id=\"user-content-café-x--y\""), "Rendered HTML should contain \"id=\\\"user-content-café-x--y\\\"\".");
        Assert.That(result.Html, Does.Contain("href=\"#user-content-café-x--y\""), "Rendered HTML should contain \"href=\\\"#user-content-café-x--y\\\"\".");
        Assert.That(result.Links[0].Kind, Is.EqualTo(LinkKind.Fragment), "result.Links[0].Kind should equal LinkKind.Fragment.");
    }

    /// <summary>
    ///   Verifies functionality of the Render method.
    /// </summary>
    ///
    [Test]
    public void PercentEncodedFragmentLinkMatchesUnicodeHeadingId()
    {
        var result = Render("[ok](#café)");

        Assert.That(result.Html, Does.Contain("href=\"#user-content-café\""), "Rendered HTML should contain \"href=\\\"#user-content-café\\\"\".");
    }

    /// <summary>
    ///   Verifies functionality of the Render method.
    /// </summary>
    ///
    /// <param name="kind">The alert kind in the Markdown source.</param>
    /// <param name="css">The expected alert CSS class suffix.</param>
    /// <param name="title">The expected alert title.</param>
    ///
    [TestCase("NOTE", "note", "Note")]
    [TestCase("tip", "tip", "Tip")]
    [TestCase("Caution", "caution", "Caution")]
    public void SupportedAlertKindsRenderAsAlerts(string kind, string css, string title)
    {
        var result = Render($"> [!{kind}]\n> Body");

        Assert.That(result.Html, Does.Contain($"<div class=\"markdown-alert markdown-alert-{css}\">"), "Rendered HTML should contain $\"<div class=\\\"markdown-alert markdown-alert-{css}\\\">\".");
        Assert.That(result.Html, Does.Contain($"<p class=\"markdown-alert-title\">{title}</p>"), "Rendered HTML should contain $\"<p class=\\\"markdown-alert-title\\\">{title}</p>\".");
        Assert.That(result.Html, Does.Not.Contain("<svg"), "Rendered HTML should not contain \"<svg\".");
    }

    /// <summary>
    ///   Verifies functionality of the Render method.
    /// </summary>
    ///
    [Test]
    public void UnknownAlertKindRendersAsBlockquote()
    {
        var result = Render("> [!FOO]\n> Body");

        Assert.That(result.Html, Does.Contain("<blockquote>"), "Rendered HTML should contain \"<blockquote>\".");
        Assert.That(result.Html, Does.Contain("[!FOO]"), "Rendered HTML should contain \"[!FOO]\".");
        Assert.That(result.Html, Does.Not.Contain("markdown-alert"), "Rendered HTML should not contain \"markdown-alert\".");
    }

    /// <summary>
    ///   Verifies functionality of the Render method.
    /// </summary>
    ///
    [Test]
    public void TableAlignmentUsesAlignAttribute()
    {
        var result = Render("| a | b | c |\n|:--|:-:|--:|\n| 1 | 2 | 3 |");

        Assert.That(result.Html, Does.Contain("<th align=\"left\">a</th>"), "Rendered HTML should contain \"<th align=\\\"left\\\">a</th>\".");
        Assert.That(result.Html, Does.Contain("<td align=\"center\">2</td>"), "Rendered HTML should contain \"<td align=\\\"center\\\">2</td>\".");
        Assert.That(result.Html, Does.Contain("<td align=\"right\">3</td>"), "Rendered HTML should contain \"<td align=\\\"right\\\">3</td>\".");
        Assert.That(result.Html, Does.Not.Contain("style="), "Rendered HTML should not contain \"style=\".");
    }

    /// <summary>
    ///   Verifies functionality of the Render method.
    /// </summary>
    ///
    [Test]
    public void TaskListItemsRenderDisabledCheckboxes()
    {
        var result = Render("- [x] done\n- [ ] todo");

        Assert.That(result.Html, Does.Contain("<ul class=\"contains-task-list\">"), "Rendered HTML should contain \"<ul class=\\\"contains-task-list\\\">\".");
        Assert.That(result.Html, Does.Contain("<input class=\"task-list-item-checkbox\" checked=\"\" type=\"checkbox\" disabled=\"\"> done"), "Rendered HTML should contain \"<input class=\\\"task-list-item-checkbox\\\" checked=\\\"\\\" type=\\\"checkbox\\\" disabled=\\\"\\\"> done\".");
        Assert.That(result.Html, Does.Contain("<input class=\"task-list-item-checkbox\" type=\"checkbox\" disabled=\"\"> todo"), "Rendered HTML should contain \"<input class=\\\"task-list-item-checkbox\\\" type=\\\"checkbox\\\" disabled=\\\"\\\"> todo\".");
    }

    /// <summary>
    ///   Verifies functionality of the Render method.
    /// </summary>
    ///
    [Test]
    public void SingleAndDoubleTildesStrikeThrough()
    {
        Assert.That(Render("~one~ ~~two~~").Html, Does.Contain("<del>one</del> <del>two</del>"), "Render(\"~one~ ~~two~~\").Html should contain \"<del>one</del> <del>two</del>\".");
    }

    /// <summary>
    ///   Verifies functionality of the Render method.
    /// </summary>
    ///
    [Test]
    public void EmojiShortcodesBecomeUnicode()
    {
        Assert.That(Render(":wave: :+1: :not_a_real_code:").Html, Does.Contain("👋 👍 :not_a_real_code:"), "Render(\":wave: :+1: :not_a_real_code:\").Html should contain \"👋 👍 :not_a_real_code:\".");
    }

    /// <summary>
    ///   Verifies functionality of the Render method.
    /// </summary>
    ///
    [Test]
    public void FootnotesUseGitHubMarkupAndPrefixedIds()
    {
        var result = Render("A[^n] B[^n]\n\n[^n]: Text.");

        Assert.That(result.Html, Does.Contain("<section class=\"footnotes\" data-footnotes=\"\">"), "Rendered HTML should contain \"<section class=\\\"footnotes\\\" data-footnotes=\\\"\\\">\".");
        Assert.That(result.Html, Does.Contain("<li id=\"user-content-fn-n\">"), "Rendered HTML should contain \"<li id=\\\"user-content-fn-n\\\">\".");
        Assert.That(result.Html, Does.Contain("id=\"user-content-fnref-n\""), "Rendered HTML should contain \"id=\\\"user-content-fnref-n\\\"\".");
        Assert.That(result.Html, Does.Contain("id=\"user-content-fnref-n-2\""), "Rendered HTML should contain \"id=\\\"user-content-fnref-n-2\\\"\".");
        Assert.That(result.Html, Does.Contain("href=\"#user-content-fn-n\""), "Rendered HTML should contain \"href=\\\"#user-content-fn-n\\\"\".");
        Assert.That(result.Html, Does.Contain("aria-label=\"Back to reference 1-2\""), "Rendered HTML should contain \"aria-label=\\\"Back to reference 1-2\\\"\".");
    }

    /// <summary>
    ///   Verifies functionality of the Render method.
    /// </summary>
    ///
    /// <param name="label">The footnote label to render.</param>
    ///
    [TestCase("__proto__")]
    [TestCase("location")]
    public void FootnoteLabelsThatNameScriptObjectsStayPrefixed(string label)
    {
        var result = Render($"x[^{label}]\n\n[^{label}]: t");

        Assert.That(result.Html, Does.Contain($"id=\"user-content-fn-{label}\""), "Rendered HTML should contain $\"id=\\\"user-content-fn-{label}\\\"\".");
        Assert.That(result.Html, Does.Not.Contain($"id=\"{label}\""), "Rendered HTML should not contain $\"id=\\\"{label}\\\"\".");
    }

    /// <summary>
    ///   Verifies functionality of the Render method.
    /// </summary>
    ///
    [Test]
    public void FencedCodeKeepsLanguageAndEscapesContent()
    {
        var result = Render("```js\nlet a = 1 < 2;\n```");

        Assert.That(result.Html, Does.Contain("<pre lang=\"js\"><code>let a = 1 &lt; 2;\n</code></pre>"), "Rendered HTML should contain \"<pre lang=\\\"js\\\"><code>let a = 1 &lt; 2;\\n</code></pre>\".");
    }

    /// <summary>
    ///   Verifies functionality of the Render method.
    /// </summary>
    ///
    /// <param name="markdown">The Markdown or HTML source to render.</param>
    /// <param name="expected">The expected result.</param>
    ///
    [TestCase("<script>alert(1)</script>", "&lt;script&gt;alert(1)&lt;/script&gt;")]
    [TestCase("<style>body{}</style>", "&lt;style&gt;body{}&lt;/style&gt;")]
    [TestCase("x <!-- hidden --> y", "&lt;!-- hidden --&gt;")]
    [TestCase("x <input type=checkbox> y", "&lt;input type=\"checkbox\"&gt;")]
    [TestCase("x <center>c</center> y", "&lt;center&gt;c&lt;/center&gt;")]
    [TestCase("<svg><a href=\"x\">s</a></svg>", "&lt;svg&gt;&lt;a href=\"x\"&gt;s&lt;/a&gt;&lt;/svg&gt;")]
    [TestCase("<template><img src=x onerror=alert(1)></template>", "&lt;template&gt;")]
    [TestCase("<noscript><p title=\"</noscript><img src=x onerror=alert(1)>\"></noscript>", "&lt;noscript&gt;")]
    [TestCase("x <span><source src=\"a.mp4\"></span> y", "&lt;source src=\"a.mp4\"&gt;")]
    public void DisallowedMarkupIsShownAsText(string markdown, string expected)
    {
        var html = Render(markdown).Html;

        Assert.That(html, Does.Contain(expected), "Rendered HTML should contain expected.");
        Assert.That(html, Does.Not.Contain("<script").And.Not.Contain("<style").And.Not.Contain("<svg").And.Not.Contain("<input type=\"checkbox\">"), "Rendered HTML should not contain \"<script\").And.Not.Contain(\"<style\").And.Not.Contain(\"<svg\").And.Not.Contain(\"<input type=\\\"checkbox\\\">\".");
        Assert.That(html, Does.Not.Match("<img[^>]*onerror"), "Rendered images should not retain event handlers.");
    }

    /// <summary>
    ///   Verifies functionality of the Render method.
    /// </summary>
    ///
    /// <param name="markdown">The Markdown or HTML source to render.</param>
    /// <param name="expected">The expected result.</param>
    ///
    [TestCase("<div onclick=\"x()\" style=\"color:red\" class=\"c\" id=\"i\" data-x=\"1\" tabindex=\"1\">d</div>", "<div>d</div>")]
    [TestCase("<img src=\"a.png\" ismap srcset=\"b.png 2x\" name=\"n\">", "<img src=\"https://doc.obverse.invalid/a.png\">")]
    [TestCase("<blockquote cite=\"https://x.example\">q</blockquote>", "<blockquote>q</blockquote>")]
    [TestCase("<p align=\"CENTER\" dir=\"rtl\" lang=\"en-US\">p</p>", "<p align=\"center\" dir=\"rtl\" lang=\"en-US\">p</p>")]
    [TestCase("<img src=\"a.png\" width=\"50%\" height=\"1e9\">", "<img width=\"50%\" src=\"https://doc.obverse.invalid/a.png\">")]
    public void AttributesAreFilteredByAllowlist(string markdown, string expected)
    {
        Assert.That(Render(markdown).Html, Does.Contain(expected), "Render(markdown).Html should contain expected.");
    }

    /// <summary>
    ///   Verifies functionality of the Render method.
    /// </summary>
    ///
    [Test]
    public void DocumentCannotForgeTrustedMarkup()
    {
        var html = Render("<div class=\"markdown-alert\" data-obv-trust=\"00\">d</div> <section>s</section>").Html;

        Assert.That(html, Does.Contain("<div>d</div>"), "Rendered HTML should contain \"<div>d</div>\".");
        Assert.That(html, Does.Contain("&lt;section&gt;s&lt;/section&gt;"), "Rendered HTML should contain \"&lt;section&gt;s&lt;/section&gt;\".");
        Assert.That(html, Does.Not.Contain("data-obv-trust"), "Rendered HTML should not contain \"data-obv-trust\".");
    }

    /// <summary>
    ///   Verifies functionality of the Render method.
    /// </summary>
    ///
    /// <param name="markdown">The Markdown or HTML source to render.</param>
    ///
    [TestCase("[x](javascript:alert(1))")]
    [TestCase("<a href=\"jav&#x09;ascript:alert(1)\">x</a>")]
    [TestCase("<a href=\"data:text/html;base64,PHNjcmlwdD4=\">x</a>")]
    [TestCase("<a href=\"https:evil.example\">x</a>")]
    [TestCase("<a href=\"https://evil\\.example\">x</a>")]
    [TestCase("<a href=\"http://0x7f.1/\">x</a>")]
    [TestCase("<a href=\"https://ex\u202Eample.com\">x</a>")]
    [TestCase("<a href=\"file:///c:/x\">x</a>")]
    public void UnsafeLinksLoseTheirTarget(string markdown)
    {
        var result = Render(markdown);

        Assert.That(result.Html, Does.Contain("<a>x</a>"), "Rendered HTML should contain \"<a>x</a>\".");
        Assert.That(result.Links, Is.Empty, "result.Links should be empty.");
    }

    /// <summary>
    ///   Verifies functionality of the Render method.
    /// </summary>
    ///
    /// <param name="markdown">The Markdown or HTML source to render.</param>
    /// <param name="href">The expected link destination.</param>
    /// <param name="kind">The expected link classification.</param>
    ///
    [TestCase("[x](https://example.com/a?b=1)", "https://example.com/a?b=1", LinkKind.Web)]
    [TestCase("[x](mailto:me@example.com)", "mailto:me@example.com", LinkKind.Mail)]
    [TestCase("[x](docs/readme.md)", "docs/readme.md", LinkKind.LocalFile)]
    public void AllowedLinksSurviveTheBackstopAndAreIndexed(string markdown, string href, LinkKind kind)
    {
        var result = Render(markdown);

        Assert.That(result.Html, Does.Contain($"href=\"{href}\" data-obv-link=\"0\""), "Rendered HTML should contain $\"href=\\\"{href}\\\" data-obv-link=\\\"0\\\"\".");
        Assert.That(result.Links.Single().Kind, Is.EqualTo(kind), "result.Links.Single().Kind should equal kind.");
    }

    /// <summary>
    ///   Verifies functionality of the Render method.
    /// </summary>
    ///
    [Test]
    public void NamedAnchorIsPrefixed()
    {
        Assert.That(Render("<a name=\"here\">n</a>").Html, Does.Contain("<a name=\"user-content-here\">n</a>"), "Render(\"<a name=\\\"here\\\">n</a>\").Html should contain \"<a name=\\\"user-content-here\\\">n</a>\".");
    }

    /// <summary>
    ///   Verifies functionality of the Render method.
    /// </summary>
    ///
    [Test]
    public void RemoteImageFromUnapprovedHostIsBlockedAndReported()
    {
        var result = Render("![alt](https://evil.example/a.png)");

        Assert.That(result.Html, Does.Contain("<span class=\"obv-blocked\" role=\"img\" aria-label=\"alt\">Image from evil.example not loaded: alt</span>"), "Rendered HTML should contain \"<span class=\\\"obv-blocked\\\" role=\\\"img\\\" aria-label=\\\"alt\\\">Image from evil.example not loaded: alt</span>\".");
        Assert.That(result.BlockedHosts.Single(), Is.EqualTo("evil.example"), "result.BlockedHosts.Single() should equal \"evil.example\".");
    }

    /// <summary>
    ///   Verifies functionality of the Render method.
    /// </summary>
    ///
    [Test]
    public void ApprovedAndBuiltInHostsLoadAndHttpIsUpgraded()
    {
        var result = Render("![a](http://ok.example/a.png) ![b](https://raw.githubusercontent.com/o/r/m/b.png)", new RenderOptions(true, host => host == "ok.example"));

        Assert.That(result.Html, Does.Contain("src=\"https://ok.example/a.png\""), "Rendered HTML should contain \"src=\\\"https://ok.example/a.png\\\"\".");
        Assert.That(result.Html, Does.Contain("src=\"https://raw.githubusercontent.com/o/r/m/b.png\""), "Rendered HTML should contain \"src=\\\"https://raw.githubusercontent.com/o/r/m/b.png\\\"\".");
    }

    /// <summary>
    ///   Verifies functionality of the Render method.
    /// </summary>
    ///
    [Test]
    public void RemoteImagesOffStillLoadsLocalAndLoopbackImages()
    {
        var result = Render("![a](a.png) ![b](http://localhost:8080/b.png) ![c](https://raw.githubusercontent.com/o/r/m/c.png)", new RenderOptions(false, _ => true));

        Assert.That(result.Html, Does.Contain("src=\"https://doc.obverse.invalid/a.png\""), "Rendered HTML should contain \"src=\\\"https://doc.obverse.invalid/a.png\\\"\".");
        Assert.That(result.Html, Does.Contain("src=\"http://localhost:8080/b.png\""), "Rendered HTML should contain \"src=\\\"http://localhost:8080/b.png\\\"\".");
        Assert.That(result.Html, Does.Contain("Remote image turned off"), "Rendered HTML should contain \"Remote image turned off\".");
        Assert.That(result.BlockedHosts, Is.Empty, "result.BlockedHosts should be empty.");
    }

    /// <summary>
    ///   Verifies functionality of the Render method.
    /// </summary>
    ///
    /// <param name="markdown">The Markdown or HTML source to render.</param>
    ///
    [TestCase("![a](../outside.png)")]
    [TestCase("![a](C:/x.png)")]
    [TestCase("![a](//server/share/x.png)")]
    [TestCase("![a](http://127.1/x.png)")]
    [TestCase("![a](http://[::1]/x.png)")]
    public void UnsafeImageLocationsShowPlaceholder(string markdown)
    {
        var html = Render(markdown).Html;

        Assert.That(html, Does.Contain("class=\"obv-blocked\""), "Rendered HTML should contain \"class=\\\"obv-blocked\\\"\".");
        Assert.That(html, Does.Not.Contain("<img"), "Rendered HTML should not contain \"<img\".");
    }

    /// <summary>
    ///   Verifies functionality of the Render method.
    /// </summary>
    ///
    [Test]
    public void PictureSourceSetIsCanonicalized()
    {
        var html = Render("<picture><source srcset=\"a.png 1x, b.png 2x\" media=\"(prefers-color-scheme:  DARK)\" type=\"image/png\"><img src=\"c.png\"></picture>").Html;

        Assert.That(html, Does.Contain("srcset=\"https://doc.obverse.invalid/a.png 1x, https://doc.obverse.invalid/b.png 2x\""), "Rendered HTML should contain \"srcset=\\\"https://doc.obverse.invalid/a.png 1x, https://doc.obverse.invalid/b.png 2x\\\"\".");
        Assert.That(html, Does.Contain("media=\"(prefers-color-scheme: dark)\""), "Rendered HTML should contain \"media=\\\"(prefers-color-scheme: dark)\\\"\".");
        Assert.That(html, Does.Contain("type=\"image/png\""), "Rendered HTML should contain \"type=\\\"image/png\\\"\".");
    }

    /// <summary>
    ///   Verifies functionality of the Render method.
    /// </summary>
    ///
    [Test]
    public void PictureSourceSetWithOneBadCandidateIsDropped()
    {
        var result = Render("<picture><source srcset=\"a.png 1x, https://evil.example/b.png 2x\"><img src=\"c.png\"></picture>");

        Assert.That(result.Html, Does.Not.Contain("srcset"), "Rendered HTML should not contain \"srcset\".");
        Assert.That(result.BlockedHosts, Does.Contain("evil.example"), "result.BlockedHosts should contain \"evil.example\".");
    }

    /// <summary>
    ///   Verifies functionality of the Render method.
    /// </summary>
    ///
    [Test]
    public void VideoIsGatedUntilPlay()
    {
        var html = Render("<video src=\"clip.mp4\" poster=\"p.png\" autoplay crossorigin=\"x\" loop></video>").Html;

        Assert.That(html, Does.Contain("data-obv-src=\"https://doc.obverse.invalid/clip.mp4\""), "Rendered HTML should contain \"data-obv-src=\\\"https://doc.obverse.invalid/clip.mp4\\\"\".");
        Assert.That(html, Does.Contain("data-obv-poster=\"https://doc.obverse.invalid/p.png\""), "Rendered HTML should contain \"data-obv-poster=\\\"https://doc.obverse.invalid/p.png\\\"\".");
        Assert.That(html, Does.Contain("controls=\"\" preload=\"none\" hidden=\"\" data-obv-media=\"\""), "Rendered HTML should contain \"controls=\\\"\\\" preload=\\\"none\\\" hidden=\\\"\\\" data-obv-media=\\\"\\\"\".");
        Assert.That(html, Does.Not.Match(@"\s(src|poster)=").And.Not.Contain("autoplay").And.Not.Contain("crossorigin"), "Video must not load sources, autoplay, or use crossorigin before playback.");
    }

    /// <summary>
    ///   Verifies functionality of the Render method.
    /// </summary>
    ///
    [Test]
    public void AudioSourceChildrenAreGated()
    {
        var html = Render("<audio><source src=\"a.mp3\" type=\"audio/mpeg\"><track src=\"t.vtt\"></audio>").Html;

        Assert.That(html, Does.Contain("<source type=\"audio/mpeg\" data-obv-src=\"https://doc.obverse.invalid/a.mp3\">"), "Rendered HTML should contain \"<source type=\\\"audio/mpeg\\\" data-obv-src=\\\"https://doc.obverse.invalid/a.mp3\\\">\".");
        Assert.That(html, Does.Contain("&lt;track src=\"t.vtt\"&gt;"), "Rendered HTML should contain \"&lt;track src=\\\"t.vtt\\\"&gt;\".");
    }

    /// <summary>
    ///   Verifies functionality of the Render method.
    /// </summary>
    ///
    [Test]
    public void MediaWithoutAllowedSourceShowsPlaceholder()
    {
        var result = Render("<video src=\"https://evil.example/v.mp4\"></video>");

        Assert.That(result.Html, Does.Contain("Video from evil.example not loaded"), "Rendered HTML should contain \"Video from evil.example not loaded\".");
        Assert.That(result.Html, Does.Not.Contain("<video"), "Rendered HTML should not contain \"<video\".");
        Assert.That(result.BlockedHosts, Does.Contain("evil.example"), "result.BlockedHosts should contain \"evil.example\".");
    }

    /// <summary>
    ///   Verifies functionality of the Render method.
    /// </summary>
    ///
    [Test]
    public void UnderlineIsAllowed()
    {
        Assert.That(Render("<u>under</u>").Html, Does.Contain("<u>under</u>"), "Render(\"<u>under</u>\").Html should contain \"<u>under</u>\".");
    }
}
