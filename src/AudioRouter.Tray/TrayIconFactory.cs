using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace AudioRouter.Tray;

internal static class TrayIconFactory
{
    public static Icon Create()
    {
        using var bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        using (var path = RoundedRect(new RectangleF(1, 1, 30, 30), 7f))
        using (var bg = new SolidBrush(Color.FromArgb(255, 43, 108, 176)))
        {
            g.FillPath(bg, path);
        }

        using (var white = new SolidBrush(Color.White))
        {
            g.FillPolygon(white, new[]
            {
                new PointF(6, 13), new PointF(10, 13), new PointF(15, 9),
                new PointF(15, 23), new PointF(10, 19), new PointF(6, 19),
            });
        }

        using (var pen = new Pen(Color.White, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawArc(pen, 14, 10, 7, 12, -55, 110);
            g.DrawArc(pen, 16, 7, 12, 18, -50, 100);
        }

        IntPtr h = bmp.GetHicon();
        try
        {
            using var tmp = Icon.FromHandle(h);
            return (Icon)tmp.Clone();
        }
        finally
        {
            NativeMethods.DestroyIcon(h);
        }
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
