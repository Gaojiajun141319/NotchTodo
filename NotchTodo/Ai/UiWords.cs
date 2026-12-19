using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace NotchTodo.Ai
{
    /// <summary>
    /// Fuzzy reading of button names in other apps' windows (Codex, 豆包), so a reworded button
    /// ("允许一次" → "允许本次" / "Allow once" / "仅允许这一次  Ctrl+Enter") still matches.
    /// Names are normalised first: lower case, no spaces/punctuation, no shortcut hints.
    /// </summary>
    static class UiWords
    {
        static readonly Regex Hint = new Regex(@"(ctrl|alt|shift|cmd|win|esc|enter|return|tab|⌘|⌥|⇧|↵|⏎)(\s*\+\s*\w+)*", RegexOptions.IgnoreCase);
        static readonly Regex Junk = new Regex(@"[\s\p{P}\p{S}]+");

        public static string Norm(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            var s = Hint.Replace(name, " ");
            return Junk.Replace(s, "").ToLowerInvariant();
        }

        static bool Has(string n, params string[] words) => words.Any(w => n.Contains(w));

        // Chinese (simplified / traditional) and English first; then Japanese, Korean, Spanish, French, German,
        // Portuguese and Russian, so the same tools in another UI language still match.
        static readonly string[] Negative = { "不允许", "不允許", "不同意", "不批准", "dont", "donot", "disallow", "拒绝", "拒絕", "deny", "decline", "reject", "取消", "cancel",
            "許可しない", "拒否", "キャンセル", "허용안함", "거부", "거절", "취소", "denegar", "rechazar", "cancelar", "nopermitir", "refuser", "annuler",
            "nepasautoriser", "ablehnen", "verweigern", "abbrechen", "nichtzulassen", "negar", "recusar", "nãopermitir", "отклонить", "запретить", "отмена", "неразреш" };
        static readonly string[] AllowWords = { "允许", "允許", "allow", "approve", "批准", "同意", "准许", "准許", "授权", "授權", "accept", "确认执行", "確認執行", "继续执行", "繼續執行",
            // "go ahead" buttons on other request cards (豆包 「请求协助」: 跳过 | 去授权). Only counted when a dismiss button sits next to them.
            "确定", "確定", "确认", "確認", "继续", "繼續", "好的", "去设置", "去設置", "前往", "去开启", "去開啟", "开启", "開啟",
            "ok", "yes", "continue", "confirm", "proceed", "authorize", "authorise", "grant", "enable", "goto",
            "許可", "承認", "허용", "승인", "permitir", "aprobar", "autorizar", "autoriser", "permettre", "approuver",
            "erlauben", "zulassen", "genehmigen", "aprovar", "разреш", "одобр" };
        static readonly string[] OnceWords = { "一次", "本次", "这次", "這次", "此次", "仅此", "僅此", "单次", "單次", "once", "thistime", "一度", "1回", "今回", "한번", "이번", "unavez", "unefois", "einmal", "umavez", "одинраз" };
        // Broader grants: for the whole chat / always / everything. Picked only when nothing narrower is offered.
        static readonly string[] BroadWords = { "始终", "始終", "总是", "總是", "永久", "全部", "所有", "always", "forever", "everything", "alltools", "allcommands", "对话", "對話", "会话", "會話", "session", "conversation", "chat", "项目", "project",
            "常に", "すべて", "항상", "모두", "siempre", "toujours", "immer", "sempre", "всегда" };

        /// <summary>
        /// How well a button name means "allow": 0 = not allow, 1 = broad grant (always / this whole chat),
        /// 2 = plain "allow", 3 = "allow once". Prefer the highest.
        /// </summary>
        public static int AllowRank(string name)
        {
            var n = Norm(name);
            if (n.Length == 0 || n.Length > 24 || Has(n, Negative) || !Has(n, AllowWords)) return 0;
            if (Has(n, BroadWords)) return Has(n, "本次对话", "本次對話", "这次对话", "此次对话") ? 1 : Has(n, OnceWords) ? 3 : 1;
            return Has(n, OnceWords) ? 3 : 2;
        }

        public static bool IsDeny(string name)
        {
            var n = Norm(name);
            if (n.Length == 0 || n.Length > 16) return false;
            if (Has(n, "拒绝", "拒絕", "deny", "decline", "reject", "不允许", "不允許", "不同意", "不批准", "disallow", "dontallow",
                       "拒否", "許可しない", "거부", "거절", "허용안함", "denegar", "rechazar", "refuser", "ablehnen", "verweigern", "recusar", "negar", "отклонить", "запретить")) return true;
            return n == "否" || n == "no" || n == "取消" || n == "cancel" || n == "いいえ" || n == "キャンセル" || n == "아니요" || n == "취소"
                || n == "cancelar" || n == "annuler" || n == "non" || n == "nein" || n == "abbrechen" || n == "não" || n == "нет" || n == "отмена";
        }

        /// <summary>An allow button that grants access (允许 / 批准 / 授权 / Allow …), not just "OK" / "继续".</summary>
        public static bool IsGrant(string name) =>
            AllowRank(name) > 0 && Has(Norm(name), "允许", "允許", "allow", "approve", "批准", "准许", "准許", "授权", "授權", "同意", "accept", "authorize", "authorise", "grant",
                "許可", "承認", "허용", "승인", "permitir", "aprobar", "autorizar", "autoriser", "permettre", "approuver", "erlauben", "zulassen", "genehmigen", "aprovar", "разреш", "одобр");

        /// <summary>Deny, or the softer "not now" of a request card (跳过 / 稍后 / Skip / Not now).</summary>
        public static bool IsDismiss(string name)
        {
            if (IsDeny(name)) return true;
            var n = Norm(name);
            if (n.Length == 0 || n.Length > 12) return false;
            return Has(n, "跳过", "跳過", "略过", "略過", "skip", "暂不", "暫不", "稍后", "稍後", "以后再说", "以後再說", "下次再说", "下次再說",
                          "不用了", "先不", "忽略", "ignore", "later", "notnow", "maybelater", "dismiss",
                          "スキップ", "後で", "건너뛰기", "나중에", "omitir", "mástarde", "ignorer", "plustard", "überspringen", "später", "pular", "depois", "пропустить", "позже");
        }

        /// <summary>A button's own wording for our card: shortcut hints dropped ("跳过 esc" → "跳过"), kept short.</summary>
        public static string Label(string name)
        {
            var s = Regex.Replace(Hint.Replace(name ?? "", " "), @"\s+", " ").Trim();
            return s.Length == 0 ? null : s.Length > 8 ? s.Substring(0, 8) : s;
        }

        /// <summary>Codex's "more approval options" chevron next to the allow button.</summary>
        public static bool IsApprovalMenu(string name)
        {
            var n = Norm(name);
            return n.Length > 0 && n.Length <= 24 && Has(n, "审批", "審批", "approval", "批准选项", "权限选项", "權限選項", "承認オプション", "승인옵션", "aprobación", "approbation", "genehmigung", "aprovação", "одобрени");
        }

        // ---- 豆包 reply / work status

        /// <summary>The read-aloud button under every finished reply.</summary>
        public static bool IsReadAloud(string name)
        {
            var n = Norm(name);
            return n.Length > 0 && n.Length <= 20 && Has(n, "朗读", "朗讀", "readaloud", "语音播放", "語音播放", "播放语音", "播放語音", "听回答", "聽回答",
                "読み上げ", "소리내어읽기", "읽어주기", "leerenvozalta", "lireàvoixhaute", "vorlesen", "leremvozalta", "прочитатьвслух", "озвучить");
        }

        static readonly Regex Elapsed = new Regex(@"\d+\s*(秒|分|小时|小時|s\b|sec|min|h\b)", RegexOptions.IgnoreCase);
        static readonly string[] TookWords = { "共用时", "共用時", "用时", "用時", "耗时", "耗時", "总计", "總計", "took", "workedfor", "completedin", "finishedin", "done" };

        /// <summary>The "worked for N s" header once a 工作 task has finished ("共用时 22 秒").</summary>
        public static bool IsTook(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 30 || !Elapsed.IsMatch(name)) return false;
            return Has(Norm(name), TookWords);
        }

        /// <summary>The live "working for N s" header while a 工作 task runs ("已处理 14 秒" / "思考中 3 秒").</summary>
        public static bool IsBusy(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 30) return false;
            var n = Norm(name);
            if (Has(n, TookWords)) return false;
            if (Has(n, "思考中", "处理中", "處理中", "生成中", "执行中", "執行中", "运行中", "運行中", "thinking", "processing", "working", "generating")) return true;
            return Elapsed.IsMatch(name) && Has(n, "已处理", "已處理", "已思考", "已运行", "已運行", "已执行", "已執行", "处理", "處理");
        }

        public static bool IsSend(string name, string automationId)
        {
            if (automationId != null && automationId.IndexOf("send", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            var n = Norm(name);
            return n == "发送" || n == "發送" || n == "send" || n == "发送消息" || n == "發送訊息";
        }
    }
}
