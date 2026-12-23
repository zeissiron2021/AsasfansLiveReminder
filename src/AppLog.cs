using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace AsasfansLiveReminder
{
    internal static class AppLog
    {
        private static readonly object Sync = new object();
        private static string _path;

        public static string Path
        {
            get { return _path; }
        }

        public static void Init(string dataDirectory)
        {
            try
            {
                if (!Directory.Exists(dataDirectory)) Directory.CreateDirectory(dataDirectory);
                _path = System.IO.Path.Combine(dataDirectory, "log.txt");
            }
            catch
            {
                _path = null;
            }
        }

        public static void Write(string message)
        {
            if (string.IsNullOrEmpty(_path)) return;
            lock (Sync)
            {
                try
                {
                    if (File.Exists(_path) && new FileInfo(_path).Length > 2 * 1024 * 1024)
                    {
                        File.Copy(_path, _path + ".old", true);
                        File.Delete(_path);
                    }
                    string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) +
                        "  " + message + Environment.NewLine;
                    File.AppendAllText(_path, line, new UTF8Encoding(false));
                }
                catch
                {
                    // Logging must never break the reminder.
                }
            }
        }

        public static void Error(string context, Exception ex)
        {
            if (ex == null)
            {
                Write(context);
                return;
            }
            Write(context + "：" + ex.GetType().Name + ": " + ex.Message +
                Environment.NewLine + ex.StackTrace);
        }
    }
}
