using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using NotchTodo.Core;

namespace NotchTodo.Ai
{
    /// <summary>
    /// The Codex desktop app asks for extra access inside its own chat ("允许 ChatGPT 编辑 … 吗？  拒绝 | 允许一次").
    /// No hook can answer that card, so we find its buttons through UI Automation and press them for the user.
    /// All calls block (tens of ms); run them off the UI thread.
    /// </summary>
    static class CodexUi
    {
        static readonly string[] Procs = { "ChatGPT", "Codex" };

        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);

        internal static AutomationElement[] Windows()
        {
            var pids = Procs.SelectMany(n => { try { return Process.GetProcessesByName(n); } catch { return new Process[0]; } })
                            .Select(p => p.Id).ToArray();
            if (pids.Length == 0) return new AutomationElement[0];
            Condition pid = pids.Length == 1
                ? (Condition)new PropertyCondition(AutomationElement.ProcessIdProperty, pids[0])
                : new OrCondition(pids.Select(id => (Condition)new PropertyCondition(AutomationElement.ProcessIdProperty, id)).ToArray());
            var cond = new AndCondition(pid, new PropertyCondition(AutomationElement.ClassNameProperty, "Chrome_WidgetWin_1"));
            return AutomationElement.RootElement.FindAll(TreeScope.Children, cond).Cast<AutomationElement>().ToArray();
        }

        /// <summary>The bottom-most permission card's buttons: (allow, deny), or nulls when no card is showing.</summary>
        static (AutomationElement allow, AutomationElement deny) FindCard()
        {
            var btn = new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                                       new PropertyCondition(AutomationElement.IsEnabledProperty, true));
            // Names are matched loosely (UiWords), so a reworded "允许一次" still works; the narrowest grant wins
            // ("允许一次" over "本次对话允许" / "始终允许"), then the bottom-most (newest) card.
            AutomationElement allow = null, deny = null; double bestY = double.MinValue; int bestRank = 0;
            foreach (var w in Windows())
            {
                var all = w.FindAll(TreeScope.Descendants, btn).Cast<AutomationElement>().ToArray();
                foreach (var a in all)
                {
                    string an = Name(a);
                    int rank = UiWords.IsGrant(an) ? UiWords.AllowRank(an) : 0;   // Codex cards grant access; a plain 确定 / 继续 is something else
                    if (rank == 0 || rank < bestRank) continue;
                    try { if (a.Current.IsOffscreen) continue; } catch { continue; }
                    // Its siblings must be the card's other buttons, so a chat titled "允许一次…" can never match.
                    var parent = TreeWalker.ControlViewWalker.GetParent(a);
                    if (parent == null) continue;
                    AutomationElement d = null; bool menu = false;
                    foreach (AutomationElement s in parent.FindAll(TreeScope.Children, btn))
                    {
                        string sn = Name(s);
                        if (UiWords.IsDismiss(sn)) d = s;
                        else if (UiWords.IsApprovalMenu(sn)) menu = true;
                    }
                    if (d == null && !menu) continue;
                    double y = a.Current.BoundingRectangle.Y;
                    if (rank > bestRank || y > bestY) { bestRank = rank; bestY = y; allow = a; deny = d; }
                }
            }
            return (allow, deny);
        }

        static string Name(AutomationElement e) { try { return (e.Current.Name ?? "").Trim(); } catch { return ""; } }

        public static bool CardShowing()
        {
            try { return FindCard().allow != null; } catch { return false; }
        }

        /// <summary>Press 允许一次 / 拒绝 on the card. Waits up to <paramref name="waitMs"/> for it to appear.</summary>
        public static bool Press(bool allow, int waitMs = 4000)
        {
            var until = DateTime.Now.AddMilliseconds(waitMs);
            do
            {
                try
                {
                    var (a, d) = FindCard();
                    var target = allow ? a : d;
                    if (target != null && target.TryGetCurrentPattern(InvokePattern.Pattern, out var p))
                    {
                        ((InvokePattern)p).Invoke();
                        return true;
                    }
                }
                catch (Exception ex) { Paths.Log(ex); }
                Thread.Sleep(300);
            } while (DateTime.Now < until);
            return false;
        }

        /// <summary>Bring the Codex window to the front so the user can answer there.</summary>
        public static void Activate()
        {
            try
            {
                foreach (var w in Windows())
                {
                    var h = new IntPtr(w.Current.NativeWindowHandle);
                    if (h == IntPtr.Zero) continue;
                    if (IsIconic(h)) ShowWindow(h, 9);
                    SetForegroundWindow(h);
                    return;
                }
            }
            catch (Exception ex) { Paths.Log(ex); }
        }
    }
}
