using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace AsasfansLiveReminder
{
    /// <summary>
    /// Remembers which occurrence has already produced a notification, so a
    /// restart, a feed refresh, or a lead-time change does not notify twice.
    /// </summary>
    internal sealed class FiredStore
    {
        private readonly object _sync = new object();
        private readonly string _path;
        private readonly Dictionary<string, DateTime> _items;

        public FiredStore(string dataDir)
        {
            _path = Path.Combine(dataDir, "fired.tsv");
            _items = Load();
        }

        public bool Contains(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            lock (_sync)
            {
                return _items.ContainsKey(key);
            }
        }

        public void Add(string key, DateTime firedAtUtc)
        {
            if (string.IsNullOrEmpty(key)) return;
            lock (_sync)
            {
                _items[key] = firedAtUtc;
            }
        }

        public void Save()
        {
            try
            {
                List<KeyValuePair<string, DateTime>> snapshot;
                lock (_sync)
                {
                    DateTime cutoff = DateTime.UtcNow.AddDays(-14);
                    List<string> stale = new List<string>();
                    foreach (KeyValuePair<string, DateTime> entry in _items)
                    {
                        if (entry.Value < cutoff) stale.Add(entry.Key);
                    }
                    for (int i = 0; i < stale.Count; i++)
                    {
                        _items.Remove(stale[i]);
                    }
                    snapshot = new List<KeyValuePair<string, DateTime>>(_items);
                }
                snapshot.Sort(delegate(KeyValuePair<string, DateTime> a, KeyValuePair<string, DateTime> b)
                {
                    return b.Value.CompareTo(a.Value);
                });
                int keep = Math.Min(snapshot.Count, 500);
                StringBuilder builder = new StringBuilder();
                for (int i = 0; i < keep; i++)
                {
                    builder.Append(snapshot[i].Value.ToString("o", CultureInfo.InvariantCulture));
                    builder.Append('\t');
                    builder.Append(snapshot[i].Key);
                    builder.Append('\n');
                }
                string directory = Path.GetDirectoryName(_path);
                if (!Directory.Exists(directory)) Directory.CreateDirectory(directory);
                string temp = _path + ".tmp";
                File.WriteAllText(temp, builder.ToString(), new UTF8Encoding(false));
                if (File.Exists(_path))
                {
                    try { File.Replace(temp, _path, null); }
                    catch
                    {
                        File.Copy(temp, _path, true);
                        File.Delete(temp);
                    }
                }
                else
                {
                    File.Move(temp, _path);
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("保存已提醒状态失败", ex);
            }
        }

        public void Clear()
        {
            lock (_sync) { _items.Clear(); }
            Save();
        }

        private Dictionary<string, DateTime> Load()
        {
            Dictionary<string, DateTime> result = new Dictionary<string, DateTime>(StringComparer.Ordinal);
            try
            {
                if (!File.Exists(_path)) return result;
                string[] lines = File.ReadAllLines(_path, Encoding.UTF8);
                DateTime cutoff = DateTime.UtcNow.AddDays(-14);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (line.Length == 0) continue;
                    int tab = line.IndexOf('\t');
                    if (tab <= 0 || tab + 1 >= line.Length) continue;
                    DateTime firedAt;
                    if (!DateTime.TryParse(line.Substring(0, tab), CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind, out firedAt))
                    {
                        continue;
                    }
                    if (firedAt.Kind != DateTimeKind.Utc) firedAt = firedAt.ToUniversalTime();
                    if (firedAt < cutoff) continue;
                    string key = line.Substring(tab + 1);
                    result[key] = firedAt;
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("读取已提醒状态失败", ex);
            }
            return result;
        }
    }
}
