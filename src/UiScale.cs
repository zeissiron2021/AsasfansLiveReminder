using System;
using System.Drawing;
using System.Windows.Forms;

namespace AsasfansLiveReminder
{
    /// <summary>
    /// Runtime DPI scaling for the hand-built WinForms windows. AutoScaleMode
    /// alone is unreliable for forms created in code without designer
    /// AutoScaleDimensions, especially at 200% on a 4K display. We read the
    /// monitor DPI once and scale every fixed pixel box; fonts stay in points
    /// and are rendered at the same DPI by GDI+, so text and boxes keep their
    /// intended proportion.
    /// </summary>
    internal static class UiScale
    {
        /// <summary>User font-size factor (1.0 = 100%). Applied as a zoom: it
        /// scales both text and window geometry so nothing clips.</summary>
        public static float FontScale = 1F;

        public static void Apply(Form form)
        {
            if (form == null) return;
            form.AutoScaleMode = AutoScaleMode.None;
            form.CreateControl();
            float dpiScale = ReadScale(form);
            float fontScale = FontScale;
            if (fontScale < 0.5F) fontScale = 0.5F;
            if (fontScale > 3F) fontScale = 3F;
            float geo = dpiScale * fontScale;
            if (geo <= 1.01F && fontScale <= 1.01F) return;

            form.SuspendLayout();
            try
            {
                if (geo > 1.01F)
                {
                    form.ClientSize = ScaleSize(form.ClientSize, geo);
                    form.MinimumSize = ScaleSize(form.MinimumSize, geo);
                    form.Padding = ScalePadding(form.Padding, geo);
                    for (int i = 0; i < form.Controls.Count; i++)
                    {
                        ScaleControl(form.Controls[i], geo);
                    }
                }
                if (fontScale > 1.01F)
                {
                    ScaleFonts(form, fontScale);
                }
            }
            finally
            {
                form.ResumeLayout(true);
            }
        }

        private static void ScaleFonts(Control control, float fontScale)
        {
            if (control == null) return;
            ScaleFont(control, fontScale);
            for (int i = 0; i < control.Controls.Count; i++)
            {
                ScaleFonts(control.Controls[i], fontScale);
            }
        }

        private static void ScaleFont(Control control, float fontScale)
        {
            Font font = control.Font;
            if (font == null) return;
            control.Font = new Font(
                font.FontFamily,
                font.Size * fontScale,
                font.Style,
                font.Unit,
                font.GdiCharSet,
                font.GdiVerticalFont);
        }

        private static float ReadScale(Form form)
        {
            float dpi = 96F;
            try
            {
                dpi = form.DeviceDpi;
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

        private static void ScaleControl(Control control, float scale)
        {
            if (control == null) return;
            bool docked = control.Dock != DockStyle.None;
            if (!docked)
            {
                bool anchorRight = (control.Anchor & AnchorStyles.Right) != 0;
                bool anchorLeft = (control.Anchor & AnchorStyles.Left) != 0;
                bool anchorBottom = (control.Anchor & AnchorStyles.Bottom) != 0;
                bool anchorTop = (control.Anchor & AnchorStyles.Top) != 0;

                if (!anchorRight) control.Left = ScaleValue(control.Left, scale);
                if (!anchorBottom) control.Top = ScaleValue(control.Top, scale);
                // A left+right anchored control gets its width from the parent;
                // scaling it as well would push it off-screen after the form
                // grows. The same applies to top+bottom anchored heights.
                if (!(anchorLeft && anchorRight)) control.Width = ScaleValue(control.Width, scale);
                if (!(anchorTop && anchorBottom)) control.Height = ScaleValue(control.Height, scale);
            }

            control.Padding = ScalePadding(control.Padding, scale);
            control.Margin = ScalePadding(control.Margin, scale);
            if (control.MinimumSize != Size.Empty)
            {
                control.MinimumSize = ScaleSize(control.MinimumSize, scale);
            }
            if (control.MaximumSize != Size.Empty)
            {
                control.MaximumSize = ScaleSize(control.MaximumSize, scale);
            }

            ListView list = control as ListView;
            if (list != null)
            {
                for (int i = 0; i < list.Columns.Count; i++)
                {
                    list.Columns[i].Width = ScaleValue(list.Columns[i].Width, scale);
                }
            }
            CheckedListBox checkedList = control as CheckedListBox;
            if (checkedList != null)
            {
                checkedList.ColumnWidth = ScaleValue(checkedList.ColumnWidth, scale);
            }
            TableLayoutPanel table = control as TableLayoutPanel;
            if (table != null)
            {
                for (int i = 0; i < table.ColumnStyles.Count; i++)
                {
                    if (table.ColumnStyles[i].SizeType == SizeType.Absolute)
                    {
                        table.ColumnStyles[i].Width = table.ColumnStyles[i].Width * scale;
                    }
                }
                for (int i = 0; i < table.RowStyles.Count; i++)
                {
                    if (table.RowStyles[i].SizeType == SizeType.Absolute)
                    {
                        table.RowStyles[i].Height = table.RowStyles[i].Height * scale;
                    }
                }
            }

            for (int i = 0; i < control.Controls.Count; i++)
            {
                ScaleControl(control.Controls[i], scale);
            }
        }

        private static Point ScalePoint(Point value, float scale)
        {
            return new Point(ScaleValue(value.X, scale), ScaleValue(value.Y, scale));
        }

        private static Size ScaleSize(Size value, float scale)
        {
            if (value == Size.Empty) return value;
            return new Size(ScaleValue(value.Width, scale), ScaleValue(value.Height, scale));
        }

        private static Padding ScalePadding(Padding value, float scale)
        {
            return new Padding(
                ScaleValue(value.Left, scale),
                ScaleValue(value.Top, scale),
                ScaleValue(value.Right, scale),
                ScaleValue(value.Bottom, scale));
        }

        private static int ScaleValue(int value, float scale)
        {
            return (int)Math.Round(value * scale);
        }
    }
}
