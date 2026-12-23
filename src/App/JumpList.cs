using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Squire.Obverse.App;

/// <summary>
///   Publishes recent files and a New window task to the taskbar jump list. Items are shell links to this
///   executable, so the list works without a file association. GUIDs and method order follow the Windows SDK
///   headers ShObjIdl_core.h, ObjectArray.h, and propsys.h.
/// </summary>
///
internal static partial class JumpList
{
    private const string RecentCategory = "Recent";
    private const uint InProcServer = 1;
    private const ushort VariantString = 31;
    private const int MaximumArgumentLength = 1024;

    private static readonly Guid DestinationListClass = new("77f10cf0-3db5-4966-b520-b7c54fd35ed6");
    private static readonly Guid ObjectCollectionClass = new("2d3468c1-36a7-43b6-ac24-d3f02fd9607a");
    private static readonly Guid ShellLinkClass = new("00021401-0000-0000-C000-000000000046");
    private static readonly Guid UnknownInterface = new("00000000-0000-0000-C000-000000000046");
    private static readonly Guid ObjectArrayInterface = new("92CA9DCD-5622-4bba-A805-5E9F541BD8C9");
    private static readonly PropertyKey TitleKey = new(new Guid("F29F85E0-4FF9-1068-AB91-08002B27B3D9"), 2);
    private static readonly StrategyBasedComWrappers Wrappers = new();

    /// <summary>
    ///   Replaces the jump list with the given recent files.
    /// </summary>
    ///
    /// <param name="recentFiles">Full paths of recent documents, most recent first. Paths the user removed from the jump list are skipped, because Windows rejects them.</param>
    ///
    public static void Update(IReadOnlyList<string> recentFiles)
    {
        if (Environment.ProcessPath is not { } executable)
        {
            return;
        }

        var created = new List<nint>();

        try
        {
            var list = Create<ICustomDestinationList>(DestinationListClass, created);
            list.BeginList(out _, ObjectArrayInterface, out var removedPointer);
            created.Add(removedPointer);

            var removed = ReadRemovedPaths(Wrap<IObjectArray>(removedPointer));
            var recent = recentFiles.Where(path => !removed.Contains(path, StringComparer.OrdinalIgnoreCase)).ToList();

            if (recent.Count > 0)
            {
                var items = Create<IObjectCollection>(ObjectCollectionClass, created, out var itemsPointer);

                foreach (var path in recent)
                {
                    items.AddObject(CreateLink(executable, Path.GetFileName(path), path, "\"" + path + "\"", created));
                }

                list.AppendCategory(RecentCategory, Wrap<IObjectArray>(itemsPointer));
            }

            var tasks = Create<IObjectCollection>(ObjectCollectionClass, created, out var tasksPointer);
            tasks.AddObject(CreateLink(executable, "New window", "Open a new Obverse Markdown window", string.Empty, created));
            list.AddUserTasks(Wrap<IObjectArray>(tasksPointer));
            list.CommitList();
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidCastException or ArgumentException)
        {
            // The jump list is a convenience. Failing to publish it never affects the document.
        }
        finally
        {
            foreach (var pointer in created)
            {
                if (pointer != 0)
                {
                    Marshal.Release(pointer);
                }
            }
        }
    }

    private static nint CreateLink(string executable, string title, string description, string arguments, List<nint> created)
    {
        var link = Create<IShellLinkW>(ShellLinkClass, created, out var pointer);
        link.SetPath(executable);
        link.SetArguments(arguments);
        link.SetDescription(description);
        link.SetIconLocation(executable, 0);

        var store = (IPropertyStore)link;
        var value = new PropVariant { Type = VariantString, Pointer = Marshal.StringToCoTaskMemUni(title) };

        try
        {
            store.SetValue(TitleKey, value);
            store.Commit();
        }
        finally
        {
            Marshal.FreeCoTaskMem(value.Pointer);
        }

        return pointer;
    }

    private static List<string> ReadRemovedPaths(IObjectArray removed)
    {
        var paths = new List<string>();
        removed.GetCount(out var count);
        var buffer = Marshal.AllocCoTaskMem(MaximumArgumentLength * sizeof(char));

        try
        {
            for (var index = 0u; index < count; ++index)
            {
                removed.GetAt(index, UnknownInterface, out var item);

                try
                {
                    if (Wrappers.GetOrCreateObjectForComInstance(item, CreateObjectFlags.None) is IShellLinkW link)
                    {
                        link.GetArguments(buffer, MaximumArgumentLength);
                        var arguments = Marshal.PtrToStringUni(buffer)?.Trim().Trim('"');

                        if (!string.IsNullOrEmpty(arguments))
                        {
                            paths.Add(arguments);
                        }
                    }
                }
                finally
                {
                    Marshal.Release(item);
                }
            }
        }
        finally
        {
            Marshal.FreeCoTaskMem(buffer);
        }

        return paths;
    }

    private static T Create<T>(Guid classId, List<nint> created) => Create<T>(classId, created, out _);

    private static T Create<T>(Guid classId, List<nint> created, out nint pointer)
    {
        Marshal.ThrowExceptionForHR(CoCreateInstance(classId, 0, InProcServer, UnknownInterface, out pointer));
        created.Add(pointer);
        return Wrap<T>(pointer);
    }

    private static T Wrap<T>(nint pointer) => (T)Wrappers.GetOrCreateObjectForComInstance(pointer, CreateObjectFlags.None);

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid classId, nint outer, uint context, in Guid interfaceId, out nint instance);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct PropertyKey(Guid FormatId, uint PropertyId);

    [StructLayout(LayoutKind.Sequential)]
    internal struct PropVariant
    {
        public ushort Type;
        public ushort Reserved1;
        public ushort Reserved2;
        public ushort Reserved3;
        public nint Pointer;
        public nint Extra;
    }

    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("6332debf-87b5-4670-90c0-5e57b408a49e")]
    internal partial interface ICustomDestinationList
    {
        void SetAppID(string appId);

        void BeginList(out uint minimumSlots, in Guid interfaceId, out nint removed);

        void AppendCategory(string category, IObjectArray items);

        void AppendKnownCategory(int category);

        void AddUserTasks(IObjectArray tasks);

        void CommitList();

        void GetRemovedDestinations(in Guid interfaceId, out nint removed);

        void DeleteList(string? appId);

        void AbortList();
    }

    [GeneratedComInterface]
    [Guid("92CA9DCD-5622-4bba-A805-5E9F541BD8C9")]
    internal partial interface IObjectArray
    {
        void GetCount(out uint count);

        void GetAt(uint index, in Guid interfaceId, out nint item);
    }

    [GeneratedComInterface]
    [Guid("5632b1a4-e38a-400a-928a-d4cd63230295")]
    internal partial interface IObjectCollection : IObjectArray
    {
        void AddObject(nint item);

        void AddFromArray(IObjectArray source);

        void RemoveObjectAt(uint index);

        void Clear();
    }

    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    internal partial interface IShellLinkW
    {
        void GetPath(nint file, int length, nint findData, uint flags);

        void GetIDList(out nint list);

        void SetIDList(nint list);

        void GetDescription(nint description, int length);

        void SetDescription(string description);

        void GetWorkingDirectory(nint directory, int length);

        void SetWorkingDirectory(string directory);

        void GetArguments(nint arguments, int length);

        void SetArguments(string arguments);

        void GetHotkey(out ushort hotkey);

        void SetHotkey(ushort hotkey);

        void GetShowCmd(out int command);

        void SetShowCmd(int command);

        void GetIconLocation(nint path, int length, out int index);

        void SetIconLocation(string path, int index);

        void SetRelativePath(string path, uint reserved);

        void Resolve(nint window, uint flags);

        void SetPath(string file);
    }

    [GeneratedComInterface]
    [Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99")]
    internal partial interface IPropertyStore
    {
        void GetCount(out uint count);

        void GetAt(uint index, out PropertyKey key);

        void GetValue(in PropertyKey key, out PropVariant value);

        void SetValue(in PropertyKey key, in PropVariant value);

        void Commit();
    }
}
