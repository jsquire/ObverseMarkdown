using NUnit.Framework;

namespace Squire.Obverse.Tests;

/// <summary>
///   The suite of tests for the <see cref="UrlPolicy"/> class.
/// </summary>
///
[TestFixture]
public class UrlPolicyTests
{
    /// <summary>
    ///   Verifies functionality of the ParseMedia method.
    /// </summary>
    ///
    /// <param name="raw">The media location to evaluate.</param>
    /// <param name="expected">The expected result.</param>
    ///
    [TestCase("clip.mp4", "https://doc.obverse.invalid/clip.mp4")]
    [TestCase("sub/song%20one.mp3", "https://doc.obverse.invalid/sub/song%20one.mp3")]
    [TestCase("http://127.0.0.1:9000/v.webm", "http://127.0.0.1:9000/v.webm")]
    public void ParseMediaAllowsLocalMedia(string raw, string expected)
    {
        var decision = UrlPolicy.ParseMedia(raw, _ => false);

        Assert.That(decision.IsAllowed, Is.True, "decision.IsAllowed should be true.");
        Assert.That(decision.Url, Is.EqualTo(expected), "decision.Url should equal expected.");
    }

    /// <summary>
    ///   Verifies functionality of the ParseMedia method.
    /// </summary>
    ///
    /// <param name="raw">The media location to evaluate.</param>
    ///
    [TestCase("clip.exe")]
    [TestCase("image.png")]
    [TestCase("../clip.mp4")]
    public void ParseMediaRejectsOtherLocalFiles(string raw)
    {
        Assert.That(UrlPolicy.ParseMedia(raw, _ => true), Is.EqualTo(ResourceDecision.Invalid), "UrlPolicy.ParseMedia(raw, _ => true) should equal ResourceDecision.Invalid.");
    }

    /// <summary>
    ///   Verifies functionality of the ParseMedia method.
    /// </summary>
    ///
    [Test]
    public void ParseMediaBlocksUnapprovedRemoteHost()
    {
        var decision = UrlPolicy.ParseMedia("http://media.example/v.mp4", _ => false);

        Assert.That(decision.IsAllowed, Is.False, "decision.IsAllowed should be false.");
        Assert.That(decision.BlockedHost, Is.EqualTo("media.example"), "decision.BlockedHost should equal \"media.example\".");
        // A later approval must use the upgraded URL, not the original insecure URL.
        Assert.That(decision.Url, Is.EqualTo("https://media.example/v.mp4"), "decision.Url should equal \"https://media.example/v.mp4\".");
    }
}
