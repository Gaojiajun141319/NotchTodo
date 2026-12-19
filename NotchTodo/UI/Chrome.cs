using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using WF = System.Windows.Forms;

namespace NotchTodo.UI
{
    /// <summary>DWM niceties that silently do nothing on systems that lack them (Windows 7 / early 10).</summary>
    static class WindowChrome2
    {
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        const int DWMWA_USE_IMMERSIVE_DARK_MODE_OLD = 19, DWMWA_USE_IMMERSIVE_DARK_MODE = 20, DWMWA_WINDOW_CORNER_PREFERENCE = 33;

        public static void SetDarkTitleBar(System.Windows.Window w, bool dark)
        {
            var h = new WindowInteropHelper(w).Handle;
            SetDark(h, dark);
        }

        public static void SetDark(IntPtr hwnd, bool dark)
        {
            if (hwnd == IntPtr.Zero || Environment.OSVersion.Version.Major < 10) return;
            int v = dark ? 1 : 0;
            try
            {
                if (DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref v, 4) != 0)
                    DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE_OLD, ref v, 4);
            }
            catch { }
        }

        /// <summary>Windows 11 rounded corners for popups (2 = round, 3 = small round).</summary>
        public static void SetRoundCorners(IntPtr hwnd, bool small = true)
        {
            if (hwnd == IntPtr.Zero || Environment.OSVersion.Version.Build < 22000) return;
            int v = small ? 3 : 2;
            try { DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref v, 4); } catch { }
        }
    }

    /// <summary>Tray right-click menu in the Windows 11 style: dark (or light) surface, roomy rows, rounded hover.</summary>
    static class TrayMenu
    {
        public static void Style(WF.ContextMenuStrip menu, bool dark)
        {
            var pal = new Palette(dark);
            menu.Renderer = new Renderer(pal);
            menu.BackColor = pal.Back;
            menu.ForeColor = pal.Text;
            menu.ShowImageMargin = true;
            menu.Padding = new WF.Padding(4, 6, 4, 6);
            // Fixed system font (every Windows has it), independent of the note's font setting.
            try { menu.Font = new Font("Microsoft YaHei UI", 9.5f); } catch { }
            foreach (WF.ToolStripItem it in menu.Items)
            {
                it.ForeColor = pal.Text;
                if (it is WF.ToolStripMenuItem mi) mi.Padding = new WF.Padding(2, 5, 12, 5);
            }
            if (menu.Tag as string != "styled")
            {
                menu.Tag = "styled";
                menu.Opening += (s, e) => WindowChrome2.SetRoundCorners(menu.Handle, false);
            }
        }

        sealed class Palette
        {
            public readonly Color Back, Text, Hover, Line, Border;
            public Palette(bool dark)
            {
                Back = dark ? Color.FromArgb(0x2B, 0x2B, 0x2B) : Color.FromArgb(0xF9, 0xF9, 0xF9);
                Text = dark ? Color.FromArgb(0xF2, 0xF2, 0xF2) : Color.FromArgb(0x1A, 0x1A, 0x1A);
                Hover = dark ? Color.FromArgb(0x3D, 0x3D, 0x3D) : Color.FromArgb(0xE8, 0xE8, 0xE8);
                Line = dark ? Color.FromArgb(0x45, 0x45, 0x45) : Color.FromArgb(0xE0, 0xE0, 0xE0);
                Border = dark ? Color.FromArgb(0x3A, 0x3A, 0x3A) : Color.FromArgb(0xD6, 0xD6, 0xD6);
            }
        }

        sealed class Renderer : WF.ToolStripProfessionalRenderer
        {
            readonly Palette p;
            public Renderer(Palette p) : base(new Colors(p)) { this.p = p; RoundedEdges = false; }

            protected override void OnRenderToolStripBackground(WF.ToolStripRenderEventArgs e)
            {
                using (var b = new SolidBrush(p.Back)) e.Graphics.FillRectangle(b, e.AffectedBounds);
            }

            protected override void OnRenderImageMargin(WF.ToolStripRenderEventArgs e) { /* same as background */ }

            protected override void OnRenderToolStripBorder(WF.ToolStripRenderEventArgs e)
            {
                // On Windows 11 DWM draws the rounded border; elsewhere a hairline.
                if (Environment.OSVersion.Version.Build >= 22000) return;
                using (var pen = new Pen(p.Border))
                    e.Graphics.DrawRectangle(pen, 0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
            }

            protected override void OnRenderMenuItemBackground(WF.ToolStripItemRenderEventArgs e)
            {
                if (!e.Item.Selected || !e.Item.Enabled) return;
                var r = new Rectangle(4, 1, e.Item.Width - 8, e.Item.Height - 2);
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = Rounded(r, 5))
                using (var b = new SolidBrush(p.Hover))
                    g.FillPath(b, path);
            }

            protected override void OnRenderItemText(WF.ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = e.Item.Enabled ? p.Text : Color.FromArgb(0x80, p.Text);
                // Microsoft YaHei carries extra space below its glyphs, so the text sits visibly high in the
                // row (and the menu looks tighter at the top than the bottom). Nudge it down to optical centre.
                var r = e.TextRectangle;
                r.Offset(0, (int)Math.Round(e.TextFont.Height * 0.25));
                e.TextRectangle = r;
                base.OnRenderItemText(e);
            }

            protected override void OnRenderSeparator(WF.ToolStripSeparatorRenderEventArgs e)
            {
                int y = e.Item.Height / 2;
                using (var pen = new Pen(p.Line))
                    e.Graphics.DrawLine(pen, 10, y, e.Item.Width - 10, y);
            }

            protected override void OnRenderItemCheck(WF.ToolStripItemImageRenderEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var r = e.ImageRectangle;
                float cx = r.Left + r.Width / 2f, cy = r.Top + r.Height / 2f;
                using (var pen = new Pen(p.Text, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawLines(pen, new[] { new PointF(cx - 5, cy), new PointF(cx - 1.5f, cy + 3.5f), new PointF(cx + 5, cy - 4) });
            }

            protected override void OnRenderArrow(WF.ToolStripArrowRenderEventArgs e)
            {
                e.ArrowColor = p.Text;
                base.OnRenderArrow(e);
            }

            static GraphicsPath Rounded(Rectangle r, int rad)
            {
                int d = rad * 2;
                var gp = new GraphicsPath();
                gp.AddArc(r.Left, r.Top, d, d, 180, 90);
                gp.AddArc(r.Right - d, r.Top, d, d, 270, 90);
                gp.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                gp.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
                gp.CloseFigure();
                return gp;
            }
        }

        sealed class Colors : WF.ProfessionalColorTable
        {
            readonly Palette p;
            public Colors(Palette p) { this.p = p; UseSystemColors = false; }
            public override Color ToolStripDropDownBackground => p.Back;
            public override Color ImageMarginGradientBegin => p.Back;
            public override Color ImageMarginGradientMiddle => p.Back;
            public override Color ImageMarginGradientEnd => p.Back;
            public override Color MenuBorder => p.Border;
            public override Color MenuItemBorder => p.Hover;
            public override Color MenuItemSelected => p.Hover;
            public override Color SeparatorDark => p.Line;
            public override Color SeparatorLight => p.Line;
            public override Color CheckBackground => p.Back;
            public override Color CheckSelectedBackground => p.Hover;
            public override Color CheckPressedBackground => p.Hover;
        }
    }
}
