using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace USBGauge
{
    internal static class Checks
    {
        [STAThread]
        static int Main(string[] args)
        {
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var watch = Stopwatch.StartNew();
                var devices = Devices.Scan();
                Console.WriteLine("{0} devices, {1} ms", devices.Count, watch.ElapsedMilliseconds);
                foreach (var item in devices)
                    Console.WriteLine("{0}  {1}  {2}  {3}", item.Code, item.Name, item.Link,
                        item.Level == null ? item.State : item.Level.Percent + "% " + item.State + " via " + item.Level.Source);
                if (args.Contains("--scan")) return 0;
                using (var form = new Gauge(new Preferences(false))) form.Check(devices);
                Console.WriteLine("All checks passed");
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        }
    }

    internal sealed partial class Gauge
    {
        protected override bool ShowWithoutActivation { get { return true; } }
        static void Require(bool ok, string test)
        {
            if (!ok) throw new Exception(test);
        }
        void Render(string path)
        {
            using (var image = new Bitmap(Width, Height))
            {
                DrawToBitmap(image, new Rectangle(0, 0, Width, Height));
                if (path != null) image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, path + ".png"), ImageFormat.Png);
            }
        }
        void Choose(string hint)
        {
            Render(null);
            var button = targets.First(t => t.Tip.StartsWith(hint));
            var click = new MouseEventArgs(MouseButtons.Left, 1,
                Px(button.Rect.X + button.Rect.Width / 2), Px(button.Rect.Y + button.Rect.Height / 2), 0);
            OnMouseDown(click);
            OnMouseUp(click);
            OnMouseLeave(EventArgs.Empty);
        }
        internal void Check(List<Device> live)
        {
            // Render real WinForms child controls without displaying a desktop window.
            Shown -= StartScanning;
            ShowInTaskbar = false;
            Opacity = 0;
            Show();
            Application.DoEvents();
            Require(live.All(d => !d.Id.Contains("&MI_") && !string.IsNullOrWhiteSpace(d.Name)), "physical instances");
            Require(live.Select(d => d.Id).Distinct().Count() == live.Count, "no duplicate instance");
            Require(live.All(d => d.Level == null || (d.Level.Percent >= 0 && d.Level.Percent <= 100)), "battery range");
            LoadDevices(live);
            Render("devices");
            if (system.Count > 0)
            {
                ScrollBy(maxOffset);
                Choose("Show system devices");
                Require(expanded && visible.Count + system.Count == live.Count, "show hubs");
                Render("expanded");
                ScrollBy(-maxOffset);
                expanded = false;
            }
            Choose("Batteries");
            Require(visible.Count == live.Count(d => d.Level != null), "battery filter");
            Render("batteries");
            if (visible.Count > 0) { ShowDetail(visible[0]); Render("details"); ShowDetail(null); }
            var a = new Device { Id = "a", Name = "Keyboard", Kind = "Keyboard", Port = "Port 1", Level = new Battery(0, false, "Test") };
            var b = new Device { Id = "b", Name = "Keyboard", Kind = "Keyboard", Port = "Port 2" };
            var pair = new List<Device> { a, b };
            LoadDevices(pair);
            Require(visible.Count == 1 && visible[0] == a, "zero differs from unavailable");
            Choose("Keyboard");
            Require(detail == a && editor.Visible && editor.Text == a.Name, "click row");
            Choose("Add to favorites");
            editor.Text = "Desk";
            Choose("Save");
            Require(prefs.Label(a) == "Desk" && prefs.Label(b) == "Keyboard", "rename by instance");
            Choose("Back to devices");
            Choose("Favorites");
            Require(visible.SequenceEqual(new[] { a }), "favorites filter");
            Choose("Desk");
            editor.Text = " ";
            SaveName();
            Require(prefs.Label(a) == a.Name, "reset name");
            Render(null);
            var save = targets.First(t => t.Tip == "Save").Rect;
            var click = new MouseEventArgs(MouseButtons.Left, 1, Px(save.X + 4), Px(save.Y + 4), 0);
            OnMouseDown(click);
            LoadDevices(new List<Device> { b });
            OnMouseUp(click);
            Require(detail == null && visible.Count == 0 && !editor.Visible, "unplug and fall back to list");
            LoadDevices(new List<Device>());
            Render(null);
            Require(Razer.Read(0x1532, 0x0001, "irrelevant") == null, "ignore unsupported HID");
            var now = new DateTime(2026, 4, 3, 12, 0, 0);
            string line = "[2026-04-03 11:59:30.000] |wl_device_comm| response: {\"result\":{\"battery\":37,\"is_charging\":true},\"method\":\"device.status\"}";
            var micro = Micro.ParseTail(line, now);
            Require(micro != null && micro.Percent == 37 && micro.Charging == true, "recent Micro");
            Require(Micro.ParseTail(line, now.AddMinutes(3)) == null, "stale Micro");
            Require(Micro.ParseTail(line.Replace("37", "125"), now) == null, "invalid Micro");
            Require(Micro.ParseTail(line + "\n[2026-04-03 11:59:40.000] |wl_device_comm| Disconnecting serial device", now) == null, "disconnected Micro");
            // Public documentation uses fixtures, never screenshots of the host inventory.
            SelectTab(0);
            notice = "";
            var sample = new List<Device> {
                new Device { Id = "mouse", Name = "Wireless mouse", Kind = "Mouse", Link = "USB receiver", Level = new Battery(18, false, "Sample") },
                new Device { Id = "headset", Name = "Studio headset", Kind = "Headset", Link = "USB cable", Level = new Battery(74, true, "Sample") },
                new Device { Id = "keyboard", Name = "Mechanical keyboard", Kind = "Keyboard", Port = "Port 3  ·  Hub 1" },
                new Device { Id = "mic", Name = "USB microphone", Kind = "Microphone", Port = "Port 4  ·  Hub 1" },
                new Device { Id = "hub", Name = "USB hub", Kind = "Hub", SystemDevice = true }
            };
            prefs.Favorites.Clear();
            prefs.Favorites.Add(prefs.KeyFor(sample[1]));
            LoadDevices(sample);
            updated = now.AddHours(2).AddMinutes(35);
            Render("sample");
            Console.WriteLine("Inventory, views, grouping, input, preferences, unplug and battery checks passed.");
        }
    }
}
