using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace AsasfansLiveReminder
{
    internal sealed class AppConfig
    {
        public static readonly int[] LeadChoices = { 0, 5, 10, 15, 30, 60 };
        public static readonly int[] RefreshChoices = { 5, 10, 15, 20, 30, 60 };
        public static readonly int[] LivePollChoices = { 30, 60, 120, 300 };
        public static readonly int[] FontScaleChoices = { 90, 100, 110, 120, 130, 150 };

        public int LeadMinutes = 0;
        public bool AutoStart = true;
        public bool Paused = false;
        public bool ShowOther = false;
        public bool FallbackPopup = true;
        public bool MonitorLive = true;
        public int NotificationSeconds = 20;
        public int LivePollSeconds = 60;
        public int RefreshMinutes = 20;
        public string Theme = "light";
        public int FontScale = 100;
        public List<string> CustomRooms = new List<string>();
        public List<string> Members = new List<string>(EventClassifier.AllMembers);
        public string FeedUrl = CalendarFeed.DefaultUrl;
        public string LiveApiBase = LiveApi.DefaultBase;
        public bool FirstRun = true;
        public string DataDir = "";

        public string ConfigPath
        {
            get { return Path.Combine(DataDir, "config.ini"); }
        }

        public static AppConfig Load(string dataDir)
        {
            AppConfig config = new AppConfig();
            config.DataDir = dataDir;
            try
            {
                if (!File.Exists(config.ConfigPath)) return config;
                string[] lines = File.ReadAllLines(config.ConfigPath, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line[0] == '#' || line[0] == ';' || line[0] == '[') continue;
                    int equals = line.IndexOf('=');
                    if (equals <= 0) continue;
                    string key = line.Substring(0, equals).Trim();
                    string value = line.Substring(equals + 1).Trim();
                    switch (key.ToLowerInvariant())
                    {
                        case "lead":
                            config.LeadMinutes = ParseLead(value);
                            break;
                        case "autostart":
                            config.AutoStart = ParseBool(value, true);
                            break;
                        case "paused":
                            config.Paused = ParseBool(value, false);
                            break;
                        case "showother":
                            config.ShowOther = ParseBool(value, false);
                            break;
                        case "fallbackpopup":
                            config.FallbackPopup = ParseBool(value, true);
                            break;
                        case "monitorlive":
                            config.MonitorLive = ParseBool(value, true);
                            break;
                        case "notificationseconds":
                            int seconds;
                            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out seconds))
                            {
                                config.NotificationSeconds = ClampNotificationSeconds(seconds);
                            }
                            break;
                        case "customrooms":
                            config.CustomRooms = ParseCustomRooms(value);
                            break;
                        case "livepollseconds":
                            int liveSeconds;
                            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out liveSeconds))
                            {
                                config.LivePollSeconds = ClampLivePollSeconds(liveSeconds);
                            }
                            break;
                        case "liveapi":
                            config.LiveApiBase = ValidateUrl(value, LiveApi.DefaultBase);
                            break;
                        case "refresh":
                            int refresh;
                            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out refresh) &&
                                refresh >= 5 && refresh <= 180)
                            {
                                config.RefreshMinutes = refresh;
                            }
                            break;
                        case "members":
                            config.Members = ParseMembers(value);
                            break;
                        case "feedurl":
                            config.FeedUrl = ValidateUrl(value, CalendarFeed.DefaultUrl);
                            break;
                        case "firstrun":
                            config.FirstRun = ParseBool(value, true);
                            break;
                        case "theme":
                            config.Theme = global::AsasfansLiveReminder.Theme.ToKey(
                                global::AsasfansLiveReminder.Theme.Parse(value));
                            break;
                        case "fontscale":
                            int fontScale;
                            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out fontScale))
                            {
                                config.FontScale = ClampFontScale(fontScale);
                            }
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("读取配置失败，使用默认值", ex);
            }
            return config;
        }

        public void Save()
        {
            try
            {
                if (!Directory.Exists(DataDir)) Directory.CreateDirectory(DataDir);
                StringBuilder builder = new StringBuilder();
                builder.AppendLine("# Asasfans 开播提醒 — 配置");
                builder.AppendLine("# lead：0 表示准点提醒；也可以填 5、10、15、30、60");
                builder.AppendLine("lead=" + LeadMinutes.ToString(CultureInfo.InvariantCulture));
                builder.AppendLine("autostart=" + (AutoStart ? "1" : "0"));
                builder.AppendLine("paused=" + (Paused ? "1" : "0"));
                builder.AppendLine("showOther=" + (ShowOther ? "1" : "0"));
                builder.AppendLine("fallbackPopup=" + (FallbackPopup ? "1" : "0"));
                builder.AppendLine("monitorLive=" + (MonitorLive ? "1" : "0"));
                builder.AppendLine("notificationSeconds=" +
                    ClampNotificationSeconds(NotificationSeconds).ToString(CultureInfo.InvariantCulture));
                builder.AppendLine("customRooms=" + string.Join(";", CustomRooms.ToArray()));
                builder.AppendLine("livePollSeconds=" +
                    ClampLivePollSeconds(LivePollSeconds).ToString(CultureInfo.InvariantCulture));
                builder.AppendLine("liveApi=" + LiveApiBase);
                builder.AppendLine("refresh=" + RefreshMinutes.ToString(CultureInfo.InvariantCulture));
                builder.AppendLine("theme=" + Theme);
                builder.AppendLine("fontScale=" + ClampFontScale(FontScale).ToString(CultureInfo.InvariantCulture));
                builder.AppendLine("members=" + string.Join(";", Members.ToArray()));
                builder.AppendLine("feedUrl=" + FeedUrl);
                builder.AppendLine("firstRun=" + (FirstRun ? "1" : "0"));
                string temp = ConfigPath + ".tmp";
                File.WriteAllText(temp, builder.ToString(), new UTF8Encoding(false));
                if (File.Exists(ConfigPath))
                {
                    try { File.Replace(temp, ConfigPath, null); }
                    catch
                    {
                        File.Copy(temp, ConfigPath, true);
                        File.Delete(temp);
                    }
                }
                else
                {
                    File.Move(temp, ConfigPath);
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("保存配置失败", ex);
            }
        }

        public AppConfig Copy()
        {
            AppConfig copy = new AppConfig();
            copy.LeadMinutes = LeadMinutes;
            copy.AutoStart = AutoStart;
            copy.Paused = Paused;
            copy.ShowOther = ShowOther;
            copy.FallbackPopup = FallbackPopup;
            copy.MonitorLive = MonitorLive;
            copy.NotificationSeconds = NotificationSeconds;
            copy.LivePollSeconds = LivePollSeconds;
            copy.RefreshMinutes = RefreshMinutes;
            copy.Theme = Theme;
            copy.FontScale = FontScale;
            copy.CustomRooms = new List<string>(CustomRooms);
            copy.Members = new List<string>(Members);
            copy.FeedUrl = FeedUrl;
            copy.LiveApiBase = LiveApiBase;
            copy.FirstRun = FirstRun;
            copy.DataDir = DataDir;
            return copy;
        }

        public static string LeadLabel(int minutes)
        {
            return minutes <= 0 ? "准点提醒" : "提前 " + minutes + " 分钟";
        }

        public static string RefreshLabel(int minutes)
        {
            return minutes + " 分钟";
        }

        /// <summary>Keeps the topmost reminder visible long enough to notice,
        /// but not so long that stale reminders pile up.</summary>
        public static int ClampNotificationSeconds(int seconds)
        {
            if (seconds < 5) return 5;
            if (seconds > 300) return 300;
            return seconds;
        }

        public static int ClampLivePollSeconds(int seconds)
        {
            if (seconds < 15) return 15;
            if (seconds > 600) return 600;
            return seconds;
        }

        /// <summary>Font size is applied as a zoom factor; keep it inside a
        /// sane range so text never becomes unreadable or absurdly large.</summary>
        public static int ClampFontScale(int percent)
        {
            if (percent < 90) return 90;
            if (percent > 150) return 150;
            return percent;
        }

        private static int ParseLead(string value)
        {
            int minutes;
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out minutes))
            {
                return 0;
            }
            for (int i = 0; i < LeadChoices.Length; i++)
            {
                if (LeadChoices[i] == minutes) return minutes;
            }
            return 0;
        }

        private static bool ParseBool(string value, bool fallback)
        {
            if (string.IsNullOrEmpty(value)) return fallback;
            string normalized = value.Trim().ToLowerInvariant();
            if (normalized == "1" || normalized == "true" || normalized == "yes" || normalized == "on")
            {
                return true;
            }
            if (normalized == "0" || normalized == "false" || normalized == "no" || normalized == "off")
            {
                return false;
            }
            return fallback;
        }

        private static List<string> ParseMembers(string value)
        {
            List<string> result = new List<string>();
            string[] parts = value.Split(new[] { ';', ',', '，' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string name = parts[i].Trim();
                for (int j = 0; j < EventClassifier.AllMembers.Length; j++)
                {
                    if (string.Equals(name, EventClassifier.AllMembers[j], StringComparison.Ordinal))
                    {
                        if (!result.Contains(name)) result.Add(name);
                        break;
                    }
                }
            }
            if (result.Count == 0)
            {
                result.AddRange(EventClassifier.AllMembers);
            }
            return result;
        }

        private static List<string> ParseCustomRooms(string value)
        {
            List<string> result = new List<string>();
            if (string.IsNullOrEmpty(value)) return result;
            string[] parts = value.Split(new[] { ';', ',', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string item = parts[i].Trim();
                if (item.Length > 0 && !result.Contains(item)) result.Add(item);
            }
            return result;
        }

        private static string ValidateUrl(string value, string fallback)
        {
            Uri uri;
            if (!string.IsNullOrEmpty(value) &&
                Uri.TryCreate(value.Trim(), UriKind.Absolute, out uri) &&
                (string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase)) &&
                uri.Host.Length > 0 &&
                uri.UserInfo.Length == 0)
            {
                return uri.AbsoluteUri;
            }
            return fallback;
        }
    }
}
