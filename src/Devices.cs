using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace USBGauge
{
    internal sealed class Battery
    {
        public readonly int Percent;
        public readonly bool? Charging;
        public readonly string Source;

        public Battery(int percent, bool? charging, string source)
        {
            if (percent < 0 || percent > 100) throw new ArgumentOutOfRangeException("percent");
            Percent = percent;
            Charging = charging;
            Source = source;
        }
    }

    internal sealed class Device
    {
        public string Id, Name, Port, Kind, Link = "USB";
        public int Vid, Pid, Problem;
        public Battery Level;
        public bool SystemDevice;
        public bool CanReport;
        public string Code { get { return Vid.ToString("X4") + ":" + Pid.ToString("X4"); } }
        public bool IsMicro { get { return Vid == 0x303A && Pid == 0x8360; } }
        public string State
        {
            get
            {
                if (Problem != 0) return "Windows error " + Problem;
                if (Level == null) return CanReport ? "Battery unavailable" : "No battery data";
                if (Level.Charging == true) return "Charging";
                if (Level.Percent == 100) return "Full";
                return Level.Percent <= 20 ? "Low battery" : "Battery level";
            }
        }
    }

    // Read only present devnodes. A single mouse can expose a keyboard, a mouse
    // and many HID collections. Attribute data to its physical USB parent.
    internal static class Devices
    {
        const uint Present = 0x100;
        const uint BufferSmall = 0x1A;
        const string Cfg = "cfgmgr32.dll";
        [DllImport(Cfg, CharSet = CharSet.Unicode)]
        static extern uint CM_Get_Device_ID_List_Size(out uint length, string filter, uint flags);
        [DllImport(Cfg, CharSet = CharSet.Unicode)]
        static extern uint CM_Get_Device_ID_List(string filter, [Out] char[] ids, uint length, uint flags);
        [DllImport(Cfg, CharSet = CharSet.Unicode)]
        static extern uint CM_Locate_DevNode(out uint node, string id, uint flags);
        [DllImport(Cfg)]
        static extern uint CM_Get_Parent(out uint parent, uint node, uint flags);
        [DllImport(Cfg)]
        static extern uint CM_Get_DevNode_Status(out uint status, out uint problem, uint node, uint flags);
        [DllImport(Cfg, CharSet = CharSet.Unicode)]
        static extern uint CM_Get_DevNode_Property(uint node, ref Key key, out uint type, [Out] byte[] data, ref uint size, uint flags);

        [StructLayout(LayoutKind.Sequential)]
        struct Key
        {
            public Guid Format;
            public uint Id;
            public Key(uint id, string format = "a45c254e-df1c-4efd-8020-67d146a850e0")
            {
                Format = new Guid(format);
                Id = id;
            }
        }

        static readonly Key Description = new Key(2), Service = new Key(6), ClassName = new Key(9),
            Friendly = new Key(14), Location = new Key(15),
            BusName = new Key(4, "540b947e-8b40-45bc-a8a2-6a0b894cbda2"),
            BatteryLevel = new Key(2, "104ea319-6ee2-4701-bd47-8ddbf425bbe5");
        static readonly Regex Physical = new Regex(@"^USB\\VID_([0-9A-F]{4})&PID_([0-9A-F]{4})\\", RegexOptions.IgnoreCase);
        static readonly Regex PortName = new Regex(@"^Port_#0*(\d+)\.Hub_#0*(\d+)$");

        static string[] PresentIds()
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                uint length;
                uint result = CM_Get_Device_ID_List_Size(out length, null, Present);
                if (result != 0 || length == 0) throw new InvalidOperationException("Cannot enumerate USB devices.");
                var data = new char[length];
                result = CM_Get_Device_ID_List(null, data, length, Present);
                if (result == BufferSmall) continue; // A device arrived between calls.
                if (result == 0) return new string(data).Split(new char[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
                throw new InvalidOperationException("Windows device list unavailable.");
            }
            throw new InvalidOperationException("Devices are changing. Try again.");
        }

        static string Text(uint node, Key key)
        {
            var data = new byte[2048];
            uint length = (uint)data.Length, type;
            if (CM_Get_DevNode_Property(node, ref key, out type, data, ref length, 0) != 0 || type != 18) return "";
            return Encoding.Unicode.GetString(data, 0, (int)length).TrimEnd('\0').Trim();
        }

        static Battery WindowsBattery(uint node)
        {
            var data = new byte[4];
            uint length = 4, type;
            Key key = BatteryLevel;
            if (CM_Get_DevNode_Property(node, ref key, out type, data, ref length, 0) == 0 &&
                ((type == 3 && length == 1) || (type == 7 && length == 4)) && BitConverter.ToUInt32(data, 0) <= 100)
                return new Battery(data[0], null, "Windows device property");
            return null;
        }

        static Device Parent(uint node, Dictionary<uint, Device> roots)
        {
            for (int i = 0; i < 10; i++)
            {
                Device found;
                if (roots.TryGetValue(node, out found)) return found;
                uint parent;
                if (CM_Get_Parent(out parent, node, 0) != 0) break;
                node = parent;
            }
            return null;
        }

        static Device Describe(string id, Match match, uint node)
        {
            var d = new Device {
                Id = id, Vid = Convert.ToInt32(match.Groups[1].Value, 16),
                Pid = Convert.ToInt32(match.Groups[2].Value, 16),
                Port = PortName.Replace(Text(node, Location), "Port $1  ·  Hub $2"),
                Level = WindowsBattery(node)
            };
            uint status, problem;
            if (CM_Get_DevNode_Status(out status, out problem, node, 0) == 0 && (status & 0x400) != 0)
                d.Problem = (int)problem;
            string service = Text(node, Service).ToLowerInvariant();
            string bus = Text(node, BusName);
            d.Name = new[] { bus, Text(node, Friendly), Text(node, Description), "USB " + d.Code }
                .First(s => s.Length > 0 && s != "USB Composite Device" && s != "USB Input Device");
            d.Kind = "Device";
            if (service.StartsWith("usbhub")) { d.Kind = "Hub"; d.SystemDevice = true; }
            else if (service == "bthusb") { d.Kind = "Bluetooth"; d.SystemDevice = true; }
            else if (service == "usbstor" || service == "uaspstor") d.Kind = "Storage";
            switch (d.Code)
            {
                case "1532:00AA": d.Kind = "Mouse"; d.Link = "USB cable"; d.CanReport = true; break;
                case "1532:00AB": d.Kind = "Mouse"; d.Link = "USB receiver"; d.CanReport = true; break;
                case "1532:056E": case "1532:0565":
                    d.Name = "Razer BlackShark V2 HyperSpeed"; d.Kind = "Headset"; d.CanReport = true;
                    d.Link = d.Pid == 0x056E ? "USB cable" : "USB receiver"; break;
                case "046D:0AB7": d.Name = "Yeti Classic"; d.Kind = "Microphone"; break;
                case "303A:8360": d.Name = "Codex Micro"; d.Kind = "Keypad"; d.CanReport = true; break;
                case "0DB0:B202": d.Name = "Realtek USB Audio"; d.Kind = "Audio"; d.SystemDevice = true; break;
                case "1E71:2007": d.Kind = "Controller"; d.SystemDevice = true; break;
                case "1462:7D32": d.Kind = "Lighting"; d.SystemDevice = true; break;
            }
            return d;
        }

        static string Category(string name, HashSet<string> classes)
        {
            string n = name.ToLowerInvariant();
            if (classes.Contains("Camera") || classes.Contains("Image") || n.Contains("webcam")) return "Camera";
            if (classes.Contains("DiskDrive") || classes.Contains("USBSTOR")) return "Storage";
            if (n.Contains("headset") || n.Contains("headphone")) return "Headset";
            if (n.Contains("microphone")) return "Microphone";
            if (classes.Contains("MEDIA")) return "Audio";
            if (classes.Contains("Printer") || classes.Contains("PrintQueue")) return "Printer";
            if (classes.Contains("Net")) return "Network";
            if (classes.Contains("WPD")) return "Phone";
            if (n.Contains("mouse") || (classes.Contains("Mouse") && !classes.Contains("Keyboard"))) return "Mouse";
            if (classes.Contains("Keyboard") || n.Contains("keyboard")) return "Keyboard";
            return "Device";
        }

        public static List<Device> Scan()
        {
            var ids = PresentIds();
            var roots = new Dictionary<uint, Device>();
            var classes = new Dictionary<Device, HashSet<string>>();
            uint node;
            foreach (string id in ids)
            {
                Match match = Physical.Match(id);
                if (!match.Success || CM_Locate_DevNode(out node, id, 0) != 0) continue;
                Device d = Describe(id, match, node);
                roots[node] = d;
                classes[d] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Text(node, ClassName) };
            }

            foreach (string id in ids)
            {
                if (!id.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase) &&
                    !id.StartsWith(@"HID\", StringComparison.OrdinalIgnoreCase) &&
                    !id.StartsWith(@"USBSTOR\", StringComparison.OrdinalIgnoreCase)) continue;
                if (CM_Locate_DevNode(out node, id, 0) != 0 || roots.ContainsKey(node)) continue;
                Device d = Parent(node, roots);
                if (d == null || d.Kind == "Bluetooth") continue;
                classes[d].Add(Text(node, ClassName));
                if (d.Level == null) d.Level = WindowsBattery(node);
            }

            var devices = roots.Values.ToList();
            foreach (var d in devices)
                if (d.Kind == "Device") d.Kind = Category(d.Name, classes[d]);

            try
            {
                foreach (var pair in UsbBattery.ReadAll())
                {
                    if (CM_Locate_DevNode(out node, pair.Key, 0) != 0) continue;
                    Device d = Parent(node, roots);
                    if (d != null) d.Level = pair.Value;
                }
            }
            catch (Exception) { /* Missing driver or unavailable battery class. */ }

            bool uniqueMicro = devices.Count(d => d.IsMicro) == 1;
            foreach (Device d in devices)
            {
                if (d.Problem != 0) continue;
                try
                {
                    if (d.IsMicro && uniqueMicro) d.Level = Micro.Read(d.Vid, d.Pid, d.Id) ?? d.Level;
                    if (d.Vid == 0x1532) d.Level = Razer.Read(d.Vid, d.Pid, d.Id) ?? d.Level;
                }
                catch (Exception) { /* A vendor reader cannot take down the device list. */ }
            }
            return devices;
        }
    }
}
