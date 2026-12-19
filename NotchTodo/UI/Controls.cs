using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using NotchTodo.Motion;

namespace NotchTodo.UI
{
    /// <summary>
    /// Rounded checkbox with an oversized thick white tick that pokes out of the top-right,
    /// drawn with a pen stroke when checked.
    /// </summary>
    /// <summary>
    /// Unchecked: an outlined rounded box. Checked: the box shrinks away while an oversized tick
    /// is drawn in its place — only the tick remains.
    /// </summary>
    sealed class CheckMark : Grid
    {
        // Tick path length ≈ 30px; dash units are multiples of StrokeThickness (3.8).
        const double DashLen = 8.0;

        readonly Path tick;
        readonly Border box;
        readonly ScaleTransform boxScale = new ScaleTransform(1, 1, 8, 8);
        readonly ScaleTransform press = new ScaleTransform(1, 1, 8, 8);
        bool down;

        public bool IsChecked { get; private set; }
        public event Action Clicked;

        public CheckMark(Brush boxStroke, Brush tickBrush, double radius)
        {
            Width = 16; Height = 16;
            Background = Brushes.Transparent;
            Cursor = Cursors.Hand;
            RenderTransform = press;

            box = new Border
            {
                CornerRadius = new CornerRadius(radius),
                BorderThickness = new Thickness(1.8),
                BorderBrush = boxStroke,
                RenderTransform = boxScale,
            };
            Children.Add(box);
            // The tick deliberately overflows the box (top-right). It lives in a Canvas because
            // Canvas never layout-clips its children — a Grid cell would cut the tick off.
            var host = new Canvas { IsHitTestVisible = false };
            tick = new Path
            {
                Data = Geometry.Parse("M0.5,7.5 L7,14.2 L20.5,1.5"),
                Stroke = tickBrush,
                StrokeThickness = 3.8,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeDashCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeDashArray = new DoubleCollection { DashLen, DashLen + 2 },
                StrokeDashOffset = DashLen,
                Opacity = 0,
                IsHitTestVisible = false,
            };
            host.Children.Add(tick);
            Children.Add(host);

            MouseLeftButtonDown += (s, e) => { down = true; CaptureMouse(); e.Handled = true; };
            MouseLeftButtonUp += (s, e) =>
            {
                if (!down) return;
                down = false;
                ReleaseMouseCapture();
                e.Handled = true;
                if (IsMouseOver) Clicked?.Invoke();
            };
            LostMouseCapture += (s, e) => down = false;
        }

        public void SetChecked(bool value, bool animate)
        {
            IsChecked = value;
            if (value)
            {
                Anim.Set(tick, OpacityProperty, 1);
                if (animate)
                {
                    tick.BeginAnimation(Shape.StrokeDashOffsetProperty,
                        Anim.Curve(0, 0.34, new BezierEase(0.3, 0, 0.15, 1), from: DashLen));
                    box.BeginAnimation(OpacityProperty, Anim.Curve(0, 0.2, Anim.EaseOut));
                    boxScale.BeginAnimation(ScaleTransform.ScaleXProperty, Anim.Curve(0.5, 0.24, Anim.EaseOut));
                    boxScale.BeginAnimation(ScaleTransform.ScaleYProperty, Anim.Curve(0.5, 0.24, Anim.EaseOut));
                    Press();
                }
                else
                {
                    Anim.Set(tick, Shape.StrokeDashOffsetProperty, 0);
                    Anim.Set(box, OpacityProperty, 0);
                }
            }
            else if (animate)
            {
                tick.BeginAnimation(Shape.StrokeDashOffsetProperty,
                    Anim.Curve(DashLen, 0.22, Anim.EaseIn).Then(() => { if (!IsChecked) tick.Opacity = 0; }));
                box.BeginAnimation(OpacityProperty, Anim.Curve(1, 0.22, Anim.EaseOut, delay: 0.08));
                boxScale.BeginAnimation(ScaleTransform.ScaleXProperty, Anim.Spring(1, 0.38, 0.6, from: 0.5));
                boxScale.BeginAnimation(ScaleTransform.ScaleYProperty, Anim.Spring(1, 0.38, 0.6, from: 0.5));
                Press();
            }
            else
            {
                Anim.Set(tick, OpacityProperty, 0);
                Anim.Set(tick, Shape.StrokeDashOffsetProperty, DashLen);
                Anim.Set(box, OpacityProperty, 1);
            }
        }

        /// <summary>Quick squash then springy release, like pressing a physical button.</summary>
        void Press()
        {
            var squash = Anim.Curve(0.82, 0.08, Anim.EaseOut).Then(() =>
            {
                press.BeginAnimation(ScaleTransform.ScaleXProperty, Anim.Spring(1, 0.34, 0.5));
                press.BeginAnimation(ScaleTransform.ScaleYProperty, Anim.Spring(1, 0.34, 0.5));
            });
            press.BeginAnimation(ScaleTransform.ScaleXProperty, squash);
            press.BeginAnimation(ScaleTransform.ScaleYProperty, Anim.Curve(0.82, 0.08, Anim.EaseOut));
        }

        /// <summary>Pop in after a new todo lands.</summary>
        public void Pop()
        {
            BeginAnimation(OpacityProperty, Anim.Curve(1, 0.16, Anim.EaseOut, from: 0));
            press.BeginAnimation(ScaleTransform.ScaleXProperty, Anim.Spring(1, 0.42, 0.55, from: 0.3));
            press.BeginAnimation(ScaleTransform.ScaleYProperty, Anim.Spring(1, 0.42, 0.55, from: 0.3));
        }
    }

    /// <summary>
    /// History button, macOS "clock.arrow.circlepath" style: thin strokes in a secondary
    /// (half-transparent) colour, brightening on hover. The ring spins when a todo lands.
    /// </summary>
    sealed class HistoryIcon : Grid
    {
        readonly RotateTransform spin = new RotateTransform(0, 13, 13);
        readonly ScaleTransform pop = new ScaleTransform(1, 1, 11, 11);
        readonly Ellipse highlight;
        readonly Canvas glyph;
        bool active;

        public HistoryIcon(Color ink)
        {
            Width = 22; Height = 22;
            Background = Brushes.Transparent;
            Cursor = Cursors.Hand;
            RenderTransform = pop;
            ToolTip = "已完成的待办";
            var brush = new SolidColorBrush(ink);

            highlight = new Ellipse { Fill = brush, Opacity = 0, Margin = new Thickness(-5), IsHitTestVisible = false };
            Children.Add(highlight);

            // Drawn on a 26-unit grid, scaled to 22.
            glyph = new Canvas
            {
                Width = 26, Height = 26, IsHitTestVisible = false, Opacity = 0.5,
                RenderTransform = new ScaleTransform(22 / 26.0, 22 / 26.0),
            };
            var ring = new Canvas { Width = 26, Height = 26, RenderTransform = spin };
            ring.Children.Add(new Path
            {
                Data = Geometry.Parse("M4.54,9.92 A9,9 0 1 1 6.11,18.79"),
                Stroke = brush, StrokeThickness = 1.9,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            });
            ring.Children.Add(new Path
            {
                Data = Geometry.Parse("M3.2,7.3 L3.9,11.7 L8.1,10.6"),
                Stroke = brush, StrokeThickness = 1.9,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
            });
            glyph.Children.Add(ring);
            glyph.Children.Add(new Path
            {
                Data = Geometry.Parse("M13,8.2 L13,13 L16.3,15"),
                Stroke = brush, StrokeThickness = 1.9,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                IsHitTestVisible = false,
            });
            Children.Add(glyph);

            MouseEnter += (s, e) => Brighten(true);
            MouseLeave += (s, e) => Brighten(false);
        }

        void Brighten(bool on) =>
            glyph.BeginAnimation(OpacityProperty, Anim.Curve(on || active ? 0.85 : 0.5, 0.18, Anim.EaseOut));

        /// <summary>One full turn, slow-fast-slow, plus a small "received" bounce.</summary>
        public void Spin(double delay = 0)
        {
            spin.BeginAnimation(RotateTransform.AngleProperty,
                Anim.Curve(-360, 0.9, Anim.SlowFastSlow, from: 0, delay: delay));
            glyph.BeginAnimation(OpacityProperty, Anim.Curve(0.85, 0.2, Anim.EaseOut, delay: delay).Then(() =>
                glyph.BeginAnimation(OpacityProperty, Anim.Curve(IsMouseOver || active ? 0.85 : 0.5, 0.5, Anim.EaseInOut, delay: 0.6))));
            var up = Anim.Curve(1.14, 0.14, Anim.EaseOut, delay: delay + 0.12).Then(() =>
            {
                pop.BeginAnimation(ScaleTransform.ScaleXProperty, Anim.Spring(1, 0.4, 0.5));
                pop.BeginAnimation(ScaleTransform.ScaleYProperty, Anim.Spring(1, 0.4, 0.5));
            });
            pop.BeginAnimation(ScaleTransform.ScaleXProperty, up);
            pop.BeginAnimation(ScaleTransform.ScaleYProperty, Anim.Curve(1.14, 0.14, Anim.EaseOut, delay: delay + 0.12));
        }

        public void SetActive(bool on)
        {
            active = on;
            highlight.BeginAnimation(OpacityProperty, Anim.Curve(on ? 0.1 : 0, 0.2, Anim.EaseOut));
            Brighten(IsMouseOver);
        }
    }

    /// <summary>Small alarm-clock glyph shown as the first "character" of a reminder todo.</summary>
    sealed class AlarmGlyph : Border
    {
        readonly Path path;
        public AlarmGlyph(double size)
        {
            Width = size; Height = size;
            Background = Brushes.Transparent;
            Cursor = Cursors.Hand;
            ToolTip = "修改提醒";
            Margin = new Thickness(0, 0, 4, 0);
            path = new Path
            {
                Data = Geometry.Parse("M12,5.5 A7.5,7.5 0 1 1 11.99,5.5 Z M12,9.5 L12,13 L14.5,14.6 M4.5,5.5 L7.5,3 M19.5,5.5 L16.5,3 M7,19.5 L5.5,21.5 M17,19.5 L18.5,21.5"),
                StrokeThickness = 2.3,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                Stretch = Stretch.Uniform,
            };
            Child = path;
        }

        public void SetColor(Brush b) => path.Stroke = b;

        /// <summary>Little ring-ring wiggle used when a reminder is set or fires.</summary>
        public void Wiggle()
        {
            var rt = new RotateTransform(0, Width / 2, Height / 2);
            RenderTransform = rt;
            var a = new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames();
            double[] k = { 0, -16, 14, -11, 8, -4, 0 };
            for (int i = 0; i < k.Length; i++)
                a.KeyFrames.Add(new System.Windows.Media.Animation.EasingDoubleKeyFrame(k[i],
                    System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.FromSeconds(i * 0.07 * Math.Max(Anim.Speed, 0.01)))));
            rt.BeginAnimation(RotateTransform.AngleProperty, a);
        }
    }

    sealed class MicButton : Grid
    {
        public MicButton(Brush brush)
        {
            Width = 22; Height = 24;
            Background = Brushes.Transparent;
            Cursor = Cursors.Hand;
            ToolTip = "语音输入（Win+H）";
            var g = new GeometryGroup();
            g.Children.Add(new RectangleGeometry(new Rect(8, 3, 6, 11), 3, 3));
            g.Children.Add(Geometry.Parse("M5.5,11 A5.5,5.5 0 0 0 16.5,11"));
            g.Children.Add(Geometry.Parse("M11,16.5 L11,20.5"));
            Children.Add(new Path
            {
                Data = g, Stroke = brush, StrokeThickness = 1.7,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                IsHitTestVisible = false,
            });
        }
    }

    /// <summary>Dark pill at the bottom of the note: "已删除 N 条待办   撤销", with a 4s progress hairline.</summary>
    sealed class UndoBar : Border
    {
        readonly TextBlock label;
        readonly ScaleTransform progress = new ScaleTransform(1, 1);
        readonly TranslateTransform shift = new TranslateTransform(0, 50);

        public bool IsShown { get; private set; }
        public event Action UndoClicked;

        /// <summary>The bottom bar it replaces while shown (faded out so nothing shows through or around it).</summary>
        public UIElement Covers;

        public UndoBar(FontFamily font)
        {
            CornerRadius = new CornerRadius(10);
            // Fully opaque: anything behind it (the input box, its focus ring, text) must not show through.
            Background = new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x2E));
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF));
            BorderThickness = new Thickness(0.5);
            Height = 34;
            VerticalAlignment = VerticalAlignment.Center;
            Opacity = 0;
            IsHitTestVisible = false;
            RenderTransform = shift;

            var g = new Grid();
            label = new TextBlock
            {
                Foreground = Brushes.White, FontFamily = font, FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0),
            };
            var btn = new TextBlock
            {
                Text = "撤销", FontFamily = font, FontSize = 12.5, FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xD6, 0x0A)),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                Padding = new Thickness(12, 6, 12, 6), Background = Brushes.Transparent, Cursor = Cursors.Hand,
            };
            btn.MouseLeftButtonUp += (s, e) => { e.Handled = true; UndoClicked?.Invoke(); };
            var bar = new Rectangle
            {
                Height = 2, RadiusX = 1, RadiusY = 1,
                Fill = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)),
                VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10, 0, 10, 3),
                RenderTransformOrigin = new Point(0, 0.5), RenderTransform = progress,
            };
            g.Children.Add(label); g.Children.Add(btn); g.Children.Add(bar);
            Child = g;
        }

        public void Show(int count, double seconds)
        {
            label.Text = $"已删除 {count} 条待办";
            if (!IsShown)
            {
                IsShown = true;
                IsHitTestVisible = true;
                shift.BeginAnimation(TranslateTransform.YProperty, Anim.Spring(0, 0.42, 0.8));
                BeginAnimation(OpacityProperty, Anim.Curve(1, 0.15, Anim.EaseOut));
                if (Covers != null)
                {
                    Covers.IsHitTestVisible = false;
                    Covers.BeginAnimation(OpacityProperty, Anim.Curve(0, 0.15, Anim.EaseOut));
                }
            }
            // Progress runs in real time regardless of motion settings.
            progress.BeginAnimation(ScaleTransform.ScaleXProperty,
                new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromSeconds(seconds)));
        }

        public void Hide()
        {
            if (!IsShown) return;
            IsShown = false;
            IsHitTestVisible = false;
            shift.BeginAnimation(TranslateTransform.YProperty, Anim.Curve(50, 0.25, Anim.EaseIn));
            BeginAnimation(OpacityProperty, Anim.Curve(0, 0.2, Anim.EaseIn));
            if (Covers != null)
            {
                Covers.IsHitTestVisible = true;
                Covers.BeginAnimation(OpacityProperty, Anim.Curve(1, 0.25, Anim.EaseOut));
            }
        }
    }
}
