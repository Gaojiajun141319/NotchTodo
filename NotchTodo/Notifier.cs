using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.WinUI.Notifications;
using NotchTodo.Core;
using WF = System.Windows.Forms;

namespace NotchTodo
{
    /// <summary>
    /// Reminder notifications.
    ///   Windows 10/11 : native toast with "完成" / "N 分钟后" buttons (CommunityToolkit).
    ///   Windows 7     : tray balloon; clicking it opens the note.
    /// All WinRT-touching code lives in NoInlining methods so Windows 7 never loads it.
    /// </summary>
    static class Notifier
    {
        /// <summary>(action, todoId) on the UI thread. action = "open" | "done" | "snooze".</summary>
        public static event Action<string, string> Activated;

        static bool toastOk;
        static WF.NotifyIcon tray;
        static string balloonId;

        public static void Init(Dispatcher ui, WF.NotifyIcon trayIcon)
        {
            tray = trayIcon;
            tray.BalloonTipClicked += (s, e) => { if (balloonId != null) Activated?.Invoke("open", balloonId); };
            if (Environment.OSVersion.Version.Major < 10) return;
            try { InitToast(ui); toastOk = true; }
            catch (Exception ex) { Paths.Log(ex); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void InitToast(Dispatcher ui)
        {
            ToastNotificationManagerCompat.OnActivated += e =>
            {
                var args = ToastArguments.Parse(e.Argument);
                string id = args.TryGetValue("bid", out var bid) ? bid : args.TryGetValue("id", out var tid) ? tid : null;
                string action = args.TryGetValue("btn", out var btn) ? btn : "open";
                ui.BeginInvoke(new Action(() => Activated?.Invoke(action, id)));
            };
        }

        public static void Show(TodoItem item, bool missed, AppSettings s, string place=null)
        {
            string title = place ?? (missed ? "⏰ 已错过的提醒" : "⏰ 待办提醒");
            string when = place!=null ? "地点提醒" : item.RemindAt.HasValue ? FormatWhen(item.RemindAt.Value) : "";
            bool silentSystem = s.ReminderSound != "system";

            if (toastOk)
            {
                try { ShowToast(item, title, when, silentSystem, s.ReminderIntervalMin); }
                catch (Exception ex) { Paths.Log(ex); toastOk = false; }
            }
            if (!toastOk)
            {
                if (silentSystem) ShowQuietCard(item, title, when);
                else ShowBalloon(item, title, when);
            }
            if (silentSystem) Chimes.Play(s, ai: false);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void ShowToast(TodoItem item, string title, string when, bool silent, int snoozeMin)
        {
            var b = new ToastContentBuilder()
                .AddArgument("id", item.Id)
                .AddText(title)
                .AddText(item.Text)
                .AddAttributionText(when)
                .AddButton(new ToastButton().SetContent("完成").AddArgument("btn", "done").AddArgument("bid", item.Id))
                .AddButton(new ToastButton().SetContent($"{snoozeMin} 分钟后再提醒").AddArgument("btn", when=="地点提醒"?"placeLater":"snooze").AddArgument("bid", item.Id));
            if (silent) b.AddAudio(new ToastAudio { Silent = true });
            b.Show();
        }

        static void ShowBalloon(TodoItem item, string title, string when)
        {
            if (tray == null) return;
            balloonId = item.Id;
            tray.ShowBalloonTip(10000, title, item.Text + (when.Length > 0 ? "\n" + when : ""), WF.ToolTipIcon.Info);
        }

        // WinForms balloons have no silent flag. Keep a clickable visual fallback without
        // a second system beep on Windows 7 and machines without native toast support.
        static System.Windows.Window quietCard;
        static void ShowQuietCard(TodoItem item, string title, string when)
        {
            try
            {
                quietCard?.Close();
                var area = System.Windows.SystemParameters.WorkArea;
                var body = new System.Windows.Controls.TextBlock {
                    Text = title + "    " + when + "\n" + item.Text, Foreground = Brushes.White,
                    TextWrapping = System.Windows.TextWrapping.Wrap, TextTrimming = System.Windows.TextTrimming.CharacterEllipsis,
                    FontSize = 14, LineHeight = 22, MaxHeight = 88, Margin = new System.Windows.Thickness(16)
                };
                var card = new System.Windows.Window {
                    WindowStyle = System.Windows.WindowStyle.None, ResizeMode = System.Windows.ResizeMode.NoResize,
                    ShowActivated = false, Topmost = true, ShowInTaskbar = false, Width = 332,
                    SizeToContent = System.Windows.SizeToContent.Height, Left = area.Right - 348,
                    Background = new SolidColorBrush(Color.FromRgb(36, 36, 40)), Content = body,
                    Cursor = System.Windows.Input.Cursors.Hand
                };
                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
                timer.Tick += (o, e) => card.Close();
                card.Loaded += (o, e) => card.Top = area.Bottom - card.ActualHeight - 16;
                card.MouseLeftButtonUp += (o, e) => { card.Close(); Activated?.Invoke("open", item.Id); };
                card.Closed += (o, e) => { timer.Stop(); if (quietCard == card) quietCard = null; };
                quietCard = card;
                card.Show();
                timer.Start();
            }
            catch (Exception ex) { Paths.Log(ex); }
        }

        static readonly string[] WeekNames = { "周日", "周一", "周二", "周三", "周四", "周五", "周六" };

        public static string FormatWhen(DateTime t)
        {
            var today = DateTime.Today;
            string day = t.Date == today ? "今天" : t.Date == today.AddDays(1) ? "明天"
                : t.Date == today.AddDays(2) ? "后天" : $"{t.Month}月{t.Day}日 {WeekNames[(int)t.DayOfWeek]}";
            return $"{day} {t:HH:mm}";
        }

        public static string WeekName(DateTime t) => WeekNames[(int)t.DayOfWeek];
    }
}
