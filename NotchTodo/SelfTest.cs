using System.Collections.Generic;
using System;
using System.IO;
using System.Text;
using NotchTodo.Core;

namespace NotchTodo
{
    /// <summary>NotchTodo.exe --self-test &lt;out.txt&gt; : runs the reminder parser cases, writes a report.</summary>
    static class SelfTest
    {
        public static int Run(string outFile)
        {
            var now = new DateTime(2026, 12, 19, 10, 0, 0); // Saturday 10:00
            var cases = new (string text, string expect)[]
            {
                ("买西兰花、茄子、鸡蛋", null),
                ("提醒我8点买西兰花、茄子、鸡蛋", "2026-12-19 20:00"),
                ("提醒我20点买菜", "2026-12-19 20:00"),
                ("晚上8点给妈妈打电话", "2026-12-19 20:00"),
                ("下午3点半开会", "2026-12-19 15:30"),
                ("明天下午三点开会", "2026-12-20 15:00"),
                ("明天交报告", "2026-12-20 09:00"),
                ("后天上午十点体检", "2026-12-21 10:00"),
                ("周五9点交周报", "2026-12-25 09:00"),
                ("下周一早上8点", "2026-12-21 08:00"),
                ("下下周三", "2026-12-30 09:00"),
                ("这周日", "2026-12-20 09:00"),
                ("提醒我十二点吃药", "2026-12-19 12:00"),
                ("20:00提醒我健身", "2026-12-19 20:00"),
                ("12月25日10点聚餐", "2026-12-25 10:00"),
                ("1月3号取快递", "2027-01-03 09:00"),
                ("12/31 23:30 跨年", "2026-12-31 23:30"),
                ("25号还信用卡", "2026-12-25 09:00"),
                ("30分钟后关火", "2026-12-19 10:30"),
                ("2小时后出门", "2026-12-19 12:00"),
                ("半小时后喝水", "2026-12-19 10:30"),
                ("3天后续费", "2026-12-22 09:00"),
                ("今晚洗衣服", "2026-12-19 20:00"),
                ("提醒我交水费", "2026-12-19 11:00 (guess)"),
                ("我来测试一下，多写一点内容看看会怎么样", null),
                ("中午12点吃饭", "2026-12-19 12:00"),
                ("中午1点午休", "2026-12-19 13:00"),
                ("凌晨2点看球", "2026-12-20 02:00"),
                ("９：１５ 站会", "2026-12-19 21:15"),
                ("09:15 站会", "2026-12-20 09:15"),
                ("明天4点开会", "2026-12-20 16:00"),
                ("明天7点起床", "2026-12-20 07:00"),
                ("十点一刻", "2026-12-19 10:15"),
                ("8点三刻", "2026-12-19 20:45"),
            };

            // Same rules at 05:57 in the morning.
            var early = new DateTime(2026, 12, 19, 5, 57, 0);
            var earlyCases = new (string text, string expect)[]
            {
                ("提醒我4点左右的时候发贵贵洗车的视频", "2026-12-19 16:00"),
                ("8点开会", "2026-12-19 08:00"),
                ("5点半出门", "2026-12-19 17:30"),
                ("凌晨4点看流星", "2026-12-20 04:00"),
                ("下午4点", "2026-12-19 16:00"),
                ("今天3点", "2026-12-19 15:00"),
                ("6点前把车挪走", "2026-12-19 17:30"),
            };

            // Fuzzy everyday phrases, at 10:00 and at 21:00.
            var night = new DateTime(2026, 12, 19, 21, 0, 0);
            var fuzzyCases = new (string text, string expect, DateTime at)[]
            {
                ("等会儿记得关空调", "2026-12-19 10:30", now),
                ("一会儿给他回电话", "2026-12-19 10:30", now),
                ("稍后看邮件", "2026-12-19 10:30", now),
                ("下班买菜", "2026-12-19 18:00", now),
                ("睡前吃药", "2026-12-19 22:00", now),
                ("下班前交日报", "2026-12-19 18:00", now),
                ("4点前交报告", "2026-12-19 15:30", now),
                ("周末大扫除", "2026-12-19 09:00", early),
                ("下周末爬山", "2026-12-26 09:00", now),
                ("月底交房租", "2026-12-31 09:00", now),
                ("晚上12点抢票", "2026-12-20 00:00", now),
                ("今晚洗衣服", "2026-12-19 21:30", night),
                ("今天上午取快递", "2026-12-19 21:30", night),
                ("下班买菜", "2026-12-20 18:00", night),
                ("等一下", "2026-12-19 21:30", night),
                ("一点一点来", null, now),
            };

            var all = new System.Collections.Generic.List<(string text, string expect, DateTime now)>();
            foreach (var (t, e) in cases) all.Add((t, e, now));
            foreach (var (t, e) in earlyCases) all.Add((t, e, early));
            foreach (var (t, e, a) in fuzzyCases) all.Add((t, e, a));

            var sb = new StringBuilder();
            int pass = 0;
            foreach (var (text, expect, at) in all)
            {
                var g = ReminderParser.Parse(text, at);
                string got = g?.ToString();
                bool ok = got == expect;
                if (ok) pass++;
                sb.AppendLine($"{(ok ? "PASS" : "FAIL")}  {text}  =>  {got ?? "null"}{(ok ? "" : "   (expected " + (expect ?? "null") + ")")}");
            }
            // Restored todos skip reminders that are already in the past.
            int total = all.Count;
            void Check(string name, bool ok) { total++; if (ok) pass++; sb.AppendLine($"{(ok ? "PASS" : "FAIL")}  {name}"); }
            var four = new DateTime(2026, 12, 19, 16, 0, 0);
            var r1 = new TodoItem(); r1.SetReminder(four, 3, 5); r1.RemindMissed = true;
            r1.SkipPastReminders(four.AddMinutes(7));
            Check("恢复于16:07 → 只剩16:10那次", r1.NextFire == four.AddMinutes(10) && !r1.RemindMissed);
            var r2 = new TodoItem(); r2.SetReminder(four, 3, 5);
            r2.SkipPastReminders(four.AddHours(1));
            Check("恢复于17:00 → 不再提醒", r2.NextFire == null && !r2.RemindMissed);
            var r3 = new TodoItem(); r3.SetReminder(four, 3, 5);
            r3.SkipPastReminders(four.AddHours(-2));
            Check("恢复于14:00 → 16:00照常提醒", r3.NextFire == four);

            // AI questions: Claude's AskUserQuestion is parsed into answerable questions, answers go back as JSON.
            var ask = Ai.AiEvent.FromHook("claude", "{\"hook_event_name\":\"PreToolUse\",\"tool_name\":\"AskUserQuestion\",\"cwd\":\"C:\\\\x\\\\demo\","
                + "\"tool_input\":{\"questions\":[{\"question\":\"颜色？\",\"header\":\"Color\",\"multiSelect\":false,\"options\":[{\"label\":\"红\",\"description\":\"r\"},{\"label\":\"绿\"}]},"
                + "{\"question\":\"水果？\",\"multiSelect\":true,\"options\":[{\"label\":\"苹果\"},{\"label\":\"梨\"}]}]}}");
            Check("提问：解析出 2 题、选项和多选", ask != null && ask.Waits && ask.Questions.Count == 2 && ask.Questions[0].Options.Count == 2
                && ask.Questions[0].Options[0].Description == "r" && !ask.Questions[0].Multi && ask.Questions[1].Multi && ask.Project == "demo");
            var reply = Ai.AiEvent.AnswersReply(new[] { new KeyValuePair<string, string>("颜色？", "绿"), new KeyValuePair<string, string>("水果？", "苹果, 梨") });
            Check("提问：回答格式", reply == "answers\n{\"颜色？\":\"绿\",\"水果？\":\"苹果, 梨\"}");
            var codexAsk = Ai.AiEvent.FromHook("codex", "{\"hook_event_name\":\"PreToolUse\",\"tool_name\":\"request_user_input\",\"tool_input\":{\"questions\":[{\"id\":\"a\",\"question\":\"尺寸？\",\"options\":[{\"label\":\"S\"},{\"label\":\"L\"}]}]}}");
            Check("Codex：单题显示可选项", codexAsk?.CodexChoice==true && codexAsk.Waits && codexAsk.InApp && codexAsk.Detail=="尺寸？\nS / L");
            var asyncAsk=Ai.AiEvent.FromHook("codex","{\"hook_event_name\":\"PreToolUse\",\"tool_name\":\"request_user_input_async\",\"tool_input\":{\"questions\":[{\"title\":\"风格？\",\"options\":[\"石墨\",\"深湖\"]}]}}");
            Check("Codex：异步题和字符串选项",asyncAsk?.CodexChoice==true && asyncAsk.Questions[0].Options[1].Label=="深湖");
            Check("Codex：不重复匹配相似选项",Ai.CodexChoices.Matches("2. L",codexAsk.Questions[0].Options[1],1) && !Ai.CodexChoices.Matches("XL",codexAsk.Questions[0].Options[1],1));
            Check("Codex：授权操作不是提交",!Ai.CodexChoices.IsSubmit("允许一次") && !Ai.CodexChoices.IsSubmit("发送") && Ai.CodexChoices.IsSubmit("提交"));
            int picked=-1, sends=0;
            var card=new Ai.CodexChoices.Card{Key="card",Enabled=true,Selected=i=>picked==i,Choose=i=>{picked=i;return true;},Send=()=>sends++};
            var delivered=Ai.CodexChoices.Deliver(1,()=>sends==0?card:null,()=>true,()=>{});
            Check("Codex：核对选中状态后只提交一次",delivered==null && sends==1 && picked==1);
            picked=-1; sends=0;
            Ai.CodexChoices.Deliver(0,()=>card,()=>false,()=>{});
            Check("Codex：过期不点选",sends==0 && picked==-1);
            Ai.CodexChoices.Deliver(0,()=>picked==-1?card:null,()=>true,()=>{});
            Check("Codex：原卡片消失时不提交",sends==0);
            card.Selected=i=>false;
            Ai.CodexChoices.Deliver(0,()=>card,()=>true,()=>{});
            Check("Codex：无法验证时不提交",sends==0);
            Ai.AiEvent Ask(string questions) => Ai.AiEvent.FromHook("codex",
                "{\"hook_event_name\":\"PreToolUse\",\"tool_name\":\"functions.request_user_input_async\",\"tool_input\":{\"questions\":[" + questions + "]}}");
            const string simple="{\"title\":\"配色？\",\"options\":[\"石墨\",\"深湖\"]}";
            Check("Codex：带命名空间的单题",Ask(simple)?.CodexChoice==true);
            Check("Codex：多题只提醒",Ask(simple+","+simple)?.Waits==false);
            Check("Codex：多选只提醒",Ask("{\"title\":\"哪项？\",\"multiSelect\":true,\"options\":[\"A\",\"B\"]}")?.Waits==false);
            Check("Codex：自由输入只提醒",Ask("{\"title\":\"名字？\"}")?.Waits==false);
            Check("Codex：重复选项只提醒",Ask("{\"title\":\"哪项？\",\"options\":[\"A\",\" A \"]}")?.Waits==false);
            Check("Codex：损坏的选项列表只提醒",Ask("{\"title\":\"哪项？\",\"options\":[\"A\",{},\"B\"]}")?.Waits==false);
            Check("Codex：不代选授权选项",Ask("{\"title\":\"哪项？\",\"options\":[\"允许一次\",\"拒绝\"]}")?.Waits==false);
            card.Selected=i=>picked==i;
            picked=-1;
            Ai.CodexChoices.Deliver(1,()=>picked==-1?card:new Ai.CodexChoices.Card{Key="other"},()=>true,()=>{});
            Check("Codex：点选后更换卡片不提交",sends==0);
            var status=Ai.CodexChoices.Deliver(1,()=>card,()=>true,()=>{});
            Check("Codex：提交后卡片仍在不重试",sends==1 && status==Ai.CodexChoices.Unconfirmed);
            codexAsk.PreviewOnly=true;
            Check("Codex：预览不执行提交",Ai.CodexChoices.Submit(codexAsk,"answers\n{\"尺寸？\":\"S\"}")==Ai.CodexChoices.Unmatched);

            foreach (var id in new[] { "OpenAI.Codex_2p2nqsd0c76g0!App", "OpenAI.ChatGPT_2p2nqsd0c76g0!App",
                "Codex.exe", "Claude.exe", "WeChat.exe", "NotchTodo.exe", "Chrome", "msedge.exe",
                "unknown!Spotify", "NotSpotify.exe", @"D:\QQMusic\editor.exe", "Unknown.Audio", "", null })
                Check("音乐：忽略非播放器 " + id, !Media.Music.IsPlayer(id));
            foreach (var id in new[] { "cloudmusic.exe", "QQMusic", "KuGou", "kwmusic", "Spotify.exe",
                "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic",
                @"C:\Players\VLC.EXE", "AppleInc.AppleMusic_nzyj5cx40ttqa!App", "PotPlayerMini64.exe",
                "foobar2000.exe", "AIMP.exe", "MusicBee.exe" })
                Check("音乐：保留播放器 " + id, Media.Music.IsPlayer(id));
            Check("音乐：未验证来源不查询歌词", !new Media.MusicInfo().AllowLyrics);

            Check("音乐：过滤视频与图片", !Media.Music.IsAudio("Video") && !Media.Music.IsAudio("Image"));
            Check("音乐：保留歌曲和未标类型的播放器", Media.Music.IsAudio("Music") && Media.Music.IsAudio(null));
            var utc = DateTime.UtcNow;
            Check("更新：启动首次检查", Updates.Due(utc, 0));
            Check("更新：24 小时内不重复联网", !Updates.Due(utc, utc.AddHours(-23).Ticks));
            Check("更新：跨过一天重新检查", Updates.Due(utc, utc.AddDays(-1).Ticks));
            Check("更新：系统时钟回拨后可恢复", Updates.Due(utc, utc.AddHours(1).Ticks));
            bool rejected = false;
            try { new UpdateInfo { edition = "other" }.Validate("offline"); }
            catch (InvalidDataException) { rejected = true; }
            Check("更新：拒绝其他渠道", rejected);
            sb.AppendLine($"{pass}/{total} passed");
            File.WriteAllText(outFile, sb.ToString(), new UTF8Encoding(false));
            return pass == total ? 0 : 1;
        }

        /// <summary>Pops the styled tray menu on screen and captures it, to check spacing.</summary>
        public static void MenuPreview(string png, bool dark)
        {
            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("设置…");
            menu.Items.Add("重新载入设置");
            menu.Items.Add(new System.Windows.Forms.ToolStripMenuItem("开机自动启动") { Checked = true });
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            menu.Items.Add("关于");
            menu.Items.Add("退出");
            UI.TrayMenu.Style(menu, dark);
            menu.Show(200, 200);
            System.Windows.Forms.Application.DoEvents();
            System.Threading.Thread.Sleep(400);
            System.Windows.Forms.Application.DoEvents();
            var r = menu.Bounds;
            using (var bmp = new System.Drawing.Bitmap(r.Width + 20, r.Height + 20))
            {
                using (var g = System.Drawing.Graphics.FromImage(bmp)) g.CopyFromScreen(r.X - 10, r.Y - 10, 0, 0, bmp.Size);
                bmp.Save(png);
            }
            File.WriteAllText(png + ".txt", $"bounds {r}  padding {menu.Padding}\n" + string.Join("\n",
                System.Linq.Enumerable.Select(System.Linq.Enumerable.Cast<System.Windows.Forms.ToolStripItem>(menu.Items), i => $"{i.Text} {i.Bounds}")));
            menu.Close();
        }

        /// <summary>Renders the settings window (without touching real settings) to a PNG.</summary>
        public static void SettingsPreview(string png, string mode, int page)
        {
            Paths.Init();
            var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
            var s = AppSettings.Load();
            s.UiTheme = mode;
            var w = new UI.SettingsWindow(s, _ => { }) { ShowActivated = false, Left = -4000, Top = 0, WindowStartupLocation = System.Windows.WindowStartupLocation.Manual };
            w.Show();
            w.GoTo(page);
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            t.Tick += (o, e) =>
            {
                t.Stop();
                var el = (System.Windows.FrameworkElement)w.Content;
                var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)el.ActualWidth, (int)el.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                rtb.Render(el);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                using (var f = File.Create(png)) enc.Save(f);
                w.Close();
                app.Shutdown();
            };
            t.Start();
            app.Run();
        }

        /// <summary>Tray icon at 16/20/24/32 px on dark and light taskbars, actual size and 4× zoom.</summary>
        public static void TrayPreview(string png)
        {
            int[] sizes = { 16, 20, 24, 32 };
            using (var sheet = new System.Drawing.Bitmap(560, 360))
            using (var g = System.Drawing.Graphics.FromImage(sheet))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                for (int row = 0; row < 2; row++)
                {
                    bool light = row == 1;
                    var bg = light ? System.Drawing.Color.FromArgb(243, 243, 243) : System.Drawing.Color.FromArgb(32, 32, 32);
                    g.FillRectangle(new System.Drawing.SolidBrush(bg), 0, row * 180, 560, 180);
                    int x = 10;
                    foreach (var sz in sizes)
                    {
                        using (var icon = TrayIconArt.Render(sz, light))
                        {
                            g.DrawImage(icon, x, row * 180 + 10, sz, sz);
                            g.DrawImage(icon, x, row * 180 + 46, sz * 4, sz * 4);
                        }
                        x += sz * 4 + 12;
                    }
                }
                sheet.Save(png, System.Drawing.Imaging.ImageFormat.Png);
            }
        }
    }
}
