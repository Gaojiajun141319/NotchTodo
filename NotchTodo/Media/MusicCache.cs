using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NotchTodo.Core;

namespace NotchTodo.Media
{
    /// <summary>
    /// Where lyrics (lyrics\{md5}.lrc + .json) and album covers (covers\{md5}.jpg) are cached, and how much
    /// of it is kept. The root is the user's folder (设置 → 音乐 → 缓存位置) when it is writable, otherwise
    /// the data folder. <see cref="Trim"/> drops songs unused for MusicCacheDays, then the least recently used
    /// until the total is under 90% of MusicCacheMB. Only files named like ours (32 hex chars + .lrc / .json /
    /// .jpg) directly inside the lyrics / covers subfolders are ever moved or deleted. All I/O here is
    /// best-effort and runs off the UI thread (except the one-time resolve at startup).
    /// </summary>
    static class MusicCache
    {
        static readonly object gate = new object();   // guards the fields below
        static readonly object work = new object();   // serialises relocate / trim / clear
        static string root, appliedDir;
        static int capMB = 50, maxDays = 30;
        static bool started;
        static Timer timer;
        static readonly string[] Subs = { "lyrics", "covers" };
        static readonly Regex OurFile = new Regex(@"^[0-9a-f]{32}\.(lrc|json|jpg|jpg\.tmp)$", RegexOptions.IgnoreCase);

        public static string DefaultRoot => Paths.DataDir;
        /// <summary>Folder that holds lyrics\ and covers\ right now.</summary>
        public static string Root { get { lock (gate) return root ?? DefaultRoot; } }
        public static string LyricsDir => Path.Combine(Root, "lyrics");
        public static string CoverDir => Path.Combine(Root, "covers");

        /// <summary>
        /// Call at startup and after every settings apply. The first call resolves the root and starts the
        /// periodic trim (8 s after start, then every 6 h); later calls only act when a cache setting changed:
        /// a new location moves the existing files over, new limits trim right away (both in the background).
        /// </summary>
        public static void Apply(AppSettings s)
        {
            string dir = Normalize(s.MusicCacheDir);
            bool first, moved, limits;
            lock (gate)
            {
                first = !started;
                moved = !first && !SamePath(dir, appliedDir);
                limits = capMB != s.MusicCacheMB || maxDays != s.MusicCacheDays;
                started = true;
                appliedDir = dir;
                capMB = s.MusicCacheMB;
                maxDays = s.MusicCacheDays;
            }
            if (first)
            {
                string r = Resolve(dir);
                lock (gate) root = r;
                timer = new Timer(_ => Trim(), null, TimeSpan.FromSeconds(8), TimeSpan.FromHours(6));
                return;
            }
            if (moved || limits)
                Task.Run(() =>
                {
                    if (moved) Relocate();
                    Trim();
                });
        }

        /// <summary>Can we keep the cache in this folder? Creates it if needed. Does I/O.</summary>
        public static bool CanUse(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                string probe = Path.Combine(dir, ".notchtodo-probe-" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, "");
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        /// <summary>Marks cached files as just used, so the age / size trim keeps songs you still listen to.</summary>
        public static void Touch(params string[] files)
        {
            var now = DateTime.UtcNow;
            foreach (var f in files)
                try { if (File.Exists(f)) File.SetLastAccessTimeUtc(f, now); }
                catch { }
        }

        /// <summary>Bytes taken by cached lyrics and covers. Does I/O — call off the UI thread.</summary>
        public static long UsageBytes()
        {
            try { return Files().Sum(f => f.Length); }
            catch (Exception ex) { Paths.Log(ex); return 0; }
        }

        /// <summary>Deletes every cached lyric and cover. Returns how many files went. Call off the UI thread.</summary>
        public static int Clear()
        {
            int n = 0;
            lock (work)
                foreach (var f in Files())
                    if (Delete(f)) n++;
            return n;
        }

        /// <summary>
        /// Age limit, then size limit (least recently used first, down to 90% of the cap). A song's .lrc and
        /// .json go together. Returns how many files were deleted. Never throws; call off the UI thread.
        /// </summary>
        public static int Trim()
        {
            int deleted = 0;
            try
            {
                lock (work)
                {
                    int mb, days;
                    lock (gate) { mb = capMB; days = maxDays; }
                    var now = DateTime.UtcNow;
                    var units = Files()
                        .GroupBy(f => f.DirectoryName + "\\" + f.Name.Substring(0, 32), StringComparer.OrdinalIgnoreCase)
                        .Select(g => (files: g.ToList(), used: g.Max(f => LastUsed(f)), size: g.Sum(f => f.Length),
                                      tmp: g.All(f => f.Name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))))
                        .ToList();
                    var live = new List<(List<FileInfo> files, DateTime used, long size, bool tmp)>();
                    foreach (var u in units)
                    {
                        bool stale = (days > 0 && now - u.used > TimeSpan.FromDays(days))
                                  || (u.tmp && now - u.used > TimeSpan.FromHours(1));   // a cover download that died
                        if (stale) deleted += u.files.Count(Delete);
                        else live.Add(u);
                    }
                    long total = live.Sum(u => u.size), cap = mb * 1024L * 1024L;
                    if (total > cap)
                        foreach (var u in live.OrderBy(u => u.used))
                        {
                            if (total <= cap / 10 * 9) break;
                            foreach (var f in u.files)
                                if (Delete(f)) { deleted++; total -= f.Length; }
                        }
                }
            }
            catch (Exception ex) { Paths.Log(ex); }
            return deleted;
        }

        // ---------------------------------------------------------------- internals

        /// <summary>Points the cache at the current setting and moves the old files over (skipping names already there).</summary>
        static void Relocate()
        {
            lock (work)
            {
                string dir;
                lock (gate) dir = appliedDir;
                string to = Resolve(dir), from = Root;
                if (SamePath(to, from)) return;
                lock (gate) root = to;   // new lookups go to the new place right away
                int failed = 0;
                foreach (var sub in Subs)
                {
                    string src = Path.Combine(from, sub), dst = Path.Combine(to, sub);
                    try
                    {
                        if (!Directory.Exists(src)) continue;
                        Directory.CreateDirectory(dst);
                        foreach (var f in new DirectoryInfo(src).EnumerateFiles().Where(f => OurFile.IsMatch(f.Name)).ToList())
                        {
                            string target = Path.Combine(dst, f.Name);
                            if (File.Exists(target)) continue;
                            try { f.MoveTo(target); }
                            catch { failed++; }
                        }
                        try { Directory.Delete(src, false); } catch { }   // only if it ended up empty
                    }
                    catch (Exception ex) { Paths.Log(ex); }
                }
                if (failed > 0) Paths.Log(new Exception($"音乐缓存迁移：{failed} 个文件没能从 {from} 移到 {to}"));
            }
        }

        static string Resolve(string dir)
        {
            if (dir.Length == 0) return DefaultRoot;
            if (CanUse(dir)) return dir;
            Paths.Log(new Exception("音乐缓存位置不可用，改用默认位置：" + dir));
            return DefaultRoot;
        }

        static List<FileInfo> Files()
        {
            var list = new List<FileInfo>();
            string r = Root;
            foreach (var sub in Subs)
            {
                try
                {
                    var d = new DirectoryInfo(Path.Combine(r, sub));
                    if (d.Exists) list.AddRange(d.EnumerateFiles().Where(f => OurFile.IsMatch(f.Name)));
                }
                catch (Exception ex) { Paths.Log(ex); }
            }
            return list;
        }

        static DateTime LastUsed(FileInfo f)
        {
            try { return f.LastAccessTimeUtc > f.LastWriteTimeUtc ? f.LastAccessTimeUtc : f.LastWriteTimeUtc; }
            catch { return DateTime.MinValue; }
        }

        static bool Delete(FileInfo f)
        {
            try { f.Delete(); return true; }
            catch { return false; }   // in use by a fetch right now, or already gone
        }

        static string Normalize(string dir)
        {
            dir = (dir ?? "").Trim();
            if (dir.Length == 0) return "";
            try { dir = Path.GetFullPath(dir); } catch { return ""; }
            return SamePath(dir, DefaultRoot) ? "" : dir;
        }

        static bool SamePath(string a, string b) =>
            string.Equals((a ?? "").TrimEnd('\\', '/'), (b ?? "").TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
    }
}
