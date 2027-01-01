using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NotchTodo.Core;
using static NotchTodo.Core.MiniJson;

namespace NotchTodo.Media
{
    /// <summary>
    /// Time-synced lyrics for the playing song. Looked up online (NetEase Cloud Music's public web API —
    /// only the song title, artist and length are sent) and cached in data\lyrics, so each song is
    /// fetched once (location and size limit: <see cref="MusicCache"/>). Songs without lyrics are remembered for a day. The same lookup also yields the
    /// matched song's length and album cover (<see cref="MetaFor"/>), which players that only show
    /// "song - artist" in their window title can't tell us — nothing extra goes online for them.
    /// </summary>
    static class Lyrics
    {
        public sealed class Line
        {
            public TimeSpan At;
            public string Text;
        }

        /// <summary>The NetEase song a title/artist was matched to.</summary>
        public sealed class SongMeta
        {
            public string Id = "", Pic = "";
            public TimeSpan Duration;
            /// <summary>Title AND artist matched — safe to show its length and cover as ours.</summary>
            public bool Sure;
            /// <summary>Album art (frozen), arrives a moment after the lookup; null until then / if none.</summary>
            public volatile ImageSource Cover;
            internal bool coverStarted;
        }

        static readonly Dictionary<string, List<Line>> memory = new Dictionary<string, List<Line>>();
        static readonly Dictionary<string, SongMeta> metas = new Dictionary<string, SongMeta>();
        static string Dir => MusicCache.LyricsDir;
        static string CoverDir => MusicCache.CoverDir;

        /// <summary>What <see cref="Find"/> learned about this song (MusicInfo.Key); null if it wasn't looked up. No I/O.</summary>
        public static SongMeta MetaFor(string key)
        {
            lock (metas) return key != null && metas.TryGetValue(key, out var v) ? v : null;
        }

        /// <summary>null = none found (or offline).</summary>
        public static async Task<List<Line>> Find(MusicInfo m)
        {
            // Dev aid for screenshots: the sample song (--preview-music) can use a local .lrc instead of a lookup.
            if (Music.Fake != null && Environment.GetEnvironmentVariable("NOTCH_FAKE_LRC") is string lrcFile && File.Exists(lrcFile))
                return ParseLrc(File.ReadAllText(lrcFile, Encoding.UTF8));
            if (m == null || !m.AllowLyrics || m.Title.Length == 0) return null;
            if (memory.TryGetValue(m.Key, out var hit)) return hit;
            List<Line> result = null;
            try
            {
                Directory.CreateDirectory(Dir);
                string stem = Path.Combine(Dir, Hash(m.Key));
                string file = stem + ".lrc", metaFile = stem + ".json";
                var meta = ReadMeta(metaFile);
                string lrc = File.Exists(file) ? File.ReadAllText(file, Encoding.UTF8) : null;
                if (lrc != null) MusicCache.Touch(file, metaFile);
                // An empty .lrc = "no lyrics", believed for a day.
                if (lrc != null && lrc.Length == 0 && (DateTime.Now - File.GetLastWriteTime(file)).TotalHours >= 24) lrc = null;

                if (meta == null || (lrc == null && meta.Id.Length == 0))
                {
                    meta = await SearchNetEase(m) ?? new SongMeta();
                    WriteMeta(metaFile, meta);
                }
                Remember(m.Key, meta);
                if (lrc == null)
                {
                    lrc = meta.Id.Length > 0 ? await FetchLyric(meta.Id) ?? "" : "";
                    File.WriteAllText(file, lrc, new UTF8Encoding(false));
                }
                if (lrc.Length > 0) result = ParseLrc(lrc);
            }
            catch (Exception ex) { Paths.Log(ex); }
            if (result != null && result.Count == 0) result = null;
            // Only recent songs stay in memory (the disk cache has the rest).
            if (memory.Count > 30) memory.Clear();
            lock (metas) if (metas.Count > 30) { var keep = metas.TryGetValue(m.Key, out var cur) ? cur : null; metas.Clear(); if (keep != null) metas[m.Key] = keep; }
            memory[m.Key] = result;
            return result;
        }

        static void Remember(string key, SongMeta meta)
        {
            lock (metas) metas[key] = meta;
            if (meta.Sure && meta.Pic.Length > 0 && !meta.coverStarted)
            {
                meta.coverStarted = true;
                LoadCover(meta);
            }
        }

        /// <summary>Index of the line being sung at t (-1 before the first line).</summary>
        public static int IndexAt(List<Line> lines, TimeSpan t)
        {
            if (lines == null) return -1;
            int i = -1;
            for (int k = 0; k < lines.Count && lines[k].At <= t; k++) i = k;
            return i;
        }

        static string Hash(string s)
        {
            using (var md5 = MD5.Create())
                return string.Concat(md5.ComputeHash(Encoding.UTF8.GetBytes(s)).Select(b => b.ToString("x2")));
        }

        static readonly Regex Tag = new Regex(@"\[(\d{1,3}):(\d{1,2}(?:[.:]\d{1,3})?)\]");

        public static List<Line> ParseLrc(string lrc)
        {
            var list = new List<Line>();
            foreach (var raw in lrc.Replace("\r", "").Split('\n'))
            {
                var tags = Tag.Matches(raw);
                if (tags.Count == 0) continue;
                string text = Tag.Replace(raw, "").Trim();
                if (text.Length == 0 || IsCredit(text)) continue;
                foreach (Match t in tags)
                {
                    double sec = double.Parse(t.Groups[2].Value.Replace(':', '.'), CultureInfo.InvariantCulture);
                    list.Add(new Line { At = TimeSpan.FromMinutes(int.Parse(t.Groups[1].Value)) + TimeSpan.FromSeconds(sec), Text = text });
                }
            }
            return list.OrderBy(l => l.At).ToList();
        }

        // "作词 : 方文山", "编曲 Arranger：xx", "Mixed by: xx", "OP: xx" … — a short label, a colon, the name.
        static readonly string[] CreditCn =
        {
            "作词", "作曲", "词曲", "编曲", "制作", "混音", "母带", "和声", "录音", "监制", "出品", "吉他", "贝斯", "鼓", "键盘",
            "钢琴", "弦乐", "提琴", "合成器", "打击乐", "配唱", "人声", "统筹", "企划", "策划", "发行", "版权", "封面", "设计",
            "演唱", "原唱", "翻唱", "后期", "工程", "宣传", "营销", "编写", "录制", "混缩", "文案", "视觉", "摄影", "总监",
            "指导", "助理", "鸣谢", "采样", "编程", "乐队", "演奏", "伴唱", "音频", "词", "曲",
        };
        static readonly string[] CreditEn =
        {
            "lyric", "composer", "composed", "written", "writer", "producer", "produced", "production", "arrange", "mix", "master",
            "record", "engineer", "vocal", "guitar", "bass", "drum", "keyboard", "piano", "string", "backing", "programm",
            "publish", "executive", "director", "supervis", "artwork", "design", "studio", "music by",
            "words", "label", "presented", "provided", "copyright", "cover", "synth", "percussion", "edit", "tuning",
        };
        static readonly HashSet<string> CreditTokens = new HashSet<string> { "op", "sp", "a&r", "isrc", "pv", "mv" };
        static readonly Regex Words = new Regex(@"[a-z&]+(?: by)?");

        static bool IsCredit(string text)
        {
            int c = text.IndexOfAny(new[] { ':', '：' });
            if (c <= 0 || c > 24) return false;
            string label = text.Substring(0, c).Trim().ToLowerInvariant();
            if (label.Length == 0 || label.Length > 24) return false;
            foreach (var k in CreditCn)
                if (k.Length == 1 ? label == k || label.StartsWith(k + " ") : label.Contains(k)) return true;
            // English labels: whole words (so "op"/"sp" don't match inside "stop"), prefixes for the rest.
            foreach (Match w in Words.Matches(label))
            {
                if (CreditTokens.Contains(w.Value)) return true;
                foreach (var k in CreditEn) if (w.Value.StartsWith(k)) return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- NetEase

        static WebClient Client()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var wc = new WebClient { Encoding = Encoding.UTF8 };
            wc.Headers[HttpRequestHeader.UserAgent] = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)";
            wc.Headers[HttpRequestHeader.Referer] = "https://music.163.com/";
            return wc;
        }

        static string Plain(string s) => Regex.Replace((s ?? "").ToLowerInvariant(), @"[\s\p{P}\p{S}]", "");

        /// <summary>Best match for the song, or null when nothing fits well enough.</summary>
        static async Task<SongMeta> SearchNetEase(MusicInfo m)
        {
            string title = Regex.Replace(m.Title, @"\s*[\(（\[【].*?[\)）\]】]\s*", " ").Trim();
            if (title.Length == 0) title = m.Title;
            // "A/B/C" in window titles: searching with the first artist finds more than with all of them.
            string firstArtist = m.Artist.Split(new[] { '/', '、', ',', '，', '&' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "";
            string q = Uri.EscapeDataString((title + " " + firstArtist).Trim());
            string json;
            using (var wc = Client()) json = await wc.DownloadStringTaskAsync("https://music.163.com/api/search/get/web?type=1&limit=8&offset=0&s=" + q);
            var songs = Arr(Get(Parse(json), "result", "songs"));
            if (songs == null || songs.Count == 0) return null;

            string wantTitle = Plain(title), wantArtist = Plain(m.Artist);
            object best = null;
            int bestScore = int.MinValue;
            bool bestArtist = false, bestTitle = false;
            foreach (var s in songs)
            {
                int score = 0;
                string name = Plain(Str(Get(s, "name")));
                bool titleOk = name == wantTitle;
                if (titleOk) score += 4; else if (name.Contains(wantTitle) || wantTitle.Contains(name)) score += 2;
                var artists = (Arr(Get(s, "artists")) ?? new List<object>()).Select(a => Plain(Str(Get(a, "name")))).ToList();
                bool artistOk = wantArtist.Length > 0 && artists.Any(a => a.Length > 0 && (wantArtist.Contains(a) || a.Contains(wantArtist)));
                if (artistOk) score += 3;
                if (m.Duration > TimeSpan.Zero && double.TryParse(Get(s, "duration")?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double ms))
                {
                    double diff = Math.Abs(ms / 1000 - m.Duration.TotalSeconds);
                    score += diff < 3 ? 3 : diff < 10 ? 1 : -2;
                }
                if (score > bestScore) { bestScore = score; best = s; bestArtist = artistOk; bestTitle = name.Length > 0 && (titleOk || name.Contains(wantTitle) || wantTitle.Contains(name)); }
            }
            if (best == null || bestScore < 4) return null;
            string id = Get(best, "id")?.ToString();
            if (string.IsNullOrEmpty(id)) return null;

            var meta = new SongMeta { Id = id, Sure = bestArtist && bestTitle };
            if (double.TryParse(Get(best, "duration")?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && d > 0)
                meta.Duration = TimeSpan.FromMilliseconds(d);
            if (meta.Sure)
            {
                // The search result's album carries no picture URL; the song detail does.
                try
                {
                    using (var wc = Client()) json = await wc.DownloadStringTaskAsync("https://music.163.com/api/song/detail/?ids=%5B" + id + "%5D");
                    var song = Arr(Get(Parse(json), "songs"))?.FirstOrDefault();
                    meta.Pic = Str(Get(song, "album", "picUrl")) ?? "";
                    if (meta.Duration == TimeSpan.Zero && double.TryParse(Get(song, "duration")?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d > 0)
                        meta.Duration = TimeSpan.FromMilliseconds(d);
                }
                catch (Exception ex) { Paths.Log(ex); }
            }
            return meta;
        }

        static async Task<string> FetchLyric(string id)
        {
            string json;
            using (var wc = Client()) json = await wc.DownloadStringTaskAsync("https://music.163.com/api/song/lyric?lv=-1&kv=-1&tv=-1&id=" + id);
            return Str(Get(Parse(json), "lrc", "lyric"));
        }

        // ---------------------------------------------------------------- sidecar + cover

        static SongMeta ReadMeta(string file)
        {
            try
            {
                if (!File.Exists(file)) return null;
                var o = Parse(File.ReadAllText(file, Encoding.UTF8));
                var meta = new SongMeta
                {
                    Id = Get(o, "id")?.ToString() ?? "",
                    Pic = Str(Get(o, "pic")) ?? "",
                    Sure = Get(o, "sure")?.ToString() == "true",
                };
                if (double.TryParse(Get(o, "duration")?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double ms) && ms > 0)
                    meta.Duration = TimeSpan.FromMilliseconds(ms);
                return meta;
            }
            catch (Exception ex) { Paths.Log(ex); return null; }
        }

        static void WriteMeta(string file, SongMeta meta)
        {
            var o = new JObj
            {
                ["id"] = meta.Id,
                ["duration"] = Num(Math.Round(meta.Duration.TotalMilliseconds)),
                ["pic"] = meta.Pic,
                ["sure"] = meta.Sure ? True : False,
            };
            File.WriteAllText(file, Write(o), new UTF8Encoding(false));
        }

        /// <summary>Downloads (once, cached in covers\ under <see cref="MusicCache.Root"/>) and decodes the album art; sets meta.Cover. Never throws.</summary>
        static async void LoadCover(SongMeta meta)
        {
            try
            {
                string url = meta.Pic;
                string file = Path.Combine(CoverDir, Hash(url) + ".jpg");
                byte[] bytes = await Task.Run(() =>
                {
                    if (File.Exists(file) && new FileInfo(file).Length > 0) { MusicCache.Touch(file); return File.ReadAllBytes(file); }
                    byte[] data;
                    using (var wc = Client()) data = wc.DownloadData(url + (url.Contains("?") ? "&" : "?") + "param=200y200");
                    if (data == null || data.Length == 0) return null;
                    Directory.CreateDirectory(CoverDir);
                    string tmp = file + ".tmp";
                    File.WriteAllBytes(tmp, data);
                    if (File.Exists(file)) File.Delete(file);
                    File.Move(tmp, file);
                    return data;
                });
                if (bytes == null) return;
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.DecodePixelWidth = 160;
                bi.StreamSource = new MemoryStream(bytes);
                bi.EndInit();
                bi.Freeze();
                meta.Cover = bi;
            }
            catch (Exception ex) { Paths.Log(ex); }
        }
    }
}
