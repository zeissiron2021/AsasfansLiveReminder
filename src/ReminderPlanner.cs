using System;
using System.Collections.Generic;
using System.Globalization;

namespace AsasfansLiveReminder
{
    /// <summary>
    /// Turns the parsed calendar into the small set of notifications the tray
    /// app needs, and decides what is due at a given instant.
    /// </summary>
    internal static class ReminderPlanner
    {
        /// <summary>How late a reminder may still be shown after its start.</summary>
        public const int LateGraceMinutes = 15;

        public static List<Reminder> Build(
            IList<LiveEvent> events,
            int leadMinutes,
            IList<string> members,
            DateTime nowUtc)
        {
            List<Reminder> result = new List<Reminder>();
            if (events == null) return result;

            DateTime earliest = nowUtc.AddHours(-12);
            DateTime latest = nowUtc.AddDays(4);
            for (int i = 0; i < events.Count; i++)
            {
                LiveEvent item = events[i];
                if (item == null) continue;
                if (item.Cancelled || item.AllDay) continue;
                if (item.Kind != EventKind.Live) continue;
                if (item.EndUtc <= nowUtc) continue;
                if (item.StartUtc < earliest || item.StartUtc > latest) continue;
                if (!MemberMatches(item, members)) continue;

                string target = item.RoomUrl;
                bool isRoom = target != null;
                if (target == null && EventClassifier.IsHttpUrl(item.Url))
                {
                    target = item.Url;
                    isRoom = false;
                }
                if (target == null)
                {
                    target = EventClassifier.ResolveDetailUrl(item);
                    isRoom = false;
                }

                string body = item.Title;
                if (isRoom)
                {
                    body += "\n点击进入直播间";
                }
                else if (target != null)
                {
                    body += "\n点击查看详情";
                }
                else
                {
                    body += "\n线下活动 · 暂无直播间";
                }

                Reminder reminder = new Reminder();
                reminder.Event = item;
                reminder.FireAtUtc = item.StartUtc.AddMinutes(-leadMinutes);
                reminder.Key = item.ReminderKey;
                reminder.Body = body;
                reminder.TargetUrl = target;
                reminder.TargetIsRoom = isRoom;
                result.Add(reminder);
            }

            result.Sort(delegate(Reminder a, Reminder b)
            {
                int time = a.Event.StartUtc.CompareTo(b.Event.StartUtc);
                return time != 0 ? time : string.CompareOrdinal(a.Key, b.Key);
            });
            return result;
        }

        public static List<Reminder> Due(
            IList<Reminder> plan,
            FiredStore fired,
            DateTime nowUtc)
        {
            List<Reminder> result = new List<Reminder>();
            if (plan == null) return result;
            for (int i = 0; i < plan.Count; i++)
            {
                Reminder reminder = plan[i];
                if (reminder == null) continue;
                if (fired != null && fired.Contains(reminder.Key)) continue;
                if (nowUtc < reminder.FireAtUtc) continue;
                if (nowUtc > reminder.Event.StartUtc.AddMinutes(LateGraceMinutes)) continue;
                if (nowUtc >= reminder.Event.EndUtc) continue;
                result.Add(reminder);
            }
            return result;
        }

        public static Reminder Next(
            IList<Reminder> plan,
            FiredStore fired,
            DateTime nowUtc)
        {
            Reminder best = null;
            if (plan == null) return null;
            for (int i = 0; i < plan.Count; i++)
            {
                Reminder reminder = plan[i];
                if (reminder == null) continue;
                if (fired != null && fired.Contains(reminder.Key)) continue;
                if (reminder.FireAtUtc <= nowUtc) continue;
                if (best == null || reminder.FireAtUtc < best.FireAtUtc)
                {
                    best = reminder;
                }
            }
            return best;
        }

        public static int CountOnDay(IList<LiveEvent> events, DateTime shanghaiDay)
        {
            int count = 0;
            if (events == null) return 0;
            for (int i = 0; i < events.Count; i++)
            {
                LiveEvent item = events[i];
                if (item == null || item.Cancelled || item.Kind != EventKind.Live) continue;
                DateTime day = TimeUtil.ShanghaiDate(item.StartUtc);
                if (day.Year == shanghaiDay.Year &&
                    day.Month == shanghaiDay.Month &&
                    day.Day == shanghaiDay.Day)
                {
                    count++;
                }
            }
            return count;
        }

        private static bool MemberMatches(LiveEvent item, IList<string> selected)
        {
            if (selected == null || selected.Count == 0) return true;
            if (item.Members == null || item.Members.Count == 0) return true;
            for (int i = 0; i < item.Members.Count; i++)
            {
                for (int j = 0; j < selected.Count; j++)
                {
                    if (string.Equals(item.Members[i], selected[j], StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        public static string DescribeNext(Reminder reminder, DateTime nowUtc)
        {
            if (reminder == null) return "未来两天暂无待提醒的直播";
            string members = reminder.Event.Members.Count == 0
                ? "直播"
                : string.Join("、", reminder.Event.Members.ToArray());
            TimeSpan remaining = reminder.FireAtUtc - nowUtc;
            string when = remaining.TotalSeconds <= 0
                ? "即将提醒"
                : "还有 " + TimeUtil.Remaining(remaining);
            return "下次提醒：" + TimeUtil.HHmm(reminder.Event.StartUtc) + " " + members + " · " + when;
        }

        public static string Status(LiveEvent item, DateTime nowUtc)
        {
            if (item == null) return "";
            if (item.Cancelled) return "已取消";
            if (item.AllDay) return "全天";
            if (item.Kind != EventKind.Live) return "其他";
            if (nowUtc >= item.EndUtc) return "已结束";
            if (nowUtc >= item.StartUtc) return "直播中";
            TimeSpan remaining = item.StartUtc - nowUtc;
            if (remaining.TotalMinutes < 60)
            {
                int minutes = (int)Math.Ceiling(remaining.TotalMinutes);
                return minutes.ToString(CultureInfo.InvariantCulture) + " 分钟后";
            }
            int hours = (int)Math.Floor(remaining.TotalHours);
            int rest = (int)Math.Ceiling(remaining.TotalMinutes - hours * 60);
            if (rest == 60)
            {
                hours++;
                rest = 0;
            }
            if (rest == 0)
            {
                return hours.ToString(CultureInfo.InvariantCulture) + " 小时后";
            }
            return hours.ToString(CultureInfo.InvariantCulture) + " 小时 " +
                rest.ToString(CultureInfo.InvariantCulture) + " 分后";
        }
    }
}
