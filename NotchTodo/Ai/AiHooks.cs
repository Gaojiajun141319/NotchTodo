using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;
using NotchTodo.Core;
using static NotchTodo.Core.MiniJson;

namespace NotchTodo.Ai
{
    /// <summary>
    /// Adds / removes NotchTodo's hook entries in Claude Code's settings.json and Codex's hooks.json.
    /// Only entries whose command is "…NotchTodo….exe --hook &lt;source&gt;" are ever touched; everything else
    /// in those files (the user's own hooks, env, plugins…) is kept as is. A one-time backup is made
    /// before the first change, and a file is only rewritten when its content would actually change
    /// (Codex asks you to re-trust hooks whose definition changed).
    /// </summary>
    static class AiHooks
    {
        struct Spec { public string Event, Matcher; public int Timeout; public bool Async; }

        static readonly Spec[] ClaudeSpecs =
        {
            new Spec { Event = "PermissionRequest", Timeout = 3600 },
            // Synchronous: Claude holds its question until we answer it (or hand it back with no output).
            new Spec { Event = "PreToolUse", Matcher = "AskUserQuestion", Timeout = 3600 },
            new Spec { Event = "Notification", Timeout = 15, Async = true },
            new Spec { Event = "Stop", Timeout = 15, Async = true },
        };

        static readonly Spec[] CodexSpecs =
        {
            new Spec { Event = "PermissionRequest", Timeout = 3600 },
            // The desktop app asks for extra permissions through a request_permissions tool instead.
            new Spec { Event = "PreToolUse", Matcher = "request_permissions", Timeout = 15, Async = true },
            // Questions: a hook can't answer them in Codex, so this is a heads-up with the question and its options.
            new Spec { Event = "PreToolUse", Matcher = "request_user_input", Timeout = 15, Async = true },
            new Spec { Event = "Stop", Timeout = 15, Async = true },
        };

        static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        public static string ClaudeDir => Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") is string d && d.Length > 0 ? d : Path.Combine(Home, ".claude");
        public static string CodexDir => Environment.GetEnvironmentVariable("CODEX_HOME") is string d && d.Length > 0 ? d : Path.Combine(Home, ".codex");
        public static string ClaudeFile => Path.Combine(ClaudeDir, "settings.json");
        public static string CodexFile => Path.Combine(CodexDir, "hooks.json");

        public static bool ClaudeFound => Directory.Exists(ClaudeDir);
        public static bool CodexFound => Directory.Exists(CodexDir);

        /// <summary>Brings both config files in line with the settings. Returns a message per problem (empty = fine).</summary>
        public static List<string> Sync(AppSettings s)
        {
            var errors = new List<string>();
            bool claude = s.AiEnabled && s.AiClaude, codex = s.AiEnabled && s.AiCodex;
            if (claude || ClaudeFound) Apply(ClaudeFile, "claude", claude, ClaudeSpecs, "Claude Code", errors);
            if (codex || CodexFound)
            {
                var before = CodexOurHashes();
                Apply(CodexFile, "codex", codex, CodexSpecs, "Codex", errors);
                SyncCodexTrust(before);
            }
            return errors;
        }

        public static bool IsInstalled(string source)
        {
            try
            {
                var path = source == "codex" ? CodexFile : ClaudeFile;
                if (!File.Exists(path)) return false;
                var hooks = Obj(Get(Parse(File.ReadAllText(path, Encoding.UTF8)), "hooks"));
                return hooks != null && hooks.Any(kv => (Arr(kv.Value) ?? new List<object>())
                    .Any(g => (Arr(Get(g, "hooks")) ?? new List<object>()).Any(h => IsOurs(h, source))));
            }
            catch { return false; }
        }

        static void Apply(string path, string source, bool want, Spec[] specs, string label, List<string> errors)
        {
            try
            {
                string before = File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null;
                if (before == null && !want) return;
                JObj root;
                if (string.IsNullOrWhiteSpace(before)) root = new JObj();
                else
                {
                    try { root = Obj(Parse(before)); } catch { root = null; }
                    if (root == null) { errors.Add(label + " 的配置文件不是标准 JSON，没有改动它：" + path); return; }
                }

                var hooks = Obj(root["hooks"]);
                if (hooks != null) RemoveOurs(hooks, source);
                if (want)
                {
                    if (hooks == null) { hooks = new JObj(); root["hooks"] = hooks; }
                    string cmd = Command(source);
                    foreach (var sp in specs)
                    {
                        var arr = Arr(hooks[sp.Event]);
                        if (arr == null) { arr = new List<object>(); hooks[sp.Event] = arr; }
                        var handler = new JObj { ["type"] = "command", ["command"] = cmd };
                        // Codex runs hooks through PowerShell on Windows, where a quoted path needs the call operator.
                        if (source == "codex") handler["commandWindows"] = PowerShellCommand(source);
                        handler["timeout"] = Num(sp.Timeout);
                        if (sp.Async) handler["async"] = True;
                        var group = new JObj();
                        if (sp.Matcher != null) group["matcher"] = sp.Matcher;
                        group["hooks"] = new List<object> { handler };
                        arr.Add(group);
                    }
                }

                string after = Write(root) + "\n";
                if (before != null && Normalize(before) == Normalize(after)) return;
                if (before != null && !File.Exists(path + ".notchtodo-backup")) File.Copy(path, path + ".notchtodo-backup");
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var tmp = path + ".notchtodo-tmp";
                File.WriteAllText(tmp, after, new UTF8Encoding(false));
                File.Copy(tmp, path, true);
                File.Delete(tmp);
            }
            catch (Exception ex)
            {
                Paths.Log(ex);
                errors.Add("写入 " + label + " 配置失败：" + ex.Message);
            }
        }

        static string Normalize(string s) => s.Replace("\r\n", "\n").Trim();

        /// <summary>Drops our handlers; drops a group or event list only when we emptied it.</summary>
        static void RemoveOurs(JObj hooks, string source)
        {
            foreach (var key in hooks.Select(kv => kv.Key).ToList())
            {
                var arr = Arr(hooks[key]);
                if (arr == null) continue;
                bool touched = false;
                foreach (var g in arr.ToList())
                {
                    var inner = Arr(Get(g, "hooks"));
                    if (inner == null) continue;
                    int removed = inner.RemoveAll(h => IsOurs(h, source));
                    if (removed > 0) { touched = true; if (inner.Count == 0) arr.Remove(g); }
                }
                if (touched && arr.Count == 0) hooks.Remove(key);
            }
        }

        static bool IsOurs(object handler, string source)
        {
            var c = Str(Get(handler, "command")) ?? "";
            return c.IndexOf("--hook " + source, StringComparison.OrdinalIgnoreCase) >= 0
                && c.IndexOf("notchtodo", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// Forward slashes and no spaces, so the same string works in Git Bash, PowerShell and cmd
        /// (paths with spaces fall back to the 8.3 short name).
        /// </summary>
        static string Command(string source)
        {
            string exe = Process.GetCurrentProcess().MainModule.FileName;
            if (exe.IndexOf(' ') >= 0)
            {
                var sb = new StringBuilder(520);
                if (GetShortPathName(exe, sb, sb.Capacity) > 0 && sb.ToString().IndexOf(' ') < 0) exe = sb.ToString();
                else exe = "\"" + exe + "\"";
            }
            // The 8.3 name may hide "NotchTodo"; keep it findable for removal.
            string tag = exe.IndexOf("notchtodo", StringComparison.OrdinalIgnoreCase) >= 0 ? "" : " --from NotchTodo";
            return exe.Replace('\\', '/') + " --hook " + source + tag;
        }

        /// <summary>PowerShell form: &amp; 'C:/path with spaces/NotchTodo.exe' --hook codex</summary>
        static string PowerShellCommand(string source)
        {
            string exe = Process.GetCurrentProcess().MainModule.FileName.Replace('\\', '/');
            return "& '" + exe.Replace("'", "''") + "' --hook " + source;
        }

        // ---------------------------------------------------------------- Codex hook trust
        //
        // Codex only runs a hooks.json handler once the user has trusted it (Settings → Hooks or /hooks).
        // Trust is stored in config.toml as [hooks.state.'<hooks.json>:<event>:<group>:<handler>']
        // trusted_hash = "sha256:…". Turning on 接入 Codex is that consent, so we write the same entry
        // that Codex's own "Trust" action writes. The hash mirrors codex-rs hook_hash() +
        // version_for_toml() (checked against rust-v0.163.0 and 0.179.0-alpha.5).

        public static string CodexConfigFile => Path.Combine(CodexDir, "config.toml");

        /// <summary>True when Codex's hooks.json has NotchTodo handlers and every one of them is trusted in config.toml.</summary>
        public static bool CodexTrusted()
        {
            try
            {
                var ours = CodexOurHashes();
                if (ours == null || ours.Count == 0) return false;
                var doc = TomlDoc.Load(CodexConfigFile);
                if (doc == null) return false;
                var tables = doc.Tables(out _);
                return ours.All(kv => tables.FirstOrDefault(t => t.Key == kv.Key)?.Hash == kv.Value);
            }
            catch (Exception ex) { Paths.Log(ex); return false; }
        }

        static readonly Dictionary<string, string> CodexEventLabels = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["PreToolUse"] = "pre_tool_use", ["PermissionRequest"] = "permission_request", ["PostToolUse"] = "post_tool_use",
            ["PreCompact"] = "pre_compact", ["PostCompact"] = "post_compact", ["PreModelRequest"] = "pre_model_request",
            ["PostModelRequest"] = "post_model_request", ["SessionStart"] = "session_start", ["SessionEnd"] = "session_end",
            ["UserPromptSubmit"] = "user_prompt_submit", ["SubagentStart"] = "subagent_start", ["SubagentStop"] = "subagent_stop",
            ["Stop"] = "stop", ["Interrupt"] = "interrupt",
        };

        /// <summary>Maps hook-state key → current trusted_hash for each of our handlers in Codex's hooks.json. Null if the file is missing or unreadable.</summary>
        static Dictionary<string, string> CodexOurHashes()
        {
            try
            {
                if (!File.Exists(CodexFile)) return null;
                var hooks = Obj(Get(Parse(File.ReadAllText(CodexFile, Encoding.UTF8)), "hooks"));
                var result = new Dictionary<string, string>(StringComparer.Ordinal);
                if (hooks == null) return result;
                string source = CodexKeySource();
                foreach (var kv in hooks)
                {
                    if (!CodexEventLabels.TryGetValue(kv.Key, out var label)) continue;
                    var groups = Arr(kv.Value);
                    if (groups == null) continue;
                    for (int g = 0; g < groups.Count; g++)
                    {
                        var handlers = Arr(Get(groups[g], "hooks"));
                        if (handlers == null) continue;
                        for (int h = 0; h < handlers.Count; h++)
                        {
                            if (!IsOurs(handlers[h], "codex")) continue;
                            var hash = CodexHookHash(kv.Key, label, Get(groups[g], "matcher") as string, Obj(handlers[h]));
                            if (hash != null) result[source + ":" + label + ":" + g + ":" + h] = hash;
                        }
                    }
                }
                return result;
            }
            catch (Exception ex) { Paths.Log(ex); return null; }
        }

        /// <summary>
        /// The hooks.json path as Codex writes it in hook-state keys. Codex canonicalises CODEX_HOME
        /// (resolving symlinks and junctions) but uses the default %USERPROFILE%\.codex exactly as it is.
        /// </summary>
        static string CodexKeySource()
        {
            string env = Environment.GetEnvironmentVariable("CODEX_HOME");
            string dir = string.IsNullOrEmpty(env)
                ? Path.GetFullPath(Path.Combine(Home, ".codex"))
                : FinalPath(env) ?? Path.GetFullPath(env);
            return Path.Combine(dir, "hooks.json");
        }

        /// <summary>Same as Rust's std::fs::canonicalize on Windows, minus the \\?\ prefix (which Codex strips too).</summary>
        static string FinalPath(string dir)
        {
            using (var h = CreateFile(dir, 0, 7, IntPtr.Zero, 3 /* OPEN_EXISTING */, 0x02000000 /* BACKUP_SEMANTICS */, IntPtr.Zero))
            {
                if (h.IsInvalid) return null;
                var sb = new StringBuilder(1024);
                int n = GetFinalPathNameByHandle(h, sb, sb.Capacity, 0);
                if (n <= 0 || n >= sb.Capacity) return null;
                string p = sb.ToString();
                if (p.StartsWith(@"\\?\UNC\", StringComparison.Ordinal)) return @"\\" + p.Substring(8);
                if (p.StartsWith(@"\\?\", StringComparison.Ordinal)) return p.Substring(4);
                return p;
            }
        }

        /// <summary>
        /// Codex's trust hash for one handler. Codex normalises the handler first: commandWindows replaces
        /// command, timeout gets its default and clamp, and unset optional fields are dropped. It then
        /// builds {event_name, hooks:[handler], matcher?}, writes it as compact JSON with keys sorted
        /// and non-ASCII left as is, and returns "sha256:" + the hex SHA-256 of the UTF-8 bytes.
        /// </summary>
        static string CodexHookHash(string evt, string label, string matcher, JObj handler)
        {
            if (handler == null || Str(handler["type"]) != "command") return null;
            string command = Str(handler["commandWindows"]) ?? Str(handler["command_windows"]) ?? Str(handler["command"]);
            if (command == null || command.Trim().Length == 0) return null;
            long? t = Long(handler["timeout"]);
            long timeout = evt == "SessionEnd" || evt == "Interrupt" ? Math.Min(Math.Max(t ?? 1, 1), 3) : Math.Max(t ?? 600, 1);
            var h = new SortedDictionary<string, object>(StringComparer.Ordinal)
            {
                ["type"] = "command",
                ["command"] = command,
                ["timeout"] = timeout,
                ["async"] = (handler["async"] as JRaw)?.Text == "true",
            };
            if (Str(handler["statusMessage"]) is string status) h["statusMessage"] = status;
            if (Str(handler["onFailure"]) is string onFailure) h["onFailure"] = onFailure;
            if ((handler["includeWorkspaceRoots"] as JRaw)?.Text == "true") h["includeWorkspaceRoots"] = true;
            if (Long(handler["additionalContextLimit"]) is long limit && limit != 2500
                && (evt == "PreToolUse" || evt == "PostToolUse" || evt == "SessionStart" || evt == "UserPromptSubmit" || evt == "SubagentStart"))
                h["additionalContextLimit"] = limit;
            var identity = new SortedDictionary<string, object>(StringComparer.Ordinal)
            {
                ["event_name"] = label,
                ["hooks"] = new List<object> { h },
            };
            if (matcher != null && evt != "UserPromptSubmit" && evt != "Stop" && evt != "Interrupt") identity["matcher"] = matcher;
            var sb = new StringBuilder();
            CanonJson(sb, identity);
            using (var sha = SHA256.Create())
                return "sha256:" + string.Concat(sha.ComputeHash(new UTF8Encoding(false).GetBytes(sb.ToString())).Select(b => b.ToString("x2")));
        }

        static long? Long(object v) =>
            v is JRaw r && long.TryParse(r.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : (long?)null;

        /// <summary>Writes JSON the way serde_json does (escapes only ", \ and control characters).</summary>
        static void CanonJson(StringBuilder sb, object v)
        {
            switch (v)
            {
                case string s:
                    sb.Append('"');
                    foreach (char c in s)
                    {
                        switch (c)
                        {
                            case '"': sb.Append("\\\""); break;
                            case '\\': sb.Append("\\\\"); break;
                            case '\b': sb.Append("\\b"); break;
                            case '\f': sb.Append("\\f"); break;
                            case '\n': sb.Append("\\n"); break;
                            case '\r': sb.Append("\\r"); break;
                            case '\t': sb.Append("\\t"); break;
                            default:
                                if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                                else sb.Append(c);
                                break;
                        }
                    }
                    sb.Append('"');
                    break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case long n: sb.Append(n.ToString(CultureInfo.InvariantCulture)); break;
                case SortedDictionary<string, object> o:
                    sb.Append('{');
                    bool first = true;
                    foreach (var kv in o)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        CanonJson(sb, kv.Key);
                        sb.Append(':');
                        CanonJson(sb, kv.Value);
                    }
                    sb.Append('}');
                    break;
                case List<object> a:
                    sb.Append('[');
                    for (int i = 0; i < a.Count; i++) { if (i > 0) sb.Append(','); CanonJson(sb, a[i]); }
                    sb.Append(']');
                    break;
                default: throw new ArgumentException("unsupported value " + v);
            }
        }

        /// <summary>
        /// After hooks.json has been written, records trust for our current handlers. It also removes
        /// trust entries we wrote earlier if they no longer point at one of our handlers: same key and
        /// same hash as one of our handlers before this sync. Never throws.
        /// </summary>
        static void SyncCodexTrust(Dictionary<string, string> before)
        {
            try
            {
                var now = CodexOurHashes();
                if (now == null && File.Exists(CodexFile)) return; // unreadable now: leave config.toml alone
                now = now ?? new Dictionary<string, string>(StringComparer.Ordinal);
                var stale = new Dictionary<string, string>(StringComparer.Ordinal);
                if (before != null)
                    foreach (var kv in before)
                        if (!now.ContainsKey(kv.Key)) stale[kv.Key] = kv.Value;
                if (now.Count == 0 && stale.Count == 0) return;

                string path = CodexConfigFile;
                var doc = TomlDoc.Load(path);
                if (doc == null) { Paths.Log(new Exception("Codex config.toml 不是 UTF-8，跳过自动信任 hooks")); return; }
                if (doc.Edit(now, stale)) doc.Save(path);
            }
            catch (Exception ex) { Paths.Log(ex); }
        }

        /// <summary>
        /// Line-based editor for the [hooks.state.'…'] tables in Codex's config.toml. Every other line
        /// is kept byte for byte, including encoding, BOM and line endings. The file holds the user's
        /// tokens, so its content is never logged.
        /// </summary>
        sealed class TomlDoc
        {
            public sealed class Table { public int Header, End, HashLine = -1; public string Key, Hash; }

            List<string> lines;   // split on '\n'; each line keeps its own '\r'
            string original;
            bool bom, exists, crlf;
            string Cr => crlf ? "\r" : "";

            static readonly Regex HeaderRx = new Regex(@"^\[\s*hooks\s*\.\s*state\s*\.\s*(?:'([^']*)'|""((?:[^""\\]|\\.)*)"")\s*\]\s*(?:#.*)?$");
            static readonly Regex HashKeyRx = new Regex(@"^\s*trusted_hash\s*=");
            static readonly Regex HashRx = new Regex(@"^\s*trusted_hash\s*=\s*(?:""([^""\\]*)""|'([^']*)')\s*(?:#.*)?$");
            static readonly Regex RootHooksRx = new Regex(@"^(hooks|""hooks""|'hooks')\s*[.=]");
            static readonly Regex InlineStateRx = new Regex(@"^(state|""state""|'state')\s*[.=]");

            /// <summary>Null when the file isn't valid UTF-8. A missing file loads as an empty document.</summary>
            public static TomlDoc Load(string path)
            {
                var d = new TomlDoc();
                string text = "";
                if (File.Exists(path))
                {
                    d.exists = true;
                    var bytes = File.ReadAllBytes(path);
                    d.bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
                    int skip = d.bom ? 3 : 0;
                    try { text = new UTF8Encoding(false, true).GetString(bytes, skip, bytes.Length - skip); }
                    catch (DecoderFallbackException) { return null; }
                }
                int nl = text.IndexOf('\n');
                d.crlf = nl > 0 && text[nl - 1] == '\r';
                d.original = text;
                d.lines = text.Split('\n').ToList();
                return d;
            }

            static bool Meaningful(string line) { var t = line.Trim(); return t.Length > 0 && !t.StartsWith("#"); }

            static int Occurrences(string s, string sub)
            {
                int n = 0;
                for (int i = s.IndexOf(sub, StringComparison.Ordinal); i >= 0; i = s.IndexOf(sub, i + sub.Length, StringComparison.Ordinal)) n++;
                return n;
            }

            /// <summary>
            /// Returns all [hooks.state.'…'] tables. Sets unsafeLayout when hooks or hooks.state are written
            /// inline (e.g. hooks = {…}); adding a [hooks.state.'…'] table would then make the file invalid.
            /// </summary>
            public List<Table> Tables(out bool unsafeLayout)
            {
                unsafeLayout = false;
                var headers = new List<int>();
                string multi = null, currentHeader = null;
                for (int i = 0; i < lines.Count; i++)
                {
                    string l = lines[i].TrimEnd('\r');
                    if (multi != null) { if (Occurrences(l, multi) % 2 == 1) multi = null; continue; }
                    string t = l.Trim();
                    if (t.StartsWith("#")) continue;
                    if (t.StartsWith("[")) { headers.Add(i); currentHeader = Regex.Replace(t, @"\s+|#.*$", ""); continue; }
                    if (currentHeader == null && RootHooksRx.IsMatch(t)) unsafeLayout = true;
                    if (currentHeader == "[hooks]" && InlineStateRx.IsMatch(t)) unsafeLayout = true;
                    if (Occurrences(l, "\"\"\"") % 2 == 1) multi = "\"\"\"";
                    else if (Occurrences(l, "'''") % 2 == 1) multi = "'''";
                }

                var tables = new List<Table>();
                for (int k = 0; k < headers.Count; k++)
                {
                    int start = headers[k], end = k + 1 < headers.Count ? headers[k + 1] : lines.Count;
                    var m = HeaderRx.Match(lines[start].TrimEnd('\r').Trim());
                    if (!m.Success) continue;
                    var table = new Table { Header = start, End = end, Key = m.Groups[1].Success ? m.Groups[1].Value : Unescape(m.Groups[2].Value) };
                    for (int i = start + 1; i < end; i++)
                    {
                        string l = lines[i].TrimEnd('\r');
                        if (!HashKeyRx.IsMatch(l)) continue;
                        table.HashLine = i;
                        var hm = HashRx.Match(l);
                        if (hm.Success) table.Hash = hm.Groups[1].Success ? hm.Groups[1].Value : hm.Groups[2].Value;
                        break;
                    }
                    tables.Add(table);
                }
                return tables;
            }

            /// <summary>Applies the wanted trust entries and drops the stale ones. Returns whether anything changed.</summary>
            public bool Edit(Dictionary<string, string> want, Dictionary<string, string> stale)
            {
                var tables = Tables(out bool unsafeLayout);
                if (unsafeLayout) { Paths.Log(new Exception("Codex config.toml 里 hooks 是内联写法，无法安全修改，跳过自动信任")); return false; }

                // 1. Drop stale entries (bottom-up so indices stay valid).
                foreach (var t in tables.Where(t => t.Hash != null && !want.ContainsKey(t.Key)
                             && stale.TryGetValue(t.Key, out var old) && old == t.Hash).OrderByDescending(t => t.Header))
                {
                    bool otherKeys = false;
                    int lastContent = t.Header;
                    for (int i = t.Header + 1; i < t.End; i++)
                    {
                        if (!Meaningful(lines[i])) continue;
                        lastContent = i;
                        if (i != t.HashLine) otherKeys = true;
                    }
                    if (otherKeys) { lines.RemoveAt(t.HashLine); continue; } // keep e.g. enabled = false
                    lines.RemoveRange(t.Header, lastContent - t.Header + 1);
                    // Collapse the blank line left on both sides.
                    if (t.Header > 0 && t.Header < lines.Count && lines[t.Header - 1].Trim().Length == 0 && lines[t.Header].Trim().Length == 0)
                        lines.RemoveAt(t.Header - 1);
                }

                // 2. Update existing tables (bottom-up: inserting a missing hash line shifts later lines).
                tables = Tables(out _);
                var missing = new List<string>();
                var updates = new List<KeyValuePair<Table, string>>();
                foreach (var kv in want)
                {
                    var t = tables.FirstOrDefault(x => x.Key == kv.Key);
                    if (t == null) missing.Add(kv.Key);
                    else if (t.Hash != kv.Value) updates.Add(new KeyValuePair<Table, string>(t, kv.Value));
                }
                foreach (var u in updates.OrderByDescending(u => u.Key.Header))
                {
                    var t = u.Key;
                    string line = "trusted_hash = " + Basic(u.Value);
                    if (t.HashLine >= 0) lines[t.HashLine] = line + (lines[t.HashLine].EndsWith("\r") ? "\r" : "");
                    else lines.Insert(t.Header + 1, line + Cr);
                }

                // 3. Add missing tables after the last hooks.state table, or at the end of the file.
                if (missing.Count > 0)
                {
                    string text = string.Join("\n", lines);
                    var block = new List<string>();
                    foreach (var key in missing)
                    {
                        // Written some other way (e.g. as a dotted key under [hooks.state])? Leave it alone.
                        if (text.Contains("'" + key + "'") || text.Contains(Basic(key))) continue;
                        block.Add("");
                        block.Add("[hooks.state." + KeyText(key) + "]");
                        block.Add("trusted_hash = " + Basic(want[key]));
                    }
                    if (block.Count > 0)
                    {
                        tables = Tables(out _);
                        int at = lines.Count;
                        if (tables.Count > 0)
                        {
                            var last = tables[tables.Count - 1];
                            at = last.Header;
                            for (int i = last.Header + 1; i < last.End; i++) if (Meaningful(lines[i])) at = i;
                            at++;
                        }
                        else if (lines[lines.Count - 1].Length == 0) at = lines.Count - 1; // before the final newline
                        if (at >= lines.Count)
                        {
                            // Inserting after a last line that has no newline: give it one first.
                            lines[lines.Count - 1] += Cr;
                            lines.Add("");
                            at = lines.Count - 1;
                        }
                        if (at == 0 || lines[at - 1].Trim().Length == 0) block.RemoveAt(0);
                        lines.InsertRange(at, block.Select(l => l + Cr));
                    }
                }

                return string.Join("\n", lines) != original;
            }

            public void Save(string path)
            {
                string text = string.Join("\n", lines);
                if (exists && !File.Exists(path + ".notchtodo-backup")) File.Copy(path, path + ".notchtodo-backup");
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var tmp = path + ".notchtodo-tmp";
                File.WriteAllText(tmp, text, new UTF8Encoding(bom));
                File.Copy(tmp, path, true);
                File.Delete(tmp);
            }

            static string KeyText(string key) =>
                key.IndexOf('\'') < 0 && !key.Any(c => (c < 0x20 && c != '\t') || c == 0x7F) ? "'" + key + "'" : Basic(key);

            static string Basic(string s)
            {
                var sb = new StringBuilder("\"");
                foreach (char c in s)
                {
                    if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                    else if (c < 0x20 || c == 0x7F) sb.Append("\\u").Append(((int)c).ToString("X4"));
                    else sb.Append(c);
                }
                return sb.Append('"').ToString();
            }

            static string Unescape(string s)
            {
                var sb = new StringBuilder();
                for (int i = 0; i < s.Length; i++)
                {
                    char c = s[i];
                    if (c != '\\' || i + 1 >= s.Length) { sb.Append(c); continue; }
                    char e = s[++i];
                    switch (e)
                    {
                        case 'b': sb.Append('\b'); break;
                        case 't': sb.Append('\t'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'r': sb.Append('\r'); break;
                        case 'e': sb.Append('\u001B'); break;
                        case 'u' when i + 4 < s.Length:
                            sb.Append((char)Convert.ToInt32(s.Substring(i + 1, 4), 16)); i += 4; break;
                        case 'U' when i + 8 < s.Length:
                            sb.Append(char.ConvertFromUtf32(Convert.ToInt32(s.Substring(i + 1, 8), 16))); i += 8; break;
                        default: sb.Append(e); break;
                    }
                }
                return sb.ToString();
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern int GetFinalPathNameByHandle(SafeFileHandle handle, StringBuilder path, int size, int flags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern int GetShortPathName(string longPath, StringBuilder shortPath, int bufferLength);
    }
}
