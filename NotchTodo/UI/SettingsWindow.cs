using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using NotchTodo.Core;
using NotchTodo.Motion;
using WF = System.Windows.Forms;

namespace NotchTodo.UI
{
    /// <summary>
    /// macOS-style preferences: sidebar of sections, grouped "inset" cards of rows, light or dark.
    /// Every change is applied live (debounced) through the callback, which saves, rebuilds the note and
    /// shows the state the change affects — open note, notch, reminder card or banner — while you tune.
    /// Built in code with plain WPF so it runs on Windows 7 without extra runtimes.
    /// </summary>
    sealed class SettingsWindow : Window
    {
        readonly AppSettings S;
        readonly Action<string> apply;
        readonly Updates updates;
        readonly DispatcherTimer debounce;
        readonly FontFamily font = AppSettings.MakeFont();

        // palette (rebuilt when switching light / dark)
        bool dark;
        Brush Ink, Sub, Hair, CardBg, CardBorder, PageBg, SideBg, NavHover, NavSelected, SegBg, SegOn, BtnBg, BtnHover, BtnBorder, FieldBg, Track;
        Color Accent;

        StackPanel nav;
        ScrollViewer pageScroll;
        readonly List<(string title, string glyph, Func<UIElement> build)> pages = new List<(string, string, Func<UIElement>)>();
        int current;

        /// <summary>What the rows being built right now preview: "expanded" | "collapsed" | "sheet" | "banner" | null.</summary>
        string ctx;
        string pendingPreview;

        public SettingsWindow(AppSettings settings, Action<string> onApply, Updates updateService = null)
        {
            S = settings;
            apply = onApply;
            updates = updateService;
            Title = "NotchTodo 设置";
            Width = 780; Height = 620; MinWidth = 660; MinHeight = 460;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Icon = IconArt.AppIconImage();
            FontFamily = font;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            debounce.Tick += (s, e) => Flush();
            Closed += (s, e) => { if (debounce.IsEnabled) Flush(); };
            SourceInitialized += (s, e) => WindowChrome2.SetDarkTitleBar(this, dark);

            pages.Add(("主题与颜色", "◐", ThemePage));
            pages.Add(("尺寸与圆角", "▢", ShapePage));
            pages.Add(("文字", "Aa", TextPage));
            pages.Add(("刘海与位置", "▬", NotchPage));
            pages.Add(("行为", "⚙", BehaviourPage));
            pages.Add(("提醒", "⏰", ReminderPage));
            // Claude Code and Codex need Windows 10+; nothing to connect to on Windows 7.
            if (Environment.OSVersion.Version >= new Version(6, 2)) pages.Add(("AI 助手", "✦", AiPage));
            pages.Add(("音乐", "♪", MusicPage));
            BuildUi();
        }

        void Changed(string preview)
        {
            pendingPreview = preview;
            debounce.Stop();
            debounce.Start();
        }

        void Flush()
        {
            debounce.Stop();
            apply(pendingPreview);
        }

        // ================================================================ chrome

        void SetPalette()
        {
            dark = S.UiTheme == "dark";
            if (dark)
            {
                Ink = B(0xFFF2F2F7); Sub = B(0xFF98989D); Hair = B(0x1FFFFFFF);
                CardBg = B(0xFF2C2C2E); CardBorder = B(0x14FFFFFF); PageBg = B(0xFF1E1E1E); SideBg = B(0xFF262628);
                NavHover = B(0x0FFFFFFF); NavSelected = B(0x24FFFFFF);
                SegBg = B(0x1AFFFFFF); SegOn = B(0xFF5A5A5E);
                BtnBg = B(0xFF3A3A3C); BtnHover = B(0xFF48484A); BtnBorder = B(0x1AFFFFFF);
                FieldBg = B(0xFF1C1C1E); Track = B(0x33FFFFFF);
                Accent = Color.FromRgb(0x0A, 0x84, 0xFF);
            }
            else
            {
                Ink = B(0xFF1D1D1F); Sub = B(0xFF86868B); Hair = B(0x1A000000);
                CardBg = B(0xFFFFFFFF); CardBorder = B(0x12000000); PageBg = B(0xFFF5F5F7); SideBg = B(0xFFEBEBED);
                NavHover = B(0x0F000000); NavSelected = B(0x1F000000);
                SegBg = B(0x0F000000); SegOn = B(0xFFFFFFFF);
                BtnBg = B(0xFFFFFFFF); BtnHover = B(0xFFF0F0F2); BtnBorder = B(0x26000000);
                FieldBg = B(0xFFFFFFFF); Track = B(0x1F000000);
                Accent = Color.FromRgb(0x00, 0x7A, 0xFF);
            }
            Background = PageBg;
        }

        void BuildUi()
        {
            SetPalette();
            WindowChrome2.SetDarkTitleBar(this, dark);

            var root = new Grid { Background = PageBg };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(186) });
            root.ColumnDefinitions.Add(new ColumnDefinition());

            var side = new Border { Background = SideBg, BorderBrush = Hair, BorderThickness = new Thickness(0, 0, 1, 0) };
            var dock = new DockPanel();
            var bottom = new StackPanel { Margin = new Thickness(16, 0, 14, 16) };
            DockPanel.SetDock(bottom, Dock.Bottom);
            bottom.Children.Add(new TextBlock { Text = "设置界面外观", FontSize = 11.5, Foreground = Sub, Margin = new Thickness(2, 0, 0, 6) });
            bottom.Children.Add(Segment(new[] { ("light", "浅色"), ("dark", "深色") }, () => S.UiTheme, v =>
            {
                S.UiTheme = v;
                Changed(null);
                Dispatcher.BeginInvoke(new Action(BuildUi), DispatcherPriority.Background);
            }, stretch: true));
            var folder = LinkButton("打开数据文件夹", () => Open(Paths.DataDir));
            folder.Margin = new Thickness(2, 16, 0, 8);
            bottom.Children.Add(folder);
            var reset = LinkButton("恢复全部默认", () =>
            {
                if (MessageBox.Show(this, "把所有设置恢复为默认值？待办数据不受影响。", "恢复默认",
                    MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
                var d = new AppSettings { Monitor = S.Monitor, UiTheme = S.UiTheme };
                CopyAll(d, S);
                Changed(null);
                BuildUi();
            });
            reset.Margin = new Thickness(2, 0, 0, 0);
            bottom.Children.Add(reset);
            dock.Children.Add(bottom);

            nav = new StackPanel { Margin = new Thickness(10, 14, 10, 10) };
            for (int i = 0; i < pages.Count; i++) nav.Children.Add(NavItem(i));
            dock.Children.Add(nav);
            side.Child = dock;
            root.Children.Add(side);

            pageScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
            Grid.SetColumn(pageScroll, 1);
            root.Children.Add(pageScroll);
            Content = root;
            ShowPage(current, false);
        }

        Border NavItem(int index)
        {
            var item = new Border { CornerRadius = new CornerRadius(7), Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 0, 2), Cursor = Cursors.Hand, Background = Brushes.Transparent };
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = pages[index].glyph, Width = 24, FontSize = 13, Foreground = Sub, VerticalAlignment = VerticalAlignment.Center, FontFamily = new FontFamily("Segoe UI Symbol, Microsoft YaHei UI") });
            sp.Children.Add(new TextBlock { Text = pages[index].title, FontSize = 13, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center });
            item.Child = sp;
            item.MouseEnter += (s, e) => { if (current != index) item.Background = NavHover; };
            item.MouseLeave += (s, e) => { if (current != index) item.Background = Brushes.Transparent; };
            item.MouseLeftButtonUp += (s, e) => ShowPage(index, true);
            return item;
        }

        void ShowPage(int index, bool animate)
        {
            current = index;
            for (int i = 0; i < nav.Children.Count; i++)
                ((Border)nav.Children[i]).Background = i == index ? NavSelected : Brushes.Transparent;
            var content = new StackPanel { Margin = new Thickness(28, 22, 28, 28), MaxWidth = 640 };
            content.Children.Add(new TextBlock { Text = pages[index].title, FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Ink, Margin = new Thickness(2, 0, 0, 14) });
            ctx = null;
            content.Children.Add(pages[index].build());
            double offset = pageScroll.VerticalOffset;
            pageScroll.Content = content;
            if (!animate) { pageScroll.ScrollToVerticalOffset(offset); return; }
            pageScroll.ScrollToTop();
            content.Opacity = 0;
            content.RenderTransform = new TranslateTransform(0, 6);
            content.BeginAnimation(OpacityProperty, Anim.Curve(1, 0.18, Anim.EaseOut));
            content.RenderTransform.BeginAnimation(TranslateTransform.YProperty, Anim.Curve(0, 0.24, Anim.EaseOut));
        }

        void Refresh() => ShowPage(current, false);

        internal void GoTo(int page) => ShowPage(Math.Max(0, Math.Min(pages.Count - 1, page)), false);

        // ================================================================ pages
        // Colours are listed in the order you meet them: notch → note → text → accent → alarm → reminder card.

        UIElement ThemePage()
        {
            var sp = new StackPanel();
            sp.Children.Add(Caption("主题"));
            var gallery = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            var themes = Theme.All();
            var active = themes.FirstOrDefault(t => t.Id == S.Theme);
            foreach (var t in themes) gallery.Children.Add(ThemeTile(t, t == active, t == active && !t.Matches(S)));
            sp.Children.Add(gallery);

            var actions = new WrapPanel { Margin = new Thickness(2, 0, 0, 18) };
            actions.Children.Add(PushButton("导入主题…", ImportTheme));
            actions.Children.Add(PushButton("导出当前外观…", ExportTheme));
            actions.Children.Add(PushButton("打开主题文件夹", () => { Directory.CreateDirectory(Theme.UserDir); Open(Theme.UserDir); }));
            sp.Children.Add(actions);

            sp.Children.Add(Caption("刘海（收起时）"));
            ctx = "collapsed";
            sp.Children.Add(Card(
                ColorRow("刘海颜色", () => S.CollapsedColor, v => S.CollapsedColor = v),
                SliderRow("刘海不透明度", 10, 100, 1, () => S.CollapsedOpacity * 100, v => S.CollapsedOpacity = v / 100, "{0:0}%")));

            sp.Children.Add(Caption("便签（展开后）"));
            ctx = "expanded";
            sp.Children.Add(Card(
                ColorRow("便签底色", () => S.ExpandedColor, v => S.ExpandedColor = v),
                SliderRow("便签不透明度", 30, 100, 1, () => S.ExpandedOpacity * 100, v => S.ExpandedOpacity = v / 100, "{0:0}%"),
                ColorRow("文字颜色", () => S.TextColor, v => S.TextColor = v),
                ColorRow("强调色", () => S.AccentColor, v => S.AccentColor = v, "勾选框、对勾、光标与输入框焦点"),
                ColorRow("闹钟颜色", () => S.AlarmColor, v => S.AlarmColor = v, "待办前的小闹钟（已错过的始终为红色）"),
                ToggleRow("柔和阴影", () => S.Shadow, v => S.Shadow = v)));

            sp.Children.Add(Caption("提醒卡片"));
            ctx = "sheet";
            sp.Children.Add(Card(
                ColorRow("卡片底色", () => S.SheetColor, v => S.SheetColor = v, "“需要我帮你设个闹钟吗？”那张浮动卡片")));
            sp.Children.Add(Note("在这一页调整时，便签会自动展开或收起到对应状态，方便你边调边看。"));
            return sp;
        }

        UIElement ShapePage()
        {
            var sp = new StackPanel();
            sp.Children.Add(Caption("刘海（收起时）"));
            ctx = "collapsed";
            sp.Children.Add(Card(
                SliderRow("宽度", 60, 600, 2, () => S.CollapsedWidth, v => S.CollapsedWidth = v, "{0:0} px"),
                SliderRow("高度", 6, 60, 1, () => S.CollapsedHeight, v => S.CollapsedHeight = v, "{0:0} px"),
                SliderRow("刘海圆角", 0, 40, 1, () => S.CollapsedRadius, v => S.CollapsedRadius = v, "{0:0} px"),
                SliderRow("顶部反向圆角（耳朵）", 0, 30, 1, () => S.EarRadius, v => S.EarRadius = v, "{0:0} px", "刘海与屏幕边缘相接处的内凹圆角")));
            sp.Children.Add(Caption("便签（展开后）"));
            ctx = "expanded";
            sp.Children.Add(Card(
                SliderRow("宽度", 180, 700, 2, () => S.ExpandedWidth, v => S.ExpandedWidth = v, "{0:0} px"),
                SegmentRow("高度模式", new[] { ("auto", "动态高度"), ("fixed", "固定高度") }, () => S.HeightMode, v => { S.HeightMode = v; Refresh(); }),
                S.HeightMode == "fixed"
                    ? SliderRow("固定高度", 140, 1000, 4, () => S.FixedHeight, v => S.FixedHeight = v, "{0:0} px")
                    : SliderRow("最大高度", 140, 1000, 4, () => S.ExpandedMaxHeight, v => S.ExpandedMaxHeight = v, "{0:0} px", "超过后在便签内滚动"),
                SliderRow("便签圆角", 0, 60, 1, () => S.ExpandedRadius, v => S.ExpandedRadius = v, "{0:0} px"),
                SliderRow("输入框圆角", 0, 20, 1, () => S.InputRadius, v => S.InputRadius = v, "{0:0} px"),
                SliderRow("勾选框圆角", 0, 8, 0.5, () => S.CheckboxRadius, v => S.CheckboxRadius = v, "{0:0.#} px")));
            return sp;
        }

        UIElement TextPage()
        {
            var fonts = Fonts.SystemFontFamilies.Select(FontName).Where(n => n != null)
                .Concat(AppSettings.HasBundledMiSans ? new[] { "MiSans" } : new string[0]).Distinct() // bundled copy, even if not installed
                .OrderBy(n => n, StringComparer.Create(new CultureInfo("zh-CN"), true)).ToList();
            if (!fonts.Contains(S.FontFamily)) fonts.Insert(0, S.FontFamily);
            ctx = "expanded";
            var sp = new StackPanel();
            sp.Children.Add(Card(
                PickerRow("字体", fonts.Select(f => (f, f)).ToArray(), () => S.FontFamily, v => S.FontFamily = v, fontPreview: true),
                SliderRow("字号", 10, 24, 0.5, () => S.FontSize, v => S.FontSize = v, "{0:0.#}"),
                SegmentRow("每条最多显示", new[] { ("2", "2 行"), ("3", "3 行"), ("4", "4 行") }, () => S.MaxLines.ToString(), v => S.MaxLines = int.Parse(v)),
                TextRow("空列表提示", () => S.EmptyHint, v => S.EmptyHint = v)));
            return sp;
        }

        UIElement NotchPage()
        {
            var screens = WF.Screen.AllScreens;
            var monitors = new List<(string, string)> { ("", "主显示器") };
            for (int i = 0; i < screens.Length; i++)
                monitors.Add((screens[i].DeviceName, $"显示器 {i + 1}{(screens[i].Primary ? "（主）" : "")}  {screens[i].Bounds.Width}×{screens[i].Bounds.Height}"));

            ctx = "collapsed";
            var sp = new StackPanel();
            sp.Children.Add(Caption("位置"));
            sp.Children.Add(Card(
                SegmentRow("停靠边", new[] { ("top", "上"), ("bottom", "下"), ("left", "左"), ("right", "右") }, () => S.Edge, v => { S.Edge = v; Refresh(); }),
                PickerRow("显示器", monitors.ToArray(), () => S.Monitor, v => S.Monitor = v),
                SliderRow("沿边位置", 0, 100, 1, () => S.PositionRatio * 100, v => S.PositionRatio = v / 100, "{0:0}%", "也可以长按刘海直接拖动")));
            sp.Children.Add(Caption("收起时显示"));
            sp.Children.Add(Card(
                PickerRow("内容", NotchModes.Select(m => (m.id, m.name)).ToArray(), () => S.NotchContent, v => { S.NotchContent = v; Refresh(); }),
                Note2(NotchModes.First(m => m.id == S.NotchContent).desc),
                S.NotchContent == "motto" ? TextRow("格言", () => S.Motto, v => S.Motto = v)
                : S.NotchContent == "ticker" || S.NotchContent == "count" || S.NotchContent == "breath" || S.NotchContent == "smart"
                    ? ColorRow("圆点颜色", () => S.TickerDotColor, v => S.TickerDotColor = v)
                : null));
            if (S.Edge == "left" || S.Edge == "right")
                sp.Children.Add(Note("停靠在左右两侧时文字竖排显示，放不下时向上滚动；时钟上下叠放，待办计数只显示数字。"));
            return sp;
        }

        UIElement BehaviourPage()
        {
            ctx = null;
            var sp = new StackPanel();
            sp.Children.Add(Caption("展开与收起"));
            sp.Children.Add(Card(
                ToggleRow("悬停时跟随鼠标微微鼓起", () => !S.HoverBulgeOff, v => S.HoverBulgeOff = !v,
                    "鼠标经过刘海时，指针下方的那一小段轻轻向外鼓起并跟着移动，然后再按下面的时间展开"),
                SliderRow("悬停多久后展开", 0, 1000, 10, () => S.HoverDelayMs, v => S.HoverDelayMs = (int)v, "{0:0} ms"),
                SliderRow("鼠标离开后收起", 0, 5, 0.1, () => S.CollapseDelayMs / 1000.0, v => S.CollapseDelayMs = (int)Math.Round(v * 1000), "{0:0.0} 秒"),
                SliderRow("强制收起", 0, 60, 1, () => S.ForceCollapseSeconds, v => S.ForceCollapseSeconds = (int)v, "{0:0} 秒",
                    "正在输入或有撤销条时，鼠标离开这么久后也会收起。0 = 不强制")));
            sp.Children.Add(Caption("遇到其他窗口时"));
            sp.Children.Add(Card(
                SegmentRow("避让方式", new[] { ("off", "不避让"), ("yield", "让位成细线"), ("reserve", "预留空间") }, () => S.AvoidMode, v => { S.AvoidMode = v; Refresh(); }),
                Note2(S.AvoidMode == "off" ? "刘海始终保持原样，可能挡住其他窗口顶部的按钮（例如浏览器标签的关闭按钮）。"
                    : S.AvoidMode == "yield" ? "前台窗口碰到刘海时（例如最大化的浏览器），刘海缩成一条细线，不挡标签页和关闭按钮；把鼠标推到屏幕边缘稍停一下就会展开。"
                    : "像任务栏一样，在屏幕这条边预留出刘海高度的空间，最大化的窗口会自动避开。代价是整条边都少了这一条空间。")));
            sp.Children.Add(Caption("系统"));
            sp.Children.Add(Card(
                ToggleRow("全屏应用时隐藏", () => S.HideOnFullscreen, v => S.HideOnFullscreen = v, "看视频、玩游戏时不打扰"),
                ToggleRow("开机自动启动", () => S.AutoStart, v => S.AutoStart = v),
                PickerRow("动效", new[] { ("performance", "性能优先"), ("balanced", "均衡"), ("effects", "效果优先") },
                    () => S.MotionLevel, v => { S.MotionLevel = v; Refresh(); }),
                Note2(S.MotionLevel == "performance" ? "关闭所有装饰性动画：弹簧动效、彩虹光环、阴影、悬停鼓起、音乐波形和流光都不再运行，最省电、最流畅。"
                    : S.MotionLevel == "effects" ? "打开全部动画并以最强效果显示：更亮更宽的光环与阴影、60 帧音乐波形、更明显的悬停鼓起；即使系统关闭了动画也照样播放。"
                    : "默认：完整的 macOS 风格动效，跟随系统的动画开关。")));
            if (updates != null)
            {
                sp.Children.Add(Caption("软件更新  ·  v" + Updates.Current));
                sp.Children.Add(Card(ToggleRow("自动检查更新", () => updates.Automatic, v => updates.Automatic = v,
                    "每天通过 GitHub 检查一次，勾选后才下载。"),
                    PushButton("检查更新…", async () => await updates.Check(true))));
            }
            sp.Children.Add(Caption("历史"));
            sp.Children.Add(Card(
                SliderRow("已完成保留", 1, 365, 1, () => S.HistoryRetentionDays, v => S.HistoryRetentionDays = (int)v, "{0:0} 天")));
            return sp;
        }

        UIElement ReminderPage()
        {
            ctx = null;
            var sp = new StackPanel();
            sp.Children.Add(Caption("识别"));
            ctx = "sheet";
            sp.Children.Add(Card(
                ToggleRow("识别到时间时询问是否设闹钟", () => S.ReminderPrompt, v => S.ReminderPrompt = v,
                    "例如“4点发视频”“明天下午开会”“下班买菜”。任意待办也可以右键手动设置")));
            ctx = null;
            sp.Children.Add(Caption("默认重复"));
            sp.Children.Add(Card(
                SliderRow("提醒次数", 1, 20, 1, () => S.ReminderCount, v => S.ReminderCount = (int)v, "{0:0} 次"),
                SliderRow("间隔", 1, 60, 1, () => S.ReminderIntervalMin, v => S.ReminderIntervalMin = (int)v, "{0:0} 分钟")));
            sp.Children.Add(Caption("提示音"));
            var sounds = new List<FrameworkElement>();
            AddChime(sounds, false);
            if (Environment.OSVersion.Version >= new Version(6, 2)) AddChime(sounds, true);
            sp.Children.Add(Card(sounds.ToArray()));
            sp.Children.Add(Note2("两种声音分别设置。选静音后仍显示通知和卡片。"));
            sp.Children.Add(Caption("到点时"));
            var rows = new List<FrameworkElement>();
            ctx = "banner";
            var bannerRow = ToggleRow("刘海弹出提醒内容", () => S.ReminderNotchBanner, v => S.ReminderNotchBanner = v,
                "除了系统通知，便签收起时刘海会向下弹出约 4 秒，显示 ⏰ 和这条待办；便签开着时则让这条待办闪一下。");
            rows.Add(bannerRow);
            ctx = null;
            sp.Children.Add(Card(rows.ToArray()));
            var demo = PushButton("预览弹出效果", () => apply("banner"));
            demo.HorizontalAlignment = HorizontalAlignment.Left;
            demo.Margin = new Thickness(2, -8, 0, 0);
            sp.Children.Add(demo);
            return sp;
        }

        UIElement AiPage()
        {
            ctx = null;
            var sp = new StackPanel();
            sp.Children.Add(Card(
                ToggleRow("AI 助手提醒", () => S.AiEnabled, v => { S.AiEnabled = v; Refresh(); },
                    "Claude Code、Codex、豆包请求权限、向你提问或回复完成时，刘海弹出卡片告诉你；权限请求还能直接在刘海上允许或拒绝。")));
            if (!S.AiEnabled)
            {
                sp.Children.Add(Note2("打开后，便签会在 Claude Code 的 settings.json 和 Codex 的 hooks.json 里加入自己的钩子，并在 Codex 的 config.toml 里信任它们（先备份原文件，你原有的设置都保留）；关掉时只删除便签加的部分。豆包不用改任何配置，便签直接读它窗口上的按钮。"));
                return sp;
            }

            void Tool(string name, string source, bool found, Func<bool> on, Action<bool> setOn,
                      Func<bool> ask, Action<bool> setAsk, Func<bool> approve, Action<bool> setApprove, Func<bool> done, Action<bool> setDone)
            {
                string status = !found ? "本机没找到 " + name + "，装好后会自动接入"
                    : !on() ? "未接入"
                    : source == "doubao" ? "已接入 ✓（读豆包窗口上的按钮，不改它的任何设置；你正看着豆包时不打扰）"
                    : Ai.AiHooks.IsInstalled(source) ? "已接入 ✓" : "正在接入…";
                if (source == "codex" && on() && found && Ai.AiHooks.IsInstalled(source))
                    status = Ai.AiHooks.CodexTrusted() ? "已接入并信任 ✓（如果 Codex 正开着，新开一个对话后生效）"
                                                       : "已接入，正在信任…";
                sp.Children.Add(Caption(name));
                var rows = new List<FrameworkElement> { ToggleRow("接入 " + name, on, v => { setOn(v); Refresh(); }, status) };
                if (on())
                {
                    rows.Add(ToggleRow("需要你确认时提醒", ask, v => { setAsk(v); Refresh(); }, source == "doubao" ? "「工作」模式请求权限（输入框旁的权限设为「始终询问」时）" : "请求权限、向你提问"));
                    if (ask()) rows.Add(ToggleRow("在刘海上直接允许、回答", approve, setApprove,
                        source == "codex" || source == "doubao" ? name + " 的权限卡片和选择题由便签替你点；关掉则只提醒"
                                          : "权限请求点允许 / 拒绝，选择题直接点选项；关掉则只提醒，仍在 " + name + " 里操作"));
                    rows.Add(ToggleRow(source == "doubao" ? "回答完成时提醒" : "回复完成时提醒", done, setDone, "显示回复开头，可展开全文、复制"));
                }
                sp.Children.Add(Card(rows.ToArray()));
            }

            Tool("Claude Code", "claude", Ai.AiHooks.ClaudeFound, () => S.AiClaude, v => S.AiClaude = v,
                () => S.AiClaudeAsk, v => S.AiClaudeAsk = v, () => S.AiClaudeApprove, v => S.AiClaudeApprove = v,
                () => S.AiClaudeDone, v => S.AiClaudeDone = v);
            Tool("Codex", "codex", Ai.AiHooks.CodexFound, () => S.AiCodex, v => S.AiCodex = v,
                () => S.AiCodexAsk, v => S.AiCodexAsk = v, () => S.AiCodexApprove, v => S.AiCodexApprove = v,
                () => S.AiCodexDone, v => S.AiCodexDone = v);
            Tool("豆包", "doubao", Ai.DoubaoWatcher.Installed, () => S.AiDoubao, v => S.AiDoubao = v,
                () => S.AiDoubaoAsk, v => S.AiDoubaoAsk = v, () => S.AiDoubaoApprove, v => S.AiDoubaoApprove = v,
                () => S.AiDoubaoDone, v => S.AiDoubaoDone = v);

            sp.Children.Add(Caption("通用"));
            sp.Children.Add(Card(
                Row("AI 提示音", PushButton("前往提醒设置", () => ShowPage(5, true)),
                    Chimes.Choices.First(x => x.value == Chimes.Mode(S, true)).text + " · 不影响卡片显示"),
                SliderRow("等你回应", 1, 50, 1, () => S.AiWaitMinutes, v => S.AiWaitMinutes = (int)v, "{0:0} 分钟",
                    "权限请求或选择题这么久还没点，就交回原软件自己处理。便签没开着时也一样由原软件处理")));
            var demos = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, -8, 0, 0) };
            demos.Children.Add(PushButton("预览权限请求", () => apply("ai")));
            var d2 = PushButton("预览回复完成", () => apply("ai-done"));
            demos.Children.Add(d2);
            var d3 = PushButton("预览选择题", () => apply("ai-ask"));
            d3.Margin = d2.Margin;
            demos.Children.Add(d3);
            var codexDemo = PushButton("预览 Codex 选择题", () => apply("codex-ask"));
            codexDemo.Margin = d2.Margin;
            demos.Children.Add(codexDemo);
            sp.Children.Add(demos);
            return sp;
        }

        UIElement MusicPage()
        {
            ctx = null;
            var sp = new StackPanel();
            sp.Children.Add(Card(
                ToggleRow("显示正在播放的音乐", () => S.MusicEnabled, v => { S.MusicEnabled = v; Refresh(); },
                    "网易云音乐、QQ 音乐、酷狗、Spotify、系统媒体播放器都能识别。刘海左边跳动的音符，中间歌名或歌词，右边跟着音量跳的波形")));
            if (!S.MusicEnabled) return sp;
            sp.Children.Add(Card(
                ToggleRow("播放时优先显示音乐", () => S.MusicFirst, v => S.MusicFirst = v,
                    "放歌时刘海显示音乐、下拉先到音乐页；没在放歌时照常显示便签"),
                ToggleRow("显示歌词", () => S.MusicLyrics, v => { S.MusicLyrics = v; Refresh(); },
                    "会把歌名和歌手发给网易云音乐的公开接口查歌词，查到后存在本地，下次不再联网")));
            if (S.MusicLyrics)
                sp.Children.Add(Card(ToggleRow("刘海上滚动歌词", () => S.MusicNotchLyrics, v => S.MusicNotchLyrics = v,
                    "关掉则刘海只显示「歌名 — 歌手」，太长时左右滚动；音乐卡片右下角的按钮也能切换")));
            if (S.MusicLyrics)
            {
                sp.Children.Add(Caption("缓存"));
                sp.Children.Add(Card(
                    CacheDirRow(),
                    SliderRow("缓存上限", 5, 500, 5, () => S.MusicCacheMB, v => S.MusicCacheMB = (int)v, "{0:0} MB",
                        "超出后先删最久没听的歌的歌词和封面"),
                    SliderRow("自动清理", 0, 180, 5, () => S.MusicCacheDays, v => S.MusicCacheDays = (int)v, "{0:0 天;;不清理}",
                        "这么多天没听过的歌，缓存会被清理；拖到 0 = 不按时间清理"),
                    CacheUsageRow()));
            }
            sp.Children.Add(Note2("展开便签后，左右两侧的小箭头、触控板左右滑或 Shift + 滚轮可以在便签页和音乐页之间切换。"));
            return sp;
        }

        static readonly (string id, string name, string desc)[] NotchModes =
        {
            ("blank", "纯色", "只显示刘海本身，最安静。"),
            ("motto", "格言", "显示一句你喜欢的话。"),
            ("ticker", "滚动待办", "每隔几秒向上滚动显示一条待办。"),
            ("clock", "时钟", "显示当前时间和星期，例如 16:42 周六。"),
            ("next", "下一个提醒", "显示最近的闹钟：一小时内显示倒计时，错过的提醒会以红色优先显示。"),
            ("count", "待办计数", "显示还剩几件待办，以及今天完成了几件。"),
            ("breath", "呼吸灯", "有待办时一个小圆点缓慢呼吸；有错过的提醒时变红。几乎不打扰。"),
            ("smart", "智能", "按重要程度自动切换：错过的提醒 › 一小时内的提醒 › 滚动待办 › 时钟。"),
        };

        FrameworkElement Note2(string text) => new TextBlock
        {
            Text = text, FontSize = 11.5, Foreground = Sub, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, -4, 120, 10),
            Tag = "nosep",
        };

        void AddChime(List<FrameworkElement> rows, bool ai)
        {
            string mode = Chimes.Mode(S, ai);
            rows.Add(PickerRow(ai ? "AI 提示" : "备忘提醒", Chimes.Choices, () => Chimes.Mode(S, ai),
                value =>
                {
                    if (value == "custom" && !System.IO.File.Exists(Chimes.FileName(S, ai)) && !ChooseSound(ai)) return;
                    Chimes.Select(S, ai, value);
                    Refresh();
                }, preview: () => Chimes.Play(S, ai)));
            if (mode == "custom")
            {
                string path = Chimes.FileName(S, ai);
                var panel = new StackPanel { Orientation = Orientation.Horizontal };
                panel.Children.Add(new TextBlock {
                    Text = System.IO.File.Exists(path) ? System.IO.Path.GetFileName(path) : "文件不可用",
                    Foreground = Sub, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 165, Margin = new Thickness(0, 0, 8, 0),
                    ToolTip = path,
                });
                panel.Children.Add(PushButton("更换…", () => { if (ChooseSound(ai)) { Refresh(); Changed(null); } }));
                rows.Add(Row(ai ? "AI 音频" : "备忘音频", panel));
            }
        }

        bool ChooseSound(bool ai)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog {
                Filter = "音频文件|*.wav;*.mp3;*.wma;*.m4a|所有文件|*.*", Title = ai ? "选择 AI 提示音" : "选择备忘提示音",
            };
            if (dlg.ShowDialog(this) != true) return false;
            if (ai) S.AiSoundFile = dlg.FileName;
            else S.ReminderSoundFile = dlg.FileName;
            return true;
        }

        FrameworkElement CacheDirRow()
        {
            bool custom = S.MusicCacheDir.Length > 0;
            string shown = custom ? S.MusicCacheDir : Media.MusicCache.DefaultRoot;
            var name = new TextBlock
            {
                Text = (custom ? "" : "默认：") + ShortPath(shown),
                Foreground = Sub, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 170, Margin = new Thickness(0, 0, 10, 0),
                ToolTip = shown,
            };
            var right = new StackPanel { Orientation = Orientation.Horizontal };
            right.Children.Add(name);
            right.Children.Add(PushButton("更改…", () =>
            {
                string picked;
                using (var dlg = new WF.FolderBrowserDialog { Description = "选择存放歌词和封面缓存的文件夹", SelectedPath = shown, ShowNewFolderButton = true })
                {
                    if (dlg.ShowDialog(new Win32Owner(this)) != WF.DialogResult.OK) return;
                    picked = dlg.SelectedPath;
                }
                if (string.IsNullOrWhiteSpace(picked)) return;
                if (!Media.MusicCache.CanUse(picked))
                {
                    MessageBox.Show(this, "这个文件夹不能写入，请换一个。", "缓存位置", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                bool isDefault = string.Equals(picked.TrimEnd('\\'), Media.MusicCache.DefaultRoot.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
                S.MusicCacheDir = isDefault ? "" : picked;
                Changed(null);   // the apply moves the existing cache over in the background
                Refresh();
            }));
            right.Children.Add(PushButton("打开", () =>
            {
                try { Directory.CreateDirectory(shown); } catch { }
                Open(shown);
            }));
            if (custom)
                right.Children.Add(PushButton("恢复默认", () =>
                {
                    S.MusicCacheDir = "";
                    Changed(null);
                    Refresh();
                }));
            return Row("缓存位置", right, "里面的 lyrics、covers 两个文件夹；更改后已有缓存会自动搬过去");
        }

        FrameworkElement CacheUsageRow()
        {
            var used = new TextBlock { Foreground = Sub, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 8) };
            async void Measure()
            {
                used.Text = "计算中…";
                long bytes = await System.Threading.Tasks.Task.Run(() => Media.MusicCache.UsageBytes());
                used.Text = string.Format(CultureInfo.InvariantCulture, "已用 {0:0.0} MB", bytes / 1048576.0);
            }
            var right = new StackPanel { Orientation = Orientation.Horizontal };
            right.Children.Add(used);
            right.Children.Add(PushButton("立即清理", async () =>
            {
                if (MessageBox.Show(this, "删除所有缓存的歌词和封面？之后播放时会重新联网获取。", "清理缓存",
                    MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
                used.Text = "清理中…";
                await System.Threading.Tasks.Task.Run(() => Media.MusicCache.Clear());
                Measure();
            }));
            Measure();
            return Row("占用空间", right);
        }

        /// <summary>Long paths keep their start (drive) and end (last folders): "H:\devtool…\music\cache".</summary>
        static string ShortPath(string p)
        {
            if (p.Length <= 30) return p;
            return p.Substring(0, 8) + "…" + p.Substring(p.Length - 20);
        }

        /// <summary>Lets a WinForms dialog sit on top of this WPF window.</summary>
        sealed class Win32Owner : WF.IWin32Window
        {
            public Win32Owner(Window w) => Handle = new System.Windows.Interop.WindowInteropHelper(w).Handle;
            public IntPtr Handle { get; }
        }

        // ================================================================ themes

        FrameworkElement ThemeTile(Theme t, bool selected, bool tuned)
        {
            var note = AppSettings.ParseColor(t.ExpandedColor, Color.FromRgb(0x1C, 0x1C, 0x1E));
            var ink = AppSettings.ParseColor(t.TextColor, Colors.White);
            var acc = AppSettings.ParseColor(t.AccentColor, ink);
            var notch = AppSettings.ParseColor(t.CollapsedColor, Colors.Black);

            // Mini note: notch tab on top, two rows (one ticked), input pill.
            var c = new Canvas { Width = 132, Height = 84 };
            c.Children.Add(At(new Border { Width = 132, Height = 84, CornerRadius = new CornerRadius(Math.Min(14, (t.ExpandedRadius ?? 22) * 0.55)), Background = new SolidColorBrush(note) }, 0, 0));
            c.Children.Add(At(new Border { Width = 44, Height = 7, CornerRadius = new CornerRadius(0, 0, 4, 4), Background = new SolidColorBrush(notch) }, 44, 0));
            var line = new SolidColorBrush(Color.FromArgb(0x30, ink.R, ink.G, ink.B));
            c.Children.Add(At(new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(2), BorderThickness = new Thickness(1.4), BorderBrush = new SolidColorBrush(acc) }, 12, 19));
            c.Children.Add(At(new Rectangle { Width = 72, Height = 5, RadiusX = 2.5, RadiusY = 2.5, Fill = new SolidColorBrush(ink) }, 48, 21));
            c.Children.Add(At(new Rectangle { Width = 108, Height = 1, Fill = line }, 12, 35));
            c.Children.Add(At(new System.Windows.Shapes.Path { Data = Geometry.Parse("M0,4 L3.4,7.4 L9.5,0.8"), Stroke = new SolidColorBrush(acc), StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round }, 12, 41));
            c.Children.Add(At(new Rectangle { Width = 52, Height = 5, RadiusX = 2.5, RadiusY = 2.5, Fill = new SolidColorBrush(ink), Opacity = 0.45 }, 68, 43));
            c.Children.Add(At(new Border { Width = 108, Height = 15, CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(Color.FromArgb(0x18, ink.R, ink.G, ink.B)) }, 12, 60));

            var label = new StackPanel { Margin = new Thickness(2, 8, 2, 0) };
            var nameRow = new StackPanel { Orientation = Orientation.Horizontal };
            nameRow.Children.Add(new TextBlock { Text = t.Name, FontSize = 13, FontWeight = FontWeights.Medium, Foreground = Ink });
            if (tuned) nameRow.Children.Add(new Border
            {
                Margin = new Thickness(6, 1, 0, 0), Padding = new Thickness(5, 0, 5, 1), CornerRadius = new CornerRadius(4),
                Background = SegBg,
                Child = new TextBlock { Text = "已微调", FontSize = 10.5, Foreground = Sub },
            });
            label.Children.Add(nameRow);
            label.Children.Add(new TextBlock
            {
                Text = t.BuiltIn ? "内置" : "自定义" + (string.IsNullOrWhiteSpace(t.Author) ? "" : " · " + t.Author),
                FontSize = 11, Foreground = Sub, Margin = new Thickness(0, 1, 0, 0),
            });

            var inner = new StackPanel();
            inner.Children.Add(new Border { CornerRadius = new CornerRadius(12), Child = c, Effect = new DropShadowEffect { BlurRadius = 8, ShadowDepth = 1.5, Direction = 270, Opacity = dark ? 0.5 : 0.18 } });
            inner.Children.Add(label);
            var tile = new Border
            {
                Padding = new Thickness(8), Margin = new Thickness(0, 0, 10, 10), CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(2), BorderBrush = selected ? new SolidColorBrush(Accent) : Brushes.Transparent,
                Background = selected ? CardBg : Brushes.Transparent, Cursor = Cursors.Hand, Child = inner,
                ToolTip = string.IsNullOrWhiteSpace(t.Description) ? null : t.Description,
            };
            tile.MouseEnter += (s, e) => { if (!selected) tile.Background = NavHover; };
            tile.MouseLeave += (s, e) => { if (!selected) tile.Background = Brushes.Transparent; };
            tile.MouseLeftButtonUp += (s, e) =>
            {
                if (selected && !tuned) { Changed("expanded"); return; }
                if (selected && tuned &&
                    MessageBox.Show(this, "放弃你对颜色和圆角的微调，恢复“" + t.Name + "”主题原样？", "恢复主题",
                        MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
                t.ApplyTo(S);
                Changed("expanded");
                Refresh();
            };
            return tile;
        }

        void ImportTheme()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "NotchTodo 主题 (*.json)|*.json", Title = "导入主题" };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                var t = Theme.Import(dlg.FileName);
                t.ApplyTo(S);
                Changed("expanded");
                Refresh();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法导入这个主题：" + ex.Message, "导入主题", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        void ExportTheme()
        {
            Directory.CreateDirectory(Theme.UserDir);
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "NotchTodo 主题 (*.json)|*.json", Title = "导出当前外观为主题",
                FileName = "我的主题.json", InitialDirectory = Theme.UserDir,
            };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                var name = System.IO.Path.GetFileNameWithoutExtension(dlg.FileName);
                Theme.FromSettings(S, name, Environment.UserName).SaveTo(dlg.FileName);
                if (string.Equals(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(dlg.FileName)),
                        System.IO.Path.GetFullPath(Theme.UserDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                {
                    S.Theme = "file:" + name;
                    Changed(null);
                }
                Refresh();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "导出失败：" + ex.Message, "导出主题", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        // ================================================================ rows

        TextBlock Caption(string text) => new TextBlock
        {
            Text = text, FontSize = 12, Foreground = Sub, Margin = new Thickness(4, 4, 0, 6), TextWrapping = TextWrapping.Wrap,
        };

        TextBlock Note(string text) => new TextBlock
        {
            Text = text, FontSize = 11.5, Foreground = Sub, Margin = new Thickness(4, -8, 0, 0), TextWrapping = TextWrapping.Wrap,
        };

        Border Card(params FrameworkElement[] rows)
        {
            var sp = new StackPanel();
            bool first = true;
            foreach (var r in rows.Where(r => r != null))
            {
                if (!first && !"nosep".Equals(r.Tag)) sp.Children.Add(new Rectangle { Height = 1, Fill = Hair, Margin = new Thickness(14, 0, 0, 0) });
                sp.Children.Add(r);
                first = false;
            }
            return new Border
            {
                Background = CardBg, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 0, 18),
                BorderBrush = CardBorder, BorderThickness = new Thickness(1), Child = sp,
            };
        }

        FrameworkElement Row(string label, FrameworkElement control, string hint = null)
        {
            var g = new Grid { Margin = new Thickness(14, 9, 14, 9), MinHeight = 26 };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            left.Children.Add(new TextBlock { Text = label, FontSize = 13, Foreground = Ink, TextWrapping = TextWrapping.Wrap });
            if (hint != null) left.Children.Add(new TextBlock { Text = hint, FontSize = 11.5, Foreground = Sub, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            g.Children.Add(left);
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 1);
            g.Children.Add(control);
            return g;
        }

        FrameworkElement ToggleRow(string label, Func<bool> get, Action<bool> set, string hint = null)
        {
            string mode = ctx;
            var sw = new Switch(get(), dark);
            sw.Toggled += v => { set(v); Changed(mode == "banner" && !v ? null : mode); };
            return Row(label, sw, hint);
        }

        FrameworkElement SliderRow(string label, double min, double max, double step, Func<double> get, Action<double> set, string format, string hint = null)
        {
            string mode = ctx;
            var value = new TextBlock { FontSize = 12.5, Foreground = Sub, Width = 62, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            var slider = new Slider
            {
                Minimum = min, Maximum = max, Value = Math.Max(min, Math.Min(max, get())), Width = 200,
                IsSnapToTickEnabled = true, TickFrequency = step, SmallChange = step, LargeChange = step * 10,
                IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center,
                Template = SliderTemplate(),
            };
            value.Text = string.Format(CultureInfo.InvariantCulture, format, slider.Value);
            slider.ValueChanged += (s, e) =>
            {
                value.Text = string.Format(CultureInfo.InvariantCulture, format, e.NewValue);
                set(e.NewValue);
                Changed(mode);
            };
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(slider);
            sp.Children.Add(value);
            return Row(label, sp, hint);
        }

        FrameworkElement SegmentRow(string label, (string value, string text)[] options, Func<string> get, Action<string> set)
        {
            string mode = ctx;
            return Row(label, Segment(options, get, v => { set(v); Changed(mode); }));
        }

        Border Segment((string value, string text)[] options, Func<string> get, Action<string> set, bool stretch = false)
        {
            var host = new Border { Background = SegBg, CornerRadius = new CornerRadius(7), Padding = new Thickness(2) };
            var grid = new Grid();
            var items = new List<(Border b, string v)>();
            void Paint()
            {
                string cur = get();
                foreach (var (b, v) in items)
                {
                    bool on = v == cur;
                    b.Background = on ? SegOn : Brushes.Transparent;
                    b.Effect = on ? new DropShadowEffect { BlurRadius = 3, ShadowDepth = 0.5, Direction = 270, Opacity = dark ? 0.4 : 0.18 } : null;
                    ((TextBlock)b.Child).FontWeight = on ? FontWeights.Medium : FontWeights.Normal;
                }
            }
            for (int i = 0; i < options.Length; i++)
            {
                var (v, text) = options[i];
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = stretch ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
                var b = new Border
                {
                    CornerRadius = new CornerRadius(5), Padding = new Thickness(12, 3, 12, 4), Cursor = Cursors.Hand,
                    Child = new TextBlock { Text = text, FontSize = 12.5, Foreground = Ink, HorizontalAlignment = HorizontalAlignment.Center },
                };
                Grid.SetColumn(b, i);
                b.MouseLeftButtonUp += (s, e) => { if (get() == v) return; set(v); Paint(); };
                items.Add((b, v));
                grid.Children.Add(b);
            }
            host.Child = grid;
            Paint();
            return host;
        }

        /// <summary>Themed drop-down (the stock ComboBox ignores colours on Windows 10/11).</summary>
        FrameworkElement PickerRow(string label, (string value, string text)[] options, Func<string> get, Action<string> set, bool fontPreview = false, Action preview = null)
        {
            string mode = ctx;
            var text = new TextBlock { FontSize = 12.5, Foreground = Ink, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var chevron = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M0,0 L4,4 L8,0"), Stroke = Sub, StrokeThickness = 1.5,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 1, 0, 0),
            };
            var inner = new DockPanel();
            DockPanel.SetDock(chevron, Dock.Right);
            inner.Children.Add(chevron);
            inner.Children.Add(text);
            var button = new Border
            {
                Width = 232, Background = BtnBg, BorderBrush = BtnBorder, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 4, 10, 5), Cursor = Cursors.Hand, Child = inner,
            };
            void Show()
            {
                var cur = options.FirstOrDefault(o => o.value == get());
                text.Text = cur.text ?? get();
                if (fontPreview) text.FontFamily = AppSettings.MakeFont(get());
            }
            Show();

            var popup = new Popup
            {
                PlacementTarget = button, Placement = PlacementMode.Bottom, StaysOpen = false,
                AllowsTransparency = true, PopupAnimation = PopupAnimation.Fade, VerticalOffset = 4,
            };
            button.MouseEnter += (s, e) => button.Background = BtnHover;
            button.MouseLeave += (s, e) => button.Background = BtnBg;
            button.MouseLeftButtonUp += (s, e) =>
            {
                if (popup.Child == null)
                {
                    var list = new StackPanel { Margin = new Thickness(4) };
                    Border selectedItem = null;
                    foreach (var (v, t) in options)
                    {
                        bool on = v == get();
                        var tb = new TextBlock { Text = t, FontSize = 13, Foreground = Ink, TextTrimming = TextTrimming.CharacterEllipsis };
                        if (fontPreview) tb.FontFamily = AppSettings.MakeFont(v);
                        var it = new Border { Padding = new Thickness(10, 5, 10, 6), CornerRadius = new CornerRadius(5), Child = tb, Cursor = Cursors.Hand, Background = on ? NavSelected : Brushes.Transparent };
                        it.MouseEnter += (s2, e2) => { it.Background = new SolidColorBrush(Accent); tb.Foreground = Brushes.White; };
                        it.MouseLeave += (s2, e2) => { it.Background = v == get() ? NavSelected : Brushes.Transparent; tb.Foreground = Ink; };
                        it.MouseLeftButtonUp += (s2, e2) =>
                        {
                            popup.IsOpen = false;
                            popup.Child = null;
                            if (v == get()) return;
                            set(v); Show(); Changed(mode);
                        };
                        if (on) selectedItem = it;
                        list.Children.Add(it);
                    }
                    var scroll = new ScrollViewer { Content = list, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                    popup.Child = new Border
                    {
                        Width = button.ActualWidth, Background = CardBg, BorderBrush = CardBorder, BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 8, 8), Child = scroll,
                        Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 3, Direction = 270, Opacity = dark ? 0.55 : 0.2 },
                    };
                    if (selectedItem != null) popup.Opened += (s3, e3) => selectedItem.BringIntoView();
                }
                popup.IsOpen = !popup.IsOpen;
            };
            var host = new Grid();
            host.Children.Add(button);
            host.Children.Add(popup);
            if (preview == null) return Row(label, host);
            button.Width = 164;
            var right = new StackPanel { Orientation = Orientation.Horizontal };
            right.Children.Add(host);
            var play = PushButton("试听", preview);
            play.Margin = new Thickness(8, 0, 0, 0);
            if (get() == "none") { play.IsEnabled = false; play.Opacity = 0.35; }
            right.Children.Add(play);
            return Row(label, right);
        }

        FrameworkElement TextRow(string label, Func<string> get, Action<string> set)
        {
            string mode = ctx;
            var tb = Field(get(), 232);
            tb.MaxLength = 120;
            tb.TextChanged += (s, e) => { set(tb.Text); Changed(mode); };
            return Row(label, tb);
        }

        FrameworkElement ColorRow(string label, Func<string> get, Action<string> set, string hint = null)
        {
            string mode = ctx;
            var swatch = new Border
            {
                Width = 44, Height = 22, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1),
                BorderBrush = dark ? B(0x33FFFFFF) : B(0x33000000), Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 8, 0),
                Background = Checker(),
            };
            var fill = new Border { CornerRadius = new CornerRadius(5) };
            swatch.Child = fill;
            var hex = Field("", 96);
            hex.FontFamily = new FontFamily("Consolas, Segoe UI");
            hex.MaxLength = 9;
            bool sync = false;
            void Show(string v)
            {
                fill.Background = new SolidColorBrush(AppSettings.ParseColor(v, Colors.Transparent));
                sync = true; hex.Text = v; sync = false;
            }
            Show(get());
            hex.TextChanged += (s, e) =>
            {
                if (sync) return;
                var t = hex.Text.Trim();
                if (!t.StartsWith("#")) t = "#" + t;
                if ((t.Length == 7 || t.Length == 9) && TryColor(t, out var c))
                {
                    fill.Background = new SolidColorBrush(c);
                    set(Hex(c));
                    Changed(mode);
                }
            };
            swatch.MouseLeftButtonUp += (s, e) =>
            {
                var cur = AppSettings.ParseColor(get(), Colors.Black);
                using (var dlg = new WF.ColorDialog { FullOpen = true, AnyColor = true, Color = System.Drawing.Color.FromArgb(cur.R, cur.G, cur.B) })
                {
                    if (dlg.ShowDialog() != WF.DialogResult.OK) return;
                    var v = Hex(Color.FromArgb(cur.A, dlg.Color.R, dlg.Color.G, dlg.Color.B));   // keep the alpha
                    set(v);
                    Show(v);
                    Changed(mode);
                }
            };
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(swatch);
            sp.Children.Add(hex);
            return Row(label, sp, hint);
        }

        // ================================================================ small helpers

        TextBox Field(string text, double width) => new TextBox
        {
            Text = text, Width = width, FontSize = 12.5, Padding = new Thickness(5, 3, 5, 3),
            Background = FieldBg, Foreground = Ink, CaretBrush = Ink, BorderBrush = BtnBorder,
            SelectionBrush = new SolidColorBrush(Accent),
        };

        Border PushButton(string text, Action click)
        {
            var b = new Border
            {
                Background = BtnBg, BorderBrush = BtnBorder, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6), Padding = new Thickness(11, 3, 11, 4), Margin = new Thickness(0, 0, 8, 8),
                Cursor = Cursors.Hand,
                Child = new TextBlock { Text = text, FontSize = 12.5, Foreground = Ink },
            };
            b.MouseEnter += (s, e) => b.Background = BtnHover;
            b.MouseLeave += (s, e) => b.Background = BtnBg;
            b.MouseLeftButtonUp += (s, e) => click();
            return b;
        }

        TextBlock LinkButton(string text, Action click)
        {
            var t = new TextBlock { Text = text, FontSize = 12, Foreground = new SolidColorBrush(Accent), Cursor = Cursors.Hand };
            t.MouseEnter += (s, e) => t.TextDecorations = TextDecorations.Underline;
            t.MouseLeave += (s, e) => t.TextDecorations = null;
            t.MouseLeftButtonUp += (s, e) => click();
            return t;
        }

        /// <summary>macOS slider: thin track, accent fill on the left, round white knob.</summary>
        ControlTemplate SliderTemplate()
        {
            string track = ((SolidColorBrush)Track).Color.ToString(), accent = Accent.ToString();
            string knobStroke = dark ? "#00000000" : "#22000000";
            string xaml = $@"
<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                 xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Slider'>
  <Grid Background='Transparent' Height='22'>
    <Border Height='4' CornerRadius='2' Background='{track}' VerticalAlignment='Center'/>
    <Track x:Name='PART_Track'>
      <Track.DecreaseRepeatButton>
        <RepeatButton Command='{{x:Static Slider.DecreaseLarge}}' Focusable='False'>
          <RepeatButton.Template><ControlTemplate TargetType='RepeatButton'>
            <Grid Background='Transparent'><Border Height='4' CornerRadius='2,0,0,2' Background='{accent}' VerticalAlignment='Center'/></Grid>
          </ControlTemplate></RepeatButton.Template>
        </RepeatButton>
      </Track.DecreaseRepeatButton>
      <Track.IncreaseRepeatButton>
        <RepeatButton Command='{{x:Static Slider.IncreaseLarge}}' Focusable='False'>
          <RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Grid Background='Transparent'/></ControlTemplate></RepeatButton.Template>
        </RepeatButton>
      </Track.IncreaseRepeatButton>
      <Track.Thumb>
        <Thumb>
          <Thumb.Template><ControlTemplate TargetType='Thumb'>
            <Ellipse Width='18' Height='18' Fill='White' Stroke='{knobStroke}' StrokeThickness='0.5'>
              <Ellipse.Effect><DropShadowEffect BlurRadius='4' ShadowDepth='1' Direction='270' Opacity='0.3'/></Ellipse.Effect>
            </Ellipse>
          </ControlTemplate></Thumb.Template>
        </Thumb>
      </Track.Thumb>
    </Track>
  </Grid>
</ControlTemplate>";
            return (ControlTemplate)XamlReader.Parse(xaml);
        }

        static T At<T>(T el, double x, double y) where T : UIElement
        {
            Canvas.SetLeft(el, x);
            Canvas.SetTop(el, y);
            return el;
        }

        static Brush Checker()
        {
            var g = new DrawingGroup();
            g.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, 8, 8))));
            g.Children.Add(new GeometryDrawing(B(0xFFDDDDDD), null, new RectangleGeometry(new Rect(0, 0, 4, 4))));
            g.Children.Add(new GeometryDrawing(B(0xFFDDDDDD), null, new RectangleGeometry(new Rect(4, 4, 4, 4))));
            var b = new DrawingBrush(g) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 8, 8), ViewportUnits = BrushMappingMode.Absolute };
            b.Freeze();
            return b;
        }

        static bool TryColor(string s, out Color c)
        {
            try { c = (Color)ColorConverter.ConvertFromString(s); return true; }
            catch { c = default; return false; }
        }

        static string Hex(Color c) => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";

        static SolidColorBrush B(uint argb)
        {
            var b = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
            b.Freeze();
            return b;
        }

        static string FontName(FontFamily f)
        {
            foreach (var tag in new[] { CultureInfo.CurrentUICulture.Name, "zh-cn", "en-us" })
            {
                try
                {
                    if (f.FamilyNames.TryGetValue(XmlLanguage.GetLanguage(tag), out var n)) return n;
                }
                catch { }
            }
            return f.Source;
        }

        static void Open(string path)
        {
            try { Process.Start("explorer.exe", "\"" + path + "\""); }
            catch (Exception ex) { Paths.Log(ex); }
        }

        static void CopyAll(AppSettings from, AppSettings to)
        {
            foreach (var f in typeof(AppSettings).GetFields())
                if (!f.IsStatic && !f.IsInitOnly) f.SetValue(to, f.GetValue(from));
        }
    }

    /// <summary>macOS-style toggle switch.</summary>
    sealed class Switch : Border
    {
        public event Action<bool> Toggled;
        readonly TranslateTransform shift = new TranslateTransform();
        readonly SolidColorBrush track;
        readonly Color onColor = Color.FromRgb(0x34, 0xC7, 0x59), offColor;
        bool on;

        public Switch(bool value, bool dark)
        {
            on = value;
            offColor = dark ? Color.FromRgb(0x48, 0x48, 0x4A) : Color.FromRgb(0xE3, 0xE3, 0xE6);
            Width = 38; Height = 22; CornerRadius = new CornerRadius(11); Cursor = Cursors.Hand;
            track = new SolidColorBrush(on ? onColor : offColor);
            Background = track;
            Child = new Border
            {
                Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(2, 0, 0, 0),
                Effect = new DropShadowEffect { BlurRadius = 3, ShadowDepth = 1, Direction = 270, Opacity = 0.25 },
                RenderTransform = shift,
            };
            shift.X = on ? 16 : 0;
            MouseLeftButtonUp += (s, e) => Set(!on);
        }

        void Set(bool v)
        {
            on = v;
            shift.BeginAnimation(TranslateTransform.XProperty, Anim.Spring(on ? 16 : 0, 0.3, 0.8));
            track.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(on ? onColor : offColor, TimeSpan.FromSeconds(0.18)));
            Toggled?.Invoke(on);
        }
    }
}
