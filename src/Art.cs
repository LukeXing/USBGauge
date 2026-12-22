using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace USBGauge
{
    internal static class Art
    {
        public static readonly Color Background = Rgb(0x14171D), Panel = Rgb(0x20242C),
            Hover = Rgb(0x262B34), Line = Rgb(0x2E333C), Muted = Rgb(0xA2ABB9),
            Ink = Rgb(0xF2F4F7), Accent = Rgb(0x70E6C1), Ocean = Rgb(0x1B3836),
            Warm = Rgb(0xFFC36A), Error = Rgb(0xFF8A87);
        public static Color Rgb(int rgb) { return Color.FromArgb(255, Color.FromArgb(rgb)); }

        public static GraphicsPath Box(float x, float y, float w, float h, float r)
        {
            var p = new GraphicsPath();
            float d = Math.Min(r * 2, Math.Min(w, h));
            p.AddArc(x, y, d, d, 180, 90);
            p.AddArc(x + w - d, y, d, d, 270, 90);
            p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            p.AddArc(x, y + h - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Fill(Graphics g, Color color, float x, float y, float w, float h, float r)
        {
            if (w <= 0 || h <= 0) return;
            using (var brush = new SolidBrush(color))
            using (var path = Box(x, y, w, h, r)) g.FillPath(brush, path);
        }

        public static void Logo(Graphics g, float x, float y, float size)
        {
            var state = g.Save();
            g.TranslateTransform(x, y);
            g.ScaleTransform(size / 32f, size / 32f);
            using (var tile = Box(0, 0, 32, 32, 9))
            using (var gradient = new LinearGradientBrush(new Point(0, 0), new Point(25, 32), Rgb(0xA3F8D3), Rgb(0x37C8AC)))
                g.FillPath(gradient, tile);
            using (var wire = new Pen(Background, 2.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var dark = new SolidBrush(Background))
            {
                g.DrawLine(wire, 12, 6, 12, 11);
                g.DrawLine(wire, 20, 6, 20, 11);
                g.DrawLine(wire, 16, 20, 16, 26);
                using (var body = new GraphicsPath())
                {
                    body.AddLine(8, 10, 24, 10);
                    body.AddLine(24, 10, 24, 14);
                    body.AddArc(8, 6, 16, 16, 0, 180);
                    body.CloseFigure();
                    g.FillPath(dark, body);
                }
                Fill(g, Accent, 12, 13, 8, 2.5f, 1.25f);
            }
            g.Restore(state);
        }

        static void LineTo(Graphics g, Pen p, params int[] coords)
        {
            var points = new Point[coords.Length / 2];
            for (int i = 0; i < points.Length; i++) points[i] = new Point(coords[i * 2], coords[i * 2 + 1]);
            g.DrawLines(p, points);
        }

        public static void Glyph(Graphics g, string kind, Color color, float x, float y, float size)
        {
            var state = g.Save();
            g.TranslateTransform(x, y);
            g.ScaleTransform(size / 24f, size / 24f);
            using (var b = new SolidBrush(color))
            using (var p = new Pen(color, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                switch (kind)
                {
                    case "Mouse":
                        using (var path = Box(5, 2, 14, 20, 7)) g.DrawPath(p, path);
                        g.DrawLine(p, 12, 6, 12, 10); break;
                    case "Headset":
                        g.DrawArc(p, 3, 3, 18, 18, 180, 180);
                        using (var left = Box(3, 12, 5, 8, 2)) g.DrawPath(p, left);
                        using (var right = Box(16, 12, 5, 8, 2)) g.DrawPath(p, right);
                        break;
                    case "Keyboard": case "Keypad":
                        using (var outer = Box(1, 5, 22, 14, 3)) g.DrawPath(p, outer);
                        for (int i = 5; i <= 19; i += 3)
                        {
                            g.FillEllipse(b, i - 1, 8, 1.8f, 1.8f);
                            g.FillEllipse(b, i - 1, 11, 1.8f, 1.8f);
                        }
                        g.DrawLine(p, 8, 16, 16, 16); break;
                    case "Microphone":
                        using (var mic = Box(8, 2, 8, 13, 4)) g.DrawPath(p, mic);
                        g.DrawArc(p, 5, 5, 14, 14, 0, 180);
                        g.DrawLine(p, 12, 19, 12, 22); break;
                    case "Camera":
                        using (var lens = Box(2, 4, 20, 14, 4)) g.DrawPath(p, lens);
                        g.DrawEllipse(p, 8, 7, 8, 8);
                        g.DrawLine(p, 8, 21, 16, 21); break;
                    case "Bluetooth":
                        LineTo(g,p,5,6,17,17,11,22,11,2,17,7,5,18); break;
                    case "Audio":
                        LineTo(g,p,3,9,7,9,13,4,13,20,7,15,3,15,3,9);
                        g.DrawArc(p, 10, 7, 9, 10, -55, 110); break;
                    case "Hub": case "Controller":
                        using (var hub = Box(2, 10, 20, 9, 2)) g.DrawPath(p, hub);
                        g.DrawLine(p, 12, 10, 12, 4);
                        for (int i = 6; i <= 18; i += 6) g.DrawLine(p, i, 14, i, 15);
                        break;
                    case "Power":
                        g.FillPolygon(b, new Point[] { new Point(14,1),new Point(4,14),new Point(11,14),
                            new Point(9,23),new Point(20,9),new Point(13,9) }); break;
                    case "Lighting":
                        g.DrawEllipse(p,7,7,10,10);
                        for (int i = 0; i < 8; i++)
                        {
                            double a = Math.PI * i / 4;
                            float c = (float)Math.Cos(a), s = (float)Math.Sin(a);
                            g.DrawLine(p,12+8*c,12+8*s,12+10*c,12+10*s);
                        }
                        break;
                    case "Storage":
                        using (var drive = Box(3,4,18,16,3)) g.DrawPath(p,drive);
                        g.DrawLine(p,3,13,21,13); g.DrawLine(p,16,16,17,16); break;
                    case "Favorite": case "Star":
                        var star = new PointF[10];
                        for (int i = 0; i < 10; i++)
                        {
                            double a = i * Math.PI / 5 - Math.PI / 2, r = i % 2 == 0 ? 10.8 : 5.5;
                            star[i] = new PointF((float)(12 + r * Math.Cos(a)), (float)(12 + r * Math.Sin(a)));
                        }
                        if (kind == "Favorite") g.FillPolygon(b, star); else g.DrawPolygon(p, star);
                        break;
                    case "Close": g.DrawLine(p,6,6,18,18); g.DrawLine(p,6,18,18,6); break;
                    case "Minimize": g.DrawLine(p,5,13,19,13); break;
                    case "Pin":
                        LineTo(g,p,6,4,18,4,16,4,16,10,20,15,4,15,8,10,8,4);
                        g.DrawLine(p,12,15,12,21); break;
                    case "Back": LineTo(g,p,11,5,4,12,11,19); g.DrawLine(p,5,12,20,12); break;
                    case "Next": LineTo(g,p,9,5,16,12,9,19); break;
                    case "Down": LineTo(g,p,5,9,12,16,19,9); break;
                    case "Refresh":
                        g.DrawArc(p,4,4,16,16,0,307);
                        LineTo(g,p,20,4,20,10,14,10); break;
                    case "Launch":
                        LineTo(g,p,13,4,20,4,20,11); g.DrawLine(p,20,4,10,14);
                        LineTo(g,p,9,5,4,5,4,20,19,20,19,15); break;
                    default:
                        LineTo(g,p,12,21,12,3,10,6,14,6,12,3);
                        LineTo(g,p,12,17,6,13,6,10); LineTo(g,p,12,14,18,11,18,8);
                        g.FillEllipse(b,4,8,4,4); g.FillRectangle(b,16,6,4,4); g.FillEllipse(b,9,17,6,6); break;
                }
            }
            g.Restore(state);
        }
    }
}
