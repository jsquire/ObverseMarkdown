using System.Text.RegularExpressions;

using NUnit.Framework;

namespace Squire.Obverse.Tests;

/// <summary>
///   The suite of tests for the <see cref="ImportedTheme"/> class.
/// </summary>
///
[TestFixture]
public class ImportedThemeTests
{
    /// <summary>
    ///   Verifies functionality of the TryParseColor method.
    /// </summary>
    ///
    /// <param name="value">The color value to parse.</param>
    /// <param name="expected">The expected result.</param>
    ///
    [TestCase("#abc", 0xAABBCCFFu)]
    [TestCase("#abcd", 0xAABBCCDDu)]
    [TestCase("#1A2B3C", 0x1A2B3CFFu)]
    [TestCase("#1a2b3c80", 0x1A2B3C80u)]
    public void TryParseColorAcceptsHexForms(string value, uint expected)
    {
        Assert.That(ImportedTheme.TryParseColor(value, out var color), Is.True, "ImportedTheme.TryParseColor(value, out var color) should be true.");
        Assert.That(color, Is.EqualTo(expected), "color should equal expected.");
    }

    /// <summary>
    ///   Verifies functionality of the TryParseColor method.
    /// </summary>
    ///
    /// <param name="value">The color value to parse.</param>
    ///
    [TestCase(null)]
    [TestCase("")]
    [TestCase("red")]
    [TestCase("#12345")]
    [TestCase("#ff0000;}")]
    [TestCase("#ff0000 }body{color:red")]
    [TestCase("rgb(1,2,3)")]
    [TestCase(" #ffffff")]
    public void TryParseColorRejectsAnythingElse(string? value)
    {
        Assert.That(ImportedTheme.TryParseColor(value, out _), Is.False, "ImportedTheme.TryParseColor(value, out _) should be false.");
    }

    /// <summary>
    ///   Verifies functionality of the Parse method.
    /// </summary>
    ///
    [Test]
    public void ParseRestoresWhatToJsonWrote()
    {
        var theme = new ImportedTheme("Jesse", "VS Code", @"C:\themes\jesse.json", isDark: true, new Dictionary<ThemeRole, uint>
        {
            [ThemeRole.Background] = 0x181818FF,
            [ThemeRole.Foreground] = 0xCCCCCCFF,
            [ThemeRole.StringLiteral] = 0x84464680,
        });

        var restored = ImportedTheme.Parse(theme.ToJson());

        Assert.That(restored.Name, Is.EqualTo("Jesse"), "restored.Name should equal \"Jesse\".");
        Assert.That(restored.Source, Is.EqualTo("VS Code"), "restored.Source should equal \"VS Code\".");
        Assert.That(restored.SourcePath, Is.EqualTo(@"C:\themes\jesse.json"), "restored.SourcePath should equal @\"C:\\themes\\jesse.json\".");
        Assert.That(restored.IsDark, Is.True, "restored.IsDark should be true.");
        Assert.That(restored.GetColor(ThemeRole.StringLiteral), Is.EqualTo(0x84464680u), "restored.GetColor(ThemeRole.StringLiteral) should equal 0x84464680u.");
        Assert.That(restored.HasColor(ThemeRole.Comment), Is.False, "restored.HasColor(ThemeRole.Comment) should be false.");
        Assert.That(restored.GetColor(ThemeRole.Comment), Is.EqualTo(0xCCCCCCFFu), "Undefined roles fall back to the foreground.");
    }

    /// <summary>
    ///   Verifies functionality of the Parse method.
    /// </summary>
    ///
    [Test]
    public void ParseDropsColorsThatAreNotHex()
    {
        const string Json = """
            {
              "name": "Edited",
              "isDark": false,
              "colors": {
                "background": "#ffffff",
                "foreground": "#000000",
                "comment": "red;} body { background: url(https://example.com/x) }",
                "keyword": "#0000ff",
              }
            }
            """;

        var theme = ImportedTheme.Parse(Json);

        Assert.That(theme.HasColor(ThemeRole.Comment), Is.False, "theme.HasColor(ThemeRole.Comment) should be false.");
        Assert.That(theme.GetColor(ThemeRole.Keyword), Is.EqualTo(0x0000FFFFu), "theme.GetColor(ThemeRole.Keyword) should equal 0x0000FFFFu.");
    }

    /// <summary>
    ///   Verifies functionality of the Parse method.
    /// </summary>
    ///
    [Test]
    public void ParseRejectsThemeWithoutBackground()
    {
        Assert.That(() => ImportedTheme.Parse("""{ "colors": { "foreground": "#000000" } }"""), Throws.TypeOf<InvalidDataException>(), "A theme without a background should be rejected.");
    }

    /// <summary>
    ///   Verifies functionality of the ToPreviewStylesheet method.
    /// </summary>
    ///
    [Test]
    public void PreviewStylesheetContainsOnlyHexColorValues()
    {
        var theme = new ImportedTheme("x", "y", "z", isDark: false, new Dictionary<ThemeRole, uint>
        {
            [ThemeRole.Background] = 0xFFFFFFFF,
            [ThemeRole.Foreground] = 0x000000FF,
        });

        var values = Regex.Matches(theme.ToPreviewStylesheet(), @"(?:color|background-color): ([^;]*);").Select(match => match.Groups[1].Value).ToList();

        Assert.That(values, Is.Not.Empty, "values should not be empty.");
        Assert.That(values, Has.All.Match("^#[0-9a-f]{8}$"), "Every generated color should be an eight-digit hexadecimal value.");
    }

    /// <summary>
    ///   Verifies functionality of the ToFileId method.
    /// </summary>
    ///
    /// <param name="name">The theme name to convert.</param>
    /// <param name="expected">The expected result.</param>
    ///
    [TestCase("Jesse", "jesse")]
    [TestCase("Night Owl (No Italics)", "night-owl-no-italics")]
    [TestCase("..\\..\\Windows", "windows")]
    [TestCase("日本", "theme")]
    [TestCase("CON", "theme-con")]
    [TestCase("lpt1", "theme-lpt1")]
    public void ToFileIdKeepsOnlySafeCharacters(string name, string expected)
    {
        var id = ImportedTheme.ToFileId(name);

        Assert.That(id, Is.EqualTo(expected), "id should equal expected.");
        Assert.That(ImportedTheme.IsValidFileId(id), Is.True, "ImportedTheme.IsValidFileId(id) should be true.");
    }

    /// <summary>
    ///   Verifies functionality of the ToFileId method.
    /// </summary>
    ///
    [Test]
    public void ToFileIdLeavesRoomForANumericSuffix()
    {
        var id = ImportedTheme.ToFileId(new string('a', 200));

        // The store appends a suffix when distinct themes resolve to the same file name.
        Assert.That(ImportedTheme.IsValidFileId(id + "-999"), Is.True, "ImportedTheme.IsValidFileId(id + \"-999\") should be true.");
    }

    /// <summary>
    ///   Verifies functionality of the IsValidFileId method.
    /// </summary>
    ///
    /// <param name="id">The file identifier to validate.</param>
    ///
    [TestCase(null)]
    [TestCase("")]
    [TestCase("..")]
    [TestCase("a/b")]
    [TestCase("a\\b")]
    [TestCase("Jesse")]
    [TestCase("-jesse")]
    [TestCase("jesse-")]
    [TestCase("a--b")]
    [TestCase("nul")]
    [TestCase("jesse.json")]
    public void IsValidFileIdRejectsUnsafeNames(string? id)
    {
        Assert.That(ImportedTheme.IsValidFileId(id), Is.False, "ImportedTheme.IsValidFileId(id) should be false.");
    }
}