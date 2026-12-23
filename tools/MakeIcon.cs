// 生成 LogiLite.ico（多尺寸，PNG 压缩条目）+ 一张 256px 预览图
// 编译：csc /nologo /target:exe /out:tools\MakeIcon.exe tools\MakeIcon.cs /r:System.dll /r:System.Drawing.dll
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

internal static class MakeIcon
{
    private static readonly Color Bg = Color.FromArgb(0x11, 0x14, 0x1A);
    private static readonly Color Border = Color.FromArgb(0x2B, 0x32, 0x40);
    private static readonly Color Ink = Color.FromArgb(0xE6, 0xE9, 0xEF);
    private static readonly Color Accent = Color.FromArgb(0x38, 0xD3, 0x9F);

    private static void Main(string[] args)
    {
        string dir = (args.Length > 0) ? args[0] : ".";
        int[] sizes = new int[] { 16, 20, 24, 32, 40, 48, 64, 128, 256 };

        List<byte[]> pngs = new List<byte[]>();
        foreach (int s in sizes)
        {
            using (Bitmap bmp = Render(s))
            using (MemoryStream ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                pngs.Add(ms.ToArray());
            }
        }

        string icoPath = Path.Combine(dir, "LogiLite.ico");
        using (FileStream fs = new FileStream(icoPath, FileMode.Create, FileAccess.Write))
        using (BinaryWriter w = new BinaryWriter(fs))
        {
            w.Write((ushort)0);            // reserved
            w.Write((ushort)1);            // type = icon
            w.Write((ushort)sizes.Length);

            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));   // 0 表示 256
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)0);          // color count
                w.Write((byte)0);          // reserved
                w.Write((ushort)1);        // planes
                w.Write((ushort)32);       // bpp
                w.Write((uint)pngs[i].Length);
                w.Write((uint)offset);
                offset += pngs[i].Length;
            }
            foreach (byte[] p in pngs) w.Write(p);
        }

        // 预览图：256px + 48px + 32px + 16px 排一行，深浅两种底色
        string preview = Path.Combine(dir, "icon-preview.png");
        using (Bitmap sheet = new Bitmap(560, 200))
        using (Graphics g = Graphics.FromImage(sheet))
        {
            g.Clear(Color.FromArgb(32, 32, 32));
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            using (SolidBrush b = new SolidBrush(Color.FromArgb(243, 243, 243)))
                g.FillRectangle(b, 0, 100, 560, 100);

            int x = 16;
            foreach (int s in new int[] { 128, 48, 32, 16 })
            {
                using (Bitmap bmp = Render(s))
                {
                    int y = 100 - s - 8;
                    g.DrawImage(bmp, new Rectangle(x, y, s, s));
                    g.DrawImage(bmp, new Rectangle(x, 108 + (100 - s) / 2 - (100 - s) / 2, s, s));
                }
                x += 128 + 8;
            }
            sheet.Save(preview, ImageFormat.Png);
        }

        Console.WriteLine("ok: " + icoPath);
        Console.WriteLine("ok: " + preview);
    }

    private static Bitmap Render(int s)
    {
        Bitmap bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            float r = Math.Max(2f, s * 0.22f);
            using (GraphicsPath path = RoundRect(new RectangleF(0.5f, 0.5f, s - 1f, s - 1f), r))
            {
                using (SolidBrush b = new SolidBrush(Bg)) g.FillPath(b, path);
                if (s >= 24)
                {
                    using (Pen p = new Pen(Border, Math.Max(1f, s * 0.03f))) g.DrawPath(p, path);
                }
            }

            // 电池外壳
            float stroke = Math.Max(1f, s * 0.075f);
            RectangleF body = new RectangleF(s * 0.15f, s * 0.33f, s * 0.60f, s * 0.34f);
            float br = Math.Max(1.5f, s * 0.08f);
            using (GraphicsPath bp = RoundRect(body, br))
            using (Pen p = new Pen(Ink, stroke))
                g.DrawPath(p, bp);

            // 正极触点
            using (SolidBrush b = new SolidBrush(Ink))
                g.FillRectangle(b, s * 0.76f, s * 0.43f, s * 0.09f, s * 0.14f);

            // 电量填充（约 62%）
            float inset = stroke * 0.9f;
            RectangleF inner = new RectangleF(body.X + inset, body.Y + inset,
                (body.Width - inset * 2) * 0.62f, body.Height - inset * 2);
            if (inner.Width > 0.5f && inner.Height > 0.5f)
            {
                using (GraphicsPath ip = RoundRect(inner, Math.Max(1f, br * 0.6f)))
                using (SolidBrush b = new SolidBrush(Accent))
                    g.FillPath(b, ip);
            }
        }
        return bmp;
    }

    private static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        GraphicsPath p = new GraphicsPath();
        float d = radius * 2f;
        if (d > r.Width) d = r.Width;
        if (d > r.Height) d = r.Height;
        if (d <= 0) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
