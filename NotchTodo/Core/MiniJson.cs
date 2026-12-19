using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace NotchTodo.Core
{
    /// <summary>
    /// Tiny order-preserving JSON reader/writer, used to edit other programs' config files
    /// (Claude Code settings.json, Codex hooks.json) without reformatting or dropping anything we
    /// don't understand. Objects are <see cref="JObj"/> (ordered), arrays List&lt;object&gt;, strings
    /// string, and numbers / true / false / null are kept as their raw text in <see cref="JRaw"/>.
    /// </summary>
    static class MiniJson
    {
        public sealed class JObj : List<KeyValuePair<string, object>>
        {
            public object this[string key]
            {
                get { foreach (var kv in this) if (kv.Key == key) return kv.Value; return null; }
                set
                {
                    for (int i = 0; i < Count; i++)
                        if (this[i].Key == key) { this[i] = new KeyValuePair<string, object>(key, value); return; }
                    Add(new KeyValuePair<string, object>(key, value));
                }
            }
            public bool Has(string key) => this.Any(kv => kv.Key == key);
            public void Remove(string key) => RemoveAll(kv => kv.Key == key);
        }

        public sealed class JRaw
        {
            public readonly string Text;
            public JRaw(string text) { Text = text; }
            public override string ToString() => Text;
        }

        public static JRaw Num(double v) => new JRaw(v.ToString("R", CultureInfo.InvariantCulture));
        public static readonly JRaw True = new JRaw("true"), False = new JRaw("false"), Null = new JRaw("null");

        // ---------------------------------------------------------------- reading

        public static object Parse(string s)
        {
            int i = 0;
            if (s.Length > 0 && s[0] == '\uFEFF') i = 1;
            var v = Value(s, ref i);
            Ws(s, ref i);
            if (i != s.Length) throw new FormatException("JSON 末尾有多余内容 @" + i);
            return v;
        }

        static void Ws(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        static object Value(string s, ref int i)
        {
            Ws(s, ref i);
            if (i >= s.Length) throw new FormatException("JSON 意外结束");
            char c = s[i];
            if (c == '{')
            {
                var o = new JObj(); i++;
                Ws(s, ref i);
                if (i < s.Length && s[i] == '}') { i++; return o; }
                while (true)
                {
                    Ws(s, ref i);
                    var k = Str(s, ref i);
                    Ws(s, ref i);
                    if (i >= s.Length || s[i] != ':') throw new FormatException("缺少 ':' @" + i);
                    i++;
                    o.Add(new KeyValuePair<string, object>(k, Value(s, ref i)));
                    Ws(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == '}') { i++; return o; }
                    throw new FormatException("缺少 ',' 或 '}' @" + i);
                }
            }
            if (c == '[')
            {
                var a = new List<object>(); i++;
                Ws(s, ref i);
                if (i < s.Length && s[i] == ']') { i++; return a; }
                while (true)
                {
                    a.Add(Value(s, ref i));
                    Ws(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == ']') { i++; return a; }
                    throw new FormatException("缺少 ',' 或 ']' @" + i);
                }
            }
            if (c == '"') return Str(s, ref i);
            int st = i;
            while (i < s.Length && "+-.0123456789eEtrufalsn".IndexOf(s[i]) >= 0) i++;
            if (i == st) throw new FormatException("无法识别的字符 '" + c + "' @" + i);
            return new JRaw(s.Substring(st, i - st));
        }

        static string Str(string s, ref int i)
        {
            if (i >= s.Length || s[i] != '"') throw new FormatException("应为字符串 @" + i);
            i++;
            var sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) break;
                char e = s[i++];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u': sb.Append((char)Convert.ToInt32(s.Substring(i, 4), 16)); i += 4; break;
                    default: sb.Append(e); break;
                }
            }
            throw new FormatException("字符串没有结束");
        }

        // ---------------------------------------------------------------- writing

        /// <param name="indent">null = compact one line.</param>
        /// <param name="asciiOnly">escape everything above 0x7E (safe for any console code page).</param>
        public static string Write(object v, string indent = "  ", bool asciiOnly = false)
        {
            var sb = new StringBuilder();
            W(sb, v, indent, 0, asciiOnly);
            return sb.ToString();
        }

        static void W(StringBuilder sb, object v, string ind, int depth, bool ascii)
        {
            switch (v)
            {
                case null: sb.Append("null"); break;
                case string s: Q(sb, s, ascii); break;
                case JRaw r: sb.Append(r.Text); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case int n: sb.Append(n.ToString(CultureInfo.InvariantCulture)); break;
                case double d: sb.Append(d.ToString("R", CultureInfo.InvariantCulture)); break;
                case JObj o:
                    if (o.Count == 0) { sb.Append("{}"); break; }
                    sb.Append('{');
                    for (int k = 0; k < o.Count; k++)
                    {
                        if (k > 0) sb.Append(',');
                        NL(sb, ind, depth + 1);
                        Q(sb, o[k].Key, ascii);
                        sb.Append(ind == null ? ":" : ": ");
                        W(sb, o[k].Value, ind, depth + 1, ascii);
                    }
                    NL(sb, ind, depth);
                    sb.Append('}');
                    break;
                case List<object> a:
                    if (a.Count == 0) { sb.Append("[]"); break; }
                    sb.Append('[');
                    for (int k = 0; k < a.Count; k++)
                    {
                        if (k > 0) sb.Append(',');
                        NL(sb, ind, depth + 1);
                        W(sb, a[k], ind, depth + 1, ascii);
                    }
                    NL(sb, ind, depth);
                    sb.Append(']');
                    break;
                default: Q(sb, v.ToString(), ascii); break;
            }
        }

        static void NL(StringBuilder sb, string ind, int depth)
        {
            if (ind == null) return;
            sb.Append('\n');
            for (int k = 0; k < depth; k++) sb.Append(ind);
        }

        static void Q(StringBuilder sb, string s, bool ascii)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20 || (ascii && c > 0x7E)) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        // ---------------------------------------------------------------- convenience

        public static JObj Obj(object v) => v as JObj;
        public static string Str(object v) => v as string;
        public static List<object> Arr(object v) => v as List<object>;

        /// <summary>Walks a path of object keys; null if any step is missing.</summary>
        public static object Get(object v, params string[] path)
        {
            foreach (var k in path) { v = (v as JObj)?[k]; if (v == null) return null; }
            return v;
        }
    }
}
