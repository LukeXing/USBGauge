using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("USB Gauge")]
[assembly: AssemblyProduct("USB Gauge")]
[assembly: AssemblyDescription("USB devices and battery levels")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace USBGauge
{
    internal sealed class Preferences
    {
        private const string Key = @"Software\USBGauge";
        public Point? Position;
        public int Tab;
        public bool Pinned;
        public readonly HashSet<string> Favorites = new HashSet<string>();
        private readonly Dictionary<string, string> names = new Dictionary<string, string>();
        private readonly bool persist;

        public Preferences(bool persist)
        {
            this.persist = persist;
            if (!persist) return;
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(Key))
                {
                    if (key == null) return;
                    if (key.GetValue("X") is int && key.GetValue("Y") is int)
                        Position = new Point((int)key.GetValue("X"), (int)key.GetValue("Y"));
                    Pinned = object.Equals(key.GetValue("Pinned"), 1);
                    int tab;
                    if (int.TryParse(key.GetValue("Tab", 0).ToString(), out tab) && tab >= 0 && tab <= 2) Tab = tab;
                    foreach (var id in key.GetValue("Favorites") as string[] ?? new string[0]) Favorites.Add(id);
                    foreach (var entry in key.GetValueNames())
                        if (entry.StartsWith("Name-") && key.GetValue(entry) is string)
                            names[entry.Substring(5)] = (string)key.GetValue(entry);
                }
            }
            catch (Exception) { /* Read-only or damaged settings should not block launch. */ }
        }

        // Avoid persisting USB serial numbers or exposing them in the UI.
        readonly Dictionary<string, string> keys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public string KeyFor(Device d)
        {
            string key;
            if (keys.TryGetValue(d.Id, out key)) return key;
            using (var sha = SHA256.Create())
                key = Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(d.Id.ToUpperInvariant())));
            keys[d.Id] = key;
            return key;
        }
        public string Label(Device d)
        {
            string label;
            return names.TryGetValue(KeyFor(d), out label) ? label : d.Name;
        }
        public void Rename(Device d, string name)
        {
            string id = KeyFor(d);
            name = name.Trim();
            if (name.Length == 0 || name == d.Name) names.Remove(id);
            else names[id] = name;
        }
        public bool Save()
        {
            if (!persist) return true;
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(Key))
                {
                    if (Position.HasValue)
                    {
                        key.SetValue("X", Position.Value.X);
                        key.SetValue("Y", Position.Value.Y);
                    }
                    key.SetValue("Tab", Tab);
                    key.SetValue("Pinned", Pinned ? 1 : 0);
                    key.SetValue("Favorites", new List<string>(Favorites).ToArray(), RegistryValueKind.MultiString);
                    foreach (var entry in key.GetValueNames())
                        if (entry.StartsWith("Name-") && !names.ContainsKey(entry.Substring(5))) key.DeleteValue(entry, false);
                    foreach (var pair in names) key.SetValue("Name-" + pair.Key, pair.Value);
                }
                return true;
            }
            catch (Exception) { return false; }
        }
    }

    internal static class Program
    {
        [STAThread]
        static void Main()
        {
            bool first;
            using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\USBGauge.Show.85347286", out first))
            {
                if (!first) { wake.Set(); return; }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var form = new Gauge(new Preferences(true)))
                {
                    form.Shown += delegate
                    {
                        var wait = ThreadPool.RegisterWaitForSingleObject(wake, delegate
                        {
                            try { form.BeginInvoke(new Action(form.Reveal)); }
                            catch (InvalidOperationException) { }
                        }, null, Timeout.Infinite, false);
                        form.FormClosed += delegate { wait.Unregister(null); };
                    };
                    Application.Run(form);
                }
            }
        }
    }
}
