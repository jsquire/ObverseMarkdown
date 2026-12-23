using System.Runtime.InteropServices;
using Windows.System;
using Windows.UI;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.Storage.Pickers;
namespace Squire.Obverse.App;

/// <summary>
///   Built-in and imported themes.
/// </summary>
///
public sealed partial class MainWindow
{
    private const string ThemeStylesheetPath = "/theme.css";

    private static readonly string[] EditorBackgroundKeys =
    [
        "TextControlBackground",
        "TextControlBackgroundPointerOver",
        "TextControlBackgroundFocused",
        "TextControlBorderBrush",
        "TextControlBorderBrushPointerOver",
        "TextControlBorderBrushFocused",
    ];

    private static readonly string[] EditorForegroundKeys =
    [
        "TextControlForeground",
        "TextControlForegroundPointerOver",
        "TextControlForegroundFocused",
    ];

    private readonly Dictionary<SolidColorBrush, Color> _editorBrushDefaults = [];
    private readonly List<RadioMenuFlyoutItem> _importedThemeItems = [];
    private ImportedTheme? _activeImportedTheme;
    private string? _appliedThemeKey;
    private bool _reportedThemeLoadFailure;

    /// <summary>
    ///   Applies the current theme setting and reloads the preview, after the setting or the imported theme changed.
    /// </summary>
    ///
    internal void RefreshTheme()
    {
        ApplyThemeSetting();
        ReloadPreview();
    }

    private void ApplyThemeSetting()
    {
        var themes = ImportedThemeStore.LoadAll();
        var selectedId = _settings.Theme.StartsWith(AppSettings.ImportedThemePrefix, StringComparison.Ordinal)
            ? _settings.Theme[AppSettings.ImportedThemePrefix.Length..]
            : null;

        _activeImportedTheme = null;

        foreach (var (id, theme) in themes)
        {
            if (id == selectedId)
            {
                _activeImportedTheme = theme;
            }
        }

        _appliedThemeKey = GetThemeKey();

        if (selectedId is not null && _activeImportedTheme is null && !_reportedThemeLoadFailure)
        {
            _reportedThemeLoadFailure = true;
            SetStatusMessage("The imported theme could not be loaded, so the system theme is used.", isWarning: true);
        }

        Root.RequestedTheme = _activeImportedTheme is { } imported
            ? (imported.IsDark ? ElementTheme.Dark : ElementTheme.Light)
            : _settings.Theme switch
            {
                "Light" => ElementTheme.Light,
                "Dark" => ElementTheme.Dark,
                _ => ElementTheme.Default,
            };

        ApplyEditorBrushes(_activeImportedTheme);
        BuildImportedThemeItems(themes, selectedId);

        ThemeSystemItem.IsChecked = _settings.Theme == "System" || (selectedId is not null && _activeImportedTheme is null);
        ThemeLightItem.IsChecked = _settings.Theme == "Light";
        ThemeDarkItem.IsChecked = _settings.Theme == "Dark";
        OnActualThemeChanged();
    }

    private void BuildImportedThemeItems(IReadOnlyList<(string Id, ImportedTheme Theme)> themes, string? selectedId)
    {
        foreach (var item in _importedThemeItems)
        {
            ThemeMenu.Items.Remove(item);
        }

        _importedThemeItems.Clear();
        var index = ThemeMenu.Items.IndexOf(ThemeDarkItem) + 1;

        foreach (var (id, theme) in themes)
        {
            var item = new RadioMenuFlyoutItem
            {
                Text = $"{theme.Name} ({theme.Source})",
                GroupName = "Theme",
                Tag = AppSettings.ImportedThemePrefix + id,
                IsChecked = id == selectedId,
            };

            item.Click += OnThemeClicked;
            ThemeMenu.Items.Insert(index++, item);
            _importedThemeItems.Add(item);
        }
    }

    private EditorPalette GetEditorPalette() =>
        _activeImportedTheme is { } imported ? EditorPalette.FromImported(imported) : EditorPalette.For(Root.ActualTheme);

    private string GetThemeStylesheet() => _activeImportedTheme?.ToPreviewStylesheet() ?? string.Empty;

    private void ApplyEditorBrushes(ImportedTheme? theme)
    {
        var background = theme is null ? (Color?)null : EditorPalette.ToOpaqueColor(theme.GetColor(ThemeRole.Background));
        var foreground = theme is null ? (Color?)null : EditorPalette.FromImported(theme).Foreground;

        foreach (var themeKey in new[] { "Dark", "Light" })
        {
            if (!Editor.Resources.ThemeDictionaries.TryGetValue(themeKey, out var value) || value is not ResourceDictionary dictionary)
            {
                continue;
            }

            SetBrushes(dictionary, EditorBackgroundKeys, background);
            SetBrushes(dictionary, EditorForegroundKeys, foreground);
        }
    }

    private void SetBrushes(ResourceDictionary dictionary, string[] keys, Color? color)
    {
        foreach (var key in keys)
        {
            if (dictionary.TryGetValue(key, out var value) && value is SolidColorBrush brush)
            {
                if (!_editorBrushDefaults.TryGetValue(brush, out var original))
                {
                    original = brush.Color;
                    _editorBrushDefaults[brush] = original;
                }

                brush.Color = color ?? original;
            }
        }
    }

    private string GetThemeKey() => $"{_settings.Theme}|{ImportedThemeStore.GetStamp()}";

    private void OnThemeClicked(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { Tag: string theme })
        {
            _settings.Theme = theme;
            _settings.Save();
            App.Current.RefreshThemes();
        }
    }

    private async void OnImportVsCodeThemeClicked(object sender, RoutedEventArgs args) =>
        await ImportThemesAsync("the VS Code theme", () =>
        {
            var (path, isDark) = ThemeImporter.FindVsCodeTheme(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

            return new List<ImportedTheme> { ThemeImporter.FromVsCode(ThemeImporter.ReadFile(path), path, isDark) };
        });

    private async void OnImportZedThemeClicked(object sender, RoutedEventArgs args)
    {
        // Zed can name a light and a dark theme and follow the system. Both are imported, and the one for Windows'
        // current app mode is selected.
        var preferDark = Application.Current.RequestedTheme == ApplicationTheme.Dark;

        await ImportThemesAsync("the Zed theme", () =>
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var (path, name) = ThemeImporter.FindZedTheme(appData, preferDark);
            var themes = new List<ImportedTheme> { ThemeImporter.FromZed(ThemeImporter.ReadFile(path), name, path) };

            try
            {
                var (otherPath, otherName) = ThemeImporter.FindZedTheme(appData, !preferDark);

                if (otherName != name)
                {
                    themes.Add(ThemeImporter.FromZed(ThemeImporter.ReadFile(otherPath), otherName, otherPath));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // The other mode can name one of Zed's built-in themes, which aren't files.
            }

            return themes;
        });
    }

    private async void OnImportThemeFilesClicked(object sender, RoutedEventArgs args)
    {
        var picker = new FileOpenPicker(AppWindow.Id);
        picker.FileTypeFilter.Add(".json");
        var results = await picker.PickMultipleFilesAsync();

        if (results is not { Count: > 0 })
        {
            return;
        }

        var paths = results.Select(result => result.Path).ToList();

        await ImportThemesAsync(paths.Count == 1 ? Path.GetFileName(paths[0]) : "the theme files", () =>
        {
            var themes = new List<ImportedTheme>();

            foreach (var path in paths)
            {
                themes.AddRange(ThemeImporter.FromFile(ThemeImporter.ReadFile(path), path));
            }

            return themes;
        });
    }

    private async void OnOpenThemesFolderClicked(object sender, RoutedEventArgs args)
    {
        try
        {
            Directory.CreateDirectory(ImportedThemeStore.DirectoryPath);

            if (!await Launcher.LaunchFolderPathAsync(ImportedThemeStore.DirectoryPath))
            {
                SetStatusMessage("Could not open the themes folder. It is at " + ImportedThemeStore.DirectoryPath, isWarning: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException)
        {
            SetStatusMessage("Could not open the themes folder. " + ex.Message, isWarning: true);
        }
    }

    private async Task ImportThemesAsync(string description, Func<List<ImportedTheme>> import)
    {
        List<(string Id, ImportedTheme Theme)> saved;

        try
        {
            saved = await Task.Run(() => import().Select(theme => (ImportedThemeStore.Save(theme), theme)).ToList());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            SetStatusMessage($"Could not import {description}. {ex.Message}", isWarning: true);
            return;
        }

        if (saved.Count == 0)
        {
            return;
        }

        _settings.Theme = AppSettings.ImportedThemePrefix + saved[0].Id;
        _settings.Save();
        _reportedThemeLoadFailure = false;
        App.Current.RefreshThemes();

        var names = string.Join(", ", saved.Select(item => $"\"{item.Theme.Name}\""));
        SetStatusMessage($"Imported {names}. \"{saved[0].Theme.Name}\" is selected.", isWarning: false);
    }
}