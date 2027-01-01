using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using NotchTodo.Motion;

namespace NotchTodo.UI
{
    /// <summary>
    /// macOS-style card that floats over the list. Two pages:
    ///   Ask    : "需要我帮你设个闹钟吗？"  [不用] [好的]
    ///   Picker : date ‹ › · HH : MM · repeat count · interval   [删除提醒] [取消] [确定]
    /// </summary>
    sealed class ReminderSheet : Border
    {
        public event Action Declined;
        public event Action<DateTime, int, int> Confirmed;
        public event Action Removed;

        readonly FontFamily font;
        readonly Brush ink, sub, line;
        readonly Color inkColor;
        readonly ScaleTransform scale = new ScaleTransform(1, 1);
        readonly StackPanel body = new StackPanel();

        DateTime when;
        int count, interval;
        TextBlock dateText;
        TextBox hourBox, minuteBox;
        TextBlock countText, intervalText;
        StackPanel intervalPart;

        public bool IsOpen { get; private set; }

        readonly Brush accent, onAccent;

        public ReminderSheet(FontFamily font, Color ink, Color accentColor, Color background)
        {
            this.font = font;
            inkColor = ink;
            // If the accent is too close to the card colour (e.g. dark-brown accent on a dark card), fall back to ink.
            if (Math.Abs(Lum(accentColor) - Lum(background)) < 0.25) accentColor = ink;
            accent = new SolidColorBrush(accentColor);
            onAccent = new SolidColorBrush(Lum(accentColor) > 0.55 ? Color.FromRgb(0x1E, 0x1A, 0x12) : Colors.White);
            this.ink = new SolidColorBrush(ink);
            sub = new SolidColorBrush(Color.FromArgb(0x99, ink.R, ink.G, ink.B));
            line = new SolidColorBrush(Color.FromArgb(0x1C, ink.R, ink.G, ink.B));

            CornerRadius = new CornerRadius(14);
            Background = new SolidColorBrush(background);
            BorderBrush = new SolidColorBrush(Color.FromArgb(Lum(background) < 0.5 ? (byte)0x22 : (byte)0x30, 0xFF, 0xFF, 0xFF));
            BorderThickness = new Thickness(0.5);
            Padding = new Thickness(16, 14, 16, 12);
            Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 4, Direction = 270, Opacity = 0.22, RenderingBias = RenderingBias.Performance };
            RenderTransformOrigin = new Point(0.5, 1);
            RenderTransform = scale;
            Visibility = Visibility.Collapsed;
            Opacity = 0;
            Child = body;
        }

        // ------------------------------------------------------------ pages

        readonly System.Windows.Threading.DispatcherTimer placeTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(5)};
        void EndPlace(){
            Close();Declined?.Invoke();
        }
        public void PlaceActions(string caption,Action edit,Action undo){
            body.Children.Clear();
            var strip=new DockPanel();
            var actions=Buttons(("编辑",false,()=>{EndPlace();edit();}),("撤销",false,()=>{EndPlace();undo();}));
            foreach(Border b in actions.Children){ b.Padding=new Thickness(7,5,7,5);b.Margin=new Thickness(4,0,0,0); }
            DockPanel.SetDock(actions,Dock.Right);strip.Children.Add(actions);
            var name=Label(caption,12.5,ink);name.TextTrimming=TextTrimming.CharacterEllipsis;name.MaxHeight=38;strip.Children.Add(name);
            body.Children.Add(strip);Open();
            placeTimer.Tick-=ExpirePlace;placeTimer.Tick+=ExpirePlace;placeTimer.Start();
        }
        void ExpirePlace(object s,EventArgs e){placeTimer.Stop();if(IsOpen)EndPlace();}
        public void PickPlace(string title,string[] names,Action<int> select,Action manual){
            body.Children.Clear();body.Children.Add(Label(title,14,ink,FontWeights.SemiBold));
            var choices=new StackPanel();
            for(int i=0;i<names.Length;i++){
                int index=i;
                var text=Label(names[i],12.5,ink);text.MaxHeight=60;text.TextTrimming=TextTrimming.CharacterEllipsis;
                var option=Field(text,new Thickness(0,6,0,0));
                option.Cursor=Cursors.Hand;
                option.MouseLeftButtonUp+=(_,e)=>{e.Handled=true;EndPlace();select(index);};
                choices.Children.Add(option);
            }
            body.Children.Add(new ScrollViewer{MaxHeight=145,Content=choices,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=new Thickness(0,0,0,9)});
            body.Children.Add(Buttons(("不用",false,EndPlace),("手动选点",true,()=>{EndPlace();manual();})));
            Open();
        }
        public void ShowPlace(string label,bool known,bool leave,Action manage,Action accept)
        {
            body.Children.Clear();
            body.Children.Add(Label(known?"需要设置地点提醒吗？":"要添加这个地点吗？",14.5,ink,FontWeights.SemiBold));
            var title=Label((leave?"离开  ":"到达  ")+label,12.5,sub,margin:new Thickness(0,5,0,8));
            title.TextTrimming=TextTrimming.CharacterEllipsis;
            body.Children.Add(title);
            var link=Label("常用地点  ›",12.5,accent,margin:new Thickness(0,0,0,7));
            link.Cursor=Cursors.Hand;
            link.MouseLeftButtonUp+=(_,e)=>{e.Handled=true;Close();Declined?.Invoke();manage();};
            body.Children.Add(link);
            body.Children.Add(Buttons(("不用",false,()=>{Close();Declined?.Invoke();}),
                (known?"好的":"选地点",true,()=>{Close();Declined?.Invoke();accept();})));
            Open();
        }

        public void ShowAsk(DateTime guess)
        {
            when = guess;
            body.Children.Clear();
            body.Children.Add(Label("需要我帮你设个闹钟吗？", 14.5, ink, FontWeights.SemiBold));
            body.Children.Add(Label("识别到时间：" + Notifier.FormatWhen(guess), 12, sub, margin: new Thickness(0, 4, 0, 14)));
            var row = Buttons(("不用", false, () => { Close(); Declined?.Invoke(); }),
                              ("好的", true, () => SwapTo(() => BuildPicker(false))));
            body.Children.Add(row);
            Open();
        }

        public void ShowPicker(DateTime at, int count, int interval, bool canRemove)
        {
            when = at; this.count = count; this.interval = interval;
            BuildPicker(canRemove);
            Open();
        }

        void BuildPicker(bool canRemove)
        {
            if (count <= 0) count = 3;
            if (interval <= 0) interval = 5;
            body.Children.Clear();
            body.Children.Add(Label("设置提醒", 14.5, ink, FontWeights.SemiBold, margin: new Thickness(0, 0, 0, 10)));

            // Date ‹ 12月20日 周日 ›
            var dateRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            dateRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            dateRow.ColumnDefinitions.Add(new ColumnDefinition());
            dateRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var prev = IconButton("‹", () => { when = when.AddDays(-1); RefreshDate(); });
            var next = IconButton("›", () => { when = when.AddDays(1); RefreshDate(); });
            dateText = Label("", 13.5, ink, FontWeights.Medium);
            dateText.HorizontalAlignment = HorizontalAlignment.Center;
            dateText.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(dateText, 1); Grid.SetColumn(next, 2);
            dateRow.Children.Add(prev); dateRow.Children.Add(dateText); dateRow.Children.Add(next);
            body.Children.Add(Field(dateRow));

            // Time HH : MM
            var timeRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            hourBox = NumberBox(when.Hour, 0, 23, 1, v => when = when.Date.AddHours(v).AddMinutes(when.Minute));
            minuteBox = NumberBox(when.Minute, 0, 59, 5, v => when = when.Date.AddHours(when.Hour).AddMinutes(v));
            timeRow.Children.Add(hourBox);
            timeRow.Children.Add(Label(":", 22, ink, FontWeights.Light, margin: new Thickness(4, -4, 4, 0)));
            timeRow.Children.Add(minuteBox);
            body.Children.Add(Field(timeRow, new Thickness(0, 0, 0, 8)));

            // Repeat: 提醒 − 3 + 次 · 每次间隔 − 5 + 分钟  (the interval part only when it repeats: more than once)
            var rep = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            countText = Label("", 13, ink, FontWeights.Medium);
            intervalText = Label("", 13, ink, FontWeights.Medium);
            rep.Children.Add(Label("提醒", 12.5, sub));
            rep.Children.Add(IconButton("−", () => { count = Math.Max(1, count - 1); RefreshRepeat(); }));
            rep.Children.Add(countText);
            rep.Children.Add(IconButton("+", () => { count = Math.Min(20, count + 1); RefreshRepeat(); }));
            rep.Children.Add(Label("次", 12.5, sub));
            intervalPart = new StackPanel { Orientation = Orientation.Horizontal };
            intervalPart.Children.Add(Label(" · 每次间隔", 12.5, sub));
            intervalPart.Children.Add(IconButton("−", () => { interval = Math.Max(1, interval - (interval > 5 ? 5 : 1)); RefreshRepeat(); }));
            intervalPart.Children.Add(intervalText);
            intervalPart.Children.Add(IconButton("+", () => { interval = Math.Min(240, interval + (interval >= 5 ? 5 : 1)); RefreshRepeat(); }));
            intervalPart.Children.Add(Label("分钟", 12.5, sub));
            rep.Children.Add(intervalPart);
            body.Children.Add(Field(rep, new Thickness(0, 0, 0, 14)));

            var bottom = new Grid();
            if (canRemove)
            {
                var remove = Label("删除提醒", 12.5, new SolidColorBrush(Color.FromRgb(0xE5, 0x3E, 0x3E)));
                remove.Cursor = Cursors.Hand;
                remove.VerticalAlignment = VerticalAlignment.Center;
                remove.MouseLeftButtonUp += (s, e) => { e.Handled = true; Close(); Removed?.Invoke(); };
                bottom.Children.Add(remove);
            }
            var buttons = Buttons(("取消", false, () => { Close(); Declined?.Invoke(); }),
                                  ("确定", true, Confirm));
            buttons.HorizontalAlignment = HorizontalAlignment.Right;
            bottom.Children.Add(buttons);
            body.Children.Add(bottom);

            RefreshDate();
            RefreshRepeat();
        }

        void Confirm()
        {
            CommitBox(hourBox); CommitBox(minuteBox);
            var at = new DateTime(when.Year, when.Month, when.Day, when.Hour, when.Minute, 0);
            if (at <= DateTime.Now) at = at.AddDays(1);
            Close();
            Confirmed?.Invoke(at, count, interval);
        }

        void RefreshDate() => dateText.Text = $"{when.Month}月{when.Day}日  {Notifier.WeekName(when)}"
            + (when.Date == DateTime.Today ? "  ·  今天" : when.Date == DateTime.Today.AddDays(1) ? "  ·  明天" : "");

        void RefreshRepeat()
        {
            countText.Text = count.ToString();
            intervalText.Text = interval.ToString();
            intervalPart.Visibility = count > 1 ? Visibility.Visible : Visibility.Collapsed;
        }

        // ------------------------------------------------------------ open / close

        void Open()
        {
            IsOpen = true;
            Visibility = Visibility.Visible;
            IsHitTestVisible = true;
            BeginAnimation(OpacityProperty, Anim.Curve(1, 0.18, Anim.EaseOut, from: 0));
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, Anim.Spring(1, 0.42, 0.72, from: 0.9));
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, Anim.Spring(1, 0.42, 0.72, from: 0.9));
        }

        public void Close()
        {
            if (!IsOpen) return;
            placeTimer.Stop();IsOpen = false;
            IsHitTestVisible = false;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, Anim.Curve(0.95, 0.16, Anim.EaseIn));
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, Anim.Curve(0.95, 0.16, Anim.EaseIn));
            BeginAnimation(OpacityProperty, Anim.Curve(0, 0.16, Anim.EaseIn).Then(() =>
            {
                if (!IsOpen) Visibility = Visibility.Collapsed;
            }));
        }

        /// <summary>Cross-fade the card content to another page, with a gentle size spring.</summary>
        void SwapTo(Action build)
        {
            body.BeginAnimation(OpacityProperty, Anim.Curve(0, 0.1, Anim.EaseIn).Then(() =>
            {
                build();
                body.BeginAnimation(OpacityProperty, Anim.Curve(1, 0.18, Anim.EaseOut));
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, Anim.Spring(1, 0.4, 0.75, from: 0.96));
                SizeChangedAfterSwap?.Invoke();
            }));
        }

        public event Action SizeChangedAfterSwap;

        // ------------------------------------------------------------ small factories

        TextBlock Label(string text, double size, Brush fg, FontWeight? weight = null, Thickness? margin = null) => new TextBlock
        {
            Text = text, FontFamily = font, FontSize = size, Foreground = fg,
            FontWeight = weight ?? FontWeights.Normal, Margin = margin ?? new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap,
        };

        Border Field(UIElement child, Thickness? margin = null) => new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x0D, inkColor.R, inkColor.G, inkColor.B)),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(6, 5, 6, 5),
            Margin = margin ?? new Thickness(0, 0, 0, 8),
            Child = child,
        };

        Border IconButton(string glyph, Action click)
        {
            var b = new Border
            {
                Width = 24, Height = 24, CornerRadius = new CornerRadius(6), Background = Brushes.Transparent,
                Cursor = Cursors.Hand, Margin = new Thickness(3, 0, 3, 0),
                Child = new TextBlock
                {
                    Text = glyph, FontFamily = font, FontSize = 16, Foreground = ink,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, -2, 0, 0),
                },
            };
            b.MouseEnter += (s, e) => b.Background = line;
            b.MouseLeave += (s, e) => b.Background = Brushes.Transparent;
            b.MouseLeftButtonDown += (s, e) => e.Handled = true;
            b.MouseLeftButtonUp += (s, e) => { e.Handled = true; click(); };
            return b;
        }

        StackPanel Buttons(params (string text, bool primary, Action click)[] items)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            foreach (var (text, primary, click) in items)
            {
                var b = new Border
                {
                    CornerRadius = new CornerRadius(8), Padding = new Thickness(16, 5, 16, 6), Margin = new Thickness(8, 0, 0, 0),
                    Cursor = Cursors.Hand,
                    Background = primary ? accent : new SolidColorBrush(Color.FromArgb(0x14, inkColor.R, inkColor.G, inkColor.B)),
                    Child = new TextBlock
                    {
                        Text = text, FontFamily = font, FontSize = 13, FontWeight = FontWeights.Medium,
                        Foreground = primary ? onAccent : ink,
                    },
                };
                b.MouseEnter += (s, e) => b.Opacity = 0.85;
                b.MouseLeave += (s, e) => b.Opacity = 1;
                b.MouseLeftButtonDown += (s, e) => e.Handled = true;
                b.MouseLeftButtonUp += (s, e) => { e.Handled = true; click(); };
                sp.Children.Add(b);
            }
            return sp;
        }

        TextBox NumberBox(int value, int min, int max, int wheelStep, Action<int> set)
        {
            var tb = new TextBox
            {
                Text = value.ToString("00"), FontFamily = font, FontSize = 24, FontWeight = FontWeights.Medium,
                Foreground = ink, CaretBrush = accent, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Width = 40, TextAlignment = TextAlignment.Center, MaxLength = 2, Cursor = Cursors.IBeam,
                Tag = (min, max, set),
            };
            tb.PreviewTextInput += (s, e) => e.Handled = !char.IsDigit(e.Text, 0);
            tb.GotKeyboardFocus += (s, e) => tb.SelectAll();
            tb.LostKeyboardFocus += (s, e) => CommitBox(tb);
            tb.PreviewMouseWheel += (s, e) => { e.Handled = true; Step(tb, e.Delta > 0 ? wheelStep : -wheelStep); };
            tb.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Up) { e.Handled = true; Step(tb, 1); }
                else if (e.Key == Key.Down) { e.Handled = true; Step(tb, -1); }
                else if (e.Key == Key.Enter) { e.Handled = true; Confirm(); }
            };
            return tb;
        }

        static double Lum(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;

        static void Step(TextBox tb, int delta)
        {
            var (min, max, set) = ((int, int, Action<int>))tb.Tag;
            int.TryParse(tb.Text, out int v);
            int range = max - min + 1;
            v = ((v + delta - min) % range + range) % range + min;
            tb.Text = v.ToString("00");
            set(v);
        }

        static void CommitBox(TextBox tb)
        {
            if (tb == null) return;
            var (min, max, set) = ((int, int, Action<int>))tb.Tag;
            int.TryParse(tb.Text, out int v);
            v = Math.Max(min, Math.Min(max, v));
            tb.Text = v.ToString("00");
            set(v);
        }
    }
}
