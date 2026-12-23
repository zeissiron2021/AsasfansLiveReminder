using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace AsasfansLiveReminder
{
    /// <summary>
    /// Lets the user watch extra Bilibili rooms that are not in the calendar
    /// (for example their own channel). One room per line.
    /// </summary>
    internal sealed class CustomRoomsForm : Form
    {
        private readonly TextBox _rooms;
        private readonly Label _error;
        private List<string> _result;

        public CustomRoomsForm(IList<string> specs)
        {
            Text = "自定义直播间 · Asasfans 开播提醒";
            ClientSize = new Size(500, 360);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Microsoft YaHei UI", 9F);
            BackColor = Theme.PanelBack;
            AutoScaleMode = AutoScaleMode.None;

            Label title = new Label();
            title.Text = "自定义直播间";
            title.Font = new Font("Microsoft YaHei UI", 16F, FontStyle.Bold);
            title.ForeColor = Theme.Accent;
            title.AutoSize = true;
            title.Location = new Point(24, 18);
            Controls.Add(title);

            Label description = new Label();
            description.AutoSize = false;
            description.Location = new Point(26, 52);
            description.Size = new Size(448, 24);
            description.ForeColor = Theme.Muted;
            description.Text = "每行一个房间；这些房间不需要出现在日程里，也会被监听。";
            Controls.Add(description);

            _rooms = new TextBox();
            _rooms.Multiline = true;
            _rooms.ScrollBars = ScrollBars.Vertical;
            _rooms.AcceptsReturn = true;
            _rooms.WordWrap = false;
            _rooms.Location = new Point(26, 80);
            _rooms.Size = new Size(448, 138);
            _rooms.Font = new Font("Consolas", 9.5F);
            _rooms.BackColor = Theme.ListBack;
            _rooms.ForeColor = Theme.Text;
            if (specs != null && specs.Count > 0)
            {
                _rooms.Lines = ToLines(specs);
            }
            Controls.Add(_rooms);

            Label hint = new Label();
            hint.AutoSize = false;
            hint.Location = new Point(26, 226);
            hint.Size = new Size(448, 40);
            hint.ForeColor = Theme.Muted;
            hint.Text = "支持：123456789    https://live.bilibili.com/123456789    我的直播间=123456789\r\n保存后立即生效；没有日程的房间开播时也会提醒。";
            Controls.Add(hint);

            _error = new Label();
            _error.AutoSize = false;
            _error.Location = new Point(26, 270);
            _error.Size = new Size(448, 20);
            _error.ForeColor = Theme.Error;
            Controls.Add(_error);

            Button save = MakeButton("保存", 108, true);
            save.Location = new Point(256, 306);
            save.Click += delegate { SaveAndClose(); };
            Controls.Add(save);

            Button cancel = MakeButton("取消", 84, false);
            cancel.Location = new Point(376, 306);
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

        public List<string> Result
        {
            get { return _result; }
        }

        private static string[] ToLines(IList<string> specs)
        {
            string[] lines = new string[specs.Count];
            for (int i = 0; i < specs.Count; i++) lines[i] = specs[i];
            return lines;
        }

        private void SaveAndClose()
        {
            List<string> result = new List<string>();
            HashSet<long> seen = new HashSet<long>();
            for (int i = 0; i < _rooms.Lines.Length; i++)
            {
                string line = _rooms.Lines[i].Trim();
                if (line.Length == 0) continue;
                string name;
                long roomId;
                if (!LiveMonitor.TryParseCustomRoom(line, out name, out roomId))
                {
                    ShowError("第 " + (i + 1) + " 行无法识别，请填房间号或直播间链接。");
                    return;
                }
                if (!seen.Add(roomId))
                {
                    ShowError("第 " + (i + 1) + " 行的房间号 " +
                        roomId.ToString(CultureInfo.InvariantCulture) + " 重复了。");
                    return;
                }
                result.Add(string.IsNullOrEmpty(name)
                    ? roomId.ToString(CultureInfo.InvariantCulture)
                    : name + "=" + roomId.ToString(CultureInfo.InvariantCulture));
            }

            _result = result;
            DialogResult = DialogResult.OK;
            Close();
        }

        private void ShowError(string message)
        {
            _error.Text = message;
            _rooms.Focus();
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
    }
}
