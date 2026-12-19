using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NotchTodo.UI
{
    sealed class AboutWindow : Window
    {
        public AboutWindow(bool dark)
        {
            Title = "关于 NotchTodo";
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush(dark ? Color.FromRgb(0x1E, 0x1E, 0x1E) : Colors.White);
            SourceInitialized += (s, e) => WindowChrome2.SetDarkTitleBar(this, dark);
            Icon = IconArt.AppIconImage();
            var font = Core.AppSettings.MakeFont();
            FontFamily = font;
            var ink = new SolidColorBrush(dark ? Color.FromRgb(0xF2, 0xF2, 0xF7) : Color.FromRgb(0x22, 0x22, 0x22));
            var gray = new SolidColorBrush(dark ? Color.FromRgb(0x98, 0x98, 0x9D) : Color.FromRgb(0x88, 0x88, 0x88));
            var v = Assembly.GetExecutingAssembly().GetName().Version;

            var sp = new StackPanel { Margin = new Thickness(40, 30, 40, 24), Width = 300 };
            sp.Children.Add(new Image { Source = IconArt.AppIconImage(), Width = 76, Height = 76, Margin = new Thickness(0, 0, 0, 16) });
            sp.Children.Add(Line("NotchTodo · 刘海便签", 20, ink, FontWeights.SemiBold));
            sp.Children.Add(Line($"版本 {v.Major}.{v.Minor}.{v.Build}", 12, gray, margin: new Thickness(0, 4, 0, 18)));
            sp.Children.Add(Line("把待办藏进屏幕顶端的那道刘海里。\n需要时轻轻一碰，它就落下来；\n用完了，它又安静地退回去。",
                13, ink, lineHeight: 22, margin: new Thickness(0, 0, 0, 18)));
            sp.Children.Add(Line("作者　JiajunBaobao（嘉骏宝宝）", 13, ink));
            sp.Children.Add(Line("开源协议　MIT", 12, gray, margin: new Thickness(0, 4, 0, 0)));
            sp.Children.Add(Line("本软件使用了 MiSans 字体，字体版权归小米所有", 11, gray, margin: new Thickness(0, 4, 0, 0)));
            sp.Children.Add(Line("© 2026 JiajunBaobao", 11, gray, margin: new Thickness(0, 16, 0, 12)));

            var ok = new Border
            {
                Width = 88, Height = 28, CornerRadius = new CornerRadius(7), Cursor = Cursors.Hand,
                Background = new SolidColorBrush(dark ? Color.FromRgb(0x0A, 0x84, 0xFF) : Color.FromRgb(0x00, 0x7A, 0xFF)),
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = new TextBlock { Text = "好的", Foreground = Brushes.White, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            ok.MouseEnter += (s, e) => ok.Opacity = 0.88;
            ok.MouseLeave += (s, e) => ok.Opacity = 1;
            ok.MouseLeftButtonUp += (s, e) => Close();
            sp.Children.Add(ok);
            Content = sp;
            KeyDown += (s, e) => { if (e.Key == Key.Escape || e.Key == Key.Enter) Close(); };
        }

        static TextBlock Line(string text, double size, Brush fg, FontWeight? weight = null,
            double lineHeight = double.NaN, Thickness? margin = null) => new TextBlock
        {
            Text = text, FontSize = size, Foreground = fg, FontWeight = weight ?? FontWeights.Normal,
            TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
            LineHeight = lineHeight, Margin = margin ?? new Thickness(0),
        };
    }
}
