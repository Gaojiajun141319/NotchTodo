using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace NotchTodo.Core
{
    public sealed class ReminderGuess
    {
        public DateTime When;
        /// <summary>False when only a keyword like "提醒" was found and the time is a default guess.</summary>
        public bool HasExplicitTime;
        public override string ToString() => When.ToString("yyyy-MM-dd HH:mm") + (HasExplicitTime ? "" : " (guess)");
    }

    /// <summary>
    /// Offline, rule-based recogniser for Chinese time expressions:
    ///   8点 / 8点半 / 20:30 / 晚上8点 / 明天下午3点 / 后天 / 周五9点 / 下周一 / 12月25日10点 / 12/25 /
    ///   15号 / 30分钟后 / 2小时后 / 半小时后 / 3天后 / 今晚 …
    /// Hours 1-11 without 上午/下午 are ambiguous (12-hour talk): the nearest *upcoming* reading wins —
    /// at 05:57 "4点" means 16:00 today, at 10:00 "8点" means 20:00 today, at 06:00 "8点" means 08:00.
    /// With an explicit later date, 1-5 点 read as afternoon (nobody books 明天4点 at 4 a.m.), 6-11 as morning.
    /// Zero-padded "08:00" and hours 12-23 are taken literally. A literal time already passed today
    /// with no explicit date moves to tomorrow.
    /// </summary>
    public static class ReminderParser
    {
        const string CnNum = "零〇一二两三四五六七八九十";
        static readonly Regex Keyword = new Regex("提醒|闹钟|叫我|别忘|记得|定时");
        static readonly Regex Weekday = new Regex(@"(下下|下个?|这个?|本)?(周|星期|礼拜)([一二三四五六日天1-7])");
        static readonly Regex CnRun = new Regex("[" + CnNum + "]+");
        static readonly Regex RelHour = new Regex(@"(\d+|半)\s*个?\s*(小时|钟头)\s*(以?后|之后)");
        static readonly Regex RelMin = new Regex(@"(\d+)\s*分钟?\s*(以?后|之后)");
        static readonly Regex RelDay = new Regex(@"(\d+)\s*天\s*(以?后|之后)");
        static readonly Regex MonthDay = new Regex(@"(\d{1,2})\s*月\s*(\d{1,2})\s*[日号]?");
        static readonly Regex SlashDate = new Regex(@"(?<![\d:：])(\d{1,2})\s*[/／]\s*(\d{1,2})(?![\d])");
        static readonly Regex DayOnly = new Regex(@"(?<![\d月])(\d{1,2})\s*[号日](?!\s*[前后])");
        static readonly Regex Colon = new Regex(@"(?<!\d)(\d{1,2})\s*[:：]\s*(\d{2})(?!\d)");
        static readonly Regex Dian = new Regex(@"(?<!\d)(\d{1,2})\s*[点時时](?:\s*([1-3])\s*刻|\s*(\d{1,2})\s*分?|\s*(半)|\s*(整|钟))?");
        static readonly Regex Soon = new Regex("一会儿?|等会儿?|等一下|待会儿?|过会儿?|稍后|晚点儿?(?!点)");
        static readonly Regex BeforeDeadline = new Regex(@"^\s*(之前|以前|前)");
        /// <summary>Everyday anchors → a typical clock time (used only when no clock time is written).</summary>
        static readonly (string word, int h, int m)[] Anchors =
        {
            ("下班", 18, 0), ("放学", 16, 30), ("午饭", 12, 0), ("午休", 12, 30), ("晚饭", 18, 30),
            ("睡前", 22, 0), ("睡觉前", 22, 0), ("临睡", 22, 0), ("起床", 8, 0), ("早饭", 8, 0),
        };
        static readonly Regex PeriodWord = new Regex("凌晨|半夜|早上|早晨|上午|中午|下午|午后|傍晚|晚上|夜里|夜间|今早|明早|今晚|明晚");

        public static ReminderGuess Parse(string text, DateTime now)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            string s = Normalize(text);

            DateTime? date = null;
            bool dateExplicit = false;
            int? hour = null, minute = null;
            TimeSpan? relative = null;

            bool hasClock = Colon.IsMatch(s) || Regex.IsMatch(s, @"[\d一二两三四五六七八九十]\s*[点時时]");
            if (!hasClock && Soon.IsMatch(s) && !Regex.IsMatch(s, "明天|后天|周|星期|礼拜|号|月"))
                return new ReminderGuess { When = RoundUp(now.AddMinutes(30), 5), HasExplicitTime = true };

            // ---- 周末 / 下周末 / 月底
            if (s.Contains("周末"))
            {
                int today = ((int)now.DayOfWeek + 6) % 7 + 1;              // 1 = Mon … 7 = Sun
                int add = today >= 6 ? 0 : 6 - today;
                if (s.Contains("下周末")) add = 6 - today + 7;
                date = now.Date.AddDays(add);
                dateExplicit = true;
                s = s.Replace("下周末", "   ").Replace("周末", "  ");
            }
            if (s.Contains("月底"))
            {
                date = new DateTime(now.Year, now.Month, DateTime.DaysInMonth(now.Year, now.Month));
                dateExplicit = true;
                s = s.Replace("月底", "  ");
            }

            // ---- weekday (before numeral conversion, so 周一 stays a weekday)
            var wm = Weekday.Match(s);
            if (wm.Success)
            {
                int target = WeekdayIndex(wm.Groups[3].Value);          // 1 = Monday … 7 = Sunday
                int today = ((int)now.DayOfWeek + 6) % 7 + 1;
                string pre = wm.Groups[1].Value;
                int add;
                if (pre.StartsWith("下下")) add = 14 - (today - 1) + (target - 1);
                else if (pre.StartsWith("下")) add = 7 - (today - 1) + (target - 1);
                else add = (target - today + 7) % 7;
                date = now.Date.AddDays(add);
                dateExplicit = true;
                s = Blank(s, wm);
            }

            // "一点" is usually "a bit" — only treat it as 1 o'clock next to time words.
            s = Regex.Replace(s, "(?<!(凌晨|半夜|早上|上午|中午|下午|晚上|今天|明天|后天|[\\d:]))一点(?![半钟\\d])", "  ");
            s = CnRun.Replace(s, m => CnToInt(m.Value) is int n ? n.ToString(CultureInfo.InvariantCulture) : m.Value);

            // ---- relative offsets
            var m1 = RelMin.Match(s);
            if (m1.Success) { relative = TimeSpan.FromMinutes(int.Parse(m1.Groups[1].Value)); s = Blank(s, m1); }
            var m2 = RelHour.Match(s);
            if (m2.Success)
            {
                double h = m2.Groups[1].Value == "半" ? 0.5 : int.Parse(m2.Groups[1].Value);
                relative = (relative ?? TimeSpan.Zero) + TimeSpan.FromHours(h);
                s = Blank(s, m2);
            }
            if (s.Contains("半小时后") || s.Contains("半个小时后"))
                relative = (relative ?? TimeSpan.Zero) + TimeSpan.FromMinutes(30);
            if (relative.HasValue && relative.Value > TimeSpan.Zero)
                return new ReminderGuess { When = Trim(now + relative.Value), HasExplicitTime = true };

            var m3 = RelDay.Match(s);
            if (m3.Success) { date = now.Date.AddDays(int.Parse(m3.Groups[1].Value)); dateExplicit = true; s = Blank(s, m3); }

            // ---- named days
            if (Has(s, "大后天")) { date = now.Date.AddDays(3); dateExplicit = true; }
            else if (Has(s, "后天")) { date = now.Date.AddDays(2); dateExplicit = true; }
            else if (Has(s, "明天", "明日", "明早", "明晚", "明儿")) { date = now.Date.AddDays(1); dateExplicit = true; }
            else if (Has(s, "今天", "今日", "今早", "今晚", "今儿")) { date = now.Date; dateExplicit = true; }

            // ---- absolute dates
            var md = MonthDay.Match(s);
            if (md.Success && TryDate(now.Year, md.Groups[1].Value, md.Groups[2].Value, out var d1))
            {
                if (d1 < now.Date) d1 = d1.AddYears(1);
                date = d1; dateExplicit = true; s = Blank(s, md);
            }
            else
            {
                var sd = SlashDate.Match(s);
                if (sd.Success && TryDate(now.Year, sd.Groups[1].Value, sd.Groups[2].Value, out var d2))
                {
                    if (d2 < now.Date) d2 = d2.AddYears(1);
                    date = d2; dateExplicit = true; s = Blank(s, sd);
                }
                else
                {
                    var dd = DayOnly.Match(s);
                    if (dd.Success)
                    {
                        int day = int.Parse(dd.Groups[1].Value);
                        if (day >= 1 && day <= 31)
                        {
                            var d3 = SafeDate(now.Year, now.Month, day);
                            if (d3 < now.Date) d3 = SafeDate(now.AddMonths(1).Year, now.AddMonths(1).Month, day);
                            date = d3; dateExplicit = true; s = Blank(s, dd);
                        }
                    }
                }
            }

            // ---- clock time
            bool literalHour = false, beforeDeadline = false;
            var cm = Colon.Match(s);
            if (cm.Success)
            {
                hour = int.Parse(cm.Groups[1].Value);
                literalHour = cm.Groups[1].Value.Length == 2 && cm.Groups[1].Value[0] == '0';   // "08:00"
                beforeDeadline = BeforeDeadline.IsMatch(s.Substring(cm.Index + cm.Length));
                minute = int.Parse(cm.Groups[2].Value);
            }
            else
            {
                var dm = Dian.Match(s);
                if (dm.Success)
                {
                    hour = int.Parse(dm.Groups[1].Value);
                    minute = dm.Groups[2].Success ? int.Parse(dm.Groups[2].Value) * 15
                           : dm.Groups[3].Success ? int.Parse(dm.Groups[3].Value)
                           : dm.Groups[4].Success ? 30 : 0;
                    beforeDeadline = BeforeDeadline.IsMatch(s.Substring(dm.Index + dm.Length));
                }
            }

            // ---- 上午 / 下午 / 晚上 …
            var pw = PeriodWord.Match(s);
            string period = pw.Success ? pw.Value : null;
            if (!hour.HasValue && period == null)
                foreach (var (word, ah, am) in Anchors)
                    if (s.Contains(word)) { hour = ah; minute = am; literalHour = true; break; }
            bool periodOnly = !hour.HasValue && period != null;
            if (hour.HasValue && period != null) hour = ApplyPeriod(hour.Value, period);
            if (!hour.HasValue && period != null)
            {
                switch (period)
                {
                    case "凌晨": case "半夜": hour = 0; break;
                    case "早上": case "早晨": case "今早": case "明早": hour = 8; break;
                    case "上午": hour = 9; break;
                    case "中午": hour = 12; break;
                    case "下午": case "午后": hour = 15; break;
                    case "傍晚": hour = 18; break;
                    default: hour = 20; break;            // 晚上 / 今晚 / 明晚 / 夜里
                }
                minute = 0;
            }

            if (hour.HasValue && (hour < 0 || hour > 24 || minute < 0 || minute > 59)) hour = null;
            bool keyword = Keyword.IsMatch(text);

            if (!hour.HasValue && !dateExplicit)
            {
                if (!keyword) return null;
                // Only "提醒我…" without a time: suggest one hour from now, user adjusts it.
                return new ReminderGuess { When = RoundUp(now.AddHours(1), 5), HasExplicitTime = false };
            }

            int hh = hour ?? 9, mm = minute ?? 0;
            var baseDate = date ?? now.Date;
            if (hh == 24) { hh = 0; baseDate = baseDate.AddDays(1); }

            // 12-hour ambiguity: "4点" with no 上午/下午.
            if (hour.HasValue && period == null && !literalHour && hh >= 1 && hh <= 11)
            {
                if (baseDate <= now.Date)
                {
                    var am = baseDate.AddHours(hh).AddMinutes(mm);
                    var pm = am.AddHours(12);
                    if (beforeDeadline) { am = am.AddMinutes(-30); pm = pm.AddMinutes(-30); }
                    if (am > now) return Finish(am, now);
                    if (pm > now) return Finish(pm, now);
                    return Finish(dateExplicit ? pm : am.AddDays(1), now);
                }
                if (hh <= 5) hh += 12;
            }

            var when = baseDate.AddHours(hh).AddMinutes(mm);
            if (beforeDeadline) when = when.AddMinutes(-30);

            // "今晚洗衣服" typed at 21:00: the period is still going on — remind soon instead of tomorrow.
            if (periodOnly && when <= now && baseDate == now.Date && now.Hour < PeriodEnd(period))
                return Finish(RoundUp(now.AddMinutes(30), 5), now);

            if (!dateExplicit && when <= now) when = when.AddDays(1);
            return Finish(when, now);
        }

        /// <summary>Never suggest a moment in the past: fall back to half an hour from now.</summary>
        static ReminderGuess Finish(DateTime when, DateTime now) =>
            new ReminderGuess { When = when > now ? when : RoundUp(now.AddMinutes(30), 5), HasExplicitTime = true };

        static int PeriodEnd(string p)
        {
            switch (p)
            {
                case "凌晨": case "半夜": return 6;
                case "早上": case "早晨": case "今早": case "明早": return 10;
                case "上午": return 12;
                case "中午": return 14;
                case "下午": case "午后": return 18;
                case "傍晚": return 19;
                default: return 24;
            }
        }

        static int ApplyPeriod(int h, string p)
        {
            switch (p)
            {
                case "凌晨": case "半夜": return h == 12 ? 0 : h;
                case "早上": case "早晨": case "上午": case "今早": case "明早": return h == 12 ? 0 : h;
                case "中午": return h <= 3 ? h + 12 : h;
                case "下午": case "午后": case "傍晚": return h < 12 ? h + 12 : h;
                default: return h == 12 ? 24 : h < 12 ? h + 12 : h;   // 晚上12点 / 今晚12点 = midnight
            }
        }

        // ------------------------------------------------------------ helpers

        static string Normalize(string text)
        {
            var sb = new StringBuilder(text.Length);
            foreach (char c in text)
            {
                if (c >= '０' && c <= '９') sb.Append((char)(c - '０' + '0'));
                else if (c == '：') sb.Append(':');
                else if (c == '／') sb.Append('/');
                else if (c == '點') sb.Append('点');
                else sb.Append(c);
            }
            return sb.ToString();
        }

        static string Blank(string s, Match m) => s.Substring(0, m.Index) + new string(' ', m.Length) + s.Substring(m.Index + m.Length);

        static bool Has(string s, params string[] words)
        {
            foreach (var w in words) if (s.Contains(w)) return true;
            return false;
        }

        static int WeekdayIndex(string c)
        {
            switch (c)
            {
                case "一": case "1": return 1;
                case "二": case "2": return 2;
                case "三": case "3": return 3;
                case "四": case "4": return 4;
                case "五": case "5": return 5;
                case "六": case "6": return 6;
                default: return 7;
            }
        }

        /// <summary>零..九十九 → int (supports 十, 十二, 二十, 二十三, 两).</summary>
        static int? CnToInt(string s)
        {
            int Digit(char c) => "零〇一二三四五六七八九".IndexOf(c) is int i && i >= 0 ? (i <= 1 ? 0 : i - 1) : (c == '两' ? 2 : -1);
            if (s.Length == 0 || s.Length > 3) return null;
            int ten = s.IndexOf('十');
            if (ten < 0)
            {
                if (s.Length != 1) return null;
                int d = Digit(s[0]);
                return d >= 0 ? d : (int?)null;
            }
            int tens = ten == 0 ? 1 : Digit(s[0]);
            int ones = ten == s.Length - 1 ? 0 : Digit(s[s.Length - 1]);
            if (tens < 0 || ones < 0 || (ten > 1)) return null;
            return tens * 10 + ones;
        }

        static bool TryDate(int year, string m, string d, out DateTime date)
        {
            date = default;
            int mo = int.Parse(m), da = int.Parse(d);
            if (mo < 1 || mo > 12 || da < 1 || da > DateTime.DaysInMonth(year, mo)) return false;
            date = new DateTime(year, mo, da);
            return true;
        }

        static DateTime SafeDate(int y, int m, int d) => new DateTime(y, m, Math.Min(d, DateTime.DaysInMonth(y, m)));

        static DateTime Trim(DateTime t) => new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0);

        static DateTime RoundUp(DateTime t, int step)
        {
            t = Trim(t);
            int extra = (step - t.Minute % step) % step;
            return t.AddMinutes(extra);
        }
    }
}
