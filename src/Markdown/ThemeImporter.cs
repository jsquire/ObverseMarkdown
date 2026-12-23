using System.Text.Json;

namespace Squire.Obverse;

/// <summary>
///   Reads VS Code and Zed color theme files and maps them to <see cref="ImportedTheme" />. The mapping is lossy.
///   Each role takes one color from a probe TextMate scope (VS Code) or tree-sitter capture (Zed). Theme files are
///   only read, never written.
/// </summary>
///
public static class ThemeImporter
{
    /// <summary>The largest theme or settings file read, in bytes.</summary>
    public const int MaximumFileBytes = 1024 * 1024;

    private static readonly (ThemeRole Role, string[] Scopes)[] TextMateProbes =
    [
        (ThemeRole.Comment, ["comment.line.double-slash", "comment.block", "comment"]),
        (ThemeRole.Constant, ["constant.language", "constant.numeric.decimal", "constant"]),
        (ThemeRole.Function, ["entity.name.function", "support.function"]),
        (ThemeRole.Tag, ["entity.name.tag"]),
        (ThemeRole.Keyword, ["keyword.control", "storage.type", "keyword"]),
        (ThemeRole.StringLiteral, ["string.quoted.double", "string"]),
        (ThemeRole.StringEscape, ["constant.character.escape"]),
        (ThemeRole.Variable, ["variable.parameter", "variable.other.readwrite", "variable"]),
        (ThemeRole.Invalid, ["invalid.illegal", "invalid"]),
        (ThemeRole.Heading, ["markup.heading.markdown", "entity.name.section.markdown", "markup.heading"]),
        (ThemeRole.InlineCode, ["markup.inline.raw.string.markdown", "markup.inline.raw", "markup.raw"]),
        (ThemeRole.Link, ["markup.underline.link.markdown", "string.other.link.title.markdown", "markup.underline.link"]),
        (ThemeRole.ListMarker, ["punctuation.definition.list.begin.markdown", "markup.list"]),
        (ThemeRole.Quote, ["markup.quote.markdown", "markup.quote"]),
    ];

    private static readonly (ThemeRole Role, string[] Captures)[] ZedProbes =
    [
        (ThemeRole.Comment, ["comment"]),
        (ThemeRole.Constant, ["constant", "number", "boolean"]),
        (ThemeRole.Function, ["function"]),
        (ThemeRole.Tag, ["tag"]),
        (ThemeRole.Keyword, ["keyword"]),
        (ThemeRole.StringLiteral, ["string"]),
        (ThemeRole.StringEscape, ["string.escape"]),
        (ThemeRole.Variable, ["variable.parameter", "variable"]),
        (ThemeRole.Heading, ["title"]),
        (ThemeRole.InlineCode, ["text.literal"]),
        (ThemeRole.Link, ["link_text", "link_uri"]),
        (ThemeRole.ListMarker, ["punctuation.list_marker"]),
    ];

    /// <summary>
    ///   Finds the theme file for VS Code's <c>workbench.colorTheme</c> setting among user-installed extensions.
    ///   VS Code's built-in themes ship inside its install folder and are not supported.
    /// </summary>
    ///
    /// <param name="appData">The roaming application data folder.</param>
    /// <param name="userProfile">The user profile folder.</param>
    ///
    /// <returns>The theme file path and whether the extension declares it dark.</returns>
    ///
    /// <exception cref="FileNotFoundException">The setting or the theme file couldn't be found.</exception>
    ///
    public static (string Path, bool? IsDark) FindVsCodeTheme(string appData, string userProfile)
    {
        ArgumentNullException.ThrowIfNull(appData);
        ArgumentNullException.ThrowIfNull(userProfile);

        var settingsPath = Path.Combine(appData, "Code", "User", "settings.json");
        string? themeName;

        using (var settings = ParseFile(settingsPath))
        {
            themeName = GetString(settings.RootElement, "workbench.colorTheme");
        }

        if (string.IsNullOrWhiteSpace(themeName))
        {
            throw new FileNotFoundException("VS Code's settings don't name a color theme.", settingsPath);
        }

        var extensions = Path.Combine(userProfile, ".vscode", "extensions");

        if (Directory.Exists(extensions))
        {
            foreach (var folder in Directory.EnumerateDirectories(extensions))
            {
                var manifest = Path.Combine(folder, "package.json");

                if (!File.Exists(manifest))
                {
                    continue;
                }

                using var package = TryParseFile(manifest);

                if (package is null
                    || !package.RootElement.TryGetProperty("contributes", out var contributes)
                    || !contributes.TryGetProperty("themes", out var themes)
                    || themes.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var theme in themes.EnumerateArray())
                {
                    if (theme.ValueKind != JsonValueKind.Object
                        || !(themeName == GetString(theme, "id") || themeName == GetString(theme, "label"))
                        || GetString(theme, "path") is not { } relative)
                    {
                        continue;
                    }

                    // The theme path comes from the extension, so it must stay inside the extension's folder.
                    var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
                    var path = Path.GetFullPath(Path.Combine(root, relative));

                    if (path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    {
                        bool? isDark = GetString(theme, "uiTheme") switch
                        {
                            "vs" or "hc-light" => false,
                            "vs-dark" or "hc-black" => true,
                            _ => null,
                        };

                        return (path, isDark);
                    }
                }
            }
        }

        throw new FileNotFoundException($"The VS Code theme \"{themeName}\" isn't in a user-installed extension. Built-in themes aren't supported.");
    }

    /// <summary>
    ///   Finds the theme file for Zed's <c>theme</c> setting in Zed's user themes folder. Zed's built-in themes
    ///   are not files and are not supported.
    /// </summary>
    ///
    /// <param name="appData">The roaming application data folder.</param>
    /// <param name="preferDark">Which theme to pick when the setting names one for each mode and follows the system.</param>
    ///
    /// <returns>The theme file path and the theme's name within it.</returns>
    ///
    /// <exception cref="FileNotFoundException">The setting or the theme file couldn't be found.</exception>
    ///
    public static (string Path, string ThemeName) FindZedTheme(string appData, bool preferDark)
    {
        ArgumentNullException.ThrowIfNull(appData);

        var zed = Path.Combine(appData, "Zed");
        var settingsPath = Path.Combine(zed, "settings.json");
        string? themeName;

        using (var settings = ParseFile(settingsPath))
        {
            themeName = settings.RootElement.TryGetProperty("theme", out var theme) ? theme.ValueKind switch
            {
                JsonValueKind.String => theme.GetString(),
                JsonValueKind.Object => (GetString(theme, "mode") switch
                {
                    "light" => false,
                    "dark" => true,
                    _ => preferDark,
                }) ? GetString(theme, "dark") : GetString(theme, "light"),
                _ => null,
            } : null;
        }

        if (string.IsNullOrWhiteSpace(themeName))
        {
            throw new FileNotFoundException("Zed's settings don't name a theme.", settingsPath);
        }

        var themes = Path.Combine(zed, "themes");

        if (Directory.Exists(themes))
        {
            foreach (var file in Directory.EnumerateFiles(themes, "*.json"))
            {
                using var family = TryParseFile(file);

                if (family is not null && FindZedVariant(family.RootElement, themeName) is not null)
                {
                    return (file, themeName);
                }
            }
        }

        throw new FileNotFoundException($"The Zed theme \"{themeName}\" isn't in Zed's themes folder. Built-in themes aren't supported.");
    }

    /// <summary>
    ///   Imports a VS Code color theme. Themes that use <c>include</c> or an external <c>tokenColors</c> file are
    ///   read without those parts.
    /// </summary>
    ///
    /// <param name="json">The theme file text, which may contain comments and trailing commas.</param>
    /// <param name="sourcePath">The theme file path, recorded with the result.</param>
    /// <param name="isDarkHint">Whether the extension declares the theme dark, or <c>null</c> if unknown.</param>
    ///
    /// <returns>The imported theme.</returns>
    ///
    /// <exception cref="InvalidDataException">The theme can't be read.</exception>
    ///
    public static ImportedTheme FromVsCode(string json, string sourcePath, bool? isDarkHint = null)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(sourcePath);

        using var document = ParseText(json);
        var root = document.RootElement;
        var colors = new Dictionary<ThemeRole, uint>();
        var rules = new List<(string Selector, uint Color)>();
        uint? defaultForeground = null;
        uint? defaultBackground = null;

        if (root.TryGetProperty("tokenColors", out var tokenColors) && tokenColors.ValueKind == JsonValueKind.Array)
        {
            foreach (var rule in tokenColors.EnumerateArray())
            {
                if (rule.ValueKind != JsonValueKind.Object
                    || !rule.TryGetProperty("settings", out var settings)
                    || settings.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var hasColor = ImportedTheme.TryParseColor(GetString(settings, "foreground"), out var color);

                // A rule without a scope holds the defaults in themes converted from TextMate.
                if (!rule.TryGetProperty("scope", out var scope))
                {
                    defaultForeground = hasColor ? color : defaultForeground;
                    defaultBackground = ImportedTheme.TryParseColor(GetString(settings, "background"), out var backgroundColor) ? backgroundColor : defaultBackground;
                    continue;
                }

                if (!hasColor)
                {
                    continue;
                }

                foreach (var selector in GetSelectors(scope))
                {
                    rules.Add((selector, color));
                }
            }
        }

        if (root.TryGetProperty("colors", out var editorColors) && editorColors.ValueKind == JsonValueKind.Object)
        {
            AddColor(colors, ThemeRole.Background, GetString(editorColors, "editor.background"));
            AddColor(colors, ThemeRole.Foreground, GetString(editorColors, "editor.foreground"));
        }

        if (!colors.ContainsKey(ThemeRole.Foreground) && defaultForeground is { } foreground)
        {
            colors[ThemeRole.Foreground] = foreground;
        }

        if (!colors.ContainsKey(ThemeRole.Background) && defaultBackground is { } background)
        {
            colors[ThemeRole.Background] = background;
        }

        foreach (var (role, scopes) in TextMateProbes)
        {
            foreach (var scope in scopes)
            {
                if (MatchTextMate(rules, scope) is { } color)
                {
                    colors[role] = color;
                    break;
                }
            }
        }

        var isDark = GetString(root, "type") switch
        {
            "dark" or "hc" or "hcDark" or "hc-black" => true,
            "light" or "hcLight" or "hc-light" => false,
            _ => isDarkHint,
        };

        return Complete(GetString(root, "name") ?? Path.GetFileNameWithoutExtension(sourcePath), "VS Code", sourcePath, isDark, colors);
    }

    /// <summary>
    ///   Imports one theme from a Zed theme family file.
    /// </summary>
    ///
    /// <param name="json">The theme family file text.</param>
    /// <param name="themeName">The name of the theme within the family.</param>
    /// <param name="sourcePath">The theme file path, recorded with the result.</param>
    ///
    /// <returns>The imported theme.</returns>
    ///
    /// <exception cref="InvalidDataException">The theme can't be read or isn't in the file.</exception>
    ///
    public static ImportedTheme FromZed(string json, string themeName, string sourcePath)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(themeName);
        ArgumentNullException.ThrowIfNull(sourcePath);

        using var document = ParseText(json);

        if (FindZedVariant(document.RootElement, themeName) is not { } theme)
        {
            throw new InvalidDataException($"The theme \"{themeName}\" isn't in the file.");
        }

        return FromZedVariant(theme, themeName, sourcePath);
    }

    /// <summary>
    ///   Imports every theme in a theme file. A file with a <c>themes</c> array is read as a Zed theme family, and
    ///   anything else as a VS Code color theme.
    /// </summary>
    ///
    /// <param name="json">The theme file text, which may contain comments and trailing commas.</param>
    /// <param name="sourcePath">The theme file path, recorded with each result.</param>
    ///
    /// <returns>The imported themes, in file order.</returns>
    ///
    /// <exception cref="InvalidDataException">The file holds no theme that can be read.</exception>
    ///
    public static IReadOnlyList<ImportedTheme> FromFile(string json, string sourcePath)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(sourcePath);

        using var document = ParseText(json);
        var root = document.RootElement;

        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("The file is not a VS Code or Zed theme.");
        }

        if (!root.TryGetProperty("themes", out var variants) || variants.ValueKind != JsonValueKind.Array)
        {
            return [FromVsCode(json, sourcePath)];
        }

        var themes = new List<ImportedTheme>();
        InvalidDataException? firstError = null;

        foreach (var variant in variants.EnumerateArray())
        {
            if (GetString(variant, "name") is not { Length: > 0 } name)
            {
                continue;
            }

            try
            {
                themes.Add(FromZedVariant(variant, name, sourcePath));
            }
            catch (InvalidDataException ex)
            {
                firstError ??= ex;
            }
        }

        return themes.Count > 0 ? themes : throw firstError ?? new InvalidDataException("The Zed theme file has no themes.");
    }

    /// <summary>
    ///   Reads a theme or settings file, refusing files larger than <see cref="MaximumFileBytes" />.
    /// </summary>
    ///
    /// <param name="path">The file path.</param>
    ///
    /// <returns>The file text.</returns>
    ///
    /// <exception cref="InvalidDataException">The file is too large.</exception>
    ///
    public static string ReadFile(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (new FileInfo(path).Length > MaximumFileBytes)
        {
            throw new InvalidDataException($"{path} is larger than {MaximumFileBytes / 1024} KB.");
        }

        return File.ReadAllText(path);
    }

    private static ImportedTheme FromZedVariant(JsonElement theme, string themeName, string sourcePath)
    {
        if (!theme.TryGetProperty("style", out var style) || style.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException($"The theme \"{themeName}\" has no style.");
        }

        var colors = new Dictionary<ThemeRole, uint>();
        AddColor(colors, ThemeRole.Background, GetString(style, "editor.background") ?? GetString(style, "background"));
        AddColor(colors, ThemeRole.Foreground, GetString(style, "editor.foreground") ?? GetString(style, "text"));

        if (style.TryGetProperty("syntax", out var syntax) && syntax.ValueKind == JsonValueKind.Object)
        {
            foreach (var (role, captures) in ZedProbes)
            {
                foreach (var capture in captures)
                {
                    if (MatchZed(syntax, capture) is { } color)
                    {
                        colors[role] = color;
                        break;
                    }
                }
            }
        }

        bool? isDark = GetString(theme, "appearance") switch
        {
            "dark" => true,
            "light" => false,
            _ => null,
        };

        return Complete(themeName, "Zed", sourcePath, isDark, colors);
    }

    private static ImportedTheme Complete(string name, string source, string sourcePath, bool? isDark, Dictionary<ThemeRole, uint> colors)
    {
        if (!colors.TryGetValue(ThemeRole.Background, out var background) || !colors.ContainsKey(ThemeRole.Foreground))
        {
            throw new InvalidDataException("The theme has no editor background or foreground color.");
        }

        return new ImportedTheme(name, source, sourcePath, isDark ?? IsDarkColor(background), colors);
    }

    private static bool IsDarkColor(uint rgba)
    {
        var red = (rgba >> 24) & 0xFF;
        var green = (rgba >> 16) & 0xFF;
        var blue = (rgba >> 8) & 0xFF;

        return (0.299 * red) + (0.587 * green) + (0.114 * blue) < 128;
    }

    private static IEnumerable<string> GetSelectors(JsonElement scope)
    {
        var values = scope.ValueKind switch
        {
            JsonValueKind.String => scope.GetString()!.Split(','),
            JsonValueKind.Array => scope.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString()!),
            _ => [],
        };

        // Descendant and exclusion selectors depend on context that a single probe scope doesn't have.
        return values.Select(value => value.Trim()).Where(value => value.Length > 0 && !value.Any(char.IsWhiteSpace) && !value.StartsWith('-'));
    }

    private static uint? MatchTextMate(List<(string Selector, uint Color)> rules, string scope)
    {
        uint? best = null;
        var bestLength = -1;

        // A selector matches the scope itself or any scope below it. The longest selector wins, and later rules win ties.
        foreach (var (selector, color) in rules)
        {
            var matches = scope == selector || (scope.StartsWith(selector, StringComparison.Ordinal) && scope[selector.Length] == '.');

            if (matches && selector.Length >= bestLength)
            {
                best = color;
                bestLength = selector.Length;
            }
        }

        return best;
    }

    private static uint? MatchZed(JsonElement syntax, string capture)
    {
        // Zed falls back from a capture such as string.escape to its parent, string.
        for (var name = capture; name.Length > 0; name = name.Contains('.', StringComparison.Ordinal) ? name[..name.LastIndexOf('.')] : string.Empty)
        {
            if (syntax.TryGetProperty(name, out var entry)
                && entry.ValueKind == JsonValueKind.Object
                && ImportedTheme.TryParseColor(GetString(entry, "color"), out var color))
            {
                return color;
            }
        }

        return null;
    }

    private static JsonElement? FindZedVariant(JsonElement family, string themeName)
    {
        if (family.ValueKind != JsonValueKind.Object
            || !family.TryGetProperty("themes", out var themes)
            || themes.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var theme in themes.EnumerateArray())
        {
            if (theme.ValueKind == JsonValueKind.Object && GetString(theme, "name") == themeName)
            {
                return theme;
            }
        }

        return null;
    }

    private static void AddColor(Dictionary<ThemeRole, uint> colors, ThemeRole role, string? value)
    {
        if (ImportedTheme.TryParseColor(value, out var color))
        {
            colors[role] = color;
        }
    }

    private static string? GetString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static JsonDocument ParseFile(string path) => ParseText(ReadFile(path));

    private static JsonDocument? TryParseFile(string path)
    {
        try
        {
            return ParseFile(path);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static JsonDocument ParseText(string json)
    {
        try
        {
            return ImportedTheme.ParseSource(json);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("The file is not valid JSON.", ex);
        }
    }
}
