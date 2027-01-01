using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using NotchTodo.Core;
using NotchTodo.Motion;
using NotchTodo.UI;
using WF = System.Windows.Forms;

namespace NotchTodo
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--apply-update") return UpdateSwap.Apply(args[1]);
            // Hook command for Claude Code / Codex — must stay fast and never show UI.
            if (args.Length >= 2 && args[0] == "--hook") return Ai.AiHookClient.Run(args[1]);

            // Build helper: NotchTodo.exe --gen-icon <out.ico> [out.png]
            if (args.Length >= 2 && args[0] == "--gen-icon")
            {
                IconArt.WriteIco(args[1]);
                if (args.Length >= 3) IconArt.WritePng(args[2], 256);
                return 0;
            }
            if (args.Length >= 2 && args[0] == "--self-test") return SelfTest.Run(args[1]);
            if (args.Length >= 2 && args[0] == "--tray-preview") { SelfTest.TrayPreview(args[1]); return 0; }
            // NotchTodo.exe --settings-preview <out.png> <dark|light> <page 0-5>
            if (args.Length >= 3 && args[0] == "--menu-preview") { SelfTest.MenuPreview(args[1], args[2] == "dark"); return 0; }
            if (args.Length >= 4 && args[0] == "--settings-preview") { SelfTest.SettingsPreview(args[1], args[2], int.Parse(args[3])); return 0; }

            // Uninstaller: take our hooks back out of Claude Code / Codex config (leaves everything else as is).
            if (args.Length >= 1 && args[0] == "--unhook")
            {
                try
                {
                    Paths.Init();
                    var s = AppSettings.Load();
                    s.AiEnabled = false;
                    Ai.AiHooks.Sync(s);
                }
                catch (Exception ex) { try { Paths.Log(ex); } catch { } }
                return 0;
            }

            using (var mutex = new Mutex(true, @"Local\NotchTodo.SingleInstance", out bool created))
            {
                if (!created) return 0;
                Paths.Init();
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.DispatcherUnhandledException += (s, e) => { Paths.Log(e.Exception); e.Handled = true; };
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Paths.Log(e.ExceptionObject as Exception);
                var host = new AppHost();
                app.Startup += (s, e) => { host.Start(); UpdateSwap.Signal(args); };
                app.Run();
                GC.KeepAlive(mutex);
            }
            return 0;
        }
    }

    sealed class AppHost
    {
        AppSettings settings;
        TodoStore store;
        NotchWindow window;
        PlaceBook places;
        WF.NotifyIcon tray;
        WF.ToolStripMenuItem autoStartItem;
        DispatcherTimer purgeTimer, reminderTimer, aiTimer;
        Ai.AiServer aiServer;
        Ai.DoubaoWatcher doubao;
        readonly System.Collections.Generic.List<Ai.AiEvent> aiPending = new System.Collections.Generic.List<Ai.AiEvent>();
        AboutWindow about;
        SettingsWindow settingsWin;
        Updates updates;

        public void Start()
        {
            settings = AppSettings.Load();
            store = new TodoStore();
            store.Load();
            places=new PlaceBook(store);
            places.Notify=(item,label)=>Notifier.Show(item,false,settings,label);
            places.Changed=()=>window?.RefreshReminderVisuals();
            store.Purge(settings.HistoryRetentionDays);
            updates = new Updates(new ReleaseSource(), Exit, () => window.CanRestart);
            ApplyMotionSetting();
            AutoStart.Apply(settings.AutoStart);

            CreateWindow();
            CreateTray();
            window?.ScheduleTrim(20);   // startup allocations are mostly garbage once the notch is up

            Notifier.Init(Application.Current.Dispatcher, tray);
            Notifier.Activated += OnNotificationAction;
            reminderTimer = new DispatcherTimer();
            reminderTimer.Tick += (s, e) => CheckReminders(false);
            CheckReminders(true);

            SyncAiHooks();
            Media.MusicCache.Apply(settings);
            if (settings.MusicEnabled) Media.Music.Start();
            aiServer = new Ai.AiServer(Application.Current.Dispatcher);
            aiServer.Received += OnAiEvent;
            aiServer.Start();
            aiTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            aiTimer.Tick += (s, e) => ExpireAi();

            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--preview-music") > 0)
                Media.Music.Fake = new Media.MusicInfo
                {
                    Title = "晴天", Artist = "周杰伦", Album = "叶惠美", App = "网易云音乐", Playing = true, HasTimeline = true,
                    Position = TimeSpan.FromSeconds(83), Duration = TimeSpan.FromSeconds(269), CanSeek = true,
                };
            // Dev aid for screenshots: NOTCH_FAKE_TITLE / _ARTIST / _ALBUM / _POS / _DUR (seconds) override the sample song.
            if (Media.Music.Fake is Media.MusicInfo fm)
            {
                string Env(string k) => Environment.GetEnvironmentVariable("NOTCH_FAKE_" + k);
                if (Env("TITLE") is string ft) fm.Title = ft;
                if (Env("ARTIST") is string fa) fm.Artist = fa;
                if (Env("ALBUM") is string fb) fm.Album = fb;
                if (double.TryParse(Env("POS"), out var fp)) fm.Position = TimeSpan.FromSeconds(fp);
                if (double.TryParse(Env("DUR"), out var fd)) fm.Duration = TimeSpan.FromSeconds(fd);
            }
            if (Media.Music.Fake != null && Environment.GetEnvironmentVariable("NOTCH_FAKE_COVER") is string fc && System.IO.File.Exists(fc))
            {
                var bi = new System.Windows.Media.Imaging.BitmapImage();
                bi.BeginInit(); bi.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; bi.UriSource = new Uri(fc); bi.DecodePixelWidth = 160; bi.EndInit(); bi.Freeze();
                Media.Music.Fake.Cover = bi;
            }
            // Dev aid: --preview-ai / --preview-ai-done  show a sample AI card.
            foreach (var flag in new[] { "--preview-ai", "--preview-ai-done", "--preview-ai-doubao", "--preview-ai-ask" })
                if (Array.IndexOf(Environment.GetCommandLineArgs(), flag) > 0)
                {
                    var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
                    t.Tick += (s, e) => { t.Stop(); window?.Preview(flag.Substring(10)); };
                    t.Start();
                }

            // Dev aid: NotchTodo.exe --preview-banner  plays the sample reminder drop-down once.
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--preview-banner") > 0)
            {
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
                t.Tick += (s, e) => { t.Stop(); window?.Preview("banner"); };
                t.Start();
            }

            purgeTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(1) };
            purgeTimer.Tick += (s, e) => store.Purge(settings.HistoryRetentionDays);
            purgeTimer.Start();

            SystemEvents.UserPreferenceChanged += (s, e) =>
            {
                if (e.Category == UserPreferenceCategory.General) RefreshTrayIcon();
            };
        }

        void ApplyMotionSetting()
        {
            Anim.Lean = settings.MotionLevel == "performance";
            Anim.Rich = settings.MotionLevel == "effects";
            // 效果优先 keeps motion on even if Windows' own animations are switched off.
            Anim.Speed = Anim.Lean || (!Anim.Rich && !SystemParameters.ClientAreaAnimation) ? 0 : 1;
            // 性能优先 draws on the CPU: no GPU surfaces, ~110 MB less memory (decoration is off there anyway).
            System.Windows.Media.RenderOptions.ProcessRenderMode = Anim.Lean
                ? System.Windows.Interop.RenderMode.SoftwareOnly : System.Windows.Interop.RenderMode.Default;
        }

        void CreateWindow()
        {
            window?.Close();
            window = new NotchWindow(settings, store);
            window.AttachUpdates(updates);
            window.RemindersChanged += () => CheckReminders(false);
            window.AiCanApprove = ev => AiPrefs(ev.Source).approve;
            window.Show();
            foreach (var ev in aiPending) window.ShowAi(ev);   // requests still waiting survive a rebuild
        }

        // ================================================================ reminders

        /// <summary>
        /// Fires every due reminder, then sleeps until the next one (re-checking at least once a minute,
        /// so clock changes and sleep/resume are noticed). A reminder more than 5 minutes late — e.g. the
        /// PC was off or asleep — is reported once as "已错过" instead of replaying all its repeats.
        /// </summary>
        void CheckReminders(bool startup)
        {
            reminderTimer.Stop();
            var now = DateTime.Now;
            bool changed = false;
            foreach (var it in store.PendingReminders.ToList())
            {
                var due = it.NextFire.Value;
                if (due > now) continue;
                changed = true;
                if (startup || now - due > TimeSpan.FromMinutes(5))
                {
                    it.RemindMissed = true;
                    it.RemindFired = it.RemindCount;
                    Notifier.Show(it, true, settings);
                }
                else
                {
                    it.RemindFired++;
                    Notifier.Show(it, false, settings);
                    window?.ShowReminder(it);
                }
            }
            if (changed)
            {
                store.Save();
                window?.RefreshReminderVisuals();
            }

            var next = store.PendingReminders.Select(i => i.NextFire.Value).DefaultIfEmpty(DateTime.MaxValue).Min();
            if (next == DateTime.MaxValue) return;
            var wait = next - DateTime.Now;
            double sec = Math.Max(0.5, Math.Min(60, wait.TotalSeconds));
            reminderTimer.Interval = TimeSpan.FromSeconds(sec);
            reminderTimer.Start();
        }

        // ================================================================ AI assistants

        void SyncAiHooks()
        {
            foreach (var err in Ai.AiHooks.Sync(settings)) Paths.Log(new Exception(err));
            UpdateDoubao();
        }

        (bool on, bool ask, bool done, bool approve) AiPrefs(string source)
        {
            var s = settings;
            return source == "codex" ? (s.AiCodex, s.AiCodexAsk, s.AiCodexDone, s.AiCodexApprove)
                 : source == "doubao" ? (s.AiDoubao, s.AiDoubaoAsk, s.AiDoubaoDone, s.AiDoubaoApprove)
                 : (s.AiClaude, s.AiClaudeAsk, s.AiClaudeDone, s.AiClaudeApprove);
        }

        /// <summary>豆包 has no hooks: watch its window while the setting is on.</summary>
        void UpdateDoubao()
        {
            if (settings.AiEnabled && settings.AiDoubao)
            {
                if (doubao == null) { doubao = new Ai.DoubaoWatcher(Application.Current.Dispatcher); doubao.Raised += OnAiEvent; }
                doubao.Start();
            }
            else doubao?.Stop();
        }

        /// <summary>A hook reported something: filter by the settings, then show it on the notch.</summary>
        void OnAiEvent(Ai.AiEvent ev)
        {
            var (on, wantAsk, wantDone, approve) = AiPrefs(ev.Source);
            on &= settings.AiEnabled;
            bool show = on && (ev.Kind == Ai.AiKind.Done ? wantDone : wantAsk);

            if (ev.Waits)   // permission request or question with options: answerable on the notch
            {
                if (!show || !approve || window == null)
                {
                    ev.Reply("");   // heads-up only: the tool asks as usual
                    if (ev.InApp) ev.Cancelled += () => window?.DropAi(ev);   // answered in Codex: drop ours
                }
                else
                {
                    ev.Deadline = DateTime.Now.AddMinutes(settings.AiWaitMinutes);
                    var inner = ev.Reply;
                    ev.Reply = a => { aiPending.Remove(ev); inner(a); };
                    ev.Cancelled += () => { aiPending.Remove(ev); window?.DropAi(ev); };
                    aiPending.Add(ev);
                    aiTimer.Start();
                }
            }
            if (!show || window == null) return;
            if (!window.ShowAi(ev)) { ev.Reply(""); return; }   // hidden (full-screen app): hand it back
            Chimes.Play(settings, ai: true);
        }

        void ExpireAi()
        {
            foreach (var ev in aiPending.Where(e => DateTime.Now >= e.Deadline).ToList())
            {
                ev.Reply("");
                window?.DropAi(ev);
            }
            if (aiPending.Count == 0) aiTimer.Stop();
        }

        void OnNotificationAction(string action, string id)
        {
            var item = id == null ? null : store.Find(id);
            if (action == "open" || item == null)
            {
                if (item != null) window?.RevealItem(item.Id); else window?.Reveal();
                return;
            }
            if (item.Done != null) return;
            if (action == "done")
            {
                window?.CompleteFromOutside(item);
                CheckReminders(false);
            }
            else if (action == "placeLater") places.Snooze(id,settings.ReminderIntervalMin);
            else if (action == "snooze")
            {
                int interval = item.RemindInterval > 0 ? item.RemindInterval : settings.ReminderIntervalMin;
                item.SetReminder(DateTime.Now.AddMinutes(interval), 1, interval);
                store.Save();
                window?.RefreshReminderVisuals();
                CheckReminders(false);
            }
        }

        void CreateTray()
        {
            tray = new WF.NotifyIcon { Text = "NotchTodo 刘海便签", Visible = true };
            RefreshTrayIcon();

            var menu = new WF.ContextMenuStrip();
            menu.Items.Add("常用地点与提醒…", null, (s,e)=>PlacesWindow.Open(settings.UiTheme=="dark"));
            menu.Items.Add("设置…", null, (s, e) => OpenSettings());
            menu.Items.Add("重新载入设置", null, (s, e) => Reload());
            autoStartItem = new WF.ToolStripMenuItem("开机自动启动") { Checked = settings.AutoStart, CheckOnClick = true };
            autoStartItem.CheckedChanged += (s, e) =>
            {
                settings.AutoStart = autoStartItem.Checked;
                AppSettings.Save(settings);
                AutoStart.Apply(settings.AutoStart);
            };
            menu.Items.Add(autoStartItem);
            menu.Items.Add(new WF.ToolStripSeparator());
            menu.Items.Add("检查更新…", null, async (s, e) => await updates.Check(true));
            menu.Items.Add("关于", null, (s, e) => ShowAbout());
            menu.Items.Add("退出", null, (s, e) => Exit());
            tray.ContextMenuStrip = menu;
            StyleTrayMenu();
        }

        void StyleTrayMenu()
        {
            if (tray?.ContextMenuStrip != null) TrayMenu.Style(tray.ContextMenuStrip, settings.UiTheme == "dark");
        }

        void RefreshTrayIcon()
        {
            if (tray == null) return;
            var old = tray.Icon;
            tray.Icon = TrayIconArt.Create(IsLightTaskbar());
            old?.Dispose();
        }

        /// <summary>Win10/11 light taskbar → black icon. Dark taskbar or Win7 → white icon.</summary>
        static bool IsLightTaskbar()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    return k?.GetValue("SystemUsesLightTheme") is int v && v == 1;
            }
            catch { return false; }
        }

        void OpenSettings()
        {
            if (settingsWin != null) { settingsWin.Activate(); return; }
            settingsWin = new SettingsWindow(settings, ApplySettings, updates);
            settingsWin.Closed += (s, e) => { settingsWin = null; window?.Preview(null); };
            settingsWin.Show();
            settingsWin.Activate();
        }

        /// <summary>
        /// Called (debounced) by the settings window after every change: save, rebuild the note, then show
        /// the state the change affects (open note, notch, reminder card, banner) so the user sees it live.
        /// </summary>
        void ApplySettings(string preview)
        {
            settings.Sanitize();
            AppSettings.Save(settings);
            AutoStart.Apply(settings.AutoStart);
            if (autoStartItem != null) autoStartItem.Checked = settings.AutoStart;
            ApplyMotionSetting();
            CreateWindow();
            StyleTrayMenu();
            CheckReminders(false);
            window?.ScheduleTrim(20);
            SyncAiHooks();
            Media.MusicCache.Apply(settings);
            if (settings.MusicEnabled) Media.Music.Start(); else Media.Music.Stop();
            if (preview != null)
            {
                var w = window;
                w.Dispatcher.BeginInvoke(new Action(() => { if (w == window) w.Preview(preview); }), DispatcherPriority.Loaded);
            }
        }

        void Reload()
        {
            settings = AppSettings.Load();
            autoStartItem.Checked = settings.AutoStart;
            ApplyMotionSetting();
            settingsWin?.Close();
            Media.MusicCache.Apply(settings);
            CreateWindow();
            StyleTrayMenu();
        }

        void ShowAbout()
        {
            if (about != null) { about.Activate(); return; }
            about = new AboutWindow(settings.UiTheme == "dark");
            about.Closed += (s, e) => about = null;
            about.Show();
            about.Activate();
        }

        void Exit()
        {
            reminderTimer?.Stop();
            Media.Music.Stop();
            doubao?.Stop();
            settingsWin?.Close();
            updates?.Dispose();
            PlacesWindow.Shutdown();
            places?.Dispose();
            tray.Visible = false;
            tray.Dispose();
            window?.Close();
            Application.Current.Shutdown();
        }
    }

    static class AutoStart
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Name = "NotchTodo";

        /// <summary>Builds run from bin\Debug|Release are never registered, so development doesn't touch the Run key.</summary>
        static bool IsDevBuild
        {
            get
            {
                var dir = AppDomain.CurrentDomain.BaseDirectory;
                return dir.IndexOf(@"\bin\Debug\", StringComparison.OrdinalIgnoreCase) >= 0
                    || dir.IndexOf(@"\bin\Release\", StringComparison.OrdinalIgnoreCase) >= 0;
            }
        }

        public static void Apply(bool on)
        {
            if (IsDevBuild) return;
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true) ?? Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    var exe = Process.GetCurrentProcess().MainModule.FileName;
                    if (on) k.SetValue(Name, "\"" + exe + "\"");
                    else k.DeleteValue(Name, false);
                }
            }
            catch (Exception ex) { Paths.Log(ex); }
        }
    }
}
