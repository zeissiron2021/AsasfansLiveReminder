using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace AsasfansLiveReminder
{
    /// <summary>
    /// The tray application: owns the feed, the schedule, the timer and the
    /// notification queue. There is no main window; the schedule and settings
    /// forms are created on demand and hidden instead of closing.
    /// </summary>
    internal sealed class TrayApp : ApplicationContext
    {
        private sealed class BalloonItem
        {
            public Reminder Reminder;
            public string FixedTitle;
            public string FixedBody;
            public string Url;
            public bool? LiveState;
        }

        private readonly StartupOptions _options;
        private readonly FiredStore _fired;
        private readonly CalendarFeed _feed;
        private readonly LiveMonitor _live;
        private readonly Icon _icon;
        private readonly NotifyIcon _tray;
        private readonly Form _marshalForm;
        private readonly System.Windows.Forms.Timer _timer;
        private readonly System.Windows.Forms.Timer _startupTimer;
        private readonly EventWaitHandle _showEvent;
        private readonly RegisteredWaitHandle _showWait;
        private readonly Queue<BalloonItem> _pending = new Queue<BalloonItem>();
        private readonly List<ToolStripMenuItem> _leadItems = new List<ToolStripMenuItem>();
        private readonly List<ToolStripMenuItem> _memberItems = new List<ToolStripMenuItem>();

        private AppConfig _config;
        private FeedSnapshot _snapshot;
        private List<Reminder> _plan = new List<Reminder>();
        private ScheduleForm _scheduleForm;
        private ReminderPopup _popup;
        private ToolStripMenuItem _refreshItem;
        private ToolStripMenuItem _leadMenu;
        private ToolStripMenuItem _pauseItem;
        private ToolStripMenuItem _startupItem;
        private ToolStripMenuItem _liveItem;

        private DateTime _nextRefreshUtc = DateTime.MaxValue;
        private DateTime _lastBalloonShownUtc = DateTime.MinValue;
        private DateTime _lastTooltipUtc = DateTime.MinValue;
        private DateTime _lastErrorBalloonUtc = DateTime.MinValue;
        private string _lastBalloonUrl;
        private string _lastTooltip = "";
        private bool _fetching;
        private bool _paused;
        private bool _exiting;
        private bool _cleaned;
        private bool _settingsOpen;
        private bool _summaryShown;

        public TrayApp(StartupOptions options)
        {
            _options = options;
            _config = AppConfig.Load(options.DataDir);
            _config.DataDir = options.DataDir;
            Theme.SetMode(Theme.Parse(_config.Theme));
            UiScale.FontScale = _config.FontScale / 100F;
            if (!string.IsNullOrEmpty(options.FeedOverride))
            {
                Uri uri;
                if (Uri.TryCreate(options.FeedOverride, UriKind.Absolute, out uri) &&
                    (string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase)))
                {
                    _config.FeedUrl = uri.AbsoluteUri;
                }
                else
                {
                    AppLog.Write("忽略无效的 --feed 参数：" + options.FeedOverride);
                }
            }
            if (!string.IsNullOrEmpty(options.LiveApiOverride))
            {
                Uri liveUri;
                if (Uri.TryCreate(options.LiveApiOverride, UriKind.Absolute, out liveUri) &&
                    (string.Equals(liveUri.Scheme, "https", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(liveUri.Scheme, "http", StringComparison.OrdinalIgnoreCase)))
                {
                    _config.LiveApiBase = liveUri.AbsoluteUri;
                }
                else
                {
                    AppLog.Write("忽略无效的 --live-api 参数：" + options.LiveApiOverride);
                }
            }
            _paused = _config.Paused;
            _fired = new FiredStore(options.DataDir);
            _feed = new CalendarFeed(options.DataDir, _config.FeedUrl);
            _live = new LiveMonitor(options.DataDir, _config.LiveApiBase, _config.MonitorLive,
                _config.LivePollSeconds);
            _snapshot = _feed.LoadCache();
            _live.UpdateEvents(
                _snapshot == null ? null : _snapshot.Events,
                _config.Members,
                DateTime.UtcNow);
            _live.SetCustomRooms(_config.CustomRooms);
            RebuildPlan();

            _marshalForm = new Form();
            _marshalForm.ShowInTaskbar = false;
            _marshalForm.FormBorderStyle = FormBorderStyle.None;
            _marshalForm.StartPosition = FormStartPosition.Manual;
            _marshalForm.Location = new Point(-32000, -32000);
            _marshalForm.Size = new Size(1, 1);
            IntPtr unused = _marshalForm.Handle; // Force the marshalling window.

            _icon = LoadAppIcon();
            _tray = new NotifyIcon();
            _tray.Icon = _icon;
            _tray.Text = "Asasfans 开播提醒";
            _tray.Visible = true;
            _tray.ContextMenuStrip = BuildMenu();
            _tray.BalloonTipClicked += delegate { OnBalloonClicked(); };
            _tray.DoubleClick += delegate { ShowSchedule(); };

            RegistryStartup.Apply(!_config.FirstRun && _config.AutoStart, Application.ExecutablePath);

            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, options.ShowEventName);
            _showWait = ThreadPool.RegisterWaitForSingleObject(
                _showEvent,
                delegate { RunOnUi(ShowSchedule); },
                null,
                Timeout.Infinite,
                false);

            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = 5000;
            _timer.Tick += OnTick;
            _timer.Start();

            _startupTimer = new System.Windows.Forms.Timer();
            _startupTimer.Interval = 700;
            _startupTimer.Tick += OnStartupTimer;
            _startupTimer.Start();

            UpdateTooltip();
            BeginRefresh(true);
        }

        public AppConfig Config
        {
            get { return _config; }
        }

        public FeedSnapshot Snapshot
        {
            get { return _snapshot; }
        }

        public IList<Reminder> Plan
        {
            get { return _plan; }
        }

        public FiredStore Fired
        {
            get { return _fired; }
        }

        public bool IsPaused
        {
            get { return _paused; }
        }

        public bool IsFetching
        {
            get { return _fetching; }
        }

        public Icon AppIcon
        {
            get { return _icon; }
        }

        public string DataDirectory
        {
            get { return _config.DataDir; }
        }

        public void RequestRefresh(bool force)
        {
            BeginRefresh(force);
        }

        private static Icon LoadAppIcon()
        {
            try
            {
                Icon extracted = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (extracted != null) return extracted;
            }
            catch
            {
            }
            try
            {
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "assets", "app.ico");
                if (File.Exists(path)) return new Icon(path);
            }
            catch
            {
            }
            return SystemIcons.Application;
        }

        private ContextMenuStrip BuildMenu()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.ShowImageMargin = false;

            ToolStripMenuItem show = new ToolStripMenuItem("全部日程(&T)");
            show.Font = new Font(show.Font, FontStyle.Bold);
            show.Click += delegate { ShowSchedule(); };
            menu.Items.Add(show);

            _refreshItem = new ToolStripMenuItem("立即刷新(&R)");
            _refreshItem.Click += delegate { BeginRefresh(true); };
            menu.Items.Add(_refreshItem);

            menu.Items.Add(new ToolStripSeparator());

            _leadMenu = new ToolStripMenuItem("提前提醒");
            for (int i = 0; i < AppConfig.LeadChoices.Length; i++)
            {
                int minutes = AppConfig.LeadChoices[i];
                ToolStripMenuItem item = new ToolStripMenuItem(AppConfig.LeadLabel(minutes));
                item.Tag = minutes;
                item.Click += delegate { SetLead(minutes); };
                _leadMenu.DropDownItems.Add(item);
                _leadItems.Add(item);
            }
            menu.Items.Add(_leadMenu);

            ToolStripMenuItem members = new ToolStripMenuItem("关注成员");
            for (int i = 0; i < EventClassifier.AllMembers.Length; i++)
            {
                string name = EventClassifier.AllMembers[i];
                ToolStripMenuItem item = new ToolStripMenuItem(name);
                item.Tag = name;
                item.CheckOnClick = false;
                item.Click += delegate
                {
                    SetMember(name, !_config.Members.Contains(name));
                };
                members.DropDownItems.Add(item);
                _memberItems.Add(item);
            }
            menu.Items.Add(members);

            menu.Items.Add(new ToolStripSeparator());

            _pauseItem = new ToolStripMenuItem("暂停提醒(&P)");
            _pauseItem.Click += delegate { SetPaused(!_paused); };
            menu.Items.Add(_pauseItem);

            _startupItem = new ToolStripMenuItem("开机时自动启动(&S)");
            _startupItem.Click += delegate { SetAutoStart(!_config.AutoStart); };
            menu.Items.Add(_startupItem);

            _liveItem = new ToolStripMenuItem("监听实际开播(&V)");
            _liveItem.Click += delegate { SetMonitorLive(!_config.MonitorLive); };
            menu.Items.Add(_liveItem);

            ToolStripMenuItem customRooms = new ToolStripMenuItem("自定义直播间(&C)...");
            customRooms.Click += delegate { ShowCustomRooms(); };
            menu.Items.Add(customRooms);

            ToolStripMenuItem settings = new ToolStripMenuItem("设置(&O)...");
            settings.Click += delegate { ShowSettings(false); };
            menu.Items.Add(settings);

            ToolStripMenuItem test = new ToolStripMenuItem("发送测试通知(&N)");
            test.Click += delegate { SendTestNotification(); };
            menu.Items.Add(test);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem log = new ToolStripMenuItem("打开日志(&L)");
            log.Click += delegate { OpenLog(); };
            menu.Items.Add(log);

            ToolStripMenuItem data = new ToolStripMenuItem("打开数据文件夹(&D)");
            data.Click += delegate { OpenDataFolder(); };
            menu.Items.Add(data);

            ToolStripMenuItem about = new ToolStripMenuItem("关于(&A)");
            about.Click += delegate { ShowAbout(); };
            menu.Items.Add(about);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem exit = new ToolStripMenuItem("退出(&X)");
            exit.Click += delegate { ExitApplication(); };
            menu.Items.Add(exit);

            SyncMenu();
            return menu;
        }

        private void SyncMenu()
        {
            for (int i = 0; i < _leadItems.Count; i++)
            {
                _leadItems[i].Checked = ((int)_leadItems[i].Tag) == _config.LeadMinutes;
            }
            for (int i = 0; i < _memberItems.Count; i++)
            {
                _memberItems[i].Checked = _config.Members.Contains((string)_memberItems[i].Tag);
            }
            if (_leadMenu != null)
            {
                _leadMenu.Text = "提前提醒（" + AppConfig.LeadLabel(_config.LeadMinutes) + "）";
            }
            if (_pauseItem != null)
            {
                _pauseItem.Checked = _paused;
                _pauseItem.Text = _paused ? "继续提醒(&P)" : "暂停提醒(&P)";
            }
            if (_startupItem != null)
            {
                _startupItem.Checked = _config.AutoStart;
            }
            if (_liveItem != null)
            {
                _liveItem.Checked = _config.MonitorLive;
            }
            if (_refreshItem != null)
            {
                _refreshItem.Enabled = !_fetching;
            }
        }

        private void SetLead(int minutes)
        {
            if (_config.LeadMinutes == minutes)
            {
                SyncMenu();
                return;
            }
            _config.LeadMinutes = minutes;
            _config.Save();
            RebuildPlan();
            SyncMenu();
            UpdateTooltip();
            UpdateScheduleView();
        }

        private void SetMember(string name, bool selected)
        {
            if (selected)
            {
                if (!_config.Members.Contains(name)) _config.Members.Add(name);
            }
            else
            {
                _config.Members.Remove(name);
            }
            if (_config.Members.Count == 0)
            {
                _config.Members.Add(name);
                SyncMenu();
                ShowFixedBalloon("至少保留一位成员", "关注成员不能全部取消，否则不会弹出开播提醒。", null);
                return;
            }
            NormalizeMembers();
            _config.Save();
            _live.UpdateEvents(
                _snapshot == null ? null : _snapshot.Events,
                _config.Members,
                DateTime.UtcNow);
            RebuildPlan();
            SyncMenu();
            UpdateTooltip();
            UpdateScheduleView();
        }

        private void NormalizeMembers()
        {
            _config.Members.Sort(delegate(string a, string b)
            {
                return Array.IndexOf(EventClassifier.AllMembers, a)
                    .CompareTo(Array.IndexOf(EventClassifier.AllMembers, b));
            });
        }

        private void SetPaused(bool paused)
        {
            _paused = paused;
            _config.Paused = paused;
            _config.Save();
            if (paused) _pending.Clear();
            SyncMenu();
            UpdateTooltip();
            UpdateScheduleView();
        }

        private void SetAutoStart(bool enabled)
        {
            _config.AutoStart = enabled;
            _config.Save();
            RegistryStartup.Apply(enabled, Application.ExecutablePath);
            SyncMenu();
        }

        private void SetMonitorLive(bool enabled)
        {
            _config.MonitorLive = enabled;
            _config.Save();
            _live.Enabled = enabled;
            _live.UpdateEvents(
                _snapshot == null ? null : _snapshot.Events,
                _config.Members,
                DateTime.UtcNow);
            SyncMenu();
            UpdateTooltip();
            UpdateScheduleView();
        }

        private void OnStartupTimer(object sender, EventArgs e)
        {
            _startupTimer.Stop();
            if (_exiting) return;
            if (_options.Settings)
            {
                ShowSettings(false);
            }
            else if (_config.FirstRun)
            {
                ShowSettings(true);
            }
            else if (_options.Show)
            {
                ShowSchedule();
            }
            if (_options.Show && !_config.FirstRun && !_options.Settings)
            {
                ShowSummaryBalloon();
            }
        }

        private void OnTick(object sender, EventArgs e)
        {
            if (_exiting) return;
            DateTime now = DateTime.UtcNow;

            _live.Tick(now, delegate(List<LivePollOutcome> outcomes)
            {
                RunOnUi(delegate { ApplyLiveOutcomes(outcomes); });
            });

            if (!_paused && _snapshot != null)
            {
                List<Reminder> due = ReminderPlanner.Due(_plan, _fired, now);
                if (due.Count > 0)
                {
                    for (int i = 0; i < due.Count; i++)
                    {
                        bool? live = _live.IsLiveForEvent(due[i].Event);
                        if (live == true)
                        {
                            _fired.Add(due[i].Key, now);
                            AppLog.Write("跳过原定提醒，直播间已在直播：" + due[i].Event.Title);
                            continue;
                        }
                        _fired.Add(due[i].Key, now);
                        BalloonItem item = new BalloonItem();
                        item.Reminder = due[i];
                        item.Url = due[i].TargetUrl;
                        item.LiveState = live;
                        Enqueue(item);
                        AppLog.Write("提醒：" + due[i].Event.Title + "（" + due[i].Key + "）");
                    }
                    _fired.Save();
                }
            }

            ShowNextBalloon(now);

            if (!_fetching && now >= _nextRefreshUtc)
            {
                BeginRefresh(false);
            }

            if (now - _lastTooltipUtc > TimeSpan.FromSeconds(30))
            {
                _lastTooltipUtc = now;
                UpdateTooltip();
            }
            if (_scheduleForm != null && !_scheduleForm.IsDisposed && _scheduleForm.Visible)
            {
                _scheduleForm.RefreshStatuses();
            }
        }

        private void Enqueue(BalloonItem item)
        {
            if (item == null || _paused) return;
            if (_pending.Count >= 8) _pending.Dequeue();
            _pending.Enqueue(item);
        }

        private void ShowNextBalloon(DateTime now)
        {
            if (_pending.Count == 0) return;
            if (_lastBalloonShownUtc != DateTime.MinValue &&
                now - _lastBalloonShownUtc < TimeSpan.FromSeconds(7))
            {
                return;
            }
            BalloonItem item = _pending.Dequeue();
            string title;
            string body;
            string url;
            if (item.Reminder != null)
            {
                title = item.Reminder.TitleAt(now, item.LiveState);
                body = item.Reminder.Body;
                url = item.Reminder.TargetUrl;
            }
            else
            {
                title = item.FixedTitle;
                body = item.FixedBody;
                url = item.Url;
            }
            PresentNotification(title, body, url, item.Reminder != null);
        }

        private void ApplyLiveOutcomes(List<LivePollOutcome> outcomes)
        {
            if (_exiting) return;
            List<LiveUpdate> updates = _live.Apply(outcomes, DateTime.UtcNow);
            for (int i = 0; i < updates.Count; i++)
            {
                HandleLiveStarted(updates[i]);
            }
            UpdateTooltip();
            if (_scheduleForm != null && !_scheduleForm.IsDisposed && _scheduleForm.Visible)
            {
                _scheduleForm.RefreshStatuses();
            }
        }

        private void HandleLiveStarted(LiveUpdate update)
        {
            if (update == null || update.Room == null || update.Info == null) return;
            if (!_config.MonitorLive)
            {
                AppLog.Write("实际开播监听已关闭，忽略开播：room=" +
                    update.Room.RoomId.ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (_paused)
            {
                AppLog.Write("已暂停提醒，忽略正式开播：room=" +
                    update.Room.RoomId.ToString(CultureInfo.InvariantCulture));
                return;
            }
            DateTime now = DateTime.UtcNow;
            if (update.Scheduled != null && _snapshot != null)
            {
                // Suppress the planned reminder for this occurrence only. A
                // later, separate stream on the same room keeps its own plan.
                for (int i = 0; i < _snapshot.Events.Count; i++)
                {
                    LiveEvent item = _snapshot.Events[i];
                    if (item.Cancelled || item.Kind != EventKind.Live) continue;
                    long? roomId = LiveMonitor.RoomIdFromUrl(item.RoomUrl);
                    if (roomId == null || roomId.Value != update.Room.RoomId) continue;
                    TimeSpan apart = item.StartUtc > update.Scheduled.StartUtc
                        ? item.StartUtc - update.Scheduled.StartUtc
                        : update.Scheduled.StartUtc - item.StartUtc;
                    if (apart > TimeSpan.FromMinutes(30)) continue;
                    _fired.Add(item.ReminderKey, now);
                }
                _fired.Save();
            }

            string title = BuildLiveTitle(update, now);
            string body = (string.IsNullOrEmpty(update.Info.Title)
                ? "直播间已开始正式推流"
                : update.Info.Title) + "\n点击进入直播间";
            PresentNotification(title, body, update.Room.Url, true);
            AppLog.Write("正式开播通知：" + title + " room=" +
                update.Room.RoomId.ToString(CultureInfo.InvariantCulture));
        }

        private string BuildLiveTitle(LiveUpdate update, DateTime now)
        {
            LiveInfo info = update.Info;
            DateTime start = info.LiveStartUtc == DateTime.MinValue ? now : info.LiveStartUtc;
            LiveEvent scheduled = update.Scheduled;
            List<string> members = new List<string>();
            if (scheduled != null && scheduled.Members.Count > 0)
            {
                members.AddRange(scheduled.Members);
            }
            else if (update.Room != null)
            {
                members.AddRange(update.Room.Members);
            }
            string label = members.Count == 0 ? "直播" : string.Join("、", members.ToArray());
            string title = label + " · " + TimeUtil.HHmm(start) + " 已正式开播";
            if (scheduled != null)
            {
                TimeSpan delta = start - scheduled.StartUtc;
                if (delta <= TimeSpan.FromMinutes(-1))
                {
                    title += "（提前 " + TimeUtil.Remaining(scheduled.StartUtc - start) + "）";
                }
                else if (delta >= TimeSpan.FromMinutes(1))
                {
                    title += "（比原定晚 " + TimeUtil.Remaining(start - scheduled.StartUtc) + "）";
                }
            }
            return title;
        }

        public bool? LiveStateFor(LiveEvent item)
        {
            return _live.IsLiveForEvent(item);
        }

        public string LiveRoomStatusText(LiveEvent item)
        {
            LiveRoom room = _live.RoomForEvent(item);
            if (room == null) return "—";
            if (!_config.MonitorLive) return "未监听";
            if (room.Info == null) return "检测中…";
            return LiveMonitor.StatusText(room.Info.LiveStatus);
        }

        /// <summary>
        /// Shows a normal tray notification, unless the shell says it would be
        /// suppressed by Do Not Disturb / a full-screen game. In that case a
        /// small topmost reminder window is used instead.
        /// </summary>
        private void PresentNotification(string title, string body, string url, bool allowFallback)
        {
            title = Trim(title, 63);
            body = Trim(body, 255);
            int seconds = AppConfig.ClampNotificationSeconds(_config.NotificationSeconds);
            ShowPopup(title, StripClickHint(body), url, seconds);
            _lastBalloonUrl = url;
            _lastBalloonShownUtc = DateTime.UtcNow;
            AppLog.Write("显示置顶提醒窗口（" + seconds + " 秒）：" +
                title + " | " + body.Replace("\n", " "));
        }

        private static string StripClickHint(string body)
        {
            if (string.IsNullOrEmpty(body)) return body;
            int newline = body.LastIndexOf('\n');
            if (newline <= 0) return body;
            string tail = body.Substring(newline + 1).Trim();
            if (tail.StartsWith("点击", StringComparison.Ordinal))
            {
                return body.Substring(0, newline);
            }
            return body;
        }

        private void ShowPopup(string title, string body, string url, int seconds)
        {
            try
            {
                if (_popup != null && !_popup.IsDisposed)
                {
                    _popup.Close();
                    _popup = null;
                }
                ReminderPopup popup = new ReminderPopup(
                    title,
                    body,
                    url,
                    delegate { ShowSchedule(); },
                    seconds);
                popup.FormClosed += delegate
                {
                    if (ReferenceEquals(_popup, popup)) _popup = null;
                };
                _popup = popup;
                popup.Show();
                popup.BringToFront();
            }
            catch (Exception ex)
            {
                AppLog.Error("显示置顶提醒失败", ex);
            }
        }

        private static string Trim(string value, int length)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= length) return value;
            return value.Substring(0, length - 1) + "…";
        }

        private void OnBalloonClicked()
        {
            if (!string.IsNullOrEmpty(_lastBalloonUrl))
            {
                OpenUrl(_lastBalloonUrl);
            }
            else
            {
                ShowSchedule();
            }
        }

        /// <summary>
        /// Lets the user verify both the notification and the click handler
        /// without waiting for a real stream. When <paramref name="seconds"/>
        /// is supplied (the Settings preview button), the topmost window is
        /// forced so the configured duration is visible even on a normal shell.
        /// </summary>
        private void SendTestNotification(int? seconds = null)
        {
            const string testUrl = "https://live.bilibili.com/";
            string title = "Asasfans 开播提醒 · 测试通知";
            string body = "能看到这条通知，说明提醒工作正常。\n点击打开 B 站直播首页。";
            if (seconds.HasValue)
            {
                int previewSeconds = AppConfig.ClampNotificationSeconds(seconds.Value);
                AppLog.Write("显示测试通知（置顶提醒 " + previewSeconds + " 秒）");
                _lastBalloonUrl = testUrl;
                _lastBalloonShownUtc = DateTime.UtcNow;
                ShowPopup(title, StripClickHint(body), testUrl, previewSeconds);
                return;
            }
            AppLog.Write("显示测试通知");
            PresentNotification(title, body, testUrl, true);
        }

        private bool OpenUrl(string url)
        {
            if (!EventClassifier.IsHttpUrl(url))
            {
                ShowFixedBalloon("无法打开链接", "这个日程没有有效的 http/https 链接。", null);
                return false;
            }
            try
            {
                ProcessStartInfo info = new ProcessStartInfo(url);
                info.UseShellExecute = true;
                Process.Start(info);
                AppLog.Write("打开链接：" + url);
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Error("打开链接失败", ex);
                ShowFixedBalloon("无法打开直播间", "请检查系统默认浏览器设置。\n" + url, null);
                return false;
            }
        }

        public void OpenEvent(LiveEvent item)
        {
            if (item == null) return;
            string url = item.RoomUrl;
            if (string.IsNullOrEmpty(url) && EventClassifier.IsHttpUrl(item.Url)) url = item.Url;
            if (string.IsNullOrEmpty(url)) url = EventClassifier.ResolveDetailUrl(item);
            if (string.IsNullOrEmpty(url))
            {
                MessageBox.Show(
                    "这场日程没有直播间链接。\n\n" + item.Title +
                    "\n\n（线下活动不会提供直播间地址。）",
                    "Asasfans 开播提醒",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }
            OpenUrl(url);
        }

        private void ShowFixedBalloon(string title, string body, string url)
        {
            BalloonItem item = new BalloonItem();
            item.FixedTitle = title;
            item.FixedBody = body;
            item.Url = url;
            Enqueue(item);
        }

        public void ShowSchedule()
        {
            if (_exiting) return;
            if (_scheduleForm == null || _scheduleForm.IsDisposed)
            {
                _scheduleForm = new ScheduleForm(this);
                _scheduleForm.FormClosed += delegate { _scheduleForm = null; };
            }
            _scheduleForm.UpdateView();
            if (!_scheduleForm.Visible) _scheduleForm.Show();
            if (_scheduleForm.WindowState == FormWindowState.Minimized)
            {
                _scheduleForm.WindowState = FormWindowState.Normal;
            }
            _scheduleForm.Activate();
            _scheduleForm.BringToFront();
            if (_snapshot == null ||
                (DateTime.UtcNow - _snapshot.FetchedAtUtc).TotalMinutes > 5)
            {
                BeginRefresh(false);
            }
            UpdateScheduleView();
        }

        public void ShowCustomRooms()
        {
            if (_exiting) return;
            using (CustomRoomsForm form = new CustomRoomsForm(_config.CustomRooms))
            {
                DialogResult result = (_scheduleForm != null && _scheduleForm.Visible)
                    ? form.ShowDialog(_scheduleForm)
                    : form.ShowDialog();
                if (result != DialogResult.OK || form.Result == null) return;
                _config.CustomRooms = form.Result;
                _config.Save();
                _live.SetCustomRooms(_config.CustomRooms);
                UpdateTooltip();
                if (_scheduleForm != null && !_scheduleForm.IsDisposed && _scheduleForm.Visible)
                {
                    _scheduleForm.RefreshStatuses();
                }
                AppLog.Write("自定义直播间已更新：" +
                    (_config.CustomRooms.Count == 0
                        ? "（空）"
                        : string.Join(";", _config.CustomRooms.ToArray())));
            }
        }

        public void ShowSettings(bool firstRun)
        {
            if (_settingsOpen || _exiting) return;
            _settingsOpen = true;
            try
            {
                using (SettingsForm form = new SettingsForm(
                    _config.Copy(),
                    firstRun,
                    IsNetworkPath(),
                    delegate(int seconds) { SendTestNotification(seconds); }))
                {
                    DialogResult result = (_scheduleForm != null && _scheduleForm.Visible)
                        ? form.ShowDialog(_scheduleForm)
                        : form.ShowDialog();
                    if (result != DialogResult.OK || form.Result == null) return;
                    string oldTheme = _config.Theme;
                    int oldFontScale = _config.FontScale;
                    _config = form.Result;
                    _config.DataDir = _options.DataDir;
                    _config.FirstRun = false;
                    NormalizeMembers();
                    _config.Save();
                    _paused = _config.Paused;
                    _live.Enabled = _config.MonitorLive;
                    _live.PollSeconds = _config.LivePollSeconds;
                    _live.UpdateEvents(
                        _snapshot == null ? null : _snapshot.Events,
                        _config.Members,
                        DateTime.UtcNow);
                    _live.SetCustomRooms(_config.CustomRooms);
                    RegistryStartup.Apply(_config.AutoStart, Application.ExecutablePath);
                    RebuildPlan();
                    SyncMenu();
                    UpdateTooltip();
                    bool appearanceChanged =
                        !string.Equals(oldTheme, _config.Theme, StringComparison.OrdinalIgnoreCase) ||
                        oldFontScale != _config.FontScale;
                    if (appearanceChanged)
                    {
                        ApplyAppearance();
                        // Reopen the settings window once so the new theme and
                        // font size are visible immediately. Queue it so it runs
                        // after this call's _settingsOpen guard is released.
                        if (!firstRun)
                        {
                            Form marshal = _marshalForm;
                            if (marshal != null && !marshal.IsDisposed)
                            {
                                marshal.BeginInvoke((MethodInvoker)delegate { ShowSettings(false); });
                            }
                        }
                    }
                    UpdateScheduleView();
                    _nextRefreshUtc = DateTime.UtcNow;
                    if (firstRun)
                    {
                        ShowSchedule();
                        ShowSummaryBalloon();
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("打开设置失败", ex);
                MessageBox.Show("打开设置失败：" + ex.Message,
                    "Asasfans 开播提醒", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _settingsOpen = false;
            }
        }

        /// <summary>
        /// Re-applies the theme and font size after the settings window changed
        /// them. Colours are resolved when each window is built, so the schedule
        /// window (if open) is closed and reopened; popups and dialogs created
        /// later simply pick up the new values.
        /// </summary>
        private void ApplyAppearance()
        {
            Theme.SetMode(Theme.Parse(_config.Theme));
            UiScale.FontScale = _config.FontScale / 100F;
            if (_scheduleForm == null || _scheduleForm.IsDisposed) return;
            ScheduleForm old = _scheduleForm;
            _scheduleForm = null;
            bool wasVisible = old.Visible;
            try
            {
                old.Close();
                old.Dispose();
            }
            catch
            {
                // The window may already be gone; nothing else to clean up.
            }
            if (wasVisible && !_exiting) ShowSchedule();
        }

        private static bool IsNetworkPath()
        {
            try
            {
                string root = Path.GetPathRoot(Application.ExecutablePath);
                if (string.IsNullOrEmpty(root)) return false;
                DriveInfo drive = new DriveInfo(root);
                return drive.DriveType == DriveType.Network;
            }
            catch
            {
                return false;
            }
        }

        private void ShowSummaryBalloon()
        {
            if (_summaryShown || _exiting) return;
            _summaryShown = true;
            DateTime now = DateTime.UtcNow;
            DateTime today = TimeUtil.ShanghaiDate(now);
            int count = ReminderPlanner.CountOnDay(
                _snapshot == null ? null : _snapshot.Events, today);
            Reminder next = ReminderPlanner.Next(_plan, _fired, now);
            string body;
            if (_paused)
            {
                body = "开播提醒已暂停。\n右键通知区域的图标可以继续提醒。";
            }
            else if (count == 0)
            {
                body = "今天暂无直播日程。";
            }
            else
            {
                body = "今天有 " + count + " 场直播";
                if (next != null)
                {
                    body += "\n下一场 " + TimeUtil.HHmm(next.Event.StartUtc) + " " +
                        MembersLabel(next.Event);
                }
            }
            ShowFixedBalloon("Asasfans 开播提醒", body, null);
        }

        private static string MembersLabel(LiveEvent item)
        {
            if (item == null || item.Members == null || item.Members.Count == 0) return "直播";
            return string.Join("、", item.Members.ToArray());
        }

        private void BeginRefresh(bool force)
        {
            if (_fetching || _exiting) return;
            _fetching = true;
            _nextRefreshUtc = DateTime.UtcNow.AddMinutes(2);
            SyncMenu();
            if (_scheduleForm != null) _scheduleForm.SetBusy(true);
            ThreadPool.QueueUserWorkItem(delegate
            {
                FeedSnapshot snapshot = null;
                try
                {
                    snapshot = _feed.Refresh(force);
                }
                catch (Exception ex)
                {
                    AppLog.Error("刷新日程异常", ex);
                    snapshot = new FeedSnapshot
                    {
                        Events = new List<LiveEvent>(),
                        FetchedAtUtc = DateTime.UtcNow,
                        Stale = true,
                        Error = ex.Message,
                        SourceUrl = _config.FeedUrl
                    };
                }
                RunOnUi(delegate { FinishRefresh(snapshot); });
            });
        }

        private void FinishRefresh(FeedSnapshot snapshot)
        {
            _fetching = false;
            if (snapshot != null)
            {
                _snapshot = snapshot;
                _live.UpdateEvents(
                    _snapshot.Events,
                    _config.Members,
                    DateTime.UtcNow);
                RebuildPlan();
            }
            bool failed = _snapshot != null && !string.IsNullOrEmpty(_snapshot.Error);
            int delay = failed ? 2 : Math.Max(5, _config.RefreshMinutes);
            _nextRefreshUtc = DateTime.UtcNow.AddMinutes(delay);
            SyncMenu();
            UpdateTooltip();
            UpdateScheduleView();

            if (failed && !_paused && _snapshot != null && _snapshot.Events.Count == 0)
            {
                if (DateTime.UtcNow - _lastErrorBalloonUtc > TimeSpan.FromMinutes(30))
                {
                    _lastErrorBalloonUtc = DateTime.UtcNow;
                    ShowFixedBalloon("暂时无法获取日程", _snapshot.Error + "\n稍后会自动重试。", null);
                }
            }
            if (!failed && _options.Show && !_config.FirstRun && !_summaryShown)
            {
                ShowSummaryBalloon();
            }
        }

        private void RebuildPlan()
        {
            IList<LiveEvent> events = _snapshot == null
                ? (IList<LiveEvent>)new List<LiveEvent>()
                : _snapshot.Events;
            _plan = ReminderPlanner.Build(events, _config.LeadMinutes, _config.Members, DateTime.UtcNow);
        }

        private void UpdateTooltip()
        {
            if (_tray == null) return;
            DateTime now = DateTime.UtcNow;
            DateTime today = TimeUtil.ShanghaiDate(now);
            int count = ReminderPlanner.CountOnDay(
                _snapshot == null ? null : _snapshot.Events, today);
            Reminder next = ReminderPlanner.Next(_plan, _fired, now);
            LiveRoom liveRoom = _live.FirstLiveRoom();
            string text;
            if (_paused)
            {
                text = "Asasfans 开播提醒 · 已暂停 · 今日 " + count + " 场";
            }
            else if (liveRoom != null)
            {
                string liveMembers = liveRoom.Members.Count == 0
                    ? "直播"
                    : string.Join("、", liveRoom.Members.ToArray());
                text = "Asasfans 开播提醒 · " + liveMembers + " 正在直播";
            }
            else if (_snapshot == null)
            {
                text = "Asasfans 开播提醒 · 正在获取日程";
            }
            else if (!string.IsNullOrEmpty(_snapshot.Error) && _snapshot.Events.Count == 0)
            {
                text = "Asasfans 开播提醒 · 日程获取失败";
            }
            else if (next != null)
            {
                text = "Asasfans 开播提醒 · 今日 " + count + " 场 · 下一场 " +
                    TimeUtil.HHmm(next.Event.StartUtc) + " " +
                    (next.Event.Members.Count > 0 ? next.Event.Members[0] : "直播");
            }
            else
            {
                text = "Asasfans 开播提醒 · 今日 " + count + " 场";
            }
            text = Trim(text, 63);
            if (text != _lastTooltip)
            {
                _lastTooltip = text;
                try { _tray.Text = text; }
                catch { }
            }
        }

        private void UpdateScheduleView()
        {
            if (_scheduleForm != null && !_scheduleForm.IsDisposed)
            {
                _scheduleForm.UpdateView();
            }
        }

        private void OpenDataFolder()
        {
            try
            {
                Process.Start("explorer.exe", "\"" + _config.DataDir + "\"");
            }
            catch (Exception ex)
            {
                AppLog.Error("打开数据文件夹失败", ex);
                MessageBox.Show("无法打开数据文件夹：\n" + _config.DataDir,
                    "Asasfans 开播提醒", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void OpenLog()
        {
            try
            {
                AppLog.Write("用户从菜单打开日志");
                if (string.IsNullOrEmpty(AppLog.Path) || !File.Exists(AppLog.Path))
                {
                    MessageBox.Show("日志文件还没有生成。",
                        "Asasfans 开播提醒", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                Process.Start(new ProcessStartInfo(AppLog.Path) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                AppLog.Error("打开日志失败", ex);
                MessageBox.Show("无法打开日志文件：\n" + AppLog.Path,
                    "Asasfans 开播提醒", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void ShowAbout()
        {
            string text =
                "Asasfans 开播提醒 " + Program.VersionText + "\n\n" +
                "每天在 A-SOUL 成员计划开播的时间弹出 Windows 通知，点击通知可直接进入直播间。\n\n" +
                "日程来源：https://asoul.love/calendar.ics\n" +
                "获取方式与直播分类规则参考 Asasfans Next。\n" +
                "本工具是非官方粉丝项目，与 Bilibili、A-SOUL 官方无关。\n\n" +
                "以 GNU GPL v2.0 发布。";
            MessageBox.Show(text, "关于 Asasfans 开播提醒",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void ExitApplication()
        {
            if (MessageBox.Show(
                "退出后将不再弹出开播提醒。\n仍要退出吗？",
                "Asasfans 开播提醒",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }
            _exiting = true;
            if (_timer != null) _timer.Stop();
            if (_startupTimer != null) _startupTimer.Stop();
            ExitThread();
        }

        private void RunOnUi(Action action)
        {
            if (_exiting || _marshalForm == null || _marshalForm.IsDisposed) return;
            try
            {
                if (_marshalForm.InvokeRequired) _marshalForm.BeginInvoke(action);
                else action();
            }
            catch (Exception ex)
            {
                AppLog.Error("切回界面线程失败", ex);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_cleaned)
            {
                _cleaned = true;
                _exiting = true;
                if (_timer != null)
                {
                    _timer.Stop();
                    _timer.Dispose();
                }
                if (_startupTimer != null)
                {
                    _startupTimer.Stop();
                    _startupTimer.Dispose();
                }
                if (_showWait != null)
                {
                    _showWait.Unregister(null);
                }
                if (_showEvent != null)
                {
                    _showEvent.Close();
                }
                if (_popup != null)
                {
                    ReminderPopup popup = _popup;
                    _popup = null;
                    popup.Close();
                    popup.Dispose();
                }
                if (_scheduleForm != null)
                {
                    ScheduleForm form = _scheduleForm;
                    _scheduleForm = null;
                    form.CloseForExit();
                    form.Dispose();
                }
                if (_tray != null)
                {
                    _tray.Visible = false;
                    if (_tray.ContextMenuStrip != null) _tray.ContextMenuStrip.Dispose();
                    _tray.Dispose();
                }
                if (_marshalForm != null) _marshalForm.Dispose();
                if (_live != null) _live.Dispose();
                _fired.Save();
                AppLog.Write("退出 Asasfans 开播提醒");
            }
            base.Dispose(disposing);
        }
    }
}
