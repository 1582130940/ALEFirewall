using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace ALEFirewall.App
{
    public partial class App : Application
    {
        private static readonly object CrashLogGate = new object();
        private bool _reported;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
                Log("AppDomain", args.ExceptionObject as Exception);

            // Built in code rather than StartupUri, because command-line mode is
            // handled before Application.Run is ever called (see Program.cs).
            MainWindow = new MainWindow();
            MainWindow.Show();
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            Log("Dispatcher", e.Exception);

            // Report the first failure only: a broken binding or template throws on
            // every layout pass and used to stack up dozens of identical boxes.
            if (!_reported)
            {
                _reported = true;
                MessageBox.Show(
                    "界面渲染出现错误，已记录到：\n" + LogPath + "\n\n" + e.Exception.Message,
                    "ALE Firewall",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }

            e.Handled = true;
        }

        internal static string LogPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ALEFirewall",
            "ui-error.log");

        private static void Log(string source, Exception? ex)
        {
            if (ex == null)
            {
                return;
            }

            try
            {
                lock (CrashLogGate)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);

                    var text = new StringBuilder()
                        .AppendLine("=== " + DateTime.Now.ToString("O") + " [" + source + "] ===")
                        .AppendLine(ex.ToString())
                        .AppendLine()
                        .ToString();

                    File.AppendAllText(LogPath, text, Encoding.UTF8);
                }
            }
            catch
            {
                // Logging must never throw.
            }
        }
    }
}
