using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.IO;
using USBGauge;

static class MakeIcon
{
    static void Main(string[] args)
    {
        int[] sizes = {16, 20, 24, 32, 40, 48, 64, 128, 256};
        using (var output = new BinaryWriter(File.Create(args[0])))
        {
            output.Write((ushort)0);
            output.Write((ushort)1);
            output.Write((ushort)sizes.Length);
            long offset = 6 + sizes.Length * 16;
            foreach (int size in sizes)
            using (var bmp = new Bitmap(size, size))
            using (var g = Graphics.FromImage(bmp))
            using (var stream = new MemoryStream())
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                Art.Logo(g, 0, 0, size);
                bmp.Save(stream, ImageFormat.Png);
                output.Write((byte)size);
                output.Write((byte)size);
                output.Write((ushort)0);
                output.Write((ushort)1);
                output.Write((ushort)32);
                output.Write((int)stream.Length);
                output.Write((int)offset);
                long entry = output.BaseStream.Position;
                output.BaseStream.Position = offset;
                output.Write(stream.ToArray());
                offset = output.BaseStream.Position;
                output.BaseStream.Position = entry;
            }
        }
    }
}
