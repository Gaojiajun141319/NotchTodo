using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Threading;
using NotchTodo.Core;

namespace NotchTodo.Ai
{
    /// <summary>
    /// 豆包 desktop has no hooks, so we read its window through UI Automation (nothing is changed in 豆包):
    ///  · a reply finished = a new 「朗读」 button under the conversation after the user sent something
    ///    (工作 mode also shows 「已处理 N 秒」 while it runs and 「共用时 N 秒」 when done);
    ///  · it wants permission = its card with 「允许一次 / 拒绝」, which we can press for the user.
    /// Polls about once a second while 豆包 is running, every few seconds otherwise.
    /// </summary>
    sealed class DoubaoWatcher
    {
        const string Proc = "Doubao";
        // Button names are matched loosely (UiWords): 朗读 / 已处理 N 秒 / 共用时 N 秒 / 允许一次 / 拒绝 and look-alikes.

        readonly Dispatcher ui;
        public event Action<AiEvent> Raised;
        Thread thread;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        volatile bool running;

        public DoubaoWatcher(Dispatcher ui) { this.ui = ui; }

        /// <summary>豆包 desktop is installed (or running) on this PC.</summary>
        public static bool Installed
        {
            get
            {
                if (InstallDir() != null) return true;
                try { var p = Process.GetProcessesByName(Proc); foreach (var x in p) x.Dispose(); return p.Length > 0; } catch { return false; }
            }
        }

        /// <summary>Folder holding 豆包's icon.ico (from its uninstall entry).</summary>
        public static string InstallDir()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Doubao"))
                {
                    var icon = (k?.GetValue("DisplayIcon") as string)?.Trim('"');
                    if (!string.IsNullOrEmpty(icon) && System.IO.File.Exists(icon)) return System.IO.Path.GetDirectoryName(icon);
                }
            }
            catch { }
            return null;
        }

        public void Start()
        {
            if (running) return;
            running = true;
            thread = new Thread(Loop) { IsBackground = true, Name = "NotchTodo.Doubao", Priority = ThreadPriority.BelowNormal };
            thread.Start();
        }

        public void Stop()
        {
            if (!running) return;
            running = false;
            wake.Set();
        }

        void Loop()
        {
            DateTime lastError = DateTime.MinValue;
            while (running)
            {
                int wait = 3000;
                try { wait = Poll(); }
                catch (Exception ex)
                {
                    if (DateTime.Now - lastError > TimeSpan.FromMinutes(10)) { lastError = DateTime.Now; Paths.Log(ex); }
                }
                wake.WaitOne(wait);
            }
            Reset();
        }

        // ------------------------------------------------------------------ state (watcher thread only)

        string lastTitle;
        int lastReads = -1;
        bool lastSend, armed;
        DateTime armedAt;
        AiEvent card;
        int cardAnswered;

        void Reset()
        {
            lastTitle = null; lastReads = -1; lastSend = armed = false;
            DropCard();
        }

        void DropCard()
        {
            var c = card;
            card = null;
            if (c != null && Interlocked.Exchange(ref cardAnswered, 1) == 0) ui.BeginInvoke(new Action(c.RaiseCancelled));
        }

        int Poll()
        {
            var pids = Pids();
            if (pids.Count == 0) { Reset(); return 4000; }
            var win = MainWindow(pids);
            if (win == null) return 2000;

            string title = StripTitle(Safe(() => win.Current.Name));
            var names = new List<string>();
            bool send = false;
            var cr = new CacheRequest { AutomationElementMode = AutomationElementMode.None, TreeScope = TreeScope.Element };
            cr.Add(AutomationElement.NameProperty);
            cr.Add(AutomationElement.AutomationIdProperty);
            using (cr.Activate())
            {
                foreach (AutomationElement b in win.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)))
                {
                    // 豆包 re-renders constantly; an element can vanish between the search and the read.
                    string n, id;
                    try { n = (b.Cached.Name ?? "").Trim(); id = b.Cached.AutomationId; }
                    catch (ElementNotAvailableException) { continue; }
                    catch (COMException) { continue; }
                    names.Add(n);
                    if (UiWords.IsSend(n, id)) send = true;
                }
            }
            int reads = names.Count(UiWords.IsReadAloud);
            bool busy = names.Any(UiWords.IsBusy);
            // Cheap check on every poll; the card's structure (allow + deny side by side) is verified only then.
            bool asking = names.Any(n => UiWords.AllowRank(n) >= 2) && names.Any(UiWords.IsDismiss) && FindCard(win).allow != null;
            bool front = Foreground(pids);
            var now = DateTime.Now;

            // Another conversation opened: start counting afresh. A brand-new chat is renamed after the first
            // message ("新对话" → "笑话"); that is still the same conversation, and every 朗读 in it is new.
            if (lastTitle != null && title != lastTitle)
            {
                bool fresh = lastTitle.Length == 0 || lastTitle == "豆包" || lastTitle == "新对话";
                if (!(fresh && armed)) armed = false;
                lastReads = fresh ? 0 : reads;
            }
            if (lastReads < 0) lastReads = reads;

            if ((lastSend && !send) || busy) { armed = true; armedAt = now; }   // the user sent something / it's working
            if (armed && now - armedAt > TimeSpan.FromHours(1)) armed = false;

            if (armed && !busy && !asking && reads > lastReads)
            {
                armed = false;
                if (!front) Emit(new AiEvent
                {
                    Source = "doubao", Kind = AiKind.Done, Project = title, Title = "回答好了",
                    Detail = LastReply(win) is string r && r.Length > 0 ? r : "「" + title + "」有新回答了",
                    Activate = () => Activate(),
                });
            }
            lastReads = reads;
            lastSend = send;

            if (asking)
            {
                // Only when the user isn't looking at 豆包; raised later if they switch away while it waits.
                if (card == null && !front)
                {
                    var (question, command, heading) = CardText(win);
                    var found = FindCard(win);
                    string allowName = found.allow == null ? "" : NameOf(found.allow), denyName = found.deny == null ? "" : NameOf(found.deny);
                    bool classic = UiWords.AllowRank(allowName) == 3 && UiWords.IsDeny(denyName);   // 允许一次 | 拒绝
                    var ev = new AiEvent
                    {
                        Source = "doubao", Kind = AiKind.Permission, Project = title, InApp = true,
                        Title = classic ? "想获得权限" : heading.Length > 0 ? heading : "需要你处理",
                        AllowLabel = classic ? null : UiWords.Label(allowName),
                        DenyLabel = classic ? null : UiWords.Label(denyName),
                        Detail = string.Join("\n", new[] { question, command }.Where(s => !string.IsNullOrEmpty(s))),
                        Activate = () => Activate(),
                    };
                    if (ev.Detail.Length == 0) ev.Detail = "豆包在等你确认";
                    cardAnswered = 0;
                    ev.Reply = answer =>
                    {
                        if (string.IsNullOrEmpty(answer)) return;            // hand back: the card in 豆包 just stays
                        if (Interlocked.Exchange(ref cardAnswered, 1) == 1) return;
                        ThreadPool.QueueUserWorkItem(_ => { if (!Press(answer == "allow")) Activate(); });
                    };
                    card = ev;
                    Emit(ev);
                }
            }
            else if (card != null) DropCard();   // answered in 豆包 (or by us)

            lastTitle = title;
            return armed || asking ? 700 : 1200;
        }

        void Emit(AiEvent ev) => ui.BeginInvoke(new Action(() => Raised?.Invoke(ev)));

        // ------------------------------------------------------------------ reading the window

        static HashSet<int> Pids()
        {
            try
            {
                var ps = Process.GetProcessesByName(Proc);
                var set = new HashSet<int>(ps.Select(p => p.Id));
                foreach (var p in ps) p.Dispose();
                return set;
            }
            catch { return new HashSet<int>(); }
        }

        /// <summary>The 豆包 chat window ("… - 豆包"); the biggest one if there are several.</summary>
        static AutomationElement MainWindow(HashSet<int> pids)
        {
            AutomationElement best = null; double area = 0;
            var cond = new PropertyCondition(AutomationElement.ClassNameProperty, "Chrome_WidgetWin_1");
            foreach (AutomationElement w in AutomationElement.RootElement.FindAll(TreeScope.Children, cond))
            {
                try
                {
                    if (!pids.Contains(w.Current.ProcessId)) continue;
                    string n = w.Current.Name ?? "";
                    if (n != "豆包" && !n.EndsWith(" - 豆包")) continue;
                    var r = w.Current.BoundingRectangle;
                    double a = r.IsEmpty ? 1 : Math.Max(1, r.Width * r.Height);
                    if (a > area) { area = a; best = w; }
                }
                catch { }
            }
            return best;
        }

        static string StripTitle(string n)
        {
            n = n ?? "";
            if (n.EndsWith(" - 豆包")) n = n.Substring(0, n.Length - 5);
            return n == "豆包" ? "" : n.Trim();
        }

        static readonly Regex TimeStamp = new Regex(@"^((今天|昨天|前天)\s*)?\d{1,2}:\d{2}$|^\d{1,4}[/-]\d{1,2}[/-]\d{1,2}");

        /// <summary>
        /// Text of the newest reply: everything between the last 「朗读」 and what comes before the answer
        /// (「共用时 …」 in 工作 mode, the message time otherwise). List items read as "• …".
        /// </summary>
        static string LastReply(AutomationElement win)
        {
            try
            {
                var cr = new CacheRequest { AutomationElementMode = AutomationElementMode.None, TreeScope = TreeScope.Element };
                cr.Add(AutomationElement.NameProperty);
                cr.Add(AutomationElement.ControlTypeProperty);
                AutomationElement[] all;
                using (cr.Activate()) all = win.FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>().ToArray();
                var items = all.Select(e =>
                {
                    try { return (type: e.Cached.ControlType, name: (e.Cached.Name ?? "").Trim()); }
                    catch { return (type: ControlType.Custom, name: ""); }   // vanished while reading
                }).ToArray();
                int end = Array.FindLastIndex(items, x => x.type == ControlType.Button && UiWords.IsReadAloud(x.name));
                if (end < 0) return null;
                int start = end;
                for (int i = end - 1; i >= 0 && end - i < 1500; i--)
                {
                    var x = items[i];
                    if (x.type == ControlType.Button && (UiWords.IsTook(x.name) || UiWords.IsBusy(x.name) || UiWords.IsReadAloud(x.name))) break;
                    if (x.type == ControlType.Text && TimeStamp.IsMatch(x.name)) break;
                    start = i;
                }
                var sb = new StringBuilder();
                string item = null;
                for (int i = start; i < end && sb.Length < 3000; i++)
                {
                    var x = items[i];
                    if (x.name.Length == 0) continue;
                    if (x.type == ControlType.ListItem) { item = x.name; sb.Append(sb.Length > 0 ? "\n" : "").Append("• ").Append(x.name); continue; }
                    if (x.type != ControlType.Text) continue;
                    if (item != null && item.Contains(x.name)) continue;   // a piece of the list item just written
                    item = null;
                    sb.Append(sb.Length > 0 ? "\n" : "").Append(x.name);
                }
                return Regex.Replace(sb.ToString(), @"\n{3,}", "\n\n").Trim();
            }
            catch { return null; }
        }

        static readonly Condition ButtonCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);

        static string NameOf(AutomationElement e) { try { return (e.Current.Name ?? "").Trim(); } catch { return ""; } }

        /// <summary>
        /// 豆包's permission card: an allow-type button (narrowest grant first: 允许一次 over 本次对话允许) with a
        /// deny-type button close by in the same block — so the "全部允许" mode switch under the input box,
        /// or a chat message saying "允许", never counts. Also returns the card element (its name is the question).
        /// </summary>
        static (AutomationElement allow, AutomationElement deny, AutomationElement box) FindCard(AutomationElement win)
        {
            try
            {
                var buttons = win.FindAll(TreeScope.Descendants, ButtonCond).Cast<AutomationElement>()
                    .Select(b => (el: b, rank: UiWords.AllowRank(NameOf(b)))).Where(x => x.rank > 0)
                    .OrderByDescending(x => x.rank).ToList();
                foreach (var (allow, rank) in buttons)
                {
                    var p = TreeWalker.ControlViewWalker.GetParent(allow);
                    AutomationElement box = null;
                    for (int up = 0; up < 4 && p != null && !Automation.Compare(p, win); up++, p = TreeWalker.ControlViewWalker.GetParent(p))
                    {
                        AutomationElement deny = null;
                        foreach (AutomationElement b in p.FindAll(TreeScope.Descendants, ButtonCond))
                            if (UiWords.IsDismiss(NameOf(b))) { deny = b; break; }
                        if (deny == null) continue;
                        // The card itself: the nearest Window-type block around both (豆包 draws it as one).
                        for (var q = p; q != null && !Automation.Compare(q, win); q = TreeWalker.ControlViewWalker.GetParent(q))
                            if (q.Current.ControlType == ControlType.Window) { box = q; break; }
                        return (allow, deny, box ?? p);
                    }
                }
            }
            catch { }
            return (null, null, null);
        }

        /// <summary>The permission card's question ("需要在 H:\ 盘…，允许吗？") and the command it wants to run.</summary>
        static (string question, string command, string heading) CardText(AutomationElement win)
        {
            try
            {
                var box = FindCard(win).box;
                if (box == null) return ("", "", "");
                string q = box.Current.ControlType == ControlType.Window ? NameOf(box) : "";
                var texts = box.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text))
                    .Cast<AutomationElement>().Select(NameOf).Where(t => t.Length > 0).ToList();
                if (q.Length == 0) q = texts.FirstOrDefault(t => t.EndsWith("？") || t.EndsWith("?")) ?? "";
                string cmd = texts.Where(t => t != q && !q.Contains(t) && UiWords.AllowRank(t) == 0 && !UiWords.IsDismiss(t))
                                  .OrderByDescending(t => t.Length).FirstOrDefault() ?? "";
                // A short caption at the top of the card ("请求协助" / "终端").
                string heading = texts.FirstOrDefault(t => t != q && t.Length <= 8 && UiWords.AllowRank(t) == 0 && !UiWords.IsDismiss(t)) ?? "";
                if (cmd == heading || cmd.Length < 8) cmd = "";
                return (q, cmd, heading == "终端" ? "" : heading);
            }
            catch { return ("", "", ""); }
        }

        static string Safe(Func<string> f) { try { return f(); } catch { return ""; } }

        // ------------------------------------------------------------------ acting

        /// <summary>Press 允许一次 / 拒绝 on 豆包's card.</summary>
        public static bool Press(bool allow)
        {
            for (int i = 0; i < 6; i++)
            {
                try
                {
                    var win = MainWindow(Pids());
                    var card = win == null ? default : FindCard(win);
                    var b = allow ? card.allow : card.deny;
                    if (b != null && b.TryGetCurrentPattern(InvokePattern.Pattern, out var p)) { ((InvokePattern)p).Invoke(); return true; }
                }
                catch (Exception ex) { Paths.Log(ex); }
                Thread.Sleep(300);
            }
            return false;
        }

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);

        static bool Foreground(HashSet<int> pids)
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out int pid);
            return pids.Contains(pid);
        }

        /// <summary>Bring the 豆包 window to the front.</summary>
        public static void Activate()
        {
            try
            {
                var w = MainWindow(Pids());
                var h = w == null ? IntPtr.Zero : new IntPtr(w.Current.NativeWindowHandle);
                if (h == IntPtr.Zero) return;
                if (IsIconic(h)) ShowWindow(h, 9);
                SetForegroundWindow(h);
            }
            catch (Exception ex) { Paths.Log(ex); }
        }
    }
}
