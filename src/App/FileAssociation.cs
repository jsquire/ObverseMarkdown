using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Squire.Obverse.App;

/// <summary>
///   The opt-in, per-user registration that offers Obverse Markdown for <c>.md</c> files. It adds a ProgID and an
///   <c>OpenWithProgids</c> entry under <c>HKCU\Software\Classes</c>, following
///   https://learn.microsoft.com/windows/win32/shell/how-to-include-an-application-on-the-open-with-dialog-box.
///   Windows keeps the choice of default app with the user, so this never changes the current default.
/// </summary>
///
internal static partial class FileAssociation
{
    private const string ClassesPath = @"Software\Classes";
    private const string ProgId = "ObverseMarkdown.md";
    private const string OpenWithPath = @".md\OpenWithProgids";
    private const string CommandPath = ProgId + @"\shell\open\command";
    private const int AssociationChanged = 0x08000000;

    /// <summary>Gets a value indicating whether the registration exists.</summary>
    public static bool IsRegistered
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(ClassesPath + "\\" + ProgId);
            return key is not null;
        }
    }

    /// <summary>
    ///   Registers the given executable for <c>.md</c> files.
    /// </summary>
    ///
    /// <param name="executable">The full path of the running executable.</param>
    ///
    public static void Register(string executable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);

        using (var classes = Registry.CurrentUser.CreateSubKey(ClassesPath))
        {
            using (var progId = classes.CreateSubKey(ProgId))
            {
                progId.SetValue(null, "Markdown document");

                using var icon = progId.CreateSubKey("DefaultIcon");
                icon.SetValue(null, $"\"{executable}\",0");
            }

            using (var command = classes.CreateSubKey(CommandPath))
            {
                command.SetValue(null, BuildCommand(executable));
            }

            using var openWith = classes.CreateSubKey(OpenWithPath);
            openWith.SetValue(ProgId, string.Empty, RegistryValueKind.String);
        }

        NotifyChanged();
    }

    /// <summary>
    ///   Removes the registration. Only the ProgID and the <c>OpenWithProgids</c> value this class writes are removed.
    /// </summary>
    ///
    public static void Unregister()
    {
        using (var classes = Registry.CurrentUser.OpenSubKey(ClassesPath, writable: true))
        {
            if (classes is null)
            {
                return;
            }

            classes.DeleteSubKeyTree(ProgId, throwOnMissingSubKey: false);

            using var openWith = classes.OpenSubKey(OpenWithPath, writable: true);
            openWith?.DeleteValue(ProgId, throwOnMissingValue: false);
        }

        NotifyChanged();
    }

    /// <summary>
    ///   Points an existing registration at the given executable when the portable folder has moved.
    /// </summary>
    ///
    /// <param name="executable">The full path of the running executable.</param>
    ///
    public static void RefreshIfStale(string executable)
    {
        using var command = Registry.CurrentUser.OpenSubKey(ClassesPath + "\\" + CommandPath);

        if (command is not null && !string.Equals(command.GetValue(null) as string, BuildCommand(executable), StringComparison.OrdinalIgnoreCase))
        {
            Register(executable);
        }
    }

    // The argument is quoted and the app treats it only as a file path.
    private static string BuildCommand(string executable) => $"\"{executable}\" \"%1\"";

    private static void NotifyChanged() => SHChangeNotify(AssociationChanged, 0, 0, 0);

    [LibraryImport("shell32.dll")]
    private static partial void SHChangeNotify(int eventId, uint flags, nint item1, nint item2);
}
