using System.Globalization;

namespace Squire.Obverse.App;

/// <summary>
///   Keeps imported themes in the settings folder, one validated file per theme. Importing a theme with the same
///   name again replaces its file. Removing a file from the folder removes the theme.
/// </summary>
///
internal static class ImportedThemeStore
{
    private const string Extension = ".json";
    private const int MaximumFileBytes = 128 * 1024;
    private const int MaximumThemes = 500;
    private const int MaximumNameSuffix = 999;

    /// <summary>Gets the folder that holds the imported themes.</summary>
    public static string DirectoryPath { get; } = Path.Combine(AppSettings.DataDirectory, "themes");

    /// <summary>
    ///   Gets a stamp that changes when a theme is added, replaced, or removed, so callers can tell when another
    ///   window or the user changed the folder.
    /// </summary>
    ///
    /// <returns>The stamp, which is empty when there are no themes.</returns>
    ///
    public static string GetStamp()
    {
        try
        {
            var folder = new DirectoryInfo(DirectoryPath);

            if (!folder.Exists)
            {
                return string.Empty;
            }

            var count = 0;
            var latest = folder.LastWriteTimeUtc.Ticks;

            foreach (var file in folder.EnumerateFiles("*" + Extension))
            {
                count++;
                latest = Math.Max(latest, file.LastWriteTimeUtc.Ticks);
            }

            return string.Create(CultureInfo.InvariantCulture, $"{count}:{latest}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }

    /// <summary>
    ///   Loads every readable theme, sorted by name. Files that are not valid saved themes are skipped.
    /// </summary>
    ///
    /// <returns>The themes with their identifiers.</returns>
    ///
    public static IReadOnlyList<(string Id, ImportedTheme Theme)> LoadAll()
    {
        var themes = new List<(string Id, ImportedTheme Theme)>();

        try
        {
            if (!Directory.Exists(DirectoryPath))
            {
                return themes;
            }

            foreach (var path in Directory.EnumerateFiles(DirectoryPath, "*" + Extension).Take(MaximumThemes))
            {
                var id = Path.GetFileNameWithoutExtension(path);

                if (ImportedTheme.IsValidFileId(id) && TryLoadPath(path) is { } theme)
                {
                    themes.Add((id, theme));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A folder that can't be listed behaves like an empty one.
        }

        themes.Sort((left, right) => StringComparer.CurrentCultureIgnoreCase.Compare(left.Theme.Name, right.Theme.Name));
        return themes;
    }

    /// <summary>
    ///   Loads one theme. Every color is validated again, so an edited file can't inject CSS.
    /// </summary>
    ///
    /// <param name="id">The theme identifier, which is its file name without extension.</param>
    ///
    /// <returns>The theme, or <c>null</c> when the identifier is invalid or the file is missing or can't be read.</returns>
    ///
    public static ImportedTheme? TryLoad(string id) =>
        ImportedTheme.IsValidFileId(id) ? TryLoadPath(GetPath(id)) : null;

    /// <summary>
    ///   Saves a theme. A saved theme with the same name is replaced. Otherwise the theme gets a new file.
    /// </summary>
    ///
    /// <param name="theme">The theme.</param>
    ///
    /// <returns>The theme identifier.</returns>
    ///
    /// <exception cref="IOException">The theme can't be written.</exception>
    ///
    public static string Save(ImportedTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);

        Directory.CreateDirectory(DirectoryPath);
        var baseId = ImportedTheme.ToFileId(theme.Name);

        for (var suffix = 1; suffix <= MaximumNameSuffix; suffix++)
        {
            var id = suffix == 1 ? baseId : string.Create(CultureInfo.InvariantCulture, $"{baseId}-{suffix}");
            var path = GetPath(id);

            // Different themes can share a file name, such as "Night Owl" and "night-owl", or the same name from
            // VS Code and Zed, so only a matching name and source replaces.
            if (File.Exists(path) && !IsSameTheme(TryLoadPath(path), theme))
            {
                continue;
            }

            var temporary = path + ".tmp";
            File.WriteAllText(temporary, theme.ToJson());
            File.Move(temporary, path, overwrite: true);
            return id;
        }

        throw new IOException($"Too many saved themes have file names like \"{baseId}\".");
    }

    private static string GetPath(string id) => Path.Combine(DirectoryPath, id + Extension);

    private static bool IsSameTheme(ImportedTheme? existing, ImportedTheme theme) =>
        existing is not null
        && string.Equals(existing.Name, theme.Name, StringComparison.OrdinalIgnoreCase)
        && string.Equals(existing.Source, theme.Source, StringComparison.OrdinalIgnoreCase);

    private static ImportedTheme? TryLoadPath(string path)
    {
        try
        {
            // Saved themes are small, so a large file in the folder is skipped without reading it.
            return new FileInfo(path) is { Exists: true, Length: <= MaximumFileBytes } ? ImportedTheme.Parse(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }
}
