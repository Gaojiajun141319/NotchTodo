using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using NotchTodo.Core;

namespace NotchTodo.UI
{
    public sealed partial class NotchWindow
    {
        Updates updates;
        StackPanel activeContent;
        TodoRow updateRow;
        Border progress;
        internal bool CanRestart => EditingRow == null && !sheet.IsOpen && swipes == 0 &&
            pendingDeleted.Count == 0 && string.IsNullOrEmpty(draft) && (historyMode || string.IsNullOrEmpty(input.Text));

        internal void AttachUpdates(Updates service)
        {
            updates = service;
            updates.Changed += UpdateNotice;
            Closed += (_, __) => updates.Changed -= UpdateNotice;
            UpdateNotice();
        }

        // A sibling of listStack, never a member of the store, history or sync queue.
        void UpdateNotice()
        {
            var offer = updates.Offer;
            if (offer == null && updateRow == null) return;
            bool inserted = updateRow == null;
            if (offer == null)
            {
                activeContent.Children.Remove(updateRow);
                updateRow = null;
            }
            else
            {
                if (updateRow == null)
                {
                    updateRow = new TodoRow(this, new TodoItem { Text = "发现新版本", Created = DateTime.Now }, false, updates);
                    activeContent.Children.Insert(0, updateRow);
                    progress = new Border { Height = 2, Background = AccentBrush, CornerRadius = new CornerRadius(1) };
                    Grid.SetColumn(progress, 1);
                    Grid.SetRow(progress, 1);
                    progress.HorizontalAlignment = HorizontalAlignment.Left;
                    progress.VerticalAlignment = VerticalAlignment.Center;
                    updateRow.Fg.Children.Add(progress);
                    updateRow.Time.FontSize = Math.Max(10, Math.Round(S.FontSize * .73));
                }
                var row = updateRow;
                row.Text.Text = "发现新版本  ";
                row.Text.Inlines.Add(new Run("v" + offer.version) { Foreground = AccentBrush, FontWeight = FontWeights.Medium });
                row.Time.Text = updates.Busy ? "正在下载  " + updates.Percent + "%" :
                    updates.Status ?? "勾选更新  ·  左滑跳过此版本";
                var tc = TextBrush.Color;
                row.Time.Foreground = updates.Busy ? AccentBrush : new SolidColorBrush(Color.FromArgb(185, tc.R, tc.G, tc.B));
                if (row.Check.IsChecked != updates.Busy) row.Check.SetChecked(updates.Busy, false);
                row.IsHitTestVisible = !updates.Busy;
                progress.Width = updates.Busy ? Math.Max(0, Math.Min(100, ListWidth - 55 - row.Time.FontSize * 9)) *
                    updates.Percent / 100.0 : 0;
                if (updates.Busy && !inserted) return;
            }
            UpdateEmpty();
            RefreshHeight();
            if (!expanded && !yielded && !hiddenForFullscreen && !aiShown && Banner < .01 && IsLoaded)
                StartTicker();
        }

        bool ShouldAnnounce(bool advance, string mode)
        {
            if (!advance || updates?.Offer == null || updates.Busy || DateTime.UtcNow < updates.NextNotice
                || aiShown || yielded || hiddenForFullscreen || Banner > .01 || mode == "music" || (mode == "next" && S.NotchContent == "smart")) return false;
            updates.NextNotice = DateTime.UtcNow.AddHours(4);
            return true;
        }
    }
}