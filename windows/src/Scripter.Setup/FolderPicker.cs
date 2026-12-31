using System;
using System.Runtime.InteropServices;

namespace Scripter.Setup;

/// <summary>The system's own window for choosing a folder, which .NET Framework has no class for.</summary>
internal static class FolderPicker
{
    /// <returns>Null if the user cancelled.</returns>
    public static string? Pick(IntPtr owner, string title, string startFolder)
    {
        var dialog = (IFileDialog)new FileOpenDialog();
        const uint pickFolders = 0x20, fileSystemOnly = 0x40;
        dialog.GetOptions(out uint options);
        dialog.SetOptions(options | pickFolders | fileSystemOnly);
        dialog.SetTitle(title);
        var kind = typeof(IShellItem).GUID;
        if (SHCreateItemFromParsingName(startFolder, IntPtr.Zero, ref kind, out var start) == 0) dialog.SetFolder(start);
        if (dialog.Show(owner) != 0) return null;
        dialog.GetResult(out var item);
        const uint fileSystemPath = 0x80058000;
        item.GetDisplayName(fileSystemPath, out string path);
        return path;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid kind, out IShellItem item);

    [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
    private class FileOpenDialog
    {
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(IntPtr context, ref Guid handler, ref Guid kind, out IntPtr result);
        void GetParent(out IShellItem parent);
        void GetDisplayName(uint form, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        void GetAttributes(uint mask, out uint attributes);
        void Compare(IShellItem other, uint hint, out int order);
    }

    /// <summary>The methods in the order of the system's table, up to the last one used.</summary>
    [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileDialog
    {
        [PreserveSig] int Show(IntPtr owner);
        void SetFileTypes(uint count, IntPtr types);
        void SetFileTypeIndex(uint index);
        void GetFileTypeIndex(out uint index);
        void Advise(IntPtr events, out uint cookie);
        void Unadvise(uint cookie);
        void SetOptions(uint options);
        void GetOptions(out uint options);
        void SetDefaultFolder(IShellItem folder);
        void SetFolder(IShellItem folder);
        void GetFolder(out IShellItem folder);
        void GetCurrentSelection(out IShellItem item);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
        void GetResult(out IShellItem item);
    }
}
