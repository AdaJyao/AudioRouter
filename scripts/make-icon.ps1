# 生成 AudioRouter 应用图标：多尺寸 ICO + 256px PNG + 预览表。
#   assets\AudioRouter.ico           16/20/24/32/40/48/64/128/256（<=48 用 32bpp DIB，>=64 用 PNG 条目）
#   assets\AudioRouter-256.png       256x256 透明 PNG（用于 README/展示）
#   docs\app-icon-preview.png        明/暗背景 · 多尺寸 + 托盘模拟 预览表
# 设计：蓝色圆角方形（渐变 + 顶部高光），白色喇叭 + 两道声波弧，外弧两端各一个青色节点（声波被“路由”到两个输出端点）。
param([string]$Root = (Split-Path -Parent $PSScriptRoot))
$ErrorActionPreference = 'Stop'

$sd = [System.Drawing.Bitmap].Assembly.Location
$dir = Split-Path $sd
$refs = @(
    $sd,
    (Join-Path $dir 'System.Private.Windows.GdiPlus.dll'),
    (Join-Path $dir 'System.Private.Windows.Core.dll'),
    (Join-Path $dir 'System.Drawing.Primitives.dll')
) | Where-Object { Test-Path $_ }

$src = @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;

public static class AriIconArt
{
    public static readonly int[] IconSizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };

    static GraphicsPath RoundedRect(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    // 画布逻辑尺寸 256x256；S 为输出像素尺寸
    public static void Draw(Graphics g, float S)
    {
        bool small = S <= 24f; // 小尺寸加粗笔画、放大节点，保证 16px 下的辨识度
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.ScaleTransform(S / 256f, S / 256f);

        // 圆角方形底：蓝色对角渐变 + 顶部高光 + 内描边
        using (var path = RoundedRect(new RectangleF(6, 6, 244, 244), 56f))
        {
            using (var bg = new LinearGradientBrush(new PointF(20, 10), new PointF(236, 246),
                       Color.FromArgb(255, 74, 144, 245), Color.FromArgb(255, 26, 78, 196)))
                g.FillPath(bg, path);
            var state = g.Save();
            g.SetClip(path, CombineMode.Intersect);
            using (var gloss = new LinearGradientBrush(new PointF(0, 6), new PointF(0, 140),
                       Color.FromArgb(58, 255, 255, 255), Color.FromArgb(0, 255, 255, 255)))
                g.FillRectangle(gloss, 0, 0, 256, 140);
            g.Restore(state);
            if (!small)
                using (var edge = new Pen(Color.FromArgb(42, 255, 255, 255), 2.2f))
                    g.DrawPath(edge, path);
        }

        // 白色喇叭：圆角矩形机身 + 圆角锥体
        using (var white = new SolidBrush(Color.White))
        {
            var cone = new[] { new PointF(78, 104), new PointF(118, 72), new PointF(118, 184), new PointF(78, 152) };
            using (var pen = new Pen(Color.White, small ? 13f : 9f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.FillPolygon(white, cone);
                g.DrawPolygon(pen, cone);
            }
            using (var body = RoundedRect(new RectangleF(44, 104, 40, 48), 9f))
                g.FillPath(white, body);
        }

        // 两道声波弧
        float sweep = small ? 36f : 40f;
        float sweep2 = small ? 38f : 42f;
        using (var pen = new Pen(Color.White, small ? 19f : 15f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawArc(pen, 120 - 34, 128 - 34, 68, 68, -sweep, sweep * 2);
            g.DrawArc(pen, 120 - 62, 128 - 62, 124, 124, -sweep2, sweep2 * 2);
        }

        // 外弧两端各一个青色节点：表示声音被路由到两个输出端点
        float a = sweep2 * (float)Math.PI / 180f;
        float ex = 120 + 62 * (float)Math.Cos(a);
        float ey = 128 + 62 * (float)Math.Sin(a);
        float rr = small ? 13f : 11f;
        using (var mint = new SolidBrush(Color.FromArgb(255, 94, 234, 212)))
        {
            g.FillEllipse(mint, ex - rr, ey - rr, rr * 2, rr * 2);
            g.FillEllipse(mint, ex - rr, 256 - ey - rr, rr * 2, rr * 2);
        }
    }

    public static Bitmap Render(int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            Draw(g, size);
        }
        return bmp;
    }

    static byte[] ToPng(Bitmap bmp)
    {
        using (var ms = new MemoryStream())
        {
            bmp.Save(ms, ImageFormat.Png);
            return ms.ToArray();
        }
    }

    // 32bpp BGRA DIB（自下而上像素 + 1bpp AND 掩码，行按 4 字节对齐）
    static byte[] ToDib(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        int stride = data.Stride;
        byte[] pixels = new byte[stride * h];
        Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
        bmp.UnlockBits(data);

        int maskStride = ((w + 31) / 32) * 4;
        int andSize = maskStride * h;
        using (var ms = new MemoryStream())
        using (var bw = new BinaryWriter(ms))
        {
            bw.Write(40);           // biSize
            bw.Write(w);            // biWidth
            bw.Write(h * 2);        // biHeight = XOR + AND
            bw.Write((ushort)1);    // biPlanes
            bw.Write((ushort)32);   // biBitCount
            bw.Write(0);            // BI_RGB
            bw.Write((uint)(w * h * 4 + andSize));
            bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
            for (int y = h - 1; y >= 0; y--)
                bw.Write(pixels, y * stride, w * 4);
            for (int y = h - 1; y >= 0; y--)
            {
                var row = new byte[maskStride];
                for (int x = 0; x < w; x++)
                    if (pixels[y * stride + x * 4 + 3] == 0) row[x >> 3] |= (byte)(0x80 >> (x & 7));
                bw.Write(row);
            }
            return ms.ToArray();
        }
    }

    public static void WriteIco(string path, int[] sizes)
    {
        var images = new byte[sizes.Length][];
        for (int i = 0; i < sizes.Length; i++)
        {
            using (var bmp = Render(sizes[i]))
                images[i] = sizes[i] >= 64 ? ToPng(bmp) : ToDib(bmp);
        }
        using (var fs = File.Create(path))
        using (var bw = new BinaryWriter(fs))
        {
            bw.Write((ushort)0); bw.Write((ushort)1); bw.Write((ushort)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                bw.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                bw.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                bw.Write((byte)0); bw.Write((byte)0);
                bw.Write((ushort)1); bw.Write((ushort)32);
                bw.Write((uint)images[i].Length); bw.Write((uint)offset);
                offset += images[i].Length;
            }
            foreach (var img in images) bw.Write(img);
        }
    }

    public static void SavePng(string path, int size)
    {
        using (var bmp = Render(size)) bmp.Save(path, ImageFormat.Png);
    }

    public static void WritePreview(string path)
    {
        int W = 1180, H = 520;
        using (var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(bmp))
        {
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.White);
            using (var light = new SolidBrush(Color.FromArgb(243, 244, 246))) g.FillRectangle(light, 20, 20, 1140, 230);
            using (var dark = new SolidBrush(Color.FromArgb(17, 24, 39))) g.FillRectangle(dark, 20, 270, 1140, 230);
            using (var titleFont = new Font("Microsoft YaHei UI", 14f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var labelFont = new Font("Microsoft YaHei UI", 12f, GraphicsUnit.Pixel))
            using (var smallFont = new Font("Microsoft YaHei UI", 11f, GraphicsUnit.Pixel))
            using (var trayFont = new Font("Microsoft YaHei UI", 13f, GraphicsUnit.Pixel))
            using (var darkText = new SolidBrush(Color.FromArgb(31, 41, 55)))
            using (var lightText = new SolidBrush(Color.FromArgb(229, 231, 235)))
            using (var mutedLight = new SolidBrush(Color.FromArgb(107, 114, 128)))
            using (var mutedDark = new SolidBrush(Color.FromArgb(156, 163, 175)))
            {
                g.DrawString("AudioRouter 应用图标", titleFont, darkText, 36, 32);
                g.DrawString("AudioRouter 应用图标", titleFont, lightText, 36, 282);

                int[] sizes = { 128, 64, 48, 40, 32, 24, 20, 16 };
                for (int pass = 0; pass < 2; pass++)
                {
                    int baseY = pass == 0 ? 62 : 312;
                    int cx = 48;
                    foreach (int s in sizes)
                    {
                        using (var b = Render(s))
                        {
                            g.InterpolationMode = InterpolationMode.NearestNeighbor;
                            g.PixelOffsetMode = PixelOffsetMode.Half;
                            int yy = baseY + (150 - s) / 2;
                            g.DrawImage(b, new Rectangle(cx, yy, s, s), 0, 0, s, s, GraphicsUnit.Pixel);
                        }
                        g.DrawString(s + "px", smallFont, pass == 0 ? mutedLight : mutedDark, cx, baseY + 158);
                        cx += Math.Max(s, 40) + 20;
                    }

                    // 托盘模拟（24px 图标 + 白色应用名）
                    int trayX = 712, trayTop = pass == 0 ? 88 : 338;
                    using (var strip = new SolidBrush(Color.FromArgb(32, 36, 45))) g.FillRectangle(strip, trayX, trayTop, 420, 72);
                    using (var b = Render(24))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.DrawImage(b, new Rectangle(trayX + 20, trayTop + 24, 24, 24), 0, 0, 24, 24, GraphicsUnit.Pixel);
                    }
                    g.DrawString("AudioRouter", trayFont, lightText, trayX + 54, trayTop + 27);
                    g.DrawString("任务栏托盘模拟（24px）", labelFont, pass == 0 ? mutedLight : mutedDark, trayX, trayTop + 90);
                    g.DrawString("蓝底渐变 · 白色喇叭与声波 · 青色路由节点", labelFont, pass == 0 ? mutedLight : mutedDark, trayX, trayTop + 114);
                }
            }
            bmp.Save(path, ImageFormat.Png);
        }
    }
}
'@

$cs = Join-Path $env:TEMP 'AudioRouterIconGen.cs'
Set-Content -Path $cs -Value $src -Encoding UTF8
Add-Type -Path $cs -ReferencedAssemblies $refs
Remove-Item $cs -Force -ErrorAction SilentlyContinue

$assets = Join-Path $Root 'assets'
$docs = Join-Path $Root 'docs'
foreach ($d in $assets, $docs) { if (-not (Test-Path $d)) { New-Item -ItemType Directory -Force -Path $d | Out-Null } }

$ico = Join-Path $assets 'AudioRouter.ico'
[AriIconArt]::WriteIco($ico, [int[]](16, 20, 24, 32, 40, 48, 64, 128, 256))
[AriIconArt]::SavePng((Join-Path $assets 'AudioRouter-256.png'), 256)
[AriIconArt]::SavePng((Join-Path $assets 'AudioRouter-48.png'), 48)
[AriIconArt]::WritePreview((Join-Path $docs 'app-icon-preview.png'))
"icon: $ico  ($((Get-Item $ico).Length) bytes)"
"png : $(Join-Path $assets 'AudioRouter-256.png')"
"prev: $(Join-Path $docs 'app-icon-preview.png')"
