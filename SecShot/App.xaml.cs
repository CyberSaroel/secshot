using System;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace SecShot
{
    public partial class App : Application
    {
        /// <summary>
        /// Диагностический лог запуска (в файл рядом с программой).
        /// </summary>
        internal static string LogPath
        {
            get
            {
                return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "secshot-startup.log");
            }
        }

        internal static void LogStartup(string message)
        {
            try
            {
                File.AppendAllText(LogPath, DateTime.Now.ToString("HH:mm:ss.fff") + " " + message + Environment.NewLine);
            }
            catch (Exception)
            {
                // лог не критичен
            }
        }

        /// <summary>
        /// Команды автоматического запуска (для тестов и пакетной обработки):
        /// SecShot.exe --video "path.mp4" --output "папка" --start 00:00:00 --end 00:00:10 [--autorun]
        /// </summary>
        public static string[] GetCommandLineArgs()
        {
            return Environment.GetCommandLineArgs();
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            LogStartup("=== Запуск SecShot ===");
            LogStartup("BaseDirectory: " + AppDomain.CurrentDomain.BaseDirectory);

            DispatcherUnhandledException += OnDispatcherUnhandledException;

            if (e.Args != null && e.Args.Length > 0)
            {
                LogStartup("Аргументы: " + string.Join(" ", e.Args));
            }
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            LogStartup("Необработанное исключение: " + e.Exception);
            MessageBox.Show(e.Exception.ToString(), "SecShot — ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        }
    }
}
