using System;
using System.Drawing;
using System.Globalization;
using Microsoft.Win32;

namespace AsasfansLiveReminder
{
    /// <summary>
    /// Resolved palette for the hand-built WinForms windows. Light keeps the
    /// original look; Dark provides readable contrast on dark shells. The
    /// schedule window owner-draws its event rows and column headers so they
    /// stay legible in dark mode. Date grouping uses native ListViewGroup for
    /// correct layout; WinForms cannot repaint group headers, so in dark mode
    /// the date headers keep the system (light) style. (The old separator-row
    /// code path below is dead: SeparatorText is never set since 1.2.3.)
    /// </summary>
    internal static class Theme
    {
        public enum Mode
        {
            Light,
            Dark,
            System
        }

        private static Mode _mode = Mode.Light;

        public static void SetMode(Mode mode)
        {
            _mode = mode;
        }

        public static bool IsDark
        {
            get { return Resolve() == Mode.Dark; }
        }

        private static Mode Resolve()
        {
            if (_mode != Mode.System) return _mode;
            return ReadSystemDark() ? Mode.Dark : Mode.Light;
        }

        private static bool ReadSystemDark()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (key == null) return false;
                    object value = key.GetValue("AppsUseLightTheme");
                    if (value == null) return false;
                    return Convert.ToInt32(value, CultureInfo.InvariantCulture) == 0;
                }
            }
            catch
            {
                return false;
            }
        }

        public static string ToKey(Mode mode)
        {
            switch (mode)
            {
                case Mode.Dark: return "dark";
                case Mode.System: return "system";
                default: return "light";
            }
        }

        public static Mode Parse(string value)
        {
            if (string.IsNullOrEmpty(value)) return Mode.Light;
            string v = value.Trim().ToLowerInvariant();
            if (v == "dark") return Mode.Dark;
            if (v == "system") return Mode.System;
            return Mode.Light;
        }

        // ---- palette -------------------------------------------------------
        public static Color FormBack
        {
            get { return IsDark ? D(24, 21, 24) : L(250, 247, 249); }
        }

        public static Color PanelBack
        {
            get { return IsDark ? D(36, 31, 37) : Color.White; }
        }

        public static Color ListBack
        {
            get { return IsDark ? D(30, 26, 30) : Color.White; }
        }

        public static Color Text
        {
            get { return IsDark ? D(235, 230, 235) : L(43, 36, 42); }
        }

        public static Color Muted
        {
            get { return IsDark ? D(158, 148, 158) : L(128, 118, 126); }
        }

        public static Color Line
        {
            get { return IsDark ? D(58, 50, 58) : L(238, 231, 236); }
        }

        public static Color Accent
        {
            get { return IsDark ? D(242, 92, 160) : L(229, 24, 124); }
        }

        public static Color AccentSoft
        {
            get { return IsDark ? D(64, 32, 48) : L(252, 232, 241); }
        }

        public static Color ButtonSecondaryBack
        {
            get { return IsDark ? D(58, 50, 58) : L(242, 237, 241); }
        }

        public static Color ButtonSecondaryText
        {
            get { return IsDark ? D(235, 230, 235) : L(43, 36, 42); }
        }

        public static Color Error
        {
            get { return IsDark ? D(240, 110, 120) : L(190, 40, 55); }
        }

        public static Color Warning
        {
            get { return IsDark ? D(230, 150, 60) : L(190, 92, 20); }
        }

        public static Color SelectionBack
        {
            get { return IsDark ? D(64, 32, 48) : L(252, 232, 241); }
        }

        public static Color SelectionText
        {
            get { return IsDark ? D(235, 230, 235) : L(43, 36, 42); }
        }

        public static Color SeparatorBack
        {
            get { return IsDark ? D(44, 38, 44) : L(246, 240, 244); }
        }

        public static Color SeparatorText
        {
            get { return IsDark ? D(158, 148, 158) : L(128, 118, 126); }
        }

        private static Color L(int r, int g, int b)
        {
            return Color.FromArgb(r, g, b);
        }

        private static Color D(int r, int g, int b)
        {
            return Color.FromArgb(r, g, b);
        }
    }
}