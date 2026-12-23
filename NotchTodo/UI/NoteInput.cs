using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace NotchTodo.UI
{
    internal static class NoteInput
    {
        // Both the cloud document and WPF count UTF-16 code units.
        internal const int Limit = 4096;

        internal static void Configure(TextBox box)
        {
            // WPF otherwise strips everything from the first line break on paste,
            // even when TextWrapping is enabled. Submission stays in PreviewKeyDown.
            box.AcceptsReturn = true;
            box.MaxLength = Limit;
            DataObject.AddPastingHandler(box, OnPaste);
        }

        internal static bool HasBreak(string text) => text != null &&
            (text.Contains("\n") || text.Contains("\r") || text.Contains("\u2028") || text.Contains("\u2029"));

        internal static string SingleLine(string text) =>
            text.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ')
                .Replace('\u2028', ' ').Replace('\u2029', ' ');

        static void OnPaste(object sender, DataObjectPastingEventArgs e)
        {
            var box = (TextBox)sender;
            var data = e.DataObject;
            var text = data.GetData(DataFormats.UnicodeText) as string ?? data.GetData(DataFormats.Text) as string;
            if (text == null) return;
            // Keep WPF's native paste, selection replacement and undo. Reject a
            // partial paste instead of silently dropping the end of a long note.
            if (Fits(box, text.Length)) return;
            e.CancelCommand();
            var tip = new ToolTip { PlacementTarget = box, Content = "粘贴后超过 4096 字符，未粘贴。请分段记下。" };
            tip.IsOpen = true;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            timer.Tick += (_, __) => { timer.Stop(); tip.IsOpen = false; };
            timer.Start();
        }

        internal static bool Fits(TextBox box, int length) =>
            length <= Limit - (box.Text.Length - box.SelectionLength);

        internal static void Enter(TextBox box, bool newLine, Action submit)
        {
            if (!newLine) { submit(); return; }
            if (!Fits(box, Environment.NewLine.Length)) return;
            int start = box.SelectionStart;
            box.SelectedText = Environment.NewLine;
            box.Select(start + Environment.NewLine.Length, 0);
        }
    }
}