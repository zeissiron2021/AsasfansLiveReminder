using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace AsasfansLiveReminder.Tests
{
    internal static class CoreTests
    {
        private static int _passed;
        private static int _failed;
        private static string _tempDir;

        private static int Main(string[] args)
        {
            try { Console.OutputEncoding = Encoding.UTF8; }
            catch { }
            _tempDir = Path.Combine(Path.GetTempPath(), "AsasfansLiveReminderTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            AppLog.Init(_tempDir);
            try
            {
                string fixture = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "calendar.ics");
                if (!File.Exists(fixture))
                {
                    fixture = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                        "..", "test", "fixtures", "calendar.ics");
                }
                string ics = File.ReadAllText(fixture, Encoding.UTF8);

                TestParser(ics);
                TestClassifier(ics);
                TestPlanner(ics);
                TestTime();
                TestConfig();
                TestFiredStore();
                TestEdgeCases();
                TestLiveApi();
                TestLiveTitle();
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine("[FAIL] 未捕获异常: " + ex);
            }
            finally
            {
                try { Directory.Delete(_tempDir, true); } catch { }
            }
            Console.WriteLine();
            Console.WriteLine("通过 " + _passed + " 项，失败 " + _failed + " 项");
            return _failed == 0 ? 0 : 1;
        }

        private static void TestParser(string ics)
        {
            List<LiveEvent> events = IcsParser.Parse(ics);
            for (int i = 0; i < events.Count; i++) EventClassifier.Classify(events[i]);
            Check(events.Count == 10, "解析出 10 个日程（实际 " + events.Count + "）");
            LiveEvent first = Find(events, "20261022-1200-bella@asoul.love");
            Check(first != null, "找到第一个日程");
            if (first == null) return;
            Check(first.StartUtc == new DateTime(2026, 10, 22, 4, 0, 0, DateTimeKind.Utc),
                "DTSTART 按 UTC 解析");
            Check(first.EndUtc == first.StartUtc.AddHours(1), "DURATION 推导出结束时间");
            Check(first.Title == "【突击】贝拉突击: 【突击】品一下《栀子与荆棘》",
                "折行后的标题正确：" + first.Title);
            Check(first.Description.Contains("直播间：https://live.bilibili.com/22632424"),
                "描述中的直播链接被还原");
            Check(!first.AllDay, "不是全天日程");
            Check(!first.Cancelled, "STATUS=CONFIRMED");

            LiveEvent game = Find(events, "20261022-1700-gladys@asoul.love");
            Check(game != null && game.Members.Contains("心宜") && game.Members.Contains("思诺"),
                "心宜&思诺都识别为成员");

            LiveEvent offline = Find(events, "20261024-0000-@asoul.love");
            Check(offline != null, "找到线下演唱会");
            if (offline != null)
            {
                Check(offline.Title == "【】A-SOUL线下演唱会: 此间共鸣", "线下演唱会标题");
                Check(offline.Url == "", "线下演唱会没有 URL");
                Check(offline.RoomUrl == null, "线下演唱会没有直播间");
            }
        }

        private static void TestClassifier(string ics)
        {
            List<LiveEvent> events = IcsParser.Parse(ics);
            for (int i = 0; i < events.Count; i++)
            {
                EventClassifier.Classify(events[i]);
            }
            LiveEvent first = Find(events, "20261022-1200-bella@asoul.love");
            Check(first.Kind == EventKind.Live, "包含“直播/突击”的日程是直播");
            Check(first.RoomUrl == "https://live.bilibili.com/22632424", "从 URL 提取直播间");
            Check(first.Members.Count == 1 && first.Members[0] == "贝拉", "提取成员 贝拉");

            LiveEvent game = Find(events, "20261022-1700-gladys@asoul.love");
            Check(game.Kind == EventKind.Live, "【2D】日程是直播");
            Check(game.RoomUrl == "https://live.bilibili.com/30858592", "提取联合直播间");
            Check(game.Members.Contains("心宜") && game.Members.Contains("思诺"), "成员顺序和内容");

            LiveEvent offline = Find(events, "20261024-0000-@asoul.love");
            Check(offline.Kind == EventKind.Live, "线下演唱会被归类为直播（与 Asasfans 一致）");
            Check(offline.Members.Contains("A-SOUL"), "识别 A-SOUL 成员");

            LiveEvent submission = MakeEvent("投稿：新翻唱发布");
            EventClassifier.Classify(submission);
            Check(submission.Kind == EventKind.Other, "投稿/翻唱发布归为其他");

            LiveEvent birthday = MakeEvent("嘉然生日回");
            birthday.Title = "生日";
            EventClassifier.Classify(birthday);
            Check(birthday.Kind == EventKind.Other, "生日归为其他（非直播关键词优先于默认）");

            LiveEvent allDay = MakeEvent("直播");
            allDay.AllDay = true;
            EventClassifier.Classify(allDay);
            Check(allDay.Kind == EventKind.Other, "全天日程不当作开播");

            LiveEvent cancelled = MakeEvent("直播");
            cancelled.Cancelled = true;
            EventClassifier.Classify(cancelled);
            Check(cancelled.Kind == EventKind.Other, "已取消日程不提醒");

            LiveEvent plain = MakeEvent("随便聊聊");
            EventClassifier.Classify(plain);
            Check(plain.Kind == EventKind.Live, "没有关键词的定时日程默认是直播");
        }

        private static void TestPlanner(string ics)
        {
            List<LiveEvent> events = IcsParser.Parse(ics);
            for (int i = 0; i < events.Count; i++) EventClassifier.Classify(events[i]);

            DateTime now = new DateTime(2026, 10, 22, 3, 0, 0, DateTimeKind.Utc);
            List<string> all = new List<string>(EventClassifier.AllMembers);
            List<Reminder> plan = ReminderPlanner.Build(events, 0, all, now);
            Check(plan.Count >= 8, "计划包含未来几天的直播（" + plan.Count + "）");
            Reminder first = FindReminder(plan, "20261022-1200-bella@asoul.love");
            Check(first != null && first.FireAtUtc == new DateTime(2026, 10, 22, 4, 0, 0, DateTimeKind.Utc),
                "准点提醒时间正确");
            Check(first != null && first.TargetIsRoom, "提醒目标是直播间");
            Check(first != null && first.Body.Contains("点击进入直播间"), "提醒正文有进入直播间提示");

            FiredStore fired = new FiredStore(_tempDir);
            List<Reminder> due = ReminderPlanner.Due(plan, fired, new DateTime(2026, 10, 22, 4, 5, 0, DateTimeKind.Utc));
            Reminder dueFirst = FindReminder(due, "20261022-1200-bella@asoul.love");
            Check(dueFirst != null, "开播 5 分钟后仍会补发");
            Check(dueFirst != null && dueFirst.TitleAt(new DateTime(2026, 10, 22, 4, 5, 0, DateTimeKind.Utc)).Contains("正在直播"),
                "补发标题说明正在直播");
            List<Reminder> tooLate = ReminderPlanner.Due(plan, fired,
                new DateTime(2026, 10, 22, 4, 30, 0, DateTimeKind.Utc));
            Check(FindReminder(tooLate, "20261022-1200-bella@asoul.love") == null, "超过 15 分钟不再补发");

            List<Reminder> early = ReminderPlanner.Due(plan, fired,
                new DateTime(2026, 10, 22, 3, 0, 0, DateTimeKind.Utc));
            Check(early.Count == 0, "未到时间不提醒");

            List<Reminder> withLead = ReminderPlanner.Build(events, 5, all, now);
            Reminder leadFirst = FindReminder(withLead, "20261022-1200-bella@asoul.love");
            Check(leadFirst != null && leadFirst.FireAtUtc == new DateTime(2026, 10, 22, 3, 55, 0, DateTimeKind.Utc),
                "提前 5 分钟的计算正确");

            List<Reminder> onlyEileen = ReminderPlanner.Build(events, 0, new List<string> { "乃琳" }, now);
            bool allEileen = onlyEileen.Count > 0;
            for (int i = 0; i < onlyEileen.Count; i++)
            {
                if (!onlyEileen[i].Event.Members.Contains("乃琳")) allEileen = false;
            }
            Check(allEileen, "成员筛选只保留乃琳的日程");

            Reminder next = ReminderPlanner.Next(withLead, fired,
                new DateTime(2026, 10, 22, 3, 0, 0, DateTimeKind.Utc));
            Check(next != null && next.Event.Uid == "20261022-1200-bella@asoul.love", "下一场提醒计算正确");

            fired.Add(first.Key, now);
            Check(FindReminder(ReminderPlanner.Due(plan, fired,
                new DateTime(2026, 10, 22, 4, 5, 0, DateTimeKind.Utc)), first.Key) == null,
                "已提醒的场次不会重复");

            DateTime day = new DateTime(2026, 10, 22);
            Check(ReminderPlanner.CountOnDay(events, day) == 4, "10 月 22 日有 4 场直播");
        }

        private static void TestTime()
        {
            DateTime utc = new DateTime(2026, 10, 22, 4, 0, 0, DateTimeKind.Utc);
            Check(TimeUtil.HHmm(utc) == "12:00", "UTC 转上海时间 12:00");
            Check(TimeUtil.ShanghaiDate(utc).Day == 22, "上海日期正确");
            Check(TimeUtil.Remaining(TimeSpan.FromMinutes(75)) == "1 小时 15 分钟", "剩余时间格式");
        }

        private static void TestConfig()
        {
            string dir = Path.Combine(_tempDir, "config");
            Directory.CreateDirectory(dir);
            AppConfig config = AppConfig.Load(dir);
            Check(config.LeadMinutes == 0 && config.AutoStart && config.Members.Count == 6,
                "配置默认值");
            Check(config.FallbackPopup, "配置默认开启勿扰兜底");
            Check(config.MonitorLive, "配置默认开启实际开播监听");
            Check(config.NotificationSeconds == 20, "配置默认置顶提醒 20 秒");
            Check(config.LivePollSeconds == 60, "配置默认开播检查 1 分钟");
            Check(config.CustomRooms.Count == 0, "配置默认没有自定义直播间");
            Check(config.Theme == "light", "配置默认浅色主题");
            Check(config.FontScale == 100, "配置默认字体大小 100%");

            config.LeadMinutes = 15;
            config.AutoStart = false;
            config.ShowOther = true;
            config.FallbackPopup = false;
            config.MonitorLive = false;
            config.NotificationSeconds = 45;
            config.LivePollSeconds = 30;
            config.CustomRooms = new List<string> { "123456789" };
            config.Theme = "dark";
            config.FontScale = 120;
            config.RefreshMinutes = 30;
            config.FirstRun = false;
            config.Members = new List<string> { "贝拉", "乃琳" };
            config.Save();

            AppConfig loaded = AppConfig.Load(dir);
            Check(loaded.LeadMinutes == 15, "保存/读取提前分钟");
            Check(!loaded.AutoStart, "保存/读取开机自启");
            Check(loaded.ShowOther, "保存/读取显示其他活动");
            Check(!loaded.FallbackPopup, "保存/读取勿扰兜底");
            Check(!loaded.MonitorLive, "保存/读取实际开播监听");
            Check(loaded.NotificationSeconds == 45, "保存/读取置顶提醒秒数");
            Check(loaded.LivePollSeconds == 30, "保存/读取开播检查间隔");
            Check(AppConfig.ClampNotificationSeconds(1) == 5 &&
                AppConfig.ClampNotificationSeconds(9999) == 300,
                "置顶提醒秒数范围 5-300");
            Check(loaded.CustomRooms.Count == 1 && loaded.CustomRooms[0] == "123456789",
                "保存/读取自定义直播间");
            Check(loaded.Theme == "dark", "保存/读取外观主题");
            Check(loaded.FontScale == 120, "保存/读取字体大小");
            Check(AppConfig.ClampFontScale(10) == 90 && AppConfig.ClampFontScale(999) == 150,
                "字体大小范围 90-150");
            Check(Theme.Parse("DARK") == Theme.Mode.Dark &&
                Theme.Parse("system") == Theme.Mode.System &&
                Theme.Parse("bogus") == Theme.Mode.Light,
                "主题关键字解析");
            Check(Theme.ToKey(Theme.Mode.System) == "system", "主题模式转关键字");

            string customName;
            long customRoom;
            Check(LiveMonitor.TryParseCustomRoom("123456789", out customName, out customRoom) &&
                customRoom == 123456789, "自定义直播间号码解析");
            Check(LiveMonitor.TryParseCustomRoom(
                "我的直播间=https://live.bilibili.com/123456789",
                out customName, out customRoom) &&
                customName == "我的直播间" && customRoom == 123456789,
                "自定义直播间 URL/名称解析");
            Check(!LiveMonitor.TryParseCustomRoom("not-a-room", out customName, out customRoom),
                "拒绝无效自定义直播间");
            Check(loaded.RefreshMinutes == 30, "保存/读取刷新间隔");
            Check(loaded.Members.Count == 2 && loaded.Members.Contains("贝拉") && loaded.Members.Contains("乃琳"),
                "保存/读取成员");
            Check(!loaded.FirstRun, "保存/读取首次运行标记");
            Check(loaded.FeedUrl == CalendarFeed.DefaultUrl, "默认日程地址");
        }

        private static void TestFiredStore()
        {
            string dir = Path.Combine(_tempDir, "fired");
            Directory.CreateDirectory(dir);
            FiredStore store = new FiredStore(dir);
            string key = "uid\u001f\u001f638000000000000000";
            store.Add(key, DateTime.UtcNow);
            store.Save();
            FiredStore reloaded = new FiredStore(dir);
            Check(reloaded.Contains(key), "已提醒状态持久化");
            Check(!reloaded.Contains("missing"), "不存在的状态返回 false");

            reloaded.Add("old\u001f\u001f1", DateTime.UtcNow.AddDays(-20));
            reloaded.Save();
            FiredStore reloaded2 = new FiredStore(dir);
            Check(!reloaded2.Contains("old\u001f\u001f1"), "超过 14 天的状态被清理");
        }

        private static void TestEdgeCases()
        {
            string ics =
                "BEGIN:VCALENDAR\r\n" +
                "VERSION:2.0\r\n" +
                "BEGIN:VEVENT\r\n" +
                "UID:tz-1\r\n" +
                "DTSTART;TZID=Asia/Shanghai:20261022T120000\r\n" +
                "DURATION:PT30M\r\n" +
                "SUMMARY:测试\\n直播\r\n" +
                "END:VEVENT\r\n" +
                "BEGIN:VEVENT\r\n" +
                "UID:all-1\r\n" +
                "DTSTART;VALUE=DATE:20261022\r\n" +
                "SUMMARY:全天活动\r\n" +
                "END:VEVENT\r\n" +
                "BEGIN:VEVENT\r\n" +
                "UID:cancel-1\r\n" +
                "DTSTART:20261022T120000Z\r\n" +
                "DTEND:20261022T130000Z\r\n" +
                "SUMMARY:取消的直播\r\n" +
                "STATUS:CANCELLED\r\n" +
                "END:VEVENT\r\n" +
                "END:VCALENDAR\r\n";
            List<LiveEvent> events = IcsParser.Parse(ics);
            Check(events.Count == 3, "边界样例解析数量");
            LiveEvent tz = Find(events, "tz-1");
            Check(tz != null && tz.StartUtc == new DateTime(2026, 10, 22, 4, 0, 0, DateTimeKind.Utc),
                "TZID 上海时间转 UTC");
            Check(tz != null && tz.EndUtc == new DateTime(2026, 10, 22, 4, 30, 0, DateTimeKind.Utc),
                "DURATION 30 分钟");
            Check(tz != null && tz.Title == "测试\n直播", "转义换行还原");
            LiveEvent all = Find(events, "all-1");
            Check(all != null && all.AllDay, "VALUE=DATE 是全天");
            Check(all != null && all.EndUtc == all.StartUtc.AddDays(1), "全天日程默认一天");
            LiveEvent cancelled = Find(events, "cancel-1");
            Check(cancelled != null && cancelled.Cancelled, "CANCELLED 状态");
            Check(cancelled != null && cancelled.EndUtc == cancelled.StartUtc.AddHours(1), "DTEND 独占结束时间");

            bool threw = false;
            try { IcsParser.Parse("not a calendar"); }
            catch (FormatException) { threw = true; }
            Check(threw, "无效日历抛出 FormatException");

            string folded =
                "BEGIN:VCALENDAR\n" +
                "BEGIN:VEVENT\n" +
                "UID:fold-1\n" +
                "DTSTART:20261022T040000Z\n" +
                "SUMMARY:前半\n" +
                " 后半\n" +
                "END:VEVENT\n" +
                "END:VCALENDAR\n";
            LiveEvent fold = Find(IcsParser.Parse(folded), "fold-1");
            Check(fold != null && fold.Title == "前半后半", "折行拼接");
        }

        private static void TestLiveApi()
        {
            string liveJson =
                "{\"code\":0,\"message\":\"0\",\"data\":{\"room_id\":22625027," +
                "\"live_status\":1,\"live_time\":\"2026-10-23 17:32:04\"," +
                "\"title\":\"测试直播\",\"online\":123456}}";
            LiveInfo live = LiveApi.Parse(liveJson, 0);
            Check(live.RoomId == 22625027, "解析直播间号");
            Check(live.IsLive, "live_status=1 是正式直播");
            Check(live.LiveStartUtc == new DateTime(2026, 10, 23, 9, 32, 4, DateTimeKind.Utc),
                "直播间开播时间按上海时区转 UTC");
            Check(live.Title == "测试直播", "解析直播间标题");
            Check(live.Online == 123456, "解析在线人数");

            string replayJson =
                "{\"code\":0,\"data\":{\"room_id\":22632424,\"live_status\":2," +
                "\"live_time\":\"0000-00-00 00:00:00\",\"title\":\"轮播\",\"online\":0}}";
            LiveInfo replay = LiveApi.Parse(replayJson, 0);
            Check(!replay.IsLive && replay.LiveStatus == 2, "live_status=2 是轮播/录播");
            Check(replay.LiveStartUtc == DateTime.MinValue, "无开播时间");

            string offJson =
                "{\"code\":0,\"data\":{\"room_id\":22632424,\"live_status\":0," +
                "\"live_time\":\"0000-00-00 00:00:00\",\"title\":\"\",\"online\":0}}";
            Check(!LiveApi.Parse(offJson, 0).IsLive, "live_status=0 是未开播");

            bool threw = false;
            try
            {
                LiveApi.Parse("{\"code\":-412,\"message\":\"请求被拦截\",\"data\":null}", 0);
            }
            catch (FormatException)
            {
                threw = true;
            }
            Check(threw, "B 站接口错误码抛出 FormatException");

            Check(LiveMonitor.RoomIdFromUrl("https://live.bilibili.com/22632424") == 22632424,
                "从直播间 URL 提取房间号");
            Check(LiveMonitor.RoomIdFromUrl("https://live.bilibili.com/h5/30858592") == 30858592,
                "提取 h5 直播间房间号");
            Check(LiveMonitor.RoomIdFromUrl("https://space.bilibili.com/123") == null,
                "非直播间 URL 不提取");
            Check(LiveMonitor.StatusText(1) == "直播中", "直播间状态：直播中");
            Check(LiveMonitor.StatusText(2) == "轮播中", "直播间状态：轮播中");
            Check(LiveMonitor.StatusText(0) == "监听中", "直播间状态：监听中");
            Check(LiveMonitor.StatusText(9) == "状态 9", "未知直播间状态");
        }

        private static void TestLiveTitle()
        {
            LiveEvent item = new LiveEvent();
            item.Uid = "live-title";
            item.Title = "测试直播";
            item.Members = new List<string> { "乃琳" };
            item.StartUtc = new DateTime(2026, 10, 23, 11, 0, 0, DateTimeKind.Utc);
            item.EndUtc = item.StartUtc.AddHours(1);
            Reminder reminder = new Reminder();
            reminder.Event = item;
            reminder.Key = item.ReminderKey;
            reminder.Body = "body";
            Check(reminder.TitleAt(new DateTime(2026, 10, 23, 11, 5, 0, DateTimeKind.Utc), true)
                .Contains("正在直播"), "已知直播时标题说正在直播");
            Check(reminder.TitleAt(new DateTime(2026, 10, 23, 11, 5, 0, DateTimeKind.Utc), false)
                .Contains("尚未检测到直播"), "未检测到直播时标题不误报");
            Check(reminder.TitleAt(new DateTime(2026, 10, 23, 10, 55, 0, DateTimeKind.Utc), false)
                .Contains("还有 5 分钟"), "开播前仍是倒计时");
        }

        private static LiveEvent MakeEvent(string title)
        {
            LiveEvent item = new LiveEvent();
            item.Uid = Guid.NewGuid().ToString("N");
            item.Title = title;
            item.StartUtc = new DateTime(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc);
            item.EndUtc = item.StartUtc.AddHours(1);
            return item;
        }

        private static LiveEvent Find(List<LiveEvent> events, string uid)
        {
            for (int i = 0; i < events.Count; i++)
            {
                if (events[i].Uid == uid) return events[i];
            }
            return null;
        }

        private static Reminder FindReminder(List<Reminder> reminders, string keyOrUid)
        {
            for (int i = 0; i < reminders.Count; i++)
            {
                if (reminders[i].Key == keyOrUid || reminders[i].Event.Uid == keyOrUid)
                {
                    return reminders[i];
                }
            }
            return null;
        }

        private static void Check(bool condition, string message)
        {
            if (condition)
            {
                _passed++;
                Console.WriteLine("[PASS] " + message);
            }
            else
            {
                _failed++;
                Console.WriteLine("[FAIL] " + message);
            }
        }
    }
}
