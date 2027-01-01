using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using NotchTodo.Core;
using NotchTodo.Interop;
using NotchTodo.Motion;

namespace NotchTodo.UI
{
    public sealed partial class NotchWindow
    {
        ScrollViewer listScroll, histScroll;
        StackPanel listStack, histStack;
        TextBlock emptyHint, histEmpty, placeholder;
        TextBox input;
        Border inputBox;
        SolidColorBrush inputBg, inputBorder;
        MicButton mic;
        HistoryIcon histBtn;
        UndoBar undo;
        ReminderSheet sheet;
        TodoRow pendingSheetRow;
        bool historyMode;
        string draft;
        int swipes;
        double boxTarget = 32;
        internal TodoRow EditingRow { get; private set; }

        double BottomBarH => boxTarget + 14;

        readonly List<TodoItem> pendingDeleted = new List<TodoItem>();
        DispatcherTimer undoTimer, tickerTimer;

        // fringe (collapsed) content
        TextBlock tickerText;
        FrameworkElement tickerLine;
        readonly TranslateTransform tickerShift = new TranslateTransform();
        int tickerIndex;

        // ================================================================ layout

        Grid BuildPanel()
        {
            var p = new Grid
            {
                Width = S.ExpandedWidth,
                HorizontalAlignment = S.Edge == "left" ? HorizontalAlignment.Left
                    : S.Edge == "right" ? HorizontalAlignment.Right : HorizontalAlignment.Center,
                VerticalAlignment = S.Edge == "top" ? VerticalAlignment.Top
                    : S.Edge == "bottom" ? VerticalAlignment.Bottom : VerticalAlignment.Center,
                Background = Brushes.Transparent,
                RenderTransform = panelShift,
                Opacity = 0,
            };
            p.RowDefinitions.Add(new RowDefinition { Height = new GridLength(TopPad) });
            p.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            p.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            p.RowDefinitions.Add(new RowDefinition { Height = new GridLength(BottomPad) });

            // ---- list area (the "safe frame")
            var area = new Grid { Margin = new Thickness(SideMargin, 0, SideMargin, 0) };
            Grid.SetRow(area, 1);
            listStack = new StackPanel { Margin = new Thickness(0, ListPadV, 0, ListPadV) };
            histStack = new StackPanel { Margin = new Thickness(0, ListPadV, 0, ListPadV) };
            activeContent = new StackPanel { Margin = listStack.Margin };
            listStack.Margin = new Thickness(0);
            activeContent.Children.Add(listStack);
            listScroll = MakeScroll(activeContent);
            histScroll = MakeScroll(histStack);
            histScroll.Visibility = Visibility.Collapsed;
            histScroll.Opacity = 0;
            emptyHint = Hint(S.EmptyHint);
            histEmpty = Hint("还没有完成的待办");
            histEmpty.Visibility = Visibility.Collapsed;
            area.Children.Add(listScroll);
            area.Children.Add(histScroll);
            area.Children.Add(emptyHint);
            area.Children.Add(histEmpty);
            p.Children.Add(area);

            // ---- bottom bar: history button + input box (grows with its text) + mic
            var bar = new Grid { Margin = new Thickness(SideMargin, 7, SideMargin, 7) };
            Grid.SetRow(bar, 2);
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            histBtn = new HistoryIcon(TextBrush.Color) { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 10, 5) };
            histBtn.MouseLeftButtonUp += (s, e) => { e.Handled = true; SetHistoryMode(!historyMode, true); };

            var tc = TextBrush.Color;
            inputBg = new SolidColorBrush(Color.FromArgb(0x0F, tc.R, tc.G, tc.B));
            inputBorder = new SolidColorBrush(Color.FromArgb(0x1F, tc.R, tc.G, tc.B));
            inputBox = new Border
            {
                CornerRadius = new CornerRadius(S.InputRadius),
                BorderThickness = new Thickness(1),
                BorderBrush = inputBorder,
                Background = inputBg,
                Height = boxTarget,
                VerticalAlignment = VerticalAlignment.Bottom,
            };
            Grid.SetColumn(inputBox, 1);
            var boxGrid = new Grid();
            input = new TextBox
            {
                Template = PlainTextBoxTemplate,
                Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Foreground = TextBrush, CaretBrush = AccentBrush, SelectionBrush = AccentBrush,
                FontFamily = UiFont, FontSize = S.FontSize * 0.93,
                Padding = new Thickness(9, 0, 30, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            };
            NoteInput.Configure(input);
            placeholder = new TextBlock
            {
                Text = "写点什么，回车记下",
                FontFamily = UiFont, FontSize = S.FontSize * 0.86, Foreground = TextBrush, Opacity = 0.38,
                Margin = new Thickness(11, 0, 30, 0), VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false, TextTrimming = TextTrimming.CharacterEllipsis,
            };
            mic = new MicButton(SubBrush)
            {
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 5, 4),
                Visibility = Native.SupportsVoiceTyping ? Visibility.Visible : Visibility.Collapsed,
            };
            mic.MouseLeftButtonUp += (s, e) => { e.Handled = true; StartVoiceTyping(); };
            boxGrid.Children.Add(input);
            boxGrid.Children.Add(placeholder);
            boxGrid.Children.Add(mic);
            inputBox.Child = boxGrid;
            bar.Children.Add(histBtn);
            bar.Children.Add(inputBox);
            p.Children.Add(bar);

            undo = new UndoBar(UiFont) { Margin = new Thickness(SideMargin, 0, SideMargin, 0), VerticalAlignment = VerticalAlignment.Center, Covers = bar };
            Grid.SetRow(undo, 2);
            undo.UndoClicked += Undo;
            p.Children.Add(undo);

            var sheetBg = AppSettings.ParseColor(S.SheetColor, Color.FromArgb(0xFA, 0x2C, 0x2C, 0x2E));
            // Sheet ink follows the card colour, not the note text (a light card on a dark note, or vice versa).
            var sheetInk = Luma(sheetBg) >= 0.5 ? Color.FromRgb(0x2A, 0x24, 0x1A) : Color.FromRgb(0xF2, 0xF2, 0xF2);
            sheet = new ReminderSheet(UiFont, sheetInk, AccentBrush.Color, sheetBg)
            {
                Margin = new Thickness(SideMargin - 2, 0, SideMargin - 2, 4),
                VerticalAlignment = VerticalAlignment.Bottom,
            };
            Grid.SetRow(sheet, 1);
            Grid.SetRowSpan(sheet, 2);
            sheet.Declined += OnSheetDeclined;
            sheet.Confirmed += OnSheetConfirmed;
            sheet.Removed += OnSheetRemoved;
            sheet.SizeChangedAfterSwap += RefreshHeight;
            p.Children.Add(sheet);

            input.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    if (!historyMode) NoteInput.Enter(input, Keyboard.Modifiers == ModifierKeys.Shift, AddTodo);
                }
            };
            input.TextChanged += (s, e) =>
            {
                placeholder.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
                UpdateInputHeight();
                if (historyMode) { ApplyFilter(); RefreshHeight(); }
            };
            input.SizeChanged += (s, e) => { if (e.WidthChanged) UpdateInputHeight(); };
            input.GotKeyboardFocus += (s, e) => SetInputFocusLook(true);
            input.LostKeyboardFocus += (s, e) => { SetInputFocusLook(false); DeferMaybeCollapse(); };

            undoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            undoTimer.Tick += (s, e) => { FinalizeUndo(); MaybeCollapse(); };
            return p;
        }

        /// <summary>Focused: brighter fill + accent ring. Idle: faint fill + hairline.</summary>
        void SetInputFocusLook(bool focused)
        {
            var tc = TextBrush.Color;
            var ac = AccentBrush.Color;
            var bg = focused ? Color.FromArgb(0x1C, tc.R, tc.G, tc.B) : Color.FromArgb(0x0F, tc.R, tc.G, tc.B);
            var bd = focused ? Color.FromArgb(0xB0, ac.R, ac.G, ac.B) : Color.FromArgb(0x1F, tc.R, tc.G, tc.B);
            var d = TimeSpan.FromSeconds(0.18 * Math.Max(Anim.Speed, 0.01));
            inputBg.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(bg, d) { EasingFunction = Anim.EaseOut });
            inputBorder.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(bd, d) { EasingFunction = Anim.EaseOut });
        }

        /// <summary>The input box grows with wrapped text (up to 5 lines), pushing the list up.</summary>
        void UpdateInputHeight()
        {
            double w = input.ActualWidth - input.Padding.Left - input.Padding.Right - 6;
            if (w <= 10) return;
            var probe = new TextBlock
            {
                Text = input.Text.Length > 0 ? input.Text : " ",
                FontFamily = input.FontFamily, FontSize = input.FontSize, TextWrapping = TextWrapping.Wrap,
            };
            probe.Measure(new Size(w, double.PositiveInfinity));
            double lineH = input.FontSize * 1.33;
            double h = Math.Max(32, Math.Min(probe.DesiredSize.Height, lineH * 5) + 14);
            if (Math.Abs(h - boxTarget) < 0.5) return;
            boxTarget = h;
            inputBox.BeginAnimation(HeightProperty, Anim.Spring(h, 0.34, 0.9));
            RefreshHeight();
        }

        TextBlock Hint(string text) => new TextBlock
        {
            Text = text, FontFamily = UiFont, FontSize = S.FontSize * 0.9,
            Foreground = TextBrush, Opacity = 0.4,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, IsHitTestVisible = false,
        };

        ScrollViewer MakeScroll(StackPanel content)
        {
            var sv = new ScrollViewer
            {
                Content = content,
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                CanContentScroll = false,
                Focusable = false,
                RenderTransformOrigin = new Point(0.5, 0.3),
                RenderTransform = new ScaleTransform(1, 1),
            };
            SmoothScroll.Attach(sv);
            sv.ScrollChanged += (s, e) => UpdateEdgeFade(sv);
            sv.SizeChanged += (s, e) => UpdateEdgeFade(sv);
            return sv;
        }

        /// <summary>Fade content near the top/bottom edge of the list when there is more to scroll.</summary>
        static void UpdateEdgeFade(ScrollViewer sv)
        {
            double h = sv.ActualHeight;
            if (h <= 0) return;
            const double fadePx = 22;
            double top = 1 - Anim.Clamp01(sv.VerticalOffset / fadePx);
            double bot = 1 - Anim.Clamp01((sv.ScrollableHeight - sv.VerticalOffset) / fadePx);
            if (top >= 0.999 && bot >= 0.999) { sv.OpacityMask = null; return; }
            double f = Math.Min(0.3, fadePx / h);
            var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(top * 255), 0, 0, 0), 0));
            b.GradientStops.Add(new GradientStop(Colors.Black, f));
            b.GradientStops.Add(new GradientStop(Colors.Black, 1 - f));
            b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(bot * 255), 0, 0, 0), 1));
            b.Freeze();
            sv.OpacityMask = b;
        }

        // ================================================================ collapsed content (fringe)

        Grid BuildFringe()
        {
            var f = new Grid
            {
                Width = horizontal ? S.CollapsedWidth : S.CollapsedHeight,
                Height = horizontal ? S.CollapsedHeight : S.CollapsedWidth,
                HorizontalAlignment = S.Edge == "left" ? HorizontalAlignment.Left
                    : S.Edge == "right" ? HorizontalAlignment.Right : HorizontalAlignment.Center,
                VerticalAlignment = S.Edge == "top" ? VerticalAlignment.Top
                    : S.Edge == "bottom" ? VerticalAlignment.Bottom : VerticalAlignment.Center,
                ClipToBounds = true, IsHitTestVisible = false,
            };
            var fg = Luma(collapsedColor) > 0.6 ? Color.FromRgb(0x22, 0x22, 0x22) : Color.FromRgb(0xF2, 0xF2, 0xF2);
            var brush = new SolidColorBrush(fg);
            double size = Math.Max(10, Math.Min(14, S.CollapsedHeight * 0.42));
            double padAlong = (S.CollapsedRadius * 0.6 + 6) * 1.5;
            var pad = horizontal ? new Thickness(padAlong, 0, padAlong, 0) : new Thickness(0, padAlong, 0, padAlong);

            double dot = Math.Max(4, size * 0.45);
            fringeDot = new Ellipse
            {
                Width = dot, Height = dot, VerticalAlignment = VerticalAlignment.Center,
                Fill = new SolidColorBrush(DotColor),
                Margin = horizontal ? new Thickness(0, 0, 7, 0) : new Thickness(0, 0, 0, 6),
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            if (S.NotchContent == "breath" && !S.MusicEnabled)
            {
                // A single soft dot that slowly "breathes" while there is something to do.
                double big = Math.Max(6, size * 0.6);
                fringeDot.Width = fringeDot.Height = big;
                fringeDot.Margin = new Thickness(0);
                fringeDot.HorizontalAlignment = HorizontalAlignment.Center;

            }

            fringeAlarm = new AlarmGlyph(size + 1)
            {
                Margin = horizontal ? new Thickness(0, 0, 6, 0) : new Thickness(0, 0, 0, 5),
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            };
            var line = new StackPanel
            {
                // Side edges: one upright character per line, top to bottom (like a book spine, but readable).
                Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Margin = pad,
            };
            tickerText = new TextBlock { Foreground = brush, FontFamily = UiFont, FontSize = size, RenderTransform = marquee };
            if (!horizontal)
            {
                tickerText.TextAlignment = TextAlignment.Center;
                tickerText.LineHeight = Math.Round(size * 1.18);
                tickerText.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            }
            tickerText.FontWeight = FontWeights.Medium;
            // The text sits in a clipped "port"; when it is wider than the port it scrolls (see marquee below).
            // Only the text slides when it changes; the ● / ⏰ / ♪ and level bars beside it stay put.
            textPort = new Canvas { ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, RenderTransform = tickerShift };
            textPort.Children.Add(tickerText);
            portBase = Math.Max(20, S.CollapsedWidth - padAlong * 2);
            line.Children.Add(fringeAlarm);
            line.Children.Add(fringeDot);
            line.Children.Add(textPort);
            AddMusicFringe(line, size);
            tickerLine = line;
            f.Children.Add(line);
            return f;
        }

        static double Luma(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;

        // ================================================================ collapsed content modes
        //
        //   blank   纯色            motto   格言
        //   ticker  滚动待办 ── one todo at a time
        //   clock   时钟     ── 16:42 周六
        //   next    下一个提醒 ── ⏰ 16:00 · 发贵贵洗车的视频  (red "已错过" first)
        //   count   待办计数 ── ● 3 件待办 · 今天完成 2
        //   breath  呼吸灯   ── a dot that breathes while todos are pending; red if a reminder was missed
        //   smart   智能     ── missed reminder › reminder within the hour › rolling todos › clock
        //
        // Text that does not fit scrolls like a macOS marquee, as one cycle:
        //   hold (time to read what is visible) → glide left at an even pace → hold (read the rest)
        //   → fade out → fade back in at the start (or with the next todo) → repeat.
        // Text that fits just sits there; the content is re-checked every few seconds.

        Ellipse fringeDot;
        AlarmGlyph fringeAlarm;
        Canvas textPort;
        double portBase, portMax, textW, textH;
        string shownSource;

        /// <summary>Text along the scroll axis (width on top/bottom, height on the sides).</summary>
        double TextLen => horizontal ? textW : textH;

        /// <summary>
        /// Upright vertical text: one CJK character per line; short runs of digits/letters (up to 2) share a
        /// line so "16:00" reads 16 / 00 and "4点" reads 4 / 点. Spaces and colons are dropped.
        /// </summary>
        static string Verticalize(string s)
        {
            var lines = new List<string>();
            int i = 0;
            while (i < s.Length)
            {
                char c = s[i];
                if (char.IsWhiteSpace(c) || c == ':' || c == '：') { i++; continue; }
                if (c < 128 && char.IsLetterOrDigit(c))
                {
                    int j = i;
                    while (j < s.Length && j - i < 2 && s[j] < 128 && char.IsLetterOrDigit(s[j])) j++;
                    lines.Add(s.Substring(i, j - i));
                    i = j;
                    continue;
                }
                if (char.IsHighSurrogate(c) && i + 1 < s.Length) { lines.Add(s.Substring(i, 2)); i += 2; continue; }
                lines.Add(c.ToString());
                i++;
            }
            return string.Join("\n", lines);
        }
        readonly TranslateTransform marquee = new TranslateTransform();
        bool breathing, marqueeRunning;
        int cycleId;
        Action pendingStep;

        const double ReadCharsPerSec = 6;      // comfortable glance-reading speed for Chinese
        const double MarqueePxPerSec = 32;     // about the pace of macOS's scrolling titles
        const double FadeEdge = 14;

        Color DotColor => AppSettings.ParseColor(S.TickerDotColor, Color.FromRgb(0x34, 0xC7, 0x59));

        void StartTicker()
        {
            if (yielded) return;
            if (tickerTimer == null)
            {
                tickerTimer = new DispatcherTimer();
                tickerTimer.Tick += (s, e) => { tickerTimer.Stop(); var a = pendingStep; pendingStep = null; a?.Invoke(); };
            }
            UpdateTickerText(false);
            if (S.NotchContent == "breath") Schedule(3.5, () => UpdateTickerText(true));
        }

        void StopTicker()
        {
            tickerTimer?.Stop();
            pendingStep = null;
            cycleId++;
            marqueeRunning = false;
            if (textPort != null)
            {
                marquee.ApplyAnimationClock(TranslateTransform.XProperty, null);
                marquee.ApplyAnimationClock(TranslateTransform.YProperty, null);
                marquee.X = marquee.Y = 0;
                textPort.BeginAnimation(OpacityProperty, null);
                textPort.Opacity = 1;
                UpdateMarqueeMask();
            }
            SetBreathing(false);
        }

        void Schedule(double seconds, Action step)
        {
            if (tickerTimer == null) return;
            tickerTimer.Stop();
            pendingStep = step;
            tickerTimer.Interval = TimeSpan.FromSeconds(Math.Max(0.05, seconds));
            tickerTimer.Start();
        }

        /// <summary>
        /// Work out what the collapsed notch should say. advance = move on to the next todo (ticker).
        /// fromFade = called at the dark point of a marquee cycle: swap content without the slide.
        /// </summary>
        void UpdateTickerText(bool advance, bool fromFade = false)
        {
            if (expanded || (tickerText == null && fringeDot == null)) return;
            var now = DateTime.Now;
            var items = Store.Active.ToList();
            var missed = items.FirstOrDefault(i => i.RemindMissed);
            var next = items.Where(i => i.NextFire.HasValue).OrderBy(i => i.NextFire.Value).FirstOrDefault();
            string mode = S.NotchContent;

            // Music first: while something plays the notch shows it (♪ · song or lyric · level bars).
            bool music = S.MusicFirst && MusicPlaying && tickerText != null;
            SetMusicFringe(music);
            if (!music && (mode == "blank" || mode == "breath") && ShouldAnnounce(advance, mode))
                mode = "update";
            if (music) { mode = "music"; SetBreathing(false); }
            else if (mode == "blank" || mode == "breath")
            {
                if (tickerText != null) { tickerText.Text = ""; shownSource = ""; textPort.Width = 0; }
                if (mode == "blank")
                {
                    if (tickerLine != null) tickerLine.Visibility = Visibility.Hidden;
                    if (updates?.Offer != null) Schedule(3.5, () => UpdateTickerText(true));
                    return;
                }
                if (tickerLine != null) tickerLine.Visibility = Visibility.Visible;
            }

            if (mode == "breath")
            {
                fringeDot.Margin = new Thickness(0);
                fringeAlarm.Visibility = Visibility.Collapsed;
                fringeDot.Visibility = items.Count == 0 ? Visibility.Hidden : Visibility.Visible;
                fringeDot.Fill = new SolidColorBrush(missed != null ? Color.FromRgb(0xFF, 0x45, 0x3A) : DotColor);
                SetBreathing(items.Count > 0);
                if (advance) Schedule(3.5, () => UpdateTickerText(true));
                return;
            }

            if (mode == "smart")
            {
                if (missed != null || (next != null && next.NextFire.Value - now <= TimeSpan.FromHours(1))) mode = "next";
                else if (items.Count > 0) mode = "ticker";
                else mode = "clock";
            }

            if (mode != "update" && ShouldAnnounce(advance, mode)) mode = "update";
            if (mode == "update") SetBreathing(false);
            if (mode == "update" && S.NotchContent == "breath") fringeDot.Margin = horizontal ? new Thickness(0,0,7,0) : new Thickness(0,0,0,6);
            if (mode == "update") fringeDot.Fill = AccentBrush;
            else if (fringeDot.Fill == AccentBrush) fringeDot.Fill = new SolidColorBrush(DotColor);
            string text;
            bool showDot = false, showAlarm = false, dim = false, rotate = false;
            Brush alarmBrush = AlarmBrush;
            switch (mode)
            {
                case "update":
                    showDot = true;
                    text = "发现新版本  v" + updates.Offer.version;
                    break;
                case "motto":
                    text = S.Motto ?? "";
                    break;
                case "music":
                    text = MusicLine();
                    // Lyrics roll up line by line; "song — artist" just swaps in place and scrolls sideways.
                    rotate = S.MusicNotchLyrics;
                    if (!rotate) advance = false;
                    break;
                case "ticker":
                    if (items.Count == 0)
                    {
                        tickerLine.Visibility = Visibility.Hidden;
                        tickerText.Text = "";
                        shownSource = "";
                        Schedule(3.5, () => UpdateTickerText(true));
                        return;
                    }
                    showDot = true;
                    if (advance && items.Count > 1) { tickerIndex = (tickerIndex + 1) % items.Count; rotate = true; }
                    tickerIndex = Math.Min(tickerIndex, items.Count - 1);
                    text = items[tickerIndex].Text;
                    break;
                case "clock":
                    text = horizontal ? now.ToString("HH:mm") + "  " + Notifier.WeekName(now) : now.ToString("HH:mm");
                    break;
                case "count":
                    showDot = true;
                    int doneToday = Store.History.Count(i => i.Done.HasValue && i.Done.Value.Date == now.Date);
                    text = !horizontal ? (items.Count == 0 ? "✓" : items.Count.ToString())
                        : items.Count == 0
                        ? (doneToday > 0 ? $"今天完成 {doneToday} 件，全部搞定" : "没有待办，享受当下")
                        : $"{items.Count} 件待办" + (doneToday > 0 ? $" · 今天完成 {doneToday}" : "");
                    break;
                default: // next
                    showAlarm = true;
                    if (missed != null)
                    {
                        alarmBrush = MissedBrush;
                        text = "已错过 · " + missed.Text;
                    }
                    else if (next != null) text = WhenShort(next.NextFire.Value, now) + " · " + next.Text;
                    else { text = "暂无提醒"; dim = true; }
                    break;
            }

            tickerLine.Visibility = Visibility.Visible;
            if (mode == "ticker" || mode == "next") text = NoteInput.SingleLine(text);
            fringeDot.Visibility = showDot ? Visibility.Visible : Visibility.Collapsed;
            fringeAlarm.Visibility = showAlarm ? Visibility.Visible : Visibility.Collapsed;
            fringeAlarm.SetColor(alarmBrush);
            tickerText.Opacity = dim ? 0.5 : 1;

            if (fromFade)
            {
                ApplyText(text);
                textPort.BeginAnimation(OpacityProperty, Anim.Curve(1, 0.4, Anim.EaseOut, from: 0));
                BeginCycle();
                return;
            }
            if (shownSource == text)
            {
                if (!marqueeRunning) BeginCycle();   // static text: just re-check again later
                return;
            }
            if (!(rotate || advance) || string.IsNullOrEmpty(shownSource) || Anim.Speed == 0)
            {
                ApplyText(text);
                BeginCycle();
                return;
            }

            // Content changed while visible: slide the old line up and the new one in from below
            // (side edges cross-fade, since their text already runs vertically).
            int id = ++cycleId;
            marqueeRunning = false;
            if (!horizontal)
            {
                textPort.BeginAnimation(OpacityProperty, Anim.Curve(0, 0.22, Anim.EaseIn).Then(() =>
                {
                    if (id != cycleId) return;
                    ApplyText(text);
                    textPort.BeginAnimation(OpacityProperty, Anim.Curve(1, 0.35, Anim.EaseOut, from: 0));
                    BeginCycle();
                }));
                return;
            }
            double h = S.CollapsedHeight;
            tickerShift.BeginAnimation(TranslateTransform.YProperty, Anim.Curve(-h, 0.26, Anim.EaseIn).Then(() =>
            {
                if (id != cycleId) return;
                ApplyText(text);
                tickerShift.BeginAnimation(TranslateTransform.YProperty, Anim.Spring(0, 0.45, 0.85, from: h));
                BeginCycle();
            }));
        }

        /// <summary>Put text in the port, sized to the text (or the notch, whichever is narrower), scrolled to the start.</summary>
        void ApplyText(string text)
        {
            shownSource = text;
            tickerText.Text = horizontal ? text : Verticalize(text);
            // Room left for text after the ● or ⏰ in front of it.
            double lead = 0;
            if (fringeDot.Visibility == Visibility.Visible)
                lead += horizontal ? fringeDot.Width + fringeDot.Margin.Right : fringeDot.Height + fringeDot.Margin.Bottom;
            if (fringeAlarm.Visibility == Visibility.Visible)
                lead += horizontal ? fringeAlarm.Width + fringeAlarm.Margin.Right : fringeAlarm.Height + fringeAlarm.Margin.Bottom;
            lead += MusicLead;
            portMax = Math.Max(20, portBase - lead);
            tickerText.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            textW = tickerText.DesiredSize.Width;
            textH = tickerText.DesiredSize.Height;
            textPort.Width = horizontal ? Math.Min(textW, portMax) : textW;
            textPort.Height = horizontal ? textH : Math.Min(textH, portMax);
            // Music: the port always takes the full width, so ♪ and the level bars sit at the far ends
            // and don't move as lyric lines get longer or shorter; short lines are centred between them.
            bool fixedPort = musicOnNotch;
            if (horizontal)
            {
                if (fixedPort) textPort.Width = portMax;
                Canvas.SetLeft(tickerText, fixedPort && textW < portMax ? Math.Round((portMax - textW) / 2) : 0);
            }
            else
            {
                if (fixedPort) textPort.Height = portMax;
                Canvas.SetTop(tickerText, fixedPort && textH < portMax ? Math.Round((portMax - textH) / 2) : 0);
            }
            marquee.ApplyAnimationClock(TranslateTransform.XProperty, null);
            marquee.ApplyAnimationClock(TranslateTransform.YProperty, null);
            marquee.X = marquee.Y = 0;
            UpdateMarqueeMask();
        }

        void BeginCycle()
        {
            int id = ++cycleId;
            double overflow = TextLen - portMax;
            if (overflow <= 0.5 || Anim.Speed == 0)
            {
                // Fits (or reduced motion): nothing to scroll; look again in a few seconds.
                marqueeRunning = false;
                Schedule(3.5, () => { if (id == cycleId) UpdateTickerText(true); });
                return;
            }

            marqueeRunning = true;
            int len = Math.Max(1, tickerText.Text.Replace("\n", "").Length);
            double shownChars = len * portMax / TextLen, hiddenChars = len - shownChars;
            double holdStart = Math.Max(1.6, Math.Min(4.0, shownChars / ReadCharsPerSec));
            double glide = Math.Max(1.0, Math.Min(12.0, overflow / MarqueePxPerSec));
            double holdEnd = Math.Max(1.2, Math.Min(2.5, hiddenChars / ReadCharsPerSec));

            Schedule(holdStart, () =>
            {
                if (id != cycleId) return;
                var a = new DoubleAnimation(0, -overflow, TimeSpan.FromSeconds(glide)) { EasingFunction = new BezierEase(0.42, 0, 0.58, 1) };
                var clock = a.CreateClock();
                clock.CurrentTimeInvalidated += (s, e) => UpdateMarqueeMask();
                clock.Completed += (s, e) =>
                {
                    if (id != cycleId) return;
                    Schedule(holdEnd, () =>
                    {
                        if (id != cycleId) return;
                        textPort.BeginAnimation(OpacityProperty, Anim.Curve(0, 0.35, Anim.EaseIn).Then(() =>
                        {
                            if (id != cycleId) return;
                            marqueeRunning = false;
                            UpdateTickerText(true, fromFade: true);   // same text again, or the next todo
                        }));
                    });
                };
                marquee.ApplyAnimationClock(horizontal ? TranslateTransform.XProperty : TranslateTransform.YProperty, clock);
            });
        }

        /// <summary>Soft edges on whichever side still has hidden text, like macOS.</summary>
        void UpdateMarqueeMask()
        {
            if (textPort == null) return;
            double w = horizontal ? textPort.Width : textPort.Height;
            if (double.IsNaN(w) || w <= 0 || TextLen <= portMax + 0.5) { textPort.OpacityMask = null; return; }
            double x = horizontal ? marquee.X : marquee.Y, overflow = TextLen - portMax;
            double left = Anim.Clamp01(-x / FadeEdge), right = Anim.Clamp01((overflow + x) / FadeEdge);
            double f = Math.Min(0.3, FadeEdge / w);
            var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = horizontal ? new Point(1, 0) : new Point(0, 1) };
            b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(255 * (1 - left)), 0, 0, 0), 0));
            b.GradientStops.Add(new GradientStop(Colors.Black, f));
            b.GradientStops.Add(new GradientStop(Colors.Black, 1 - f));
            b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(255 * (1 - right)), 0, 0, 0), 1));
            b.Freeze();
            textPort.OpacityMask = b;
        }

        /// <summary>"25 分钟后" within the hour, "16:00" today, "明天 9:00", else "12/25 9:00".</summary>
        static string WhenShort(DateTime t, DateTime now)
        {
            var left = t - now;
            if (left < TimeSpan.FromMinutes(1)) return "马上";
            if (left < TimeSpan.FromHours(1)) return $"{(int)Math.Ceiling(left.TotalMinutes)} 分钟后";
            if (t.Date == now.Date) return t.ToString("HH:mm");
            if (t.Date == now.Date.AddDays(1)) return "明天 " + t.ToString("H:mm");
            return t.ToString("M/d H:mm");
        }

        void SetBreathing(bool on)
        {
            if (fringeDot == null || on == breathing) return;
            breathing = on;
            if (!on || Anim.Speed == 0) { fringeDot.BeginAnimation(OpacityProperty, null); return; }
            // Low frame-rate on purpose: a slow fade needs no more, and it keeps idle CPU near zero.
            var a = new DoubleAnimation(1, 0.25, TimeSpan.FromSeconds(1.6))
            {
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            };
            Timeline.SetDesiredFrameRate(a, 15);
            fringeDot.BeginAnimation(OpacityProperty, a);
        }

        // ================================================================ list building & height

        void RebuildActive()
        {
            listStack.Children.Clear();
            foreach (var it in Store.Active) listStack.Children.Add(new TodoRow(this, it, false));
            UpdateEmpty();
        }

        void RebuildHistory()
        {
            histStack.Children.Clear();
            foreach (var it in Store.History) histStack.Children.Add(new TodoRow(this, it, true));
            ApplyFilter();
        }

        static IEnumerable<TodoRow> Rows(StackPanel s) => s.Children.OfType<TodoRow>();

        void UpdateEmpty()
        {
            bool listEmpty = updateRow == null && !Rows(listStack).Any(r => !r.Leaving);
            bool histEmptyNow = !Rows(histStack).Any(r => !r.Leaving && r.Visibility == Visibility.Visible);
            FadeTo(emptyHint, !historyMode && listEmpty);
            FadeTo(histEmpty, historyMode && histEmptyNow);
            UpdateSeparators(listStack);
            UpdateSeparators(histStack);
        }

        /// <summary>Faint hairline between rows (none above the first visible one).</summary>
        void UpdateSeparators(StackPanel stack)
        {
            bool first = stack != listStack || updateRow == null;
            foreach (var r in Rows(stack))
            {
                if (r.Leaving || r.Visibility != Visibility.Visible) continue;
                r.ShowSeparator = !first;
                first = false;
            }
        }

        static void FadeTo(UIElement el, bool show)
        {
            if (show)
            {
                if (el.Visibility != Visibility.Visible)
                {
                    el.Visibility = Visibility.Visible;
                    el.BeginAnimation(OpacityProperty, Anim.Curve(0.4, 0.3, Anim.EaseOut, from: 0, delay: 0.15));
                }
            }
            else
            {
                el.BeginAnimation(OpacityProperty, null);
                el.Visibility = Visibility.Collapsed;
            }
        }

        double TargetPanelH()
        {
            if (page == 1 && musicPage != null) return Math.Min(Math.Max(musicPageH, S.CollapsedHeight + 40), MaxPanelH);
            double chrome = TopPad + BottomBarH + BottomPad;
            double h;
            if (S.HeightMode == "fixed") h = S.FixedHeight;
            else
            {
                var stack = historyMode ? histStack : listStack;
                double sum = !historyMode && updateRow != null ? updateRow.NaturalHeight : 0;
                foreach (var r in Rows(stack))
                    if (!r.Leaving && r.Visibility == Visibility.Visible) sum += r.NaturalHeight;
                h = chrome + ListPadV * 2 + Math.Max(sum, 44);
            }
            if (sheet != null && sheet.IsOpen)
            {
                sheet.Measure(new Size(S.ExpandedWidth, double.PositiveInfinity));
                h = Math.Max(h, TopPad + sheet.DesiredSize.Height + 8 + BottomPad);
            }
            return Math.Min(Math.Max(h, S.CollapsedHeight + 40), MaxPanelH);
        }

        /// <summary>Re-targets the note height (auto mode) with a spring.</summary>
        internal void RefreshHeight()
        {
            double t = TargetPanelH();
            if (Math.Abs(t - targetH) < 0.5) return;
            targetH = t;
            if (expanded) BeginAnimation(PanelHProperty, Anim.Spring(t, 0.42, 0.9));
            else Anim.Set(this, PanelHProperty, t);
        }

        void InsertSorted(StackPanel stack, TodoRow row, bool animate)
        {
            var rows = Rows(stack).ToList();
            int index = stack.Children.Count;
            for (int i = 0; i < rows.Count; i++)
            {
                var other = rows[i].Item;
                bool before = row.IsHistory
                    ? (row.Item.Done ?? DateTime.MinValue) >= (other.Done ?? DateTime.MinValue)
                    : row.Item.Created >= other.Created;
                if (before) { index = stack.Children.IndexOf(rows[i]); break; }
            }
            stack.Children.Insert(index, row);
            if (animate) row.AnimateIn(row.NaturalHeight);
            UpdateSeparators(stack);
        }

        // ================================================================ add

        void AddTodo()
        {
            var text = input.Text.Trim();
            if (text.Length == 0) return;

            var item = new TodoItem { Id = Guid.NewGuid().ToString("N"), Text = text, Created = DateTime.Now };
            Store.Add(item);
            Store.Save();
            var guess = S.ReminderPrompt ? ReminderParser.Parse(text, DateTime.Now) : null;

            // Where the typed text currently is.
            Point src;
            try { src = input.TranslatePoint(input.GetRectFromCharacterIndex(0).TopLeft, overlay); }
            catch { src = input.TranslatePoint(new Point(8, 6), overlay); }
            input.Text = "";

            listScroll.BeginAnimation(SmoothScroll.OffsetProperty, null);
            listScroll.ScrollToTop();

            var row = new TodoRow(this, item, false);
            row.HideForFlight();
            listStack.Children.Insert(0, row);
            listStack.UpdateLayout();
            double natural = row.ActualHeight;

            // Where it will land (row is at full height right now; we shrink it before the next frame).
            var dst = row.Text.TranslatePoint(new Point(0, 0), overlay);
            Rect first = Rect.Empty;
            try { first = row.Text.ContentStart.GetCharacterRect(LogicalDirection.Forward); } catch { }
            double firstX = first.IsEmpty ? 0 : first.X, firstY = first.IsEmpty ? 0 : first.Y;

            row.AnimateIn(natural);
            UpdateEmpty();
            RefreshHeight();
            if (S.NotchContent == "ticker") tickerIndex = 0;

            // Ghost: an identical TextBlock that flies from the input box to the row.
            var ghost = new TextBlock
            {
                Text = text, FontFamily = row.Text.FontFamily, FontSize = row.Text.FontSize, Foreground = TextBrush,
                TextWrapping = TextWrapping.Wrap, TextTrimming = row.Text.TextTrimming,
                TextAlignment = TextAlignment.Right,
                LineHeight = row.Text.LineHeight, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                Width = row.Text.ActualWidth, MaxHeight = row.Text.MaxHeight,
            };
            double gx = src.X - firstX, gy = src.Y - firstY;
            Canvas.SetLeft(ghost, gx);
            Canvas.SetTop(ghost, gy);
            var move = new TranslateTransform();
            ghost.RenderTransform = move;
            overlay.Children.Add(ghost);

            move.BeginAnimation(TranslateTransform.XProperty, Anim.Spring(dst.X - gx, 0.55, 0.84));
            move.BeginAnimation(TranslateTransform.YProperty, Anim.Spring(dst.Y - gy, 0.55, 0.8).Then(() =>
            {
                overlay.Children.Remove(ghost);
                row.RevealAfterFlight();
                if (guess != null && expanded && !row.Leaving) After(0.25, () => { followPlace=row;AskReminder(row, guess); });
                else After(0.25,()=>OfferPlace(row));
            }));
        }

        // ================================================================ reminders

        TodoRow followPlace;
        void ContinuePlace(){
            var r=followPlace;followPlace=null;
            if(r!=null)After(0.20,()=>OfferPlace(r));
        }
        internal void ManagePlace(TodoRow row,string hint=""){
            if(!row.Leaving&&!row.IsHistory)PlacesWindow.Open(S.UiTheme=="dark",row.Item,hint);
        }
        internal void OfferPlace(TodoRow row){
            var book=PlaceBook.Current;
            if(book==null)return;
            string text=row.Item.Text,id=row.Item.Id;
            bool Live()=>expanded&&!row.Leaving&&!row.IsHistory&&!sheet.IsOpen&&book==PlaceBook.Current&&book.data.prompt&&
                row.Item.Done==null&&Store.Find(id)?.Text==text&&book.Link(id)==null&&EditingRow==null;
            if(!Live())return;
            var hits=PlaceScan.Find(text,book.List);
            if(hits.Count==0)return;
            void Edit(PlaceHit hit){
                if(!row.Leaving&&row.Item.Done==null)PlacesWindow.Open(S.UiTheme=="dark",row.Item,hit.hint,hit.mapped);
            }
            void Apply(PlaceHit hit,bool automatic){
                if(!Live())return;
                try{
                    var point=hit.found==null?hit.mapped?.Create():book.Place(hit.found.id);
                    if(point==null){Edit(hit);return;}
                    if(hit.found==null)book.Put(point);
                    book.Bind(id,point,hit.leave,0);
                    string ticket=book.Link(id)?.ticket;
                    if(!automatic){if(!book.data.enabled)ManagePlace(row);return;}
                    sheet.PlaceActions((book.data.enabled?"":"本机未开启 · ")+(hit.leave?"离开 · ":"到达 · ")+point.name,
                        ()=>ManagePlace(row),()=>{try{book.UndoLink(id,ticket);}catch{ManagePlace(row);}});
                    RefreshHeight();
                }catch{Edit(hit);}
            }
            void Choose(PlaceHit h,bool allowAuto,string info=""){
                if(!Live())return;
                bool known=h.found!=null||h.mapped!=null;
                if(known&&h.exact&&allowAuto&&!book.data.askAlways){
                    Apply(h,true);return;
                }
                sheet.ShowPlace(h.hint+(h.mapped==null?"":"\n"+h.mapped.address)+info,known,h.leave,
                    ()=>Edit(h),()=>{if(known)Apply(h,false);else Edit(h);});
                RefreshHeight();
            }
            if(hits.Count==1){Choose(hits[0],true);return;}
            sheet.PickPlace("选择本条备忘的提醒地点",hits.Select(x=>(x.leave?"离开 · ":"到达 · ")+x.hint).ToArray(),
                i=>Choose(hits[i],false),()=>ManagePlace(row));
            RefreshHeight();
        }
        void AskReminder(TodoRow row, ReminderGuess guess)
        {
            if (!expanded || row.Leaving || sheet.IsOpen) return;
            pendingSheetRow = row;
            sheet.ShowAsk(guess.When);
            RefreshHeight();
        }

        internal void OpenReminderEditor(TodoRow row)
        {
            if (sheet.IsOpen || row.Leaving) return;
            followPlace=null;
            pendingSheetRow = row;
            var it = row.Item;
            var at = it.RemindAt ?? DateTime.Now.AddHours(1);
            sheet.ShowPicker(at, it.HasReminder ? it.RemindCount : S.ReminderCount,
                it.HasReminder ? it.RemindInterval : S.ReminderIntervalMin, it.HasReminder);
            RefreshHeight();
        }

        void OnSheetDeclined()
        {
            ContinuePlace();
            pendingSheetRow = null;
            After(0.18, RefreshHeight);
            DeferMaybeCollapse();
        }

        void OnSheetConfirmed(DateTime at, int count, int interval)
        {
            ContinuePlace();
            var row = pendingSheetRow;
            pendingSheetRow = null;
            if (row != null && !row.Leaving)
            {
                row.Item.SetReminder(at, count, interval);
                Store.Save();
                row.RefreshContent();
                row.WiggleAlarm();
                RemindersChanged?.Invoke();
            }
            After(0.18, RefreshHeight);
            DeferMaybeCollapse();
        }

        void OnSheetRemoved()
        {
            var row = pendingSheetRow;
            pendingSheetRow = null;
            if (row != null)
            {
                row.Item.ClearReminder();
                Store.Save();
                row.RefreshContent();
                RemindersChanged?.Invoke();
            }
            After(0.18, RefreshHeight);
            DeferMaybeCollapse();
        }

        /// <summary>Reminder state changed outside the UI (fired, snoozed) — repaint the ⏰ glyphs.</summary>
        internal void RefreshReminderVisuals()
        {
            foreach (var r in Rows(listStack)) r.RefreshContent();
            UpdateTickerText(false);
        }

        /// <summary>Open the note and highlight a todo (clicked from a notification).</summary>
        internal void RevealItem(string id)
        {
            Reveal();
            var row = Rows(listStack).FirstOrDefault(r => r.Item.Id == id);
            if (row == null) return;
            After(0.45, () =>
            {
                try { row.BringIntoView(); } catch { }
                row.Flash();
            });
        }

        /// <summary>"完成" pressed on a notification.</summary>
        internal void CompleteFromOutside(TodoItem item)
        {
            var row = Rows(listStack).FirstOrDefault(r => r.Item == item);
            if (row != null && expanded) { OnCheckClicked(row); return; }
            item.Done = DateTime.Now;
            Store.Save();
            if (row != null) { row.Leaving = true; listStack.Children.Remove(row); }
            UpdateEmpty();
            RefreshHeight();
        }

        // ================================================================ check / history

        internal void OnCheckClicked(TodoRow row)
        {
            if (row.Leaving || row.Completing) return;
            if (!row.IsHistory)
            {
                row.Completing = true;
                row.Check.SetChecked(true, true);
                row.Item.Done = DateTime.Now;
                Store.Save();
                if (row.Item.HasReminder) RemindersChanged?.Invoke();
                After(0.5, () => FlyToHistory(row));
            }
            else
            {
                row.Completing = true;
                row.Check.SetChecked(false, true);
                row.Item.Done = null;
                row.Item.SkipPastReminders(DateTime.Now);
                Store.Save();
                InsertSorted(listStack, new TodoRow(this, row.Item, false), false);
                if (row.Item.HasReminder) RemindersChanged?.Invoke();
                After(0.35, () => row.AnimateOut(() =>
                {
                    histStack.Children.Remove(row);
                    UpdateEmpty();
                }));
                After(0.36, () => { UpdateEmpty(); RefreshHeight(); });
            }
        }

        void After(double seconds, Action a)
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds * Math.Max(Anim.Speed, 0.01)) };
            t.Tick += (s, e) => { t.Stop(); a(); };
            t.Start();
        }

        void FlyToHistory(TodoRow row)
        {
            if (!row.IsLoaded || !expanded || historyMode)
            {
                row.Leaving = true;
                listStack.Children.Remove(row);
                UpdateEmpty();
                RefreshHeight();
                return;
            }

            var fg = row.Fg;
            double w = fg.ActualWidth, h = fg.ActualHeight;
            var src = fg.TranslatePoint(new Point(0, 0), overlay);
            var img = new Image { Source = Snapshot(fg), Width = w, Height = h, RenderTransformOrigin = new Point(0.5, 0.5) };
            var st = new ScaleTransform();
            var tt = new TranslateTransform();
            img.RenderTransform = new TransformGroup { Children = { st, tt } };
            Canvas.SetLeft(img, src.X);
            Canvas.SetTop(img, src.Y);
            overlay.Children.Add(img);

            fg.Opacity = 0;
            row.AnimateOut(() => { listStack.Children.Remove(row); UpdateEmpty(); });
            UpdateEmpty();
            RefreshHeight();

            // Land on the history button's centre in the note's *final* layout.
            var origin = PanelOrigin(targetH);
            var target = new Point(origin.X + SideMargin + 11, origin.Y + targetH - BottomPad - 7 - 5 - 11);
            double dx = target.X - (src.X + w / 2), dy = target.Y - (src.Y + h / 2);
            const double dur = 0.6;

            // X and Y use different curves so the path arcs instead of moving in a straight line.
            tt.BeginAnimation(TranslateTransform.XProperty, Anim.Curve(dx, dur, new BezierEase(0.55, 0, 0.85, 0.55)));
            tt.BeginAnimation(TranslateTransform.YProperty, Anim.Curve(dy, dur, new BezierEase(0.15, 0.55, 0.45, 1)));
            st.BeginAnimation(ScaleTransform.ScaleXProperty, Anim.Curve(0.06, dur, new BezierEase(0.5, 0, 0.75, 0.4)));
            st.BeginAnimation(ScaleTransform.ScaleYProperty, Anim.Curve(0.06, dur, new BezierEase(0.5, 0, 0.75, 0.4)));
            img.BeginAnimation(OpacityProperty, Anim.Curve(0, 0.2, Anim.EaseIn, delay: dur - 0.2)
                .Then(() => overlay.Children.Remove(img)));
            histBtn.Spin(dur - 0.22);
        }

        static BitmapSource Snapshot(FrameworkElement el)
        {
            var dpi = VisualTreeHelper.GetDpi(el);
            double w = Math.Max(1, el.ActualWidth), h = Math.Max(1, el.ActualHeight);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
                dc.DrawRectangle(new VisualBrush(el), null, new Rect(0, 0, w, h));
            var rtb = new RenderTargetBitmap(
                (int)Math.Ceiling(w * dpi.DpiScaleX), (int)Math.Ceiling(h * dpi.DpiScaleY),
                dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }

        void SetHistoryMode(bool on, bool animate)
        {
            if (on == historyMode) return;
            historyMode = on;
            input.AcceptsReturn = !on;
            EditingRow?.EndEdit(true);
            if (sheet.IsOpen) { sheet.Close(); pendingSheetRow = null;followPlace=null; }

            if (on) { draft = input.Text; input.Text = ""; RebuildHistory(); }
            else { input.Text = draft ?? ""; draft = null; input.CaretIndex = input.Text.Length; }

            placeholder.Text = on ? "搜索已完成的待办（Ctrl+F）" : "写点什么，回车记下";
            mic.Visibility = !on && Native.SupportsVoiceTyping ? Visibility.Visible : Visibility.Collapsed;
            histBtn.SetActive(on);
            SwapViews(on ? histScroll : listScroll, on ? listScroll : histScroll, on, animate);
            UpdateEmpty();
            RefreshHeight();
        }

        /// <summary>macOS-style zoom cross-fade between the todo list and the history list.</summary>
        void SwapViews(ScrollViewer show, ScrollViewer hide, bool forward, bool animate)
        {
            var ss = (ScaleTransform)show.RenderTransform;
            var hs = (ScaleTransform)hide.RenderTransform;
            show.Visibility = Visibility.Visible;
            show.IsHitTestVisible = true;
            hide.IsHitTestVisible = false;
            if (!animate)
            {
                hide.Visibility = Visibility.Collapsed;
                Anim.Set(hide, OpacityProperty, 0);
                Anim.Set(show, OpacityProperty, 1);
                foreach (var s in new[] { ss, hs })
                {
                    Anim.Set(s, ScaleTransform.ScaleXProperty, 1);
                    Anim.Set(s, ScaleTransform.ScaleYProperty, 1);
                }
                return;
            }
            double outScale = forward ? 0.94 : 1.05, inScale = forward ? 1.05 : 0.94;
            hide.BeginAnimation(OpacityProperty, Anim.Curve(0, 0.16, Anim.EaseOut).Then(() =>
            {
                if (!hide.IsHitTestVisible) hide.Visibility = Visibility.Collapsed;
            }));
            hs.BeginAnimation(ScaleTransform.ScaleXProperty, Anim.Curve(outScale, 0.24, Anim.EaseOut));
            hs.BeginAnimation(ScaleTransform.ScaleYProperty, Anim.Curve(outScale, 0.24, Anim.EaseOut));
            show.BeginAnimation(OpacityProperty, Anim.Curve(1, 0.24, Anim.EaseOut, from: 0, delay: 0.05));
            ss.BeginAnimation(ScaleTransform.ScaleXProperty, Anim.Spring(1, 0.42, 0.9, from: inScale));
            ss.BeginAnimation(ScaleTransform.ScaleYProperty, Anim.Spring(1, 0.42, 0.9, from: inScale));
        }

        void ApplyFilter()
        {
            var q = historyMode ? input.Text.Trim() : "";
            foreach (var r in Rows(histStack))
                r.Visibility = q.Length == 0 || r.Item.Text.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                    ? Visibility.Visible : Visibility.Collapsed;
            histEmpty.Text = q.Length > 0 ? "没有找到相关待办" : "还没有完成的待办";
            UpdateEmpty();
        }

        // ================================================================ delete / undo

        internal void SwipeStarted() => swipes++;

        internal void SwipeEnded()
        {
            swipes = Math.Max(0, swipes - 1);
            DeferMaybeCollapse();
        }

        internal void DeleteRow(TodoRow row)
        {
            var stack = row.IsHistory ? histStack : listStack;
            row.SwipeAway(() => { stack.Children.Remove(row); UpdateEmpty(); });
            Store.Remove(row.Item);
            Store.Save();
            if (row.Item.HasReminder) RemindersChanged?.Invoke();
            pendingDeleted.Add(row.Item);
            undo.Show(pendingDeleted.Count, 4);
            undoTimer.Stop();
            undoTimer.Start();
            UpdateEmpty();
            After(0.2, RefreshHeight);
        }

        void Undo()
        {
            undoTimer.Stop();
            bool reminders = false;
            foreach (var it in pendingDeleted)
            {
                it.SkipPastReminders(DateTime.Now);
                Store.Add(it);
                reminders |= it.HasReminder;
                bool hist = it.Done != null;
                if (hist && historyMode) InsertSorted(histStack, new TodoRow(this, it, true), true);
                else if (!hist) InsertSorted(listStack, new TodoRow(this, it, false), !historyMode);
            }
            Store.Save();
            if (reminders) RemindersChanged?.Invoke();
            pendingDeleted.Clear();
            undo.Hide();
            if (historyMode) ApplyFilter();
            UpdateEmpty();
            RefreshHeight();
            DeferMaybeCollapse();
        }

        void FinalizeUndo()
        {
            undoTimer?.Stop();
            pendingDeleted.Clear();
            undo?.Hide();
        }

        // ================================================================ edit / voice

        internal void OnEditStarted(TodoRow row) => EditingRow = row;

        internal void OnEditEnded(TodoRow row)
        {
            if (EditingRow == row) EditingRow = null;
            RefreshHeight();
            DeferMaybeCollapse();
        }

        /// <summary>Windows 10/11 built-in voice typing types straight into the focused box.</summary>
        void StartVoiceTyping()
        {
            Activate();
            input.Focus();
            After(0.12, Native.PressWinH);
        }
    }

    /// <summary>Animated mouse-wheel scrolling for ScrollViewer.</summary>
    static class SmoothScroll
    {
        public static readonly DependencyProperty OffsetProperty = DependencyProperty.RegisterAttached(
            "Offset", typeof(double), typeof(SmoothScroll),
            new PropertyMetadata(0.0, (d, e) => ((ScrollViewer)d).ScrollToVerticalOffset((double)e.NewValue)));

        public static void Attach(ScrollViewer sv)
        {
            double target = 0;
            bool running = false;
            sv.PreviewMouseWheel += (s, e) =>
            {
                e.Handled = true;
                if (sv.ScrollableHeight <= 0) return;
                double from = sv.VerticalOffset;
                double baseOff = running ? target : from;
                target = Math.Max(0, Math.Min(sv.ScrollableHeight, baseOff - e.Delta * 0.55));
                running = true;
                var a = Anim.Curve(target, 0.32, Anim.EaseOut, from: from).Then(() => running = false);
                sv.BeginAnimation(OffsetProperty, a);
            };
        }
    }
}
