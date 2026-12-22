using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace USBGauge
{
    // USB UPS units and standard HID battery features. Confirm a physical USB
    // parent before opening an interface, and never read input events.
    internal static class UsbBattery
    {
        // Windows SDK poclass.h, GUID_DEVICE_BATTERY and read-access IOCTLs.
        const uint QueryTag = 0x294040, QueryInformation = 0x294044, QueryStatus = 0x29404C;
        const uint SystemBattery = 0x80000000, ShortTerm = 0x20000000, Charging = 4;
        static int busy;

        internal static Dictionary<string, Battery> ReadAll()
        {
            var readings = new Dictionary<string, Battery>(StringComparer.OrdinalIgnoreCase);
            // Requests specify zero wait. Bound the caller's wait too, without
            // queuing more requests if a faulty driver stalls inside the OS.
            if (Interlocked.Exchange(ref busy, 1) != 0) return readings;
            var scan = Task.Run(() =>
            {
                try
                {
                    Scan(new Guid("72631E54-78A4-11D0-BCF7-00AA00B7B32A"), Read, readings);
                    Scan(new Guid("4D1E55B2-F16F-11CF-88CB-001111000030"), ReadHid, readings);
                }
                finally { Interlocked.Exchange(ref busy, 0); }
            });
            if (scan.Wait(600)) return readings;
            lock (readings) return new Dictionary<string, Battery>(readings, readings.Comparer);
        }

        static void Scan(Guid kind, Func<string, Battery> read, Dictionary<string, Battery> readings)
        {
            var set = SetupDiGetClassDevs(ref kind, null, IntPtr.Zero, 0x12); // present interfaces
            if (set == new IntPtr(-1)) return;
            try
            {
                var iface = new InterfaceInfo { Size = Marshal.SizeOf(typeof(InterfaceInfo)) };
                var node = new DeviceInfo { Size = Marshal.SizeOf(typeof(DeviceInfo)) };
                for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref kind, i, ref iface); i++)
                {
                    int size;
                    SetupDiGetDeviceInterfaceDetail(set, ref iface, IntPtr.Zero, 0, out size, ref node);
                    if (size < 6 || size > 65536) continue;
                    IntPtr detail = Marshal.AllocHGlobal(size);
                    try
                    {
                        // SP_DEVICE_INTERFACE_DETAIL_DATA_W has a DWORD followed by WCHAR[].
                        Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetail(set, ref iface, detail, size, out size, ref node)) continue;
                        string id = UsbParent(node.DevInst);
                        if (id == null || readings.ContainsKey(id)) continue;
                        var reading = read(Marshal.PtrToStringUni(IntPtr.Add(detail, 4)));
                        if (reading != null) lock (readings) readings[id] = reading;
                    }
                    finally { Marshal.FreeHGlobal(detail); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
        }

        static string UsbParent(uint node)
        {
            var name = new StringBuilder(256);
            for (int depth = 0; depth < 12; depth++)
            {
                if (CM_Get_Device_ID(node, name, name.Capacity, 0) != 0) break;
                string id = name.ToString();
                // A Bluetooth accessory must never be attributed to its USB radio.
                if (id.StartsWith("BTH", StringComparison.OrdinalIgnoreCase)) break;
                if (id.StartsWith(@"USB\VID_", StringComparison.OrdinalIgnoreCase) &&
                    id.IndexOf("&MI_", StringComparison.OrdinalIgnoreCase) < 0) return id;
                if (CM_Get_Parent(out node, node, 0) != 0) break;
            }
            return null;
        }

        static Battery Read(string path)
        {
            using (var handle = CreateFile(path, 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                var tag = new uint[1];
                var info = new uint[9];   // BATTERY_INFORMATION
                var status = new uint[4]; // BATTERY_STATUS
                if (handle.IsInvalid || !Query(handle, QueryTag, new uint[1], tag) || tag[0] == 0) return null;
                if (!Query(handle, QueryInformation, new uint[] { tag[0], 0, 0 }, info)) return null;
                if ((info[0] & (SystemBattery | ShortTerm)) == SystemBattery) return null;
                if (!Query(handle, QueryStatus, new uint[] { tag[0], 0, 0, 0, 0 }, status)) return null;
                return Decode(info[4], status[1], status[0]);
            }
        }

        static Battery Decode(uint full, uint remaining, uint state)
        {
            // Both fields use the same units, even for relative-capacity devices.
            if (full == 0 || full == uint.MaxValue || remaining > full) return null;
            int percent = (int)((100UL * remaining + full / 2) / full);
            return new Battery(percent, (state & Charging) != 0, "Windows battery driver");
        }

        static bool Query(SafeFileHandle handle, uint code, uint[] input, uint[] output)
        {
            int bytes;
            return DeviceIoControl(handle, code, input, input.Length * 4, output, output.Length * 4,
                                   out bytes, IntPtr.Zero) && bytes == output.Length * 4;
        }

        // Zero desired access and shared handles allow descriptor inspection
        // without claiming a keyboard, mouse or other collection for input.
        static Battery ReadHid(string path)
        {
            using (var handle = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                IntPtr data;
                if (handle.IsInvalid || !HidD_GetPreparsedData(handle, out data)) return null;
                try
                {
                    HidCaps caps;
                    if (HidP_GetCaps(data, out caps) != HidSuccess || caps.FeatureCount == 0 ||
                        caps.FeatureBytes < 2 || caps.FeatureBytes > 4096) return null;
                    return Feature(handle, data, caps.FeatureBytes, 0x85, 0x64)  // RelativeStateOfCharge
                        ?? Feature(handle, data, caps.FeatureBytes, 0x06, 0x20); // Battery Strength
                }
                finally { HidD_FreePreparsedData(data); }
            }
        }

        const int HidSuccess = 0x110000, FeatureReport = 2;
        static Battery Feature(SafeFileHandle handle, IntPtr data, int size, ushort page, ushort usage)
        {
            ushort count = 1;
            ValueCaps value;
            if (HidP_GetSpecificValueCaps(FeatureReport, page, 0, usage, out value, ref count, data) != HidSuccess ||
                count != 1 || value.Absolute == 0 || value.ReportCount != 1 ||
                value.Min < 0 || value.Max <= value.Min) return null;

            // Only a descriptor declaring this exact battery usage reaches the device.
            var report = new byte[size];
            report[0] = value.ReportId;
            uint raw;
            if (!HidD_GetFeature(handle, report, size) || report[0] != value.ReportId ||
                HidP_GetUsageValue(FeatureReport, page, value.Link, usage, out raw, data, report, size) != HidSuccess ||
                raw < value.Min || raw > value.Max) return null;
            // RelativeStateOfCharge is already a percent. Battery Strength
            // spans the logical range declared by the report descriptor.
            int percent = page == 0x85 ? (int)raw :
                (int)Math.Round(100.0 * (raw - value.Min) / (value.Max - value.Min), MidpointRounding.AwayFromZero);
            return percent > 100 ? null : new Battery(percent, null, "USB HID battery");
        }

        // Selected fields of HIDP_CAPS and HIDP_VALUE_CAPS (hidpi.h).
        [StructLayout(LayoutKind.Explicit, Size = 64)]
        struct HidCaps
        {
            [FieldOffset(8)] public ushort FeatureBytes;
            [FieldOffset(60)] public ushort FeatureCount;
        }
        [StructLayout(LayoutKind.Explicit, Size = 72)]
        struct ValueCaps
        {
            [FieldOffset(2)] public byte ReportId;
            [FieldOffset(6)] public ushort Link;
            [FieldOffset(15)] public byte Absolute;
            [FieldOffset(20)] public ushort ReportCount;
            [FieldOffset(40)] public int Min;
            [FieldOffset(44)] public int Max;
        }

        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out IntPtr data);
        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        static extern bool HidD_GetFeature(SafeFileHandle handle, [In, Out] byte[] report, int size);
        [DllImport("hid.dll")]
        static extern int HidP_GetCaps(IntPtr data, out HidCaps caps);
        [DllImport("hid.dll")]
        static extern int HidP_GetSpecificValueCaps(int type, ushort page, ushort link, ushort usage,
                                                   out ValueCaps value, ref ushort count, IntPtr data);
        [DllImport("hid.dll")]
        static extern int HidP_GetUsageValue(int type, ushort page, ushort link, ushort usage,
                                            out uint value, IntPtr data, byte[] report, int size);

        [StructLayout(LayoutKind.Sequential)]
        struct InterfaceInfo { public int Size; public Guid Class; public uint Flags; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential)]
        struct DeviceInfo { public int Size; public Guid Class; public uint DevInst; public IntPtr Reserved; }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SetupDiGetClassDevs(ref Guid guid, string filter, IntPtr parent, uint flags);
        [DllImport("setupapi.dll")]
        static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr device, ref Guid guid, int index, ref InterfaceInfo iface);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
        static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref InterfaceInfo iface, IntPtr detail, int size,
                                                           out int required, ref DeviceInfo device);
        [DllImport("setupapi.dll")]
        static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        static extern int CM_Get_Device_ID(uint node, StringBuilder id, int length, int flags);
        [DllImport("cfgmgr32.dll")]
        static extern int CM_Get_Parent(out uint parent, uint node, int flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);
        [DllImport("kernel32.dll")]
        static extern bool DeviceIoControl(SafeFileHandle handle, uint code, [In] uint[] input, int inputBytes,
                                           [Out] uint[] output, int outputBytes, out int bytes, IntPtr overlapped);
    }
}
