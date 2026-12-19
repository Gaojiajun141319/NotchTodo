using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NotchTodo
{
    /// <summary>
    /// App / desktop icon: a yellow rounded square with a black notch hanging from the top
    /// and two todo rows (one ticked with the oversized white check). 256-unit design grid.
    /// </summary>
    static class IconArt
    {
        static readonly Color Yellow = Color.FromRgb(0xF8, 0xB7, 0x33);
        static readonly Color Ink = Color.FromRgb(0x44, 0x44, 0x44);

        public static Drawing AppIconDrawing()
        {
            var g = new DrawingGroup();
            var ink = new SolidColorBrush(Ink);
            var inkSoft = new SolidColorBrush(Color.FromArgb(0x8C, Ink.R, Ink.G, Ink.B));
            var bg = new LinearGradientBrush(Color.FromRgb(0xFA, 0xC4, 0x4E), Color.FromRgb(0xF3, 0xA8, 0x22), 90);

            g.Children.Add(new GeometryDrawing(bg, null, new RectangleGeometry(new Rect(0, 0, 256, 256), 56, 56)));
            g.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0x0E, 0x0E, 0x0E)), null,
                NotchGeometry(128, 124, 34, 14, 12)));

            var boxPen = new Pen(ink, 8) { LineJoin = PenLineJoin.Round };
            var tickPen = new Pen(Brushes.White, 15)
            {
                StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round,
            };

            // Row 1: ticked.
            g.Children.Add(new GeometryDrawing(null, boxPen, new RectangleGeometry(new Rect(52, 96, 40, 40), 10, 10)));
            g.Children.Add(new GeometryDrawing(null, tickPen, Geometry.Parse("M46,112 L67,136 L106,92")));
            g.Children.Add(new GeometryDrawing(ink, null, new RectangleGeometry(new Rect(124, 102, 82, 16), 8, 8)));
            g.Children.Add(new GeometryDrawing(inkSoft, null, new RectangleGeometry(new Rect(170, 126, 36, 8), 4, 4)));

            // Row 2: open.
            g.Children.Add(new GeometryDrawing(null, boxPen, new RectangleGeometry(new Rect(52, 166, 40, 40), 10, 10)));
            g.Children.Add(new GeometryDrawing(ink, null, new RectangleGeometry(new Rect(112, 172, 94, 16), 8, 8)));
            g.Children.Add(new GeometryDrawing(inkSoft, null, new RectangleGeometry(new Rect(170, 196, 36, 8), 4, 4)));

            g.Freeze();
            return g;
        }

        /// <summary>Same outline as the live notch: concave ears at the top edge, rounded bottom corners.</summary>
        static Geometry NotchGeometry(double cx, double w, double h, double r, double e)
        {
            double L = cx - w / 2, R = cx + w / 2;
            var sg = new StreamGeometry();
            using (var c = sg.Open())
            {
                c.BeginFigure(new Point(L - e, 0), true, true);
                c.ArcTo(new Point(L, e), new Size(e, e), 0, false, SweepDirection.Clockwise, true, true);
                c.LineTo(new Point(L, h - r), true, true);
                c.ArcTo(new Point(L + r, h), new Size(r, r), 0, false, SweepDirection.Counterclockwise, true, true);
                c.LineTo(new Point(R - r, h), true, true);
                c.ArcTo(new Point(R, h - r), new Size(r, r), 0, false, SweepDirection.Counterclockwise, true, true);
                c.LineTo(new Point(R, e), true, true);
                c.ArcTo(new Point(R + e, 0), new Size(e, e), 0, false, SweepDirection.Clockwise, true, true);
            }
            sg.Freeze();
            return sg;
        }

        public static ImageSource AppIconImage()
        {
            var img = new DrawingImage(AppIconDrawing());
            img.Freeze();
            return img;
        }

        static BitmapSource Render(int size)
        {
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.PushTransform(new ScaleTransform(size / 256.0, size / 256.0));
                dc.DrawDrawing(AppIconDrawing());
                dc.Pop();
            }
            var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            return rtb;
        }

        static byte[] Png(BitmapSource bmp)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var ms = new MemoryStream()) { enc.Save(ms); return ms.ToArray(); }
        }

        public static void WritePng(string path, int size) => File.WriteAllBytes(path, Png(Render(size)));

        /// <summary>Multi-size .ico with PNG-compressed entries (supported on Vista / 7 and later).</summary>
        public static void WriteIco(string path)
        {
            int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
            var images = sizes.Select(s => Png(Render(s))).ToArray();
            using (var fs = File.Create(path))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write((short)0);
                bw.Write((short)1);
                bw.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    byte dim = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
                    bw.Write(dim); bw.Write(dim);
                    bw.Write((byte)0); bw.Write((byte)0);
                    bw.Write((short)1); bw.Write((short)32);
                    bw.Write(images[i].Length);
                    bw.Write(offset);
                    offset += images[i].Length;
                }
                foreach (var img in images) bw.Write(img);
            }
        }
    }
}
