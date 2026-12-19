using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace NotchTodo.Core
{
    [DataContract]
    public sealed class TodoItem
    {
        [DataMember(Order = 0)] public string Id;
        [DataMember(Order = 1)] public string Text;
        [DataMember(Order = 2)] public DateTime Created;
        [DataMember(Order = 3)] public DateTime? Done;

        // ---- Reminder (null RemindAt = plain todo) ----
        [DataMember(Order = 4, EmitDefaultValue = false)] public DateTime? RemindAt;
        /// <summary>How many times to notify in total (first + repeats).</summary>
        [DataMember(Order = 5, EmitDefaultValue = false)] public int RemindCount;
        /// <summary>Minutes between repeats.</summary>
        [DataMember(Order = 6, EmitDefaultValue = false)] public int RemindInterval;
        /// <summary>How many notifications have already been shown.</summary>
        [DataMember(Order = 7, EmitDefaultValue = false)] public int RemindFired;
        /// <summary>The reminder fired while the app was not running (or the PC was asleep).</summary>
        [DataMember(Order = 8, EmitDefaultValue = false)] public bool RemindMissed;

        public bool HasReminder => RemindAt.HasValue;

        /// <summary>When the next notification is due, or null if all have been shown.</summary>
        public DateTime? NextFire =>
            RemindAt.HasValue && RemindFired < Math.Max(1, RemindCount)
                ? RemindAt.Value.AddMinutes(RemindFired * Math.Max(1, RemindInterval))
                : (DateTime?)null;

        public void SetReminder(DateTime at, int count, int interval)
        {
            RemindAt = at;
            RemindCount = Math.Max(1, count);
            RemindInterval = Math.Max(1, interval);
            RemindFired = 0;
            RemindMissed = false;
        }

        /// <summary>
        /// For a todo brought back (unticked from history, or a delete undone): silently skip every
        /// notification whose time has already passed, so it never reports "已错过". Repeats still in
        /// the future stay scheduled. Returns true if anything changed.
        /// </summary>
        public bool SkipPastReminders(DateTime now)
        {
            if (!RemindAt.HasValue) return false;
            bool changed = RemindMissed;
            RemindMissed = false;
            while (NextFire is DateTime due && due <= now) { RemindFired++; changed = true; }
            return changed;
        }

        public void ClearReminder()
        {
            RemindAt = null;
            RemindCount = RemindInterval = RemindFired = 0;
            RemindMissed = false;
        }
    }

    [DataContract]
    public sealed class TodoData
    {
        [DataMember] public List<TodoItem> Items = new List<TodoItem>();

        [OnDeserializing]
        void OnDeserializing(StreamingContext c) => Items = new List<TodoItem>();
    }

    /// <summary>All todos (active + completed). Deleted items are removed outright.</summary>
    public sealed class TodoStore
    {
        TodoData data = new TodoData();

        /// <summary>Active todos, newest first.</summary>
        public IEnumerable<TodoItem> Active =>
            data.Items.Where(i => i.Done == null).OrderByDescending(i => i.Created);

        /// <summary>Completed todos, most recently completed first.</summary>
        public IEnumerable<TodoItem> History =>
            data.Items.Where(i => i.Done != null).OrderByDescending(i => i.Done);

        public void Load()
        {
            data = Json.Load<TodoData>(Paths.TodosFile);
            if (data.Items == null) data.Items = new List<TodoItem>();
            data.Items.RemoveAll(i => i == null || string.IsNullOrWhiteSpace(i.Text));
        }

        public void Save()
        {
            try { Json.Save(Paths.TodosFile, data); }
            catch (Exception ex) { Paths.Log(ex); }
        }

        public void Add(TodoItem item)
        {
            if (!data.Items.Contains(item)) data.Items.Add(item);
        }

        public void Remove(TodoItem item) => data.Items.Remove(item);

        public TodoItem Find(string id) => data.Items.FirstOrDefault(i => i.Id == id);

        /// <summary>Active todos that still have a notification to show.</summary>
        public IEnumerable<TodoItem> PendingReminders =>
            data.Items.Where(i => i.Done == null && i.NextFire.HasValue);

        /// <summary>Drops completed items older than <paramref name="days"/>. Returns the count removed.</summary>
        public int Purge(int days)
        {
            if (days <= 0) return 0;
            var cut = DateTime.Now.AddDays(-days);
            int n = data.Items.RemoveAll(i => i.Done != null && i.Done.Value < cut);
            if (n > 0) Save();
            return n;
        }
    }
}
