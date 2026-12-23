using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace NotchTodo.Core
{
    // The signature covers the edition, version, digest and notes. Never run a URL
    // supplied by a release or use a feed-provided file name on disk.
    public sealed class UpdateInfo
    {
        public string edition, version, sha256, notes, signature;
        public int bytes;
        public string Canonical => string.Join("\n", "NotchTodo-1", edition, version,
            bytes.ToString(System.Globalization.CultureInfo.InvariantCulture), sha256, notes);
        internal void Validate(string channel)
        {
            if (edition != channel || !Regex.IsMatch(version ?? "", @"\A\d{1,5}\.\d{1,5}\.\d{1,5}\z")
                || !Version.TryParse(version, out var v) || v.ToString(3) != version
                || bytes < 1024 || bytes > 16777216 || !Regex.IsMatch(sha256 ?? "", @"\A[A-F0-9]{64}\z")
                || string.IsNullOrEmpty(notes) || notes.Length > 3000)
                throw new InvalidDataException();
            using (var rsa = RSA.Create())
            {
                rsa.FromXmlString("<RSAKeyValue><Modulus>9SUaQAdkFKER/mdHWqbbRdsTZOLsP+xwI1Z8WGBUTllGYCvb4wojaUyuIzcTlYoUVxJtGzKFiVnSl7HM/dpqzBTjxgRsjKWHdkoZTgkNl9g+YkZOy1kBFpEbQTwaHydhc9FHeglC7Y779h7cUOng0pSON4teeOgvdQthgGpE+mToyEjZIPCyDPvQ8bsLU6XnCNALhgCCuXA5BO3jTeFQ1E9RygyKNEpmvHvY/38/+9W0X7uUnXEg3cjjIUVo5EzF2S98+sAebC5qzH9M09Of4luw64dwm1TS1TeOMscaFBK+8r2xYd9yMkOG9b1JaGBFoAvkfPnYBAeIjh3lNmUuHf4jiUM5Rj3SbjyqBNDYZ4Gl4HqSJ3u/Mzf/5Gz1MsBVR3qlO/hX8mEogiaQ7kXfewKuru8cWB8BnXqHWqHxtIOpDZ3jh+GI0d8EQXAVR7gVMWoMoxAVTmtkj125v0tgLtD1C9Ye2l0f+b8vaF01+OtbBSwBTFCTFCwHNh9QtLW1</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>");
                if (!rsa.VerifyData(Encoding.UTF8.GetBytes(Canonical), Convert.FromBase64String(signature),
                    HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) throw new InvalidDataException();
            }
        }

        internal void VerifyFile(string path)
        {
            using (var f = File.OpenRead(path))
            using (var hash = SHA256.Create())
                if (f.Length != bytes || BitConverter.ToString(hash.ComputeHash(f)).Replace("-", "") != sha256)
                    throw new InvalidDataException();
            if (FileVersionInfo.GetVersionInfo(path).ProductVersion != version) throw new InvalidDataException();
        }
    }

    public sealed class UpdatePrefs
    {
        public long CheckedUtc;
        public string Skipped;
        public bool Disabled;
        public UpdateInfo Cached;
    }

    internal interface IUpdateSource
    {
        string Edition { get; }
        Task<UpdateInfo> Latest();
        Task Download(UpdateInfo info, Stream target, Action<int> progress);
    }

    internal sealed class Updates : IDisposable
    {
        readonly IUpdateSource source;
        readonly string path;
        readonly UpdatePrefs prefs;
        readonly DispatcherTimer timer = new DispatcherTimer();
        readonly Action exit;
        readonly Func<bool> ready;
        bool checking, closed;
        DateTime retry;
        internal event Action Changed;
        internal UpdateInfo Offer { get; private set; }
        internal bool Busy { get; private set; }
        internal int Percent { get; private set; }
        internal string Status { get; private set; }
        internal DateTime NextNotice;
        internal bool Automatic
        {
            get => !prefs.Disabled;
            set
            {
                prefs.Disabled = !value;
                if (value) { prefs.CheckedUtc = 0; retry = DateTime.MinValue; }
                else if (!Busy) Present(null);
                Save();
            }
        }
        internal static readonly Version Current = Version.Parse(
            FileVersionInfo.GetVersionInfo(Assembly.GetExecutingAssembly().Location).ProductVersion);

        internal Updates(IUpdateSource source, Action exit, Func<bool> ready)
        {
            this.source = source;
            this.exit = exit;
            this.ready = ready;
            path = Path.Combine(Paths.DataDir, "updates-" + source.Edition + ".json");
            prefs = Json.Load<UpdatePrefs>(path);
            if (Automatic && prefs.Cached != null)
            {
                try
                {
                    prefs.Cached.Validate(source.Edition);
                    if (Version.Parse(prefs.Cached.version) > Current && prefs.Skipped != prefs.Cached.version)
                        Offer = prefs.Cached;
                }
                catch { prefs.CheckedUtc = 0; prefs.Cached = null; }
            }
            timer.Interval = TimeSpan.FromSeconds(10);
            timer.Tick += async (_, __) => {
                timer.Interval = TimeSpan.FromMinutes(5);
                if (Automatic && DateTime.UtcNow >= retry && Due(DateTime.UtcNow, prefs.CheckedUtc))
                    await Check(false);
            };
            timer.Start();
        }
        internal static bool Due(DateTime now, long last) => last <= 0 || last > now.Ticks || now.Ticks - last >= TimeSpan.TicksPerDay;
        void Save() { try { Json.Save(path, prefs); } catch (Exception ex) { Paths.Log(ex); } }
        void Present(UpdateInfo info)
        {
            Offer = info;
            Status = null;
            NextNotice = DateTime.MinValue;
            Changed?.Invoke();
        }
        internal async Task Check(bool manual)
        {
            if (closed) return;
            if (checking || Busy) { if (manual) MessageBox.Show(Busy ? "正在下载更新" : "正在检查更新", "NotchTodo"); return; }
            checking = true;
            try
            {
                var info = await source.Latest();
                if (closed || (!manual && !Automatic)) return;
                info.Validate(source.Edition);
                if (Busy || closed) return;
                bool newer = Version.Parse(info.version) > Current;
                prefs.Cached = newer ? info : null;
                prefs.CheckedUtc = DateTime.UtcNow.Ticks;
                retry = DateTime.UtcNow.AddDays(1);
                Save();
                Present(newer && (manual || prefs.Skipped != info.version) ? info : null);
                if (manual)
                {
                    if (newer) Details();
                    else MessageBox.Show("已是最新版本  v" + Current, "NotchTodo");
                }
            }
            catch
            {
                retry = DateTime.UtcNow.AddHours(1);
                if (manual && !closed) MessageBox.Show("暂时无法验证更新，请检查网络或稍后重试。" + sourceHint, "NotchTodo");
            }
            finally { checking = false; }
        }
        const string sourceHint = "请检查 GitHub 连接。";
        internal void Details()
        {
            if (Offer != null && !Busy) MessageBox.Show(Offer.notes + "\n\n在刘海中勾选即可更新并重启。左滑可跳过此版本。", "NotchTodo  v" + Offer.version);
        }
        internal void Skip()
        {
            if (Offer == null || Busy) return;
            prefs.Skipped = Offer.version;
            prefs.CheckedUtc = DateTime.UtcNow.Ticks;
            Save();
            Present(null);
        }
        internal async Task Install()
        {
            if (Busy || closed || Offer == null) return;
            if (checking) { Status = "正在检查新版，请稍后勾选"; Changed?.Invoke(); return; }
            var info = Offer;
            Busy = true; Percent = 0; Status = null; Changed?.Invoke();
            bool handedOff = false;
            string file = null;
            try
            {
                file = UpdateSwap.Stage(Guid.NewGuid().ToString("N"));
                using (var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    await source.Download(info, output, count => {
                        int p = Math.Min(99, (int)(100L * count / info.bytes));
                        if (!closed && p != Percent) { Percent = p; Changed?.Invoke(); }
                    });
                if (closed) return;
                info.Validate(source.Edition);
                using (var locked = File.OpenRead(file))
                {
                    info.VerifyFile(file);
                    Percent = 100; Changed?.Invoke();
                    if (!ready()) { Status = "请先保存正在编辑的内容，再勾选更新"; return; }
                    UpdateSwap.Begin(file);
                    handedOff = true;
                }
                exit();
            }
            catch (UnauthorizedAccessException) { Status = "目录不可写，请使用安装包升级"; }
            catch (InvalidDataException) { Status = "更新包校验失败，已取消安装"; }
            catch { Status = "更新失败，重新勾选可重试"; }
            finally
            {
                if (!handedOff)
                {
                    if (file != null) UpdateSwap.Remove(file);
                    Busy = false;
                    if (!closed) Changed?.Invoke();
                }
            }
        }
        public void Dispose() { closed = true; timer.Stop(); Changed = null; }
    }

    // Executable-only releases use the existing runtime, fonts and data directory.
    // Run the verified new binary as a temporary helper. Never accept a target path.
    internal static class UpdateSwap
    {
        static string Home => AppDomain.CurrentDomain.BaseDirectory;
        static string App => Path.Combine(Home, "NotchTodo.exe");
        internal static string Stage(string id) => Path.Combine(Home, "NotchTodo-update-" + id + ".exe");
        internal static void Remove(string path) { try { File.Delete(path); } catch { } }
        internal static void Begin(string file)
        {
            if (!string.Equals(Assembly.GetExecutingAssembly().Location, App, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Renamed executable");
            if (Process.Start(new ProcessStartInfo(file, "--apply-update " + Process.GetCurrentProcess().Id)
                { WorkingDirectory = Home, UseShellExecute = false }) == null) throw new IOException();
        }
        internal static void Signal(string[] args)
        {
            if (args.Length != 2 || args[0] != "--updated" || !Guid.TryParseExact(args[1], "N", out _)) return;
            try { using (var ready = EventWaitHandle.OpenExisting("Local\\NotchTodoReady-" + args[1])) ready.Set(); }
            catch (WaitHandleCannotBeOpenedException) { }
            var old = Stage(args[1]);
            Task.Run(async () => {
                for (int i = 0; i < 12 && File.Exists(old); i++)
                {
                    await Task.Delay(1000);
                    try { if (FileVersionInfo.GetVersionInfo(old).ProductVersion == Updates.Current.ToString()) Remove(old); }
                    catch { }
                }
            });
        }
        internal static int Apply(string pid)
        {
            string self = Assembly.GetExecutingAssembly().Location;
            var m = Regex.Match(Path.GetFileName(self), @"\ANotchTodo-update-([a-f0-9]{32})\.exe\z");
            if (!m.Success || !int.TryParse(pid, out int parent) || parent <= 0) return 2;
            string id = m.Groups[1].Value, next = self + ".new", backup = self + ".bak";
            bool swapped = false;
            try
            {
                try { using (var p = Process.GetProcessById(parent)) if (!p.WaitForExit(30000)) return 3; }
                catch (ArgumentException) { }
                if (File.GetAttributes(App).HasFlag(FileAttributes.ReparsePoint) ||
                    Version.Parse(FileVersionInfo.GetVersionInfo(App).ProductVersion) >= Updates.Current) return 4;
                using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, "Local\\NotchTodoReady-" + id))
                {
                    File.Copy(self, next);
                    File.Replace(next, App, backup, true);
                    swapped = true;
                    using (var child = Process.Start(new ProcessStartInfo(App, "--updated " + id)
                        { WorkingDirectory = Home, UseShellExecute = false }))
                    {
                        for (int i = 0; i < 120; i++)
                        {
                            if (ready.WaitOne(250)) { Remove(backup); return 0; }
                            if (child == null || child.HasExited) throw new IOException();
                        }
                        // A slow or suspended process may still be using the file.
                        return 5;
                    }
                }
            }
            catch
            {
                try
                {
                    if (swapped && File.Exists(backup)) File.Replace(backup, App, null, true);
                    Process.Start(new ProcessStartInfo(App) { WorkingDirectory = Home, UseShellExecute = false });
                }
                catch { }
                MessageBox.Show("更新未完成，请检查安装目录或手动安装。", "NotchTodo");
                return 1;
            }
            finally { Remove(next); }
        }
    }
}