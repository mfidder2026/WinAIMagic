using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;

namespace WinAIMagic.Chat;

/// <summary>Windows' integrity levels, which the fence is made of. Every program and every file has one: normal programs and files are at
/// "medium". A program at a lower level may read what is higher, and never write it, whatever rights the user has.
/// <para>Commands of the model run at a level of their own just below medium, above "low", so that the programs Windows itself runs at low
/// (a web page's process, a preview) cannot write in the work folder either.</para></summary>
internal static class IntegrityLabel
{
    /// <summary>The fence's level (0x1800): between low (0x1000) and medium (0x2000).</summary>
    private const string Sid = "S-1-16-6144";
    private const int FenceLevel = 0x1800, LabelInformation = 0x10, DaclInformation = 4;

    // a folder passes its label on to the folders made in it, not to files: a program that the user's own Visual Studio builds there must
    // keep the normal level, or it would run behind the fence too when the user starts it. What a fenced program writes gets the
    // fence's label from Windows by itself
    private static readonly byte[] OnFolder = Descriptor($"S:(ML;CI;NW;;;{Sid})"), OnFile = Descriptor($"S:(ML;;NW;;;{Sid})"),
        OnOwnFolder = Descriptor($"S:(ML;OICI;NW;;;{Sid})"), OnClosed = Descriptor("S:(ML;OICI;NRNW;;;ME)"), None = Descriptor("S:");

    private static byte[] Descriptor(string sddl)
    {
        var d = new RawSecurityDescriptor(sddl);
        var bytes = new byte[d.BinaryLength];
        d.GetBinaryForm(bytes, 0);
        return bytes;
    }

    /// <summary>Does this file or folder have the fence's label? One that has it was marked by the app, or written by a fenced program.
    /// Null when it cannot be read.</summary>
    public static unsafe bool? Has(string path)
    {
        var name = FolderWalk.Long(path);
        byte* buffer = stackalloc byte[512];
        if (!GetFileSecurity(name, LabelInformation, buffer, 512, out _)) return null;
        return Level(buffer) == FenceLevel;
    }

    /// <summary>The level in a self-relative descriptor: the offset of the list of labels, then its first entry (type 0x11) with the level at
    /// the end of its SID.</summary>
    private static unsafe int? Level(byte* descriptor)
    {
        int at = *(int*)(descriptor + 12);
        if (at == 0 || *(ushort*)(descriptor + at + 4) == 0) return null;
        byte* entry = descriptor + at + 8;
        return *entry == 0x11 ? *(int*)(entry + 16) : null;
    }

    /// <summary>Has it any level below normal: the fence's, or the low one of a folder that every program may write (AppData\LocalLow)?</summary>
    public static unsafe bool IsLowered(string path)
    {
        byte* buffer = stackalloc byte[512];
        return GetFileSecurity(FolderWalk.Long(path), LabelInformation, buffer, 512, out _) && Level(buffer) is < 0x2000;
    }

    /// <summary>Marks one file or folder as writable behind the fence. 0, or the error of Windows.</summary>
    public static int Set(string path, bool folder) => Apply(path, folder ? OnFolder : OnFile);
    /// <summary>A folder of the app's own (temp, caches): everything in it is the fence's.</summary>
    public static int SetOwn(string folder) => Apply(folder, OnOwnFolder);
    /// <summary>A folder of the app's own that nothing behind the fence may even read, with everything that comes in it later (Opnames).
    /// 0, or the error of Windows (a drive without NTFS knows no labels).</summary>
    public static int Close(string folder) => Apply(Path.GetFullPath(folder), OnClosed);
    public static int Remove(string path) => Apply(path, None);

    private static int Apply(string path, byte[] descriptor) => SetFileSecurity(FolderWalk.Long(path), LabelInformation, descriptor) ? 0 : Marshal.GetLastWin32Error();

    // MARK: - rights

    private static SecurityIdentifier Me { get; } = WindowsIdentity.GetCurrent().User!;

    /// <summary>Putting a label on a file asks the right to take ownership. In a folder of C:\ the user has all others but not that one: then
    /// the folder gives it to the user, for everything in it. False when that is not allowed either.</summary>
    public static bool AllowMarking(string folder) => Rule(folder, true);
    public static void ForgetMarking(string folder) => Rule(folder, false);

    private static bool Rule(string folder, bool add)
    {
        try
        {
            var info = new DirectoryInfo(folder);
            var rights = info.GetAccessControl(AccessControlSections.Access);
            var rule = new FileSystemAccessRule(Me, FileSystemRights.TakeOwnership, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow);
            if (add) rights.AddAccessRule(rule); else rights.RemoveAccessRuleSpecific(rule);
            info.SetAccessControl(rights);
            return true;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or InvalidOperationException or PrivilegeNotHeldException) { return false; }
    }

    /// <summary>In a git folder, a file that is closed to the fence must not go away through the folder either: replacing `config` by another
    /// file asks the right to delete it, or the folder's right to delete what is in it. The second goes; the user has the first.</summary>
    public static unsafe bool CloseFolder(string folder, bool close)
    {
        var name = FolderWalk.Long(folder);
        GetFileSecurity(name, DaclInformation, null, 0, out var size);
        if (size == 0) return false;
        var bytes = new byte[size];
        fixed (byte* p = bytes) if (!GetFileSecurity(name, DaclInformation, p, size, out _)) return false;
        var d = new RawSecurityDescriptor(bytes, 0);
        if (d.DiscretionaryAcl is not { } list) return false;
        int at = -1;
        for (int i = 0; i < list.Count; i++)
            if (list[i] is CommonAce { AceQualifier: AceQualifier.AccessDenied, AccessMask: DeleteChild, IsInherited: false } a && a.SecurityIdentifier == Me) at = i;
        if (at >= 0 == close) return true;
        if (close) list.InsertAce(0, new CommonAce(AceFlags.None, AceQualifier.AccessDenied, DeleteChild, Me, false, null)); else list.RemoveAce(at);
        // the list keeps following the folder above it
        if ((d.ControlFlags & ControlFlags.DiscretionaryAclAutoInherited) != 0) d.SetFlags(d.ControlFlags | ControlFlags.DiscretionaryAclAutoInheritRequired);
        bytes = new byte[d.BinaryLength];
        d.GetBinaryForm(bytes, 0);
        return SetFileSecurity(name, DaclInformation, bytes);
    }

    private const int DeleteChild = 0x40;

    // MARK: - a program behind the fence

    /// <summary>The user's own token at the fence's level, and without administrator rights if the app has them.</summary>
    public static IntPtr Token()
    {
        if (!OpenProcessToken(GetCurrentProcess(), TokenAllAccess, out var mine)) throw new Win32Exception();
        try
        {
            if (!CreateRestrictedToken(mine, DisableMaxPrivilege | LuaToken, 0, IntPtr.Zero, 0, IntPtr.Zero, 0, IntPtr.Zero, out var token)) throw new Win32Exception();
            var sid = new SecurityIdentifier(Sid);
            var bytes = new byte[16 + sid.BinaryLength];
            sid.GetBinaryForm(bytes, 16);
            var label = Marshal.AllocHGlobal(bytes.Length);
            try
            {
                Marshal.Copy(bytes, 0, label, bytes.Length);
                Marshal.WriteIntPtr(label, label + 16);
                Marshal.WriteInt32(label, 8, GroupIntegrity);
                if (SetTokenInformation(token, TokenIntegrityLevel, label, bytes.Length)) return token;
                var error = new Win32Exception();
                CloseHandle(token);
                throw error;
            }
            finally { Marshal.FreeHGlobal(label); }
        }
        finally { CloseHandle(mine); }
    }

    private const uint TokenAllAccess = 0xF01FF, DisableMaxPrivilege = 1, LuaToken = 4;
    private const int TokenIntegrityLevel = 25, GroupIntegrity = 0x20;

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "GetFileSecurityW")]
    private static extern unsafe bool GetFileSecurity(string path, int what, byte* descriptor, int size, out int needed);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "SetFileSecurityW")]
    private static extern bool SetFileSecurity(string path, int what, byte[] descriptor);
    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool SetTokenInformation(IntPtr token, int kind, IntPtr value, int size);
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CreateRestrictedToken(IntPtr token, uint flags, int disabled, IntPtr disable, int privileges, IntPtr delete, int restricting, IntPtr restrict, out IntPtr made);
}
