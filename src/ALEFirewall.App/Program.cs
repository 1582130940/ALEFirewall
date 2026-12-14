using System;
using System.Runtime.InteropServices;
using System.Windows;
using ALEFirewall.Core.Broker;

namespace ALEFirewall.App
{
    /// <summary>
    /// Single entry point for the one executable this project ships:
    /// <c>--worker &lt;pipe&gt; &lt;token&gt;</c> runs the elevated helper, any other
    /// argument runs a command-line command, and no arguments opens the window.
    /// </summary>
    /// <remarks>
    /// The assembly is a console-subsystem executable so cmd and PowerShell wait
    /// for it and print its output in the right order. In GUI mode (no arguments)
    /// the console window allocated for it is hidden and detached immediately, so
    /// double-clicking shows only the WPF window.
    ///
    /// For command-line mode the process attaches to the console of whatever
    /// started it (a terminal, a script host, or a redirected pipe), which is what
    /// makes <c>Console.WriteLine</c> and exit codes behave as the caller expects.
    ///
    /// Writing to the console must finish before the borrowed handle is released,
    /// so the CLI runs to completion and flushes inside this method rather than
    /// being dispatched through WPF's startup path.
    /// </remarks>
    internal static class Program
    {
        private const int AttachParentProcess = -1;
        private const int SwHide = 0;

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AttachConsole(int processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool FreeConsole();

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetConsoleWindow();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint GetConsoleProcessList(uint[] processList, uint processCount);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [STAThread]
        private static int Main(string[] args)
        {
            // Elevated helper launched by the window (one UAC prompt). No window,
            // no console UI: it just serves the named pipe until told to stop.
            if (args.Length >= 3 && args[0] == "--worker")
            {
                return BrokerServer.Run(args[1], args[2]);
            }

            if (args.Length > 0)
            {
                return RunCommandLine(args);
            }

            HideInitialConsole();

            var app = new App();
            app.InitializeComponent();
            return app.Run();
        }

        /// <summary>
        /// Explorer gives a console-subsystem exe its own console window. Only
        /// hide and release it when this process is its sole user; from an
        /// existing terminal the console belongs to the shell and must stay.
        /// </summary>
        private static void HideInitialConsole()
        {
            try
            {
                var window = GetConsoleWindow();
                if (window == IntPtr.Zero)
                {
                    return;
                }

                var processes = new uint[2];
                var count = GetConsoleProcessList(processes, (uint)processes.Length);
                if (count <= 1)
                {
                    ShowWindow(window, SwHide);
                    FreeConsole();
                }
            }
            catch
            {
                // Console handling must never prevent the window from opening.
            }
        }

        private static int RunCommandLine(string[] args)
        {
            // Borrow the parent console when there is one. When output is
            // redirected there is no console and the standard handles are already
            // valid, so nothing needs attaching.
            var borrowed = false;

            try
            {
                borrowed = AttachConsole(AttachParentProcess);
            }
            catch
            {
                // No console available; stdout/stderr streams still work.
            }

            try
            {
                return CliRunner.Run(args);
            }
            finally
            {
                // Flush before the handle goes away, or the last line is dropped.
                try
                {
                    Console.Out.Flush();
                    Console.Error.Flush();
                }
                catch
                {
                    // Stream already closed by the caller.
                }

                if (borrowed)
                {
                    FreeConsole();
                }
            }
        }
    }
}
