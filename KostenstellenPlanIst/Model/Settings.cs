using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace PlanIst.Model
{
    /// <summary>
    /// Oberflächen-Einstellungen in planist-einstellungen.txt neben der Datendatei
    /// (Schlüssel=Wert je Zeile). Die Datendatei bleibt davon unberührt.
    /// </summary>
    public sealed class Settings
    {
        private readonly Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public string FilePath { get; }
        public bool ReadOnly;

        public Settings(string dataFile)
        {
            FilePath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dataFile)) ?? ".", "planist-einstellungen.txt");
            try
            {
                if (File.Exists(FilePath))
                    foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                    {
                        int i = line.IndexOf('=');
                        if (i > 0) map[line.Substring(0, i).Trim()] = line.Substring(i + 1);
                    }
            }
            catch { }
        }

        public string Get(string key, string def = "") => map.TryGetValue(key, out var v) ? v : def;
        public bool GetBool(string key, bool def) => map.TryGetValue(key, out var v) ? v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase) : def;
        public int GetInt(string key, int def) => map.TryGetValue(key, out var v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : def;

        public void Set(string key, string value)
        {
            value = (value ?? "").Replace("\r", " ").Replace("\n", " ");
            if (map.TryGetValue(key, out var old) && old == value) return;
            map[key] = value;
            Save();
        }
        public void Set(string key, bool value) => Set(key, value ? "1" : "0");
        public void Set(string key, int value) => Set(key, value.ToString(CultureInfo.InvariantCulture));

        public HashSet<string> GetSet(string key) =>
            new HashSet<string>(Get(key).Split(new[] { '\u001F' }, StringSplitOptions.RemoveEmptyEntries));
        public void SetSet(string key, IEnumerable<string> values) => Set(key, string.Join("\u001F", values));

        public void Save()
        {
            if (ReadOnly) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllLines(FilePath, map.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase).Select(k => k.Key + "=" + k.Value), new UTF8Encoding(false));
            }
            catch { }
        }
    }
}
