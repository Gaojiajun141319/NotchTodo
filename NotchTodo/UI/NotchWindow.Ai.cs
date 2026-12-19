using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using NotchTodo.Ai;
using NotchTodo.Motion;

namespace NotchTodo.UI
{
    /// <summary>
    /// AI assistant cards: the notch drops down (with the rainbow ring) to show a Claude Code / Codex
    /// permission request — with Allow / Deny right there — a question, or a finished reply.
    /// Shares the Banner animation with the reminder drop-down; while a card is up the shape grows to
    /// the card's size instead of the reminder strip.
    /// </summary>
    public sealed partial class NotchWindow
    {
        Grid aiCard;
        bool aiShown, aiExpandedText;
        int aiGen;
        AiEvent aiCurrent;
        readonly List<AiEvent> aiQueue = new List<AiEvent>();
        DispatcherTimer aiTimer;
        DateTime aiHideAt;
        TextBlock aiClock;
        double aiAlong, aiDepth;

        /// <summary>Card width (across the text), shared by all edges.</summary>
        double AiCardW => Math.Max(horizontal ? BannerAlong : 0, Math.Min(Math.Max(S.ExpandedWidth, 340), 480));
        double AiCardMaxH => Math.Min(MaxPanelH, 420);

        static readonly Color ClaudeDot = Color.FromRgb(0xD9, 0x77, 0x57), CodexDot = Color.FromRgb(0x10, 0xA3, 0x7F), DoubaoDot = Color.FromRgb(0x2F, 0x7B, 0xFF);

        /// <summary>Approve on the notch for this event? (decided by AppHost from the settings)</summary>
        internal Func<AiEvent, bool> AiCanApprove = _ => true;

        Grid BuildAiCard() => new Grid
        {
            Opacity = 0, Visibility = Visibility.Collapsed, ClipToBounds = true,
            HorizontalAlignment = S.Edge == "left" ? HorizontalAlignment.Left : S.Edge == "right" ? HorizontalAlignment.Right : HorizontalAlignment.Center,
            VerticalAlignment = S.Edge == "top" ? VerticalAlignment.Top : S.Edge == "bottom" ? VerticalAlignment.Bottom : VerticalAlignment.Center,
        };

        /// <summary>Settings "预览" and dev flags: a sample card whose buttons do nothing.</summary>
        static AiEvent AiSample(bool permission) => permission
            ? new AiEvent
            {
                Source = "claude", Kind = AiKind.Permission, Project = "NotchTodo", Title = "想运行命令",
                Detail = "dotnet build src/NotchTodo -c Debug", Deadline = DateTime.Now.AddMinutes(10),
            }
            : new AiEvent
            {
                Source = "codex", Kind = AiKind.Done, Project = "my-app", Title = "完成了",
                Detail = "已修好登录页的跳转问题：原来回调里用的是旧路由，已改成 /home。\n另外补了 3 个测试，全部通过；顺手把重复的登录判断合并成了一个函数，方便以后维护。",
            };

        static AiEvent AiDoubaoSample() => new AiEvent
        {
            Source = "doubao", Kind = AiKind.Permission, Project = "整理下载文件夹", Title = "想获得权限", InApp = true,
            Detail = "需要在 D:\\ 盘创建「已整理」目录并移动 128 个文件，允许吗？\nNew-Item -ItemType Directory 'D:\\Downloads\\已整理'; Move-Item …",
            Deadline = DateTime.Now.AddMinutes(10),
        };

        // ---------------------------------------------------------------- queue

        internal bool HasAi(AiEvent ev) => aiCurrent == ev || aiQueue.Contains(ev);

        /// <summary>false = can't show it now (a full-screen app hid the notch).</summary>
        internal bool ShowAi(AiEvent ev)
        {
            if (ev == null || hiddenForFullscreen) return false;
            if (HasAi(ev)) return true;
            if (aiCurrent == null && !expanded) { Present(ev); return true; }
            // A permission request outranks a reply/question on screen; replies replace older replies.
            if (aiCurrent != null && aiCurrent.Kind != AiKind.Permission && ev.Kind == AiKind.Permission && !expanded)
            {
                Present(ev);
                return true;
            }
            if (ev.Kind == AiKind.Permission) aiQueue.Insert(aiQueue.Count(q => q.Kind == AiKind.Permission), ev);
            else { aiQueue.RemoveAll(q => q.Kind != AiKind.Permission && q.Source == ev.Source && q.Project == ev.Project); aiQueue.Add(ev); }
            if (aiCurrent != null && aiCurrent.Kind != AiKind.Permission && ev.Kind != AiKind.Permission && !expanded)
            {
                aiQueue.Remove(ev);
                Present(ev);
                return true;
            }
            if (expanded && !hitRoot.IsMouseOver && !IsPinned) Collapse();   // AiPump runs when it has closed
            else RefreshAiCount();
            return true;
        }

        /// <summary>The tool stopped waiting, or AppHost timed it out: take it off the screen/queue.</summary>
        internal void DropAi(AiEvent ev)
        {
            aiQueue.Remove(ev);
            if (aiCurrent == ev) HideAi();
            else RefreshAiCount();
        }

        void AiPump()
        {
            if (aiCurrent != null || expanded || hiddenForFullscreen || aiQueue.Count == 0) return;
            var next = aiQueue[0];
            aiQueue.RemoveAt(0);
            Present(next);
        }

        // ---------------------------------------------------------------- card

        void Present(AiEvent ev)
        {
            aiCurrent = ev;
            aiExpandedText = false;
            aiGen++;
            bannerTimer.Stop();
            StopTicker();
            BuildAiContent();
            aiShown = true;
            aiCard.Visibility = Visibility.Visible;
            SetGlow(AiIcons.MainColor(ev.Source));
            StartGlow();
            BeginAnimation(BannerProperty, Anim.Spring(1, 0.5, 0.7));
            aiHideAt = ev.Kind == AiKind.Permission && AiCanApprove(ev) ? DateTime.MaxValue : DateTime.Now.AddSeconds(ev.Kind == AiKind.Done ? 8 : 12);
            if (aiTimer == null)
            {
                aiTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                aiTimer.Tick += (s, e) => AiTick();
            }
            aiTimer.Start();
            AiTick();
        }

        void AiTick()
        {
            if (aiCurrent == null) { aiTimer.Stop(); return; }
            if (aiCurrent.Kind == AiKind.Permission && aiClock != null && aiCurrent.Deadline > DateTime.MinValue)
            {
                var left = aiCurrent.Deadline - DateTime.Now;
                if (left < TimeSpan.Zero) left = TimeSpan.Zero;
                aiClock.Text = "还剩 " + (int)left.TotalMinutes + ":" + left.Seconds.ToString("00");
            }
            if (hitRoot.IsMouseOver && aiHideAt != DateTime.MaxValue) aiHideAt = DateTime.Now.AddSeconds(4);
            if (DateTime.Now >= aiHideAt) HideAi();
        }

        void HideAi()
        {
            if (aiCurrent == null) return;
            aiCurrent = null;
            aiTimer?.Stop();
            int gen = ++aiGen;
            BeginAnimation(BannerProperty, Anim.Spring(0, 0.42, 1.0).Then(() =>
            {
                if (gen != aiGen) return;
                aiShown = false;
                aiCard.Visibility = Visibility.Collapsed;
                aiCard.Children.Clear();
                glowSpin.BeginAnimation(RotateTransform.AngleProperty, null);
                UpdateShape();
                if (!expanded) StartTicker();
                AiPump();
            }));
        }

        /// <summary>
        /// The ring takes the tool's own colour (Claude's orange, ChatGPT's white): one hue flowing in
        /// brighter and fainter bands instead of the rainbow. null = back to the rainbow (reminders).
        /// </summary>
        void SetGlow(Color? main)
        {
            Brush b = rainbowGlow;
            if (main is Color c)
            {
                Color Mix(Color a, Color t, double k) => Color.FromArgb((byte)(a.A + (t.A - a.A) * k),
                    (byte)(a.R + (t.R - a.R) * k), (byte)(a.G + (t.G - a.G) * k), (byte)(a.B + (t.B - a.B) * k));
                var light = Mix(c, Colors.White, 0.55);
                var deep = Mix(c, Colors.Black, 0.25);
                var faint = Color.FromArgb(90, c.R, c.G, c.B);
                var g = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5), RelativeTransform = glowSpin };
                foreach (var (col, at) in new[] { (c, 0.0), (light, 0.17), (faint, 0.34), (deep, 0.5), (c, 0.67), (light, 0.84), (c, 1.0) })
                    g.GradientStops.Add(new GradientStop(col, at));
                b = g;
            }
            glowCore.Stroke = glowHalo.Stroke = b;
        }

        void Answer(string answer)
        {
            var ev = aiCurrent;
            if (ev == null) return;
            ev.Reply(answer);
            HideAi();
        }

        void RefreshAiCount()
        {
            if (aiCurrent == null || aiCard.Children.Count == 0) return;
            BuildAiContent();
            UpdateShape();
        }

        void BuildAiContent()
        {
            var ev = aiCurrent;
            aiCard.Children.Clear();
            aiClock = null;

            var bg = collapsedColor;
            bool lightBg = Luma(bg) > 0.6;
            var fg = lightBg ? Color.FromRgb(0x22, 0x22, 0x22) : Color.FromRgb(0xF4, 0xF4, 0xF4);
            var ink = new SolidColorBrush(fg);
            var sub = new SolidColorBrush(Color.FromArgb(0x99, fg.R, fg.G, fg.B));
            var well = new SolidColorBrush(Color.FromArgb((byte)(lightBg ? 0x16 : 0x1C), fg.R, fg.G, fg.B));
            double W = AiCardW;

            var sp = new StackPanel { Margin = new Thickness(16, horizontal && S.Edge == "top" ? 10 : 14, 16, horizontal && S.Edge == "bottom" ? 12 : 14) };

            // header (macOS notification style): [app tile] Claude · project            还剩 9:52
            var head = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 8) };
            var right = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(right, Dock.Right);
            if (aiQueue.Count > 0)
                right.Children.Add(new TextBlock { Text = "还有 " + aiQueue.Count + " 条", FontSize = 11, Foreground = sub, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            var clock = new TextBlock { FontSize = 11, Foreground = sub, VerticalAlignment = VerticalAlignment.Center, Text = ev.At.ToString("HH:mm") };
            if (ev.Kind == AiKind.Permission && AiCanApprove(ev)) aiClock = clock;
            right.Children.Add(clock);
            head.Children.Add(right);
            var left = new StackPanel { Orientation = Orientation.Horizontal };
            var official = AiIcons.Get(ev.Source, !lightBg);
            if (official != null)
                left.Children.Add(new Image { Source = official, Width = 18, Height = 18, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center });
            else left.Children.Add(new Border
            {
                Width = 18, Height = 18, CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 0, 7, 0),
                Background = new SolidColorBrush(ev.Source == "codex" ? CodexDot : ev.Source == "doubao" ? DoubaoDot : ClaudeDot), VerticalAlignment = VerticalAlignment.Center,
                Child = ev.Source == "doubao"
                    ? (UIElement)new TextBlock
                    {
                        Text = "豆", Foreground = Brushes.White, FontSize = 10.5, FontWeight = FontWeights.Bold,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    }
                    : ev.Source == "codex"
                    ? (UIElement)new TextBlock
                    {
                        Text = ">_", Foreground = Brushes.White, FontSize = 9, FontWeight = FontWeights.Bold,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    }
                    : new System.Windows.Shapes.Path   // Claude's spark: a six-point asterisk
                    {
                        Data = Geometry.Parse("M9,3.5 L9,14.5 M4.2,6.2 L13.8,11.8 M4.2,11.8 L13.8,6.2"), Stroke = Brushes.White,
                        StrokeThickness = 1.9, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                    },
            });
            left.Children.Add(new TextBlock
            {
                Text = ev.SourceName + (ev.Project.Length > 0 ? " · " + ev.Project : ""), FontSize = 11.5, Foreground = sub,
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            });
            head.Children.Add(left);
            sp.Children.Add(head);

            sp.Children.Add(new TextBlock { Text = ev.Title, FontSize = 13.5, Foreground = ink, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 5) });

            bool done = ev.Kind == AiKind.Done;
            var detail = new TextBlock
            {
                Text = ev.Detail, Foreground = ink, TextWrapping = TextWrapping.Wrap,
                FontSize = ev.Kind == AiKind.Permission ? 12 : 12.5,
                LineHeight = done ? 19 : double.NaN,
                FontFamily = ev.Kind == AiKind.Permission ? new FontFamily(UiFont.BaseUri, "Cascadia Mono, Consolas, " + UiFont.Source) : UiFont,
            };
            if (!done && ev.Kind != AiKind.Permission) detail.Foreground = sub;
            if (ev.Kind == AiKind.Permission)
            {
                detail.MaxHeight = 5 * 17;
                detail.TextTrimming = TextTrimming.CharacterEllipsis;
                sp.Children.Add(new Border { Background = well, CornerRadius = new CornerRadius(6), Padding = new Thickness(9, 6, 9, 7), Child = detail, Margin = new Thickness(0, 2, 0, 12), ToolTip = ev.Detail });
            }
            else if (done && aiExpandedText)
            {
                var scroll = new ScrollViewer
                {
                    Content = detail, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                    MaxHeight = AiCardMaxH - 110, Margin = new Thickness(0, 0, 0, 12), PanningMode = PanningMode.VerticalOnly,
                };
                sp.Children.Add(scroll);
            }
            else
            {
                detail.MaxHeight = done ? 3 * 19 : 4 * 18;
                detail.TextTrimming = TextTrimming.CharacterEllipsis;
                detail.Margin = new Thickness(0, 0, 0, 12);
                sp.Children.Add(detail);
            }

            // buttons: macOS alert style — equal-width rounded rectangles in one row, default action on the right
            var buttons = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(-3, 0, -3, 0) };
            var acc = AccentBrush.Color;
            var onAcc = Luma(acc) > 0.55 ? Color.FromRgb(0x24, 0x18, 0x00) : Colors.White;
            Border Btn(string text, Action click, bool primary = false)
            {
                Color rest = primary ? acc : Color.FromArgb((byte)(lightBg ? 0x17 : 0x24), fg.R, fg.G, fg.B);
                Color hover = primary ? LerpColor(acc, Colors.White, 0.14)
                                      : Color.FromArgb((byte)(lightBg ? 0x22 : 0x33), fg.R, fg.G, fg.B);
                Color press = primary ? LerpColor(acc, Colors.Black, 0.12) : Color.FromArgb((byte)(lightBg ? 0x2C : 0x42), fg.R, fg.G, fg.B);
                var brush = new SolidColorBrush(rest);
                var b = new Border
                {
                    Height = 28, CornerRadius = new CornerRadius(7), Margin = new Thickness(3, 0, 3, 0), Background = brush,
                    Cursor = Cursors.Hand,
                    Child = new TextBlock
                    {
                        Text = text, FontSize = 12.5, FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal,
                        Foreground = primary ? new SolidColorBrush(onAcc) : ink, TextTrimming = TextTrimming.CharacterEllipsis,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 1),
                    },
                };
                b.MouseEnter += (s, e) => brush.Color = hover;
                b.MouseLeave += (s, e) => brush.Color = rest;
                b.MouseLeftButtonDown += (s, e) => { brush.Color = press; e.Handled = true; };
                b.MouseLeftButtonUp += (s, e) => { e.Handled = true; brush.Color = hover; click(); };
                return b;
            }
            switch (ev.Kind)
            {
                case AiKind.Permission when AiCanApprove(ev):
                    var back = Btn("交给 " + ev.SourceName, () =>
                    {
                        if (ev.InApp) System.Threading.ThreadPool.QueueUserWorkItem(_ => (ev.Activate ?? Ai.CodexUi.Activate)());
                        Answer("");
                    });
                    back.ToolTip = "不在这里决定，交回 " + ev.SourceName + " 自己的确认框";
                    buttons.Children.Add(back);
                    buttons.Children.Add(Btn(ev.DenyLabel ?? "拒绝", () => Answer("deny")));
                    buttons.Children.Add(Btn(ev.AllowLabel ?? "允许", () => Answer("allow"), true));
                    break;
                case AiKind.Done:
                    buttons.Children.Add(Btn("复制", () => { try { Clipboard.SetText(ev.Detail); } catch { } HideAi(); }));
                    if (ev.Activate != null)
                        buttons.Children.Add(Btn("打开" + ev.SourceName, () => { var go = ev.Activate; System.Threading.ThreadPool.QueueUserWorkItem(_ => go()); HideAi(); }));
                    if (Directory.Exists(ev.Cwd))
                        buttons.Children.Add(Btn("打开文件夹", () => { try { Process.Start("explorer.exe", "\"" + ev.Cwd + "\""); } catch { } HideAi(); }));
                    if (ev.Detail.Length > 60 || ev.Detail.Contains("\n"))
                        buttons.Children.Add(Btn(aiExpandedText ? "收起" : "展开", () =>
                        {
                            aiExpandedText = !aiExpandedText;
                            aiHideAt = aiExpandedText ? DateTime.MaxValue : DateTime.Now.AddSeconds(6);
                            BuildAiContent();
                            UpdateShape();
                        }));
                    buttons.Children.Add(Btn("好", HideAi, true));
                    break;
                default:
                    buttons.Children.Add(Btn("好", HideAi, true));
                    break;
            }
            if (buttons.Children.Count == 1) { buttons.HorizontalAlignment = HorizontalAlignment.Right; buttons.Width = 96; }
            if (aiExpandedText) aiHideAt = DateTime.MaxValue;
            sp.Children.Add(buttons);

            sp.Width = W - 32;
            sp.Measure(new Size(W - 32, double.PositiveInfinity));
            double H = Math.Min(AiCardMaxH, sp.DesiredSize.Height + sp.Margin.Top + sp.Margin.Bottom);
            H = Math.Max(H, S.CollapsedHeight + 24);
            aiCard.Children.Add(sp);
            aiCard.Width = horizontal ? W : W;
            aiCard.Height = H;
            aiAlong = horizontal ? W : H;
            aiDepth = horizontal ? H : W;
        }
    }

    /// <summary>
    /// The tools' own official icons, read at run time from the apps installed on this PC (nothing is
    /// bundled with NotchTodo): Claude desktop's tile, and the ChatGPT/Codex app's mark. null = not installed.
    /// </summary>
    static class AiIcons
    {
        static readonly Dictionary<string, ImageSource> cache = new Dictionary<string, ImageSource>();

        public static ImageSource Get(string source, bool darkBackground)
        {
            string key = source + (darkBackground ? ":d" : ":l");
            if (cache.TryGetValue(key, out var img)) return img;
            try { img = Load(source, darkBackground); } catch { img = null; }
            cache[key] = img;
            return img;
        }

        static ImageSource Load(string source, bool dark)
        {
            if (source == "doubao")
            {
                var dir = Ai.DoubaoWatcher.InstallDir();
                if (dir == null) return null;
                var ico = System.IO.Path.Combine(dir, "icon.ico");
                return File.Exists(ico) ? Frame(ico) : PngOrNull(System.IO.Path.Combine(dir, "app", "SmallLogo.png"));
            }
            if (source == "codex")
            {
                var root = PackageRoot("OpenAI.Codex_");
                if (root == null) return null;
                var ico = System.IO.Path.Combine(root, "app", "resources", dark ? "chatgpt-app-dark.ico" : "chatgpt-app-light.ico");
                return File.Exists(ico) ? Frame(ico) : PngOrNull(System.IO.Path.Combine(root, "assets", "Square44x44Logo.targetsize-48_altform-" + (dark ? "unplated" : "lightunplated") + ".png"));
            }
            var claude = PackageRoot("Claude_");
            if (claude == null) return null;
            return PngOrNull(System.IO.Path.Combine(claude, "Assets", "Square44x44Logo.targetsize-48_altform-unplated.png"))
                ?? PngOrNull(System.IO.Path.Combine(claude, "Assets", "Square44x44Logo.png"));
        }

        static readonly Dictionary<string, Color?> mainColors = new Dictionary<string, Color?>();

        /// <summary>
        /// The icon's own colour: the average of its saturated pixels (Claude's orange spark tile), or, for a
        /// colourless logo, its brightest pixels (ChatGPT's white knot). null if there is no icon.
        /// </summary>
        public static Color? MainColor(string source)
        {
            if (mainColors.TryGetValue(source, out var c)) return c;
            c = null;
            try
            {
                if (Get(source, true) is System.Windows.Media.Imaging.BitmapSource bs)
                {
                    var conv = new System.Windows.Media.Imaging.FormatConvertedBitmap(bs, PixelFormats.Bgra32, null, 0);
                    int w = conv.PixelWidth, h = conv.PixelHeight;
                    var px = new byte[w * h * 4];
                    conv.CopyPixels(px, w * 4, 0);
                    var opaque = new List<(double r, double g, double b, double v)>();
                    var vivid = new List<(double r, double g, double b, double v)>();
                    for (int i = 0; i < px.Length; i += 4)
                    {
                        if (px[i + 3] < 160) continue;
                        double b = px[i] / 255.0, g = px[i + 1] / 255.0, r = px[i + 2] / 255.0;
                        double mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b));
                        var p = (r, g, b, mx);
                        opaque.Add(p);
                        if (mx > 0.3 && (mx - mn) / mx > 0.35) vivid.Add(p);
                    }
                    var pick = vivid.Count >= opaque.Count / 10 && vivid.Count > 0 ? vivid
                             : opaque.OrderByDescending(p => p.v).Take(Math.Max(1, opaque.Count / 2)).ToList();
                    if (pick.Count > 0)
                        c = Color.FromRgb((byte)(pick.Average(p => p.r) * 255), (byte)(pick.Average(p => p.g) * 255), (byte)(pick.Average(p => p.b) * 255));
                }
            }
            catch { c = null; }
            mainColors[source] = c;
            return c;
        }

        /// <summary>Install folder of an MSIX package (newest version) for the current user.</summary>
        static string PackageRoot(string prefix)
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages"))
            {
                if (k == null) return null;
                foreach (var name in k.GetSubKeyNames().Where(n => n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).OrderByDescending(n => n))
                    using (var p = k.OpenSubKey(name))
                        if (p?.GetValue("PackageRootFolder") is string dir && Directory.Exists(dir)) return dir;
            }
            return null;
        }

        static ImageSource PngOrNull(string file)
        {
            if (!File.Exists(file)) return null;
            var bi = new System.Windows.Media.Imaging.BitmapImage();
            bi.BeginInit();
            bi.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bi.UriSource = new Uri(file);
            bi.EndInit();
            bi.Freeze();
            return bi;
        }

        /// <summary>The 48 px (or nearest larger) frame of an .ico.</summary>
        static ImageSource Frame(string file)
        {
            using (var fs = File.OpenRead(file))
            {
                var dec = System.Windows.Media.Imaging.BitmapDecoder.Create(fs, System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                var f = dec.Frames.Where(x => x.PixelWidth >= 48).OrderBy(x => x.PixelWidth).FirstOrDefault() ?? dec.Frames.OrderByDescending(x => x.PixelWidth).First();
                f.Freeze();
                return f;
            }
        }
    }
}
