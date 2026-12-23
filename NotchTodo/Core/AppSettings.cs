using System;
using System.Linq;
using System.Runtime.Serialization;
using System.Windows.Media;

namespace NotchTodo.Core
{
    /// <summary>
    /// Everything the user can customise. Stored as settings.json next to the data.
    /// Missing keys fall back to defaults (OnDeserializing runs before values are read).
    /// </summary>
    [DataContract]
    public sealed class AppSettings
    {
        // ---- Collapsed (notch) ----
        [DataMember] public double CollapsedWidth;
        [DataMember] public double CollapsedHeight;
        [DataMember] public double CollapsedRadius;
        /// <summary>Concave "ear" radius where the notch meets the screen edge.</summary>
        [DataMember] public double EarRadius;
        [DataMember] public string CollapsedColor;

        // ---- Expanded (note) ----
        [DataMember] public double ExpandedWidth;
        [DataMember] public double ExpandedRadius;
        [DataMember] public string ExpandedColor;
        [DataMember] public string TextColor;
        /// <summary>Checkbox, tick, alarm and focus ring colour.</summary>
        [DataMember] public string AccentColor;
        /// <summary>Alarm glyph colour (missed reminders are always red).</summary>
        [DataMember] public string AlarmColor;
        /// <summary>Background of the floating reminder card.</summary>
        [DataMember] public string SheetColor;
        /// <summary>Id of the theme last applied ("graphite", "sunny", or a custom file name). Informational: colours/radii above win.</summary>
        [DataMember] public string Theme;
        /// <summary>Look of the settings window, About and the tray menu: "dark" | "light".</summary>
        [DataMember] public string UiTheme;
        /// <summary>"auto" = grows with items up to ExpandedMaxHeight; "fixed" = always FixedHeight.</summary>
        [DataMember] public string HeightMode;
        [DataMember] public double ExpandedMaxHeight;
        [DataMember] public double FixedHeight;
        [DataMember] public bool Shadow;

        // ---- Text ----
        [DataMember] public string FontFamily;
        [DataMember] public double FontSize;
        /// <summary>Max lines per todo before it is truncated (2-4).</summary>
        [DataMember] public int MaxLines;
        [DataMember] public string EmptyHint;

        // ---- Behaviour ----
        [DataMember] public int HoverDelayMs;
        /// <summary>Turn off the little bulge that follows the pointer over the collapsed notch.</summary>
        [DataMember] public bool HoverBulgeOff;
        /// <summary>0-5000 ms after the mouse leaves before collapsing.</summary>
        [DataMember] public int CollapseDelayMs;
        /// <summary>Horizontal position of the notch centre on its screen, 0..1.</summary>
        [DataMember] public double PositionRatio;
        /// <summary>Screen device name (e.g. \\.\DISPLAY2). Empty = primary screen.</summary>
        [DataMember] public string Monitor;
        [DataMember] public bool HideOnFullscreen;
        /// <summary>When another window reaches the notch: "off" | "yield" (shrink to a thin line) | "reserve" (reserve a strip like the taskbar).</summary>
        [DataMember] public string AvoidMode;
        [DataMember] public bool AutoStart;
        [DataMember] public bool ReduceMotion;   // pre-1.0; migrated into MotionLevel
        /// <summary>"performance" (性能优先) | "balanced" (均衡) | "effects" (效果优先).</summary>
        [DataMember] public string MotionLevel;
        [DataMember] public int HistoryRetentionDays;

        // ---- Notch content ----
        /// <summary>"blank" | "motto" | "ticker" | "clock" | "next" | "count" | "breath" | "smart"</summary>
        [DataMember] public string NotchContent;
        [DataMember] public string Motto;
        [DataMember] public string TickerDotColor;

        // ---- Docking / shape extras ----
        /// <summary>"top" | "bottom" | "left" | "right"</summary>
        [DataMember] public string Edge;
        [DataMember] public double CollapsedOpacity;
        [DataMember] public double ExpandedOpacity;
        [DataMember] public double InputRadius;
        [DataMember] public double CheckboxRadius;
        /// <summary>Seconds after the mouse leaves before collapsing even while typing/undo is pending. 0 = never.</summary>
        [DataMember] public int ForceCollapseSeconds;

        // ---- Reminders ----
        /// <summary>Ask "set an alarm?" when a new todo looks time-related.</summary>
        [DataMember] public bool ReminderPrompt;
        [DataMember] public int ReminderCount;
        [DataMember] public int ReminderIntervalMin;
        /// <summary>"system" | "custom" | "none" | embedded chime ID</summary>
        [DataMember] public string ReminderSound;
        [DataMember] public string ReminderSoundFile;
        /// <summary>Notch drops down briefly with the reminder text.</summary>
        [DataMember] public bool ReminderNotchBanner;

        // ---- Music ----
        /// <summary>Show what's playing (system media session / known players).</summary>
        [DataMember] public bool FontMoved;
        [DataMember] public bool MusicEnabled;
        /// <summary>Look up time-synced lyrics online.</summary>
        [DataMember] public bool MusicLyrics;
        /// <summary>While music plays, the notch shows it and the note opens on the music page.</summary>
        [DataMember] public bool MusicFirst;
        [DataMember] public bool MusicLyricsShown;
        /// <summary>Folder for the lyrics\ and covers\ caches. "" = the data folder.</summary>
        /// <summary>Collapsed notch while music plays: false = rolling lyrics (default), true = "song — artist" only.</summary>
        [DataMember] public bool MusicNotchTitleOnly;
        public bool MusicNotchLyrics { get => !MusicNotchTitleOnly; set => MusicNotchTitleOnly = !value; }
        [DataMember] public string MusicCacheDir;
        /// <summary>Cache size cap in MB (5-2000); the least recently used songs go first.</summary>
        [DataMember] public int MusicCacheMB;
        /// <summary>Drop cached songs unused for this many days (0-365, 0 = never by age).</summary>
        [DataMember] public int MusicCacheDays;

        // ---- AI assistants (Claude Code / Codex hooks) ----
        [DataMember] public bool AiEnabled;
        [DataMember] public bool AiClaude;
        [DataMember] public bool AiCodex;
        /// <summary>Per tool: show permission requests and questions.</summary>
        [DataMember] public bool AiClaudeAsk, AiCodexAsk;
        /// <summary>Per tool: show "reply finished".</summary>
        [DataMember] public bool AiClaudeDone, AiCodexDone;
        /// <summary>Per tool: allow / deny right on the notch (otherwise just a heads-up).</summary>
        [DataMember] public bool AiClaudeApprove, AiCodexApprove;
        /// <summary>豆包 desktop (read from its window, no hooks): on, permission cards, approve on the notch, replies.</summary>
        [DataMember] public bool AiDoubao, AiDoubaoAsk, AiDoubaoApprove, AiDoubaoDone;
        [DataMember] public bool AiSound;
        [DataMember] public string AiTone;
        [DataMember] public string AiSoundFile;
        /// <summary>Minutes a permission request waits on the notch before it is handed back to the tool.</summary>
        [DataMember] public int AiWaitMinutes;

        public AppSettings() => SetDefaults();

        [OnDeserializing]
        void OnDeserializing(StreamingContext c) => SetDefaults();

        void SetDefaults()
        {
            CollapsedWidth = 200; CollapsedHeight = 30; CollapsedRadius = 12; EarRadius = 8;
            CollapsedColor = "#FF000000";

            ExpandedWidth = 300; ExpandedRadius = 22;
            // Theme C "石墨琥珀": graphite note, light text, amber accents.
            ExpandedColor = "#FF1C1C1E"; TextColor = "#FFF2F2F2"; AccentColor = "#FFF8B733";
            AlarmColor = "#FFF8B733"; SheetColor = "#FA2C2C2E"; Theme = "graphite"; UiTheme = "dark";
            HeightMode = "auto"; ExpandedMaxHeight = 440; FixedHeight = 360; Shadow = true;

            FontFamily = DefaultFont(); FontSize = 15; MaxLines = 2;
            EmptyHint = "好记性不如烂键盘";

            HoverDelayMs = 120; CollapseDelayMs = 0;
            PositionRatio = 0.5; Monitor = "";
            HideOnFullscreen = true; AutoStart = true; ReduceMotion = false; AvoidMode = "yield"; MotionLevel = "balanced";
            HistoryRetentionDays = 30;

            NotchContent = "blank"; Motto = "Stay hungry, stay foolish."; TickerDotColor = "#FF34C759";

            Edge = "top"; CollapsedOpacity = 1; ExpandedOpacity = 1;
            InputRadius = 8; CheckboxRadius = 4; ForceCollapseSeconds = 10;

            ReminderPrompt = true; ReminderCount = 3; ReminderIntervalMin = 5;
            ReminderSound = "system"; ReminderSoundFile = ""; ReminderNotchBanner = true;

            MusicEnabled = true; MusicLyrics = true; MusicFirst = true; MusicLyricsShown = true;
            MusicCacheDir = ""; MusicCacheMB = 50; MusicCacheDays = 30;
            AiEnabled = false; AiClaude = true; AiCodex = true;
            AiClaudeAsk = AiCodexAsk = true; AiClaudeDone = AiCodexDone = true; AiClaudeApprove = AiCodexApprove = true;
            AiDoubao = AiDoubaoAsk = AiDoubaoApprove = AiDoubaoDone = true;
            AiSound = false; AiTone = "system"; AiSoundFile = ""; AiWaitMinutes = 10;
        }

        public bool IsHorizontalEdge => Edge == "top" || Edge == "bottom";

        /// <summary>
        /// Preferred UI fonts, best first: MiSans installed in Windows, then the copy shipped in Fonts\
        /// ("./#MiSans", resolved against <see cref="BundledFontsUri"/>), then look-alikes, then the Windows default.
        /// Only meaningful through <see cref="MakeFont"/>, which supplies the base URI.
        /// </summary>
        public const string FontChain = "MiSans, ./#MiSans, HarmonyOS Sans SC, Microsoft YaHei UI, Microsoft YaHei, Segoe UI";

        static readonly string FontsDir = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Fonts");

        /// <summary>file:///…/Fonts/ next to the exe — base URI for the bundled MiSans (loaded privately, never installed).</summary>
        public static readonly Uri BundledFontsUri = new Uri(FontsDir + System.IO.Path.DirectorySeparatorChar);

        public static bool HasBundledMiSans => System.IO.File.Exists(System.IO.Path.Combine(FontsDir, "MiSans-Regular.ttf"));

        /// <summary>The user's font followed by the fallback chain, with the bundled MiSans reachable.</summary>
        public static FontFamily MakeFont(string preferred = null) =>
            new FontFamily(BundledFontsUri, string.IsNullOrWhiteSpace(preferred) ? FontChain : preferred + ", " + FontChain);

        public static string DefaultFont()
        {
            try
            {
                if (HasBundledMiSans) return "MiSans";
                var have = new System.Collections.Generic.HashSet<string>(System.Windows.Media.Fonts.SystemFontFamilies.Select(f => f.Source), StringComparer.OrdinalIgnoreCase);
                foreach (var f in new[] { "MiSans", "HarmonyOS Sans SC" }) if (have.Contains(f)) return f;
            }
            catch { }
            return "Microsoft YaHei UI";
        }

        public void Sanitize()
        {
            CollapsedWidth = Clamp(CollapsedWidth, 60, 800);
            CollapsedHeight = Clamp(CollapsedHeight, 6, 80);
            CollapsedRadius = Clamp(CollapsedRadius, 0, 40);
            EarRadius = Clamp(EarRadius, 0, 30);
            ExpandedWidth = Clamp(ExpandedWidth, 180, 900);
            ExpandedRadius = Clamp(ExpandedRadius, 0, 60);
            ExpandedMaxHeight = Clamp(ExpandedMaxHeight, 140, 1400);
            FixedHeight = Clamp(FixedHeight, 140, 1400);
            FontSize = Clamp(FontSize, 9, 32);
            MaxLines = (int)Clamp(MaxLines, 2, 4);
            HoverDelayMs = (int)Clamp(HoverDelayMs, 0, 2000);
            CollapseDelayMs = (int)Clamp(CollapseDelayMs, 0, 5000);
            PositionRatio = Clamp(PositionRatio, 0, 1);
            HistoryRetentionDays = (int)Clamp(HistoryRetentionDays, 0, 3650);
            if (HeightMode != "fixed") HeightMode = "auto";
            if (Array.IndexOf(new[] { "motto", "ticker", "clock", "next", "count", "breath", "smart" }, NotchContent) < 0) NotchContent = "blank";
            // MiSans replaced YaHei as the default; move people still on the old default along with it.
            if (string.IsNullOrWhiteSpace(FontFamily) || (FontFamily == "Microsoft YaHei UI" && !FontMoved)) FontFamily = DefaultFont();
            FontMoved = true;
            if (MotionLevel != "performance" && MotionLevel != "balanced" && MotionLevel != "effects")
                MotionLevel = ReduceMotion ? "performance" : "balanced";
            ReduceMotion = MotionLevel == "performance";
            if (EmptyHint == null) EmptyHint = "";
            if (Motto == null) Motto = "";
            if (Monitor == null) Monitor = "";
            if (Edge != "bottom" && Edge != "left" && Edge != "right") Edge = "top";
            if (string.IsNullOrWhiteSpace(AccentColor)) AccentColor = "#FFF8B733";
            if (string.IsNullOrWhiteSpace(AlarmColor)) AlarmColor = AccentColor;
            if (string.IsNullOrWhiteSpace(SheetColor)) SheetColor = "#FA2C2C2E";
            if (Theme == null) Theme = "";
            if (AvoidMode != "off" && AvoidMode != "reserve") AvoidMode = "yield";
            if (UiTheme != "light") UiTheme = "dark";
            CollapsedOpacity = Clamp(CollapsedOpacity, 0.1, 1);
            ExpandedOpacity = Clamp(ExpandedOpacity, 0.3, 1);
            InputRadius = Clamp(InputRadius, 0, 20);
            CheckboxRadius = Clamp(CheckboxRadius, 0, 8);
            ForceCollapseSeconds = (int)Clamp(ForceCollapseSeconds, 0, 600);
            ReminderCount = (int)Clamp(ReminderCount, 1, 20);
            ReminderIntervalMin = (int)Clamp(ReminderIntervalMin, 1, 240);
            ReminderSound = Chimes.Valid(ReminderSound);
            AiTone = Chimes.Valid(AiTone);
            if (AiSoundFile == null) AiSoundFile = "";
            if (ReminderSoundFile == null) ReminderSoundFile = "";
            AiWaitMinutes = (int)Clamp(AiWaitMinutes, 1, 50);
            MusicCacheDir = (MusicCacheDir ?? "").Trim();
            MusicCacheMB = (int)Clamp(MusicCacheMB, 5, 2000);
            MusicCacheDays = (int)Clamp(MusicCacheDays, 0, 365);
        }

        static double Clamp(double v, double lo, double hi) =>
            double.IsNaN(v) ? lo : Math.Max(lo, Math.Min(hi, v));

        public static Color ParseColor(string s, Color fallback)
        {
            try { return (Color)ColorConverter.ConvertFromString(s); }
            catch { return fallback; }
        }

        public static AppSettings Load()
        {
            var s = Json.Load<AppSettings>(Paths.SettingsFile);
            s.Sanitize();
            if (!System.IO.File.Exists(Paths.SettingsFile)) Save(s);
            return s;
        }

        public static void Save(AppSettings s)
        {
            try { Json.Save(Paths.SettingsFile, s); }
            catch (Exception ex) { Paths.Log(ex); }
        }
    }
}
