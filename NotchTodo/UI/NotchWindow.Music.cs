using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using NotchTodo.Core;
using NotchTodo.Media;
using NotchTodo.Motion;

namespace NotchTodo.UI
{
    /// <summary>
    /// Music: while something plays the collapsed notch shows a hopping ♪, the song (or the current lyric
    /// line) and live level bars; the open note gets a second page — cover, lyrics, progress and
    /// ⏮ ⏯ ⏭ — reached with the side arrows, a horizontal swipe / Shift+wheel, or opened directly
    /// while music plays.
    /// </summary>
    public sealed partial class NotchWindow
    {
        // ---- collapsed
        System.Windows.Shapes.Path musicNote;
        readonly TranslateTransform noteHop = new TranslateTransform();
        StackPanel musicBars;
        static readonly double[] BarShape = { 0.55, 0.85, 1.0, 0.75, 0.5 };   // centre bars reach higher, like a spectrum
        readonly double[] barLevel = new double[5];
        double barMax = 12, noteLevel;
        bool musicOnNotch, noteFlowing;
        int quietTicks;

        // ---- pages
        int page;                                  // 0 = todos, 1 = music
        Grid musicPage, pager;
        Border arrowLeft, arrowRight;
        Border dot0, dot1;
        readonly TranslateTransform todoSlide = new TranslateTransform(), musicSlide = new TranslateTransform();
        DateTime lastSwipe;
        double hwheel;

        // ---- music page parts
        Border coverBox;
        Image coverImg;
        TextBlock mpTitle, mpArtist, mpTimeL, mpTimeR;
        Grid lyricView;
        StackPanel lyricStack;
        readonly TranslateTransform lyricShift = new TranslateTransform();
        readonly List<TextBlock> lyricLines = new List<TextBlock>();
        string lyricSheetFor;
        int lyricShown = int.MinValue;
        Grid mpLyrics;
        ColumnDefinition mpLyricCol, mpGapCol;
        Grid mpProgress;
        Border mpBarFill, mpLyricBtn, mpNotchBtn;
        System.Windows.Shapes.Path mpNotchIcon;
        System.Windows.Shapes.Path mpPlayIcon, mpLyricIcon;
        double musicPageH = 220;

        // ---- shared state
        DispatcherTimer meterTimer;
        List<Lyrics.Line> lyrics;
        string lyricsFor;
        int lyricIndex = -1;
        static readonly Random rnd = new Random();

        bool MusicPlaying => S.MusicEnabled && Music.Current != null && Music.Current.Playing;
        bool MusicAvailable => S.MusicEnabled && Music.Current != null;

        void HookMusic()
        {
            if (!S.MusicEnabled) return;
            Music.Changed += OnMusicChanged;
            Closed += (s, e) => { Music.Changed -= OnMusicChanged; meterTimer?.Stop(); };
            SourceInitialized += (s, e) => (PresentationSource.FromVisual(this) as HwndSource)?.AddHook(SwipeHook);
            PreviewMouseWheel += (s, e) =>
            {
                if (!expanded || musicPage == null || Keyboard.Modifiers != ModifierKeys.Shift) return;
                e.Handled = true;
                Swipe(e.Delta < 0 ? 1 : -1);
            };
            Loaded += (s, e) => OnMusicChanged(true);
            MouseMove += (s, e) => { if (expanded && pager != null) ShowArrowsNear(e.GetPosition(pager)); };
        }

        // ================================================================ collapsed notch

        /// <summary>
        /// Our eighth note: a solid tilted oval head under one smooth rounded stroke (stem flowing into a
        /// curved flag) — the soft monoline feel of modern app glyphs, single colour, classic note shape.
        /// </summary>
        static Geometry NoteGeometry()
        {
            var stroke = Geometry.Parse("M6.55,12.2 L6.55,1.4 C7.3,3.7 10.9,4.3 10.75,8.1");
            var pen = new Pen(Brushes.Black, 2.15) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            var g = new GeometryGroup { FillRule = FillRule.Nonzero };
            g.Children.Add(new EllipseGeometry(new Point(3.7, 12.9), 3.7, 2.85) { Transform = new RotateTransform(-24, 3.7, 12.9) });
            g.Children.Add(stroke.GetWidenedPathGeometry(pen));
            g.Freeze();
            return g;
        }

        /// <summary>Adds the note (before the text) and the level bars (after it) to the fringe line.</summary>
        void AddMusicFringe(StackPanel line, double size)
        {
            if (!S.MusicEnabled) return;
            double nh = Math.Round(size * 1.05);
            musicNote = new System.Windows.Shapes.Path
            {
                Data = NoteGeometry(), Stretch = Stretch.Uniform, Height = nh, Width = nh * 0.72,
                Fill = null, VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center, RenderTransform = noteHop,
                Margin = horizontal ? new Thickness(0, 0, 9, 0) : new Thickness(0, 0, 0, 7),
                Visibility = Visibility.Collapsed,
            };
            barMax = Math.Max(7, Math.Min(15, S.CollapsedHeight * 0.5));
            var fg = Luma(collapsedColor) > 0.6 ? Color.FromRgb(0x1C, 0x1C, 0x1E) : Color.FromRgb(0xF5, 0xF5, 0xF7);
            // The note flows between the notch's text colour and the cover's colour.
            noteFlow = new TranslateTransform();
            noteBrush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1), SpreadMethod = GradientSpreadMethod.Repeat, RelativeTransform = noteFlow };
            noteBrush.GradientStops.Add(new GradientStop(fg, 0));
            noteBrush.GradientStops.Add(new GradientStop(fg, 0.5));
            noteBrush.GradientStops.Add(new GradientStop(fg, 1));
            musicNote.Fill = noteBrush;
            musicBars = Bars(fg, 2.4, 1.1);
            musicBars.Margin = horizontal ? new Thickness(10, 0, 0, 0) : new Thickness(0, 8, 0, 0);
            musicBars.Visibility = Visibility.Collapsed;
            int at = line.Children.IndexOf(textPort);
            line.Children.Insert(at, musicNote);
            line.Children.Add(musicBars);
        }

        /// <summary>Five rounded bars that grow from their middle (like the Dynamic Island waveform).</summary>
        StackPanel Bars(Color c, double thick, double gap)
        {
            bool h = horizontal;
            var sp = new StackPanel
            {
                Orientation = h ? Orientation.Horizontal : Orientation.Vertical,
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                Height = h ? barMax : double.NaN, Width = h ? double.NaN : barMax,
            };
            var brush = new SolidColorBrush(c);
            for (int i = 0; i < barLevel.Length; i++)
                sp.Children.Add(new Rectangle
                {
                    Width = h ? thick : 3, Height = h ? 3 : thick, RadiusX = thick / 2, RadiusY = thick / 2, Fill = brush,
                    Margin = h ? new Thickness(gap, 0, gap, 0) : new Thickness(0, gap, 0, gap),
                    VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                });
            return sp;
        }

        double MusicLead => musicNote == null || musicNote.Visibility != Visibility.Visible ? 0
            : horizontal ? musicNote.Width + musicNote.Margin.Right + barLevel.Length * 4.6 + musicBars.Margin.Left
                         : musicNote.Height + musicNote.Margin.Bottom + barLevel.Length * 4.6 + musicBars.Margin.Top;

        /// <summary>Text for the collapsed notch: the lyric line being sung, else "歌名 — 歌手".</summary>
        string MusicLine()
        {
            var m = Music.Current;
            if (m == null) return "";
            if (S.MusicNotchLyrics && lyrics != null && lyricsFor == m.Key && lyricIndex >= 0 && lyricIndex < lyrics.Count) return lyrics[lyricIndex].Text;
            return m.Line;
        }

        void SetMusicFringe(bool on)
        {
            musicOnNotch = on;
            if (musicNote == null) return;
            var v = on ? Visibility.Visible : Visibility.Collapsed;
            musicNote.Visibility = musicBars.Visibility = v;
            if (on && Anim.Speed > 0 && !Anim.Lean)
            {
                if (!noteFlowing)
                {
                    noteFlowing = true;
                    noteFlow.BeginAnimation(TranslateTransform.XProperty,
                        new DoubleAnimation(0, 1, TimeSpan.FromSeconds(3.2)) { RepeatBehavior = RepeatBehavior.Forever });
                }
            }
            else if (noteFlowing) { noteFlowing = false; noteFlow.BeginAnimation(TranslateTransform.XProperty, null); }
            EnsureMeter();
        }

        // ================================================================ events

        async void OnMusicChanged(bool songChanged)
        {
            var m = Music.Current;
            if (m == null)
            {
                lyricsFor = null; lyrics = null; lyricsLoaded = false; lyricIndex = -1;
                if (page == 1) SetPage(0, expanded);
            }
            RefreshMusicPage();
            RefreshPager();
            if (!expanded && !aiShown && Banner < 0.01 && !yielded && musicNote != null) UpdateTickerText(songChanged);
            EnsureMeter();

            if (m != null && S.MusicLyrics && lyricsFor != m.Key)
            {
                lyricsFor = m.Key;
                lyrics = null;
                lyricsLoaded = false;
                lyricIndex = -1;
                RefreshMusicPage();
                var found = await Lyrics.Find(m);
                if (Music.Current?.Key == m.Key && lyricsFor == m.Key) { lyrics = found; lyricsLoaded = true; RefreshMusicPage(); }
            }
        }

        /// <summary>~30 fps while the bars, the hopping note or the music page are on screen.</summary>
        void EnsureMeter()
        {
            bool need = S.MusicEnabled && Music.Current != null
                && ((musicOnNotch && !expanded && !yielded) || (expanded && page == 1));
            if (!need) { meterTimer?.Stop(); return; }
            if (meterTimer == null)
            {
                meterTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(Anim.Rich ? 16 : 33) };
                meterTimer.Tick += (s, e) => MeterTick();
            }
            // 性能优先: only lyrics/progress need updating, 4×/s is plenty; 效果优先: 60 fps waveform.
            var iv = TimeSpan.FromMilliseconds(Anim.Lean ? 250 : Anim.Rich ? 16 : 33);
            if (meterTimer.Interval != iv) meterTimer.Interval = iv;
            if (!meterTimer.IsEnabled) meterTimer.Start();
        }

        void MeterTick()
        {
            var m = Music.Current;
            if (m == null) { meterTimer.Stop(); return; }
            double t = Environment.TickCount / 1000.0;

            // ---- level bars + hopping note
            bool notchBars = musicOnNotch && !expanded && musicBars != null;
            if (notchBars && Anim.Lean)
            {
                // Still bars, no hopping note.
                for (int i = 0; i < barLevel.Length; i++) barLevel[i] = m.Playing ? BarShape[i] * 0.7 : 0.12;
                SetBars(musicBars, barMax);
                noteHop.X = noteHop.Y = 0;
            }
            else if (notchBars)
            {
                double raw = m.Playing ? Music.Peak() : 0;
                // No reading (exclusive-mode output, muted, or no meter): keep a calm made-up pulse while playing.
                quietTicks = raw > 0.01 ? 0 : quietTicks + 1;
                if (m.Playing && quietTicks > 45) raw = 0.32 + 0.12 * Math.Sin(t * 2.1);
                double peak = Math.Sqrt(Math.Min(1, raw * 1.6));
                for (int i = 0; i < barLevel.Length; i++)
                {
                    // Each bar wobbles at its own pace around the live level, so it reads as a spectrum.
                    double wob = 0.5 + 0.5 * Math.Abs(Math.Sin(t * (5.1 + i * 1.6) + i * 1.9)) + (rnd.NextDouble() - 0.5) * 0.2;
                    double target = m.Playing ? Math.Max(0.12, peak * wob * BarShape[i] * 1.15) : 0.12;
                    barLevel[i] += (target - barLevel[i]) * (target > barLevel[i] ? 0.55 : 0.16);   // fast attack, slow fall
                }
                if (notchBars) SetBars(musicBars, barMax);
                noteLevel += ((m.Playing ? peak : 0) - noteLevel) * 0.25;
                double hop = -Math.Abs(Math.Sin(t * 4.2)) * 1.8 * Anim.Clamp01(noteLevel * 1.4);
                if (horizontal) noteHop.Y = hop; else noteHop.X = S.Edge == "left" ? -hop : hop;
            }

            // ---- lyrics follow the song
            if (lyrics != null && lyricsFor == m.Key && m.HasTimeline)
            {
                int i = Lyrics.IndexAt(lyrics, m.Now + TimeSpan.FromSeconds(0.25));
                if (i != lyricIndex)
                {
                    lyricIndex = i;
                    UpdateLyricTexts();
                    if (musicOnNotch && !expanded && !aiShown && Banner < 0.01) UpdateTickerText(true);
                }
            }

            // ---- progress (music page)
            if (expanded && page == 1) UpdateProgress(m);
        }

        void SetBars(StackPanel bars, double max)
        {
            for (int i = 0; i < barLevel.Length && i < bars.Children.Count; i++)
            {
                var r = (Rectangle)bars.Children[i];
                double len = Math.Max(r.RadiusX * 2, max * Anim.Clamp01(barLevel[i]));
                if (bars.Orientation == Orientation.Horizontal) r.Height = len; else r.Width = len;
            }
        }

        // ================================================================ pages

        void BuildPages()
        {
            panel.RenderTransform = new TransformGroup { Children = { todoSlide, panelShift } };
            if (!S.MusicEnabled) return;
            musicPage = BuildMusicPage();
            pager = BuildPager();
            int at = clipHost.Children.IndexOf(panel) + 1;
            clipHost.Children.Insert(at, musicPage);
            clipHost.Children.Insert(at + 1, pager);
            SetPage(0, false);
        }

        /// <summary>Mirror the note panel's fade, height and hit-testing onto the page layer (called from UpdateShape).</summary>
        void SyncPages(double eh, double p)
        {
            if (musicPage == null) return;
            double o = Anim.Clamp01((p - 0.28) / 0.5);
            if (musicPage.Height != eh) musicPage.Height = pager.Height = eh;
            if (pager.Width != NoteW) pager.Width = NoteW;
            musicPage.Opacity = o;
            pager.Opacity = o;
            bool live = p > 0.6;
            panel.IsHitTestVisible = live && page == 0;
            musicPage.IsHitTestVisible = live && page == 1;
            pager.IsHitTestVisible = live;
        }

        Grid PageGrid() => new Grid
        {
            Width = S.ExpandedWidth,
            HorizontalAlignment = panel.HorizontalAlignment, VerticalAlignment = panel.VerticalAlignment,
            Background = Brushes.Transparent, Opacity = 0,
        };

        // Two-column music card (cover · progress · controls | lyrics), or one column without lyrics.
        // The card is laid out at full size and drawn at MusicScale; the side margins (room for the
        // page arrows) stay unscaled.
        const double MusicScale = 0.7, MusicColW = 262, MusicSide = 30, MusicLyricW = 236, MusicGap = 36;
        double MusicNarrowW => MusicColW * MusicScale + 2 * MusicSide;
        double MusicWideW => MusicNarrowW + (MusicGap + MusicLyricW) * MusicScale;
        bool LyricsColumn => S.MusicLyrics && S.MusicLyricsShown && Music.Current != null;
        bool lyricsLoaded;
        /// <summary>The page the user last switched to by hand; the note reopens there (any page, any reason).</summary>
        int chosenPage = -1;
        const int PageCount = 2;
        LinearGradientBrush noteBrush;
        TranslateTransform noteFlow;
        Rect stickyScreen;
        DispatcherTimer stickyTimer;
        double MusicPageW => LyricsColumn ? MusicWideW : MusicNarrowW;

        void SetNoteWidth(double w, bool animate)
        {
            if (wideTo <= 0) wideFrom = wideTo = S.ExpandedWidth;
            if (Math.Abs(w - wideTo) < 0.5) return;
            wideFrom = NoteW;
            wideTo = w;
            if (expanded && w < wideFrom) HoldWhileInside();   // narrowing: the pointer may end up outside
            if (animate && Anim.Speed > 0 && expanded) BeginAnimation(WideProperty, Anim.Spring(1, 0.5, 0.86, from: 0));
            else { BeginAnimation(WideProperty, null); Wide = 1; UpdateShape(); }
        }

        bool PageAvailable(int i) => i == 0 || (i == 1 && MusicAvailable);

        /// <summary>Which page the note opens on: the one the user last picked by hand, else music while it plays.</summary>
        int OpeningPage()
        {
            if (chosenPage >= 0 && PageAvailable(chosenPage)) return chosenPage;
            return S.MusicFirst && MusicPlaying ? 1 : 0;
        }

        /// <summary>Show page <paramref name="to"/>. dir = +1 / -1 is the direction it slides in from (0: by index).</summary>
        void SetPage(int to, bool animate, int dir = 0)
        {
            if (musicPage == null) { page = 0; return; }
            if (!PageAvailable(to)) to = 0;
            bool changed = to != page;
            int from = page;
            page = to;
            if (dir == 0) dir = to >= from ? 1 : -1;
            double d = (S.ExpandedWidth + MusicPageW) / 2 + 12;   // far enough that the two never overlap
            var slides = new[] { todoSlide, musicSlide };
            for (int i = 0; i < slides.Length; i++)
            {
                var t = slides[i];
                double target = i == page ? 0 : (i == from && changed ? -dir * d : 2 * d);
                if (animate && Anim.Speed > 0 && changed && (i == page || i == from))
                {
                    double start = i == page ? dir * d : t.X;
                    t.BeginAnimation(TranslateTransform.XProperty, Anim.Spring(target, 0.5, 0.86, from: start));
                }
                else if (!(animate && i == from && changed))
                {
                    t.BeginAnimation(TranslateTransform.XProperty, null);
                    t.X = target;
                }
            }
            SetNoteWidth(page == 1 ? MusicPageW : S.ExpandedWidth, animate);
            if (animate && Anim.Speed > 0) BeginAnimation(MusicBackProperty, Anim.Curve(page == 1 ? 1 : 0, 0.35, Anim.EaseInOut));
            else { BeginAnimation(MusicBackProperty, null); MusicBack = page == 1 ? 1 : 0; }
            if (changed && page == 1 && input.IsKeyboardFocusWithin) Keyboard.ClearFocus();
            SyncPages(PanelH, Progress);
            RefreshPager();
            if (changed && expanded) RefreshHeight();
            EnsureMeter();
            if (page == 1) UpdateProgress(Music.Current);
        }

        /// <summary>
        /// The note is about to get narrower under the pointer. Don't let it collapse just because the
        /// pointer is now beside it: hold it open until the pointer leaves where the wide note was.
        /// </summary>
        void HoldWhileInside()
        {
            if (!hitRoot.IsMouseOver || shape?.Data == null) return;
            var b = shape.Data.Bounds;
            if (b.IsEmpty) return;
            stickyScreen = new Rect(hitRoot.PointToScreen(b.TopLeft), hitRoot.PointToScreen(b.BottomRight));
            stickyScreen.Inflate(6, 6);
            if (stickyTimer == null)
            {
                stickyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
                stickyTimer.Tick += (s, e) =>
                {
                    if (!expanded) { stickyTimer.Stop(); return; }
                    var c = System.Windows.Forms.Cursor.Position;
                    if (!stickyScreen.Contains(new Point(c.X, c.Y))) { stickyTimer.Stop(); MaybeCollapse(); }
                };
            }
            stickyTimer.Start();
        }

        internal bool StickyHold => stickyTimer != null && stickyTimer.IsEnabled;

        /// <summary>User paging (arrows, swipe, Shift+wheel): cycles through the available pages and is remembered.</summary>
        void Swipe(int dir)
        {
            if ((DateTime.Now - lastSwipe).TotalMilliseconds < 450) return;
            int to = page;
            for (int k = 0; k < PageCount; k++)
            {
                to = ((to + dir) % PageCount + PageCount) % PageCount;
                if (PageAvailable(to)) break;
            }
            if (to == page) return;
            lastSwipe = DateTime.Now;
            chosenPage = to;
            SetPage(to, true, dir);
        }

        /// <summary>Touchpad two-finger swipe / tilt wheel arrive as WM_MOUSEHWHEEL.</summary>
        IntPtr SwipeHook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            const int WM_MOUSEHWHEEL = 0x020E;
            if (msg != WM_MOUSEHWHEEL || !expanded || musicPage == null) return IntPtr.Zero;
            int delta = (short)((long)w >> 16);
            hwheel += delta;
            if (Math.Abs(hwheel) >= 120) { Swipe(hwheel > 0 ? 1 : -1); hwheel = 0; }
            handled = true;
            return IntPtr.Zero;
        }

        Grid BuildPager()
        {
            var g = PageGrid();
            g.Background = null;
            g.RenderTransform = panelShift;
            Border Arrow(bool left)
            {
                var path = new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse(left ? "M4,0 L0,4.5 L4,9" : "M0,0 L4,4.5 L0,9"),
                    Stroke = TextBrush, StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    Margin = left ? new Thickness(0, 0, 1.5, 0) : new Thickness(1.5, 0, 0, 0),
                };
                var idle = LineBrush;
                var hot = Frozen(Color.FromArgb((byte)Math.Min(255, LineBrush.Color.A * 2.2), TextBrush.Color.R, TextBrush.Color.G, TextBrush.Color.B));
                var b = new Border
                {
                    Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = idle, Cursor = Cursors.Hand, Child = path,
                    HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                    Margin = left ? new Thickness(5, 0, 0, 0) : new Thickness(0, 0, 5, 0), Opacity = 0.8,
                };
                b.MouseEnter += (s, e) => { b.Background = hot; b.BeginAnimation(OpacityProperty, null); b.Opacity = 1; };
                b.MouseLeave += (s, e) => { b.Background = idle; if (b.IsHitTestVisible) { b.BeginAnimation(OpacityProperty, null); b.Opacity = 0.8; } };
                b.MouseLeftButtonUp += (s, e) => { e.Handled = true; lastSwipe = DateTime.MinValue; Swipe(left ? -1 : 1); };
                return b;
            }
            arrowLeft = Arrow(true);
            arrowRight = Arrow(false);
            g.Children.Add(arrowLeft);
            g.Children.Add(arrowRight);
            // Page indicator: the current page is a short capsule, the other a dot.
            var dots = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = S.Edge == "bottom" ? VerticalAlignment.Top : VerticalAlignment.Bottom,
                Margin = S.Edge == "bottom" ? new Thickness(0, 5, 0, 0) : new Thickness(0, 0, 0, 6), IsHitTestVisible = false,
            };
            dot0 = new Border { Height = 5, CornerRadius = new CornerRadius(2.5), Margin = new Thickness(2, 0, 2, 0) };
            dot1 = new Border { Height = 5, CornerRadius = new CornerRadius(2.5), Margin = new Thickness(2, 0, 2, 0) };
            dots.Children.Add(dot0);
            dots.Children.Add(dot1);
            g.Children.Add(dots);
            return g;
        }

        /// <summary>
        /// The music card leaves room for its arrows; on the note page they would sit on the todo text,
        /// so there they only appear when the pointer comes near that side.
        /// </summary>
        void ShowArrowsNear(Point? at)
        {
            if (arrowLeft == null) return;
            bool always = page != 0;
            double w = pager.ActualWidth > 0 ? pager.ActualWidth : NoteW;
            bool nearL = always || (at is Point a && a.X >= 0 && a.X < 46);
            bool nearR = always || (at is Point b && b.X <= w && b.X > w - 46);
            void Set(Border arrow, bool on)
            {
                if (arrow.IsHitTestVisible == on && arrow.Tag != null) return;
                arrow.Tag = on;
                arrow.IsHitTestVisible = on;
                arrow.BeginAnimation(OpacityProperty, Anim.Speed > 0 ? Anim.Curve(on ? 0.8 : 0, 0.18, Anim.EaseOut) : null);
                if (Anim.Speed == 0) arrow.Opacity = on ? 0.8 : 0;
            }
            Set(arrowLeft, nearL);
            Set(arrowRight, nearR);
        }

        void RefreshPager()
        {
            if (pager == null) return;
            bool any = MusicAvailable;
            arrowLeft.Visibility = arrowRight.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            ShowArrowsNear(null);
            ((Panel)dot0.Parent).Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            dot0.Width = page == 0 ? 14 : 5;
            dot1.Width = page == 1 ? 14 : 5;
            dot0.Background = page == 0 ? TextBrush : SubBrush;
            dot1.Background = page == 1 ? TextBrush : SubBrush;
            dot0.Opacity = page == 0 ? 0.9 : 0.5;
            dot1.Opacity = page == 1 ? 0.9 : 0.5;
        }

        // ================================================================ music page

        // The music card always uses its own dark look (like the reference), whatever the note theme.
        static readonly SolidColorBrush MWhite = Fz(Colors.White), MSoft = Fz(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF)),
            MTrack = Fz(Color.FromArgb(0x5C, 0xFF, 0xFF, 0xFF)), MHover = Fz(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)),
            MLine = Fz(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF)), MBlue = Fz(Color.FromRgb(0x8C, 0xC4, 0xFF));
        static readonly Color MDefaultTint = Color.FromRgb(0x2F, 0x5F, 0x96);
        static SolidColorBrush Fz(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

        Grid BuildMusicPage()
        {
            var g = PageGrid();
            g.Width = MusicNarrowW;
            g.RenderTransform = new TransformGroup { Children = { musicSlide, panelShift } };
            g.Background = null;   // the backdrop is a separate full-shape layer (musicBack)
            bool bottom = S.Edge == "bottom";
            var body = new Grid
            {
                Margin = new Thickness(MusicSide, TopPad + (bottom ? 14 : 6), MusicSide, BottomPad + (bottom ? 2 : 14)),
                VerticalAlignment = bottom ? VerticalAlignment.Bottom : VerticalAlignment.Top,
                LayoutTransform = new ScaleTransform(MusicScale, MusicScale),
            };
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(MusicColW) });
            mpGapCol = new ColumnDefinition { Width = new GridLength(MusicGap) };
            mpLyricCol = new ColumnDefinition { Width = new GridLength(MusicLyricW) };
            body.ColumnDefinitions.Add(mpGapCol);
            body.ColumnDefinitions.Add(mpLyricCol);
            var semi = FontWeights.SemiBold;
            var bold = FontWeights.Bold;

            var left = new StackPanel();
            // cover · title / artist (bottom-aligned to the cover)
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition());
            coverImg = new Image { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(coverImg, BitmapScalingMode.HighQuality);
            var placeholder = new System.Windows.Shapes.Path
            {
                Data = NoteGeometry(), Stretch = Stretch.Uniform, Height = 26, Fill = MTrack,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            coverBox = new Border
            {
                Width = 66, Height = 66, CornerRadius = new CornerRadius(12), Background = MHover, ClipToBounds = true,
                Child = new Grid { Children = { placeholder, coverImg } },
            };
            coverBox.Loaded += (s, e) => ClipRounded(coverBox);
            head.Children.Add(coverBox);
            var titles = new StackPanel { Margin = new Thickness(13, 0, 0, 3), VerticalAlignment = VerticalAlignment.Bottom };
            Grid.SetColumn(titles, 1);
            mpTitle = new TextBlock { FontSize = 18, FontWeight = bold, Foreground = MWhite, TextTrimming = TextTrimming.CharacterEllipsis };
            mpArtist = new TextBlock { FontSize = 14, FontWeight = semi, Foreground = MSoft, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
            titles.Children.Add(mpTitle);
            titles.Children.Add(mpArtist);
            head.Children.Add(titles);
            left.Children.Add(head);

            // 02:36 ━━━━━━━━───── -02:13
            mpProgress = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            mpProgress.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            mpProgress.ColumnDefinitions.Add(new ColumnDefinition());
            mpProgress.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            mpTimeL = new TextBlock { FontSize = 15, FontWeight = semi, Foreground = MWhite, VerticalAlignment = VerticalAlignment.Center, MinWidth = 42 };
            mpTimeR = new TextBlock { FontSize = 15, FontWeight = semi, Foreground = MWhite, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right, MinWidth = 48 };
            Grid.SetColumn(mpTimeR, 2);
            var track = new Grid { Height = 18, Margin = new Thickness(8, 0, 8, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(track, 1);
            track.Children.Add(new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = MTrack, VerticalAlignment = VerticalAlignment.Center });
            mpBarFill = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = MWhite, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Width = 0 };
            track.Children.Add(mpBarFill);
            // Seekable players: click/drag seeks. Players we can't seek (网易云 etc.): dragging lines our
            // lyrics clock up with where the player really is, without touching the player.
            bool CanSeek(MusicInfo cm) => cm != null && cm.HasTimeline && cm.CanSeek;
            bool dragging = false;
            TimeSpan At(MouseEventArgs e, MusicInfo cm) => TimeSpan.FromSeconds(cm.Duration.TotalSeconds * Anim.Clamp01(e.GetPosition(track).X / Math.Max(1, track.ActualWidth)));
            void Preview(TimeSpan t, MusicInfo cm)
            {
                mpTimeL.Text = Clock(t);
                mpTimeR.Text = "-" + Clock(cm.Duration - t);
                mpBarFill.Width = track.ActualWidth * Anim.Clamp01(t.TotalSeconds / cm.Duration.TotalSeconds);
            }
            track.MouseEnter += (s, e) =>
            {
                var cm = Music.Current;
                bool seek = CanSeek(cm), cal = !seek && Music.CanCalibrate(cm);
                track.Cursor = seek || cal ? Cursors.Hand : Cursors.Arrow;
                track.ToolTip = seek ? null : cal ? "这个播放器不支持从外部调整进度。\n歌词对不上时，把这里拖到和播放器一样的位置即可校准。" : "这个播放器不支持从外部调整进度";
                if (!seek && !cal) return;
                foreach (Border b in track.Children) { b.Height = 8; b.CornerRadius = new CornerRadius(4); }
            };
            track.MouseLeave += (s, e) => { if (!dragging) foreach (Border b in track.Children) { b.Height = 6; b.CornerRadius = new CornerRadius(3); } };
            track.MouseLeftButtonDown += (s, e) =>
            {
                var cm = Music.Current;
                if (!CanSeek(cm) && !Music.CanCalibrate(cm)) return;
                e.Handled = true;
                dragging = track.CaptureMouse();
                Preview(At(e, cm), cm);
            };
            track.MouseMove += (s, e) => { if (dragging && Music.Current is MusicInfo cm && cm.Duration > TimeSpan.Zero) Preview(At(e, cm), cm); };
            track.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                if (!dragging) return;
                dragging = false;
                track.ReleaseMouseCapture();
                var cm = Music.Current;
                if (cm == null || cm.Duration <= TimeSpan.Zero) return;
                if (CanSeek(cm)) Music.Seek(At(e, cm));
                else if (Music.CanCalibrate(cm)) Music.Calibrate(At(e, cm));
                if (!track.IsMouseOver) foreach (Border b in track.Children) { b.Height = 6; b.CornerRadius = new CornerRadius(3); }
            };
            track.LostMouseCapture += (s, e) => dragging = false;
            mpProgress.Children.Add(mpTimeL);
            mpProgress.Children.Add(track);
            mpProgress.Children.Add(mpTimeR);
            left.Children.Add(mpProgress);

            // 💬  ⏪  ⏸  ⏩
            var ctl = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Columns = 5, Margin = new Thickness(-4, 6, -4, 0) };
            Border Btn(string data, double w, double h, Action click, out System.Windows.Shapes.Path icon)
            {
                icon = new System.Windows.Shapes.Path { Data = Geometry.Parse(data), Fill = MWhite, Width = w, Height = h, Stretch = Stretch.Uniform };
                var b = new Border
                {
                    Width = 48, Height = 40, CornerRadius = new CornerRadius(10), Background = Brushes.Transparent, Cursor = Cursors.Hand,
                    Child = icon, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(),
                };
                var st = (ScaleTransform)b.RenderTransform;
                b.MouseEnter += (s, e) => b.Background = MHover;
                b.MouseLeave += (s, e) => { b.Background = Brushes.Transparent; st.ScaleX = st.ScaleY = 1; };
                b.MouseLeftButtonDown += (s, e) => { e.Handled = true; st.ScaleX = st.ScaleY = 0.88; };
                b.MouseLeftButtonUp += (s, e) =>
                {
                    e.Handled = true;
                    st.BeginAnimation(ScaleTransform.ScaleXProperty, Anim.Spring(1, 0.35, 0.6, from: st.ScaleX));
                    st.BeginAnimation(ScaleTransform.ScaleYProperty, Anim.Spring(1, 0.35, 0.6, from: st.ScaleY));
                    click();
                };
                return b;
            }
            mpLyricBtn = Btn(LyricIcon, 21, 19, () =>
            {
                S.MusicLyricsShown = !S.MusicLyricsShown;
                AppSettings.Save(S);
                RefreshMusicPage();
            }, out mpLyricIcon);
            mpLyricBtn.ToolTip = "歌词";
            ctl.Children.Add(mpLyricBtn);
            ctl.Children.Add(Btn(PrevIcon, 25, 17, Music.Previous, out _));
            ctl.Children.Add(Btn(PlayIcon, 19, 23, Music.PlayPause, out mpPlayIcon));
            ctl.Children.Add(Btn(NextIcon, 25, 17, Music.Next, out _));
            // What the collapsed notch shows while music plays: rolling lyrics, or just "song — artist".
            mpNotchBtn = Btn(NotchLyricIcon, 22, 14, () =>
            {
                S.MusicNotchLyrics = !S.MusicNotchLyrics;
                AppSettings.Save(S);
                RefreshMusicPage();
            }, out mpNotchIcon);
            ctl.Children.Add(mpNotchBtn);
            left.Children.Add(ctl);
            body.Children.Add(left);

            // | lyrics
            mpLyrics = new Grid();
            Grid.SetColumn(mpLyrics, 2);
            var divider = new Border { Width = 1, Background = MLine, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-MusicGap / 2, 2, 0, 2) };
            mpLyrics.Children.Add(divider);
            // A rolling lyric sheet: every line in one column that glides up as the song moves on,
            // edges faded out. Fixed height = the left column's, so it never changes the card's size.
            var fade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            fade.GradientStops.Add(new GradientStop(Colors.Transparent, 0));
            fade.GradientStops.Add(new GradientStop(Colors.Black, 0.16));
            fade.GradientStops.Add(new GradientStop(Colors.Black, 0.78));
            fade.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
            fade.Freeze();
            lyricView = new Grid { Height = 142, ClipToBounds = true, OpacityMask = fade, VerticalAlignment = VerticalAlignment.Center };
            // In a Canvas so the (tall) sheet isn't layout-clipped to the view before it is shifted.
            lyricStack = new StackPanel { RenderTransform = lyricShift, Width = MusicLyricW };
            var sheetHost = new Canvas();
            sheetHost.Children.Add(lyricStack);
            lyricView.Children.Add(sheetHost);
            lyricView.SizeChanged += (s, e) => { if (e.NewSize.Width > 0) lyricStack.Width = e.NewSize.Width; ScrollLyrics(false); };
            mpLyrics.Children.Add(lyricView);
            body.Children.Add(mpLyrics);

            g.Children.Add(body);
            g.Tag = body;
            return g;
        }

        // A notch pill with two text lines in it.
        const string NotchLyricIcon = "M4,0 H20 C22.2,0 24,1.8 24,4 V10 C24,12.2 22.2,14 20,14 H4 C1.8,14 0,12.2 0,10 V4 C0,1.8 1.8,0 4,0 Z M5,4.3 V5.9 H19 V4.3 Z M5,8.1 V9.7 H14.5 V8.1 Z";
        const string LyricIcon = "M4.5,0 H15.5 C18,0 20,2 20,4.5 V10.5 C20,13 18,15 15.5,15 H9.5 L5.2,18.6 C4.5,19.2 3.5,18.7 3.5,17.8 V15 C1.5,14.6 0,12.8 0,10.5 V4.5 C0,2 2,0 4.5,0 Z M6.2,5 C5.2,5 4.6,5.8 4.6,6.7 C4.6,7.6 5.3,8.3 6.1,8.3 C5.9,9.2 5.4,9.8 4.7,10.2 L5.3,11 C6.9,10.3 7.9,9 7.9,7.1 C7.9,5.8 7.2,5 6.2,5 Z M11.4,5 C10.4,5 9.8,5.8 9.8,6.7 C9.8,7.6 10.5,8.3 11.3,8.3 C11.1,9.2 10.6,9.8 9.9,10.2 L10.5,11 C12.1,10.3 13.1,9 13.1,7.1 C13.1,5.8 12.4,5 11.4,5 Z";

        const string PlayIcon = "M2,0 C1,0 0,0.7 0,2 L0,16 C0,17.3 1,18 2,18 C2.4,18 2.8,17.9 3.2,17.6 L15,10.6 C16.3,9.8 16.3,8.2 15,7.4 L3.2,0.4 C2.8,0.1 2.4,0 2,0 Z";
        const string PauseIcon = "M1.5,0 H4.5 C5.3,0 6,0.7 6,1.5 V16.5 C6,17.3 5.3,18 4.5,18 H1.5 C0.7,18 0,17.3 0,16.5 V1.5 C0,0.7 0.7,0 1.5,0 Z M11.5,0 H14.5 C15.3,0 16,0.7 16,1.5 V16.5 C16,17.3 15.3,18 14.5,18 H11.5 C10.7,18 10,17.3 10,16.5 V1.5 C10,0.7 10.7,0 11.5,0 Z";
        const string NextIcon = "M0,1.3 C0,0.3 1.1,-0.3 1.9,0.3 L10,5.9 C10.6,6.4 10.6,7.4 10,7.9 L1.9,13.5 C1.1,14.1 0,13.5 0,12.5 Z M10.5,1.3 C10.5,0.3 11.6,-0.3 12.4,0.3 L20.5,5.9 C21.1,6.4 21.1,7.4 20.5,7.9 L12.4,13.5 C11.6,14.1 10.5,13.5 10.5,12.5 Z";
        const string PrevIcon = "M21,1.3 C21,0.3 19.9,-0.3 19.1,0.3 L11,5.9 C10.4,6.4 10.4,7.4 11,7.9 L19.1,13.5 C19.9,14.1 21,13.5 21,12.5 Z M10.5,1.3 C10.5,0.3 9.4,-0.3 8.6,0.3 L0.5,5.9 C-0.1,6.4 -0.1,7.4 0.5,7.9 L8.6,13.5 C9.4,14.1 10.5,13.5 10.5,12.5 Z";

        static void ClipRounded(Border b) =>
            b.Child.Clip = new RectangleGeometry(new Rect(0, 0, b.ActualWidth, b.ActualHeight), b.CornerRadius.TopLeft, b.CornerRadius.TopLeft);

        /// <summary>The cover's own colour, deepened so white text stays readable on it.</summary>
        static Color CoverTint(ImageSource img)
        {
            try
            {
                if (img is System.Windows.Media.Imaging.BitmapSource bs)
                {
                    var conv = new System.Windows.Media.Imaging.FormatConvertedBitmap(bs, PixelFormats.Bgra32, null, 0);
                    int w = conv.PixelWidth, h = conv.PixelHeight, stride = w * 4;
                    var px = new byte[stride * h];
                    conv.CopyPixels(px, stride, 0);
                    double r = 0, g = 0, b = 0, n = 0;
                    for (int i = 0; i < px.Length; i += 16)
                    {
                        double B = px[i] / 255.0, G = px[i + 1] / 255.0, R = px[i + 2] / 255.0;
                        double mx = Math.Max(R, Math.Max(G, B)), mn = Math.Min(R, Math.Min(G, B));
                        double wgt = mx < 0.12 ? 0.05 : 0.2 + (mx - mn) * 3;   // favour colourful pixels over grey/black
                        r += R * wgt; g += G * wgt; b += B * wgt; n += wgt;
                    }
                    if (n > 0)
                    {
                        r /= n; g /= n; b /= n;
                        double mx = Math.Max(r, Math.Max(g, b));
                        double k = mx > 0 ? 0.46 / mx : 1;             // same hue, fixed dark brightness so white lyrics stay readable
                        return Color.FromRgb((byte)Math.Min(255, r * k * 255), (byte)Math.Min(255, g * k * 255), (byte)Math.Min(255, b * k * 255));
                    }
                }
            }
            catch { }
            return MDefaultTint;
        }

        ImageSource tintFor;

        void RefreshMusicPage()
        {
            if (musicPage == null) return;
            var m = Music.Current;
            if (m == null) return;
            mpTitle.Text = m.Title;
            mpArtist.Text = m.Album.Length > 0 && m.Album != m.Title ? (m.Artist.Length > 0 ? m.Artist + " - " + m.Album : m.Album) : m.Artist;
            coverImg.Source = m.Cover;
            if (tintFor != m.Cover || tintFor == null)
            {
                tintFor = m.Cover;
                var tint = m.Cover == null ? MDefaultTint : CoverTint(m.Cover);
                if (noteBrush != null)
                {
                    // A bright version of the cover colour for the note (the backdrop uses a deep one).
                    double mx = Math.Max(tint.R, Math.Max(tint.G, tint.B)) / 255.0;
                    double k = mx > 0 ? 1 / mx : 1;
                    var vivid = Color.FromRgb((byte)Math.Min(255, tint.R * k), (byte)Math.Min(255, tint.G * k), (byte)Math.Min(255, tint.B * k));
                    noteBrush.GradientStops[1].Color = vivid;
                }
                musicTint = tint;
                UpdateShape();
            }
            mpPlayIcon.Data = Geometry.Parse(m.Playing ? PauseIcon : PlayIcon);
            mpPlayIcon.Width = m.Playing ? 17 : 19;
            mpLyricBtn.Visibility = S.MusicLyrics ? Visibility.Visible : Visibility.Hidden;
            mpLyricIcon.Opacity = S.MusicLyricsShown ? 1 : 0.45;
            mpNotchBtn.Visibility = S.MusicLyrics ? Visibility.Visible : Visibility.Hidden;
            mpNotchIcon.Opacity = S.MusicNotchLyrics ? 1 : 0.45;
            mpNotchBtn.ToolTip = S.MusicNotchLyrics ? "刘海显示歌词（点击改为只显示歌名）" : "刘海只显示歌名（点击改为显示歌词）";
            mpLyricBtn.ToolTip = S.MusicLyricsShown ? "收起右侧歌词" : "显示右侧歌词";

            bool wide = LyricsColumn;
            mpLyrics.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
            mpGapCol.Width = new GridLength(wide ? MusicGap : 0);
            mpLyricCol.Width = new GridLength(wide ? MusicLyricW : 0);
            musicPage.Width = MusicPageW;
            if (page == 1) SetNoteWidth(MusicPageW, expanded);
            UpdateLyricTexts();
            UpdateProgress(m);

            var body = (Grid)musicPage.Tag;
            body.Measure(new Size(MusicPageW - body.Margin.Left - body.Margin.Right, double.PositiveInfinity));
            double h = body.DesiredSize.Height;   // DesiredSize already includes the margin
            if (Math.Abs(h - musicPageH) > 0.5)
            {
                musicPageH = h;
                if (expanded && page == 1) RefreshHeight();
            }
        }

        void UpdateLyricTexts()
        {
            if (musicPage == null || !LyricsColumn) return;
            var m = Music.Current;
            bool have = lyrics != null && lyrics.Count > 0 && m != null && lyricsFor == m.Key;
            string sheet;
            List<string> texts;
            if (have) { sheet = m.Key + "\u0001" + lyrics.Count; texts = lyrics.Select(l => l.Text).ToList(); }
            else
            {
                bool none = lyricsLoaded && m != null && lyricsFor == m.Key;
                sheet = none ? "none" : "wait";
                texts = new List<string> { none ? "纯音乐，请欣赏" : "正在查找歌词…" };
            }
            if (sheet != lyricSheetFor)
            {
                lyricSheetFor = sheet;
                lyricStack.Children.Clear();
                lyricLines.Clear();
                foreach (var t in texts)
                {
                    var tb = new TextBlock
                    {
                        Text = t, FontSize = 18, FontWeight = FontWeights.Bold, LineHeight = 24, TextWrapping = TextWrapping.Wrap,
                        Foreground = new SolidColorBrush(Colors.White), Margin = new Thickness(0, 0, 0, 12),
                        RenderTransformOrigin = new Point(0, 0.5), RenderTransform = new ScaleTransform(1, 1),
                    };
                    lyricLines.Add(tb);
                    lyricStack.Children.Add(tb);
                }
                lyricShown = int.MinValue;
                lyricShift.BeginAnimation(TranslateTransform.YProperty, null);
                lyricShift.Y = 0;
                if (!have) lyricLines[0].Opacity = sheet == "wait" ? 0.5 : 1;
                // Positions are only known after layout.
                Dispatcher.BeginInvoke(new Action(() => ScrollLyrics(false)), DispatcherPriority.Loaded);
                return;
            }
            ScrollLyrics(expanded && page == 1);
        }

        /// <summary>
        /// Glide the sheet so the current line sits near the top: current = white, full size; next = blue;
        /// the rest smaller and faint. Before the first line, line 1 waits in the "next" style.
        /// </summary>
        void ScrollLyrics(bool animate)
        {
            if (lyricLines.Count == 0 || lyricView == null || lyricView.ActualHeight <= 0) return;
            bool sheet = lyricSheetFor != "none" && lyricSheetFor != "wait";
            if (!sheet) { lyricShift.Y = Math.Max(0, (lyricView.ActualHeight - lyricLines[0].ActualHeight) / 2 - 6); return; }
            int cur = Math.Min(lyricIndex, lyricLines.Count - 1);
            int focus = Math.Max(0, cur);
            if (cur == lyricShown && animate) return;
            bool step = animate && Anim.Speed > 0 && lyricShown != int.MinValue;
            lyricShown = cur;

            double y = 0;
            for (int k = 0; k < focus; k++) y += lyricLines[k].ActualHeight + lyricLines[k].Margin.Bottom;
            double target = lyricView.ActualHeight * 0.2 - y;
            if (step) lyricShift.BeginAnimation(TranslateTransform.YProperty, Anim.Spring(target, 0.55, 0.92));
            else { lyricShift.BeginAnimation(TranslateTransform.YProperty, null); lyricShift.Y = target; }

            var dur = TimeSpan.FromSeconds(0.4);
            for (int k = Math.Max(0, focus - 3); k < Math.Min(lyricLines.Count, focus + 6); k++)
                StyleLyric(lyricLines[k], k == cur ? 0 : k == cur + 1 ? 1 : k < cur ? 3 : 2, step, dur);
            if (!step)
                for (int k = 0; k < lyricLines.Count; k++)
                    if (k < focus - 3 || k >= focus + 6) StyleLyric(lyricLines[k], k < cur ? 3 : 2, false, dur);
        }

        /// <summary>0 = current, 1 = next (blue), 2 = upcoming, 3 = already sung.</summary>
        static void StyleLyric(TextBlock tb, int role, bool animate, TimeSpan dur)
        {
            double op = role == 0 ? 1 : role == 1 ? 1 : role == 2 ? 0.62 : 0.45;
            double sc = role == 0 ? 1 : 0.86;
            var col = role == 1 ? MBlue.Color : Colors.White;
            var st = (ScaleTransform)tb.RenderTransform;
            var brush = (SolidColorBrush)tb.Foreground;
            if (animate)
            {
                var ease = Anim.EaseOut;
                tb.BeginAnimation(OpacityProperty, new DoubleAnimation(op, dur) { EasingFunction = ease });
                st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(sc, dur) { EasingFunction = ease });
                st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(sc, dur) { EasingFunction = ease });
                brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(col, dur) { EasingFunction = ease });
            }
            else
            {
                tb.BeginAnimation(OpacityProperty, null); tb.Opacity = op;
                st.BeginAnimation(ScaleTransform.ScaleXProperty, null); st.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                st.ScaleX = st.ScaleY = sc;
                brush.BeginAnimation(SolidColorBrush.ColorProperty, null); brush.Color = col;
            }
        }

        void UpdateProgress(MusicInfo m)
        {
            if (musicPage == null || m == null) return;
            if (Mouse.Captured == mpBarFill.Parent) return;   // the user is dragging the bar
            if (!m.HasTimeline || m.Duration <= TimeSpan.Zero)
            {
                // Position unknown (song was already playing when we started): show its length at least.
                // Leave unknowns blank (never "--"); the length shows as soon as we have it.
                mpTimeL.Text = "";
                mpTimeR.Text = m.Duration > TimeSpan.Zero ? Clock(m.Duration) : "";
                mpBarFill.Width = 0;
                return;
            }
            var now = m.Now;
            mpTimeL.Text = Clock(now);
            mpTimeR.Text = "-" + Clock(m.Duration - now);
            var track = (FrameworkElement)mpBarFill.Parent;
            double w = track.ActualWidth;
            if (w > 0) mpBarFill.Width = w * Anim.Clamp01(now.TotalSeconds / m.Duration.TotalSeconds);
        }

        static string Clock(TimeSpan t)
        {
            if (t < TimeSpan.Zero) t = TimeSpan.Zero;
            return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : ((int)t.TotalMinutes).ToString("00") + ":" + t.Seconds.ToString("00");
        }
    }
}
