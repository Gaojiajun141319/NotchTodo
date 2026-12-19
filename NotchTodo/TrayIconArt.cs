using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using NotchTodo.Interop;

namespace NotchTodo
{
    /// <summary>
    /// Tray icon from the user's sketch: a document with bullet lines and a pencil crossing its
    /// right edge. Tuned for 16–32 px: heavy strokes, solid pencil, two list rows instead of three
    /// so every line stays at least ~1.5 px wide at 16 px.
    /// Designed on a 32×32 grid.
    /// </summary>
    static class TrayIconArt
    {
        public static Icon Create(bool lightTaskbar)
        {
            int size = Math.Max(16, System.Windows.Forms.SystemInformation.SmallIconSize.Width);
            using (var bmp = Render(size, lightTaskbar))
            {
                IntPtr h = bmp.GetHicon();
                try { return (Icon)Icon.FromHandle(h).Clone(); }
                finally { Native.DestroyIcon(h); }
            }
        }

        public static Bitmap Render(int size, bool lightTaskbar)
        {
            var color = lightTaskbar ? Color.FromArgb(255, 20, 20, 20) : Color.White;
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);
                float s = size / 32f;
                g.ScaleTransform(s, s);

                const float stroke = 3.6f;
                using (var pen = new Pen(color, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                using (var brush = new SolidBrush(color))
                using (var doc = new GraphicsPath())
                {
                    // Document: rounded outline, open on the right where the pencil crosses.
                    doc.AddLine(19.5f, 9.5f, 19.5f, 6.5f);
                    doc.AddBezier(19.5f, 6.5f, 19.5f, 4.3f, 18.7f, 3.5f, 16.5f, 3.5f);
                    doc.AddLine(16.5f, 3.5f, 6.5f, 3.5f);
                    doc.AddBezier(6.5f, 3.5f, 4.3f, 3.5f, 3.5f, 4.3f, 3.5f, 6.5f);
                    doc.AddLine(3.5f, 6.5f, 3.5f, 25.5f);
                    doc.AddBezier(3.5f, 25.5f, 3.5f, 27.7f, 4.3f, 28.5f, 6.5f, 28.5f);
                    doc.AddLine(6.5f, 28.5f, 13.5f, 28.5f);
                    g.DrawPath(pen, doc);

                    // Two bullet rows: dot + bar.
                    g.FillEllipse(brush, 6.9f, 9.4f, 4.2f, 4.2f);
                    g.FillEllipse(brush, 6.9f, 17.4f, 4.2f, 4.2f);
                    g.DrawLine(pen, 13.8f, 11.5f, 17.8f, 11.5f);
                    g.DrawLine(pen, 13.8f, 19.5f, 15.2f, 19.5f);

                    // Pencil: solid body with pointed tip, separate solid cap.
                    using (var pencil = new GraphicsPath())
                    {
                        pencil.AddPolygon(new[]
                        {
                            new PointF(23.6f, 8.2f), new PointF(29.6f, 11.7f),
                            new PointF(21.0f, 26.4f), new PointF(16.0f, 29.6f), new PointF(15.0f, 23.0f),
                        });
                        using (var p2 = new Pen(color, 1.2f) { LineJoin = LineJoin.Round })
                        {
                            g.FillPath(brush, pencil);
                            g.DrawPath(p2, pencil);
                        }
                    }
                    using (var cap = new GraphicsPath())
                    {
                        cap.AddPolygon(new[]
                        {
                            new PointF(24.9f, 6.0f), new PointF(30.9f, 9.5f),
                            new PointF(32.0f, 7.6f), new PointF(26.0f, 4.1f),
                        });
                        using (var p2 = new Pen(color, 1.6f) { LineJoin = LineJoin.Round })
                        {
                            g.FillPath(brush, cap);
                            g.DrawPath(p2, cap);
                        }
                    }
                }
            }
            return bmp;
        }
    }
}
