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
        static MediaPlayer player;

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

        public static void Show(TodoItem item, bool missed, AppSettings s)
        {
            string title = missed ? "⏰ 已错过的提醒" : "⏰ 待办提醒";
            string when = item.RemindAt.HasValue ? FormatWhen(item.RemindAt.Value) : "";
            bool silentSystem = s.ReminderSound != "system";

            if (toastOk)
            {
                try { ShowToast(item, title, when, silentSystem, s.ReminderIntervalMin); }
                catch (Exception ex) { Paths.Log(ex); toastOk = false; ShowBalloon(item, title, when); }
            }
            else ShowBalloon(item, title, when);

            if (s.ReminderSound == "custom") PlaySound(s.ReminderSoundFile);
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
                .AddButton(new ToastButton().SetContent($"{snoozeMin} 分钟后再提醒").AddArgument("btn", "snooze").AddArgument("bid", item.Id));
            if (silent) b.AddAudio(new ToastAudio { Silent = true });
            b.Show();
        }

        static void ShowBalloon(TodoItem item, string title, string when)
        {
            if (tray == null) return;
            balloonId = item.Id;
            tray.ShowBalloonTip(10000, title, item.Text + (when.Length > 0 ? "\n" + when : ""), WF.ToolTipIcon.Info);
        }

        /// <summary>Plays wav / mp3 / wma. Used for custom reminder sounds and the settings "试听" button.</summary>
        public static void PlaySound(string file)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(file) || !File.Exists(file)) { System.Media.SystemSounds.Asterisk.Play(); return; }
                player?.Close();
                player = new MediaPlayer();
                player.Open(new Uri(file, UriKind.Absolute));
                player.Play();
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
