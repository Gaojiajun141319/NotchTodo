using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Threading;
using NotchTodo.Core;
using static NotchTodo.Core.MiniJson;

namespace NotchTodo.Ai
{
    enum AiKind { Permission, Ask, Done }

    /// <summary>One multiple-choice question an AI asked (Claude's AskUserQuestion, a Codex / 豆包 choice card).</summary>
    sealed class AiQuestion
    {
        public string Header = "", Text = "";
        public bool Multi;
        public List<AiOption> Options = new List<AiOption>();
    }

    sealed class AiOption { public string Label = "", Description = ""; }

    /// <summary>One thing an AI coding tool told us through its hook: a permission request, a question, or a finished reply.</summary>
    sealed class AiEvent
    {
        public string Source;          // "claude" | "codex" | "doubao"
        public AiKind Kind;
        public string Project = "";    // last folder of the session's working directory
        public string Cwd = "";
        public string Title = "";      // 想运行命令 / 完成了 / 在问你 …
        public string Detail = "";     // command, file, question or reply text
        public DateTime At = DateTime.Now;
        public DateTime Deadline;      // permission: when we hand the decision back to the tool
        /// <summary>The tool shows its own card for this (Codex desktop); answering means pressing that card's buttons.</summary>
        public bool InApp;
        public bool CodexChoice => Source == "codex" && Kind == AiKind.Ask && Questions != null;
        public bool PreviewOnly;
        /// <summary>Bring the tool's own window to the front (in-app tools); null = Codex.</summary>
        public Action Activate;
        /// <summary>The tool's own wording for the two answers ("跳过" / "去授权"); null = 拒绝 / 允许.</summary>
        public string DenyLabel, AllowLabel;
        /// <summary>Questions with options that can be answered right on the notch; null = nothing to pick.</summary>
        public List<AiQuestion> Questions;
        /// <summary>Waits for an answer from us (permission, or questions to pick from).</summary>
        public bool Waits => Kind == AiKind.Permission || Questions != null;

        /// <summary>Reply that answers the questions: question text → chosen label(s), several joined with ", ".</summary>
        public static string AnswersReply(IEnumerable<KeyValuePair<string, string>> answers)
        {
            var o = new JObj();
            foreach (var kv in answers) o[kv.Key] = kv.Value;
            return "answers\n" + Write(o, null);
        }

        /// <summary>Answer a permission request: "allow" | "deny" | "" (let the tool ask as usual). Safe to call more than once.</summary>
        public Action<string> Reply = _ => { };
        /// <summary>The tool stopped waiting (answered in its own window, timed out, or was closed).</summary>
        public event Action Cancelled;
        internal void RaiseCancelled() => Cancelled?.Invoke();

        public string SourceName => Source == "codex" ? "Codex" : Source == "doubao" ? "豆包" : "Claude";

        public static AiEvent FromHook(string source, string json)
        {
            var o = Obj(Parse(json));
            if (o == null) return null;
            var ev = new AiEvent { Source = source == "codex" ? "codex" : "claude" };
            ev.Cwd = Str(o["cwd"]) ?? "";
            ev.Project = ProjectName(ev.Cwd);
            string name = Str(o["hook_event_name"]) ?? "";
            string tool = Str(o["tool_name"]) ?? "";
            var input = o["tool_input"];
            switch (name)
            {
                case "PermissionRequest":
                    ev.Kind = AiKind.Permission;
                    Describe(tool, input, out ev.Title, out ev.Detail);
                    return ev;
                case "PreToolUse":
                    if (tool.IndexOf("request_permissions", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        // Codex desktop: the model asks for more access through its own in-chat card.
                        ev.Kind = AiKind.Permission;
                        ev.InApp = true;
                        ev.Title = "想获得更多权限";
                        ev.Detail = Str(Get(input, "reason")) ?? Str(Get(input, "justification")) ?? Str(Get(input, "description")) ?? Compact(input);
                        return ev;
                    }
                    if (ev.Source == "codex" && (tool == "request_user_input" || tool == "request_user_input_async"
                        || tool == "functions.request_user_input" || tool == "functions.request_user_input_async"))
                    {
                        // The hook is informational. Answers go only to a matching desktop question card.
                        ev.Kind = AiKind.Ask;
                        ev.Title = "在问你问题";
                        var parsed = ParseQuestions(input, codex: true);
                        if (CodexChoices.Supported(parsed)) { ev.Questions = parsed; ev.InApp = true; }
                        else ev.Activate = CodexUi.Activate;
                        var lines = (Arr(Get(input, "questions")) ?? new List<object>()).Select(Obj).Where(x => x != null).Select(x =>
                        {
                            var labels = (Arr(x["options"]) ?? new List<object>()).Select(op => op as string ?? Str(Get(op, "label"))).Where(l => !string.IsNullOrEmpty(l));
                            return ((Str(x["question"]) ?? Str(x["title"]) ?? "") + "\n" + string.Join(" / ", labels)).Trim();
                        }).Where(l => l.Length > 0).ToList();
                        ev.Detail = lines.Count > 0 ? string.Join("\n", lines) : "需要你回到 Codex 里回答";
                        return ev;
                    }
                    if (ev.Source != "claude" || tool != "AskUserQuestion") return null;
                    ev.Kind = AiKind.Ask;
                    ev.Title = "在问你问题";
                    ev.Questions = ParseQuestions(input);
                    ev.Detail = ev.Questions?[0].Text ?? Str(Get(input, "question")) ?? "需要你回到对话里回答";
                    return ev;
                case "Notification":
                    string type = Str(o["notification_type"]) ?? "";
                    if (type != "elicitation_dialog" && type != "elicitation_url_dialog" && type != "agent_needs_input") return null;
                    ev.Kind = AiKind.Ask;
                    ev.Title = "需要你确认";
                    ev.Detail = Str(o["message"]) ?? "需要你回到对话里处理";
                    return ev;
                case "Stop":
                    ev.Kind = AiKind.Done;
                    ev.Title = "完成了";
                    ev.Detail = Clean(Str(o["last_assistant_message"]) ?? LastReplyFromTranscript(Str(o["transcript_path"])) ?? "");
                    if (ev.Detail.Length == 0) ev.Detail = "这一轮已经结束";
                    return ev;
            }
            return null;
        }

        /// <summary>Claude's AskUserQuestion input → questions; null unless every question has options to pick.</summary>
        static List<AiQuestion> ParseQuestions(object input, bool codex = false)
        {
            var list = new List<AiQuestion>();
            foreach (var qo in (Arr(Get(input, "questions")) ?? new List<object>()).Select(Obj))
            {
                if (qo == null) return null;
                var q = new AiQuestion
                {
                    Text = Str(qo["question"]) ?? (codex ? Str(qo["title"]) : null) ?? "", Header = Str(qo["header"]) ?? "",
                    Multi = qo["multiSelect"] is JRaw r && r.Text == "true",
                };
                if (codex && new[] { "isSecret", "multi_select", "multiple", "multiSelect", "isMultiSelect" }
                    .Any(key => qo[key] != null && !(qo[key] is JRaw value && value.Text == "false"))) return null;
                foreach (var oo in (Arr(qo["options"]) ?? new List<object>()))
                {
                    if (oo is string label) { q.Options.Add(new AiOption { Label = label }); continue; }
                    var op = Obj(oo);
                    if (Str(op?["label"]) is string l && l.Length > 0) q.Options.Add(new AiOption { Label = l, Description = Str(op["description"]) ?? "" });
                    else if (codex) return null;
                }
                if (q.Text.Length == 0 || q.Options.Count == 0) return null;
                list.Add(q);
            }
            return list.Count > 0 ? list : null;
        }

        static string ProjectName(string cwd)
        {
            if (string.IsNullOrEmpty(cwd)) return "";
            try { var n = Path.GetFileName(cwd.TrimEnd('\\', '/')); return string.IsNullOrEmpty(n) ? cwd : n; }
            catch { return cwd; }
        }

        static string Clean(string s)
        {
            s = (s ?? "").Replace("\r\n", "\n").Trim();
            return s.Length > 6000 ? s.Substring(0, 6000) + "…" : s;
        }

        /// <summary>Turns a tool call into words: "想运行命令" + the command, "想修改文件" + the path, …</summary>
        internal static void Describe(string tool, object input, out string title, out string detail)
        {
            string t = tool.ToLowerInvariant();
            string S(string key) => Str(Get(input, key));
            switch (t)
            {
                case "bash": case "shell": case "powershell": case "local_shell": case "exec_command": case "unified_exec": case "container.exec":
                    title = "想运行命令";
                    var cmd = Get(input, "command") ?? Get(input, "cmd");
                    if (cmd is List<object> parts)
                    {
                        var p = parts.OfType<string>().ToList();
                        // ["powershell.exe", "-Command", "…"] / ["bash", "-lc", "…"] → just the script
                        detail = p.Count >= 3 && (p[1] == "-lc" || p[1] == "-c" || p[1].Equals("-Command", StringComparison.OrdinalIgnoreCase)) ? p.Last() : string.Join(" ", p);
                    }
                    else detail = cmd as string ?? Compact(input);
                    return;
                case "edit": case "multiedit": title = "想修改文件"; detail = S("file_path") ?? Compact(input); return;
                case "write": title = "想写入文件"; detail = S("file_path") ?? Compact(input); return;
                case "notebookedit": title = "想修改笔记本"; detail = S("notebook_path") ?? Compact(input); return;
                case "read": title = "想读取文件"; detail = S("file_path") ?? Compact(input); return;
                case "webfetch": title = "想访问网页"; detail = S("url") ?? Compact(input); return;
                case "websearch": title = "想搜索网页"; detail = S("query") ?? Compact(input); return;
                case "apply_patch":
                    title = "想修改文件";
                    string patch = S("patch") ?? S("input") ?? (input as string) ?? "";
                    var files = patch.Split('\n').Select(l => l.Trim())
                        .Where(l => l.StartsWith("*** Update File:") || l.StartsWith("*** Add File:") || l.StartsWith("*** Delete File:"))
                        .Select(l => l.Substring(l.IndexOf(':') + 1).Trim()).ToList();
                    detail = files.Count > 0 ? string.Join("\n", files) : Compact(input);
                    return;
            }
            if (tool.StartsWith("mcp__"))
            {
                var bits = tool.Split(new[] { "__" }, StringSplitOptions.None);
                title = bits.Length >= 3 ? "想使用 " + bits[1] + " · " + bits[2] : "想使用 " + tool;
            }
            else title = "想使用 " + (tool.Length > 0 ? tool : "工具");
            detail = Compact(input);
        }

        static string Compact(object v)
        {
            if (v == null) return "";
            var s = v as string ?? Write(v, null);
            return s.Length > 400 ? s.Substring(0, 400) + "…" : s;
        }

        /// <summary>Claude Code fallback when Stop has no last_assistant_message: the last assistant text in the transcript.</summary>
        static string LastReplyFromTranscript(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                string tail;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long start = Math.Max(0, fs.Length - 512 * 1024);
                    fs.Seek(start, SeekOrigin.Begin);
                    using (var r = new StreamReader(fs, Encoding.UTF8)) tail = r.ReadToEnd();
                }
                var lines = tail.Split('\n');
                for (int i = lines.Length - 1; i >= 0; i--)
                {
                    var l = lines[i].Trim();
                    if (l.Length == 0 || l.IndexOf("\"assistant\"", StringComparison.Ordinal) < 0) continue;
                    JObj o;
                    try { o = Obj(Parse(l)); } catch { continue; }
                    if (Str(o?["type"]) != "assistant") continue;
                    var texts = (Arr(Get(o, "message", "content")) ?? new List<object>())
                        .Select(Obj).Where(c => Str(c?["type"]) == "text").Select(c => Str(c["text"])).Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
                    if (texts.Count > 0) return string.Join("\n\n", texts);
                }
            }
            catch { }
            return null;
        }
    }

    /// <summary>
    /// Wire format between the hook process and the running app: a 4-byte little-endian length, then UTF-8.
    /// Request = source + "\n" + the hook's stdin JSON.
    /// Reply = "allow" | "deny" | "answers\n{question: label, …}" | "" (no decision).
    /// </summary>
    static class AiPipe
    {
        public static string Name => "NotchTodo.AI." + Environment.UserName + "." + Process.GetCurrentProcess().SessionId;

        public static void Send(Stream s, string text)
        {
            var body = Encoding.UTF8.GetBytes(text ?? "");
            var len = BitConverter.GetBytes(body.Length);
            s.Write(len, 0, 4);
            s.Write(body, 0, body.Length);
            s.Flush();
        }

        /// <summary>null when the other side hung up.</summary>
        public static string Receive(Stream s)
        {
            var len = ReadExactly(s, 4);
            if (len == null) return null;
            int n = BitConverter.ToInt32(len, 0);
            if (n < 0 || n > 16 * 1024 * 1024) return null;
            var body = ReadExactly(s, n);
            return body == null ? null : Encoding.UTF8.GetString(body);
        }

        static byte[] ReadExactly(Stream s, int n)
        {
            var buf = new byte[n];
            int got = 0;
            while (got < n)
            {
                int r = s.Read(buf, got, n - got);
                if (r <= 0) return null;
                got += r;
            }
            return buf;
        }
    }

    /// <summary>
    /// "NotchTodo.exe --hook claude|codex": what Claude Code / Codex run as a hook command.
    /// Forwards the hook JSON to the running app and, for permission requests, prints the decision.
    /// If the app isn't running or doesn't decide, it prints nothing — the tool then asks as usual.
    /// Never fails the hook: always exit code 0.
    /// </summary>
    static class AiHookClient
    {
        public static int Run(string source)
        {
            try
            {
                string json;
                using (var stdin = Console.OpenStandardInput())
                using (var ms = new MemoryStream())
                {
                    stdin.CopyTo(ms);
                    json = Encoding.UTF8.GetString(ms.ToArray());
                }
                if (string.IsNullOrWhiteSpace(json)) return 0;
                Trace(source, json);

                using (var pipe = new NamedPipeClientStream(".", AiPipe.Name, PipeDirection.InOut))
                {
                    try { pipe.Connect(600); } catch { return 0; }
                    AiPipe.Send(pipe, source + "\n" + json);
                    var answer = AiPipe.Receive(pipe);
                    JObj output;
                    if (answer != null && answer.StartsWith("answers\n"))
                    {
                        // AskUserQuestion answered on the notch: allow the tool with the answers filled in.
                        var answers = Obj(Parse(answer.Substring(8)));
                        var input = Obj(Get(Parse(json), "tool_input"));
                        if (answers == null || input == null) return 0;
                        input["answers"] = answers;
                        output = new JObj
                        {
                            ["hookSpecificOutput"] = new JObj
                            {
                                ["hookEventName"] = "PreToolUse", ["permissionDecision"] = "allow", ["updatedInput"] = input,
                            },
                        };
                    }
                    else if (answer == "allow" || answer == "deny")
                    {
                        var decision = new JObj { ["behavior"] = answer };
                        if (answer == "deny") decision["message"] = "用户在 NotchTodo 刘海上拒绝了这个操作。";
                        output = new JObj
                        {
                            ["hookSpecificOutput"] = new JObj { ["hookEventName"] = "PermissionRequest", ["decision"] = decision },
                        };
                    }
                    else return 0;
                    var bytes = Encoding.ASCII.GetBytes(Write(output, null, asciiOnly: true) + "\n");
                    using (var stdout = Console.OpenStandardOutput()) { stdout.Write(bytes, 0, bytes.Length); stdout.Flush(); }
                }
            }
            catch { }
            return 0;
        }

        /// <summary>One line per hook call in data\hooks.log (last ~200 kept) — shows whether a tool calls us at all.</summary>
        static void Trace(string source, string json)
        {
            try
            {
                Paths.Init();
                var file = System.IO.Path.Combine(Path.GetDirectoryName(Paths.SettingsFile), "hooks.log");
                string ev = "?";
                try { var o = Parse(json); ev = (Str(Get(o, "hook_event_name")) ?? "?") + " " + (Str(Get(o, "tool_name")) ?? ""); } catch { }
                var lines = File.Exists(file) ? File.ReadAllLines(file, Encoding.UTF8).ToList() : new List<string>();
                lines.Add(DateTime.Now.ToString("MM-dd HH:mm:ss") + "  " + source + "  " + ev);
                if (lines.Count > 200) lines.RemoveRange(0, lines.Count - 200);
                File.WriteAllLines(file, lines, new UTF8Encoding(false));
            }
            catch { }
        }
    }

    /// <summary>
    /// Listens on a per-user named pipe for hook processes. Events are raised on the UI thread.
    /// Non-blocking events are acknowledged at once; a permission request or a question keeps its pipe open until
    /// <see cref="AiEvent.Reply"/> is called, and raises <see cref="AiEvent.Cancelled"/> if the hook
    /// process goes away first.
    /// </summary>
    sealed class AiServer
    {
        readonly Dispatcher ui;
        public event Action<AiEvent> Received;

        public AiServer(Dispatcher ui) { this.ui = ui; }

        public void Start()
        {
            var t = new Thread(Loop) { IsBackground = true, Name = "NotchTodo.AI pipe" };
            t.Start();
        }

        void Loop()
        {
            int failures = 0;
            while (failures < 20)
            {
                NamedPipeServerStream s;
                try
                {
                    s = new NamedPipeServerStream(AiPipe.Name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    s.WaitForConnection();
                    failures = 0;
                }
                catch (Exception ex) { failures++; Paths.Log(ex); Thread.Sleep(500); continue; }
                ThreadPool.QueueUserWorkItem(_ => Handle(s));
            }
        }

        /// <summary>
        /// Answer = press the Codex card's button. Also watch the card: once the user answers in Codex itself
        /// (or it never shows up), drop ours.
        /// </summary>
        void WatchInApp(AiEvent ev)
        {
            int answered = 0;
            ev.Reply = answer =>
            {
                if (string.IsNullOrEmpty(answer)) return;   // timeout / hand back: the card in Codex just stays
                if (Interlocked.Exchange(ref answered, 1) == 1) return;
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    if (!CodexUi.Press(answer == "allow")) CodexUi.Activate();
                });
            };
            ThreadPool.QueueUserWorkItem(_ =>
            {
                bool seen = false;
                var start = DateTime.Now;
                while (Volatile.Read(ref answered) == 0)
                {
                    Thread.Sleep(1000);
                    bool now = CodexUi.CardShowing();
                    if (now) seen = true;
                    else if (seen || DateTime.Now - start > TimeSpan.FromSeconds(15)) break;
                }
                if (Interlocked.Exchange(ref answered, 1) == 1) return;
                ui.BeginInvoke(new Action(ev.RaiseCancelled));
            });
        }

        void BindChoice(AiEvent ev)
        {
            int handled = 0;
            ev.Reply = answer =>
            {
                if (Interlocked.Exchange(ref handled, 1) != 0 || string.IsNullOrEmpty(answer)) return;
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    var result = CodexChoices.Submit(ev, answer);
                    if (result == null) return;
                    ui.BeginInvoke(new Action(() => Received?.Invoke(new AiEvent {
                        Source = "codex", Kind = AiKind.Ask, Project = ev.Project,
                        Title = "请核对 Codex 原题", Detail = result, Activate = CodexUi.Activate,
                    })));
                });
            };
        }

        void Handle(NamedPipeServerStream s)
        {
            AiEvent ev = null;
            try
            {
                var msg = AiPipe.Receive(s);
                int nl = msg?.IndexOf('\n') ?? -1;
                if (nl > 0)
                {
                    try { ev = AiEvent.FromHook(msg.Substring(0, nl).Trim(), msg.Substring(nl + 1)); }
                    catch (Exception ex) { Paths.Log(ex); }
                }
            }
            catch { }

            if (ev != null && ev.InApp)
            {
                // The hook runs async and can't answer; we press the card's own buttons instead.
                try { AiPipe.Send(s, ""); } catch { }
                s.Dispose();
                if (ev.CodexChoice) BindChoice(ev);
                else WatchInApp(ev);
                ui.BeginInvoke(new Action(() => Received?.Invoke(ev)));
                return;
            }
            if (ev == null || !ev.Waits)
            {
                try { AiPipe.Send(s, ""); } catch { }
                s.Dispose();
                if (ev != null) ui.BeginInvoke(new Action(() => Received?.Invoke(ev)));
                return;
            }

            int answered = 0;
            ev.Reply = answer =>
            {
                if (Interlocked.Exchange(ref answered, 1) == 1) return;
                try { AiPipe.Send(s, answer ?? ""); } catch { }
                try { s.Dispose(); } catch { }
            };
            // The hook writes nothing more, so a pending read only completes when it hangs up.
            try
            {
                var one = new byte[1];
                s.BeginRead(one, 0, 1, ar =>
                {
                    try { s.EndRead(ar); } catch { }
                    if (Interlocked.Exchange(ref answered, 1) == 1) return;
                    try { s.Dispose(); } catch { }
                    ui.BeginInvoke(new Action(ev.RaiseCancelled));
                }, null);
            }
            catch { }
            ui.BeginInvoke(new Action(() => Received?.Invoke(ev)));
        }
    }
}
