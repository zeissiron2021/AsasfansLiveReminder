using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace AsasfansLiveReminder
{
    /// <summary>
    /// Minimal but correct iCalendar reader for the events the A-SOUL calendar
    /// publishes. It covers line folding, text escaping, UTC and TZID stamps,
    /// pure dates, exclusive DTEND, DURATION, STATUS, SEQUENCE and
    /// RECURRENCE-ID. Recurrence expansion is intentionally not implemented:
    /// the feed publishes explicit occurrences, and a partial RRULE engine
    /// would silently invent or drop events.
    /// </summary>
    internal static class IcsParser
    {
        private static readonly Regex TimedPattern =
            new Regex(@"^\d{8}T\d{6}Z?$", RegexOptions.CultureInvariant);
        private static readonly Regex DatePattern =
            new Regex(@"^\d{8}$", RegexOptions.CultureInvariant);
        private static readonly Regex DurationPattern = new Regex(
            @"^([+-])?P(?:(\d+)W)?(?:(\d+)D)?(?:T(?:(\d+)H)?(?:(\d+)M)?(?:(\d+)S)?)?$",
            RegexOptions.CultureInvariant);

        internal sealed class IcsProperty
        {
            public string Name;
            public Dictionary<string, string> Parameters = new Dictionary<string, string>();
            public string Value;
        }

        internal sealed class IcsDate
        {
            public DateTime Value;
            public bool IsDate;
        }

        public static List<LiveEvent> Parse(string text)
        {
            if (text == null) throw new FormatException("日历内容为空");
            List<string> lines = Unfold(text);
            if (lines.Count < 2)
            {
                throw new FormatException("日历内容不完整");
            }
            if (!string.Equals(lines[0].Trim(), "BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(lines[lines.Count - 1].Trim(), "END:VCALENDAR", StringComparison.OrdinalIgnoreCase))
            {
                throw new FormatException("不是完整的 VCALENDAR");
            }

            Dictionary<string, LiveEvent> events = new Dictionary<string, LiveEvent>(StringComparer.Ordinal);
            Dictionary<string, List<IcsProperty>> current = null;
            int alarmDepth = 0;

            for (int i = 0; i < lines.Count; i++)
            {
                string line = lines[i];
                if (line.Length == 0) continue;

                if (string.Equals(line, "BEGIN:VEVENT", StringComparison.OrdinalIgnoreCase))
                {
                    if (current != null) throw new FormatException("VEVENT 未闭合");
                    current = new Dictionary<string, List<IcsProperty>>(StringComparer.OrdinalIgnoreCase);
                    alarmDepth = 0;
                    continue;
                }
                if (string.Equals(line, "END:VEVENT", StringComparison.OrdinalIgnoreCase))
                {
                    if (current == null || alarmDepth != 0) throw new FormatException("VEVENT 不配对");
                    LiveEvent built = Build(current);
                    if (built != null)
                    {
                        LiveEvent previous;
                        if (!events.TryGetValue(built.Identity, out previous) ||
                            built.Sequence >= previous.Sequence)
                        {
                            events[built.Identity] = built;
                        }
                    }
                    current = null;
                    continue;
                }
                if (current == null) continue;

                if (line.StartsWith("BEGIN:", StringComparison.OrdinalIgnoreCase))
                {
                    alarmDepth++;
                    continue;
                }
                if (line.StartsWith("END:", StringComparison.OrdinalIgnoreCase) && alarmDepth > 0)
                {
                    alarmDepth--;
                    continue;
                }
                if (alarmDepth > 0) continue;

                IcsProperty property = ParseLine(line);
                if (property == null) continue;
                List<IcsProperty> bucket;
                if (!current.TryGetValue(property.Name, out bucket))
                {
                    bucket = new List<IcsProperty>();
                    current[property.Name] = bucket;
                }
                bucket.Add(property);
            }

            if (current != null) throw new FormatException("VEVENT 内容被截断");

            List<LiveEvent> result = new List<LiveEvent>(events.Values);
            result.Sort(delegate(LiveEvent a, LiveEvent b)
            {
                int time = a.StartUtc.CompareTo(b.StartUtc);
                return time != 0 ? time : string.CompareOrdinal(a.Identity, b.Identity);
            });
            return result;
        }

        /// <summary>Joins continuation lines and tolerates CRLF or bare LF.</summary>
        internal static List<string> Unfold(string text)
        {
            string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
            if (normalized.Length > 0 && normalized[0] == '\uFEFF')
            {
                normalized = normalized.Substring(1);
            }
            string[] raw = normalized.Split('\n');
            List<string> lines = new List<string>(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                string line = raw[i];
                if (line.Length == 0) continue;
                if ((line[0] == ' ' || line[0] == '\t') && lines.Count > 0)
                {
                    lines[lines.Count - 1] += line.Substring(1);
                }
                else
                {
                    lines.Add(line);
                }
            }
            return lines;
        }

        /// <summary>Splits NAME;PARAM=value:content, honouring quoted values.</summary>
        internal static IcsProperty ParseLine(string line)
        {
            int colon = -1;
            bool quoted = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '"') quoted = !quoted;
                else if (c == ':' && !quoted)
                {
                    colon = i;
                    break;
                }
            }
            if (colon <= 0) return null;

            string head = line.Substring(0, colon);
            string value = line.Substring(colon + 1);
            List<string> parts = SplitParameters(head);
            if (parts.Count == 0) return null;

            IcsProperty property = new IcsProperty();
            property.Name = parts[0].Trim().ToUpperInvariant();
            property.Value = value;
            for (int i = 1; i < parts.Count; i++)
            {
                string part = parts[i];
                int equals = part.IndexOf('=');
                if (equals <= 0) continue;
                string key = part.Substring(0, equals).Trim().ToUpperInvariant();
                string raw = part.Substring(equals + 1).Trim();
                if (raw.Length >= 2 && raw[0] == '"' && raw[raw.Length - 1] == '"')
                {
                    raw = raw.Substring(1, raw.Length - 2);
                }
                property.Parameters[key] = raw;
            }
            return property;
        }

        private static List<string> SplitParameters(string head)
        {
            List<string> parts = new List<string>();
            System.Text.StringBuilder buffer = new System.Text.StringBuilder();
            bool quoted = false;
            for (int i = 0; i < head.Length; i++)
            {
                char c = head[i];
                if (c == '"')
                {
                    quoted = !quoted;
                    buffer.Append(c);
                }
                else if (c == ';' && !quoted)
                {
                    parts.Add(buffer.ToString());
                    buffer.Length = 0;
                }
                else
                {
                    buffer.Append(c);
                }
            }
            parts.Add(buffer.ToString());
            return parts;
        }

        /// <summary>Reverses iCalendar text escaping.</summary>
        internal static string DecodeText(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            System.Text.StringBuilder buffer = new System.Text.StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c != '\\' || i + 1 >= value.Length)
                {
                    buffer.Append(c);
                    continue;
                }
                char next = value[++i];
                switch (next)
                {
                    case 'n':
                    case 'N':
                        buffer.Append('\n');
                        break;
                    case '\\':
                        buffer.Append('\\');
                        break;
                    case ',':
                        buffer.Append(',');
                        break;
                    case ';':
                        buffer.Append(';');
                        break;
                    default:
                        buffer.Append(next);
                        break;
                }
            }
            return buffer.ToString();
        }

        internal static IcsDate ParseDateTime(string value, Dictionary<string, string> parameters)
        {
            string raw = (value ?? "").Trim();
            string valueType;
            bool hasDateType = parameters != null &&
                parameters.TryGetValue("VALUE", out valueType) &&
                string.Equals(valueType, "DATE", StringComparison.OrdinalIgnoreCase);
            bool isDate = hasDateType || (raw.Length == 8 && raw.IndexOf('T') < 0);

            if (isDate)
            {
                if (!DatePattern.IsMatch(raw)) return null;
                int date;
                if (!int.TryParse(raw.Substring(0, 8), NumberStyles.None, CultureInfo.InvariantCulture, out date)) return null;
                int year = date / 10000;
                int month = (date / 100) % 100;
                int day = date % 100;
                DateTime parsed;
                if (!TryDate(year, month, day, 0, 0, 0, out parsed)) return null;
                return new IcsDate
                {
                    Value = DateTime.SpecifyKind(parsed, DateTimeKind.Utc),
                    IsDate = true
                };
            }

            if (!TimedPattern.IsMatch(raw)) return null;
            int datePart;
            int timePart;
            if (!int.TryParse(raw.Substring(0, 8), NumberStyles.None, CultureInfo.InvariantCulture, out datePart)) return null;
            if (!int.TryParse(raw.Substring(9, 6), NumberStyles.None, CultureInfo.InvariantCulture, out timePart)) return null;

            int y = datePart / 10000;
            int mo = (datePart / 100) % 100;
            int d = datePart % 100;
            int h = timePart / 10000;
            int mi = (timePart / 100) % 100;
            int s = timePart % 100;
            DateTime fields;
            if (!TryDate(y, mo, d, h, mi, s, out fields)) return null;

            bool utc = raw.EndsWith("Z", StringComparison.Ordinal);
            DateTime instant;
            if (utc)
            {
                instant = DateTime.SpecifyKind(fields, DateTimeKind.Utc);
            }
            else
            {
                string tzid = null;
                if (parameters != null) parameters.TryGetValue("TZID", out tzid);
                instant = WallTimeToUtc(fields, tzid);
            }
            return new IcsDate { Value = instant, IsDate = false };
        }

        internal static DurationResult ParseDuration(string value)
        {
            if (string.IsNullOrEmpty(value)) return null;
            Match match = DurationPattern.Match(value.Trim());
            if (!match.Success) return null;
            Func<int, int> part = delegate(int index)
            {
                Group group = match.Groups[index];
                int number;
                return group.Success && int.TryParse(group.Value, NumberStyles.None, CultureInfo.InvariantCulture, out number)
                    ? number
                    : 0;
            };
            int weeks = part(2);
            int days = part(3);
            int hours = part(4);
            int minutes = part(5);
            int seconds = part(6);
            TimeSpan duration = new TimeSpan(days + weeks * 7, hours, minutes, seconds);
            if (duration == TimeSpan.Zero && match.Value == "P") return null;
            if (match.Groups[1].Success && match.Groups[1].Value == "-") duration = duration.Negate();
            return new DurationResult { Duration = duration, Explicit = true };
        }

        internal sealed class DurationResult
        {
            public TimeSpan Duration;
            public bool Explicit;
        }

        private static bool TryDate(int year, int month, int day, int hour, int minute, int second, out DateTime value)
        {
            value = DateTime.MinValue;
            if (year < 1 || year > 9999 || month < 1 || month > 12 || day < 1 || day > 31 ||
                hour < 0 || hour > 23 || minute < 0 || minute > 59 || second < 0 || second > 59)
            {
                return false;
            }
            try
            {
                DateTime parsed = new DateTime(year, month, day, hour, minute, second, DateTimeKind.Unspecified);
                if (parsed.Year != year || parsed.Month != month || parsed.Day != day ||
                    parsed.Hour != hour || parsed.Minute != minute || parsed.Second != second)
                {
                    return false;
                }
                value = parsed;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static DateTime WallTimeToUtc(DateTime fields, string tzid)
        {
            TimeZoneInfo zone = ResolveZone(tzid);
            if (zone != null)
            {
                try
                {
                    return TimeZoneInfo.ConvertTimeToUtc(
                        DateTime.SpecifyKind(fields, DateTimeKind.Unspecified), zone);
                }
                catch
                {
                    // Fall through to the source calendar's fixed default.
                }
            }
            // Floating values follow the source calendar's Shanghai default,
            // never the host time zone.
            return DateTime.SpecifyKind(fields.AddHours(-8), DateTimeKind.Utc);
        }

        private static TimeZoneInfo ResolveZone(string tzid)
        {
            if (string.IsNullOrEmpty(tzid)) return ChinaZone;
            string mapped;
            if (IanaToWindows.TryGetValue(tzid.Trim(), out mapped))
            {
                try { return TimeZoneInfo.FindSystemTimeZoneById(mapped); }
                catch { }
            }
            try { return TimeZoneInfo.FindSystemTimeZoneById(tzid.Trim()); }
            catch { return null; }
        }

        private static readonly TimeZoneInfo ChinaZone = ResolveChinaZone();

        private static TimeZoneInfo ResolveChinaZone()
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById("China Standard Time"); }
            catch
            {
                try { return TimeZoneInfo.FindSystemTimeZoneById("Asia/Shanghai"); }
                catch { return null; }
            }
        }

        private static readonly Dictionary<string, string> IanaToWindows =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "Asia/Shanghai", "China Standard Time" },
                { "Asia/Chongqing", "China Standard Time" },
                { "Asia/Harbin", "China Standard Time" },
                { "Asia/Urumqi", "China Standard Time" },
                { "PRC", "China Standard Time" },
                { "Asia/Hong_Kong", "Hong Kong Standard Time" },
                { "Asia/Macau", "China Standard Time" },
                { "Asia/Taipei", "Taipei Standard Time" },
                { "Asia/Tokyo", "Tokyo Standard Time" },
                { "Asia/Seoul", "Korea Standard Time" },
                { "UTC", "UTC" },
                { "Etc/UTC", "UTC" },
                { "GMT", "GMT Standard Time" },
                { "Europe/London", "GMT Standard Time" },
                { "Europe/Paris", "Romance Standard Time" },
                { "Europe/Berlin", "W. Europe Standard Time" },
                { "America/New_York", "Eastern Standard Time" },
                { "America/Chicago", "Central Standard Time" },
                { "America/Denver", "Mountain Standard Time" },
                { "America/Los_Angeles", "Pacific Standard Time" }
            };

        private static LiveEvent Build(Dictionary<string, List<IcsProperty>> fields)
        {
            IcsProperty startProperty = First(fields, "DTSTART");
            if (startProperty == null) return null;
            IcsDate start = ParseDateTime(startProperty.Value, startProperty.Parameters);
            if (start == null) return null;

            IcsProperty endProperty = First(fields, "DTEND");
            IcsDate end = endProperty == null
                ? null
                : ParseDateTime(endProperty.Value, endProperty.Parameters);
            DateTime endValue;
            if (end != null)
            {
                endValue = end.Value;
            }
            else
            {
                IcsProperty durationProperty = First(fields, "DURATION");
                DurationResult duration = durationProperty == null
                    ? null
                    : ParseDuration(durationProperty.Value);
                if (duration != null)
                {
                    endValue = start.Value.Add(duration.Duration);
                }
                else
                {
                    endValue = start.Value.Add(start.IsDate ? TimeSpan.FromDays(1) : TimeSpan.FromHours(1));
                }
            }
            if (endValue <= start.Value)
            {
                endValue = start.Value.Add(start.IsDate ? TimeSpan.FromDays(1) : TimeSpan.FromHours(1));
            }

            string uid = Text(fields, "UID");
            IcsProperty recurrenceProperty = First(fields, "RECURRENCE-ID");
            string recurrenceId = "";
            if (recurrenceProperty != null)
            {
                IcsDate recurrence = ParseDateTime(recurrenceProperty.Value, recurrenceProperty.Parameters);
                if (recurrence == null) throw new FormatException("RECURRENCE-ID 无效");
                recurrenceId = RecurrenceKey(recurrence);
            }

            string summary = Text(fields, "SUMMARY");
            string status = Text(fields, "STATUS").ToUpperInvariant();
            int sequence;
            if (!int.TryParse(Text(fields, "SEQUENCE"), NumberStyles.Integer, CultureInfo.InvariantCulture, out sequence))
            {
                sequence = 0;
            }

            LiveEvent item = new LiveEvent();
            item.Uid = uid.Length == 0
                ? startProperty.Value + "|" + summary
                : uid;
            item.RecurrenceId = recurrenceId;
            item.Sequence = sequence;
            item.Title = summary;
            item.Description = Text(fields, "DESCRIPTION");
            item.Location = Text(fields, "LOCATION");
            item.Url = Text(fields, "URL");
            item.Categories = List(fields, "CATEGORIES");
            item.StartUtc = start.Value;
            item.EndUtc = endValue;
            item.AllDay = start.IsDate;
            item.Cancelled = status == "CANCELLED";
            item.Tentative = status == "TENTATIVE";
            item.HasRecurrence = fields.ContainsKey("RRULE") ||
                fields.ContainsKey("RDATE") ||
                fields.ContainsKey("EXDATE");
            return item;
        }

        private static string RecurrenceKey(IcsDate date)
        {
            DateTime value = date.Value;
            string day = value.Year.ToString("D4", CultureInfo.InvariantCulture) +
                value.Month.ToString("D2", CultureInfo.InvariantCulture) +
                value.Day.ToString("D2", CultureInfo.InvariantCulture);
            if (date.IsDate) return day;
            return day + "T" +
                value.Hour.ToString("D2", CultureInfo.InvariantCulture) +
                value.Minute.ToString("D2", CultureInfo.InvariantCulture) +
                value.Second.ToString("D2", CultureInfo.InvariantCulture) + "Z";
        }

        private static IcsProperty First(Dictionary<string, List<IcsProperty>> fields, string name)
        {
            List<IcsProperty> bucket;
            if (fields.TryGetValue(name, out bucket) && bucket.Count > 0) return bucket[0];
            return null;
        }

        private static string Text(Dictionary<string, List<IcsProperty>> fields, string name)
        {
            IcsProperty property = First(fields, name);
            return property == null ? "" : DecodeText(property.Value).Trim();
        }

        private static List<string> List(Dictionary<string, List<IcsProperty>> fields, string name)
        {
            string raw = Text(fields, name);
            List<string> result = new List<string>();
            if (raw.Length == 0) return result;
            string[] parts = raw.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                if (part.Length > 0) result.Add(part);
            }
            return result;
        }
    }
}
