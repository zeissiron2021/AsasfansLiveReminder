using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace AsasfansLiveReminder
{
    internal sealed class LiveRoom
    {
        public long RoomId;
        public string Url = "";
        public List<string> Members = new List<string>();
        public DateTime NextPollUtc = DateTime.MinValue;
        public DateTime LastPollUtc = DateTime.MinValue;
        public LiveInfo Info;
        public string LastError = "";
    }

    internal sealed class LivePollOutcome
    {
        public long RoomId;
        public LiveInfo Info;
        public string Error;
        public bool Blocked;
    }

    internal sealed class LiveUpdate
    {
        public LiveRoom Room;
        public LiveInfo Info;
        public LiveEvent Scheduled;
    }

    /// <summary>
    /// Polls the public Bilibili room status for the rooms learned from the
    /// calendar. Only live_status == 1 counts as a real broadcast; 2 is the
    /// 24-hour recording a room plays while offline.
    /// </summary>
    internal sealed class LiveMonitor : IDisposable
    {
        private sealed class RoomBinding
        {
            public long RoomId;
            public DateTime LastSeenUtc;
        }

        private sealed class CustomRoom
        {
            public string Name = "";
            public long RoomId;
        }

        private static readonly TimeSpan NearWindow = TimeSpan.FromHours(3);
        private static readonly TimeSpan WatchWindow = TimeSpan.FromHours(12);
        private static readonly TimeSpan RecentLiveWindow = TimeSpan.FromHours(6);
        private static readonly TimeSpan ErrorInterval = TimeSpan.FromMinutes(2);
        private static readonly TimeSpan BlockedInterval = TimeSpan.FromMinutes(15);

        // Rooms confirmed by the calendar feed; they keep a surprise stream
        // detectable even if that member has no entry on the current day.
        private static readonly Dictionary<string, long> KnownRooms =
            new Dictionary<string, long>(StringComparer.Ordinal)
            {
                { "贝拉", 22632424L },
                { "乃琳", 22625027L },
                { "心宜", 30858592L },
                { "思诺", 30858592L }
            };

        private readonly object _notifiedSync = new object();
        private readonly string _roomsPath;
        private readonly string _notifiedPath;
        private readonly string _apiBase;
        private readonly Dictionary<string, RoomBinding> _memberRooms =
            new Dictionary<string, RoomBinding>(StringComparer.Ordinal);
        private readonly List<CustomRoom> _customRooms = new List<CustomRoom>();
        private readonly Dictionary<long, LiveRoom> _rooms = new Dictionary<long, LiveRoom>();
        private readonly Dictionary<string, DateTime> _notified =
            new Dictionary<string, DateTime>(StringComparer.Ordinal);

        private List<LiveEvent> _events = new List<LiveEvent>();
        private List<string> _followed = new List<string>();
        private string _lastRoomSummary = "";
        private int _pollSeconds = 60;
        private bool _enabled;
        private bool _polling;
        private bool _disposed;

        public LiveMonitor(string dataDir, string apiBase, bool enabled, int pollSeconds)
        {
            _roomsPath = Path.Combine(dataDir, "live-rooms.tsv");
            _notifiedPath = Path.Combine(dataDir, "live-notified.tsv");
            _apiBase = apiBase;
            _enabled = enabled;
            _pollSeconds = AppConfig.ClampLivePollSeconds(pollSeconds);
            LoadRooms();
            SeedKnownRooms();
            LoadNotified();
        }

        public int PollSeconds
        {
            get { return _pollSeconds; }
            set
            {
                _pollSeconds = AppConfig.ClampLivePollSeconds(value);
                DateTime now = DateTime.UtcNow;
                foreach (LiveRoom room in _rooms.Values)
                {
                    if (room.NextPollUtc > now) room.NextPollUtc = now;
                }
            }
        }

        public bool Enabled
        {
            get { return _enabled; }
            set
            {
                _enabled = value;
                if (!value)
                {
                    foreach (LiveRoom room in _rooms.Values) room.Info = null;
                    return;
                }
                DateTime now = DateTime.UtcNow;
                foreach (LiveRoom room in _rooms.Values)
                {
                    if (room.NextPollUtc == DateTime.MaxValue) room.NextPollUtc = now;
                }
            }
        }

        public int RoomCount
        {
            get { return _rooms.Count; }
        }

        public LiveRoom FirstLiveRoom()
        {
            foreach (LiveRoom room in _rooms.Values)
            {
                if (room.Info != null && room.Info.IsLive) return room;
            }
            return null;
        }

        public static long? RoomIdFromUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            Uri uri;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri)) return null;
            if (!uri.Host.ToLowerInvariant().Contains("live.bilibili.com")) return null;
            string path = uri.AbsolutePath.Trim('/');
            int slash = path.LastIndexOf('/');
            string last = slash >= 0 ? path.Substring(slash + 1) : path;
            long id;
            return long.TryParse(last, NumberStyles.None, CultureInfo.InvariantCulture, out id)
                ? (long?)id
                : null;
        }

        public static string StatusText(int liveStatus)
        {
            switch (liveStatus)
            {
                case 1: return "直播中";
                case 2: return "轮播中";
                case 0: return "监听中";
                default:
                    return "状态 " + liveStatus.ToString(CultureInfo.InvariantCulture);
            }
        }

        /// <summary>
        /// Parses a user supplied custom room. Accepts a bare room id, a
        /// bilibili live URL, or "name=room" / "name=url".
        /// </summary>
        public static bool TryParseCustomRoom(string spec, out string name, out long roomId)
        {
            name = "";
            roomId = 0;
            if (string.IsNullOrEmpty(spec)) return false;
            string text = spec.Trim();
            if (text.Length == 0) return false;

            int equals = text.IndexOf('=');
            string idPart = text;
            if (equals > 0)
            {
                name = text.Substring(0, equals).Trim();
                idPart = text.Substring(equals + 1).Trim();
            }
            if (name.Length > 40) name = name.Substring(0, 40);

            long? fromUrl = RoomIdFromUrl(idPart);
            if (fromUrl.HasValue)
            {
                roomId = fromUrl.Value;
            }
            else if (!long.TryParse(idPart, NumberStyles.None, CultureInfo.InvariantCulture, out roomId))
            {
                return false;
            }
            return roomId > 0 && roomId <= 999999999999L;
        }

        /// <summary>
        /// Rooms the user wants to watch even when they are not in the
        /// calendar (for example their own channel). They bypass the followed
        /// member filter and get a generic "直播间 123" label when unnamed.
        /// </summary>
        public void SetCustomRooms(IList<string> specs)
        {
            _customRooms.Clear();
            if (specs != null)
            {
                for (int i = 0; i < specs.Count; i++)
                {
                    string name;
                    long roomId;
                    if (!TryParseCustomRoom(specs[i], out name, out roomId)) continue;
                    bool duplicate = false;
                    for (int j = 0; j < _customRooms.Count; j++)
                    {
                        if (_customRooms[j].RoomId == roomId) { duplicate = true; break; }
                    }
                    if (duplicate) continue;
                    CustomRoom room = new CustomRoom();
                    room.Name = name;
                    room.RoomId = roomId;
                    _customRooms.Add(room);
                }
            }
            UpdateEvents(_events, _followed, DateTime.UtcNow);
        }

        /// <summary>
        /// Rebuilds the watched-room set from the calendar and the followed
        /// members. Rooms learned previously stay watched so an unlisted
        /// surprise stream can still be noticed.
        /// </summary>
        public void UpdateEvents(IList<LiveEvent> events, IList<string> followed, DateTime nowUtc)
        {
            List<LiveEvent> list = new List<LiveEvent>();
            if (events != null)
            {
                for (int i = 0; i < events.Count; i++)
                {
                    if (events[i] != null) list.Add(events[i]);
                }
            }
            list.Sort(delegate(LiveEvent a, LiveEvent b)
            {
                return a.StartUtc.CompareTo(b.StartUtc);
            });
            _events = list;
            _followed = followed == null ? new List<string>() : new List<string>(followed);

            DateTime cutoff = nowUtc.AddDays(-90);
            List<string> stale = new List<string>();
            foreach (KeyValuePair<string, RoomBinding> entry in _memberRooms)
            {
                if (entry.Value.LastSeenUtc < cutoff) stale.Add(entry.Key);
            }
            for (int i = 0; i < stale.Count; i++) _memberRooms.Remove(stale[i]);

            // The latest scheduled occurrence for a member wins, so a changed
            // room supersedes an old one. Group events share one room and must
            // not overwrite each member's own room: a later 3-person event used
            // to remap 嘉然/乃琳 to 贝拉's room, which made their own scheduled
            // rooms show "—" in the status column.
            Dictionary<long, List<string>> eventRooms = new Dictionary<long, List<string>>();
            for (int i = 0; i < list.Count; i++)
            {
                LiveEvent item = list[i];
                if (item.Cancelled || item.AllDay) continue;
                if (item.StartUtc < nowUtc.AddDays(-30) || item.StartUtc > nowUtc.AddDays(45)) continue;
                long? roomId = RoomIdFromUrl(item.RoomUrl);
                if (roomId == null) continue;

                bool anyFollowed = false;
                for (int j = 0; j < item.Members.Count; j++)
                {
                    if (IsFollowed(item.Members[j])) anyFollowed = true;
                }
                if (!anyFollowed) continue;

                List<string> eventMembers;
                if (!eventRooms.TryGetValue(roomId.Value, out eventMembers))
                {
                    eventMembers = new List<string>();
                    eventRooms[roomId.Value] = eventMembers;
                }
                for (int j = 0; j < item.Members.Count; j++)
                {
                    string member = item.Members[j];
                    if (!eventMembers.Contains(member)) eventMembers.Add(member);
                }

                if (item.Members.Count != 1) continue;
                string single = item.Members[0];
                if (!IsFollowed(single)) continue;
                RoomBinding binding;
                if (!_memberRooms.TryGetValue(single, out binding))
                {
                    binding = new RoomBinding();
                    _memberRooms[single] = binding;
                }
                binding.RoomId = roomId.Value;
                binding.LastSeenUtc = nowUtc;
            }

            Dictionary<long, List<string>> grouped = new Dictionary<long, List<string>>();
            foreach (KeyValuePair<string, RoomBinding> entry in _memberRooms)
            {
                if (!IsFollowed(entry.Key)) continue;
                if (entry.Value.LastSeenUtc < cutoff) continue;
                List<string> members;
                if (!grouped.TryGetValue(entry.Value.RoomId, out members))
                {
                    members = new List<string>();
                    grouped[entry.Value.RoomId] = members;
                }
                if (!members.Contains(entry.Key)) members.Add(entry.Key);
            }

            Dictionary<long, LiveRoom> rebuilt = new Dictionary<long, LiveRoom>();
            foreach (KeyValuePair<long, List<string>> entry in grouped)
            {
                LiveRoom room;
                if (!_rooms.TryGetValue(entry.Key, out room))
                {
                    room = new LiveRoom();
                    room.RoomId = entry.Key;
                    room.NextPollUtc = nowUtc;
                }
                room.Url = "https://live.bilibili.com/" + entry.Key.ToString(CultureInfo.InvariantCulture);
                room.Members = entry.Value;
                rebuilt[entry.Key] = room;
            }

            // Every room used by a followed member's schedule must be watched,
            // including a group room that is not any single member's home room.
            // Otherwise a scheduled event can have a live time but no room to
            // query, which showed "—" while the status column said "直播中".
            foreach (KeyValuePair<long, List<string>> entry in eventRooms)
            {
                LiveRoom room;
                if (!rebuilt.TryGetValue(entry.Key, out room))
                {
                    room = new LiveRoom();
                    room.RoomId = entry.Key;
                    room.NextPollUtc = nowUtc;
                    room.Url = "https://live.bilibili.com/" + entry.Key.ToString(CultureInfo.InvariantCulture);
                    room.Members = new List<string>();
                    rebuilt[entry.Key] = room;
                }
                for (int i = 0; i < entry.Value.Count; i++)
                {
                    if (!room.Members.Contains(entry.Value[i])) room.Members.Add(entry.Value[i]);
                }
            }

            // Custom rooms are watched regardless of the followed members and
            // do not need a calendar entry. Existing rooms keep their member
            // labels if the user also added the same room manually.
            for (int i = 0; i < _customRooms.Count; i++)
            {
                CustomRoom custom = _customRooms[i];
                LiveRoom room;
                if (!rebuilt.TryGetValue(custom.RoomId, out room))
                {
                    room = new LiveRoom();
                    room.RoomId = custom.RoomId;
                    room.NextPollUtc = nowUtc;
                    room.Url = "https://live.bilibili.com/" +
                        custom.RoomId.ToString(CultureInfo.InvariantCulture);
                    room.Members = new List<string>();
                    rebuilt[custom.RoomId] = room;
                }
                if (room.Members.Count == 0)
                {
                    room.Members.Add(string.IsNullOrEmpty(custom.Name)
                        ? "直播间 " + custom.RoomId.ToString(CultureInfo.InvariantCulture)
                        : custom.Name);
                }
            }

            _rooms.Clear();
            foreach (KeyValuePair<long, LiveRoom> entry in rebuilt) _rooms[entry.Key] = entry.Value;
            SaveRooms();

            StringBuilder summary = new StringBuilder();
            foreach (LiveRoom room in _rooms.Values)
            {
                summary.Append(room.RoomId.ToString(CultureInfo.InvariantCulture));
                if (room.Members.Count > 0)
                {
                    summary.Append('(');
                    summary.Append(string.Join("/", room.Members.ToArray()));
                    summary.Append(')');
                }
                summary.Append(' ');
            }
            string text = summary.ToString().Trim();
            if (text != _lastRoomSummary)
            {
                _lastRoomSummary = text;
                AppLog.Write("直播间监听：已学习 " +
                    _rooms.Count.ToString(CultureInfo.InvariantCulture) + " 个房间 " + text);
            }
        }

        public bool? IsLiveForEvent(LiveEvent item)
        {
            LiveRoom room = RoomForEvent(item);
            if (room == null || room.Info == null) return null;
            return room.Info.IsLive;
        }

        public LiveRoom RoomForEvent(LiveEvent item)
        {
            if (item == null) return null;
            long? roomId = RoomIdFromUrl(item.RoomUrl);
            if (roomId == null) return null;
            LiveRoom room;
            return _rooms.TryGetValue(roomId.Value, out room) ? room : null;
        }

        public bool IsNotified(LiveInfo info)
        {
            if (info == null) return false;
            string key = LiveKey(info.RoomId, info.LiveStartUtc);
            lock (_notifiedSync)
            {
                return _notified.ContainsKey(key);
            }
        }

        /// <summary>
        /// Starts a background poll of every due room. The callback runs on the
        /// worker thread; the caller must marshal Apply back to the UI thread.
        /// </summary>
        public void Tick(DateTime nowUtc, Action<List<LivePollOutcome>> onPolled)
        {
            if (!_enabled || _disposed || _polling || _rooms.Count == 0 || onPolled == null)
            {
                return;
            }
            List<LiveRoom> due = new List<LiveRoom>();
            foreach (LiveRoom room in _rooms.Values)
            {
                if (nowUtc >= room.NextPollUtc) due.Add(room);
            }
            if (due.Count == 0) return;

            for (int i = 0; i < due.Count; i++)
            {
                due[i].NextPollUtc = nowUtc.Add(Interval(due[i], nowUtc));
            }
            _polling = true;
            List<long> ids = new List<long>();
            for (int i = 0; i < due.Count; i++) ids.Add(due[i].RoomId);

            ThreadPool.QueueUserWorkItem(delegate
            {
                List<LivePollOutcome> outcomes = new List<LivePollOutcome>();
                for (int i = 0; i < ids.Count; i++)
                {
                    LiveFetchResult result = LiveApi.Fetch(_apiBase, ids[i]);
                    LivePollOutcome outcome = new LivePollOutcome();
                    outcome.RoomId = ids[i];
                    outcome.Info = result.Info;
                    outcome.Error = result.Error;
                    outcome.Blocked = result.Blocked;
                    outcomes.Add(outcome);
                }
                try { onPolled(outcomes); }
                catch (Exception ex) { AppLog.Error("直播间轮询回调失败", ex); }
            });
        }

        /// <summary>
        /// Applies poll results on the UI thread and returns the newly detected
        /// real broadcasts that deserve a notification.
        /// </summary>
        public List<LiveUpdate> Apply(IList<LivePollOutcome> outcomes, DateTime nowUtc)
        {
            _polling = false;
            List<LiveUpdate> updates = new List<LiveUpdate>();
            if (outcomes == null) return updates;
            bool notifiedChanged = false;

            for (int i = 0; i < outcomes.Count; i++)
            {
                LivePollOutcome outcome = outcomes[i];
                LiveRoom room;
                if (!_rooms.TryGetValue(outcome.RoomId, out room)) continue;

                if (outcome.Info == null)
                {
                    if (room.LastError != (outcome.Error ?? ""))
                    {
                        room.LastError = outcome.Error ?? "";
                        AppLog.Write("直播间状态获取失败 room=" +
                            outcome.RoomId.ToString(CultureInfo.InvariantCulture) + "：" +
                            (outcome.Error ?? "未知错误"));
                    }
                    room.NextPollUtc = nowUtc.Add(outcome.Blocked ? BlockedInterval : ErrorInterval);
                    continue;
                }

                LiveInfo info = outcome.Info;
                bool wasLive = room.Info != null && room.Info.IsLive;
                DateTime previousStart = room.Info == null ? DateTime.MinValue : room.Info.LiveStartUtc;
                room.Info = info;
                room.LastPollUtc = nowUtc;
                room.LastError = "";

                if (info.IsLive)
                {
                    bool recent = info.LiveStartUtc == DateTime.MinValue ||
                        nowUtc - info.LiveStartUtc <= RecentLiveWindow;
                    bool newStart = info.LiveStartUtc != previousStart;
                    string key = LiveKey(info.RoomId, info.LiveStartUtc);
                    if (recent && (!wasLive || newStart) && !IsNotifiedInternal(key))
                    {
                        LiveUpdate update = new LiveUpdate();
                        update.Room = room;
                        update.Info = info;
                        update.Scheduled = FindScheduled(room, info, nowUtc);
                        updates.Add(update);
                        MarkNotified(key, nowUtc);
                        notifiedChanged = true;
                    }
                    if (!wasLive)
                    {
                        AppLog.Write("检测到正式开播：room=" +
                            room.RoomId.ToString(CultureInfo.InvariantCulture) +
                            " live_time=" + info.LiveStartUtc.ToString("o", CultureInfo.InvariantCulture) +
                            " title=" + info.Title);
                    }
                }
                else
                {
                    if (wasLive)
                    {
                        AppLog.Write("直播间结束或轮播：room=" +
                            room.RoomId.ToString(CultureInfo.InvariantCulture) +
                            " live_status=" + info.LiveStatus.ToString(CultureInfo.InvariantCulture));
                    }
                    string unknown = room.RoomId.ToString(CultureInfo.InvariantCulture) + "|unknown";
                    lock (_notifiedSync)
                    {
                        if (_notified.Remove(unknown)) notifiedChanged = true;
                    }
                }
            }
            if (notifiedChanged) SaveNotified();
            return updates;
        }

        private LiveEvent FindScheduled(LiveRoom room, LiveInfo info, DateTime nowUtc)
        {
            DateTime reference = info.LiveStartUtc == DateTime.MinValue ? nowUtc : info.LiveStartUtc;
            LiveEvent nearPreceding = null;
            LiveEvent farPreceding = null;
            LiveEvent upcoming = null;
            for (int i = 0; i < _events.Count; i++)
            {
                LiveEvent item = _events[i];
                if (item.Kind != EventKind.Live || item.Cancelled) continue;
                long? roomId = RoomIdFromUrl(item.RoomUrl);
                if (roomId == null || roomId.Value != room.RoomId) continue;
                if (item.StartUtc < nowUtc.AddHours(-12) || item.StartUtc > nowUtc.AddHours(12)) continue;

                if (item.StartUtc <= reference)
                {
                    TimeSpan before = reference - item.StartUtc;
                    if (before <= TimeSpan.FromHours(2) &&
                        (nearPreceding == null || item.StartUtc > nearPreceding.StartUtc))
                    {
                        nearPreceding = item;
                    }
                    if (before <= TimeSpan.FromHours(4) &&
                        (farPreceding == null || item.StartUtc > farPreceding.StartUtc))
                    {
                        farPreceding = item;
                    }
                }
                else
                {
                    TimeSpan after = item.StartUtc - reference;
                    if (after <= TimeSpan.FromHours(6) &&
                        (upcoming == null || item.StartUtc < upcoming.StartUtc))
                    {
                        upcoming = item;
                    }
                }
            }
            // A stream that starts late belongs to the occurrence that just
            // passed; a stream that starts early belongs to the next one.
            return nearPreceding ?? upcoming ?? farPreceding;
        }

        private TimeSpan Interval(LiveRoom room, DateTime nowUtc)
        {
            TimeSpan poll = TimeSpan.FromSeconds(_pollSeconds);
            if (room.Info != null && room.Info.IsLive) return poll;
            bool near = false;
            bool watch = false;
            for (int i = 0; i < _events.Count; i++)
            {
                LiveEvent item = _events[i];
                if (item.Kind != EventKind.Live || item.Cancelled) continue;
                long? roomId = RoomIdFromUrl(item.RoomUrl);
                if (roomId == null || roomId.Value != room.RoomId) continue;
                TimeSpan delta = item.StartUtc - nowUtc;
                if (delta >= -NearWindow && delta <= NearWindow) near = true;
                else if (delta >= -NearWindow && delta <= WatchWindow) watch = true;
            }
            if (near) return TimeSpan.FromSeconds(Math.Min(45, _pollSeconds));
            if (watch) return TimeSpan.FromSeconds(Math.Min(120, _pollSeconds));
            return poll;
        }

        private bool IsFollowed(string member)
        {
            if (_followed.Count == 0) return true;
            return _followed.Contains(member);
        }

        private string LiveKey(long roomId, DateTime liveStartUtc)
        {
            string id = roomId.ToString(CultureInfo.InvariantCulture);
            if (liveStartUtc == DateTime.MinValue) return id + "|unknown";
            return id + "|" + liveStartUtc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);
        }

        private bool IsNotifiedInternal(string key)
        {
            lock (_notifiedSync) { return _notified.ContainsKey(key); }
        }

        private void MarkNotified(string key, DateTime nowUtc)
        {
            lock (_notifiedSync) { _notified[key] = nowUtc; }
        }

        private void LoadRooms()
        {
            try
            {
                if (!File.Exists(_roomsPath)) return;
                string[] lines = File.ReadAllLines(_roomsPath, Encoding.UTF8);
                DateTime cutoff = DateTime.UtcNow.AddDays(-90);
                for (int i = 0; i < lines.Length; i++)
                {
                    string[] parts = lines[i].Split('\t');
                    if (parts.Length < 3) continue;
                    long roomId;
                    DateTime seen;
                    if (!long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out roomId)) continue;
                    if (!DateTime.TryParse(parts[2], CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind, out seen)) continue;
                    if (seen.Kind != DateTimeKind.Utc) seen = seen.ToUniversalTime();
                    if (seen < cutoff) continue;
                    RoomBinding binding = new RoomBinding();
                    binding.RoomId = roomId;
                    binding.LastSeenUtc = seen;
                    _memberRooms[parts[0]] = binding;
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("读取直播间映射失败", ex);
            }
        }

        private void SeedKnownRooms()
        {
            DateTime now = DateTime.UtcNow;
            foreach (KeyValuePair<string, long> entry in KnownRooms)
            {
                if (_memberRooms.ContainsKey(entry.Key)) continue;
                RoomBinding binding = new RoomBinding();
                binding.RoomId = entry.Value;
                binding.LastSeenUtc = now;
                _memberRooms[entry.Key] = binding;
            }
        }

        private void SaveRooms()
        {
            try
            {
                StringBuilder builder = new StringBuilder();
                List<string> members = new List<string>(_memberRooms.Keys);
                members.Sort(StringComparer.Ordinal);
                for (int i = 0; i < members.Count; i++)
                {
                    RoomBinding binding = _memberRooms[members[i]];
                    builder.Append(members[i]).Append('\t');
                    builder.Append(binding.RoomId.ToString(CultureInfo.InvariantCulture)).Append('\t');
                    builder.Append(binding.LastSeenUtc.ToString("o", CultureInfo.InvariantCulture));
                    builder.Append('\n');
                }
                WriteAtomic(_roomsPath, builder.ToString());
            }
            catch (Exception ex)
            {
                AppLog.Error("保存直播间映射失败", ex);
            }
        }

        private void LoadNotified()
        {
            try
            {
                if (!File.Exists(_notifiedPath)) return;
                string[] lines = File.ReadAllLines(_notifiedPath, Encoding.UTF8);
                DateTime cutoff = DateTime.UtcNow.AddDays(-14);
                for (int i = 0; i < lines.Length; i++)
                {
                    int tab = lines[i].IndexOf('\t');
                    if (tab <= 0) continue;
                    DateTime at;
                    if (!DateTime.TryParse(lines[i].Substring(tab + 1), CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind, out at)) continue;
                    if (at < cutoff) continue;
                    _notified[lines[i].Substring(0, tab)] = at;
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("读取已提醒直播状态失败", ex);
            }
        }

        private void SaveNotified()
        {
            try
            {
                DateTime cutoff = DateTime.UtcNow.AddDays(-14);
                StringBuilder builder = new StringBuilder();
                lock (_notifiedSync)
                {
                    List<string> stale = new List<string>();
                    foreach (KeyValuePair<string, DateTime> entry in _notified)
                    {
                        if (entry.Value < cutoff) stale.Add(entry.Key);
                    }
                    for (int i = 0; i < stale.Count; i++) _notified.Remove(stale[i]);
                    foreach (KeyValuePair<string, DateTime> entry in _notified)
                    {
                        builder.Append(entry.Key).Append('\t');
                        builder.Append(entry.Value.ToString("o", CultureInfo.InvariantCulture));
                        builder.Append('\n');
                    }
                }
                WriteAtomic(_notifiedPath, builder.ToString());
            }
            catch (Exception ex)
            {
                AppLog.Error("保存已提醒直播状态失败", ex);
            }
        }

        private static void WriteAtomic(string path, string content)
        {
            string temp = path + ".tmp";
            File.WriteAllText(temp, content, new UTF8Encoding(false));
            if (File.Exists(path))
            {
                try { File.Replace(temp, path, null); }
                catch
                {
                    File.Copy(temp, path, true);
                    File.Delete(temp);
                }
            }
            else
            {
                File.Move(temp, path);
            }
        }

        public void Dispose()
        {
            _disposed = true;
        }
    }
}
