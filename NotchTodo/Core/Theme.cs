using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;

namespace NotchTodo.Core
{
    /// <summary>
    /// A theme is a named set of colours + radii. Applying it copies its values into
    /// <see cref="AppSettings"/>; the user can then fine-tune any of them on top.
    ///
    /// Custom themes are plain JSON files in  data\themes\*.json  (or a themes\ folder
    /// next to the exe, for themes shipped with a release). Any key may be omitted —
    /// omitted keys leave the current setting unchanged. Example:
    ///
    ///   { "Name": "薄荷", "Author": "you", "ExpandedColor": "#FFDFF5EA", "TextColor": "#FF1F3A2E",
    ///     "AccentColor": "#FF2E9E6B", "ExpandedRadius": 18 }
    /// </summary>
    [DataContract]
    public sealed class Theme
    {
        [DataMember(EmitDefaultValue = false)] public string Name;
        [DataMember(EmitDefaultValue = false)] public string Author;
        [DataMember(EmitDefaultValue = false)] public string Description;

        [DataMember(EmitDefaultValue = false)] public string CollapsedColor;
        [DataMember(EmitDefaultValue = false)] public string ExpandedColor;
        [DataMember(EmitDefaultValue = false)] public string TextColor;
        [DataMember(EmitDefaultValue = false)] public string AccentColor;
        [DataMember(EmitDefaultValue = false)] public string AlarmColor;
        [DataMember(EmitDefaultValue = false)] public string SheetColor;
        [DataMember(EmitDefaultValue = false)] public string TickerDotColor;

        [DataMember(EmitDefaultValue = false)] public double? CollapsedRadius;
        [DataMember(EmitDefaultValue = false)] public double? EarRadius;
        [DataMember(EmitDefaultValue = false)] public double? ExpandedRadius;
        [DataMember(EmitDefaultValue = false)] public double? InputRadius;
        [DataMember(EmitDefaultValue = false)] public double? CheckboxRadius;
        [DataMember(EmitDefaultValue = false)] public double? CollapsedOpacity;
        [DataMember(EmitDefaultValue = false)] public double? ExpandedOpacity;

        /// <summary>"graphite", "sunny", or "file:&lt;name&gt;" for custom themes. Not serialised.</summary>
        public string Id;
        public bool BuiltIn;
        public string FilePath;

        // ------------------------------------------------------------ built-ins

        public static Theme Graphite => new Theme
        {
            Id = "graphite", BuiltIn = true, Name = "石墨琥珀", Author = "NotchTodo",
            Description = "深灰便签，琥珀色点缀。夜间与深色壁纸友好。",
            CollapsedColor = "#FF000000", ExpandedColor = "#FF1C1C1E", TextColor = "#FFF2F2F2",
            AccentColor = "#FFF8B733", AlarmColor = "#FFF8B733", SheetColor = "#FA2C2C2E", TickerDotColor = "#FF34C759",
            CollapsedRadius = 12, EarRadius = 8, ExpandedRadius = 22, InputRadius = 8, CheckboxRadius = 4,
            CollapsedOpacity = 1, ExpandedOpacity = 1,
        };

        public static Theme Sunny => new Theme
        {
            Id = "sunny", BuiltIn = true, Name = "暖阳纸感", Author = "NotchTodo",
            Description = "经典黄色便利贴，深褐文字，对比清晰。",
            CollapsedColor = "#FF000000", ExpandedColor = "#FFF7B533", TextColor = "#FF3D3324",
            AccentColor = "#FF3D3324", AlarmColor = "#FFC2410C", SheetColor = "#F7FFFCF4", TickerDotColor = "#FF34C759",
            CollapsedRadius = 12, EarRadius = 8, ExpandedRadius = 22, InputRadius = 8, CheckboxRadius = 4,
            CollapsedOpacity = 1, ExpandedOpacity = 1,
        };

        public static IEnumerable<Theme> BuiltIns => new[] { Graphite, Sunny };

        // ------------------------------------------------------------ custom files

        public static string UserDir => Path.Combine(Paths.DataDir, "themes");
        static string ShippedDir => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "themes");

        /// <summary>Built-ins first, then every readable *.json in the theme folders.</summary>
        public static List<Theme> All()
        {
            var list = BuiltIns.ToList();
            foreach (var dir in new[] { ShippedDir, UserDir }.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var f in Directory.GetFiles(dir, "*.json").OrderBy(f => f))
                {
                    var t = TryLoad(f);
                    if (t != null && list.All(x => x.Id != t.Id)) list.Add(t);
                }
            }
            return list;
        }

        public static Theme TryLoad(string file)
        {
            try
            {
                var t = Json.Read<Theme>(file);
                if (t == null) return null;
                t.Id = "file:" + Path.GetFileNameWithoutExtension(file);
                t.FilePath = file;
                if (string.IsNullOrWhiteSpace(t.Name)) t.Name = Path.GetFileNameWithoutExtension(file);
                return t;
            }
            catch (Exception ex) { Paths.Log(ex); return null; }
        }

        /// <summary>Copies a theme file the user picked into data\themes and returns it.</summary>
        public static Theme Import(string sourceFile)
        {
            var t = TryLoad(sourceFile) ?? throw new InvalidDataException("不是有效的主题文件");
            Directory.CreateDirectory(UserDir);
            var dest = Path.Combine(UserDir, SafeName(Path.GetFileNameWithoutExtension(sourceFile)) + ".json");
            if (!string.Equals(Path.GetFullPath(sourceFile), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
                File.Copy(sourceFile, dest, true);
            return TryLoad(dest);
        }

        /// <summary>Snapshot of the current look as a shareable theme file.</summary>
        public static Theme FromSettings(AppSettings s, string name, string author) => new Theme
        {
            Name = name, Author = author,
            CollapsedColor = s.CollapsedColor, ExpandedColor = s.ExpandedColor, TextColor = s.TextColor,
            AccentColor = s.AccentColor, AlarmColor = s.AlarmColor, SheetColor = s.SheetColor, TickerDotColor = s.TickerDotColor,
            CollapsedRadius = s.CollapsedRadius, EarRadius = s.EarRadius, ExpandedRadius = s.ExpandedRadius,
            InputRadius = s.InputRadius, CheckboxRadius = s.CheckboxRadius,
            CollapsedOpacity = s.CollapsedOpacity, ExpandedOpacity = s.ExpandedOpacity,
        };

        public void SaveTo(string file) => Json.Save(file, this);

        // ------------------------------------------------------------ apply

        public void ApplyTo(AppSettings s)
        {
            if (!string.IsNullOrWhiteSpace(CollapsedColor)) s.CollapsedColor = CollapsedColor;
            if (!string.IsNullOrWhiteSpace(ExpandedColor)) s.ExpandedColor = ExpandedColor;
            if (!string.IsNullOrWhiteSpace(TextColor)) s.TextColor = TextColor;
            if (!string.IsNullOrWhiteSpace(AccentColor)) s.AccentColor = AccentColor;
            s.AlarmColor = !string.IsNullOrWhiteSpace(AlarmColor) ? AlarmColor : s.AccentColor;
            if (!string.IsNullOrWhiteSpace(SheetColor)) s.SheetColor = SheetColor;
            if (!string.IsNullOrWhiteSpace(TickerDotColor)) s.TickerDotColor = TickerDotColor;
            if (CollapsedRadius is double a) s.CollapsedRadius = a;
            if (EarRadius is double b) s.EarRadius = b;
            if (ExpandedRadius is double c) s.ExpandedRadius = c;
            if (InputRadius is double d) s.InputRadius = d;
            if (CheckboxRadius is double e) s.CheckboxRadius = e;
            if (CollapsedOpacity is double f) s.CollapsedOpacity = f;
            if (ExpandedOpacity is double g) s.ExpandedOpacity = g;
            s.Theme = Id ?? "";
            s.Sanitize();
        }

        /// <summary>True when every value this theme sets equals the current setting (i.e. not tuned since).</summary>
        public bool Matches(AppSettings s)
        {
            var probe = new AppSettings();
            Copy(s, probe);
            ApplyTo(probe);
            return Same(probe, s);
        }

        static void Copy(AppSettings from, AppSettings to)
        {
            to.CollapsedColor = from.CollapsedColor; to.ExpandedColor = from.ExpandedColor; to.TextColor = from.TextColor;
            to.AccentColor = from.AccentColor; to.AlarmColor = from.AlarmColor; to.SheetColor = from.SheetColor;
            to.TickerDotColor = from.TickerDotColor; to.CollapsedRadius = from.CollapsedRadius; to.EarRadius = from.EarRadius;
            to.ExpandedRadius = from.ExpandedRadius; to.InputRadius = from.InputRadius; to.CheckboxRadius = from.CheckboxRadius;
            to.CollapsedOpacity = from.CollapsedOpacity; to.ExpandedOpacity = from.ExpandedOpacity;
        }

        static bool Same(AppSettings x, AppSettings y) =>
            Eq(x.CollapsedColor, y.CollapsedColor) && Eq(x.ExpandedColor, y.ExpandedColor) && Eq(x.TextColor, y.TextColor)
            && Eq(x.AccentColor, y.AccentColor) && Eq(x.AlarmColor, y.AlarmColor) && Eq(x.SheetColor, y.SheetColor)
            && Eq(x.TickerDotColor, y.TickerDotColor)
            && x.CollapsedRadius == y.CollapsedRadius && x.EarRadius == y.EarRadius && x.ExpandedRadius == y.ExpandedRadius
            && x.InputRadius == y.InputRadius && x.CheckboxRadius == y.CheckboxRadius
            && x.CollapsedOpacity == y.CollapsedOpacity && x.ExpandedOpacity == y.ExpandedOpacity;

        static bool Eq(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        static string SafeName(string n)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) n = n.Replace(c, '_');
            return string.IsNullOrWhiteSpace(n) ? "theme" : n;
        }
    }
}
