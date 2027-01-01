using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using NotchTodo.Core;
using NotchTodo.Motion;

namespace NotchTodo.UI
{
    /// <summary>
    /// One todo line:
    ///   [□]  (⏰) right-aligned text …
    ///              timestamp · reminder
    /// The check, row action and reminder glyphs share the first body line.
    /// Handles swipe-left-to-delete, click-to-edit and hover-to-reveal-full-text.
    /// </summary>
    sealed class TodoRow : Border
    {
        const double CheckCol = 16 + 14;   // separators and metadata start here

        public readonly TodoItem Item;
        public readonly bool IsHistory;
        /// <summary>Being removed (animating out); excluded from height calculations.</summary>
        public bool Leaving;
        /// <summary>Checked and waiting to fly into history.</summary>
        public bool Completing;

        readonly NotchWindow host;
        readonly Updates update;
        public readonly Grid Fg;
        readonly TranslateTransform slide = new TranslateTransform();
        readonly Border delBg;
        readonly Button rowAction;
        readonly Rectangle separator;
        readonly SolidColorBrush flash = new SolidColorBrush(Colors.Transparent);
        public readonly CheckMark Check;
        public readonly TextBlock Text;
        public readonly TextBlock Time;
        readonly AlarmGlyph alarm;
        readonly Grid headline = new Grid { HorizontalAlignment = HorizontalAlignment.Right };
        readonly StackPanel marks = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        readonly System.Windows.Shapes.Path pin;
        readonly double lineH, collapsedTextMax;

        TextBox editor;
        bool pressed, swiping;
        Point downPt;
        double lastX, vx;
        int lastT;
        readonly DispatcherTimer hoverT;
        bool textExpanded;

        public TodoRow(NotchWindow host, TodoItem item, bool history, Updates update = null)
        {
            this.host = host;
            this.update = update;
            Item = item;
            IsHistory = history;
            var S = host.S;
            ClipToBounds = true;
            Background = flash;

            lineH = Math.Round(S.FontSize * 1.38, 1);
            collapsedTextMax = lineH * S.MaxLines + 0.5;

            var root = new Grid();
            separator = new Rectangle
            {
                Height = 1, Fill = host.LineBrush, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(CheckCol, 0, 0, 0), IsHitTestVisible = false, SnapsToDevicePixels = true,
            };
            delBg = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xFF, 0x3B, 0x30)),
                CornerRadius = new CornerRadius(9),
                Opacity = 0,
                Margin = new Thickness(0, 3, 0, 3),
                Child = new TextBlock
                {
                    Text = update == null ? "删除" : "跳过此版", Foreground = Brushes.White, FontFamily = host.UiFont, FontSize = 13,
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 14, 0),
                },
            };

            Fg = new Grid { Background = Brushes.Transparent, RenderTransform = slide, Margin = new Thickness(0, 8, 0, 7) };
            Fg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CheckCol) });
            Fg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Fg.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Fg.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Check = new CheckMark(host.AccentBrush, host.AccentBrush, S.CheckboxRadius)
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, (lineH - 16) / 2, 0, 0),
            };
            Check.Clicked += async () => { if (update != null) await update.Install(); else host.OnCheckClicked(this); };

            Text = new TextBlock
            {
                FontFamily = host.UiFont, FontSize = S.FontSize, Foreground = host.TextBrush,
                TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis,
                TextAlignment = TextAlignment.Right,
                LineHeight = lineH, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                // Rounding 2 × 26.2 down to 52 makes WPF trim a full line early.
                UseLayoutRounding = false, MaxHeight = collapsedTextMax,
            };
            Grid.SetColumn(Text, 1);
            Time = new TextBlock
            {
                FontFamily = host.UiFont, FontSize = Math.Max(9, Math.Round(S.FontSize * 0.64)),
                Foreground = host.SubBrush, TextAlignment = TextAlignment.Right,
                Margin = new Thickness(0, 2, 0, 0),
            };
            if(update==null&&!IsHistory){
                Time.Cursor=Cursors.Hand;Time.ToolTip="点击设置地点提醒";
                Time.MouseLeftButtonDown+=(_,e)=>e.Handled=true;
                Time.MouseLeftButtonUp+=(_,e)=>{e.Handled=true;host.ManagePlace(this);};
            }
            Grid.SetColumn(Time, 1);
            Grid.SetRow(Time, 1);

            alarm = new AlarmGlyph(Math.Round(S.FontSize * 0.95));
            alarm.MouseLeftButtonDown += (s, e) => e.Handled = true;
            alarm.MouseLeftButtonUp += (s, e) => { e.Handled = true; if (!IsHistory) host.OpenReminderEditor(this); };

            Fg.Children.Add(Check);
            pin = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M10,18 C9,17 3,11 3,7 A7,7 0 1 1 17,7 C17,11 11,17 10,18 Z M12.5,7 A2.5,2.5 0 1 1 7.5,7 A2.5,2.5 0 1 1 12.5,7"),
                Width = S.FontSize * .82, Height = S.FontSize * .96, Stretch = Stretch.Uniform,
                StrokeThickness = Math.Max(1.2, S.FontSize * .09), Cursor = Cursors.Hand,
                Margin = new Thickness(0,0,4,0), VerticalAlignment = VerticalAlignment.Center
            };
            pin.MouseLeftButtonDown += (_, e) => e.Handled = true;
            pin.MouseLeftButtonUp += (_, e) => { e.Handled = true; host.ManagePlace(this); };
            marks.Height = lineH;
            marks.Children.Add(alarm);
            marks.Children.Add(pin);
            headline.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headline.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headline.Children.Add(marks);
            headline.Children.Add(Text);
            Grid.SetColumn(headline, 1);
            Fg.Children.Add(headline);
            Fg.Children.Add(Time);
            rowAction = BuildRowAction();
            Fg.Children.Add(rowAction);
            if (update == null) headline.Margin = new Thickness(ActionInset, 0, 0, 0);
            else if (host.ListWidth >= 245)
                Time.Margin = new Thickness(rowAction.Width, 2, 0, 0);
            Time.TextTrimming = TextTrimming.CharacterEllipsis;
            ShowRowAction(false);
            MouseEnter += (_, __) => ShowRowAction(true);
            MouseLeave += (_, __) =>
            {
                ShowRowAction(false);
                if (textExpanded && !pressed) ExpandText(false);
            };
            root.Children.Add(delBg);
            root.Children.Add(Fg);
            root.Children.Add(separator);
            Child = root;

            if (history)
            {
                Check.SetChecked(true, false);
                Text.Opacity = 0.5;
            }
            RefreshContent();

            Fg.PreviewMouseLeftButtonDown += OnDown;
            Fg.MouseMove += OnMove;
            Fg.MouseLeftButtonUp += OnUp;
            // Right-click: add / change a reminder for any todo (not only auto-detected ones).
            Fg.MouseRightButtonUp += (s2, e2) => { e2.Handled = true; if (update == null && !IsHistory && !Leaving && host.EditingRow != this) host.OpenReminderEditor(this); };
            Fg.LostMouseCapture += OnLostCapture;

            hoverT = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
            hoverT.Tick += (s, e) => { hoverT.Stop(); ExpandText(true); };
            Text.MouseEnter += (s, e) => { if (!swiping && editor == null) hoverT.Start(); };
            Text.MouseLeave += (s, e) => hoverT.Stop();
        }

        // Reserve space next to the check even when hidden, so hovering never reflows a note.
        double ActionInset => host.ListWidth < 210 ? 16 : 22;

        Button BuildRowAction()
        {
            bool skip = update != null;
            bool compact = host.ListWidth < 245;
            var icon = new Path
            {
                Width = 13, Height = 14, Stroke = host.TextBrush, StrokeThickness = 1.35,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Data = Geometry.Parse(skip ? "M2,2.5 L11,11.5 M11,2.5 L2,11.5" :
                    "M0.8,3.2 H12.2 M4.3,3.2 V1.2 H8.7 V3.2 M2.1,3.2 L2.8,12 Q2.9,13 4,13 H9 Q10.1,13 10.2,12 L10.9,3.2 M5,5.8 V10.2 M8,5.8 V10.2")
            };
            var label = new TextBlock { Text = "跳过此版", FontFamily = host.UiFont, FontSize = 11,
                Foreground = host.TextBrush, VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center };
            bool wide = skip && !compact && host.S.FontSize <= 18;
            var tile = new Border { CornerRadius = new CornerRadius(5), Background = Brushes.Transparent,
                Child = wide ? (UIElement)label : icon };
            var button = new Button
            {
                Width = wide ? 56 : 24, Height = 20,
                Focusable = false, Cursor = Cursors.Hand, Content = tile,
                Template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) },
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                ToolTip = skip ? "跳过此版本" : "删除备忘 · 4 秒内可撤销",
                Margin = skip ? new Thickness(compact ? 3 : 23, -5, 0, -7)
                              : new Thickness(CheckCol + ActionInset - 28, -2, 0, -2),
                Opacity = 0, IsHitTestVisible = false
            };
            System.Windows.Automation.AutomationProperties.SetName(button, skip ? "跳过此版本" : "删除备忘");
            var danger = new SolidColorBrush(host.TextBrush.Color.R > 155 ?
                Color.FromRgb(255, 109, 104) : Color.FromRgb(181, 36, 39));
            var tint = new SolidColorBrush(Color.FromArgb(32, 255, 65, 61));
            void Highlight(bool hot)
            {
                icon.Stroke = label.Foreground = hot ? danger : host.TextBrush;
                tile.Background = hot ? tint : Brushes.Transparent;
                button.BeginAnimation(OpacityProperty, null);
                button.Opacity = hot ? 1 : .58;
            }
            button.MouseEnter += (_, __) => Highlight(true);
            button.MouseLeave += (_, __) => Highlight(false);
            button.Click += (_, e) =>
            {
                e.Handled = true;
                if (Leaving || Completing || editor != null || swiping || update?.Busy == true || !button.IsHitTestVisible) return;
                ShowRowAction(false);
                if (skip) update.Skip();
                else host.DeleteRow(this);
            };
            if (!skip)
            {
                button.VerticalAlignment = VerticalAlignment.Top;
                button.Margin = new Thickness(button.Margin.Left, (lineH - button.Height) / 2, 0, -2);
            }
            Grid.SetRow(button, skip ? 1 : 0);
            Grid.SetColumnSpan(button, 2);
            return button;
        }

        void ShowRowAction(bool visible)
        {
            bool show = visible && editor == null && !swiping && !Leaving && !Completing && update?.Busy != true;
            rowAction.IsHitTestVisible = show;
            rowAction.Visibility = show ? Visibility.Visible : Visibility.Hidden;
            if (!show) return;
            rowAction.BeginAnimation(OpacityProperty, null);
            rowAction.Opacity = .58;
            if (Anim.Speed > 0)
                rowAction.BeginAnimation(OpacityProperty, Anim.Curve(.58, .12, Anim.EaseOut, from: 0));
        }

        public bool ShowSeparator { set => separator.Visibility = value ? Visibility.Visible : Visibility.Collapsed; }

        /// <summary>Re-renders text (with the ⏰ glyph when there is a reminder) and the timestamp line.</summary>
        public void RefreshContent()
        {
            alarm.Visibility = Item.HasReminder && !IsHistory ? Visibility.Visible : Visibility.Collapsed;
            // WPF trimming can leave the last visible line blank before an explicit newline.
            Text.TextTrimming = NoteInput.HasBreak(Item.Text) ? TextTrimming.None : TextTrimming.CharacterEllipsis;
            Text.Inlines.Clear();
            if (Item.HasReminder && !IsHistory)
            {
                alarm.SetColor(Item.RemindMissed ? host.MissedBrush
                    : Item.NextFire.HasValue ? host.AlarmBrush : host.SubBrush);
            }
            Text.Inlines.Add(new Run(Item.Text));

            var stamp = (IsHistory ? Item.Done ?? Item.Created : Item.Created).ToString("MM/dd HH:mm");
            if (Item.HasReminder && !IsHistory)
                stamp += (Item.RemindMissed ? "  ·  已错过 " : "  ·  提醒 ") + Item.RemindAt.Value.ToString("MM/dd HH:mm");
            var book=PlaceBook.Current;
            var link=book?.Link(Item.Id);
            var place=book?.Place(link?.pid);
            pin.Visibility=place!=null&&!IsHistory?Visibility.Visible:Visibility.Collapsed;
            Time.Text=stamp;
            if(place!=null&&!IsHistory){
                var caption=(link.fired?"已提醒  ":link.leave?"离开  ":"到达  ")+place.name;
                Time.ToolTip=caption+" · 点击修改地点";
                pin.ToolTip=Time.ToolTip;
                pin.Stroke=link.fired?host.SubBrush:host.AlarmBrush;
                Time.Text=caption+"  ·  "+stamp;
            }else if(!IsHistory&&update==null)Time.ToolTip="点击设置地点提醒";
        }

        public void WiggleAlarm() { if (Item.HasReminder) alarm.Wiggle(); }

        /// <summary>Brief highlight, e.g. when opened from a notification.</summary>
        public void Flash()
        {
            var c = host.TextBrush.Color;
            var hi = Color.FromArgb(0x26, c.R, c.G, c.B);
            var a = new ColorAnimationUsingKeyFrames();
            a.KeyFrames.Add(new EasingColorKeyFrame(hi, KeyTime.FromPercent(0.15)));
            a.KeyFrames.Add(new EasingColorKeyFrame(Colors.Transparent, KeyTime.FromPercent(0.3)));
            a.KeyFrames.Add(new EasingColorKeyFrame(hi, KeyTime.FromPercent(0.45)));
            a.KeyFrames.Add(new EasingColorKeyFrame(Colors.Transparent, KeyTime.FromPercent(1)));
            a.Duration = TimeSpan.FromSeconds(1.6);
            flash.BeginAnimation(SolidColorBrush.ColorProperty, a);
            WiggleAlarm();
        }

        /// <summary>Height the row wants when fully shown (ignores the in/out height animation).</summary>
        public double NaturalHeight
        {
            get
            {
                Fg.Measure(new Size(host.ListWidth, double.PositiveInfinity));
                return Fg.DesiredSize.Height;   // DesiredSize already includes Fg.Margin
            }
        }

        // ---------------------------------------------------------------- height in / out

        public void AnimateIn(double natural)
        {
            BeginAnimation(MaxHeightProperty, Anim.Spring(natural, 0.5, 0.86, from: 0).Then(() =>
            {
                if (Leaving) return;
                BeginAnimation(MaxHeightProperty, null);
                MaxHeight = double.PositiveInfinity;
            }));
        }

        public void AnimateOut(Action done)
        {
            Leaving = true;
            hoverT.Stop();
            BeginAnimation(MaxHeightProperty, Anim.Spring(0, 0.4, 1.0, from: ActualHeight).Then(done));
            delBg.BeginAnimation(OpacityProperty, Anim.Curve(0, 0.2, Anim.EaseOut));
            separator.BeginAnimation(OpacityProperty, Anim.Curve(0, 0.2, Anim.EaseOut));
        }

        public void SwipeAway(Action done)
        {
            Leaving = true;
            slide.BeginAnimation(TranslateTransform.XProperty,
                Anim.Curve(-(ActualWidth + 40), 0.2, Anim.EaseIn).Then(() => AnimateOut(done)));
        }

        public void HideForFlight()
        {
            headline.Opacity = 0;
            Time.Opacity = 0;
            Check.Opacity = 0;
        }

        public void RevealAfterFlight()
        {
            Anim.Set(headline, OpacityProperty, 1);
            Check.Pop();
            Time.BeginAnimation(OpacityProperty, Anim.Curve(1, 0.3, Anim.EaseOut, from: 0));
        }

        // ---------------------------------------------------------------- hover: show full text

        void ExpandText(bool on)
        {
            if (on == textExpanded || Leaving) return;
            if (on)
            {
                double full = FullTextHeight();
                if (full <= collapsedTextMax + 1) return;
                textExpanded = true;
                Text.BeginAnimation(MaxHeightProperty,
                    Anim.Spring(full, 0.42, 0.9, from: Text.ActualHeight).Then(host.RefreshHeight));
            }
            else
            {
                textExpanded = false;
                Text.BeginAnimation(MaxHeightProperty,
                    Anim.Spring(collapsedTextMax, 0.38, 1.0, from: Text.ActualHeight).Then(host.RefreshHeight));
            }
        }

        double FullTextHeight()
        {
            var probe = new TextBlock
            {
                Text = Item.Text, FontFamily = Text.FontFamily, FontSize = Text.FontSize,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = lineH, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            };
            double w = Text.ActualWidth > 0 ? Text.ActualWidth : Math.Max(1,host.ListWidth - CheckCol - headline.Margin.Left - marks.ActualWidth);
            probe.Measure(new Size(w, double.PositiveInfinity));
            return Math.Ceiling(probe.DesiredSize.Height);
        }

        // ---------------------------------------------------------------- swipe to delete / click to edit

        static bool IsWithin(DependencyObject d, DependencyObject ancestor)
        {
            while (d != null)
            {
                if (d == ancestor) return true;
                d = d is Visual || d is System.Windows.Media.Media3D.Visual3D
                    ? VisualTreeHelper.GetParent(d)
                    : LogicalTreeHelper.GetParent(d);
            }
            return false;
        }

        void OnDown(object sender, MouseButtonEventArgs e)
        {
            if (editor != null || Leaving || Completing) return;
            var src = e.OriginalSource as DependencyObject;
            if (IsWithin(src, Check) || IsWithin(src, Time) || IsWithin(src, marks) || IsWithin(src, rowAction)) return;
            pressed = true;
            swiping = false;
            downPt = e.GetPosition(this);
            lastX = downPt.X;
            lastT = Environment.TickCount;
            vx = 0;
            Fg.CaptureMouse();
            e.Handled = true;
        }

        void OnMove(object sender, MouseEventArgs e)
        {
            if (!pressed) return;
            var p = e.GetPosition(this);
            double dx = p.X - downPt.X, dy = p.Y - downPt.Y;
            if (!swiping)
            {
                if (Math.Abs(dx) > 6 && Math.Abs(dx) > Math.Abs(dy) * 1.2)
                {
                    swiping = true;
                    ShowRowAction(false);
                    hoverT.Stop();
                    host.SwipeStarted();
                }
                else return;
            }

            int now = Environment.TickCount;
            if (now > lastT)
            {
                double inst = (p.X - lastX) / (now - lastT);
                vx = vx * 0.5 + inst * 0.5;
                lastX = p.X;
                lastT = now;
            }

            double w = Math.Max(1, ActualWidth);
            double x = dx < 0 ? dx : dx * 0.15;                   // rubber-band to the right
            if (x < -w) x = -w + (x + w) * 0.3;                    // and past the full width
            slide.BeginAnimation(TranslateTransform.XProperty, null);
            slide.X = x;
            delBg.BeginAnimation(OpacityProperty, null);
            delBg.Opacity = Anim.Clamp01(-x / (w * 0.35));
        }

        void OnUp(object sender, MouseButtonEventArgs e)
        {
            if (!pressed) return;
            bool wasSwiping = swiping;
            pressed = false;
            swiping = false;
            Fg.ReleaseMouseCapture();

            if (wasSwiping)
            {
                host.SwipeEnded();
                if (slide.X < -ActualWidth * 0.4 || vx < -0.9) { if (update != null) update.Skip(); else host.DeleteRow(this); }
                else SpringBack();
                return;
            }

            if (IsHistory) return;
            if (e.GetPosition(Fg).X >= CheckCol) { if (update != null) update.Details(); else BeginEdit(); }
        }

        void OnLostCapture(object sender, MouseEventArgs e)
        {
            if (!pressed) return;
            bool wasSwiping = swiping;
            pressed = false;
            swiping = false;
            if (wasSwiping)
            {
                host.SwipeEnded();
                SpringBack();
            }
        }

        void SpringBack()
        {
            ShowRowAction(IsMouseOver);
            slide.BeginAnimation(TranslateTransform.XProperty, Anim.Spring(0, 0.38, 0.72));
            delBg.BeginAnimation(OpacityProperty, Anim.Curve(0, 0.2, Anim.EaseOut));
        }

        // ---------------------------------------------------------------- inline edit

        public bool IsEditorMouseOver => editor != null && editor.IsMouseOver;

        public void BeginEdit()
        {
            if (editor != null || IsHistory || Leaving || Completing) return;
            hoverT.Stop();
            ShowRowAction(false);
            editor = new TextBox
            {
                Text = Item.Text,
                Template = host.PlainTextBoxTemplate,
                FontFamily = Text.FontFamily, FontSize = Text.FontSize,
                Foreground = Text.Foreground, CaretBrush = Text.Foreground, SelectionBrush = Text.Foreground,
                TextAlignment = TextAlignment.Right, TextWrapping = TextWrapping.Wrap,
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0),
                MaxHeight = lineH * 8, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            };
            NoteInput.Configure(editor);
            editor.Margin = headline.Margin;
            Grid.SetColumn(editor, 1);
            editor.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    NoteInput.Enter(editor, Keyboard.Modifiers == ModifierKeys.Shift, () => EndEdit(true));
                }
                else if (e.Key == Key.Escape) { e.Handled = true; EndEdit(false); }
            };
            editor.LostKeyboardFocus += (s, e) => EndEdit(true);

            headline.Visibility = Visibility.Hidden;
            Fg.Children.Add(editor);
            host.OnEditStarted(this);

            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (editor == null) return;
                editor.Focus();
                Keyboard.Focus(editor);
                editor.CaretIndex = editor.Text.Length;
            }));
        }

        public void EndEdit(bool commit)
        {
            if (editor == null) return;
            var ed = editor;
            editor = null;
            if (commit)
            {
                var t = ed.Text.Trim();
                if (t.Length > 0 && t != Item.Text)
                {
                    Item.Text = t;
                    Dispatcher.BeginInvoke(new Action(()=>host.OfferPlace(this)));
                    RefreshContent();
                    host.Store.Save();
                }
            }
            Fg.Children.Remove(ed);
            headline.Visibility = Visibility.Visible;
            host.OnEditEnded(this);
            ShowRowAction(IsMouseOver);
        }
    }
}
