using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NotchTodo.Core;

namespace NotchTodo.Media
{
    /// <summary>What is playing right now (a snapshot; replaced, never mutated, when anything changes).</summary>
    sealed class MusicInfo
    {
        public string Title = "", Artist = "", Album = "", App = "";
        public bool Playing, CanPrev = true, CanNext = true, CanSeek;
        public bool HasTimeline;
        public TimeSpan Position, Duration;
        public DateTime PositionAt = DateTime.Now;
        public ImageSource Cover;
        /// <summary>Process names whose audio sessions are this player's sound (for <see cref="Music.Peak"/>); null = unknown.</summary>
        public string[] Procs;
        public string Key => Title + "\u0001" + Artist;

        /// <summary>Position now, extrapolated while playing.</summary>
        public TimeSpan Now
        {
            get
            {
                if (!HasTimeline) return TimeSpan.Zero;
                var p = Playing ? Position + (DateTime.Now - PositionAt) : Position;
                if (p < TimeSpan.Zero) p = TimeSpan.Zero;
                return Duration > TimeSpan.Zero && p > Duration ? Duration : p;
            }
        }

        public string Line => Artist.Length > 0 ? Title + " — " + Artist : Title;
    }

    /// <summary>
    /// The music player the system is talking to. Windows 10 1809+: the system media session
    /// (网易云音乐, QQ 音乐, Spotify, 媒体播放器, browsers … whatever shows in the volume flyout).
    /// Otherwise — Windows 7, or a player that doesn't publish a session — the window title of a few
    /// known players, controlled with the media keys. Polled once a second on the UI thread.
    /// </summary>
    static class Music
    {
        public static MusicInfo Current { get; private set; }
        /// <summary>Raised on the UI thread when Current changes. bool = the song itself changed.</summary>
        public static event Action<bool> Changed;

        static DispatcherTimer poll;
        static Smtc smtc;
        static bool busy;
        /// <summary>Dev aid (--preview-music): pretend this is playing.</summary>
        public static MusicInfo Fake;

        public static void Start()
        {
            if (poll != null) return;
            if (Smtc.Supported)
            {
                try { smtc = new Smtc(); } catch (Exception ex) { Paths.Log(ex); smtc = null; }
            }
            poll = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            poll.Tick += async (s, e) => await Refresh();
            poll.Start();
            _ = Refresh();
        }

        public static void Stop()
        {
            poll?.Stop();
            poll = null;
            if (Current != null) { Current = null; Changed?.Invoke(true); }
        }

        /// <summary>Re-read now (after a button press, so the UI doesn't wait for the next tick).</summary>
        public static async Task Refresh()
        {
            if (busy) return;
            busy = true;
            try
            {
                MusicInfo m = Fake;
                if (m == null && smtc != null) { try { m = await smtc.Read(Current); } catch (Exception ex) { Paths.Log(ex); } }
                if (Fake == null && (m == null || !m.Playing)) m = TitleWatcher.Read() ?? m;
                if (m != null && m.Cover == null && Fake == null)
                {
                    var meta = Lyrics.MetaFor(m.Key);      // only there when lyrics lookups are on
                    if (meta != null && meta.Sure) m.Cover = meta.Cover;
                }
                Publish(m);
            }
            finally { busy = false; }
        }

        static void Publish(MusicInfo m)
        {
            var old = Current;
            bool songChanged = (old?.Key ?? "") != (m?.Key ?? "");
            bool changed = songChanged || (old == null) != (m == null)
                || (m != null && (m.Playing != old.Playing || m.Cover != old.Cover || m.HasTimeline != old.HasTimeline
                    || Math.Abs((m.Now - old.Now).TotalSeconds) > 1.5 || m.Duration != old.Duration));
            Current = m;
            if (changed) Changed?.Invoke(songChanged);
        }

        public static async void PlayPause() { if (!(smtc != null && Current != null && !fromTitle(Current) && await smtc.Toggle())) MediaKey(0xB3); await Task.Delay(150); await Refresh(); }
        public static async void Next() { if (!(smtc != null && Current != null && !fromTitle(Current) && await smtc.Next())) MediaKey(0xB0); await Task.Delay(300); await Refresh(); }
        public static async void Previous() { if (!(smtc != null && Current != null && !fromTitle(Current) && await smtc.Previous())) MediaKey(0xB1); await Task.Delay(300); await Refresh(); }
        public static async void Seek(TimeSpan to) { if (smtc != null && Current != null && !fromTitle(Current)) await smtc.Seek(to); await Task.Delay(150); await Refresh(); }

        /// <summary>Players we can't seek (title source): line our own clock up with theirs so lyrics match.</summary>
        public static bool CanCalibrate(MusicInfo m) => m != null && fromTitle(m) && m.Duration > TimeSpan.Zero;
        public static async void Calibrate(TimeSpan to) { if (CanCalibrate(Current)) { TitleWatcher.Calibrate(to); await Refresh(); } }
        static bool fromTitle(MusicInfo m) => m.App.EndsWith("\u200B");

        /// <summary>
        /// 0..1 output level of the current player's own audio (so a video in a browser doesn't make the
        /// bars dance). Cheap enough to call every frame. Falls back to the whole speaker output only for
        /// a system-media player whose process we can't identify.
        /// </summary>
        public static double Peak()
        {
            var m = Current;
            if (m == null) return 0;
            if (m.Procs != null && m.Procs.Length > 0)
            {
                double v = AudioMeter.PeakFor(m.Procs, out bool found);
                if (found || fromTitle(m)) return v;
            }
            return AudioMeter.Peak();
        }

        /// <summary>System-media AUMID → process names that play its sound (best guess; null = no idea).</summary>
        internal static string[] ProcsFor(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            string s = id.ToLowerInvariant();
            foreach (var exe in TitleWatcher.Exes) if (s.Contains(exe.ToLowerInvariant())) return new[] { exe };
            if (s.Contains("kuwo")) return new[] { "kwmusic" };
            if (s.Contains("spotify")) return new[] { "Spotify" };
            if (s.Contains("zunemusic") || s.Contains("mediaplayer")) return new[] { "Microsoft.Media.Player", "Music.UI" };
            if (s.Contains("applemusic")) return new[] { "AppleMusic" };
            if (s.Contains("foobar")) return new[] { "foobar2000" };
            if (s.Contains("potplayer")) return new[] { "PotPlayer" };
            if (s.Contains("musicbee")) return new[] { "MusicBee" };
            if (s.Contains("aimp")) return new[] { "AIMP" };
            if (s.Contains("vlc")) return new[] { "vlc" };
            var path = id.Split('!')[0];
            if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return new[] { Path.GetFileNameWithoutExtension(path) };
            return null;
        }

        static readonly string[] BrowserWords = { "edge", "opera", "brave", "arc", "whale" };
        static readonly string[] BrowserParts =
        {
            "browser", "chrome", "msedge", "firefox", "vivaldi", "360se", "360chrome", "qqbrowser", "sogouexplorer", "2345explorer",
            "liebao", "maxthon", "iexplore", "thorium", "yandex", "chromium", "librewolf", "waterfox", "floorp", "zen.",
        };

        /// <summary>Browsers are for videos and short clips here — never treated as the music player.</summary>
        internal static bool IsBrowser(string aumid)
        {
            if (string.IsNullOrEmpty(aumid)) return false;
            string s = aumid.ToLowerInvariant();
            foreach (var p in BrowserParts) if (s.Contains(p)) return true;
            foreach (var w in System.Text.RegularExpressions.Regex.Split(s, "[^a-z0-9]+")) if (Array.IndexOf(BrowserWords, w) >= 0) return true;
            // Firefox and its forks register under a 16-hex-digit hash of the install folder.
            return System.Text.RegularExpressions.Regex.IsMatch(aumid, "^[0-9A-Fa-f]{16}$");
        }

        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, int flags, IntPtr extra);
        static void MediaKey(byte vk)
        {
            keybd_event(vk, 0, 1, IntPtr.Zero);       // KEYEVENTF_EXTENDEDKEY
            keybd_event(vk, 0, 1 | 2, IntPtr.Zero);   // + KEYUP
        }

        /// <summary>"cloudmusic.exe" / AUMID → a name people recognise.</summary>
        public static string AppName(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            string s = id.ToLowerInvariant();
            if (s.Contains("cloudmusic")) return "网易云音乐";
            if (s.Contains("qqmusic")) return "QQ 音乐";
            if (s.Contains("kugou")) return "酷狗音乐";
            if (s.Contains("kwmusic") || s.Contains("kuwo")) return "酷我音乐";
            if (s.Contains("spotify")) return "Spotify";
            if (s.Contains("zunemusic") || s.Contains("mediaplayer")) return "媒体播放器";
            if (s.Contains("applemusic")) return "Apple Music";
            if (s.Contains("chrome")) return "Chrome";
            if (s.Contains("msedge")) return "Edge";
            if (s.Contains("firefox")) return "Firefox";
            var n = id.Split('!')[0];
            n = Path.GetFileNameWithoutExtension(n.Split('_')[0]);
            return n;
        }
    }

    /// <summary>Windows.Media.Control (system media transport controls). Only touched on Windows 10 1809+.</summary>
    sealed class Smtc
    {
        public static bool Supported => Environment.OSVersion.Version >= new Version(10, 0, 17763);

        Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager mgr;
        Windows.Media.Control.GlobalSystemMediaTransportControlsSession session;
        string propsFor;          // session id + title the cached properties belong to
        bool propsDirty = true;
        (string title, string artist, string album, ImageSource cover) props;

        Windows.Media.Control.GlobalSystemMediaTransportControlsSession Pick()
        {
            var all = mgr.GetSessions().Where(x => !Music.IsBrowser(x.SourceAppUserModelId)).ToList();
            var playing = all.FirstOrDefault(x => x.GetPlaybackInfo()?.PlaybackStatus == Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing);
            if (playing != null) return playing;
            var cur = mgr.GetCurrentSession();
            if (cur != null && !Music.IsBrowser(cur.SourceAppUserModelId)) return cur;
            return all.FirstOrDefault();
        }

        public async Task<MusicInfo> Read(MusicInfo previous)
        {
            if (mgr == null) mgr = await Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var s = Pick();
            if (s == null) { session = null; return null; }
            if (!ReferenceEquals(s, session) || session?.SourceAppUserModelId != s.SourceAppUserModelId)
            {
                if (session != null) session.MediaPropertiesChanged -= OnProps;
                session = s;
                session.MediaPropertiesChanged += OnProps;
                propsDirty = true;
            }

            var pb = s.GetPlaybackInfo();
            var tl = s.GetTimelineProperties();
            if (propsDirty || propsFor == null)
            {
                propsDirty = false;
                var mp = await s.TryGetMediaPropertiesAsync();
                if (mp != null)
                {
                    string key = s.SourceAppUserModelId + "|" + mp.Title + "|" + mp.Artist;
                    ImageSource cover = key == propsFor ? props.cover : null;
                    if (cover == null && mp.Thumbnail != null) cover = await LoadCover(mp.Thumbnail);
                    props = (mp.Title ?? "", mp.Artist ?? "", mp.AlbumTitle ?? "", cover);
                    propsFor = key;
                }
            }
            if (string.IsNullOrWhiteSpace(props.title)) return null;

            var m = new MusicInfo
            {
                Title = props.title.Trim(), Artist = props.artist.Trim(), Album = props.album.Trim(), Cover = props.cover,
                App = Music.AppName(s.SourceAppUserModelId),
                Procs = Music.ProcsFor(s.SourceAppUserModelId),
                Playing = pb?.PlaybackStatus == Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
                CanPrev = pb?.Controls?.IsPreviousEnabled ?? true,
                CanNext = pb?.Controls?.IsNextEnabled ?? true,
                CanSeek = pb?.Controls?.IsPlaybackPositionEnabled ?? false,
            };
            if (tl != null && tl.EndTime > tl.StartTime)
            {
                m.HasTimeline = true;
                m.Duration = tl.EndTime - tl.StartTime;
                m.Position = tl.Position - tl.StartTime;
                // LastUpdatedTime is when Position was sampled; players update it every few seconds or on seek.
                var at = tl.LastUpdatedTime.LocalDateTime;
                m.PositionAt = at.Year > 2000 && at <= DateTime.Now.AddSeconds(1) ? at : DateTime.Now;
                // Some players never refresh LastUpdatedTime: keep our own extrapolation if it agrees.
                if (previous != null && previous.Key == m.Key && previous.Playing && m.Playing
                    && Math.Abs((previous.Now - m.Now).TotalSeconds) < 2.5 && (DateTime.Now - at).TotalSeconds > 30)
                {
                    m.Position = previous.Now;
                    m.PositionAt = DateTime.Now;
                }
            }
            return m;
        }

        void OnProps(Windows.Media.Control.GlobalSystemMediaTransportControlsSession s, Windows.Media.Control.MediaPropertiesChangedEventArgs e) => propsDirty = true;

        static async Task<ImageSource> LoadCover(Windows.Storage.Streams.IRandomAccessStreamReference r)
        {
            try
            {
                using (var ras = await r.OpenReadAsync())
                using (var src = ras.AsStreamForRead())
                {
                    var ms = new MemoryStream();
                    await src.CopyToAsync(ms);
                    if (ms.Length == 0) return null;
                    ms.Position = 0;
                    var bi = new BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.DecodePixelWidth = 160;
                    bi.StreamSource = ms;
                    bi.EndInit();
                    bi.Freeze();
                    return bi;
                }
            }
            catch { return null; }
        }

        public async Task<bool> Toggle() { try { return session != null && await session.TryTogglePlayPauseAsync(); } catch { return false; } }
        public async Task<bool> Next() { try { return session != null && await session.TrySkipNextAsync(); } catch { return false; } }
        public async Task<bool> Previous() { try { return session != null && await session.TrySkipPreviousAsync(); } catch { return false; } }
        public async Task<bool> Seek(TimeSpan to)
        {
            try { return session != null && await session.TryChangePlaybackPositionAsync(to.Ticks + (session.GetTimelineProperties()?.StartTime.Ticks ?? 0)); }
            catch { return false; }
        }
    }

    /// <summary>
    /// Fallback for players without a system media session (and for Windows 7): their window title is
    /// "歌名 - 歌手" while a song is loaded. Playing = that player's own audio sessions made sound in the
    /// last moment. Position is our own stopwatch, started when we saw the title change to the song and
    /// run only while the player is audible; a song already playing when we started watching gets no
    /// position at all (better none than a wrong one). Length and cover come from the lyrics lookup.
    /// </summary>
    static class TitleWatcher
    {
        static readonly (string exe, string name)[] Players =
        {
            ("CloudMusic", "网易云音乐"), ("QQMusic", "QQ 音乐"), ("KuGou", "酷狗音乐"), ("kwmusic", "酷我音乐"),
        };
        public static IEnumerable<string> Exes => Players.Select(p => p.exe);

        /// <summary>Player audio this recent counts as "playing".</summary>
        const double AudibleWindow = 1.5;

        sealed class Seen { public string Key; public DateTime At; }
        static readonly Dictionary<string, Seen> lastSeen = new Dictionary<string, Seen>();

        sealed class Clock { public string Key; public bool SawStart; public TimeSpan Pos; public DateTime Tick, Loud; }
        static Clock clock;

        /// <summary>Silence shorter than this is a quiet passage of the song (the clock keeps running); longer is a pause.</summary>
        const double QuietPassage = 6;

        /// <summary>The user dragged our bar to where the player is: trust that from now on.</summary>
        public static void Calibrate(TimeSpan to)
        {
            var c = clock;
            if (c == null) return;
            c.Pos = to < TimeSpan.Zero ? TimeSpan.Zero : to;
            c.Tick = c.Loud = DateTime.Now;
            c.SawStart = true;
        }

        public static MusicInfo Read()
        {
            var now = DateTime.Now;
            foreach (var (exe, name) in Players)
            {
                Process[] procs;
                try { procs = Process.GetProcessesByName(exe); } catch { continue; }
                if (procs.Length == 0) { lastSeen.Remove(exe); continue; }
                var ids = new HashSet<int>(procs.Select(p => p.Id));
                foreach (var p in procs) p.Dispose();
                string title = FindSongTitle(ids, name);
                if (title == null) continue;
                int dash = title.LastIndexOf(" - ", StringComparison.Ordinal);
                var names = new[] { exe };
                AudioMeter.PeakFor(names);                       // take a fresh sample
                DateTime heard = AudioMeter.LastHeard(names);
                var m = new MusicInfo
                {
                    Title = dash > 0 ? title.Substring(0, dash).Trim() : title.Trim(),
                    Artist = dash > 0 ? title.Substring(dash + 3).Trim() : "",
                    App = name + "\u200B",               // marks "controlled by media keys"
                    Procs = names,
                    Playing = (now - heard).TotalSeconds < AudibleWindow,
                    CanSeek = false,
                };
                string key = exe + "\u0001" + m.Key;

                // Did we watch this song begin? Only if we saw this player show a different song just before.
                lastSeen.TryGetValue(exe, out var prev);
                if (clock == null || clock.Key != key)
                {
                    bool sawStart = prev != null && prev.Key != key && (now - prev.At).TotalSeconds < 3;
                    // Polled once a second: on average we notice the change half a second late.
                    clock = new Clock { Key = key, SawStart = sawStart, Tick = now, Loud = now, Pos = TimeSpan.FromSeconds(m.Playing ? 0.5 : 0) };
                }
                else if (m.Playing)
                {
                    // Tick = how far Pos is accounted for; it stands still while the player is silent.
                    // Silent only briefly: a quiet bar of the song, it kept playing. Longer: it was paused,
                    // so count up to the last sound plus the half second since it came back.
                    double gap = (now - clock.Tick).TotalSeconds;
                    clock.Pos += gap <= QuietPassage ? now - clock.Tick
                        : (clock.Loud > clock.Tick ? clock.Loud - clock.Tick : TimeSpan.Zero) + TimeSpan.FromSeconds(0.5);
                    clock.Tick = clock.Loud = now;
                }
                else if (heard > clock.Loud) clock.Loud = heard;
                lastSeen[exe] = new Seen { Key = key, At = now };

                var meta = Lyrics.MetaFor(m.Key);
                if (meta != null && meta.Sure)
                {
                    m.Cover = meta.Cover;
                    if (meta.Duration > TimeSpan.Zero)
                    {
                        m.Duration = meta.Duration;
                        // Same title again past its end = the player is looping it.
                        if (clock.Pos > meta.Duration + TimeSpan.FromSeconds(2)) clock.Pos -= meta.Duration;
                        if (clock.SawStart)
                        {
                            m.HasTimeline = true;
                            // While silent, show it up to the last sound (Playing is false, so it won't extrapolate).
                            m.Position = clock.Pos + (!m.Playing && clock.Loud > clock.Tick ? clock.Loud - clock.Tick : TimeSpan.Zero);
                            m.PositionAt = now;
                        }
                    }
                }
                return m;
            }
            return null;
        }

        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);

        static string FindSongTitle(HashSet<int> pids, string appName)
        {
            string found = null;
            var sb = new StringBuilder(512);
            EnumWindows((h, l) =>
            {
                GetWindowThreadProcessId(h, out int pid);
                if (!pids.Contains(pid)) return true;
                sb.Clear();
                if (GetWindowText(h, sb, sb.Capacity) <= 0) return true;
                var t = sb.ToString();
                if (t.Contains(" - ") && !t.Contains(appName) && t.Length < 200) { found = t; return false; }
                return true;
            }, IntPtr.Zero);
            return found;
        }
    }

    /// <summary>
    /// Output loudness of the default speakers (Core Audio peak meter, Vista+). Drives the bouncing
    /// note and the waveform bars; a COM call per frame, nothing is recorded.
    /// </summary>
    static class AudioMeter
    {
        static IAudioMeterInformation meter;
        static DateTime acquiredAt, lastLoud;

        public static bool RecentlyAudible
        {
            get { Peak(); return (DateTime.Now - lastLoud).TotalSeconds < 2.5; }
        }

        /// <summary>0..1, or 0 when unavailable.</summary>
        public static float Peak()
        {
            try
            {
                if (meter == null || (DateTime.Now - acquiredAt).TotalSeconds > 5) Acquire();   // follow default-device changes
                if (meter == null) return 0;
                meter.GetPeakValue(out float v);
                if (v > 0.002f) lastLoud = DateTime.Now;
                return v;
            }
            catch { meter = null; return 0; }
        }

        // ---------------------------------------------------------------- per-app (audio sessions)

        sealed class Sess { public string Name; public IAudioMeterInformation Meter; public object Com; }
        static List<Sess> sessions = new List<Sess>();
        static DateTime sessionsAt = DateTime.MinValue;
        static readonly Dictionary<int, string> procNames = new Dictionary<int, string>();
        static readonly Dictionary<string, DateTime> heardAt = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Loudest of the default speakers' audio sessions owned by these processes (name prefix, case-insensitive), 0..1.</summary>
        public static double PeakFor(IEnumerable<string> processNames) => PeakFor(processNames, out _);

        /// <summary>found = at least one such session exists right now.</summary>
        public static double PeakFor(IEnumerable<string> processNames, out bool found)
        {
            found = false;
            if (processNames == null) return 0;
            try
            {
                if ((DateTime.Now - sessionsAt).TotalSeconds > 2) RefreshSessions();   // new players, device switches
                double max = 0;
                bool failed = false;
                foreach (var s in sessions)
                {
                    if (!Matches(s.Name, processNames)) continue;
                    found = true;
                    float v;
                    try { if (s.Meter.GetPeakValue(out v) != 0) { failed = true; continue; } }
                    catch { failed = true; continue; }
                    if (v > 0.002f) heardAt[s.Name] = DateTime.Now;
                    if (v > max) max = v;
                }
                if (failed) sessionsAt = DateTime.MinValue;
                return max;
            }
            catch (Exception) { sessionsAt = DateTime.MinValue; return 0; }
        }

        /// <summary>Last time PeakFor heard any of these processes (DateTime.MinValue = never).</summary>
        public static DateTime LastHeard(IEnumerable<string> processNames)
        {
            var t = DateTime.MinValue;
            foreach (var kv in heardAt) if (kv.Value > t && Matches(kv.Key, processNames)) t = kv.Value;
            return t;
        }

        static bool Matches(string name, IEnumerable<string> wanted)
        {
            foreach (var w in wanted) if (name.StartsWith(w, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static void RefreshSessions()
        {
            sessionsAt = DateTime.Now;
            foreach (var s in sessions) Release(s.Com);       // before re-enumerating: the same session may come back as the same RCW
            sessions = new List<Sess>();
            object en = null, dev = null, mgr = null, list = null;
            try
            {
                en = new MMDeviceEnumeratorCom();
                if (((IMMDeviceEnumerator)en).GetDefaultAudioEndpoint(0, 1, out var d) != 0 || d == null) return;
                dev = d;
                var iid = typeof(IAudioSessionManager2).GUID;
                if (d.Activate(ref iid, 23, IntPtr.Zero, out mgr) != 0 || mgr == null) return;
                if (((IAudioSessionManager2)mgr).GetSessionEnumerator(out list) != 0 || list == null) return;
                var e = (IAudioSessionEnumerator)list;
                if (e.GetCount(out int n) != 0) return;
                var live = new HashSet<int>();
                for (int i = 0; i < n; i++)
                {
                    if (e.GetSession(i, out object c) != 0 || c == null) continue;
                    int pid = 0;
                    var meter = c as IAudioMeterInformation;
                    if (c is IAudioSessionControl2 c2) c2.GetProcessId(out pid);   // S_FALSE for multi-process sessions; pid stays usable or 0
                    string name = pid > 0 && meter != null ? NameOf(pid) : null;
                    if (name == null) { Release(c); continue; }
                    live.Add(pid);
                    sessions.Add(new Sess { Name = name, Meter = meter, Com = c });
                }
                foreach (var gone in procNames.Keys.Where(k => !live.Contains(k)).ToList()) procNames.Remove(gone);
            }
            catch (Exception) { }
            finally { Release(list); Release(mgr); Release(dev); Release(en); }
        }

        static string NameOf(int pid)
        {
            if (procNames.TryGetValue(pid, out var n)) return n;
            try { using (var p = Process.GetProcessById(pid)) n = p.ProcessName; } catch { n = null; }
            if (n != null) procNames[pid] = n;
            return n;
        }

        static void Release(object o)
        {
            try { if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); } catch { }
        }

        // ---------------------------------------------------------------- whole endpoint

        static void Acquire()
        {
            acquiredAt = DateTime.Now;
            meter = null;
            var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            try
            {
                if (en.GetDefaultAudioEndpoint(0 /* eRender */, 1 /* eMultimedia */, out var dev) != 0 || dev == null) return;
                var iid = typeof(IAudioMeterInformation).GUID;
                if (dev.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out object o) == 0) meter = o as IAudioMeterInformation;
                Marshal.ReleaseComObject(dev);
            }
            finally { Marshal.ReleaseComObject(en); }
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCom { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        }

        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioMeterInformation
        {
            [PreserveSig] int GetPeakValue(out float peak);
        }

        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionManager2
        {
            // IAudioSessionManager
            [PreserveSig] int GetAudioSessionControl(IntPtr sessionGuid, int streamFlags, out IntPtr control);
            [PreserveSig] int GetSimpleAudioVolume(IntPtr sessionGuid, int streamFlags, out IntPtr volume);
            // IAudioSessionManager2 (the rest of it isn't used)
            [PreserveSig] int GetSessionEnumerator([MarshalAs(UnmanagedType.IUnknown)] out object sessionEnum);
        }

        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionEnumerator
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
        }

        [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionControl2
        {
            // IAudioSessionControl — slots only, never called
            [PreserveSig] int GetState(out int state);
            [PreserveSig] int GetDisplayName(out IntPtr name);
            [PreserveSig] int SetDisplayName(IntPtr name, IntPtr eventContext);
            [PreserveSig] int GetIconPath(out IntPtr path);
            [PreserveSig] int SetIconPath(IntPtr path, IntPtr eventContext);
            [PreserveSig] int GetGroupingParam(out Guid param);
            [PreserveSig] int SetGroupingParam(IntPtr param, IntPtr eventContext);
            [PreserveSig] int RegisterAudioSessionNotification(IntPtr client);
            [PreserveSig] int UnregisterAudioSessionNotification(IntPtr client);
            // IAudioSessionControl2
            [PreserveSig] int GetSessionIdentifier(out IntPtr id);
            [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
            [PreserveSig] int GetProcessId(out int pid);
        }
    }
}
