using System.Runtime.InteropServices;
using System.Security.Principal;

namespace Sesame;

/// <summary>
/// Closes Sesame's process to other programs: they may see it and end it, but not read its memory,
/// write into it, or inject code (the same hardening KeePass uses). Programs running as admin can still get in.
/// </summary>
internal static class ProcessGuard
{
    private const int SeKernelObject = 6;
    private const uint DaclInfo = 0x4, ProtectedDacl = 0x80000000;
    // SYSTEM: full. You: only query limited info, wait on it, end it.
    // Ending Sesame must always work (Task Manager, PowerShell, updates): query info, wait, terminate. Never memory access.
    private const string Allowed = "0x101401"; // PROCESS_QUERY_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION | SYNCHRONIZE | PROCESS_TERMINATE

    public static bool Apply()
    {
        try
        {
            string me = WindowsIdentity.GetCurrent().User!.Value;
            string sddl = $"D:P(A;;GA;;;SY)(A;;{Allowed};;;{me})";
            if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl, 1, out IntPtr sd, IntPtr.Zero)) return false;
            try
            {
                if (!GetSecurityDescriptorDacl(sd, out bool present, out IntPtr dacl, out _) || !present) return false;
                return SetSecurityInfo(GetCurrentProcess(), SeKernelObject, DaclInfo | ProtectedDacl, IntPtr.Zero, IntPtr.Zero, dacl, IntPtr.Zero) == 0;
            }
            finally { LocalFree(sd); }
        }
        catch { return false; }
    }

    /// <summary>The exe path of another process, using only the access the guard above leaves open.</summary>
    public static string? ImagePath(uint pid)
    {
        IntPtr h = OpenProcess(0x1000, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new System.Text.StringBuilder(1024);
            int size = sb.Capacity;
            return QueryFullProcessImageNameW(h, 0, sb, ref size) ? sb.ToString(0, size) : null;
        }
        finally { CloseHandle(h); }
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string sddl, uint revision, out IntPtr sd, IntPtr size);
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetSecurityDescriptorDacl(IntPtr sd, out bool present, out IntPtr dacl, out bool defaulted);
    [DllImport("advapi32.dll")]
    private static extern uint SetSecurityInfo(IntPtr handle, int type, uint info, IntPtr owner, IntPtr group, IntPtr dacl, IntPtr sacl);
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr p);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(IntPtr h, uint flags, System.Text.StringBuilder name, ref int size);
}
