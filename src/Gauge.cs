using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace USBGauge
{
    internal sealed partial class Gauge : Form
    {
        const int W = 406, Row = 61, ListY = 106, Foot = 48, GroupHeight = 44;
        readonly Preferences prefs;
        readonly TextBox editor = new TextBox();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly ToolTip tip = new ToolTip { ShowAlways = true, InitialDelay = 425 };
        readonly Timer periodic = new Timer { Interval = 60000 };
        readonly Timer plugged = new Timer { Interval = 750 };
        readonly Timer clearNotice = new Timer { Interval = 2800 };
        readonly HashSet<string> low = new HashSet<string>();
        readonly float scale;
        readonly List<Device> items = new List<Device>();
        List<Device> visible = new List<Device>(), system = new List<Device>();
        Device detail;
        int height, offset, maxOffset, focus = -1;
        bool expanded, scanning, queued, placed, failed, disposed;
        string notice = "";
        DateTime updated;

        public Gauge(Preferences settings)
        {
            prefs = settings;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            TopMost = prefs.Pinned;
            BackColor = Art.Background;
            Text = "USB Gauge";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            KeyPreview = true;
            DoubleBuffered = true;
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
            editor.BorderStyle = BorderStyle.None;
            editor.BackColor = Art.Panel;
            editor.ForeColor = Art.Ink;
            editor.Font = new Font("Segoe UI", 14 * scale, FontStyle.Regular, GraphicsUnit.Pixel);
            editor.MaxLength = 52;
            editor.Visible = false;
            editor.SetBounds(Px(31), Px(291), Px(251), Px(23));
            editor.GotFocus += delegate { focus = -1; Invalidate(); };
            Controls.Add(editor);

            tray.Icon = Icon;
            tray.Text = Text;
            tray.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Reveal(); };
            tray.ContextMenuStrip = new ContextMenuStrip();
            tray.ContextMenuStrip.Items.Add("Open USB Gauge", null, delegate { Reveal(); });
            tray.ContextMenuStrip.Items.Add("Refresh now", null, delegate { RefreshDevices(); });
            tray.ContextMenuStrip.Items.Add("Exit", null, delegate { Close(); });
            periodic.Tick += delegate { RefreshDevices(); };
            plugged.Tick += delegate { plugged.Stop(); RefreshDevices(); };
            clearNotice.Tick += delegate { clearNotice.Stop(); notice = ""; Invalidate(); };
            Shown += StartScanning;
            FormClosed += delegate { prefs.Save(); };
            LayoutView();
        }

        void StartScanning(object sender, EventArgs e)
        {
            periodic.Start();
            RefreshDevices();
        }

        int Px(int v) { return (int)Math.Round(v * scale); }
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int corner = 2, dark = 1;
            DwmSetWindowAttribute(Handle, 33, ref corner, 4);
            DwmSetWindowAttribute(Handle, 20, ref dark, 4);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !disposed)
            {
                disposed = true;
                periodic.Dispose();
                plugged.Dispose();
                clearNotice.Dispose();
                tip.Dispose();
                tray.Visible = false;
                tray.ContextMenuStrip.Dispose();
                tray.Dispose();
                foreach (var font in fonts.Values) font.Dispose();
                editor.Font.Dispose();
            }
            base.Dispose(disposing);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            // Debounce tree changes and rescan on resume. No WMI subscription.
            if ((m.Msg == 0x219 && (int)m.WParam == 7) || (m.Msg == 0x218 && (int)m.WParam == 18))
            {
                plugged.Stop();
                plugged.Start();
            }
        }

        public void Reveal()
        {
            if (!Visible) Show();
            tray.Visible = false;
            WindowState = FormWindowState.Normal;
            LayoutView();
            Activate();
            BringToFront();
            RefreshDevices();
        }

        async void RefreshDevices()
        {
            if (scanning) { queued = true; return; }
            scanning = true;
            Invalidate();
            try
            {
                var next = await Task.Run(() => Devices.Scan());
                if (IsDisposed) return;
                LoadDevices(next);
            }
            catch (Exception)
            {
                if (!IsDisposed)
                {
                    failed = true;
                    tray.Text = "USB Gauge · Scan failed";
                }
            }
            finally
            {
                scanning = false;
                if (!IsDisposed)
                {
                    Invalidate();
                    if (queued) { queued = false; plugged.Start(); }
                }
            }
        }

        internal void LoadDevices(List<Device> next)
        {
            updated = DateTime.Now;
            failed = false;
            items.Clear();
            items.AddRange(next);
            if (detail != null)
            {
                detail = items.FirstOrDefault(d => d.Id == detail.Id);
                if (detail == null) { editor.Visible = false; Notify("Device unplugged"); }
            }
            var batteryItems = items.Where(d => d.Level != null).OrderBy(d => d.Level.Percent).ToList();
            string levels = string.Join("  ·  ", batteryItems.Select(d => d.Kind + " " + d.Level.Percent + "%"));
            string summary = "USB Gauge" + (levels.Length == 0 ? "  ·  " + items.Count + " connected" : "  ·  " + levels);
            tray.Text = summary.Length > 63 ? summary.Substring(0, 60) + "…" : summary;
            low.RemoveWhere(id => !items.Any(d => d.Id == id));
            foreach (Device d in batteryItems)
            {
                if (d.Level.Percent > 20 || d.Level.Charging == true) low.Remove(d.Id);
                else if (tray.Visible && low.Add(d.Id))
                    tray.ShowBalloonTip(5000, "Low battery", prefs.Label(d) + " is at " + d.Level.Percent + "%.", ToolTipIcon.Warning);
            }
            LayoutView();
        }

        bool Favorite(Device d) { return prefs.Favorites.Contains(prefs.KeyFor(d)); }
        void LayoutView()
        {
            // An unplug or refresh can replace the selected device mid-click.
            pressed = null;
            targets.Clear();
            var sorted = items.OrderByDescending(d => d.Level != null)
                .ThenByDescending(d => Favorite(d)).ThenBy(d => d.Level == null ? 101 : d.Level.Percent)
                .ThenBy(d => prefs.Label(d), StringComparer.CurrentCultureIgnoreCase).ThenBy(d => d.Port).ToList();
            system = prefs.Tab == 0 ? sorted.Where(d => d.SystemDevice && !Favorite(d) && d.Level == null && d.Problem == 0).ToList()
                                    : new List<Device>();
            visible = sorted.Where(d => prefs.Tab == 1 ? d.Level != null :
                prefs.Tab == 2 ? Favorite(d) : !system.Contains(d)).ToList();
            int total = visible.Count * Row + (system.Count == 0 ? 0 : GroupHeight + (expanded ? system.Count * Row : 0));
            Point anchor = placed ? Location : (prefs.Position ?? Screen.PrimaryScreen.WorkingArea.Location);
            var area = Screen.FromPoint(anchor).WorkingArea;
            int cap = Math.Max(100, Math.Min(7 * Row + GroupHeight, (int)(area.Height / scale) - ListY - Foot - 32));
            int listHeight = Math.Min(cap, Math.Max(130, total));
            maxOffset = Math.Max(0, total - listHeight);
            offset = Math.Min(offset, maxOffset);
            height = detail == null ? ListY + listHeight + Foot : 437;
            ClientSize = new Size(Px(W), Px(height));
            if (!placed && !prefs.Position.HasValue)
                anchor = new Point(area.Right - Width - Px(20), area.Bottom - Height - Px(20));
            else if (!prefs.Position.HasValue && placed)
                anchor.Y = area.Bottom - Height - Px(20);
            Location = new Point(Math.Max(area.Left, Math.Min(anchor.X, area.Right - Width)),
                                 Math.Max(area.Top, Math.Min(anchor.Y, area.Bottom - Height)));
            placed = true;
            focus = -1;
            Invalidate();
        }

        void MinimizeToTray()
        {
            tray.Visible = true;
            Hide();
        }

        void Notify(string message)
        {
            notice = message;
            clearNotice.Stop();
            clearNotice.Start();
            Invalidate();
        }

        void Persist()
        {
            if (!prefs.Save()) Notify("Could not save preferences");
        }
        void SelectTab(int tab)
        {
            detail = null;
            editor.Visible = false;
            offset = 0;
            prefs.Tab = tab;
            LayoutView();
            Persist();
        }
        void ShowDetail(Device d)
        {
            detail = d;
            editor.Visible = d != null;
            if (d != null) { editor.Text = prefs.Label(d); editor.Select(0, 0); }
            ActiveControl = null;
            LayoutView();
        }
        void SaveName()
        {
            prefs.Rename(detail, editor.Text);
            editor.Text = prefs.Label(detail);
            ActiveControl = null;
            Notify("Display name saved");
            Persist();
        }
        void ToggleFavorite()
        {
            string id = prefs.KeyFor(detail);
            if (!prefs.Favorites.Remove(id)) prefs.Favorites.Add(id);
            Notify(Favorite(detail) ? "Added to favorites" : "Removed from favorites");
            Persist();
        }
        void CopyId()
        {
            try { Clipboard.SetText(detail.Id); Notify("Device ID copied"); }
            catch (ExternalException) { Notify("Clipboard is busy"); }
        }
        void Properties()
        {
            if (detail.Id.Contains("\"")) { Notify("Invalid device ID"); return; }
            try
            {
                Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "rundll32.exe"),
                    "devmgr.dll,DeviceProperties_RunDLL /DeviceID \"" + detail.Id + "\"")
                    { UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory });
            }
            catch (Exception) { Notify("Cannot open Windows properties"); }
        }

        sealed class Target
        {
            public Rectangle Rect;
            public Action Run;
            public string Tip;
        }
        readonly List<Target> targets = new List<Target>();
        Point pointer = new Point(-1, -1);
        Point? dragging;
        Target pressed;
        Point Logical(Point pt) { return new Point((int)(pt.X / scale), (int)(pt.Y / scale)); }
        Target Hit() { return targets.LastOrDefault(t => t.Rect.Contains(pointer)); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            focus = -1;
            ActiveControl = null;
            pointer = Logical(e.Location);
            pressed = Hit();
            if (pressed == null && pointer.Y < 56) dragging = e.Location;
            Invalidate();
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (dragging.HasValue)
            {
                dragging = null;
                prefs.Position = Location;
                LayoutView();
                prefs.Position = Location;
                Persist();
            }
            pointer = Logical(e.Location);
            var button = pressed;
            pressed = null;
            if (button != null && button.Rect.Contains(pointer))
            {
                tip.SetToolTip(this, null);
                button.Run();
            }
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging.HasValue && e.Button == MouseButtons.Left)
            {
                Location = Point.Subtract(Cursor.Position, new Size(dragging.Value));
                return;
            }
            dragging = null;
            var before = Hit();
            pointer = Logical(e.Location);
            var after = Hit();
            if (before != after)
            {
                tip.SetToolTip(this, after == null ? null : after.Tip);
                Cursor = after == null ? Cursors.Default : Cursors.Hand;
                Invalidate();
            }
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            pointer = new Point(-1, -1);
            Cursor = Cursors.Default;
            tip.SetToolTip(this, null);
            Invalidate();
        }
        void ScrollBy(int distance)
        {
            if (detail != null) return;
            offset = Math.Max(0, Math.Min(maxOffset, offset + distance));
            focus = -1;
            tip.SetToolTip(this, null);
            Invalidate();
        }
        protected override void OnMouseWheel(MouseEventArgs e) { ScrollBy(-Math.Sign(e.Delta) * Row * 2); }
        protected override bool ProcessCmdKey(ref Message msg, Keys keys)
        {
            switch (keys)
            {
                case Keys.Escape: if (detail != null) ShowDetail(null); else Close(); return true;
                case Keys.F5: RefreshDevices(); return true;
                case Keys.Control | Keys.D1: SelectTab(0); return true;
                case Keys.Control | Keys.D2: SelectTab(1); return true;
                case Keys.Control | Keys.D3: SelectTab(2); return true;
                case Keys.Control | Keys.M: MinimizeToTray(); return true;
                case Keys.F2: if (detail != null) { editor.Focus(); editor.SelectAll(); } return true;
                case Keys.Enter: if (editor.Focused) { SaveName(); return true; } break;
                case Keys.Tab: case Keys.Tab | Keys.Shift:
                    ActiveControl = null;
                    if (targets.Count != 0)
                    {
                        focus = (focus + (keys == Keys.Tab ? 1 : -1) + targets.Count) % targets.Count;
                        Invalidate();
                    }
                    return true;
            }
            if (!editor.Focused)
            {
                if ((keys == Keys.Enter || keys == Keys.Space) && focus >= 0 && focus < targets.Count)
                    { targets[focus].Run(); return true; }
                if (keys == Keys.Down || keys == Keys.PageDown) { ScrollBy(keys == Keys.Down ? Row : Row * 5); return true; }
                if (keys == Keys.Up || keys == Keys.PageUp) { ScrollBy(keys == Keys.Up ? -Row : -Row * 5); return true; }
            }
            return base.ProcessCmdKey(ref msg, keys);
        }
    }
}
