using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace AsasfansLiveReminder
{
    internal sealed class ScheduleForm : Form
    {
        /// <summary>Per-row paint data. Separator rows carry text only; event
        /// rows carry the event plus the semantic foreground color so dark mode
        /// and owner-draw stay in sync.</summary>
        private sealed class RowInfo
        {
            public LiveEvent Event;
            public string SeparatorText;
            public Color Fore;
        }

        private readonly TrayApp _app;
        private readonly ListView _list;
        private readonly Label _subtitle;
        private readonly Label _count;
        private readonly Label _next;
        private readonly Button _refresh;
        private bool _exit;

        public ScheduleForm(TrayApp app)
        {
            _app = app;
            Text = "Asasfans 开播提醒";
            Icon = app.AppIcon;
            ClientSize = new Size(880, 600);
            MinimumSize = new Size(720, 420);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft YaHei UI", 9F);
            BackColor = Theme.FormBack;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;

            TableLayoutPanel layout = new TableLayoutPanel();
            layout.Dock = DockStyle.Fill;
            layout.ColumnCount = 1;
            layout.RowCount = 3;
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 96F));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 68F));
            Controls.Add(layout);

            Panel header = new Panel();
            header.Dock = DockStyle.Fill;
            header.BackColor = Theme.PanelBack;
            header.Margin = Padding.Empty;
            header.Padding = new Padding(24, 16, 24, 8);
            layout.Controls.Add(header, 0, 0);

            Label title = new Label();
            title.Text = "开播日程";
            title.Font = new Font("Microsoft YaHei UI", 19F, FontStyle.Bold);
            title.ForeColor = Theme.Accent;
            title.AutoSize = true;
            title.Location = new Point(24, 14);
            header.Controls.Add(title);

            _subtitle = new Label();
            _subtitle.AutoSize = false;
            _subtitle.Location = new Point(26, 54);
            _subtitle.Size = new Size(600, 22);
            _subtitle.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _subtitle.ForeColor = Theme.Muted;
            _subtitle.Text = "正在获取日程…";
            header.Controls.Add(_subtitle);

            _count = new Label();
            _count.AutoSize = false;
            _count.Size = new Size(180, 24);
            _count.Location = new Point(676, 22);
            _count.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _count.TextAlign = ContentAlignment.MiddleRight;
            _count.ForeColor = Theme.Muted;
            header.Controls.Add(_count);

            _list = new ListView();
            _list.Dock = DockStyle.Fill;
            _list.View = View.Details;
            _list.FullRowSelect = true;
            _list.HideSelection = false;
            _list.MultiSelect = false;
            _list.ShowItemToolTips = true;
            _list.BorderStyle = BorderStyle.None;
            _list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            _list.BackColor = Theme.ListBack;
            _list.ForeColor = Theme.Text;
            _list.OwnerDraw = true;
            _list.DrawItem += List_DrawItem;
            _list.DrawColumnHeader += List_DrawColumnHeader;
            _list.Margin = new Padding(20, 4, 20, 4);
            _list.Columns.Add("时间", 80, HorizontalAlignment.Left);
            _list.Columns.Add("成员", 140, HorizontalAlignment.Left);
            _list.Columns.Add("日程", 410, HorizontalAlignment.Left);
            _list.Columns.Add("直播间", 88, HorizontalAlignment.Center);
            _list.Columns.Add("状态", 118, HorizontalAlignment.Right);
            _list.DoubleClick += delegate { OpenSelected(); };
            _list.MouseDown += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Right) return;
                ListViewItem item = _list.GetItemAt(e.X, e.Y);
                if (item != null) item.Selected = true;
            };
            _list.Resize += delegate
            {
                if (_list.Columns.Count < 5) return;
                int fixedWidth = _list.Columns[0].Width + _list.Columns[1].Width +
                    _list.Columns[3].Width + _list.Columns[4].Width;
                int width = _list.ClientSize.Width - fixedWidth - 8;
                if (width > 160) _list.Columns[2].Width = width;
            };
            ContextMenuStrip context = new ContextMenuStrip();
            context.Items.Add("进入直播间", null, delegate { OpenSelected(); });
            context.Items.Add("复制日程信息", null, delegate { CopySelected(); });
            _list.ContextMenuStrip = context;
            layout.Controls.Add(_list, 0, 1);

            Panel footer = new Panel();
            footer.Dock = DockStyle.Fill;
            footer.BackColor = Theme.PanelBack;
            footer.Margin = Padding.Empty;
            footer.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen pen = new Pen(Theme.Line))
                {
                    e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
                }
            };
            layout.Controls.Add(footer, 0, 2);

            _next = new Label();
            _next.AutoSize = false;
            _next.Location = new Point(24, 22);
            _next.Size = new Size(430, 24);
            _next.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            _next.ForeColor = Theme.Text;
            _next.Text = "正在计算下次提醒…";
            footer.Controls.Add(_next);

            _refresh = MakeButton("立即刷新", 100, true);
            _refresh.Location = new Point(756, 18);
            _refresh.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _refresh.Click += delegate { _app.RequestRefresh(true); };
            footer.Controls.Add(_refresh);

            Button settings = MakeButton("设置", 72, false);
            settings.Location = new Point(676, 18);
            settings.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            settings.Click += delegate { _app.ShowSettings(false); };
            footer.Controls.Add(settings);

            Button hide = MakeButton("隐藏", 72, false);
            hide.Location = new Point(596, 18);
            hide.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            hide.Click += delegate { Hide(); };
            footer.Controls.Add(hide);

            UiScale.Apply(this);
        }

        private static Button MakeButton(string text, int width, bool primary)
        {
            Button button = new Button();
            button.Text = text;
            button.Size = new Size(width, 32);
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.UseVisualStyleBackColor = false;
            button.BackColor = primary ? Theme.Accent : Theme.ButtonSecondaryBack;
            button.ForeColor = primary ? Color.White : Theme.ButtonSecondaryText;
            button.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
            button.Cursor = Cursors.Hand;
            return button;
        }

        public void SetBusy(bool busy)
        {
            if (IsDisposed) return;
            _refresh.Enabled = !busy;
            _refresh.Text = busy ? "刷新中…" : "立即刷新";
        }

        public void UpdateView()
        {
            if (IsDisposed || _list == null) return;
            FeedSnapshot snapshot = _app.Snapshot;
            if (snapshot == null)
            {
                _subtitle.Text = "还没有获取到日程 · 点“立即刷新”重试";
            }
            else if (!string.IsNullOrEmpty(snapshot.Error))
            {
                _subtitle.Text = "更新失败，正在使用缓存 · " + TimeText(snapshot.FetchedAtUtc);
            }
            else if (snapshot.Stale)
            {
                _subtitle.Text = "正在使用上次缓存 · 更新于 " + TimeText(snapshot.FetchedAtUtc);
            }
            else
            {
                _subtitle.Text = "数据来自 asoul.love 日程表 · 全部直播日程（含已结束）· 更新于 " + TimeText(snapshot.FetchedAtUtc);
            }

            _list.BeginUpdate();
            try
            {
                _list.Items.Clear();
                _list.Groups.Clear();

                DateTime today = TimeUtil.ShanghaiDate(DateTime.UtcNow);
                SortedDictionary<DateTime, List<LiveEvent>> days =
                    new SortedDictionary<DateTime, List<LiveEvent>>();
                if (snapshot != null && snapshot.Events != null)
                {
                    for (int i = 0; i < snapshot.Events.Count; i++)
                    {
                        LiveEvent item = snapshot.Events[i];
                        if (item == null) continue;
                        if (!_app.Config.ShowOther && item.Kind != EventKind.Live) continue;
                        DateTime day = TimeUtil.ShanghaiDate(item.StartUtc);
                        List<LiveEvent> list;
                        if (!days.TryGetValue(day, out list))
                        {
                            list = new List<LiveEvent>();
                            days[day] = list;
                        }
                        list.Add(item);
                    }
                }

                // Today first, then future dates, then past dates. Nothing is
                // capped to today/tomorrow/the day after; the feed can contain
                // a whole week or more.
                List<DateTime> ordered = new List<DateTime>();
                List<DateTime> past = new List<DateTime>();
                foreach (DateTime day in days.Keys)
                {
                    if (day >= today) ordered.Add(day);
                    else past.Add(day);
                }
                past.Reverse();
                ordered.AddRange(past);

                int rows = 0;
                for (int d = 0; d < ordered.Count; d++)
                {
                    DateTime day = ordered[d];
                    List<LiveEvent> dayEvents = days[day];
                    dayEvents.Sort(delegate(LiveEvent a, LiveEvent b)
                    {
                        int time = a.StartUtc.CompareTo(b.StartUtc);
                        return time != 0 ? time : string.CompareOrdinal(a.Title, b.Title);
                    });

                    int offset = (int)(day - today).TotalDays;
                    string prefix = offset == 0 ? "今天"
                        : offset == 1 ? "明天"
                        : offset == 2 ? "后天"
                        : offset == -1 ? "昨天"
                        : offset == -2 ? "前天"
                        : "";
                    string groupText = (prefix.Length == 0 ? "" : prefix + " · ") +
                        TimeUtil.DayLabel(day) + " " + TimeUtil.WeekdayLabel(day);
                    ListViewGroup group = new ListViewGroup(groupText);
                    _list.Groups.Add(group);
                    for (int i = 0; i < dayEvents.Count; i++)
                    {
                        LiveEvent item = dayEvents[i];
                        string time = item.AllDay ? "全天" : TimeUtil.HHmm(item.StartUtc);
                        string members = item.Members.Count == 0
                            ? "—"
                            : string.Join("、", item.Members.ToArray());
                        ListViewItem row = new ListViewItem(
                            new[]
                            {
                                time,
                                members,
                                item.Title,
                                _app.LiveRoomStatusText(item),
                                ReminderPlanner.Status(item, DateTime.UtcNow)
                            },
                            group);
                        row.Tag = new RowInfo { Event = item, Fore = Theme.Text };
                        row.ToolTipText = TooltipFor(item);
                        _list.Items.Add(row);
                        rows++;
                    }
                }

                if (rows == 0)
                {
                    ListViewItem empty = new ListViewItem(new[]
                    {
                        "—", "—", "暂无日程，点“立即刷新”重新获取", "—", "—"
                    });
                    empty.Tag = new RowInfo { Fore = Theme.Muted };
                    _list.Items.Add(empty);
                    _count.Text = "共 0 场";
                }
                else
                {
                    _count.Text = "共 " + rows.ToString(CultureInfo.InvariantCulture) +
                        " 场 · " + ordered.Count.ToString(CultureInfo.InvariantCulture) + " 天";
                }
                RefreshStatuses();
            }
            finally
            {
                _list.EndUpdate();
            }
        }

        public void RefreshStatuses()
        {
            if (IsDisposed) return;
            DateTime now = DateTime.UtcNow;
            for (int i = 0; i < _list.Items.Count; i++)
            {
                ListViewItem row = _list.Items[i];
                RowInfo info = row.Tag as RowInfo;
                if (info == null || info.Event == null) continue;
                LiveEvent item = info.Event;
                bool? live = _app.LiveStateFor(item);
                string roomStatus = _app.LiveRoomStatusText(item);
                if (row.SubItems.Count > 3 && row.SubItems[3].Text != roomStatus)
                {
                    row.SubItems[3].Text = roomStatus;
                }
                string status;
                if (live == true)
                {
                    status = "直播中";
                }
                else if (live == false && now >= item.StartUtc && now < item.EndUtc)
                {
                    status = "未开播";
                }
                else
                {
                    status = ReminderPlanner.Status(item, now);
                }
                if (row.SubItems.Count > 4 && row.SubItems[4].Text != status)
                {
                    row.SubItems[4].Text = status;
                }
                Color color;
                if (item.Cancelled || now >= item.EndUtc)
                {
                    color = Theme.Muted;
                }
                else if (live == true || (live == null && now >= item.StartUtc))
                {
                    color = Theme.Accent;
                }
                else
                {
                    color = Theme.Text;
                }
                info.Fore = color;
            }
            _list.Invalidate();

            if (_app.IsPaused)
            {
                _next.Text = "开播提醒已暂停 · 右键托盘图标可继续";
            }
            else
            {
                Reminder next = ReminderPlanner.Next(_app.Plan, _app.Fired, DateTime.UtcNow);
                _next.Text = ReminderPlanner.DescribeNext(next, DateTime.UtcNow);
            }
            _refresh.Enabled = !_app.IsFetching;
            _refresh.Text = _app.IsFetching ? "刷新中…" : "立即刷新";
        }

        private void List_DrawColumnHeader(object sender, DrawListViewColumnHeaderEventArgs e)
        {
            using (SolidBrush brush = new SolidBrush(Theme.PanelBack))
            {
                e.Graphics.FillRectangle(brush, e.Bounds);
            }
            TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis;
            if (e.Header.TextAlign == HorizontalAlignment.Center)
            {
                flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.EndEllipsis;
            }
            else if (e.Header.TextAlign == HorizontalAlignment.Right)
            {
                flags = TextFormatFlags.Right | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.EndEllipsis;
            }
            TextRenderer.DrawText(e.Graphics, e.Header.Text, _list.Font, e.Bounds, Theme.Muted, flags);
            using (Pen pen = new Pen(Theme.Line))
            {
                e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            }
        }

        private void List_DrawItem(object sender, DrawListViewItemEventArgs e)
        {
            ListViewItem item = e.Item;
            RowInfo info = item.Tag as RowInfo;
            bool separator = info != null && info.SeparatorText != null;
            Rectangle full = new Rectangle(0, e.Bounds.Y, _list.ClientSize.Width, e.Bounds.Height);

            Color back;
            if (item.Selected) back = Theme.SelectionBack;
            else if (separator) back = Theme.SeparatorBack;
            else back = Theme.ListBack;
            using (SolidBrush brush = new SolidBrush(back))
            {
                e.Graphics.FillRectangle(brush, full);
            }

            if (separator)
            {
                TextRenderer.DrawText(e.Graphics, info.SeparatorText, _list.Font,
                    new Point(8, e.Bounds.Y), Theme.SeparatorText,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                return;
            }

            Color fore = item.Selected ? Theme.SelectionText : (info != null ? info.Fore : Theme.Text);
            int x = 0;
            for (int c = 0; c < _list.Columns.Count; c++)
            {
                int width = _list.Columns[c].Width;
                string text = c < item.SubItems.Count ? item.SubItems[c].Text : "";
                TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.EndEllipsis;
                if (_list.Columns[c].TextAlign == HorizontalAlignment.Center)
                {
                    flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                        TextFormatFlags.EndEllipsis;
                }
                else if (_list.Columns[c].TextAlign == HorizontalAlignment.Right)
                {
                    flags = TextFormatFlags.Right | TextFormatFlags.VerticalCenter |
                        TextFormatFlags.EndEllipsis;
                }
                Rectangle cell = new Rectangle(x + 4, e.Bounds.Y, width - 8, e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, text, _list.Font, cell, fore, flags);
                x += width;
            }
        }

        private static string TimeText(DateTime utc)
        {
            DateTime shanghai = TimeUtil.ShanghaiTime(utc);
            DateTime now = TimeUtil.ShanghaiTime(DateTime.UtcNow);
            if (shanghai.Year == now.Year && shanghai.Month == now.Month && shanghai.Day == now.Day)
            {
                return shanghai.ToString("HH:mm", CultureInfo.InvariantCulture);
            }
            return shanghai.ToString("M 月 d 日 HH:mm", CultureInfo.InvariantCulture);
        }

        private static string TooltipFor(LiveEvent item)
        {
            string text = item.Description;
            if (!string.IsNullOrEmpty(item.RoomUrl))
            {
                text += (text.Length == 0 ? "" : "\n") + "直播间：" + item.RoomUrl;
            }
            if (text.Length > 700) text = text.Substring(0, 697) + "…";
            return text;
        }

        private void OpenSelected()
        {
            if (_list.SelectedItems.Count == 0) return;
            RowInfo info = _list.SelectedItems[0].Tag as RowInfo;
            LiveEvent item = info == null ? null : info.Event;
            if (item != null) _app.OpenEvent(item);
        }

        private void CopySelected()
        {
            if (_list.SelectedItems.Count == 0) return;
            RowInfo info = _list.SelectedItems[0].Tag as RowInfo;
            LiveEvent item = info == null ? null : info.Event;
            if (item == null) return;
            string text = TimeUtil.HHmm(item.StartUtc) + " " +
                (item.Members.Count == 0 ? "" : string.Join("、", item.Members.ToArray()) + " ") +
                item.Title;
            if (!string.IsNullOrEmpty(item.RoomUrl)) text += " " + item.RoomUrl;
            try { Clipboard.SetText(text); }
            catch { }
        }

        public void CloseForExit()
        {
            _exit = true;
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_exit && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            UpdateView();
        }
    }
}