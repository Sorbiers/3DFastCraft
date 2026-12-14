using System.IO;
using System.Runtime.InteropServices;

namespace FastCraft3D.Web;

/// <summary>Deleting as Explorer does it, so what a browser deletes can be taken back on this computer.</summary>
internal static class RecycleBin
{
    private const uint Delete = 3;
    private const ushort Silent = 0x4, NoConfirmation = 0x10, AllowUndo = 0x40, NoErrorUi = 0x400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Operation
    {
        public nint Window;
        public uint What;
        [MarshalAs(UnmanagedType.LPWStr)] public string From;
        [MarshalAs(UnmanagedType.LPWStr)] public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool Aborted;
        public nint Mappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? Title;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperationW(ref Operation operation);

    /// <summary>Fails rather than deletes for good: a network or a removable drive has no bin, and Windows then erases.</summary>
    public static void Send(string path)
    {
        path = Path.GetFullPath(path);
        string root = Path.GetPathRoot(path) ?? "";
        if (root.Length == 0 || root.StartsWith(@"\\", StringComparison.Ordinal) || new DriveInfo(root).DriveType != DriveType.Fixed)
            throw new IOException("This folder is on a drive without a recycle bin, so nothing is deleted from here.");

        // A list of names that ends with an empty one, hence the nought besides the string's own.
        var operation = new Operation { What = Delete, From = path + "\0", Flags = Silent | NoConfirmation | AllowUndo | NoErrorUi };
        int failed = SHFileOperationW(ref operation);
        if (failed != 0 || operation.Aborted) throw new IOException($"Windows would not move it to the recycle bin ({failed}).");
    }
}
