using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using NotchTodo.Core;
using NotchTodo.Interop;
using NotchTodo.Motion;
using WF = System.Windows.Forms;

namespace NotchTodo.UI
{
    /// <summary>
    /// The notch. One transparent top-most window docked to a screen edge; the visible shape is a
    /// Path rebuilt from animated values:
    ///   Progress 0 → 1 : notch ⇄ note morph (size, corner radius, ears, colour, content)
    ///   PanelH         : the note's height (auto mode follows the number of todos)
    ///   Banner 0 → 1   : notch briefly drops down to show a firing reminder
    /// The outline is built in edge-local coordinates (u = along the edge, v = away from it)
    /// and mapped to the window with a matrix, so every edge shares the same code.
    /// Fully transparent pixels let clicks pass through to whatever is underneath.
    /// </summary>
    public sealed partial class NotchWindow : Window
    {
        const double Pad = 30;                 // room for the drop shadow
        const double TopPad = 10, BottomPad = 8, ListPadV = 6, SideMargin = 20;
        const double BannerExtra = 24;

        public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
            nameof(Progress), typeof(double), typeof(NotchWindow), new PropertyMetadata(0.0, OnShapeParam));
        public static readonly DependencyProperty PanelHProperty = DependencyProperty.Register(
            nameof(PanelH), typeof(double), typeof(NotchWindow), new PropertyMetadata(160.0, OnShapeParam));
        public static readonly DependencyProperty BannerProperty = DependencyProperty.Register(
            nameof(Banner), typeof(double), typeof(NotchWindow), new PropertyMetadata(0.0, OnShapeParam));

        /// <summary>0 = normal notch, 1 = shrunk to a thin line to get out of another window's way.</summary>
        public static readonly DependencyProperty YieldProperty = DependencyProperty.Register(
            nameof(Yield), typeof(double), typeof(NotchWindow), new PropertyMetadata(0.0, OnShapeParam));
        public double Yield { get => (double)GetValue(YieldProperty); set => SetValue(YieldProperty, value); }

        /// <summary>0→1 while the note's width springs from wideFrom to wideTo (the music page is wider).</summary>
        public static readonly DependencyProperty WideProperty = DependencyProperty.Register(
            nameof(Wide), typeof(double), typeof(NotchWindow), new PropertyMetadata(1.0, OnShapeParam));
        public double Wide { get => (double)GetValue(WideProperty); set => SetValue(WideProperty, value); }
        double wideFrom, wideTo;

        /// <summary>0→1: the pointer bulge on the collapsed notch (a local swelling that follows the mouse).</summary>
        public static readonly DependencyProperty HoverBulgeProperty = DependencyProperty.Register(
            nameof(HoverBulge), typeof(double), typeof(NotchWindow), new PropertyMetadata(0.0, OnShapeParam));
        public double HoverBulge { get => (double)GetValue(HoverBulgeProperty); set => SetValue(HoverBulgeProperty, value); }
        double bulgeX, bulgeTarget;    // edge-local position along the edge
        bool bulgeTracking;

        /// <summary>0→1: how much the note shape is painted as the music card (black fading into the cover colour).</summary>
        public static readonly DependencyProperty MusicBackProperty = DependencyProperty.Register(
            nameof(MusicBack), typeof(double), typeof(NotchWindow), new PropertyMetadata(0.0, OnShapeParam));
        public double MusicBack { get => (double)GetValue(MusicBackProperty); set => SetValue(MusicBackProperty, value); }
        Color musicTint = Color.FromRgb(0x2F, 0x5F, 0x96);
        LinearGradientBrush shapeFill;
        /// <summary>Current width of the open note (along a top/bottom edge, depth on a side edge).</summary>
        double NoteW => wideTo <= 0 ? S.ExpandedWidth : Anim.Lerp(wideFrom, wideTo, Wide);
        double MaxNoteW => S.MusicEnabled ? Math.Max(S.ExpandedWidth, MusicWideW) : S.ExpandedWidth;

        const double YieldDepth = 5, YieldWidthRatio = 1, YieldHoverMs = 400;

        static void OnShapeParam(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((NotchWindow)d).QueueShape();

        public double Progress { get => (double)GetValue(ProgressProperty); set => SetValue(ProgressProperty, value); }
        public double PanelH { get => (double)GetValue(PanelHProperty); set => SetValue(PanelHProperty, value); }
        public double Banner { get => (double)GetValue(BannerProperty); set => SetValue(BannerProperty, value); }

        internal readonly AppSettings S;
        internal readonly TodoStore Store;
        internal readonly SolidColorBrush TextBrush, SubBrush, LineBrush, AccentBrush, AlarmBrush, MissedBrush;
        internal readonly FontFamily UiFont;
        internal readonly ControlTemplate PlainTextBoxTemplate;
        internal double ListWidth => S.ExpandedWidth - 2 * SideMargin;

        /// <summary>Raised when the user sets, edits or removes a reminder.</summary>
        public event Action RemindersChanged;

        readonly bool horizontal;
        readonly Color collapsedColor, expandedColor;
        readonly double hitW, hitH;            // size of the shape area (window minus shadow pad)
        readonly Matrix edgeToHit;             // edge-local (u, v) → hitRoot coordinates
        double MaxPanelH => S.HeightMode == "fixed" ? S.FixedHeight : S.ExpandedMaxHeight;
        double BannerAlong => Math.Min(Math.Max(S.CollapsedWidth * 1.5, 260), Math.Max(S.ExpandedWidth, S.CollapsedWidth));

        Grid hitRoot, clipHost, panel, fringe, bannerContent;
        TextBlock bannerText;
        NotchSurface shape;
        Path glowCore, glowHalo;
        RotateTransform glowSpin;
        Brush rainbowGlow;
        NotchShadow shadow;
        Canvas overlay;
        readonly TranslateTransform panelShift = new TranslateTransform();

        IntPtr hwnd;
        bool expanded, hiddenForFullscreen, repositioning, revealHold, previewHold, yielded;
        Native.ForegroundWatcher watcher;
        DispatcherTimer yieldCheck;
        Native.RECT? reserved;                 // strip reserved via AppBar (avoid mode "reserve")
        double targetH = -1;
        readonly DispatcherTimer hoverTimer, collapseTimer, forceTimer, sysTimer, bannerTimer;

        public NotchWindow(AppSettings settings, TodoStore store)
        {
            S = settings;
            Store = store;
            horizontal = S.IsHorizontalEdge;

            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            UseLayoutRounding = true;
            Title = "NotchTodo";
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = -10000; Top = -10000;

            UiFont = AppSettings.MakeFont(S.FontFamily);
            FontFamily = UiFont;
            var tc = AppSettings.ParseColor(S.TextColor, Color.FromRgb(0x44, 0x44, 0x44));
            bool darkNote = Luma(AppSettings.ParseColor(S.ExpandedColor, Colors.Black)) < 0.5;
            var ac = AppSettings.ParseColor(S.AccentColor, Color.FromRgb(0xF8, 0xB7, 0x33));
            TextBrush = Frozen(tc);
            SubBrush = Frozen(Color.FromArgb((byte)(darkNote ? 0x70 : 0x99), tc.R, tc.G, tc.B));
            LineBrush = Frozen(Color.FromArgb((byte)(darkNote ? 0x17 : 0x24), tc.R, tc.G, tc.B));
            AccentBrush = Frozen(ac);
            AlarmBrush = Frozen(AppSettings.ParseColor(S.AlarmColor, ac));
            MissedBrush = Frozen(Color.FromRgb(0xFF, 0x45, 0x3A));
            collapsedColor = WithOpacity(AppSettings.ParseColor(S.CollapsedColor, Colors.Black), S.CollapsedOpacity);
            expandedColor = WithOpacity(AppSettings.ParseColor(S.ExpandedColor, Color.FromRgb(0xF8, 0xB7, 0x33)), S.ExpandedOpacity);
            PlainTextBoxTemplate = BuildPlainTextBoxTemplate();

            // Edge-local extents, with ~8% headroom so spring overshoot is never clipped.
            double alongMax = Math.Max(S.CollapsedWidth + 2 * S.EarRadius,
                Math.Max(Math.Max(BannerAlong, horizontal ? AiCardW : 0), horizontal ? MaxNoteW : MaxPanelH)) * 1.08 + 4;
            double depthMax = Math.Max(S.CollapsedHeight + BannerExtra,
                horizontal ? MaxPanelH : Math.Max(MaxNoteW, AiCardW)) * 1.06 + 4;
            alongMax = Math.Ceiling(alongMax); depthMax = Math.Ceiling(depthMax);
            hitW = horizontal ? alongMax : depthMax;
            hitH = horizontal ? depthMax : alongMax;
            Width = hitW + (horizontal ? 2 * Pad : Pad);
            Height = hitH + (horizontal ? Pad : 2 * Pad);
            switch (S.Edge)
            {
                case "bottom": edgeToHit = new Matrix(1, 0, 0, -1, 0, hitH); break;
                case "left": edgeToHit = new Matrix(0, 1, 1, 0, 0, 0); break;
                case "right": edgeToHit = new Matrix(0, 1, -1, 0, hitW, 0); break;
                default: edgeToHit = Matrix.Identity; break;
            }

            BuildVisuals();
            HookMusic();

            hoverTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(1, S.HoverDelayMs)) };
            hoverTimer.Tick += (s, e) => { hoverTimer.Stop(); if (hitRoot.IsMouseOver && !dragging) Expand(); };
            collapseTimer = new DispatcherTimer();
            collapseTimer.Tick += (s, e) => { collapseTimer.Stop(); if (!hitRoot.IsMouseOver && !IsPinned && !StickyHold) Collapse(); };
            forceTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Math.Max(1, S.ForceCollapseSeconds)) };
            forceTimer.Tick += (s, e) => { forceTimer.Stop(); if (!hitRoot.IsMouseOver && !dragging && swipes == 0) Collapse(); };
            sysTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            sysTimer.Tick += (s, e) => SystemTick();
            bannerTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.5) };
            bannerTimer.Tick += (s, e) => { bannerTimer.Stop(); HideBanner(); };

            SourceInitialized += (s, e) =>
            {
                hwnd = new WindowInteropHelper(this).Handle;
                Native.MakeToolWindow(hwnd);
                if (S.AvoidMode == "reserve" && Native.AppBarRegister(hwnd))
                {
                    HwndSource.FromHwnd(hwnd)?.AddHook(AppBarHook);
                    ReserveStrip();
                }
                Reposition();
                if (S.AvoidMode == "yield")
                {
                    yieldCheck = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
                    yieldCheck.Tick += (s2, e2) => { yieldCheck.Stop(); CheckYield(); };
                    watcher = new Native.ForegroundWatcher();
                    watcher.Changed += () => { yieldCheck.Stop(); yieldCheck.Start(); };   // debounce drags/resizes
                }
            };
            Loaded += (s, e) =>
            {
                RebuildActive();
                RefreshHeight();
                UpdateShape();
                sysTimer.Start();
                StartTicker();
            };
            DpiChanged += (s, e) => Dispatcher.BeginInvoke(new Action(Reposition), DispatcherPriority.Background);
            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
            Closed += (s, e) =>
            {
                SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
                playback?.Stop();
                playback = null;
                StopShapeFrames();
                trimTimer?.Stop();
                watcher?.Dispose();
                yieldCheck?.Stop();
                if (reserved.HasValue) Native.AppBarRemove(hwnd);
                foreach (var t in new[] { sysTimer, hoverTimer, collapseTimer, forceTimer, bannerTimer, tickerTimer, undoTimer, longPressTimer })
                    t?.Stop();
            };
            Deactivated += (s, e) =>
            {
                EditingRow?.EndEdit(true);
                if (expanded && !hitRoot.IsMouseOver && !sheet.IsOpen) Collapse();
            };
            PreviewKeyDown += OnPreviewKeyDown;
        }

        static SolidColorBrush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        static Color WithOpacity(Color c, double o) => Color.FromArgb((byte)Math.Round(c.A * Anim.Clamp01(o)), c.R, c.G, c.B);

        void OnDisplayChanged(object sender, EventArgs e) =>
            Dispatcher.BeginInvoke(new Action(Reposition), DispatcherPriority.Background);

        // ================================================================ visuals

        void BuildVisuals()
        {
            hitRoot = new Grid
            {
                Width = hitW, Height = hitH,
                HorizontalAlignment = S.Edge == "left" ? HorizontalAlignment.Left
                    : S.Edge == "right" ? HorizontalAlignment.Right : HorizontalAlignment.Center,
                VerticalAlignment = S.Edge == "top" ? VerticalAlignment.Top
                    : S.Edge == "bottom" ? VerticalAlignment.Bottom : VerticalAlignment.Center,
            };

            // The shape is painted with a gradient so the music card's backdrop is the shape itself:
            // a separate clipped layer would leave a dark anti-aliased rim of the note colour around it.
            shapeFill = new LinearGradientBrush { StartPoint = new Point(0.5, 0), EndPoint = new Point(0.5, 1) };
            for (int i = 0; i < 3; i++) shapeFill.GradientStops.Add(new GradientStop(collapsedColor, i == 0 ? 0 : i == 1 ? 0.3 : 1));
            shape = new NotchSurface(shapeFill);
            if (S.Shadow && !Anim.Lean)
            {
                shadow = new NotchShadow(edgeToHit) { Opacity = 0 };
                hitRoot.Children.Add(shadow);
            }

            clipHost = new Grid();
            panel = BuildPanel();
            fringe = BuildFringe();
            bannerContent = BuildBannerContent();
            overlay = new Canvas { IsHitTestVisible = false };
            clipHost.Children.Add(panel);
            clipHost.Children.Add(fringe);
            clipHost.Children.Add(bannerContent);
            BuildPages();
            aiCard = BuildAiCard();
            clipHost.Children.Add(aiCard);
            clipHost.Children.Add(overlay);

            glowSpin = new RotateTransform(0, 0.5, 0.5);
            var glowBrush = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5), RelativeTransform = glowSpin };
            // Apple Intelligence / new-Siri palette, looped so the rotation has no seam.
            foreach (var (hex, at) in new[] { ("#FFBC82F3", 0.0), ("#FFF5B9EA", 0.17), ("#FF8D9FFF", 0.34), ("#FFFF6778", 0.5),
                                              ("#FFFFBA71", 0.67), ("#FFC686FF", 0.84), ("#FFBC82F3", 1.0) })
                glowBrush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(hex), at));
            rainbowGlow = glowBrush;
            glowHalo = new Path
            {
                Stroke = glowBrush, StrokeThickness = 8, StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false,
                Effect = new BlurEffect { Radius = 12, RenderingBias = RenderingBias.Performance },
                Visibility = Visibility.Collapsed, Opacity = 0,
            };
            glowCore = new Path
            {
                Stroke = glowBrush, StrokeThickness = 2.2, StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false,
                Visibility = Visibility.Collapsed, Opacity = 0,
            };

            hitRoot.Children.Add(shape);
            hitRoot.Children.Add(glowHalo);
            hitRoot.Children.Add(clipHost);
            hitRoot.Children.Add(glowCore);
            Content = new Grid { Children = { hitRoot } };

            hitRoot.MouseEnter += (s, e) =>
            {
                collapseTimer.Stop();
                forceTimer.Stop();
                if (expanded || hiddenForFullscreen || aiShown) return;
                TrackBulge(e.GetPosition(hitRoot), true);
                if (S.HoverDelayMs <= 0 && !yielded) { Expand(); return; }
                hoverTimer.Interval = TimeSpan.FromMilliseconds(yielded ? Math.Max(S.HoverDelayMs, YieldHoverMs) : Math.Max(1, S.HoverDelayMs));
                hoverTimer.Start();
            };
            hitRoot.MouseMove += (s, e) => TrackBulge(e.GetPosition(hitRoot), false);
            hitRoot.MouseLeave += (s, e) =>
            {
                BeginAnimation(HoverBulgeProperty, Anim.Spring(0, 0.38, 0.9));
                hoverTimer.Stop();
                if (revealHold) revealHold = false;
                MaybeCollapse();
            };
            hitRoot.PreviewMouseLeftButtonDown += (s, e) =>
            {
                if (EditingRow != null && !EditingRow.IsEditorMouseOver) EditingRow.EndEdit(true);
                BeginLongPress(e);
            };
            hitRoot.PreviewMouseMove += OnDragMove;
            hitRoot.PreviewMouseLeftButtonUp += OnDragUp;
            hitRoot.LostMouseCapture += (s, e) => EndDrag(false);
        }

        static ControlTemplate BuildPlainTextBoxTemplate()
        {
            var t = new ControlTemplate(typeof(TextBox));
            var host = new FrameworkElementFactory(typeof(ScrollViewer)) { Name = "PART_ContentHost" };
            host.SetValue(FocusableProperty, false);
            host.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
            host.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
            host.SetValue(Control.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            host.SetValue(Control.BackgroundProperty, Brushes.Transparent);
            t.VisualTree = host;
            t.Seal();
            return t;
        }

        double BulgeHeight => Math.Max(1.2, Math.Min(2.4, S.CollapsedHeight * 0.065));   // subtle: ~2 px on a 30 px notch
        double BulgeWidth => Math.Max(16, Math.Min(36, S.CollapsedWidth * 0.12));

        /// <summary>Follow the pointer with the bulge (eased, so it glides rather than jumps).</summary>
        void TrackBulge(Point inHit, bool entering)
        {
            if (S.HoverBulgeOff || Anim.Lean || expanded || aiShown || hiddenForFullscreen) return;
            var inv = edgeToHit;
            if (!inv.HasInverse) return;
            inv.Invert();
            bulgeTarget = inv.Transform(inHit).X;
            if (entering)
            {
                if (HoverBulge < 0.05) bulgeX = bulgeTarget;
                BeginAnimation(HoverBulgeProperty, Anim.Spring(1, 0.32, 0.82));
            }
            bulgeTracking = true;
            QueueShape();
        }

        // WPF ticks several dependency properties in one frame. Read their final
        // values once, after animation clocks advance, and detach at rest.
        bool shapeQueued, listening;
        void QueueShape()
        {
            if (!IsLoaded || Anim.Speed == 0) { UpdateShape(); return; }
            shapeQueued = true;
            if (listening) return;
            listening = true;
            CompositionTarget.Rendering += ShapeFrame;
        }

        void StopShapeFrames()
        {
            if (listening) CompositionTarget.Rendering -= ShapeFrame;
            listening = shapeQueued = bulgeTracking = false;
        }

        void ShapeFrame(object sender, EventArgs args)
        {
            if (bulgeTracking)
            {
                double d = bulgeTarget - bulgeX;
                if (expanded && Progress > 0.95 || Math.Abs(d) < 0.15)
                {
                    bulgeX = bulgeTarget;
                    bulgeTracking = false;
                }
                else bulgeX += d * 0.28;
                shapeQueued = true;
            }
            if (!shapeQueued) { StopShapeFrames(); return; }
            shapeQueued = false;
            UpdateShape();
        }

        /// <summary>Rebuilds the notch/note outline for the current Progress, PanelH and Banner.</summary>
        void UpdateShape()
        {
            if (shape == null) return;
            double p = Progress, pc = Anim.Clamp01(p), b = Anim.Clamp01(Banner) * (1 - pc);
            double eh = PanelH;
            double alongE = horizontal ? NoteW : eh;
            double depthE = horizontal ? eh : NoteW;
            double y = Anim.Clamp01(Yield) * (1 - b);                // thin-line "make way" state
            double alongC0 = Anim.Lerp(S.CollapsedWidth, S.CollapsedWidth * YieldWidthRatio, y);
            double depthC0 = Anim.Lerp(S.CollapsedHeight, YieldDepth, y);
            // Drop-down target: the reminder strip, or the AI card's measured size.
            double bAlong = aiShown ? aiAlong : horizontal ? BannerAlong : alongC0;
            double bDepth = aiShown ? aiDepth : depthC0 + BannerExtra * (horizontal ? 1 : 0.5);
            double alongC = alongC0 + (bAlong - alongC0) * b;
            double depthC = depthC0 + (bDepth - depthC0) * b;

            double w = Math.Max(4, Anim.Lerp(alongC, alongE, p));    // along the edge
            double h = Math.Max(4, Anim.Lerp(depthC, depthE, p));    // away from the edge
            double bRadius = aiShown ? Math.Max(S.CollapsedRadius, Math.Min(S.ExpandedRadius, 20)) - S.CollapsedRadius : 6;
            double r = Anim.Lerp(Anim.Lerp(S.CollapsedRadius, YieldDepth / 2, y) + bRadius * b, S.ExpandedRadius, pc);
            double e = S.EarRadius * (1 - Anim.Clamp01(p * 1.8)) * (1 - y);    // ears melt away early
            r = Math.Max(0, Math.Min(r, Math.Min(w / 2, h / 2)));
            e = Math.Max(0, Math.Min(e, h - r));
            // The thin "make way" line also rounds its screen-side corners, so both ends are full semicircles.
            double rt = Math.Min(h / 2, YieldDepth / 2 * y);
            if (e > rt) rt = 0; else e = 0;

            double along = horizontal ? hitW : hitH;
            double cx = along / 2, L = cx - w / 2, R = cx + w / 2;

            // Pointer bulge: the far side (rounded corners included) swells outward along its normal
            // under the mouse, a soft bell that fades out as the note opens.
            double bump = S.HoverBulgeOff || Anim.Lean ? 0 : Anim.Clamp01(HoverBulge) * BulgeHeight * (Anim.Rich ? 1.5 : 1) * (1 - pc) * (1 - b) * (1 - 0.5 * y);
            double sigma = BulgeWidth;
            double Bell(double x) { double d = (x - bulgeX) / sigma; return bump * Math.Exp(-d * d); }
            List<Point> FarSide()
            {
                var pts = new List<Point>();
                void Arc(double ox, double oy, double a0, double a1)
                {
                    int n = Math.Max(2, (int)Math.Ceiling(r / 2));
                    for (int i = 0; i <= n; i++)
                    {
                        double a = a0 + (a1 - a0) * i / n, nx = Math.Cos(a), ny = Math.Sin(a);
                        double px = ox + nx * r, py = oy + ny * r, k = Bell(px);
                        pts.Add(new Point(px + nx * k, py + ny * k));
                    }
                }
                pts.Add(new Point(L, h - r));
                if (r > 0.05) Arc(L + r, h - r, Math.PI, Math.PI / 2);
                for (double x = L + r + 2.5; x < R - r - 1; x += 2.5) pts.Add(new Point(x, h + Bell(x)));
                if (r > 0.05) Arc(R - r, h - r, Math.PI / 2, 0);
                else pts.Add(new Point(R, h));
                return pts;
            }

            StreamGeometry Outline(bool closed)
            {
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    if (rt > 0.05)
                    {
                        c.BeginFigure(new Point(L + rt, 0), closed, closed);
                        c.ArcTo(new Point(L, rt), new Size(rt, rt), 0, false, SweepDirection.Counterclockwise, true, true);
                    }
                    else
                    {
                        c.BeginFigure(new Point(L - e, 0), closed, closed);
                        if (e > 0.05) c.ArcTo(new Point(L, e), new Size(e, e), 0, false, SweepDirection.Clockwise, true, true);
                    }
                    if (bump > 0.05) c.PolyLineTo(FarSide(), true, true);
                    else
                    {
                        c.LineTo(new Point(L, h - r), true, true);
                        if (r > 0.05) c.ArcTo(new Point(L + r, h), new Size(r, r), 0, false, SweepDirection.Counterclockwise, true, true);
                        c.LineTo(new Point(R - r, h), true, true);
                        if (r > 0.05) c.ArcTo(new Point(R, h - r), new Size(r, r), 0, false, SweepDirection.Counterclockwise, true, true);
                    }
                    c.LineTo(new Point(R, rt > 0.05 ? rt : e), true, true);
                    if (rt > 0.05) c.ArcTo(new Point(R - rt, 0), new Size(rt, rt), 0, false, SweepDirection.Counterclockwise, true, true);
                    else if (e > 0.05) c.ArcTo(new Point(R + e, 0), new Size(e, e), 0, false, SweepDirection.Clockwise, true, true);
                }
                if (!edgeToHit.IsIdentity) g.Transform = new MatrixTransform(edgeToHit);
                g.Freeze();
                return g;
            }

            var outline = Outline(true);
            shape.Paint(outline);
            clipHost.Clip = outline;

            // Siri-style flowing rainbow ring around the reminder drop-down (not along the screen edge).
            double glowOp = Anim.Lean ? 0 : Anim.Clamp01((b - 0.3) / 0.5) * (1 - pc);
            if (glowOp > 0.002)
            {
                var ring = Outline(false);
                glowCore.Data = ring;
                glowHalo.Data = ring;
                glowCore.Visibility = glowHalo.Visibility = Visibility.Visible;
            }
            else glowCore.Visibility = glowHalo.Visibility = Visibility.Collapsed;
            glowCore.Opacity = glowOp;
            glowHalo.Opacity = glowOp * 0.9;

            var fill = LerpColor(collapsedColor, expandedColor, Anim.SmoothStep(0, 0.75, p));
            double mb = Anim.Clamp01(MusicBack) * Anim.Clamp01(p * 3);
            var top = LerpColor(fill, Color.FromRgb(0x0A, 0x0A, 0x0C), mb);
            var bottom = LerpColor(fill, musicTint, mb);
            var stops = shapeFill.GradientStops;
            if (stops[0].Color != top) stops[0].Color = stops[1].Color = top;
            if (stops[2].Color != bottom) stops[2].Color = bottom;
            shadow?.SetBounds(L, R, h, r, (Anim.Rich ? 0.4 : 0.28) * pc * (fill.A / 255.0));

            // Content is anchored to the far side of the shape, so it is "pulled out" with it.
            if (panel.Height != eh) panel.Height = eh;
            double pull = h - depthE;
            switch (S.Edge)
            {
                case "top": panelShift.X = 0; panelShift.Y = pull; break;
                case "bottom": panelShift.X = 0; panelShift.Y = -pull; break;
                case "left": panelShift.X = pull; panelShift.Y = 0; break;
                default: panelShift.X = -pull; panelShift.Y = 0; break;
            }
            panel.Opacity = Anim.Clamp01((p - 0.28) / 0.5);
            if (musicPage == null) panel.IsHitTestVisible = p > 0.6;
            SyncPages(eh, p);
            fringe.Opacity = (1 - Anim.Clamp01(p * 4)) * (1 - Anim.Clamp01(b * 3)) * (1 - Anim.Clamp01(y * 2.5));
            double contentOp = Anim.Clamp01((b - 0.35) / 0.5) * (1 - Anim.Clamp01(p * 4));
            bannerContent.Opacity = aiShown ? 0 : contentOp;
            aiCard.Opacity = aiShown ? Anim.Clamp01((b - 0.55) / 0.4) * (1 - Anim.Clamp01(p * 4)) : 0;
            aiCard.IsHitTestVisible = aiShown && b > 0.8;
        }

        static Color LerpColor(Color a, Color b, double t) => Color.FromArgb(
            (byte)Math.Round(Anim.Lerp(a.A, b.A, t)), (byte)Math.Round(Anim.Lerp(a.R, b.R, t)),
            (byte)Math.Round(Anim.Lerp(a.G, b.G, t)), (byte)Math.Round(Anim.Lerp(a.B, b.B, t)));

        /// <summary>Top-left of the note panel in hitRoot coordinates, for a given final note height.</summary>
        Point PanelOrigin(double noteH)
        {
            switch (S.Edge)
            {
                case "bottom": return new Point((hitW - S.ExpandedWidth) / 2, hitH - noteH);
                case "left": return new Point(0, (hitH - noteH) / 2);
                case "right": return new Point(hitW - S.ExpandedWidth, (hitH - noteH) / 2);
                default: return new Point((hitW - S.ExpandedWidth) / 2, 0);
            }
        }

        // ================================================================ expand / collapse

        bool IsPinned =>
            (IsActive && input.IsKeyboardFocusWithin)
            || (!historyMode && input.Text.Length > 0)
            || EditingRow != null
            || undo.IsShown
            || sheet.IsOpen
            || swipes > 0
            || dragging
            || revealHold
            || previewHold;

        NotchPlayback playback;

        void Travel(DoubleAnimation spring, Action completed = null)
        {
            // Both animated presets share frame pacing. Balanced still honors Windows reduced motion.
            if (!Anim.Lean && Anim.Speed > 0 && IsLoaded && spring.Duration.TimeSpan > TimeSpan.Zero)
            {
                double current = Progress;
                if (playback == null)
                {
                    // A previous WPF animation can still hold the dependency property.
                    SetCurrentValue(ProgressProperty, current);
                    BeginAnimation(ProgressProperty, null);
                    playback = new NotchPlayback(Dispatcher, value => Progress = value);
                }
                playback.Start(current, spring, () =>
                {
                    playback = null;
                    completed?.Invoke();
                });
                return;
            }

            playback?.Stop();
            playback = null;
            BeginAnimation(ProgressProperty, spring.Then(completed));
        }

        void Expand()
        {
            if (expanded || hiddenForFullscreen || aiShown) return;
            expanded = true;
            trimTimer?.Stop();
            BeginAnimation(HoverBulgeProperty, Anim.Curve(0, 0.25, Anim.EaseOut));
            StopTicker();
            bannerTimer.Stop();
            Anim.Set(this, BannerProperty, 0);
            if (musicPage != null) SetPage(OpeningPage(), false);
            targetH = TargetPanelH();
            Anim.Set(this, PanelHProperty, targetH);
            Travel(Anim.Spring(1, 0.52, 0.76));
        }

        internal void Collapse()
        {
            if (!expanded) return;
            expanded = false;
            revealHold = false;
            previewHold = false;
            hoverTimer.Stop();
            collapseTimer.Stop();
            forceTimer.Stop();
            EditingRow?.EndEdit(true);
            if (sheet.IsOpen) { sheet.Close(); pendingSheetRow = null;followPlace=null; }
            FinalizeUndo();
            if (IsKeyboardFocusWithin) Keyboard.ClearFocus();
            Travel(Anim.Spring(0, 0.38, 1.0), () =>
            {
                if (expanded) return;
                if (historyMode) SetHistoryMode(false, false);
                listScroll.ScrollToTop();
                StartTicker();
                AiPump();
                EnsureMeter();
                ScheduleTrim(30);
            });
        }

        DispatcherTimer trimTimer;

        /// <summary>Once the note has sat collapsed a while, hand idle memory back (see Native.TrimMemory).</summary>
        internal void ScheduleTrim(double seconds)
        {
            // Avoid forcing hot rendering and font pages out of memory before the next hover.
            if (!Anim.Lean) return;
            if (trimTimer == null)
            {
                trimTimer = new DispatcherTimer(DispatcherPriority.ApplicationIdle);
                trimTimer.Tick += (s, e) =>
                {
                    trimTimer.Stop();
                    // Not while the user is busy with the note or another of our windows.
                    if (expanded || aiShown || Banner > 0.01) return;
                    foreach (Window w in Application.Current.Windows)
                        if (w != this && w.IsVisible && w.IsActive) return;
                    Native.TrimMemory();
                };
            }
            trimTimer.Stop();
            trimTimer.Interval = TimeSpan.FromSeconds(seconds);
            trimTimer.Start();
        }

        /// <summary>
        /// Mouse left the note: collapse after the normal delay, or — if something is holding the
        /// note open (typing, undo, …) — after the longer "force collapse" delay.
        /// </summary>
        internal void MaybeCollapse()
        {
            if (!expanded || hitRoot.IsMouseOver || dragging || StickyHold) return;
            collapseTimer.Stop();
            if (IsPinned)
            {
                if (S.ForceCollapseSeconds > 0 && !revealHold && !previewHold) { forceTimer.Stop(); forceTimer.Start(); }
                return;
            }
            if (S.CollapseDelayMs <= 0) { Collapse(); return; }
            collapseTimer.Interval = TimeSpan.FromMilliseconds(S.CollapseDelayMs);
            collapseTimer.Start();
        }

        void DeferMaybeCollapse() =>
            Dispatcher.BeginInvoke(new Action(MaybeCollapse), DispatcherPriority.Background);

        void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (EditingRow != null) return;
            if (e.Key == Key.Escape)
            {
                if (sheet.IsOpen) { sheet.Close(); pendingSheetRow = null;followPlace=null; DeferMaybeCollapse(); }
                else if (historyMode && input.Text.Length > 0) input.Text = "";
                else Collapse();
                e.Handled = true;
            }
            else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
            {
                if (!historyMode) SetHistoryMode(true, true);
                input.Focus();
                input.SelectAll();
                e.Handled = true;
            }
        }

        /// <summary>Open the note from outside (tray / notification) and keep it open until the mouse visits and leaves.</summary>
        internal void Reveal()
        {
            if (hiddenForFullscreen) return;
            revealHold = true;
            Expand();
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
            t.Tick += (s, e) => { t.Stop(); if (revealHold && !hitRoot.IsMouseOver) { revealHold = false; MaybeCollapse(); } };
            t.Start();
        }

        // ================================================================ settings preview

        /// <summary>
        /// Settings window is tuning something: show the state it affects and hold it there.
        ///   "expanded" note open · "sheet" note open with a sample reminder card ·
        ///   "collapsed" notch only · "banner" sample reminder drop-down · null = release.
        /// Called right after the window is rebuilt, so it snaps into place without animating.
        /// </summary>
        internal void Preview(string mode)
        {
            if (mode == null)
            {
                if (!previewHold) return;
                previewHold = false;
                if (sheet.IsOpen && pendingSheetRow == null) sheet.Close();
                MaybeCollapse();
                return;
            }
            if (hiddenForFullscreen) return;
            if (mode == "ai" || mode == "ai-done" || mode == "ai-doubao" || mode == "ai-ask" || mode == "codex-ask")
            {
                previewHold = false;
                if (expanded) Collapse();
                ShowAi(mode == "codex-ask" ? CodexAskSample() : mode == "ai-doubao" ? AiDoubaoSample() : mode == "ai-ask" ? AiAskSample() : AiSample(mode == "ai"));
                return;
            }
            if (mode == "collapsed" || mode == "banner")
            {
                previewHold = false;
                if (expanded) Collapse();
                if (mode == "banner")
                {
                    bannerText.Text = Environment.GetEnvironmentVariable("NOTCH_BANNER_TEXT") ?? "示例：下午4点开周会";
                    StopTicker();
                    SetGlow(null); StartGlow();
                    BeginAnimation(BannerProperty, Anim.Spring(1, 0.5, 0.62));
                    ((AlarmGlyph)bannerContent.Tag).Wiggle();
                    bannerTimer.Stop();
                    bannerTimer.Start();
                }
                return;
            }
            previewHold = true;
            if (!expanded)
            {
                expanded = true;
                StopTicker();
                Anim.Set(this, BannerProperty, 0);
            }
            if (mode == "sheet" && !sheet.IsOpen)
            {
                pendingSheetRow = null;
                var t = DateTime.Now.AddHours(1);
                sheet.ShowAsk(new DateTime(t.Year, t.Month, t.Day, t.Hour, 0, 0));
            }
            else if (mode != "sheet" && sheet.IsOpen && pendingSheetRow == null) sheet.Close();
            targetH = TargetPanelH();
            Anim.Set(this, PanelHProperty, targetH);
            Anim.Set(this, ProgressProperty, 1);
        }

        // ================================================================ reminder banner

        Grid BuildBannerContent()
        {
            var g = new Grid
            {
                IsHitTestVisible = false, Opacity = 0,
                Width = horizontal ? BannerAlong : S.CollapsedHeight + BannerExtra,
                Height = horizontal ? S.CollapsedHeight + BannerExtra : S.CollapsedWidth,
                HorizontalAlignment = hitRoot.HorizontalAlignment == HorizontalAlignment.Center ? HorizontalAlignment.Center
                    : S.Edge == "left" ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                VerticalAlignment = S.Edge == "top" ? VerticalAlignment.Top
                    : S.Edge == "bottom" ? VerticalAlignment.Bottom : VerticalAlignment.Center,
            };
            var fg = Luma(collapsedColor) > 0.6 ? Color.FromRgb(0x22, 0x22, 0x22) : Color.FromRgb(0xF4, 0xF4, 0xF4);
            var sp = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(18, 0, 18, 0),
            };
            var glyph = new AlarmGlyph(15) { IsHitTestVisible = false };
            glyph.SetColor(AlarmBrush);
            sp.Children.Add(glyph);
            bannerText = new TextBlock
            {
                Foreground = new SolidColorBrush(fg), FontFamily = UiFont, FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = BannerAlong - 70,
            };
            if (horizontal) sp.Children.Add(bannerText);
            g.Children.Add(sp);
            g.Tag = glyph;
            return g;
        }

        /// <summary>Reminder fired: drop the notch down with the todo text, or flash the row if the note is open.</summary>
        internal void ShowReminder(TodoItem item)
        {
            RefreshReminderVisuals();
            var row = Rows(listStack).FirstOrDefault(r => r.Item == item);
            if (expanded) { row?.Flash(); return; }
            if (!S.ReminderNotchBanner || hiddenForFullscreen || aiShown) return;
            bannerText.Text = item.Text;
            StopTicker();
            SetGlow(null); StartGlow();
            BeginAnimation(BannerProperty, Anim.Spring(1, 0.5, 0.62));
            ((AlarmGlyph)bannerContent.Tag).Wiggle();
            bannerTimer.Stop();
            bannerTimer.Start();
        }

        void HideBanner()
        {
            BeginAnimation(BannerProperty, Anim.Spring(0, 0.45, 1.0).Then(() =>
            {
                if (aiShown) return;
                if (Banner < 0.01) glowSpin.BeginAnimation(RotateTransform.AngleProperty, null);
                if (!expanded) StartTicker();
            }));
        }

        void StartGlow()
        {
            if (Anim.Speed == 0) return;   // reduced motion: static colours
            if (Anim.Rich) { glowCore.StrokeThickness = 3; glowHalo.StrokeThickness = 11; ((BlurEffect)glowHalo.Effect).Radius = 16; }
            var spin = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(3.2)) { RepeatBehavior = RepeatBehavior.Forever };
            Timeline.SetDesiredFrameRate(spin, 30);
            glowSpin.BeginAnimation(RotateTransform.AngleProperty, spin);
        }

        // ================================================================ long-press drag along the edge

        DispatcherTimer longPressTimer;
        bool dragging, pressArmed;
        Point pressScreen;
        int dragStartWin;        // window position along the edge, in physical px
        int dragStartMouse;

        void BeginLongPress(MouseButtonEventArgs e)
        {
            // Only on "background": the shape, empty note area, or the collapsed notch — not on controls.
            var src = e.OriginalSource as DependencyObject;
            if (aiShown) return;
            if (src is TextBlock || IsInside<TextBox>(src) || IsInside<TodoRow>(src) || IsInside<CheckMark>(src)
                || IsInside<HistoryIcon>(src) || IsInside<MicButton>(src) || IsInside<ReminderSheet>(src) || IsInside<UndoBar>(src))
                return;
            pressArmed = true;
            pressScreen = PointToScreen(e.GetPosition(this));
            if (longPressTimer == null)
            {
                longPressTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
                longPressTimer.Tick += (s, a) => { longPressTimer.Stop(); if (pressArmed) StartDrag(); };
            }
            longPressTimer.Stop();
            longPressTimer.Start();
        }

        static bool IsInside<T>(DependencyObject d) where T : DependencyObject
        {
            while (d != null)
            {
                if (d is T) return true;
                d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return false;
        }

        void StartDrag()
        {
            if (hwnd == IntPtr.Zero) return;
            dragging = true;
            hitRoot.CaptureMouse();
            Cursor = horizontal ? Cursors.SizeWE : Cursors.SizeNS;
            var pos = Native.GetWindowPos(hwnd);
            dragStartWin = horizontal ? pos.X : pos.Y;
            var m = WF.Cursor.Position;
            dragStartMouse = horizontal ? m.X : m.Y;
            // "Lifted" feedback.
            var st = new ScaleTransform(1, 1, hitW / 2, horizontal ? 0 : hitH / 2);
            hitRoot.RenderTransform = st;
            st.BeginAnimation(ScaleTransform.ScaleXProperty, Anim.Spring(1.04, 0.3, 0.6));
            st.BeginAnimation(ScaleTransform.ScaleYProperty, Anim.Spring(1.04, 0.3, 0.6));
        }

        void OnDragMove(object sender, MouseEventArgs e)
        {
            if (pressArmed && !dragging)
            {
                var p = PointToScreen(e.GetPosition(this));
                if (Math.Abs(p.X - pressScreen.X) > 5 || Math.Abs(p.Y - pressScreen.Y) > 5) { pressArmed = false; longPressTimer?.Stop(); }
                return;
            }
            if (!dragging) return;
            var m = WF.Cursor.Position;
            int delta = (horizontal ? m.X : m.Y) - dragStartMouse;
            var b = CurrentScreen().WorkingArea;
            var pos = Native.GetWindowPos(hwnd);
            var size = Native.GetWindowSize(hwnd);
            int along = dragStartWin + delta;
            // Keep the note itself on screen (the shadow pad may hang off).
            double scale = size.Width / Width;
            int padPx = (int)Math.Round(Pad * scale);
            int noteAlong = (int)Math.Round((horizontal ? S.ExpandedWidth : MaxPanelH) * scale);
            int winAlong = horizontal ? size.Width : size.Height;
            int lo = (horizontal ? b.Left : b.Top) - (winAlong - noteAlong) / 2;
            int hi = (horizontal ? b.Right : b.Bottom) - winAlong + (winAlong - noteAlong) / 2;
            along = Math.Max(lo, Math.Min(hi, along));
            if (horizontal) Native.MoveTopmost(hwnd, along, pos.Y);
            else Native.MoveTopmost(hwnd, pos.X, along);
        }

        void OnDragUp(object sender, MouseButtonEventArgs e)
        {
            pressArmed = false;
            longPressTimer?.Stop();
            if (dragging) { e.Handled = true; EndDrag(true); }
        }

        void EndDrag(bool save)
        {
            if (!dragging) return;
            dragging = false;
            hitRoot.ReleaseMouseCapture();
            Cursor = null;
            if (hitRoot.RenderTransform is ScaleTransform st)
            {
                st.BeginAnimation(ScaleTransform.ScaleXProperty, Anim.Spring(1, 0.35, 0.7));
                st.BeginAnimation(ScaleTransform.ScaleYProperty, Anim.Spring(1, 0.35, 0.7));
            }
            if (save)
            {
                var b = CurrentScreen().WorkingArea;
                var pos = Native.GetWindowPos(hwnd);
                var size = Native.GetWindowSize(hwnd);
                double center = horizontal ? pos.X + size.Width / 2.0 : pos.Y + size.Height / 2.0;
                S.PositionRatio = horizontal ? (center - b.Left) / b.Width : (center - b.Top) / b.Height;
                S.Sanitize();
                AppSettings.Save(S);
            }
            DeferMaybeCollapse();
        }

        // ================================================================ placement / system

        WF.Screen CurrentScreen() =>
            WF.Screen.AllScreens.FirstOrDefault(x => x.DeviceName == S.Monitor) ?? WF.Screen.PrimaryScreen;

        internal void Reposition()
        {
            if (hwnd == IntPtr.Zero || repositioning || dragging) return;
            repositioning = true;
            try
            {
                var b = CurrentScreen().WorkingArea;
                double scale = Native.MonitorScale(b.Left + b.Width / 2, b.Top + b.Height / 2, this);
                double winW = Width * scale, winH = Height * scale;
                double half = (horizontal ? S.ExpandedWidth : MaxPanelH) / 2 * scale;
                int x, y;
                if (horizontal)
                {
                    double cx = b.Left + b.Width * S.PositionRatio;
                    cx = Math.Max(b.Left + half, Math.Min(b.Right - half, cx));
                    x = (int)Math.Round(cx - winW / 2);
                    y = S.Edge == "top" ? b.Top : (int)Math.Round(b.Bottom - winH);
                    if (reserved is Native.RECT rs) y = S.Edge == "top" ? rs.Top : (int)Math.Round(rs.Bottom - winH);
                }
                else
                {
                    double cy = b.Top + b.Height * S.PositionRatio;
                    cy = Math.Max(b.Top + half, Math.Min(b.Bottom - half, cy));
                    y = (int)Math.Round(cy - winH / 2);
                    x = S.Edge == "left" ? b.Left : (int)Math.Round(b.Right - winW);
                    if (reserved is Native.RECT rs) x = S.Edge == "left" ? rs.Left : (int)Math.Round(rs.Right - winW);
                }
                Native.MoveTopmost(hwnd, x, y);
            }
            finally { repositioning = false; }
        }

        void SystemTick()
        {
            if (hwnd == IntPtr.Zero) return;
            bool fs = S.HideOnFullscreen && Native.IsFullscreenAppOn(hwnd);
            if (fs != hiddenForFullscreen)
            {
                hiddenForFullscreen = fs;
                if (fs) { Collapse(); StopTicker(); } else StartTicker();
                BeginAnimation(OpacityProperty, Anim.Curve(fs ? 0 : 1, 0.25, Anim.EaseOut));
                hitRoot.IsHitTestVisible = !fs;
            }
            if (!fs) Native.KeepTopmost(hwnd);
            CheckYield();
        }

        // ================================================================ avoiding other windows
        //   "yield"   : when the foreground window reaches into the notch (e.g. a maximised browser whose
        //               tab close buttons sit under it), shrink to a thin line; push the mouse to the edge
        //               and pause to open it.
        //   "reserve" : reserve a strip the notch's height along the whole edge (like the taskbar), so
        //               maximised windows start below it.

        /// <summary>The collapsed notch's full-size rectangle on screen, in physical pixels.</summary>
        Native.RECT NotchScreenRect()
        {
            double cw = S.CollapsedWidth, ch = S.CollapsedHeight;
            Rect r;
            switch (S.Edge)
            {
                case "bottom": r = new Rect((hitW - cw) / 2, hitH - ch, cw, ch); break;
                case "left": r = new Rect(0, (hitH - cw) / 2, ch, cw); break;
                case "right": r = new Rect(hitW - ch, (hitH - cw) / 2, ch, cw); break;
                default: r = new Rect((hitW - cw) / 2, 0, cw, ch); break;
            }
            var a = hitRoot.PointToScreen(r.TopLeft);
            var z = hitRoot.PointToScreen(r.BottomRight);
            return new Native.RECT { Left = (int)a.X, Top = (int)a.Y, Right = (int)z.X, Bottom = (int)z.Y };
        }

        void CheckYield()
        {
            if (hwnd == IntPtr.Zero || !IsLoaded) return;
            bool on = false;
            if (S.AvoidMode == "yield" && !hiddenForFullscreen)
            {
                bool? hit;
                try { hit = Native.ForegroundOverlaps(hwnd, NotchScreenRect()); }
                catch { hit = false; }
                if (hit == null) return;              // our own window is in front: keep the current state
                on = hit.Value;
            }
            SetYield(on);
        }

        void SetYield(bool on)
        {
            if (on == yielded) return;
            yielded = on;
            BeginAnimation(YieldProperty, on ? Anim.Spring(1, 0.42, 0.95) : Anim.Spring(0, 0.5, 0.8));
            if (on) StopTicker();
            else if (!expanded && !hiddenForFullscreen) StartTicker();
        }

        void ReserveStrip()
        {
            var screen = CurrentScreen();
            var c = screen.Bounds;
            double scale = Native.MonitorScale(c.Left + c.Width / 2, c.Top + c.Height / 2, this);
            reserved = Native.AppBarSetPos(hwnd, S.Edge, c, (int)Math.Ceiling(S.CollapsedHeight * scale));
        }

        IntPtr AppBarHook(IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if ((uint)msg == Native.AppBarCallback && wParam.ToInt32() == Native.ABN_POSCHANGED)
            {
                ReserveStrip();
                Dispatcher.BeginInvoke(new Action(Reposition), DispatcherPriority.Background);
            }
            return IntPtr.Zero;
        }
    }
}
