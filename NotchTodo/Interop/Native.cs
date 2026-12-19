using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;

namespace NotchTodo.Interop
{
    static class Native
    {
        [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);

        /// <summary>
        /// Give idle memory back to Windows: compact the managed heap, then let the OS page out what
        /// isn't in use (it comes back as cheap soft faults on the next open; no visible effect).
        /// </summary>
        public static void TrimMemory()
        {
            try
            {
                System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(2, GCCollectionMode.Forced, true, true);
                GC.WaitForPendingFinalizers();
                using (var p = System.Diagnostics.Process.GetCurrentProcess())
                    SetProcessWorkingSetSize(p.Handle, (IntPtr)(-1), (IntPtr)(-1));
            }
            catch { }
        }

        const int GWL_EXSTYLE = -20;
        const int WS_EX_TOOLWINDOW = 0x00000080;
        static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOACTIVATE = 0x0010;
        const uint MONITOR_DEFAULTTONEAREST = 2;

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Auto)] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO mi);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr m, int type, out uint x, out uint y);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);

        public static System.Drawing.Point GetWindowPos(IntPtr hwnd)
        {
            GetWindowRect(hwnd, out var r);
            return new System.Drawing.Point(r.Left, r.Top);
        }

        public static System.Drawing.Size GetWindowSize(IntPtr hwnd)
        {
            GetWindowRect(hwnd, out var r);
            return new System.Drawing.Size(r.Right - r.Left, r.Bottom - r.Top);
        }

        public static void MakeToolWindow(IntPtr hwnd)
        {
            int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
            SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_TOOLWINDOW);
        }

        public static void MoveTopmost(IntPtr hwnd, int x, int y) =>
            SetWindowPos(hwnd, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);

        public static void KeepTopmost(IntPtr hwnd) =>
            SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);

        /// <summary>DPI scale of the monitor containing the point; falls back to the window's DPI (Win7).</summary>
        public static double MonitorScale(int x, int y, Visual fallback)
        {
            try
            {
                var m = MonitorFromPoint(new POINT { X = x, Y = y }, MONITOR_DEFAULTTONEAREST);
                if (GetDpiForMonitor(m, 0, out uint dx, out _) == 0 && dx > 0) return dx / 96.0;
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            return VisualTreeHelper.GetDpi(fallback).DpiScaleX;
        }

        /// <summary>True if the foreground window covers the whole monitor our window is on.</summary>
        public static bool IsFullscreenAppOn(IntPtr self)
        {
            var fg = GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == self) return false;
            var sb = new StringBuilder(64);
            GetClassName(fg, sb, sb.Capacity);
            var cls = sb.ToString();
            if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;

            var m = MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST);
            if (m != MonitorFromWindow(self, MONITOR_DEFAULTTONEAREST)) return false;
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            if (!GetMonitorInfo(m, ref mi) || !GetWindowRect(fg, out var r)) return false;
            return r.Left <= mi.rcMonitor.Left && r.Top <= mi.rcMonitor.Top
                && r.Right >= mi.rcMonitor.Right && r.Bottom >= mi.rcMonitor.Bottom;
        }

        /// <summary>Windows 10+ has built-in voice typing on Win+H.</summary>
        public static bool SupportsVoiceTyping => Environment.OSVersion.Version.Major >= 10;

        public static void PressWinH()
        {
            const byte VK_LWIN = 0x5B, VK_H = 0x48;
            const uint KEYUP = 0x0002;
            keybd_event(VK_LWIN, 0, 0, UIntPtr.Zero);
            keybd_event(VK_H, 0, 0, UIntPtr.Zero);
            Thread.Sleep(20);
            keybd_event(VK_H, 0, KEYUP, UIntPtr.Zero);
            keybd_event(VK_LWIN, 0, KEYUP, UIntPtr.Zero);
        }

        // ================================================================ getting out of other windows' way

        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);

        /// <summary>
        /// True if the foreground window (not ours, not the desktop/taskbar) visibly overlaps the given
        /// screen rectangle (physical px). Uses the DWM visible frame so invisible resize borders don't count.
        /// Returns null when the foreground belongs to this app, so the caller can keep its current state.
        /// </summary>
        public static bool? ForegroundOverlaps(IntPtr self, RECT area)
        {
            var fg = GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == self) return null;
            GetWindowThreadProcessId(fg, out uint pid);
            if (pid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id) return null;
            var sb = new StringBuilder(64);
            GetClassName(fg, sb, sb.Capacity);
            var cls = sb.ToString();
            if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "NotifyIconOverflowWindow"
                or "TopLevelWindowForOverflowXamlIsland" or "Windows.UI.Core.CoreWindow") return false;
            if (IsIconic(fg) || !IsWindowVisible(fg)) return false;
            RECT r;
            bool ok = false;
            try { ok = DwmGetWindowAttribute(fg, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out r, Marshal.SizeOf(typeof(RECT))) == 0; }
            catch { r = default; }
            if (!ok && !GetWindowRect(fg, out r)) return false;
            return r.Left < area.Right && r.Right > area.Left && r.Top < area.Bottom && r.Bottom > area.Top;
        }

        delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);

        /// <summary>
        /// Tells us (on the UI thread) when the foreground window changes, moves, is resized, maximised or
        /// minimised — so the notch reacts at once instead of on the next poll. Works on Windows 7+.
        /// </summary>
        public sealed class ForegroundWatcher : IDisposable
        {
            const uint EVENT_SYSTEM_FOREGROUND = 0x0003, EVENT_SYSTEM_MINIMIZEEND = 0x0017,
                       EVENT_OBJECT_LOCATIONCHANGE = 0x800B, WINEVENT_OUTOFCONTEXT = 0, WINEVENT_SKIPOWNPROCESS = 2;
            readonly WinEventProc proc;      // kept alive: the hook calls it from native code
            readonly IntPtr h1, h2;
            public event Action Changed;

            public ForegroundWatcher()
            {
                proc = (hook, ev, hwnd, obj, child, thread, time) =>
                {
                    if (ev == EVENT_OBJECT_LOCATIONCHANGE && (obj != 0 || child != 0 || hwnd != GetForegroundWindow())) return;
                    Changed?.Invoke();
                };
                h1 = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_MINIMIZEEND, IntPtr.Zero, proc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
                h2 = SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero, proc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
            }

            public void Dispose()
            {
                if (h1 != IntPtr.Zero) UnhookWinEvent(h1);
                if (h2 != IntPtr.Zero) UnhookWinEvent(h2);
            }
        }

        // ---- reserved strip (AppBar, the same mechanism the taskbar uses)

        [StructLayout(LayoutKind.Sequential)]
        struct APPBARDATA { public int cbSize; public IntPtr hWnd; public uint uCallbackMessage; public uint uEdge; public RECT rc; public IntPtr lParam; }
        [DllImport("shell32.dll")] static extern UIntPtr SHAppBarMessage(uint msg, ref APPBARDATA d);
        const uint ABM_NEW = 0, ABM_REMOVE = 1, ABM_QUERYPOS = 2, ABM_SETPOS = 3;
        public const uint AppBarCallback = 0x8000 + 0x51;   // WM_APP + n
        public const int ABN_POSCHANGED = 1;

        static uint EdgeCode(string edge) => edge == "left" ? 0u : edge == "right" ? 2u : edge == "bottom" ? 3u : 1u;

        public static bool AppBarRegister(IntPtr hwnd)
        {
            var d = new APPBARDATA { cbSize = Marshal.SizeOf(typeof(APPBARDATA)), hWnd = hwnd, uCallbackMessage = AppBarCallback };
            try { return SHAppBarMessage(ABM_NEW, ref d) != UIntPtr.Zero; } catch { return false; }
        }

        public static void AppBarRemove(IntPtr hwnd)
        {
            var d = new APPBARDATA { cbSize = Marshal.SizeOf(typeof(APPBARDATA)), hWnd = hwnd };
            try { SHAppBarMessage(ABM_REMOVE, ref d); } catch { }
        }

        /// <summary>Reserve a strip of the given thickness (physical px) along an edge of the monitor; returns the strip.</summary>
        public static RECT AppBarSetPos(IntPtr hwnd, string edge, System.Drawing.Rectangle monitor, int thickness)
        {
            var d = new APPBARDATA
            {
                cbSize = Marshal.SizeOf(typeof(APPBARDATA)), hWnd = hwnd, uEdge = EdgeCode(edge),
                rc = new RECT { Left = monitor.Left, Top = monitor.Top, Right = monitor.Right, Bottom = monitor.Bottom },
            };
            try
            {
                SHAppBarMessage(ABM_QUERYPOS, ref d);   // shifts rc past other app bars (e.g. a top taskbar)
                switch (edge)
                {
                    case "left": d.rc.Right = d.rc.Left + thickness; break;
                    case "right": d.rc.Left = d.rc.Right - thickness; break;
                    case "bottom": d.rc.Top = d.rc.Bottom - thickness; break;
                    default: d.rc.Bottom = d.rc.Top + thickness; break;
                }
                SHAppBarMessage(ABM_SETPOS, ref d);
            }
            catch { }
            return d.rc;
        }
    }
}
