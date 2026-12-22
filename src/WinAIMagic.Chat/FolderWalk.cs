using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace WinAIMagic.Chat;

/// <summary>One name in a folder as the file system lists it, so without opening it.</summary>
/// <param name="Written">The last write, in Windows' file time. A program can set it back.</param>
/// <param name="Changed">The last change of the file's content, name, rights or dates, kept by NTFS itself; 0 where the disk has none (FAT).</param>
internal readonly record struct FolderEntry(string Name, FileAttributes Attributes, uint Tag, long Size, long Written, long Changed)
{
    private const uint NameSurrogate = 0x20000000;
    private const FileAttributes NotHere = (FileAttributes)0x00440000 | FileAttributes.Offline;

    /// <summary>A link or junction to elsewhere. A file of OneDrive or a compressed one is a reparse point too, but no link.</summary>
    public bool IsLink => (Attributes & FileAttributes.ReparsePoint) != 0 && (Tag & NameSurrogate) != 0;
    public bool IsFolder => (Attributes & FileAttributes.Directory) != 0 && !IsLink;
    public bool IsFile => (Attributes & FileAttributes.Directory) == 0 && !IsLink;
    /// <summary>Only in the cloud (OneDrive): reading it would download it.</summary>
    public bool IsOnlineOnly => (Attributes & NotHere) != 0;
}

/// <summary>Reads folders quickly: names, sizes and dates in one call per 64 KB, with the date of change that .NET does not give.</summary>
internal static class FolderWalk
{
    /// <summary>What is in a folder, or null when it cannot be read. A link in the place of the folder is not followed.</summary>
    public static unsafe List<FolderEntry>? List(string folder)
    {
        using var handle = CreateFile(Long(folder), FileListDirectory, FileShareAll, IntPtr.Zero, OpenExisting, FileFlagBackupSemantics | FileFlagOpenReparsePoint, IntPtr.Zero);
        if (handle.IsInvalid) return null;
        var found = new List<FolderEntry>();
        const int size = 65_536;
        var buffer = (byte*)NativeMemory.AlignedAlloc(size, 8);
        try
        {
            while (GetFileInformationByHandleEx(handle, FileFullDirectoryInfo, buffer, size))
            {
                for (var e = buffer; ; e += *(int*)e)
                {
                    var name = new string((char*)(e + 68), 0, *(int*)(e + 60) / 2);
                    if (name is not ("." or ".."))
                    {
                        var attributes = (FileAttributes)(*(int*)(e + 56));
                        // for a reparse point the field for extended attributes holds its kind
                        uint tag = (attributes & FileAttributes.ReparsePoint) != 0 ? *(uint*)(e + 64) : 0;
                        found.Add(new FolderEntry(name, attributes, tag, *(long*)(e + 40), *(long*)(e + 24), *(long*)(e + 32)));
                    }
                    if (*(int*)e == 0) break;
                }
            }
            return Marshal.GetLastWin32Error() is ErrorNoMoreFiles or ErrorFileNotFound ? found : null;
        }
        finally { NativeMemory.AlignedFree(buffer); }
    }

    /// <summary>One file or folder as its own folder lists it; null when it is not there.</summary>
    public static FolderEntry? Entry(string path)
    {
        using var handle = CreateFile(Long(path), FileReadAttributes, FileShareAll, IntPtr.Zero, OpenExisting, FileFlagBackupSemantics | FileFlagOpenReparsePoint, IntPtr.Zero);
        if (handle.IsInvalid)
            // held by another program without sharing: it is there all the same
            return Marshal.GetLastWin32Error() is not (ErrorFileNotFound or ErrorPathNotFound) && GetFileAttributesEx(Long(path), 0, out var d)
                ? new FolderEntry(Path.GetFileName(path), (FileAttributes)d.Attributes, 0, (long)d.SizeHigh << 32 | d.SizeLow, d.Written, 0) : null;
        if (!GetFileInformationByHandleEx(handle, FileBasicInfo, out Basic basic, Marshal.SizeOf<Basic>())
            || !GetFileInformationByHandleEx(handle, FileStandardInfo, out Standard standard, Marshal.SizeOf<Standard>())) return null;
        GetFileInformationByHandleEx(handle, FileAttributeTagInfo, out TagInfo tag, Marshal.SizeOf<TagInfo>());
        return new FolderEntry(Path.GetFileName(path), (FileAttributes)basic.Attributes, tag.Tag, standard.Size, basic.Written, basic.Changed);
    }

    /// <summary>The form of a path that has no limit of 260 characters.</summary>
    public static string Long(string path) =>
        path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path : path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..] : @"\\?\" + path;

    /// <summary>The real path of a file or folder that exists: links, junctions and short names resolved. Null when it leads nowhere.</summary>
    public static string? FinalPath(string path)
    {
        using var handle = CreateFile(path, 0, FileShareAll, IntPtr.Zero, OpenExisting, FileFlagBackupSemantics, IntPtr.Zero);
        if (handle.IsInvalid) return null;
        var buffer = new StringBuilder(1024);
        var length = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Capacity, 0);
        if (length > buffer.Capacity)
        {
            buffer.Capacity = (int)length + 1;
            length = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Capacity, 0);
        }
        if (length == 0) return null;
        var s = buffer.ToString();
        if (s.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return @"\\" + s[8..];
        return s.StartsWith(@"\\?\", StringComparison.Ordinal) ? s[4..] : s;
    }

    /// <summary>The path a folder has for every other path in it: real, without a slash at its end (but C:\ keeps its own).</summary>
    public static string Root(string folder)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        return FinalPath(full) ?? full;
    }

    public static bool IsInside(string path, string root) =>
        path.Equals(root, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(root.EndsWith('\\') ? root : root + "\\", StringComparison.OrdinalIgnoreCase);

    private const uint FileListDirectory = 1, FileReadAttributes = 0x80, FileShareAll = 7, OpenExisting = 3, FileFlagBackupSemantics = 0x02000000, FileFlagOpenReparsePoint = 0x00200000;
    private const int FileBasicInfo = 0, FileStandardInfo = 1, FileAttributeTagInfo = 9, FileFullDirectoryInfo = 14;
    private const int ErrorFileNotFound = 2, ErrorPathNotFound = 3, ErrorNoMoreFiles = 18;

    [StructLayout(LayoutKind.Sequential)]
    private struct Basic { public long Created, Accessed, Written, Changed; public uint Attributes; private readonly uint padding; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Standard { public long Allocated, Size; public uint Links; public byte DeletePending, Directory; }
    [StructLayout(LayoutKind.Sequential)]
    private struct TagInfo { public uint Attributes, Tag; }
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct AttributeData { public uint Attributes; public long Created, Accessed, Written; public uint SizeHigh, SizeLow; }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern unsafe bool GetFileInformationByHandleEx(SafeFileHandle handle, int kind, byte* buffer, int size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int kind, out Basic info, int size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int kind, out Standard info, int size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int kind, out TagInfo info, int size);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "GetFileAttributesExW")]
    private static extern bool GetFileAttributesEx(string path, int level, out AttributeData data);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "GetFinalPathNameByHandleW")]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle handle, StringBuilder buffer, uint size, uint flags);
}
