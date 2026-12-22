using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace USBGauge
{
    internal sealed partial class Gauge
    {
        readonly Dictionary<int, Font> fonts = new Dictionary<int, Font>();

        void Label(Graphics g, string text, int x, int y, int w, int h, int size, Color color,
                   bool strong = false, StringAlignment align = StringAlignment.Near)
        {
            int key = strong ? -size : size;
            Font font;
            if (!fonts.TryGetValue(key, out font))
            {
                font = new Font(strong ? "Segoe UI Semibold" : "Segoe UI", size, FontStyle.Regular, GraphicsUnit.Pixel);
                fonts[key] = font;
            }
            using (var b = new SolidBrush(color))
            using (var format = new StringFormat(StringFormatFlags.NoWrap) {
                LineAlignment = StringAlignment.Center, Alignment = align, Trimming = StringTrimming.EllipsisCharacter })
                g.DrawString(text, font, b, new RectangleF(x, y, w, h), format);
        }

        void Rule(Graphics g, int x, int y, int width)
        {
            using (var b = new SolidBrush(Art.Line)) g.FillRectangle(b, x, y, width, 1);
        }
        bool ButtonArea(Rectangle rect, string hint, Action run)
        {
            targets.Add(new Target { Rect = rect, Tip = hint, Run = run });
            return rect.Contains(pointer);
        }
        void IconButton(Graphics g, int x, int y, string icon, string hint, Action run, bool active = false)
        {
            bool over = ButtonArea(new Rectangle(x, y, 32, 32), hint, run);
            if (over || active) Art.Fill(g, active ? Art.Ocean : Art.Hover, x, y, 32, 32, 8);
            Art.Glyph(g, icon, active ? Art.Accent : over ? Art.Ink : Art.Muted, x + 6, y + 6, 20);
        }
        void TextButton(Graphics g, int x, int y, int w, string title, Action run, bool primary = false)
        {
            bool over = ButtonArea(new Rectangle(x, y, w, 38), title, run);
            Art.Fill(g, primary ? (over ? Art.Rgb(0x9BF7D8) : Art.Accent) : (over ? Art.Line : Art.Panel), x, y, w, 38, 9);
            Label(g, title, x, y, w, 38, 13, primary ? Art.Background : Art.Ink, true, StringAlignment.Center);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (scale == 0) return;
            var g = e.Graphics;
            g.ScaleTransform(scale, scale);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            targets.Clear();
            if (detail == null)
            {
                Art.Logo(g, 20, 17, 28);
                Label(g, "USB Gauge", 57, 11, 190, 39, 19, Art.Ink, true);
            }
            else
            {
                IconButton(g, 13, 14, "Back", "Back to devices  (Esc)", () => ShowDetail(null));
                Label(g, "Device details", 51, 11, 194, 39, 17, Art.Ink, true);
            }
            IconButton(g, 284, 14, "Pin", TopMost ? "Turn off always on top" : "Always on top", delegate
            {
                prefs.Pinned = TopMost = !TopMost;
                Persist();
                Invalidate();
            }, TopMost);
            IconButton(g, 320, 14, "Minimize", "Minimize to tray  (Ctrl+M)", MinimizeToTray);
            IconButton(g, 356, 14, "Close", "Exit USB Gauge", Close);
            if (detail == null) DrawList(g);
            else DrawDetail(g);

            int foot = height - Foot;
            Rule(g, 18, foot, W - 36);
            string message = notice.Length > 0 ? notice : scanning ? "Checking devices…" : failed ?
                "Scan failed  ·  Retry with F5" : updated == default(DateTime) ? "Starting…" : "Updated " + updated.ToString("h:mm tt");
            Art.Fill(g, failed ? Art.Error : scanning ? Art.Warm : Art.Accent, 23, foot + 21, 7, 7, 4);
            Label(g, message, 38, foot + 2, 238, 43, 12, Art.Muted);
            bool refresh = ButtonArea(new Rectangle(293, foot + 7, 95, 34), "Refresh  (F5)", RefreshDevices);
            if (refresh) Art.Fill(g, Art.Hover, 293, foot + 7, 95, 34, 8);
            Art.Glyph(g, "Refresh", Art.Accent, 302, foot + 16, 17);
            Label(g, "Refresh", 324, foot + 2, 66, 43, 13, Art.Accent, true);
            if (focus >= 0 && focus < targets.Count)
            {
                var rect = targets[focus].Rect;
                using (var pen = new Pen(Art.Accent))
                using (var path = Art.Box(rect.X, rect.Y, rect.Width, rect.Height, 8)) g.DrawPath(pen, path);
            }
            using (var edge = new Pen(Art.Rgb(0x393E47))) g.DrawRectangle(edge, 0, 0, W - 1, height - 1);
        }

        void TabButton(Graphics g, int tab, int x, int w, string text)
        {
            bool over = ButtonArea(new Rectangle(x, 64, w, 31), text + "  (Ctrl+" + (tab + 1) + ")", () => SelectTab(tab));
            bool active = prefs.Tab == tab;
            if (active || over) Art.Fill(g, active ? Art.Rgb(0x31413F) : Art.Hover, x, 64, w, 31, 8);
            Label(g, text, x, 63, w, 32, 13, active ? Art.Accent : over ? Art.Ink : Art.Muted, true, StringAlignment.Center);
        }
        void DrawList(Graphics g)
        {
            Art.Fill(g, Art.Panel, 18, 60, 370, 39, 11);
            TabButton(g, 0, 22, 117, "All devices  " + items.Count);
            TabButton(g, 1, 141, 122, "Batteries  " + items.Count(d => d.Level != null));
            TabButton(g, 2, 265, 119, "Favorites  " + items.Count(Favorite));
            int y = ListY - offset;
            var clip = g.Save();
            g.SetClip(new Rectangle(0, ListY, W, height - Foot - ListY));
            if (visible.Count == 0 && system.Count == 0)
            {
                bool waiting = updated == default(DateTime);
                string title = waiting ? (failed ? "Unable to scan" : "Looking for USB devices…") :
                    prefs.Tab == 1 ? "No battery readings" : prefs.Tab == 2 ? "No connected favorites" : "No USB devices found";
                string hint = waiting ? "" : prefs.Tab == 2 ? "Open a device and select the star." :
                    prefs.Tab == 1 ? "Only devices reporting a level appear here." : "Connect a device to see it here.";
                Label(g, title, 12, y + 32, W - 24, 30, 15, Art.Ink, true, StringAlignment.Center);
                Label(g, hint, 12, y + 62, W - 24, 28, 13, Art.Muted, false, StringAlignment.Center);
            }
            foreach (var d in visible)
            {
                DrawRow(g, d, y);
                y += Row;
            }
            if (system.Count > 0)
            {
                var row = Rectangle.Intersect(new Rectangle(15, y, W - 30, GroupHeight),
                    new Rectangle(0, ListY, W, height - Foot - ListY));
                if (!row.IsEmpty)
                {
                    bool over = ButtonArea(row, expanded ? "Collapse system devices" : "Show system devices", delegate
                    {
                        expanded = !expanded;
                        LayoutView();
                        if (expanded) ScrollBy(maxOffset);
                    });
                    if (over) Art.Fill(g, Art.Panel, 13, y + 3, W - 26, GroupHeight - 6, 9);
                    Art.Glyph(g, expanded ? "Down" : "Next", Art.Muted, 24, y + 14, 16);
                    Label(g, "Hubs & system devices", 47, y, 264, GroupHeight, 13, Art.Muted, true);
                    Label(g, system.Count.ToString(), 329, y, 49, GroupHeight, 13, Art.Muted, true, StringAlignment.Far);
                }
                y += GroupHeight;
                if (expanded)
                    foreach (var d in system) { DrawRow(g, d, y); y += Row; }
            }
            if (maxOffset > 0)
            {
                int span = height - Foot - ListY;
                float thumb = Math.Max(18f, (float)span * span / (span + maxOffset));
                Art.Fill(g, Art.Rgb(0x4A525F), W - 6, ListY + (span - thumb) * offset / maxOffset, 3, thumb, 2);
            }
            g.Restore(clip);
        }

        static Color LevelColor(Battery level)
        {
            return level.Charging == true || level.Percent > 20 ? Art.Accent : level.Percent <= 10 ? Art.Error : Art.Warm;
        }
        void DrawRow(Graphics g, Device d, int y)
        {
            int bottom = height - Foot;
            if (y + Row <= ListY || y >= bottom) return;
            var rect = Rectangle.Intersect(new Rectangle(12, y, W - 24, Row), new Rectangle(0, ListY, W, bottom - ListY));
            bool over = ButtonArea(rect, prefs.Label(d) + "  ·  " + d.Port, () => ShowDetail(d));
            if (over) Art.Fill(g, Art.Panel, 12, y + 1, W - 24, Row - 2, 11);
            else if (y > ListY) Rule(g, 73, y, W - 97);
            bool power = d.Level != null;
            Art.Fill(g, power ? Art.Ocean : over ? Art.Line : Art.Panel, 22, y + 11, 39, 39, 12);
            Art.Glyph(g, d.Kind, power ? Art.Accent : Art.Rgb(0xC3CCDA), 30, y + 19, 23);
            if (Favorite(d))
            {
                Art.Fill(g, Art.Background, 49, y + 36, 17, 17, 8);
                Art.Glyph(g, "Favorite", Art.Warm, 51, y + 38, 13);
            }
            string label = prefs.Label(d);
            if (power && label == d.Name && label == "Razer BlackShark V2 HyperSpeed")
                label = "BlackShark V2 HyperSpeed";
            Label(g, label, 72, y + 8, power ? 216 : 284, 23, 14, Art.Ink, true);
            string second = d.Link;
            if (d.Problem != 0 || power) second += "  ·  " + d.State;
            else if (d.CanReport) second += "  ·  Battery unavailable";
            else second = d.Kind + (d.Port.Length > 0 ? "  ·  " + d.Port : "  ·  USB");
            Label(g, second, 72, y + 31, power ? 208 : 285, 21, 12, d.Problem != 0 ? Art.Error : Art.Muted);
            if (power)
            {
                Color color = LevelColor(d.Level);
                if (d.Level.Charging == true) Art.Glyph(g, "Power", color, 288, y + 15, 15);
                Label(g, d.Level.Percent + "%", 301, y + 7, 59, 28, 16, color, true, StringAlignment.Far);
                Art.Fill(g, Art.Rgb(0x394149), 291, y + 39, 66, 5, 3);
                Art.Fill(g, color, 291, y + 39, 66 * d.Level.Percent / 100f, 5, 3);
            }
            Art.Glyph(g, "Next", over ? Art.Ink : Art.Rgb(0x727D8C), 369, y + 23, 15);
        }

        void DrawDetail(Graphics g)
        {
            bool favorite = Favorite(detail);
            Rule(g, 18, 60, W - 36);
            Art.Fill(g, Art.Ocean, 20, 77, 46, 46, 13);
            Art.Glyph(g, detail.Kind, Art.Accent, 30, 87, 26);
            Label(g, detail.Name, 78, 74, 267, 26, 15, Art.Ink, true);
            Label(g, detail.Kind + "  ·  " + detail.Link, 78, 99, 267, 23, 13, Art.Muted);
            IconButton(g, 354, 84, favorite ? "Favorite" : "Star", favorite ? "Remove from favorites" : "Add to favorites", ToggleFavorite, favorite);
            var level = detail.Level;
            Art.Fill(g, Art.Panel, 20, 140, 366, 75, 12);
            string source = level != null ? level.Source : detail.IsMicro ? "Requires a recent Work Louder Input reading" :
                detail.Link == "USB receiver" ? "The receiver has no current wireless reading." :
                detail.CanReport ? "No current response from the device." : "This connection reports no battery level.";
            Label(g, detail.State, 33, 147, 245, 25, 14, Art.Ink, true);
            if (level != null)
            {
                Label(g, level.Percent + "%", 284, 145, 88, 26, 16, LevelColor(level), true, StringAlignment.Far);
                Art.Fill(g, Art.Line, 34, 198, 338, 5, 3);
                Art.Fill(g, LevelColor(level), 34, 198, 338 * level.Percent / 100f, 5, 3);
            }
            Label(g, source, 33, 171, 340, 21, 12, Art.Muted);
            Label(g, detail.Port, 20, 220, 200, 30, 13, Art.Muted);
            Label(g, "VID / PID   " + detail.Code, 211, 220, 175, 30, 13, Art.Muted, false, StringAlignment.Far);
            Label(g, "Display name", 20, 253, 325, 24, 13, Art.Ink, true);
            Art.Fill(g, Art.Panel, 20, 281, 277, 38, 9);
            TextButton(g, 305, 281, 81, "Save", SaveName, true);
            TextButton(g, 20, 335, 137, "Copy device ID", CopyId);
            TextButton(g, 165, 335, 221, "Windows properties", Properties);
            Art.Glyph(g, "Launch", Art.Muted, 359, 346, 15);
        }
    }
}
