using System;
using System.Windows;
using System.Windows.Media;

namespace NotchTodo.UI
{
    // A Path invalidates measure whenever its Data changes. The window already
    // has a fixed footprint, so a new silhouette only needs a drawing pass.
    sealed class NotchSurface : FrameworkElement
    {
        readonly Brush fill;
        public Geometry Data { get; private set; }
        internal NotchSurface(Brush fill) { this.fill = fill; }

        internal void Paint(Geometry outline)
        {
            Data = outline;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (Data != null) dc.DrawGeometry(fill, null, Data);
        }
    }

    // The screen edge is flush. Paint only the three exposed edges and two
    // corners, without running a blur on a panel-sized texture every frame.
    sealed class NotchShadow : FrameworkElement
    {
        const double Fade = 24, Offset = 6;
        readonly MatrixTransform edge;
        readonly Brush left = Strip(new Point(1, 0), new Point(0, 0));
        readonly Brush right = Strip(new Point(0, 0), new Point(1, 0));
        readonly Brush bottom = Strip(new Point(0, 0), new Point(0, 1), Offset);
        readonly Brush[,] corners = new Brush[61, 2];
        double start, end, depth;
        int radius;

        internal NotchShadow(Matrix transform)
        {
            edge = new MatrixTransform(transform);
            edge.Freeze();
            IsHitTestVisible = false;
            RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);
        }

        static GradientStopCollection Falloff(double radius)
        {
            var stops = new GradientStopCollection();
            void Stop(double distance, byte alpha) => stops.Add(new GradientStop(
                Color.FromArgb(alpha, 0, 0, 0), (radius + distance) / (radius + Fade)));
            // Match the old 26-DIP blur profile with its six-DIP outward offset.
            if (radius > Offset + 1) Stop(-Offset - 1, 0);
            if (radius > 0) Stop(-Math.Min(Offset, radius), 190);
            Stop(0, 121); Stop(4, 74); Stop(8, 39);
            Stop(12, 16); Stop(17, 4); Stop(Fade, 0);
            return stops;
        }

        static Brush Strip(Point from, Point to, double offset = 0)
        {
            var brush = new LinearGradientBrush(Falloff(offset), from, to);
            brush.Freeze();
            return brush;
        }

        Brush Corner(int x)
        {
            if (corners[radius, x] == null)
            {
                var center = new Point(x, 0);
                var brush = new RadialGradientBrush(Falloff(radius))
                {
                    Center = center, GradientOrigin = center, RadiusX = 1, RadiusY = 1
                };
                brush.Freeze();
                corners[radius, x] = brush;
            }
            return corners[radius, x];
        }

        internal void SetBounds(double l, double r, double h, double curve, double opacity)
        {
            Opacity = opacity;
            int next = (int)Math.Min(60, Math.Min(Math.Round(curve), Math.Floor(Math.Min(h, (r - l) / 2))));
            if (start == l && end == r && depth == h && radius == next) return;
            start = l; end = r; depth = h; radius = next;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (end <= start || depth <= 0) return;
            double y = depth - radius + Offset, side = radius + Fade;
            dc.PushTransform(edge);
            dc.DrawRectangle(left, null, new Rect(start - Fade, 0, Fade, y));
            dc.DrawRectangle(right, null, new Rect(end, 0, Fade, y));
            dc.DrawRectangle(bottom, null, new Rect(start + radius, depth, end - start - 2 * radius, Fade + Offset));
            dc.DrawRectangle(Corner(1), null, new Rect(start - Fade, y, side, side));
            dc.DrawRectangle(Corner(0), null, new Rect(end - radius, y, side, side));
            dc.Pop();
        }
    }
}
