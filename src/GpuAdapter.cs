using System.Runtime.InteropServices;

namespace Ananke;

// Match the 64-bit DXGI capacity and Windows performance counters by adapter LUID.
internal record GpuAdapter(string Name, long Capacity, string CounterName)
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Description
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Name;
        public uint Vendor, Device, Subsystem, Revision;
        public nuint VideoMemory, SystemMemory, SharedMemory;
        public uint Low, High, Flags;
    }

    [DllImport("dxgi.dll", ExactSpelling = true)]
    static extern int CreateDXGIFactory1(in Guid iid, out IntPtr factory);
    delegate int EnumAdapters1(IntPtr factory, uint index, out IntPtr adapter);
    delegate int GetDesc1(IntPtr adapter, out Description desc);
    static T Method<T>(IntPtr obj, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj), slot * IntPtr.Size));

    public static GpuAdapter? Largest()
    {
        var iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387"); // IDXGIFactory1
        Marshal.ThrowExceptionForHR(CreateDXGIFactory1(iid, out var factory));
        try
        {
            var next = Method<EnumAdapters1>(factory, 12);
            GpuAdapter? best = null;
            for (uint i = 0; next(factory, i, out var adapter) == 0; i++)
            {
                try
                {
                    if (Method<GetDesc1>(adapter, 10)(adapter, out var d) != 0 || (d.Flags & 3) != 0) continue;
                    if ((long)d.VideoMemory > (best?.Capacity ?? 0))
                        best = new(d.Name, (long)d.VideoMemory, $"luid_0x{d.High:X8}_0x{d.Low:X8}_phys_0");
                }
                finally { Marshal.Release(adapter); }
            }
            return best;
        }
        finally { Marshal.Release(factory); }
    }
}
