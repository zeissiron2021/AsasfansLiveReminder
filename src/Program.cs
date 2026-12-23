using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace AsasfansLiveReminder
{
    internal sealed class StartupOptions
    {
        public string DataDir;
        public string FeedOverride;
        public string LiveApiOverride;
        public string InstanceName = "";
        public bool AutoStart;
        public bool Show;
        public bool Settings;
        public bool Help;
        public bool Version;

        public string MutexName
        {
            get
            {
                return @"Local\AsasfansLiveReminder.SingleInstance" +
                    (InstanceName.Length == 0 ? "" : "." + InstanceName);
            }
        }

        public string ShowEventName
        {
            get
            {
                return @"Local\AsasfansLiveReminder.Show" +
                    (InstanceName.Length == 0 ? "" : "." + InstanceName);
            }
        }

        public static StartupOptions Parse(string[] args)
        {
            StartupOptions options = new StartupOptions();
            options.DataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "AsasfansLiveReminder");
            options.Show = true;
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i] ?? "";
                if (arg.Equals("--autostart", StringComparison.OrdinalIgnoreCase))
                {
                    options.AutoStart = true;
                    options.Show = false;
                }
                else if (arg.Equals("--show", StringComparison.OrdinalIgnoreCase))
                {
                    options.Show = true;
                }
                else if (arg.Equals("--tray", StringComparison.OrdinalIgnoreCase))
                {
                    options.Show = false;
                }
                else if (arg.Equals("--settings", StringComparison.OrdinalIgnoreCase))
                {
                    options.Settings = true;
                    options.Show = false;
                }
                else if (arg.Equals("--help", StringComparison.OrdinalIgnoreCase) ||
                         arg.Equals("-h", StringComparison.OrdinalIgnoreCase) ||
                         arg.Equals("/?", StringComparison.OrdinalIgnoreCase))
                {
                    options.Help = true;
                }
                else if (arg.Equals("--version", StringComparison.OrdinalIgnoreCase))
                {
                    options.Version = true;
                }
                else if (arg.StartsWith("--data=", StringComparison.OrdinalIgnoreCase))
                {
                    string value = arg.Substring("--data=".Length).Trim().Trim('"');
                    if (value.Length > 0)
                    {
                        try { options.DataDir = Path.GetFullPath(value); }
                        catch { }
                    }
                }
                else if (arg.StartsWith("--feed=", StringComparison.OrdinalIgnoreCase))
                {
                    options.FeedOverride = arg.Substring("--feed=".Length).Trim().Trim('"');
                }
                else if (arg.StartsWith("--live-api=", StringComparison.OrdinalIgnoreCase))
                {
                    options.LiveApiOverride = arg.Substring("--live-api=".Length).Trim().Trim('"');
                }
                else if (arg.StartsWith("--instance=", StringComparison.OrdinalIgnoreCase))
                {
                    string name = arg.Substring("--instance=".Length).Trim().Trim('"');
                    StringBuilder safe = new StringBuilder();
                    for (int k = 0; k < name.Length && safe.Length < 32; k++)
                    {
                        char c = name[k];
                        if (char.IsLetterOrDigit(c) || c == '.' || c == '_' || c == '-')
                        {
                            safe.Append(c);
                        }
                    }
                    options.InstanceName = safe.ToString();
                }
            }
            return options;
        }
    }

    internal static class Program
    {
        private static Mutex _mutex;

        public static string VersionText
        {
            get
            {
                Version version = Assembly.GetExecutingAssembly().GetName().Version;
                return version == null ? "1.2.4" : version.ToString(3);
            }
        }

        [STAThread]
        private static void Main(string[] args)
        {
            StartupOptions options = StartupOptions.Parse(args);
            if (options.Help)
            {
                ShowHelp();
                return;
            }
            if (options.Version)
            {
                MessageBox.Show("Asasfans 开播提醒 " + VersionText,
                    "Asasfans 开播提醒", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            bool created;
            _mutex = new Mutex(true, options.MutexName, out created);
            if (!created)
            {
                if (!options.AutoStart)
                {
                    try
                    {
                        using (EventWaitHandle show = EventWaitHandle.OpenExisting(options.ShowEventName))
                        {
                            show.Set();
                        }
                    }
                    catch
                    {
                        MessageBox.Show(
                            "Asasfans 开播提醒已经在运行。\n请在任务栏右侧的通知区域找到它的图标。",
                            "Asasfans 开播提醒",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Information);
                    }
                }
                _mutex.Dispose();
                return;
            }

            try
            {
                Directory.CreateDirectory(options.DataDir);
                AppLog.Init(options.DataDir);
                AppLog.Write("启动 Asasfans 开播提醒 " + VersionText +
                    "，数据目录 " + options.DataDir);

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
                {
                    AppLog.Error("界面线程异常", e.Exception);
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
                {
                    AppLog.Error("未处理异常", e.ExceptionObject as Exception);
                };

                using (TrayApp app = new TrayApp(options))
                {
                    Application.Run(app);
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("程序启动失败", ex);
                if (Environment.UserInteractive)
                {
                    MessageBox.Show(
                        "Asasfans 开播提醒启动失败：\n" + ex.Message +
                        "\n\n详细信息已写入：\n" + Path.Combine(options.DataDir, "log.txt"),
                        "Asasfans 开播提醒",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
            }
            finally
            {
                try { _mutex.ReleaseMutex(); }
                catch { }
                _mutex.Dispose();
            }
        }

        private static void ShowHelp()
        {
            string text =
                "Asasfans 开播提醒 " + VersionText + "\n\n" +
                "用法：AsasfansLiveReminder.exe [选项]\n\n" +
                "  --show          启动后显示今日日程窗口（默认）\n" +
                "  --tray          只驻留通知区域，不显示窗口\n" +
                "  --autostart     开机自启模式（不显示窗口）\n" +
                "  --data=目录     使用指定的数据目录\n" +
                "  --feed=地址     使用指定的 ICS 日程地址\n" +
                "  --live-api=地址 使用指定的直播间状态接口（测试/镜像）\n" +
                "  --instance=名字  使用独立实例名（测试时避免与正在运行的实例冲突）\n" +
                "  --version       显示版本号\n" +
                "  --help          显示本帮助\n\n" +
                "日程来源：https://asoul.love/calendar.ics\n" +
                "获取方式与分类规则参考 Asasfans Next。";
            MessageBox.Show(text, "Asasfans 开播提醒", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}
