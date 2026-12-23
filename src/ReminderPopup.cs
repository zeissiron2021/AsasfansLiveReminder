using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace AsasfansLiveReminder
{
    /// <summary>
    /// A small topmost reminder used only when the shell reports that normal
    /// notifications are suppressed (Do Not Disturb, presentation mode or a
    /// full-screen game). It never takes focus and closes itself after the
    /// configured number of seconds.
    /// </summary>
    internal sealed class ReminderPopup : Form
    {
        private readonly string _url;
        private readonly Action _fallback;
        private readonly Timer _timer;
        private readonly float _scale;
        private bool _opened;

        public ReminderPopup(string title, string body, string url, Action fallback, int seconds)
        {
            _url = url;
            _fallback = fallback;
            seconds = AppConfig.ClampNotificationSeconds(seconds);

            // This window is created at runtime, so do the DPI arithmetic
            // explicitly instead of relying on designer AutoScaleDimensions.
            // Fonts are point-based and scale through GDI+; the pixel boxes
            // below must be scaled by the same factor or they clip/overlap at
            // 4K + 200%.
            AutoScaleMode = AutoScaleMode.None;
            // The user font-size setting zooms the popup too: geometry scales
            // with the DPI factor times the font factor, point sizes with the
            // font factor, so larger text never clips.
            float fs = UiScale.FontScale;
            _scale = ReadDpiScale() * fs;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            Size = new Size(S(390), S(150));
            BackColor = Color.FromArgb(36, 31, 37);
            Font = new Font("Microsoft YaHei UI", 9F * fs);
            DoubleBuffered = true;
            Cursor = Cursors.Hand;

            Panel accent = new Panel();
            accent.BackColor = Color.FromArgb(229, 24, 124);
            accent.Dock = DockStyle.Left;
            accent.Width = S(5);
            Controls.Add(accent);

            Label close = new Label();
            close.Text = "×";
            close.Font = new Font("Microsoft YaHei UI", 12F * fs, FontStyle.Bold);
            close.ForeColor = Color.FromArgb(180, 170, 180);
            close.AutoSize = false;
            close.Size = new Size(S(24), S(24));
            close.TextAlign = ContentAlignment.MiddleCenter;
            close.Location = new Point(S(360), S(5));
            close.Cursor = Cursors.Hand;
            close.Click += delegate { Close(); };
            Controls.Add(close);

            Label heading = new Label();
            heading.Text = title;
            heading.Font = new Font("Microsoft YaHei UI", 11F * fs, FontStyle.Bold);
            heading.ForeColor = Color.White;
            heading.AutoSize = false;
            heading.Location = new Point(S(22), S(13));
            heading.Size = new Size(S(330), S(24));
            heading.AutoEllipsis = true;
            heading.Cursor = Cursors.Hand;
            heading.Click += delegate { Open(); };
            Controls.Add(heading);

            Label detail = new Label();
            detail.Text = body;
            detail.Font = new Font("Microsoft YaHei UI", 9F * fs);
            detail.ForeColor = Color.FromArgb(226, 220, 226);
            detail.AutoSize = false;
            detail.Location = new Point(S(22), S(42));
            detail.Size = new Size(S(340), S(58));
            detail.AutoEllipsis = true;
            detail.Cursor = Cursors.Hand;
            detail.Click += delegate { Open(); };
            Controls.Add(detail);

            Label hint = new Label();
            hint.Text = string.IsNullOrEmpty(url)
                ? "点击打开日程 · " + seconds + " 秒后自动关闭"
                : "点击进入直播间 · " + seconds + " 秒后自动关闭";
            hint.Font = new Font("Microsoft YaHei UI", 8.5F * fs);
            hint.ForeColor = Color.FromArgb(240, 150, 190);
            hint.AutoSize = false;
            hint.Location = new Point(S(22), S(112));
            hint.Size = new Size(S(340), S(20));
            hint.Cursor = Cursors.Hand;
            hint.Click += delegate { Open(); };
            Controls.Add(hint);

            _timer = new Timer();
            _timer.Interval = seconds * 1000;
            _timer.Tick += delegate { Close(); };

            MouseEnter += delegate { RestartTimer(); };
            MouseLeave += delegate { RestartTimer(); };
            for (int i = 0; i < Controls.Count; i++)
            {
                Controls[i].MouseEnter += delegate { RestartTimer(); };
                Controls[i].MouseLeave += delegate { RestartTimer(); };
            }
        }

        private float ReadDpiScale()
        {
            float dpi = 96F;
            try
            {
                CreateControl();
                dpi = DeviceDpi;
            }
            catch
            {
                dpi = 96F;
            }
            if (dpi <= 96F)
            {
                try
                {
                    using (Graphics graphics = Graphics.FromHwnd(IntPtr.Zero))
                    {
                        dpi = graphics.DpiX;
                    }
                }
                catch
                {
                    dpi = 96F;
                }
            }
            if (dpi < 96F) dpi = 96F;
            if (dpi > 384F) dpi = 384F;
            return dpi / 96F;
        }

        private int S(int value)
        {
            return (int)Math.Round(value * _scale);
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
                return cp;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Screen screen = Screen.FromPoint(Cursor.Position);
            Rectangle area = screen.WorkingArea;
            int margin = S(24);
            Location = new Point(area.Right - Width - margin, area.Bottom - Height - margin);
            _timer.Start();
        }

        private void RestartTimer()
        {
            if (_timer == null) return;
            _timer.Stop();
            _timer.Start();
        }

        private void Open()
        {
            if (_opened) return;
            _opened = true;
            _timer.Stop();
            try
            {
                if (!string.IsNullOrEmpty(_url))
                {
                    ProcessStartInfo info = new ProcessStartInfo(_url);
                    info.UseShellExecute = true;
                    Process.Start(info);
                }
                else if (_fallback != null)
                {
                    _fallback();
                }
            }
            catch
            {
                // The tray app logs the failure for a notification click; here
                // the popup simply closes.
            }
            Close();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _timer != null) _timer.Dispose();
            base.Dispose(disposing);
        }
    }
}
