using Microsoft.UI.Xaml;

namespace Squire.Obverse.App;

/// <summary>
///   The application. Each window holds one document.
/// </summary>
///
public sealed partial class App : Application
{
    private readonly List<MainWindow> _windows = [];

    /// <summary>
    ///   Initializes a new instance of the <see cref="App" /> class.
    /// </summary>
    ///
    public App()
    {
        InitializeComponent();

        // The crash still proceeds. This only gives each window a last chance to keep its unsaved text.
        UnhandledException += (_, _) =>
        {
            foreach (var window in _windows.ToArray())
            {
                try
                {
                    window.FlushPendingBuffer(inBackground: false);
                }
                catch (Exception)
                {
                }
            }
        };
    }

    /// <summary>Gets the running application.</summary>
    internal static new App Current => (App)Application.Current;

    /// <summary>
    ///   Opens a new window, optionally loading a document.
    /// </summary>
    ///
    /// <param name="path">The full path of the document to open, or <c>null</c> for an empty document.</param>
    /// <param name="buffer">A recovery buffer to restore, or <c>null</c> for none.</param>
    /// <param name="offeredBuffers">Kept buffers for saved documents that the window offers to restore. The window takes ownership.</param>
    /// <param name="startInPreview"><c>true</c> to show the preview once the document loads; otherwise, <c>false</c>.</param>
    ///
    internal void OpenWindow(string? path, DocumentBuffer? buffer = null, IReadOnlyList<DocumentBuffer>? offeredBuffers = null, bool startInPreview = false)
    {
        var window = new MainWindow(path, buffer, offeredBuffers, startInPreview);
        _windows.Add(window);
        window.Closed += (_, _) => _windows.Remove(window);
        window.Activate();
    }

    /// <summary>
    ///   Applies the theme setting in every open window, after it or the imported theme changed.
    /// </summary>
    ///
    internal void RefreshThemes()
    {
        foreach (var window in _windows.ToArray())
        {
            window.RefreshTheme();
        }
    }

    /// <summary>
    ///   Opens a new document. Kept untitled text is restored automatically, each in its own window, and kept
    ///   text for saved documents is offered for restoring.
    /// </summary>
    ///
    internal void OpenNewDocument()
    {
        var orphans = DocumentBuffer.AcquireOrphans(DocumentBuffer.DefaultFolder);
        var untitled = orphans.Where(buffer => buffer.DocumentPath is null).ToList();
        var saved = orphans.Where(buffer => buffer.DocumentPath is not null).ToList();

        if (untitled.Count == 0)
        {
            OpenWindow(null, null, saved);
            return;
        }

        for (var index = 0; index < untitled.Count; ++index)
        {
            OpenWindow(null, untitled[index], index == 0 ? saved : null);
        }
    }

    /// <inheritdoc />
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        if (Environment.ProcessPath is { } executable)
        {
            FileAssociation.RefreshIfStale(executable);
        }

        JumpList.Update(AppSettings.Current.RecentFiles);

        // Opening a saved file restores only that file's kept text, which the window picks up when it loads the file.
        if (GetLaunchPath() is { } path)
        {
            OpenWindow(path);
        }
        else
        {
            OpenNewDocument();
        }
    }

    private static string? GetLaunchPath()
    {
        // The first argument is always treated as a file path, never as a command.
        var arguments = Environment.GetCommandLineArgs();

        if (arguments.Length < 2 || string.IsNullOrWhiteSpace(arguments[1]))
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(arguments[1]);
        }
        catch (ArgumentException)
        {
        }
        catch (NotSupportedException)
        {
        }
        catch (PathTooLongException)
        {
        }

        return null;
    }
}
