using System.Diagnostics;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;
using static Ananke.Definition;

namespace Ananke;

public record Registration(string Path, string Status, string Account, bool Automatic);
public record Memory(long Available, long Total, string? Adapter, long? VramTotal, long? Dedicated, long? Shared)
{
    public long? VramFree => VramTotal is long capacity && Dedicated is long used ? Math.Max(0, capacity - used) : null;
    public bool ExceedsVram(long bytes) => VramFree is long free && bytes > free;
}

public static class Windows
{
    public static Registration? Registration(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.IndexOfAny(['\\', '/', '\0', '*', '?']) >= 0) return null;
        using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + id);
        if (key == null) return null;
        var path = (key.GetValue("ImagePath") as string ?? "").Trim().Trim('"');
        var account = key.GetValue("ObjectName") as string ?? "";
        var automatic = key.GetValue("Start") is 2;
        try
        {
            using var svc = new ServiceController(id);
            return new(path, svc.Status.ToString(), account, automatic);
        }
        catch { return new(path, "Unknown", account, automatic); }
    }
    public static bool DisplayConflict(string name)
    {
        var services = ServiceController.GetServices();
        try
        {
            return services.Any(s => s.DisplayName.Equals("Ananke · " + name, StringComparison.OrdinalIgnoreCase)
            || s.ServiceName.Equals(name, StringComparison.OrdinalIgnoreCase) || s.DisplayName.Equals(name, StringComparison.OrdinalIgnoreCase));
        }
        finally { foreach (var s in services) s.Dispose(); }
    }
    public static bool Matches(Store store, Entry e, Registration? r) =>
        r != null && r.Path.Equals(store.Wrapper(e.Name), StringComparison.OrdinalIgnoreCase)
        && r.Account.Equals(@"NT AUTHORITY\LocalService", StringComparison.OrdinalIgnoreCase);

    // Service processes run as LocalService before an interactive user logs on.
    // Grant access only to the selected inputs and the service's own output directories.
    public static void PrepareServiceAccess(Store store, Entry e)
    {
        var profile = e.Deployed!;
        var service = new SecurityIdentifier(WellKnownSidType.LocalServiceSid, null);
        void Allow(FileSystemInfo item, FileSystemRights rights, bool inherit = false)
        {
            Require(item.Exists && !item.Attributes.HasFlag(FileAttributes.ReparsePoint),
                "Choose the original file or directory for service access: " + item.FullName);
            var flags = inherit ? InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit : InheritanceFlags.None;
            var acl = item is DirectoryInfo directory ? (FileSystemSecurity)directory.GetAccessControl() : ((FileInfo)item).GetAccessControl();
            var rules = acl.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>();
            var allowed = rules.Any(rule => rule.AccessControlType == AccessControlType.Allow &&
                (rule.IdentityReference.Equals(service) || rule.IdentityReference.Equals(new SecurityIdentifier(WellKnownSidType.WorldSid, null)) ||
                 rule.IdentityReference.Equals(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null)) ||
                 rule.IdentityReference.Equals(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null))) &&
                (rule.FileSystemRights & rights) == rights && (rule.InheritanceFlags & flags) == flags &&
                !rule.PropagationFlags.HasFlag(PropagationFlags.InheritOnly));
            if (allowed) return;
            acl.AddAccessRule(new FileSystemAccessRule(service, rights, flags, PropagationFlags.None, AccessControlType.Allow));
            try
            {
                if (item is DirectoryInfo d) d.SetAccessControl((DirectorySecurity)acl);
                else ((FileInfo)item).SetAccessControl((FileSecurity)acl);
            }
            catch (UnauthorizedAccessException)
            {
                throw new InvalidOperationException("LocalService requires access to " + item.FullName +
                    ". Select an accessible location or grant the service account permission.");
            }
        }
        const FileSystemRights read = FileSystemRights.ReadAndExecute;
        Allow(new DirectoryInfo(store.Root), read, true);
        Allow(new FileInfo(store.Wrapper(e.Name)), read);
        Allow(new FileInfo(store.XmlPath(e.Name)), read);
        foreach (var path in Inspect(profile.Model).Parts.Concat(new[] { profile.Projector, profile.Mtp }).Where(p => p != ""))
            Allow(new FileInfo(path), FileSystemRights.Read);
        var engineDir = new DirectoryInfo(Path.GetDirectoryName(profile.Executable)!);
        Allow(engineDir, read);
        Allow(new FileInfo(profile.Executable), read);
        foreach (var library in engineDir.EnumerateFiles("*.dll")) Allow(library, read);
        Allow(new DirectoryInfo(WorkDir(profile)), read);
        Allow(Directory.CreateDirectory(store.LogFolder(e.Name)), FileSystemRights.Modify, true);
        if (profile.DiskGiB > 0)
            Allow(Directory.CreateDirectory(Path.Combine(store.Root, "cache", e.Name)), FileSystemRights.Modify, true);
    }

    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx([In, Out] long[] data);
    public static Memory Resources()
    {
        var data = new long[8]; data[0] = 64;
        Require(GlobalMemoryStatusEx(data), "Cannot read Windows memory.");
        GpuAdapter? gpu = null;
        long? dedicated = null, shared = null;
        try
        {
            gpu = GpuAdapter.Largest();
            if (gpu != null)
            {
                var values = new PerformanceCounterCategory("GPU Adapter Memory").ReadCategory();
                long? Usage(string key) => values[key].Values.Cast<InstanceData>()
                    .FirstOrDefault(x => x.InstanceName.Equals(gpu.CounterName, StringComparison.OrdinalIgnoreCase))?.RawValue;
                dedicated = Usage("Dedicated Usage");
                shared = Usage("Shared Usage");
            }
        }
        catch (Exception ex) { Debug.WriteLine(ex); } // Unavailable counters must never fall back to system RAM.
        return new(data[2], data[1], gpu?.Name, gpu?.Capacity, dedicated, shared);
    }

    public static bool Listening(int port) => System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties()
        .GetActiveTcpListeners().Any(e => e.Port == port);

    [DllImport("iphlpapi.dll")] static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool order, int family, int kind, int reserved);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr OpenSCManager(string? machine, string? db, int access);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr OpenService(IntPtr manager, string id, int access);
    [DllImport("advapi32.dll")] static extern bool QueryServiceStatusEx(IntPtr service, int level, [Out] int[] status, int size, out int needed);
    [DllImport("advapi32.dll")] static extern bool CloseServiceHandle(IntPtr service);
    [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(int flags, int pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr snapshot, [In, Out] byte[] entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr snapshot, [In, Out] byte[] entry);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

    // Check the listening PID against the registered wrapper's child, not just a model ID over HTTP.
    public static bool Owns(string id, int port)
    {
        var manager = OpenSCManager(null, null, 1);
        if (manager == 0) return false;
        var service = OpenService(manager, id, 4);
        CloseServiceHandle(manager);
        if (service == 0) return false;
        var status = new int[9];
        bool ok = QueryServiceStatusEx(service, 0, status, 36, out _);
        CloseServiceHandle(service);
        if (!ok || status[7] == 0) return false;
        int size = 0;
        GetExtendedTcpTable(0, ref size, false, 2, 3, 0);
        if (size < 4) return false;
        var table = Marshal.AllocHGlobal(size);
        int pid = 0;
        try
        {
            if (GetExtendedTcpTable(table, ref size, false, 2, 3, 0) != 0) return false;
            for (int i = 0; i < Marshal.ReadInt32(table); i++)
            {
                var row = table + 4 + 24 * i;
                if ((Marshal.ReadByte(row, 8) * 256 + Marshal.ReadByte(row, 9)) == port &&
                    Marshal.ReadInt32(row, 4) is 0 or 0x0100007f) pid = Marshal.ReadInt32(row, 20);
            }
        }
        finally { Marshal.FreeHGlobal(table); }
        if (pid == 0) return false;
        var snapshot = CreateToolhelp32Snapshot(2, 0);
        if (snapshot == -1) return false;
        try
        {
            // PROCESSENTRY32W offsets for the win-x64 build.
            var entry = new byte[568]; BitConverter.GetBytes(entry.Length).CopyTo(entry, 0);
            for (var found = Process32FirstW(snapshot, entry); found; found = Process32NextW(snapshot, entry))
                if (BitConverter.ToInt32(entry, 8) == pid) return BitConverter.ToInt32(entry, 32) == status[7];
            return false;
        }
        finally { CloseHandle(snapshot); }
    }

    public static async Task ServiceAction(Store store, Entry entry, string action)
    {
        Require(entry.Managed && entry.Issue == null, "Only complete Ananke pairs can change Windows services.");
        var id = entry.Service;
        var reg = Registration(id);
        Require(action == "install" ? reg == null : Matches(store, entry, reg), "Windows registration does not match this wrapper.");
        Require(action is "start" or "stop" or "install" or "uninstall", "Invalid action.");
        var exe = store.Wrapper(entry.Name);
        using var lockExe = File.Open(exe, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var lockXml = File.Open(store.XmlPath(entry.Name), FileMode.Open, FileAccess.Read, FileShare.Read);
        store.VerifyWrapper(entry.Name);
        store.Current(new(entry.Name, entry.Revision));
        var start = new ProcessStartInfo(exe)
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = store.Root
        };
        start.ArgumentList.Add(action);
        using var child = Process.Start(start) ?? throw new InvalidOperationException("Unable to start the Windows service action.");
        await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(120));
        Require(child.ExitCode == 0, $"Windows {action} returned {child.ExitCode}. Review the service logs.");
    }
}
