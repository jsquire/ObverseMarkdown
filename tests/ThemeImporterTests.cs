using NUnit.Framework;

namespace Squire.Obverse.Tests;

/// <summary>
///   The suite of tests for the <see cref="ThemeImporter"/> class.
/// </summary>
///
[TestFixture]
public class ThemeImporterTests
{
    /// <summary>
    ///   Verifies functionality of the FromVsCode method.
    /// </summary>
    ///
    [Test]
    public void FromVsCodeReadsJsoncAndPrefersTheMostSpecificScope()
    {
        const string Json = """
            // A comment, as VS Code allows.
            {
              "name": "Sample",
              "type": "dark",
              "colors": { "editor.background": "#181818", "editor.foreground": "#cccccc", },
              "tokenColors": [
                { "scope": "string", "settings": { "foreground": "#111111" } },
                { "scope": ["string.quoted", "comment"], "settings": { "foreground": "#222222" } },
                { "scope": "keyword, storage.type", "settings": { "foreground": "#333333" } },
                { "scope": "source.md markup.heading", "settings": { "foreground": "#444444" } },
              ],
            }
            """;

        var theme = ThemeImporter.FromVsCode(Json, @"C:\t\sample.json");

        Assert.That(theme.Name, Is.EqualTo("Sample"), "theme.Name should equal \"Sample\".");
        Assert.That(theme.IsDark, Is.True, "theme.IsDark should be true.");
        Assert.That(theme.GetColor(ThemeRole.Background), Is.EqualTo(0x181818FFu), "theme.GetColor(ThemeRole.Background) should equal 0x181818FFu.");
        Assert.That(theme.GetColor(ThemeRole.StringLiteral), Is.EqualTo(0x222222FFu), "string.quoted is more specific than string.");
        Assert.That(theme.GetColor(ThemeRole.Comment), Is.EqualTo(0x222222FFu), "theme.GetColor(ThemeRole.Comment) should equal 0x222222FFu.");
        Assert.That(theme.GetColor(ThemeRole.Keyword), Is.EqualTo(0x333333FFu), "theme.GetColor(ThemeRole.Keyword) should equal 0x333333FFu.");
        Assert.That(theme.HasColor(ThemeRole.Heading), Is.False, "Descendant selectors need context a probe doesn't have.");
    }

    /// <summary>
    ///   Verifies functionality of the FromVsCode method.
    /// </summary>
    ///
    [Test]
    public void FromVsCodeLetsLaterRulesWinTies()
    {
        const string Json = """
            {
              "colors": { "editor.background": "#ffffff", "editor.foreground": "#000000" },
              "tokenColors": [
                { "scope": "comment", "settings": { "foreground": "#111111" } },
                { "scope": "comment", "settings": { "foreground": "#222222" } }
              ]
            }
            """;

        Assert.That(ThemeImporter.FromVsCode(Json, "t.json").GetColor(ThemeRole.Comment), Is.EqualTo(0x222222FFu), "ThemeImporter.FromVsCode(Json, \"t.json\").GetColor(ThemeRole.Comment) should equal 0x222222FFu.");
    }

    /// <summary>
    ///   Verifies functionality of the FromVsCode method.
    /// </summary>
    ///
    [Test]
    public void FromVsCodeUsesUnscopedDefaultsWhenEditorColorsAreMissing()
    {
        const string Json = """
            { "tokenColors": [ { "settings": { "background": "#fafafa", "foreground": "#101010" } } ] }
            """;

        var theme = ThemeImporter.FromVsCode(Json, "t.json");

        Assert.That(theme.GetColor(ThemeRole.Background), Is.EqualTo(0xFAFAFAFFu), "theme.GetColor(ThemeRole.Background) should equal 0xFAFAFAFFu.");
        Assert.That(theme.GetColor(ThemeRole.Foreground), Is.EqualTo(0x101010FFu), "theme.GetColor(ThemeRole.Foreground) should equal 0x101010FFu.");
        Assert.That(theme.IsDark, Is.False, "A light background makes the theme light when the file doesn't say.");
    }

    /// <summary>
    ///   Verifies functionality of the FromVsCode method.
    /// </summary>
    ///
    [Test]
    public void FromVsCodeRejectsThemeWithoutEditorColors()
    {
        Assert.That(() => ThemeImporter.FromVsCode("""{ "tokenColors": [] }""", "t.json"), Throws.TypeOf<InvalidDataException>(), "A theme without editor colors should be rejected.");
    }

    /// <summary>
    ///   Verifies functionality of the FromZed method.
    /// </summary>
    ///
    [Test]
    public void FromZedFallsBackToParentCaptures()
    {
        const string Json = """
            {
              "themes": [
                { "name": "Other", "appearance": "light", "style": { "background": "#ffffff", "text": "#000000" } },
                {
                  "name": "Jesse",
                  "appearance": "dark",
                  "style": {
                    "editor.background": "#181818",
                    "editor.foreground": "#cccccc",
                    "syntax": { "string": { "color": "#844646" }, "title": { "color": "#8080c0ff" } }
                  }
                }
              ]
            }
            """;

        var theme = ThemeImporter.FromZed(Json, "Jesse", "jesse.json");

        Assert.That(theme.IsDark, Is.True, "theme.IsDark should be true.");
        Assert.That(theme.GetColor(ThemeRole.StringEscape), Is.EqualTo(0x844646FFu), "string.escape falls back to string.");
        Assert.That(theme.GetColor(ThemeRole.Heading), Is.EqualTo(0x8080C0FFu), "theme.GetColor(ThemeRole.Heading) should equal 0x8080C0FFu.");
    }

    /// <summary>
    ///   Verifies functionality of the FromZed method.
    /// </summary>
    ///
    [Test]
    public void FromZedRejectsUnknownThemeName()
    {
        Assert.That(() => ThemeImporter.FromZed("""{ "themes": [] }""", "Missing", "x.json"), Throws.TypeOf<InvalidDataException>(), "An unknown Zed theme should be rejected.");
    }

    /// <summary>
    ///   Verifies functionality of the FindVsCodeTheme method.
    /// </summary>
    ///
    [Test]
    public void FindVsCodeThemeFindsExtensionTheme()
    {
        using var folder = new TemporaryFolder();
        Write(folder, @"appdata\Code\User\settings.json", """{ "workbench.colorTheme": "Jesse", }""");
        Write(folder, @"profile\.vscode\extensions\theme-jesse\package.json", """
            { "contributes": { "themes": [ { "label": "Jesse", "uiTheme": "vs-dark", "path": "./themes/jesse.json" } ] } }
            """);

        var (path, isDark) = ThemeImporter.FindVsCodeTheme(folder.Combine("appdata"), folder.Combine("profile"));

        Assert.That(path, Is.EqualTo(folder.Combine(@"profile\.vscode\extensions\theme-jesse\themes\jesse.json")), "path should equal folder.Combine(@\"profile\\.vscode\\extensions\\theme-jesse\\themes\\jesse.json\").");
        Assert.That(isDark, Is.True, "isDark should be true.");
    }

    /// <summary>
    ///   Verifies functionality of the FindVsCodeTheme method.
    /// </summary>
    ///
    [Test]
    public void FindVsCodeThemeRefusesPathsOutsideTheExtension()
    {
        using var folder = new TemporaryFolder();
        Write(folder, @"appdata\Code\User\settings.json", """{ "workbench.colorTheme": "Jesse" }""");
        Write(folder, @"profile\.vscode\extensions\theme-jesse\package.json", """
            { "contributes": { "themes": [ { "label": "Jesse", "path": "../../../secret.json" } ] } }
            """);

        // An extension manifest cannot redirect the importer outside its own folder.
        Assert.That(() => ThemeImporter.FindVsCodeTheme(folder.Combine("appdata"), folder.Combine("profile")), Throws.TypeOf<FileNotFoundException>(), "A path outside the extension should not resolve to a theme.");
    }

    /// <summary>
    ///   Verifies functionality of the FindZedTheme method.
    /// </summary>
    ///
    /// <param name="preferDark">Whether the system prefers the dark appearance.</param>
    /// <param name="expected">The expected result.</param>
    ///
    [TestCase(true, "Night")]
    [TestCase(false, "Day")]
    public void FindZedThemeFollowsTheSystemWhenSettingsNameBothModes(bool preferDark, string expected)
    {
        using var folder = new TemporaryFolder();
        Write(folder, @"Zed\settings.json", """{ "theme": { "mode": "system", "light": "Day", "dark": "Night" } }""");
        Write(folder, @"Zed\themes\pair.json", """{ "themes": [ { "name": "Day" }, { "name": "Night" } ] }""");

        var (path, name) = ThemeImporter.FindZedTheme(folder.Path, preferDark);

        Assert.That(name, Is.EqualTo(expected), "name should equal expected.");
        Assert.That(path, Is.EqualTo(folder.Combine(@"Zed\themes\pair.json")), "path should equal folder.Combine(@\"Zed\\themes\\pair.json\").");
    }

    /// <summary>
    ///   Verifies functionality of the FromFile method.
    /// </summary>
    ///
    [Test]
    public void FromFileImportsEveryThemeInAZedFamily()
    {
        const string Json = """
            {
              "themes": [
                { "name": "Day", "appearance": "light", "style": { "background": "#ffffff", "text": "#000000" } },
                { "name": "Night", "appearance": "dark", "style": { "background": "#000000", "text": "#ffffff" } },
                { "name": "Broken", "style": { } }
              ]
            }
            """;

        var themes = ThemeImporter.FromFile(Json, "pair.json");

        // One malformed variant must not prevent the valid family members from being imported.
        Assert.That(themes, Has.Count.EqualTo(2), "Both valid themes should be imported.");
        Assert.That(themes[0].Name, Is.EqualTo("Day"), "themes[0].Name should equal \"Day\".");
        Assert.That(themes[1].Name, Is.EqualTo("Night"), "themes[1].Name should equal \"Night\".");
        Assert.That(themes.Select(theme => theme.Source), Has.All.EqualTo("Zed"), "Both themes should identify Zed as their source.");
    }

    /// <summary>
    ///   Verifies functionality of the FromFile method.
    /// </summary>
    ///
    [Test]
    public void FromFileReadsOtherFilesAsVsCodeThemes()
    {
        var themes = ThemeImporter.FromFile("""{ "name": "Plain", "colors": { "editor.background": "#101010", "editor.foreground": "#eeeeee" } }""", "plain.json");

        Assert.That(themes, Has.Count.EqualTo(1), "A VS Code file should import one theme.");
        Assert.That(themes[0].Name, Is.EqualTo("Plain"), "themes[0].Name should equal \"Plain\".");
        Assert.That(themes[0].Source, Is.EqualTo("VS Code"), "themes[0].Source should equal \"VS Code\".");
    }

    /// <summary>
    ///   Verifies functionality of the FromFile method.
    /// </summary>
    ///
    /// <param name="json">The theme file content to import.</param>
    ///
    [TestCase("[]")]
    [TestCase("""{ "themes": [ { "name": "Broken", "style": { } } ] }""")]
    public void FromFileRejectsFilesWithoutAReadableTheme(string json)
    {
        Assert.That(() => ThemeImporter.FromFile(json, "x.json"), Throws.TypeOf<InvalidDataException>(), "A file without a readable theme should be rejected.");
    }

    /// <summary>
    ///   Writes a theme fixture under the temporary test folder.
    /// </summary>
    ///
    /// <param name="folder">The folder containing the fixture.</param>
    /// <param name="relative">The fixture path relative to the folder.</param>
    /// <param name="text">The fixture content.</param>
    ///
    private static void Write(TemporaryFolder folder, string relative, string text)
    {
        var path = folder.Combine(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    /// <summary>
    ///   Owns a temporary folder used for editor theme discovery fixtures.
    /// </summary>
    ///
    private sealed class TemporaryFolder : IDisposable
    {
        /// <summary>
        ///   Creates an empty temporary folder.
        /// </summary>
        ///
        public TemporaryFolder()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "obverse-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        /// <summary>
        ///   Gets the temporary folder path.
        /// </summary>
        ///
        public string Path { get; }

        /// <summary>
        ///   Resolves a fixture path within the temporary folder.
        /// </summary>
        ///
        /// <param name="relative">The path relative to the folder.</param>
        ///
        /// <returns>The combined path.</returns>
        ///
        public string Combine(string relative) => System.IO.Path.Combine(Path, relative);

        /// <summary>
        ///   Deletes the folder and its fixtures.
        /// </summary>
        ///
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
