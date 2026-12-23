using System.Reflection;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Squire.Obverse.App;

public sealed partial class MainWindow
{
    private const string NoticesFileName = "THIRD-PARTY-NOTICES.md";

    private static readonly (string Keys, string Action)[] Shortcuts =
    [
        ("Ctrl+N", "New window"),
        ("Ctrl+O", "Open"),
        ("Ctrl+S", "Save"),
        ("Ctrl+Shift+S", "Save as"),
        ("Ctrl+W", "Close window"),
        ("Ctrl+P", "Toggle preview (also Ctrl+Shift+V)"),
        ("Ctrl+Z, Ctrl+Y", "Undo, redo"),
        ("Ctrl+F", "Find"),
        ("Ctrl+H", "Replace"),
        ("F3, Shift+F3", "Find next, find previous"),
        ("Ctrl+B, Ctrl+I, Ctrl+K", "Bold, italic, link"),
        ("Ctrl+Plus, Ctrl+Minus", "Zoom in, zoom out"),
        ("Ctrl+0", "Restore default zoom"),
        ("F11", "Full screen"),
        ("F1", "Keyboard shortcuts"),
    ];

    private static string ProductVersion
    {
        get
        {
            var version = typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
            var metadata = version.IndexOf('+', StringComparison.Ordinal);

            return metadata < 0 ? version : version[..metadata];
        }
    }

    private void OnShortcutsClicked(object sender, RoutedEventArgs args) => _ = ShowShortcutsAsync();

    private async Task ShowShortcutsAsync()
    {
        var grid = new Grid { ColumnSpacing = 24, RowSpacing = 6 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        for (var index = 0; index < Shortcuts.Length; ++index)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var keys = new TextBlock { Text = Shortcuts[index].Keys, FontWeight = FontWeights.SemiBold };
            var action = new TextBlock { Text = Shortcuts[index].Action, TextWrapping = TextWrapping.Wrap };

            Grid.SetRow(keys, index);
            Grid.SetRow(action, index);
            Grid.SetColumn(action, 1);
            grid.Children.Add(keys);
            grid.Children.Add(action);
        }

        await ShowDialogAsync("Keyboard shortcuts", new ScrollViewer { Content = grid }, "Close", null, null);
    }

    private void OnNoticesClicked(object sender, RoutedEventArgs args)
    {
        var path = Path.Combine(AppContext.BaseDirectory, NoticesFileName);

        if (File.Exists(path))
        {
            App.Current.OpenWindow(path, startInPreview: true);
        }
        else
        {
            SetStatusMessage($"{NoticesFileName} is missing from the application folder.", isWarning: true);
        }
    }

    private async void OnAboutClicked(object sender, RoutedEventArgs args)
    {
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(new TextBlock { Text = $"Version {ProductVersion}", FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new TextBlock
        {
            Text = "The obverse is the front face of a coin. Obverse Markdown flips one document between its two faces, the source you write and the page it renders.",
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(new TextBlock
        {
            Text = "Markdown is rendered with GitHub Flavored Markdown rules and GitHub's styling. See Help > Third-party notices for the open source components and their licenses.",
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(new TextBlock { Text = "© Jesse Squire. All rights reserved.", Opacity = 0.8 });

        await ShowDialogAsync("About Obverse Markdown", panel, "Close", null, null);
    }

    private void OnAssociationClicked(object sender, RoutedEventArgs args)
    {
        try
        {
            if (AssociationMenuItem.IsChecked)
            {
                FileAssociation.Register(Environment.ProcessPath ?? throw new InvalidOperationException("The application path is unavailable."));
                SetStatusMessage("Obverse Markdown is offered for .md files. Choose it as the default in Open with, if you like.", isWarning: false);
            }
            else
            {
                FileAssociation.Unregister();
                SetStatusMessage("Obverse Markdown is no longer offered for .md files.", isWarning: false);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException or InvalidOperationException)
        {
            SetStatusMessage($"Couldn't change the .md registration. {ex.Message}", isWarning: true);
        }

        AssociationMenuItem.IsChecked = FileAssociation.IsRegistered;
    }
}
