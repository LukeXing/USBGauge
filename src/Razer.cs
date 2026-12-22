using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace USBGauge
{
    // These products use two different request/response formats. Only ask for
    // level and charging state, on the specific HID collection of each model.
    internal static class Razer
    {
        private static readonly HashSet<string> Pending = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        internal static Battery Read(int vid, int pid, string instanceId)
        {
            bool headset = pid == 0x056E || pid == 0x0565; // BlackShark V2 HyperSpeed, cable / receiver
            bool mouse = pid == 0x00AA || pid == 0x00AB;   // Basilisk V3 Pro, cable / receiver
            if (vid != 0x1532 || (!headset && !mouse) || String.IsNullOrEmpty(instanceId) ||
                !instanceId.StartsWith(@"USB\VID_1532&PID_" + pid.ToString("X4") + @"\", StringComparison.OrdinalIgnoreCase))
                return null;

            // Bound the wait even if a USB driver stalls. A hung device never
            // starts additional workers. Cancel only this handle's I/O.
            lock (Pending) { if (!Pending.Add(instanceId)) return null; }
            using (var stop = new CancellationTokenSource())
            {
                CancellationToken token = stop.Token;
                var reading = Task.Run(delegate
                {
                    try { return Query(instanceId, headset, pid == 0x0565, token); }
                    finally { lock (Pending) { Pending.Remove(instanceId); } }
                });
                if (reading.Wait(650)) return reading.Result;
                stop.Cancel();
                return null;
            }
        }

        private static Battery Query(string id, bool headset, bool wirelessHeadset, CancellationToken token)
        {
            int root;
            if (CM_Locate_DevNodeW(out root, id, 0) != 0) return null;
            // Resolve the child of the exact USB instance. Another receiver
            // with the same VID/PID must not be used in its place.
            foreach (int usbInterface in Children(root))
            foreach (int collection in Children(usbInterface))
            {
                var name = new StringBuilder(200);
                if (CM_Get_Device_IDW(collection, name, name.Capacity, 0) != 0) continue;
                string hidId = name.ToString();
                if (!hidId.StartsWith(@"HID\", StringComparison.OrdinalIgnoreCase) ||
                    hidId.IndexOf(headset ? "&MI_03" : "&MI_00", StringComparison.OrdinalIgnoreCase) < 0) continue;
                Guid hid = new Guid("4d1e55b2-f16f-11cf-88cb-001111000030");
                var paths = new byte[2048];
                if (CM_Get_Device_Interface_ListW(ref hid, hidId, paths, paths.Length / 2, 0) != 0) continue;
                string path = Encoding.Unicode.GetString(paths).Split('\0')[0];
                if (String.IsNullOrEmpty(path)) continue;
                if (token.IsCancellationRequested) return null;
                using (var metadata = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                {
                    if (metadata.IsInvalid || !Matches(metadata, headset)) continue;
                }
                using (var handle = CreateFile(path, headset ? 0xC0000000u : 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                {
                    if (handle.IsInvalid) continue;
                    using (token.Register(delegate { CancelIoEx(handle, IntPtr.Zero); }))
                    {
                        if (token.IsCancellationRequested) return null;
                        int value = headset ? ReadHeadset(handle, 0x21, wirelessHeadset, token) : ReadMouse(handle, 0x80);
                        if (value < 0 || (headset && value > 100) || token.IsCancellationRequested) return null;
                        int charging = headset ? ReadHeadset(handle, 0x2A, wirelessHeadset, token) : ReadMouse(handle, 0x84);
                        int percent = headset ? value : (value * 100 + 127) / 255;
                        return new Battery(percent, charging < 0 ? (bool?)null : charging > 0, "Razer HID");
                    }
                }
            }
            return null;
        }

        private static IEnumerable<int> Children(int parent)
        {
            int child;
            if (CM_Get_Child(out child, parent, 0) != 0) yield break;
            do { yield return child; } while (CM_Get_Sibling(out child, child, 0) == 0);
        }

        private static bool Matches(SafeFileHandle handle, bool headset)
        {
            IntPtr data;
            if (!HidD_GetPreparsedData(handle, out data)) return false;
            try
            {
                // HIDP_CAPS begins with usage, page and input/output/feature sizes.
                var caps = new ushort[32];
                if (HidP_GetCaps(data, caps) != 0x110000) return false;
                return headset ? caps[0] == 1 && caps[1] == 0xFF14 && caps[2] == 64 && caps[3] == 64
                               : caps[0] == 2 && caps[1] == 1 && caps[4] == 91;
            }
            finally { HidD_FreePreparsedData(data); }
        }

        // Protocol references: github.com/openrazer/openrazer, driver/
        // razermouse_driver.c and razerchromacommon.c, class 07 GETs.
        private static int ReadMouse(SafeFileHandle handle, byte command)
        {
            var request = new byte[91];
            request[2] = 0x1F;
            request[6] = 2;
            request[7] = 7;
            request[8] = command;
            request[89] = Xor(request, 3, 89);
            var reply = new byte[91];
            // Read immediately to minimize overlap with Synapse. Retry once
            // if a concurrent poll replaced our reply. Busy receivers need
            // a little more time, offline receivers never count as 0%.
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (!HidD_SetFeature(handle, request, request.Length)) return -1;
                for (int poll = 0; poll < 3; poll++)
                {
                    if (!HidD_GetFeature(handle, reply, reply.Length)) return -1;
                    if (reply[2] != request[2] || reply[6] != 2 || reply[7] != 7 ||
                        reply[8] != command || reply[89] != Xor(reply, 3, 89)) break;
                    if (reply[1] == 2) return reply[10];
                    if (reply[1] != 1 || poll == 2) return -1;
                    Thread.Sleep(3);
                }
            }
            return -1;
        }

        // MediaTek report 02. See the protocol register map at
        // github.com/justik13/razer-blackshark-v2-hyperspeed-webhid.
        private static int sequence;
        private static int ReadHeadset(SafeFileHandle handle, byte command, bool wireless, CancellationToken token)
        {
            var request = new byte[64];
            request[0] = 2;
            request[2] = (byte)(0x60 | (Interlocked.Increment(ref sequence) & 31));
            request[6] = 4;
            request[9] = (byte)(wireless ? 0x80 : 0); // zero addresses the USB cable directly
            request[10] = command;
            request[62] = Xor(request, 0, 62);
            int length;
            if (!WriteFile(handle, request, 64, out length, IntPtr.Zero) || length != 64) return -1;
            var reply = new byte[64];
            while (!token.IsCancellationRequested && ReadFile(handle, reply, 64, out length, IntPtr.Zero))
            {
                if (length != 64 || reply[0] != 2 || reply[2] != request[2] || reply[10] != command) continue;
                if (reply[1] != 2 || reply[11] != 1 || reply[12] < 1 || reply[62] != Xor(reply, 1, 62)) return -1;
                return reply[13];
            }
            return -1;
        }

        private static byte Xor(byte[] frame, int start, int end)
        {
            byte result = 0;
            for (int i = start; i < end; i++) result ^= frame[i];
            return result;
        }

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int CM_Locate_DevNodeW(out int node, string id, int flags);
        [DllImport("cfgmgr32.dll")] private static extern int CM_Get_Child(out int child, int parent, int flags);
        [DllImport("cfgmgr32.dll")] private static extern int CM_Get_Sibling(out int sibling, int node, int flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int CM_Get_Device_IDW(int node, StringBuilder name, int count, int flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int CM_Get_Device_Interface_ListW(ref Guid type, string id, [Out] byte[] paths, int count, int flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr sa, uint mode, uint flags, IntPtr template);
        [DllImport("kernel32.dll")] private static extern bool CancelIoEx(SafeFileHandle file, IntPtr overlapped);
        [DllImport("kernel32.dll")] private static extern bool ReadFile(SafeFileHandle file, [Out] byte[] report, int size, out int count, IntPtr overlapped);
        [DllImport("kernel32.dll")] private static extern bool WriteFile(SafeFileHandle file, byte[] report, int size, out int count, IntPtr overlapped);
        [DllImport("hid.dll")] private static extern int HidP_GetCaps(IntPtr data, [Out] ushort[] caps);
        [DllImport("hid.dll")][return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_GetPreparsedData(SafeFileHandle file, out IntPtr data);
        [DllImport("hid.dll")][return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")][return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_SetFeature(SafeFileHandle file, byte[] report, int size);
        [DllImport("hid.dll")][return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_GetFeature(SafeFileHandle file, [In, Out] byte[] report, int size);
    }
}
