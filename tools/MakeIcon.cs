// Zeichnet das InkReset-Icon (Tintentropfen mit Reset-Pfeil) in mehreren Groessen und schreibt eine .ico
// mit PNG-Eintraegen. Aufruf: MakeIcon.exe <ziel.ico> [vorschau.png]
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

static class MakeIcon
{
    static readonly int[] Sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };

    static int Main(string[] args)
    {
        var pngs = new List<byte[]>();
        foreach (int s in Sizes)
            using (var bmp = Draw(s))
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                pngs.Add(ms.ToArray());
                if (s == 256 && args.Length > 1) bmp.Save(args[1], ImageFormat.Png);
            }
        using (var w = new BinaryWriter(File.Create(args[0])))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)Sizes.Length);
            int offset = 6 + 16 * Sizes.Length;
            for (int i = 0; i < Sizes.Length; i++)
            {
                w.Write((byte)(Sizes[i] >= 256 ? 0 : Sizes[i]));
                w.Write((byte)(Sizes[i] >= 256 ? 0 : Sizes[i]));
                w.Write((byte)0); w.Write((byte)0);
                w.Write((short)1); w.Write((short)32);
                w.Write(pngs[i].Length); w.Write(offset);
                offset += pngs[i].Length;
            }
            foreach (var p in pngs) w.Write(p);
        }
        return 0;
    }

    static Bitmap Draw(int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.ScaleTransform(size / 256f, size / 256f);

            // Hintergrund: abgerundetes Quadrat mit Verlauf
            float m = size <= 20 ? 4 : 12, r = 56;
            using (var bg = RoundRect(m, m, 256 - 2 * m, 256 - 2 * m, r))
            using (var br = new LinearGradientBrush(new PointF(0, 0), new PointF(0, 256), Color.FromArgb(0x14, 0x8F, 0x86), Color.FromArgb(0x0B, 0x4F, 0x6C)))
                g.FillPath(br, bg);

            // Reset-Pfeil als Bogen um den Tropfen (ab 24 px, darunter wird es unleserlich)
            if (size >= 24)
            {
                using (var pen = new Pen(Color.FromArgb(0xB8, 0xF0, 0xE6), 18f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawArc(pen, 46, 46, 164, 164, -60, 290);
                // Pfeilspitze am Bogenende (Winkel 230 Grad)
                double a = (-60 + 290) * Math.PI / 180;
                float cx = 128 + 82 * (float)Math.Cos(a), cy = 128 + 82 * (float)Math.Sin(a);
                double t = a + Math.PI / 2; // Tangente in Laufrichtung
                var tip = new PointF(cx + 30 * (float)Math.Cos(t), cy + 30 * (float)Math.Sin(t));
                var n = new PointF(26 * (float)Math.Cos(a), 26 * (float)Math.Sin(a));
                using (var b = new SolidBrush(Color.FromArgb(0xB8, 0xF0, 0xE6)))
                    g.FillPolygon(b, new[] { tip, new PointF(cx + n.X, cy + n.Y), new PointF(cx - n.X, cy - n.Y) });
            }

            // Tintentropfen
            float s = size >= 24 ? 1f : 1.35f;
            var st = g.Transform;
            g.TranslateTransform(128, 136);
            g.ScaleTransform(s, s);
            using (var drop = new GraphicsPath())
            {
                drop.AddBezier(0, -78, 18, -48, 48, -18, 48, 14);
                drop.AddArc(-48, -34, 96, 96, 0, 180);
                drop.AddBezier(-48, 14, -48, -18, -18, -48, 0, -78);
                drop.CloseFigure();
                using (var b = new SolidBrush(Color.White)) g.FillPath(b, drop);
            }
            g.Transform = st;
        }
        return bmp;
    }

    static GraphicsPath RoundRect(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath();
        p.AddArc(x, y, 2 * r, 2 * r, 180, 90);
        p.AddArc(x + w - 2 * r, y, 2 * r, 2 * r, 270, 90);
        p.AddArc(x + w - 2 * r, y + h - 2 * r, 2 * r, 2 * r, 0, 90);
        p.AddArc(x, y + h - 2 * r, 2 * r, 2 * r, 90, 90);
        p.CloseFigure();
        return p;
    }
}
