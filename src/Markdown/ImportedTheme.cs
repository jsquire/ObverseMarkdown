using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Squire.Obverse;

/// <summary>
///   A color role that an imported theme can supply.
/// </summary>
///
public enum ThemeRole
{
    /// <summary>The editor and code block background.</summary>
    Background,

    /// <summary>The default text color.</summary>
    Foreground,

    /// <summary>Comments.</summary>
    Comment,

    /// <summary>Numbers, language constants, and other constants.</summary>
    Constant,

    /// <summary>Function and entity names.</summary>
    Function,

    /// <summary>Markup tag names.</summary>
    Tag,

    /// <summary>Keywords and storage types.</summary>
    Keyword,

    /// <summary>Strings.</summary>
    StringLiteral,

    /// <summary>Escape sequences in strings and regular expressions.</summary>
    StringEscape,

    /// <summary>Variables and parameters.</summary>
    Variable,

    /// <summary>Invalid or deprecated code.</summary>
    Invalid,

    /// <summary>Markdown headings.</summary>
    Heading,

    /// <summary>Markdown inline code and code blocks.</summary>
    InlineCode,

    /// <summary>Markdown link text and destinations.</summary>
    Link,

    /// <summary>Markdown list markers.</summary>
    ListMarker,

    /// <summary>Markdown block quotes.</summary>
    Quote,
}

/// <summary>
///   Editor and code highlighting colors imported from another editor's theme. Colors are held as parsed
///   <c>0xRRGGBBAA</c> values and only ever written back out as <c>#rrggbbaa</c>, so theme text can't reach CSS.
/// </summary>
///
public sealed class ImportedTheme
{
    private const int FileIdSuffixLength = 4;
    private const int MaximumNameLength = 100;
    private const int MaximumFileBytes = 64 * 1024;

    /// <summary>The longest saved theme file name, without extension.</summary>
    public const int MaximumFileIdLength = 64;

    private static readonly JsonDocumentOptions ReadOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
        MaxDepth = 64,
    };

    private readonly Dictionary<ThemeRole, uint> _colors;

    /// <summary>
    ///   Initializes a new instance of the <see cref="ImportedTheme" /> class.
    /// </summary>
    ///
    /// <param name="name">The theme's display name.</param>
    /// <param name="source">Where the theme came from, such as <c>VS Code</c> or <c>Zed</c>.</param>
    /// <param name="sourcePath">The full path of the theme file it was imported from.</param>
    /// <param name="isDark"><c>true</c> if the theme has a dark background; otherwise, <c>false</c>.</param>
    /// <param name="colors">The colors by role, as <c>0xRRGGBBAA</c>. Background and foreground are required.</param>
    ///
    /// <exception cref="InvalidDataException">The background or foreground color is missing.</exception>
    ///
    public ImportedTheme(string name, string source, string sourcePath, bool isDark, IReadOnlyDictionary<ThemeRole, uint> colors)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(sourcePath);
        ArgumentNullException.ThrowIfNull(colors);

        if (!colors.ContainsKey(ThemeRole.Background) || !colors.ContainsKey(ThemeRole.Foreground))
        {
            throw new InvalidDataException("The theme has no editor background or foreground color.");
        }

        Name = CleanText(name, MaximumNameLength) is { Length: > 0 } cleaned ? cleaned : "Imported theme";
        Source = CleanText(source, MaximumNameLength);
        SourcePath = CleanText(sourcePath, 1024);
        IsDark = isDark;
        _colors = colors.Where(pair => Enum.IsDefined(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value);
    }

    /// <summary>Gets the theme's display name.</summary>
    public string Name { get; }

    /// <summary>Gets where the theme came from.</summary>
    public string Source { get; }

    /// <summary>Gets the full path of the theme file it was imported from.</summary>
    public string SourcePath { get; }

    /// <summary>Gets a value indicating whether the theme has a dark background.</summary>
    public bool IsDark { get; }

    /// <summary>
    ///   Gets the color for a role, falling back to the foreground color when the theme doesn't define it.
    /// </summary>
    ///
    /// <param name="role">The role.</param>
    ///
    /// <returns>The color as <c>0xRRGGBBAA</c>.</returns>
    ///
    public uint GetColor(ThemeRole role) => _colors.TryGetValue(role, out var color) ? color : _colors[ThemeRole.Foreground];

    /// <summary>
    ///   Determines whether the theme defines a role itself.
    /// </summary>
    ///
    /// <param name="role">The role.</param>
    ///
    /// <returns><c>true</c> if the theme defines the role; otherwise, <c>false</c>.</returns>
    ///
    public bool HasColor(ThemeRole role) => _colors.ContainsKey(role);

    /// <summary>
    ///   Parses a CSS hex color. Only <c>#rgb</c>, <c>#rgba</c>, <c>#rrggbb</c>, and <c>#rrggbbaa</c> are accepted.
    /// </summary>
    ///
    /// <param name="value">The text to parse.</param>
    /// <param name="color">The color as <c>0xRRGGBBAA</c>, when parsing succeeds.</param>
    ///
    /// <returns><c>true</c> if the text is a valid color; otherwise, <c>false</c>.</returns>
    ///
    public static bool TryParseColor(string? value, out uint color)
    {
        color = 0;

        if (value is not ['#', .. var hex] || hex.Length is not (3 or 4 or 6 or 8) || !hex.All(char.IsAsciiHexDigit))
        {
            return false;
        }

        if (hex.Length <= 4)
        {
            var expanded = new StringBuilder(8);

            foreach (var digit in hex)
            {
                expanded.Append(digit).Append(digit);
            }

            hex = expanded.ToString();
        }

        if (hex.Length == 6)
        {
            hex += "ff";
        }

        color = uint.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return true;
    }

    /// <summary>
    ///   Formats a color as <c>#rrggbbaa</c>.
    /// </summary>
    ///
    /// <param name="color">The color as <c>0xRRGGBBAA</c>.</param>
    ///
    /// <returns>The formatted color.</returns>
    ///
    public static string FormatColor(uint color) => "#" + color.ToString("x8", CultureInfo.InvariantCulture);

    /// <summary>
    ///   Builds a file name, without extension, for a saved theme. Only lowercase ASCII letters, digits, and single
    ///   hyphens are used, so the result can't name another folder or a reserved device.
    /// </summary>
    ///
    /// <param name="name">The theme's display name.</param>
    ///
    /// <returns>The file name, or <c>theme</c> when the name has no usable characters.</returns>
    ///
    public static string ToFileId(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        var id = new StringBuilder(MaximumFileIdLength);

        foreach (var character in name)
        {
            if (id.Length >= MaximumFileIdLength - FileIdSuffixLength)
            {
                break;
            }

            if (char.IsAsciiLetterOrDigit(character))
            {
                id.Append(char.ToLowerInvariant(character));
            }
            else if (id.Length > 0 && id[^1] != '-')
            {
                id.Append('-');
            }
        }

        var result = id.ToString().TrimEnd('-');

        // Windows reserves device names such as "con" and "nul" in every folder, with or without an extension.
        return result.Length == 0 || IsReservedDeviceName(result) ? "theme" + (result.Length == 0 ? string.Empty : "-" + result) : result;
    }

    /// <summary>
    ///   Determines whether text is a saved theme file name that <see cref="ToFileId" /> could have produced, with an
    ///   optional numeric suffix such as <c>-2</c>.
    /// </summary>
    ///
    /// <param name="id">The text to check.</param>
    ///
    /// <returns><c>true</c> if the text is a valid theme file name; otherwise, <c>false</c>.</returns>
    ///
    public static bool IsValidFileId(string? id) =>
        id is { Length: > 0 and <= MaximumFileIdLength }
        && id[0] != '-'
        && id[^1] != '-'
        && !id.Contains("--", StringComparison.Ordinal)
        && id.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character == '-')
        && !IsReservedDeviceName(id);

    /// <summary>
    ///   Reads a theme saved by <see cref="ToJson" />. Every color is parsed again, so an edited file can't inject CSS.
    /// </summary>
    ///
    /// <param name="json">The saved theme.</param>
    ///
    /// <returns>The theme.</returns>
    ///
    /// <exception cref="InvalidDataException">The file is not a valid saved theme.</exception>
    ///
    public static ImportedTheme Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        if (json.Length > MaximumFileBytes)
        {
            throw new InvalidDataException("The theme file is too large.");
        }

        try
        {
            using var document = JsonDocument.Parse(json, ReadOptions);
            var root = document.RootElement;
            var colors = new Dictionary<ThemeRole, uint>();

            if (root.TryGetProperty("colors", out var colorsElement) && colorsElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in colorsElement.EnumerateObject())
                {
                    if (Enum.TryParse<ThemeRole>(property.Name, ignoreCase: true, out var role)
                        && Enum.IsDefined(role)
                        && property.Value.ValueKind == JsonValueKind.String
                        && TryParseColor(property.Value.GetString(), out var color))
                    {
                        colors[role] = color;
                    }
                }
            }

            return new ImportedTheme(
                GetString(root, "name") ?? string.Empty,
                GetString(root, "source") ?? string.Empty,
                GetString(root, "sourcePath") ?? string.Empty,
                root.TryGetProperty("isDark", out var isDark) && isDark.ValueKind == JsonValueKind.True,
                colors);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("The theme file is not valid JSON.", ex);
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidDataException("The theme file has an unexpected shape.", ex);
        }
    }

    /// <summary>
    ///   Serializes the theme for saving.
    /// </summary>
    ///
    /// <returns>The theme as indented JSON.</returns>
    ///
    public string ToJson()
    {
        var buffer = new ArrayBufferWriter<byte>();

        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("name", Name);
            writer.WriteString("source", Source);
            writer.WriteString("sourcePath", SourcePath);
            writer.WriteBoolean("isDark", IsDark);
            writer.WriteStartObject("colors");

            foreach (var (role, color) in _colors.OrderBy(pair => pair.Key))
            {
                writer.WriteString(JsonNamingPolicy.CamelCase.ConvertName(role.ToString()), FormatColor(color));
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>
    ///   Builds the preview stylesheet that colors code blocks. It overrides github-markdown-css's <c>.pl-*</c>
    ///   rules, so it must load after that stylesheet. Prose styling stays GitHub's.
    /// </summary>
    ///
    /// <returns>The stylesheet.</returns>
    ///
    public string ToPreviewStylesheet()
    {
        var css = new StringBuilder("/* Code colors from the imported theme. */\n");

        AppendRule(css, ".markdown-body pre, .markdown-body .highlight pre", "background-color", ThemeRole.Background, ("color", ThemeRole.Foreground));
        AppendRule(css, ".markdown-body .pl-c, .markdown-body .pl-ba, .markdown-body .pl-sg", "color", ThemeRole.Comment);
        AppendRule(css, ".markdown-body .pl-c1, .markdown-body .pl-s .pl-v, .markdown-body .pl-mdr", "color", ThemeRole.Constant);
        AppendRule(css, ".markdown-body .pl-e, .markdown-body .pl-en", "color", ThemeRole.Function);
        AppendRule(css, ".markdown-body .pl-smi, .markdown-body .pl-s .pl-s1, .markdown-body .pl-mi, .markdown-body .pl-mb", "color", ThemeRole.Foreground);
        AppendRule(css, ".markdown-body .pl-ent", "color", ThemeRole.Tag);
        AppendRule(css, ".markdown-body .pl-k", "color", ThemeRole.Keyword);
        AppendRule(css, ".markdown-body .pl-s, .markdown-body .pl-pds, .markdown-body .pl-s .pl-pse .pl-s1, .markdown-body .pl-sr, .markdown-body .pl-sr .pl-sra, .markdown-body .pl-corl", "color", ThemeRole.StringLiteral);
        AppendRule(css, ".markdown-body .pl-sr .pl-cce, .markdown-body .pl-sr .pl-sre", "color", ThemeRole.StringEscape);
        AppendRule(css, ".markdown-body .pl-v, .markdown-body .pl-smw", "color", ThemeRole.Variable);
        AppendRule(css, ".markdown-body .pl-mh, .markdown-body .pl-mh .pl-en, .markdown-body .pl-ms", "color", ThemeRole.Heading);
        AppendRule(css, ".markdown-body .pl-ml", "color", ThemeRole.ListMarker);

        // GitHub's red is a clearer default than the foreground for invalid code.
        if (HasColor(ThemeRole.Invalid))
        {
            AppendRule(css, ".markdown-body .pl-bu", "color", ThemeRole.Invalid);
        }

        return css.ToString();
    }

    internal static JsonDocument ParseSource(string json) => JsonDocument.Parse(json, ReadOptions);

    private void AppendRule(StringBuilder css, string selector, string property, ThemeRole role, (string Property, ThemeRole Role)? extra = null)
    {
        css.Append(selector).Append(" { ").Append(property).Append(": ").Append(FormatColor(GetColor(role))).Append(';');

        if (extra is { } more)
        {
            css.Append(' ').Append(more.Property).Append(": ").Append(FormatColor(GetColor(more.Role))).Append(';');
        }

        css.Append(" }\n");
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string CleanText(string text, int maximumLength)
    {
        var cleaned = new string(text.Where(character => !char.IsControl(character)).Take(maximumLength).ToArray());
        return cleaned.Trim();
    }

    private static bool IsReservedDeviceName(string id) =>
        id is "con" or "prn" or "aux" or "nul"
        || (id.Length == 4 && (id.StartsWith("com", StringComparison.Ordinal) || id.StartsWith("lpt", StringComparison.Ordinal)) && char.IsAsciiDigit(id[3]));
}
