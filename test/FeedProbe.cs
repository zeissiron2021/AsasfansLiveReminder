using System;
using System.IO;

namespace AsasfansLiveReminder
{
    internal static class FeedProbe
    {
        private static int Main(string[] args)
        {
            string dir = Path.Combine(Path.GetTempPath(), "AsasfansFeedProbe-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            AppLog.Init(dir);
            int failures = 0;

            CalendarFeed feed = new CalendarFeed(dir, "http://127.0.0.1:8765/calendar.ics");
            FeedSnapshot first = feed.Refresh(true);
            Console.WriteLine("first: events=" + first.Events.Count + " error=" + (first.Error ?? "-") +
                " fromCache=" + first.FromCache + " stale=" + first.Stale + " live=" + first.LiveCount);
            if (first.Events.Count != 10 || first.Error != null || first.FromCache) failures++;

            FeedSnapshot second = feed.Refresh(false);
            Console.WriteLine("second: events=" + second.Events.Count + " error=" + (second.Error ?? "-") +
                " fromCache=" + second.FromCache + " stale=" + second.Stale);
            if (second.Events.Count != 10 || second.Error != null || !second.FromCache || second.Stale) failures++;

            string cached = Path.Combine(dir, "calendar.ics");
            Console.WriteLine("cache exists=" + File.Exists(cached) + " size=" + (File.Exists(cached) ? new FileInfo(cached).Length : 0));

            CalendarFeed broken = new CalendarFeed(dir, "http://127.0.0.1:8799/calendar.ics");
            FeedSnapshot fallback = broken.Refresh(true);
            Console.WriteLine("fallback: events=" + fallback.Events.Count + " error=" + (fallback.Error ?? "-") +
                " fromCache=" + fallback.FromCache + " stale=" + fallback.Stale);
            if (fallback.Events.Count != 10 || string.IsNullOrEmpty(fallback.Error) || !fallback.Stale) failures++;

            Console.WriteLine(failures == 0 ? "FEED PROBE PASS" : "FEED PROBE FAIL " + failures);
            try { Directory.Delete(dir, true); } catch { }
            return failures == 0 ? 0 : 1;
        }
    }
}
