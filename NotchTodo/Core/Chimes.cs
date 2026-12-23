using System;
using System.IO;
using System.Linq;
using System.Media;
using System.Windows.Media;

namespace NotchTodo.Core
{
    // Store stable IDs, independent of translated names and installation location.
    internal static class Chimes
    {
        public static readonly (string value, string text)[] Choices =
        {
            ("none", "静音"), ("system", "系统提示音"),
            ("lake_chime", "湖心 · 玻璃琴"), ("bamboo_chime", "竹露 · 竹木磬"),
            ("paper_chime", "云笺 · 柔音钢琴"), ("star_chime", "星渡 · 电子合成器"),
            ("isle_chime", "木屿 · 马林巴"), ("tide_chime", "月汐 · 古筝"),
            ("bell_chime", "风铃草 · 金属风铃"), ("dawn_chime", "初晴 · 气鸣笛"),
            ("custom", "自定义音频"),
        };

        public static string Valid(string id) => Choices.Any(x => x.value == id) ? id : "system";
        public static string Mode(AppSettings s, bool ai) =>
            ai ? (s.AiSound ? s.AiTone : "none") : s.ReminderSound;
        public static string FileName(AppSettings s, bool ai) => ai ? s.AiSoundFile : s.ReminderSoundFile;
        public static void Select(AppSettings s, bool ai, string mode)
        {
            mode = Valid(mode);
            if (!ai) s.ReminderSound = mode;
            else
            {
                s.AiSound = mode != "none";
                if (s.AiSound) s.AiTone = mode;
            }
        }

        internal static Stream Open(string id) =>
            typeof(Chimes).Assembly.GetManifestResourceStream("NotchTodo.Sounds." + id + ".wav");

        static MediaPlayer custom;
        static SoundPlayer builtin;

        public static void Stop()
        {
            custom?.Close();
            custom = null;
            if (builtin != null)
            {
                builtin.Stop();
                builtin.Stream?.Dispose();
                builtin.Dispose();
                builtin = null;
            }
        }

        public static void Play(AppSettings s, bool ai)
        {
            string id = Mode(s, ai);
            // A muted AI event must not stop a playing memo chime.
            if (id == "none") return;
            try
            {
                Stop();
                if (id == "system") { SystemSounds.Asterisk.Play(); return; }
                if (id == "custom")
                {
                    string file = FileName(s, ai);
                    if (!File.Exists(file)) { SystemSounds.Asterisk.Play(); return; }
                    custom = new MediaPlayer();
                    custom.MediaFailed += (sender, e) => {
                        if (ReferenceEquals(sender, custom)) SystemSounds.Asterisk.Play();
                    };
                    custom.Open(new Uri(file, UriKind.Absolute));
                    custom.Play();
                    return;
                }
                Stream stream = Open(id);
                if (stream == null) { SystemSounds.Asterisk.Play(); return; }
                builtin = new SoundPlayer(stream);
                builtin.Load();
                builtin.Play();
            }
            catch (Exception ex) { Paths.Log(ex); }
        }
    }
}
