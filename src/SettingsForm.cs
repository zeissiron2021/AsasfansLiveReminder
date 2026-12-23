using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace AsasfansLiveReminder
{
    internal sealed class SettingsForm : Form
    {
        private sealed class ComboItem
        {
            public int Value;
            public string Text;

            public override string ToString()
            {
                return Text;
            }
        }

        private sealed class ThemeItem
        {
            public string Key;
            public string Text;

            public override string ToString()
            {
                return Text;
            }
        }

        private readonly AppConfig _config;
        private readonly bool _firstRun;
        private readonly Action<int> _onTestNotification;
        private readonly ComboBox _lead;
        private readonly ComboBox _refresh;
        private readonly NumericUpDown _duration;
        private readonly ComboBox _livePoll;
        private readonly ComboBox _theme;
        private readonly ComboBox _fontScale;
        private readonly CheckedListBox _members;
        private readonly CheckBox _autostart;
        private readonly CheckBox _showOther;
        private readonly CheckBox _monitor;
        private AppConfig _result;

        public SettingsForm(AppConfig config, bool firstRun, bool networkPath,
            Action<int> onTestNotification)
        {
            _config = config;
            _firstRun = firstRun;
            _onTestNotification = onTestNotification;
            Text = firstRun ? "欢迎使用 Asasfans 开播提醒" : "设置 · Asasfans 开播提醒";
            ClientSize = new Size(540, 744);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Microsoft YaHei UI", 9F);
            BackColor = Theme.PanelBack;
            AutoScaleMode = AutoScaleMode.None;

            Label title = new Label();
            title.Text = firstRun ? "欢迎使用开播提醒" : "开播提醒设置";
            title.Font = new Font("Microsoft YaHei UI", 16F, FontStyle.Bold);
            title.ForeColor = Theme.Accent;
            title.AutoSize = true;
            title.Location = new Point(24, 18);
            Controls.Add(title);

            Label description = new Label();
            description.AutoSize = false;
            description.Size = new Size(492, 46);
            description.Location = new Point(26, 56);
            description.ForeColor = Theme.Muted;
            description.Text = firstRun
                ? "读取 asoul.love 的 A-SOUL 日程表，在计划开播和检测到正式推流时弹出右下角置顶提醒；点击提醒即可进入直播间。"
                : "提醒时间、关注成员、外观和启动方式都可以随时修改。";
            Controls.Add(description);

            Label leadLabel = new Label();
            leadLabel.Text = "开播前多久提醒";
            leadLabel.AutoSize = true;
            leadLabel.Location = new Point(28, 110);
            leadLabel.ForeColor = Theme.Text;
            Controls.Add(leadLabel);

            _lead = new ComboBox();
            _lead.DropDownStyle = ComboBoxStyle.DropDownList;
            _lead.Location = new Point(28, 132);
            _lead.Size = new Size(240, 26);
            for (int i = 0; i < AppConfig.LeadChoices.Length; i++)
            {
                int minutes = AppConfig.LeadChoices[i];
                _lead.Items.Add(new ComboItem
                {
                    Value = minutes,
                    Text = AppConfig.LeadLabel(minutes) + (minutes == 0 ? "（推荐）" : "")
                });
            }
            SelectCombo(_lead, _config.LeadMinutes);
            Controls.Add(_lead);

            GroupBox memberBox = new GroupBox();
            memberBox.Text = "关注成员";
            memberBox.Location = new Point(24, 176);
            memberBox.Size = new Size(492, 168);
            memberBox.ForeColor = Theme.Text;
            Controls.Add(memberBox);

            _members = new CheckedListBox();
            _members.CheckOnClick = true;
            _members.MultiColumn = true;
            _members.ColumnWidth = 222;
            _members.IntegralHeight = false;
            _members.BorderStyle = BorderStyle.FixedSingle;
            _members.Location = new Point(12, 24);
            _members.Size = new Size(466, 130);
            for (int i = 0; i < EventClassifier.AllMembers.Length; i++)
            {
                string name = EventClassifier.AllMembers[i];
                _members.Items.Add(name, _config.Members.Contains(name));
            }
            memberBox.Controls.Add(_members);

            _autostart = new CheckBox();
            _autostart.Text = "开机时自动启动（登录后驻留通知区域）";
            _autostart.AutoSize = true;
            _autostart.Location = new Point(28, 356);
            _autostart.ForeColor = Theme.Text;
            _autostart.Checked = _config.AutoStart;
            Controls.Add(_autostart);

            _showOther = new CheckBox();
            _showOther.Text = "在日程窗口中显示非直播活动（投稿、生日等）";
            _showOther.AutoSize = true;
            _showOther.Location = new Point(28, 382);
            _showOther.ForeColor = Theme.Text;
            _showOther.Checked = _config.ShowOther;
            Controls.Add(_showOther);

            _monitor = new CheckBox();
            _monitor.Text = "监听直播间，正式推流时提醒（推荐）";
            _monitor.AutoSize = true;
            _monitor.Location = new Point(28, 408);
            _monitor.ForeColor = Theme.Text;
            _monitor.Checked = _config.MonitorLive;
            Controls.Add(_monitor);

            Label refreshLabel = new Label();
            refreshLabel.Text = "自动刷新日程的间隔";
            refreshLabel.AutoSize = true;
            refreshLabel.Location = new Point(28, 444);
            refreshLabel.ForeColor = Theme.Text;
            Controls.Add(refreshLabel);

            _refresh = new ComboBox();
            _refresh.DropDownStyle = ComboBoxStyle.DropDownList;
            _refresh.Location = new Point(28, 466);
            _refresh.Size = new Size(160, 26);
            for (int i = 0; i < AppConfig.RefreshChoices.Length; i++)
            {
                int minutes = AppConfig.RefreshChoices[i];
                _refresh.Items.Add(new ComboItem
                {
                    Value = minutes,
                    Text = AppConfig.RefreshLabel(minutes)
                });
            }
            SelectCombo(_refresh, _config.RefreshMinutes);
            Controls.Add(_refresh);

            Label durationLabel = new Label();
            durationLabel.Text = "置顶提醒持续（秒）";
            durationLabel.AutoSize = true;
            durationLabel.Location = new Point(220, 444);
            durationLabel.ForeColor = Theme.Text;
            Controls.Add(durationLabel);

            _duration = new NumericUpDown();
            _duration.Minimum = 5;
            _duration.Maximum = 300;
            _duration.Increment = 5;
            _duration.Value = AppConfig.ClampNotificationSeconds(_config.NotificationSeconds);
            _duration.Location = new Point(220, 466);
            _duration.Size = new Size(90, 26);
            Controls.Add(_duration);

            Label livePollLabel = new Label();
            livePollLabel.Text = "开播检查间隔";
            livePollLabel.AutoSize = true;
            livePollLabel.Location = new Point(330, 444);
            livePollLabel.ForeColor = Theme.Text;
            Controls.Add(livePollLabel);

            _livePoll = new ComboBox();
            _livePoll.DropDownStyle = ComboBoxStyle.DropDownList;
            _livePoll.Location = new Point(330, 466);
            _livePoll.Size = new Size(150, 26);
            for (int i = 0; i < AppConfig.LivePollChoices.Length; i++)
            {
                int seconds = AppConfig.LivePollChoices[i];
                _livePoll.Items.Add(new ComboItem
                {
                    Value = seconds,
                    Text = LivePollLabel(seconds)
                });
            }
            SelectCombo(_livePoll, _config.LivePollSeconds);
            Controls.Add(_livePoll);

            Label themeLabel = new Label();
            themeLabel.Text = "外观主题";
            themeLabel.AutoSize = true;
            themeLabel.Location = new Point(28, 506);
            themeLabel.ForeColor = Theme.Text;
            Controls.Add(themeLabel);

            _theme = new ComboBox();
            _theme.DropDownStyle = ComboBoxStyle.DropDownList;
            _theme.Location = new Point(28, 528);
            _theme.Size = new Size(240, 26);
            _theme.Items.Add(new ThemeItem { Key = "system", Text = "跟随系统" });
            _theme.Items.Add(new ThemeItem { Key = "light", Text = "浅色" });
            _theme.Items.Add(new ThemeItem { Key = "dark", Text = "深色" });
            SelectTheme(_theme, _config.Theme);
            Controls.Add(_theme);

            Label fontLabel = new Label();
            fontLabel.Text = "字体大小";
            fontLabel.AutoSize = true;
            fontLabel.Location = new Point(300, 506);
            fontLabel.ForeColor = Theme.Text;
            Controls.Add(fontLabel);

            _fontScale = new ComboBox();
            _fontScale.DropDownStyle = ComboBoxStyle.DropDownList;
            _fontScale.Location = new Point(300, 528);
            _fontScale.Size = new Size(160, 26);
            for (int i = 0; i < AppConfig.FontScaleChoices.Length; i++)
            {
                int percent = AppConfig.FontScaleChoices[i];
                _fontScale.Items.Add(new ComboItem { Value = percent, Text = percent + "%" });
            }
            SelectCombo(_fontScale, AppConfig.ClampFontScale(_config.FontScale));
            Controls.Add(_fontScale);

            Label note = new Label();
            note.AutoSize = false;
            note.Location = new Point(28, 570);
            note.Size = new Size(486, 54);
            note.ForeColor = networkPath ? Theme.Warning : Theme.Muted;
            note.Text = networkPath
                ? "注意：程序位于网络驱动器。开机自启时盘符可能尚未就绪，建议把整个文件夹复制到本地磁盘后再开启自启。"
                : "日程来源：https://asoul.love/calendar.ics\n只读取公开日程，不登录账号，也不会上传任何数据。";
            Controls.Add(note);

            Button test = MakeButton("测试通知", 120, false);
            test.Location = new Point(28, 670);
            test.Enabled = _onTestNotification != null;
            test.Click += delegate
            {
                if (_onTestNotification != null) _onTestNotification((int)_duration.Value);
            };
            Controls.Add(test);

            Button save = MakeButton(_firstRun ? "保存并开始" : "保存", 108, true);
            save.Location = new Point(316, 670);
            save.Click += delegate { SaveAndClose(); };
            Controls.Add(save);

            Button cancel = MakeButton("取消", 84, false);
            cancel.Location = new Point(432, 670);
            cancel.Click += delegate
            {
                DialogResult = DialogResult.Cancel;
                Close();
            };
            Controls.Add(cancel);

            AcceptButton = save;
            CancelButton = cancel;
            UiScale.Apply(this);
        }

        public AppConfig Result
        {
            get { return _result; }
        }

        private static void SelectCombo(ComboBox combo, int value)
        {
            for (int i = 0; i < combo.Items.Count; i++)
            {
                ComboItem item = combo.Items[i] as ComboItem;
                if (item != null && item.Value == value)
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
            if (combo.Items.Count > 0) combo.SelectedIndex = 0;
        }

        private static void SelectTheme(ComboBox combo, string key)
        {
            for (int i = 0; i < combo.Items.Count; i++)
            {
                ThemeItem item = combo.Items[i] as ThemeItem;
                if (item != null && item.Key == key)
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
            if (combo.Items.Count > 0) combo.SelectedIndex = 0;
        }

        private static string LivePollLabel(int seconds)
        {
            if (seconds < 60) return seconds + " 秒";
            return (seconds / 60) + " 分钟";
        }

        private static Button MakeButton(string text, int width, bool primary)
        {
            Button button = new Button();
            button.Text = text;
            button.Size = new Size(width, 34);
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.UseVisualStyleBackColor = false;
            button.BackColor = primary ? Theme.Accent : Theme.ButtonSecondaryBack;
            button.ForeColor = primary ? Color.White : Theme.ButtonSecondaryText;
            button.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
            button.Cursor = Cursors.Hand;
            return button;
        }

        private void SaveAndClose()
        {
            List<string> members = new List<string>();
            for (int i = 0; i < _members.CheckedItems.Count; i++)
            {
                string name = _members.CheckedItems[i] as string;
                if (!string.IsNullOrEmpty(name)) members.Add(name);
            }
            if (members.Count == 0)
            {
                MessageBox.Show(
                    "请至少关注一位成员，否则不会弹出开播提醒。",
                    "Asasfans 开播提醒",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }
            members.Sort(delegate(string a, string b)
            {
                return Array.IndexOf(EventClassifier.AllMembers, a)
                    .CompareTo(Array.IndexOf(EventClassifier.AllMembers, b));
            });

            ComboItem lead = _lead.SelectedItem as ComboItem;
            ComboItem refresh = _refresh.SelectedItem as ComboItem;
            ComboItem livePoll = _livePoll.SelectedItem as ComboItem;
            ComboItem font = _fontScale.SelectedItem as ComboItem;
            ThemeItem theme = _theme.SelectedItem as ThemeItem;
            _config.LeadMinutes = lead == null ? 0 : lead.Value;
            _config.RefreshMinutes = refresh == null ? 20 : refresh.Value;
            _config.LivePollSeconds = livePoll == null ? 60 : livePoll.Value;
            _config.NotificationSeconds = AppConfig.ClampNotificationSeconds((int)_duration.Value);
            _config.FontScale = font == null ? 100 : AppConfig.ClampFontScale(font.Value);
            _config.Theme = theme == null ? "light" : theme.Key;
            _config.Members = members;
            _config.AutoStart = _autostart.Checked;
            _config.ShowOther = _showOther.Checked;
            _config.MonitorLive = _monitor.Checked;
            _config.FirstRun = false;
            _result = _config;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}