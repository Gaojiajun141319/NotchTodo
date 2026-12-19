using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace NotchTodo.Core
{
    /// <summary>
    /// Data lives in &lt;install dir&gt;\data. If that folder is not writable
    /// (e.g. installed under Program Files), fall back to %APPDATA%\NotchTodo.
    /// </summary>
    public static class Paths
    {
        public static string DataDir { get; private set; }
        public static string TodosFile => Path.Combine(DataDir, "todos.json");
        public static string SettingsFile => Path.Combine(DataDir, "settings.json");
        public static string LogFile => Path.Combine(DataDir, "error.log");

        public static void Init()
        {
            var local = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
            DataDir = CanWrite(local)
                ? local
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NotchTodo");
            Directory.CreateDirectory(DataDir);
        }

        static bool CanWrite(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                var probe = Path.Combine(dir, ".write-test");
                File.WriteAllText(probe, "");
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        public static void Log(Exception ex)
        {
            try
            {
                File.AppendAllText(LogFile, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}{Environment.NewLine}{Environment.NewLine}");
            }
            catch { }
        }
    }

    /// <summary>Tiny JSON helper on the built-in DataContractJsonSerializer (no NuGet deps).</summary>
    public static class Json
    {
        static DataContractJsonSerializerSettings Settings() => new DataContractJsonSerializerSettings
        {
            UseSimpleDictionaryFormat = true,
            DateTimeFormat = new DateTimeFormat("yyyy-MM-ddTHH:mm:ss"),
        };

        public static T Load<T>(string path) where T : class, new()
        {
            try
            {
                if (!File.Exists(path)) return new T();
                using (var fs = OpenWithoutBom(path))
                    return (T)new DataContractJsonSerializer(typeof(T), Settings()).ReadObject(fs) ?? new T();
            }
            catch (Exception ex)
            {
                Paths.Log(ex);
                try { File.Copy(path, path + ".broken", true); } catch { }
                return new T();
            }
        }

        /// <summary>Strict read: throws if the file is missing or not valid JSON for T.</summary>
        public static T Read<T>(string path) where T : class
        {
            using (var fs = OpenWithoutBom(path))
                return (T)new DataContractJsonSerializer(typeof(T), Settings()).ReadObject(fs);
        }

        /// <summary>Files saved by Notepad and many editors start with a UTF-8 BOM, which the JSON reader rejects.</summary>
        static Stream OpenWithoutBom(string path)
        {
            var bytes = File.ReadAllBytes(path);
            int skip = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            return new MemoryStream(bytes, skip, bytes.Length - skip, false);
        }

        /// <summary>Crash-safe write: temp file then replace.</summary>
        public static void Save<T>(string path, T obj)
        {
            var tmp = path + ".tmp";
            using (var fs = File.Create(tmp))
            using (var w = JsonReaderWriterFactory.CreateJsonWriter(fs, new UTF8Encoding(false), false, true, "  "))
            {
                new DataContractJsonSerializer(typeof(T), Settings()).WriteObject(w, obj);
                w.Flush();
            }
            if (File.Exists(path))
            {
                try { File.Replace(tmp, path, null); return; }
                catch (IOException) { File.Delete(path); }
            }
            File.Move(tmp, path);
        }
    }
}
