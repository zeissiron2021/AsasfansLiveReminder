using System;
using System.Collections.Generic;
using System.Globalization;

namespace AsasfansLiveReminder
{
    internal enum EventKind
    {
        Live,
        Other
    }

    /// <summary>
    /// One occurrence read from the ICS feed. Times are always UTC instants;
    /// display and scheduling convert explicitly instead of trusting the host
    /// time zone, because the source calendar is published in Shanghai time.
    /// </summary>
    internal sealed class LiveEvent
    {
        public string Uid = "";
        public string RecurrenceId = "";
        public int Sequence;
        public string Title = "";
        public string Description = "";
        public string Location = "";
        public string Url = "";
        public List<string> Categories = new List<string>();
        public DateTime StartUtc;
        public DateTime EndUtc;
        public bool AllDay;
        public bool Cancelled;
        public bool Tentative;
        public bool HasRecurrence;
        public EventKind Kind = EventKind.Other;
        public List<string> Members = new List<string>();
        public string RoomUrl;

        public string Identity
        {
            get { return Uid + "\u001f" + RecurrenceId; }
        }

        public string ReminderKey
        {
            get
            {
                return Uid + "\u001f" + RecurrenceId + "\u001f" +
                    StartUtc.Ticks.ToString(CultureInfo.InvariantCulture);
            }
        }
    }

    internal sealed class FeedSnapshot
    {
        public List<LiveEvent> Events = new List<LiveEvent>();
        public DateTime FetchedAtUtc = DateTime.MinValue;
        public bool FromCache;
        public bool Stale;
        public string Error;
        public string SourceUrl = "";

        public int LiveCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < Events.Count; i++)
                {
                    if (Events[i].Kind == EventKind.Live && !Events[i].Cancelled)
                    {
                        count++;
                    }
                }
                return count;
            }
        }
    }

    internal sealed class Reminder
    {
        public LiveEvent Event;
        public DateTime FireAtUtc;
        public string Key;
        public string Body;
        public string TargetUrl;
        public bool TargetIsRoom;

        public string TitleAt(DateTime nowUtc, bool? live = null)
        {
            string label = Event.Members.Count == 0
                ? "直播"
                : string.Join("、", Event.Members.ToArray());
            string title = label + " · " + TimeUtil.HHmm(Event.StartUtc) + " 开播";
            if (nowUtc >= Event.StartUtc)
            {
                if (live == false)
                {
                    title += "（原定时间已到，尚未检测到直播）";
                }
                else
                {
                    title += "（正在直播）";
                }
            }
            else
            {
                double minutes = Math.Ceiling((Event.StartUtc - nowUtc).TotalMinutes);
                if (minutes >= 2)
                {
                    title += "（还有 " + ((int)minutes).ToString(CultureInfo.InvariantCulture) + " 分钟）";
                }
            }
            return title;
        }
    }

    internal static class TimeUtil
    {
        private static readonly TimeZoneInfo ShanghaiZone = ResolveShanghai();

        private static TimeZoneInfo ResolveShanghai()
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById("China Standard Time");
            }
            catch
            {
                try
                {
                    return TimeZoneInfo.FindSystemTimeZoneById("Asia/Shanghai");
                }
                catch
                {
                    return TimeZoneInfo.CreateCustomTimeZone(
                        "Asasfans Shanghai", TimeSpan.FromHours(8), "Asia/Shanghai", "Asia/Shanghai");
                }
            }
        }

        public static DateTime ShanghaiTime(DateTime utc)
        {
            DateTime value = utc.Kind == DateTimeKind.Utc ? utc : utc.ToUniversalTime();
            return TimeZoneInfo.ConvertTimeFromUtc(value, ShanghaiZone);
        }

        public static DateTime ShanghaiDate(DateTime utc)
        {
            DateTime value = ShanghaiTime(utc);
            return new DateTime(value.Year, value.Month, value.Day);
        }

        public static string HHmm(DateTime utc)
        {
            DateTime value = ShanghaiTime(utc);
            return value.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        /// <summary>Interprets a wall-clock value in the schedule timezone.</summary>
        public static DateTime WallTimeToUtc(DateTime wallTime)
        {
            try
            {
                return TimeZoneInfo.ConvertTimeToUtc(
                    DateTime.SpecifyKind(wallTime, DateTimeKind.Unspecified), ShanghaiZone);
            }
            catch
            {
                return DateTime.SpecifyKind(wallTime.AddHours(-8), DateTimeKind.Utc);
            }
        }

        public static string DayLabel(DateTime date)
        {
            return date.ToString("M 月 d 日", CultureInfo.InvariantCulture);
        }

        public static string WeekdayLabel(DateTime date)
        {
            string[] names = { "周日", "周一", "周二", "周三", "周四", "周五", "周六" };
            return names[(int)date.DayOfWeek];
        }

        public static string Remaining(TimeSpan span)
        {
            if (span.TotalSeconds <= 0) return "已经开播";
            if (span.TotalMinutes < 1) return "不到 1 分钟";
            int minutes = (int)Math.Ceiling(span.TotalMinutes);
            if (minutes < 60) return minutes.ToString(CultureInfo.InvariantCulture) + " 分钟";
            int hours = minutes / 60;
            int rest = minutes % 60;
            if (rest == 0) return hours.ToString(CultureInfo.InvariantCulture) + " 小时";
            return hours.ToString(CultureInfo.InvariantCulture) + " 小时 " +
                rest.ToString(CultureInfo.InvariantCulture) + " 分钟";
        }
    }
}
