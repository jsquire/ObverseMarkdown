using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Squire.Obverse.App;

/// <summary>
///   User settings stored as JSON under the local application data folder.
/// </summary>
///
internal sealed partial class AppSettings
{
    private const int MaximumRecentFiles = 10;
    private static readonly Lock SyncRoot = new();
    private static AppSettings? _current;

    /// <summary>The <see cref="Theme" /> prefix for an imported theme, followed by its identifier.</summary>
    public const string ImportedThemePrefix = "Imported:";

    /// <summary>Gets the shared settings, loading them on first use.</summary>
    public static AppSettings Current
    {
        get
        {
            lock (SyncRoot)
            {
                return _current ??= Load();
            }
        }
    }

    /// <summary>Gets the folder that holds settings and the preview profile.</summary>
    public static string DataDirectory { get; } =
        Environment.GetEnvironmentVariable("OBVERSE_DATA_DIR") is { Length: > 0 } overridden
            ? overridden
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ObverseMarkdown");

    /// <summary>
    ///   Gets or sets the theme. One of <c>System</c>, <c>Light</c>, <c>Dark</c>, or <see cref="ImportedThemePrefix" />
    ///   followed by an imported theme's identifier.
    /// </summary>
    public string Theme { get; set; } = "System";

    /// <summary>Gets or sets the editor font size, in pixels, at 100% zoom.</summary>
    public double FontSize { get; set; } = 17;

    /// <summary>Gets or sets whether the editor wraps long lines.</summary>
    public bool WordWrap { get; set; } = true;

    /// <summary>Gets or sets whether spell check is on.</summary>
    public bool SpellCheck { get; set; } = true;

    /// <summary>Gets or sets whether remote images may load at all.</summary>
    public bool LoadRemoteImages { get; set; } = true;

    /// <summary>Gets or sets remote image hosts allowed for every document.</summary>
    public List<string> AlwaysAllowedImageHosts { get; set; } = [];

    /// <summary>Gets or sets remote image hosts allowed per document, keyed by full path.</summary>
    public Dictionary<string, List<string>> DocumentImageHosts { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets recently opened files, most recent first.</summary>
    public List<string> RecentFiles { get; set; } = [];

    /// <summary>Gets or sets the last closed window's placement.</summary>
    public WindowPlacement? WindowPlacement { get; set; }

    /// <summary>
    ///   Records a file as most recently used.
    /// </summary>
    ///
    /// <param name="path">The full path.</param>
    ///
    public void AddRecentFile(string path)
    {
        RecentFiles.RemoveAll(existing => string.Equals(existing, path, StringComparison.OrdinalIgnoreCase));
        RecentFiles.Insert(0, path);

        if (RecentFiles.Count > MaximumRecentFiles)
        {
            RecentFiles.RemoveRange(MaximumRecentFiles, RecentFiles.Count - MaximumRecentFiles);
        }
    }

    /// <summary>
    ///   Returns whether a remote image host is allowed for a document.
    /// </summary>
    ///
    /// <param name="host">The normalized host.</param>
    /// <param name="documentPath">The document's full path, or <c>null</c> if unsaved.</param>
    ///
    /// <returns><c>true</c> if the host was approved.</returns>
    ///
    public bool IsImageHostAllowed(string host, string? documentPath) =>
        AlwaysAllowedImageHosts.Contains(host)
        || (documentPath is not null && DocumentImageHosts.TryGetValue(documentPath, out var hosts) && hosts.Contains(host));

    /// <summary>
    ///   Writes the settings to disk. Failures are ignored so a read-only profile never blocks editing.
    /// </summary>
    ///
    public void Save()
    {
        lock (SyncRoot)
        {
            try
            {
                Directory.CreateDirectory(DataDirectory);
                var path = Path.Combine(DataDirectory, "settings.json");
                var temporary = path + ".tmp";
                File.WriteAllText(temporary, JsonSerializer.Serialize(this, SettingsJsonContext.Default.AppSettings));
                File.Move(temporary, path, overwrite: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static AppSettings Load()
    {
        AppSettings? settings = null;

        try
        {
            var path = Path.Combine(DataDirectory, "settings.json");

            if (File.Exists(path))
            {
                settings = JsonSerializer.Deserialize(File.ReadAllText(path), SettingsJsonContext.Default.AppSettings);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (JsonException)
        {
        }

        settings ??= new AppSettings();
        settings.Validate();
        return settings;
    }

    private void Validate()
    {
        // Earlier versions kept a single imported theme in themes\imported.json.
        if (Theme == "Imported")
        {
            Theme = ImportedThemePrefix + "imported";
        }

        if (Theme is not ("System" or "Light" or "Dark")
            && !(Theme?.StartsWith(ImportedThemePrefix, StringComparison.Ordinal) == true && ImportedTheme.IsValidFileId(Theme[ImportedThemePrefix.Length..])))
        {
            Theme = "System";
        }

        FontSize = double.IsFinite(FontSize) ? Math.Clamp(FontSize, 8, 72) : 17;
        AlwaysAllowedImageHosts = (AlwaysAllowedImageHosts ?? []).Where(IsValidHost).Distinct(StringComparer.Ordinal).ToList();
        RecentFiles = (RecentFiles ?? []).Where(path => Path.IsPathFullyQualified(path)).Take(MaximumRecentFiles).ToList();

        var documents = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var (path, hosts) in DocumentImageHosts ?? [])
        {
            if (Path.IsPathFullyQualified(path) && hosts is not null)
            {
                documents[path] = hosts.Where(IsValidHost).Distinct(StringComparer.Ordinal).ToList();
            }
        }

        DocumentImageHosts = documents;
    }

    private static bool IsValidHost(string host) => host is not null && HostPattern().IsMatch(host);

    [GeneratedRegex(@"^(?=.{1,253}$)([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z0-9-]{2,63}$")]
    private static partial Regex HostPattern();
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;
