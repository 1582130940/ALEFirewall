using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ALEFirewall.Core.Presets;

public sealed record ScanProgress(int DirectoriesScanned, int FilesSeen, IReadOnlyList<string> Found, string Current);

public sealed class PresetScanResult
{
    public PresetScanResult(IReadOnlyList<string> found, int directoriesScanned, bool completed, TimeSpan elapsed)
    {
        Found = found;
        DirectoriesScanned = directoriesScanned;
        Completed = completed;
        Elapsed = elapsed;
    }

    public IReadOnlyList<string> Found { get; }
    public int DirectoriesScanned { get; }
    public bool Completed { get; }
    public TimeSpan Elapsed { get; }
}

/// <summary>
/// Finds the executables of a preset in three passes.
/// </summary>
/// <remarks>
/// <para>
/// 1. Registry install locations (Uninstall entries, App Paths, Adobe product
/// keys) resolve registered installations without touching the disk tree.
/// </para>
/// <para>
/// 2. The usual Adobe installation roots are scanned shallowly: Program
/// Files\Adobe, Common Files\Adobe and the data folders, plus the equivalent
/// folders on other fixed drives. This covers the usual layout in well under
/// a second.
/// </para>
/// <para>
/// 3. Only names still not found get a full-disk pass. That pass uses
/// FindFirstFileEx with FindExInfoBasic (no 8.3 short-name lookups), large
/// fetch buffers and a small pool of directory workers; reparse points are
/// never followed and noisy system folders are skipped. No file is opened,
/// hashed or modified.
/// </para>
/// </remarks>
public static class PresetScanner
{
    private const int MaxDepth = 12;
    private const int QuickMaxDepth = 8;
    private const int RegistryKeyLimit = 2000;
    private const int MaxWorkers = 8;

    private const uint AttributeDirectory = 0x10;
    private const uint AttributeReparsePoint = 0x400;
    private const int FindExInfoBasic = 1;
    private const int FindFirstExLargeFetch = 2;
    private static readonly IntPtr InvalidHandle = new IntPtr(-1);

    private static readonly string[] SkippedDirectoryNames =
    [
        "$Recycle.Bin",
        "System Volume Information",
        "WinSxS",
        "Windows.old",
        "WindowsApps",
        "node_modules",
        ".git",
        "MSOCache",
        "Config.Msi",
    ];

    private static readonly string[] HintValueNames =
    [
        "",
        "ApplicationPath",
        "InstallPath",
        "InstallLocation",
        "InstallDir",
        "Path",
        "AppPath",
        "ExePath",
    ];

    public static Task<PresetScanResult> ScanAsync(
        AppPreset preset,
        IProgress<ScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (preset == null) { throw new ArgumentNullException(nameof(preset)); }

        return Task.Run(() => new Scan(preset, progress, cancellationToken).Run(), cancellationToken);
    }

    private sealed class Scan
    {
        private readonly HashSet<string> _remaining;
        private readonly IProgress<ScanProgress>? _progress;
        private readonly CancellationToken _cancellation;
        private readonly Stopwatch _watch = Stopwatch.StartNew();
        private readonly object _foundGate = new object();

        private HashSet<string> _search = new(StringComparer.OrdinalIgnoreCase);
        private List<string> _found = [];
        private HashSet<string> _foundSet = new(StringComparer.OrdinalIgnoreCase);

        private int _directories;
        private int _files;
        private string _current = string.Empty;
        private long _lastReportTicks;

        private ConcurrentQueue<(string Path, int Depth)>? _queue;
        private int _pending;

        public Scan(AppPreset preset, IProgress<ScanProgress>? progress, CancellationToken cancellation)
        {
            _remaining = new HashSet<string>(preset.Executables, StringComparer.OrdinalIgnoreCase);
            _progress = progress;
            _cancellation = cancellation;
        }

        public PresetScanResult Run()
        {
            _search = new HashSet<string>(_remaining, StringComparer.OrdinalIgnoreCase);
            SetCurrent("正在检查已安装程序的位置…");
            Report(force: true);

            // Pass 1: registry hints.
            foreach (var hint in RegistryHints())
            {
                if (_cancellation.IsCancellationRequested) break;
                VisitHint(hint);
            }

            DropFoundFromRemaining();

            if (_remaining.Count > 0 && !_cancellation.IsCancellationRequested)
            {
                _search = new HashSet<string>(_remaining, StringComparer.OrdinalIgnoreCase);
                SetCurrent("正在扫描 Adobe 安装目录…");

                // Pass 2: shallow walk of the usual Adobe installation roots.
                foreach (var root in QuickRoots())
                {
                    if (_cancellation.IsCancellationRequested) break;
                    foreach (var sub in Subdirectories(root))
                    {
                        if (_cancellation.IsCancellationRequested) break;
                        WalkSequential(sub, 1, QuickMaxDepth);
                    }
                }

                DropFoundFromRemaining();
            }

            if (_remaining.Count > 0 && !_cancellation.IsCancellationRequested)
            {
                _search = new HashSet<string>(_remaining, StringComparer.OrdinalIgnoreCase);
                SetCurrent("正在扫描本地磁盘…");

                // Pass 3: full-disk fallback for whatever is still missing.
                WalkParallel(EnumerateDrives(), 0, MaxDepth);
            }

            Report(force: true);

            string[] found;
            lock (_foundGate)
            {
                found = _found.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();
            }

            return new PresetScanResult(
                found,
                Volatile.Read(ref _directories),
                !_cancellation.IsCancellationRequested,
                _watch.Elapsed);
        }

        private void DropFoundFromRemaining()
        {
            lock (_foundGate)
            {
                foreach (var path in _found)
                {
                    _remaining.Remove(Path.GetFileName(path));
                }
            }
        }

        private void VisitHint(string hint)
        {
            if (File.Exists(hint))
            {
                if (_search.Contains(Path.GetFileName(hint)))
                {
                    AddFound(hint);
                }

                return;
            }

            if (SafeDirectoryExists(hint))
            {
                WalkSequential(hint, 0, 4);
            }
        }

        private void WalkSequential(string root, int startDepth, int maxDepth)
        {
            if (!SafeDirectoryExists(root)) return;

            var stack = new Stack<(string Path, int Depth)>();
            stack.Push((root, startDepth));

            while (stack.Count > 0)
            {
                if (_cancellation.IsCancellationRequested) return;

                var (directory, depth) = stack.Pop();
                foreach (var child in ProcessDirectory(directory, depth, maxDepth))
                {
                    stack.Push(child);
                }
            }
        }

        private void WalkParallel(IEnumerable<string> roots, int startDepth, int maxDepth)
        {
            var queue = new ConcurrentQueue<(string Path, int Depth)>();
            var pending = 0;

            foreach (var root in roots)
            {
                if (!SafeDirectoryExists(root)) continue;
                Interlocked.Increment(ref pending);
                queue.Enqueue((root, startDepth));
            }

            if (Volatile.Read(ref pending) == 0) return;

            _queue = queue;
            _pending = pending;

            var workerCount = Math.Max(2, Math.Min(MaxWorkers, Environment.ProcessorCount));
            var workers = new Thread[workerCount];
            for (var i = 0; i < workerCount; i++)
            {
                workers[i] = new Thread(WorkerLoop) { IsBackground = true, Name = "ALEFirewall.Scan" };
                workers[i].Start(maxDepth);
            }

            foreach (var worker in workers)
            {
                worker.Join();
            }

            _queue = null;
        }

        private void WorkerLoop(object? state)
        {
            var maxDepth = (int)state!;
            var queue = _queue!;
            var idleSpins = 0;

            while (!_cancellation.IsCancellationRequested)
            {
                (string Path, int Depth) item;
                if (!queue.TryDequeue(out item))
                {
                    if (Volatile.Read(ref _pending) == 0)
                    {
                        break;
                    }

                    // Nothing ready yet, but other workers are still enumerating.
                    if (++idleSpins > 64)
                    {
                        Thread.Sleep(1);
                        idleSpins = 0;
                    }
                    else
                    {
                        Thread.Yield();
                    }

                    continue;
                }

                idleSpins = 0;
                try
                {
                    foreach (var child in ProcessDirectory(item.Path, item.Depth, maxDepth))
                    {
                        Interlocked.Increment(ref _pending);
                        queue.Enqueue(child);
                    }
                }
                finally
                {
                    Interlocked.Decrement(ref _pending);
                }
            }
        }

        /// <summary>
        /// Enumerates one directory with the native API and returns its
        /// subdirectories. Matching files are added to the result directly.
        /// </summary>
        private List<(string Path, int Depth)> ProcessDirectory(string directory, int depth, int maxDepth)
        {
            var children = new List<(string Path, int Depth)>();
            Interlocked.Increment(ref _directories);

            var pattern = directory.EndsWith("\\", StringComparison.Ordinal) ? directory + "*" : directory + "\\*";
            Win32FindData data;

            var handle = FindFirstFileExW(
                pattern,
                FindExInfoBasic,
                out data,
                0,
                IntPtr.Zero,
                FindFirstExLargeFetch);

            if (handle == InvalidHandle)
            {
                return children;
            }

            try
            {
                do
                {
                    var name = data.FileName;
                    if (name == "." || name == "..")
                    {
                        continue;
                    }

                    if ((data.FileAttributes & AttributeReparsePoint) != 0)
                    {
                        continue;
                    }

                    if ((data.FileAttributes & AttributeDirectory) != 0)
                    {
                        if (depth + 1 <= maxDepth)
                        {
                            var childPath = Combine(directory, name);
                            if (!IsSkipped(name, childPath))
                            {
                                children.Add((childPath, depth + 1));
                            }
                        }

                        continue;
                    }

                    Interlocked.Increment(ref _files);
                    if (_search.Contains(name))
                    {
                        AddFound(Combine(directory, name));
                    }
                }
                while (FindNextFileW(handle, out data));
            }
            finally
            {
                FindClose(handle);
            }

            Report(force: false);
            return children;
        }

        private void AddFound(string full)
        {
            var added = false;
            lock (_foundGate)
            {
                if (_foundSet.Add(full))
                {
                    _found.Add(full);
                    added = true;
                }
            }

            if (added)
            {
                SetCurrent(full);
                Report(force: true);
            }
        }

        private void SetCurrent(string value) => Volatile.Write(ref _current, value);

        private void Report(bool force)
        {
            if (_progress is null) return;

            if (!force)
            {
                var now = Stopwatch.GetTimestamp();
                var last = Interlocked.Read(ref _lastReportTicks);
                if (now - last < Stopwatch.Frequency / 8)
                {
                    return;
                }

                if (Interlocked.CompareExchange(ref _lastReportTicks, now, last) != last)
                {
                    return;
                }
            }

            IReadOnlyList<string> snapshot;
            lock (_foundGate)
            {
                snapshot = _found.ToArray();
            }

            _progress.Report(new ScanProgress(
                Volatile.Read(ref _directories),
                Volatile.Read(ref _files),
                snapshot,
                Volatile.Read(ref _current)));
        }

        private static string Combine(string directory, string name) =>
            directory.EndsWith("\\", StringComparison.Ordinal)
                ? directory + name
                : directory + "\\" + name;

        private static IEnumerable<string> Subdirectories(string directory)
        {
            var pattern = directory.EndsWith("\\", StringComparison.Ordinal) ? directory + "*" : directory + "\\*";
            Win32FindData data;
            var handle = FindFirstFileExW(pattern, FindExInfoBasic, out data, 0, IntPtr.Zero, FindFirstExLargeFetch);
            if (handle == InvalidHandle) yield break;

            try
            {
                do
                {
                    var name = data.FileName;
                    if (name == "." || name == "..") continue;
                    if ((data.FileAttributes & AttributeDirectory) == 0) continue;
                    if ((data.FileAttributes & AttributeReparsePoint) != 0) continue;

                    var path = Combine(directory, name);
                    if (!IsSkipped(name, path))
                    {
                        yield return path;
                    }
                }
                while (FindNextFileW(handle, out data));
            }
            finally
            {
                FindClose(handle);
            }
        }
    }

    // ------------------------------------------------------------ registry

    /// <summary>
    /// Collects directories and executables that installed applications register:
    /// Uninstall entries, App Paths and Adobe product keys.
    /// </summary>
    private static IEnumerable<string> RegistryHints()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hints = new List<string>();
        var visited = 0;

        void Add(string? value)
        {
            var path = CleanHintPath(value);
            if (path == null) return;
            if (seen.Add(path)) hints.Add(path);
        }

        try
        {
            foreach (var root in new[] { Registry.LocalMachine, Registry.CurrentUser })
            {
                ReadUninstall(root, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", Add, ref visited);
                ReadAppPaths(root, @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths", Add, ref visited);
                ReadValueTree(root, @"SOFTWARE\Adobe", 0, Add, ref visited);
            }

            ReadUninstall(Registry.LocalMachine,
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", Add, ref visited);
            ReadAppPaths(Registry.LocalMachine,
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths", Add, ref visited);
            ReadValueTree(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Adobe", 0, Add, ref visited);
        }
        catch
        {
            // A partial hint list is fine; the directory passes still cover the rest.
        }

        return hints;
    }

    private static void ReadUninstall(RegistryKey root, string subPath, Action<string?> add, ref int visited)
    {
        try
        {
            using (var key = root.OpenSubKey(subPath))
            {
                if (key == null) return;

                foreach (var name in key.GetSubKeyNames())
                {
                    if (++visited > RegistryKeyLimit) return;

                    try
                    {
                        using (var entry = key.OpenSubKey(name))
                        {
                            if (entry == null) continue;

                            add(entry.GetValue("InstallLocation") as string);
                            add(entry.GetValue("InstallDir") as string);
                            add(entry.GetValue("DisplayIcon") as string);
                        }
                    }
                    catch
                    {
                        // Skip a single unreadable entry.
                    }
                }
            }
        }
        catch
        {
            // Key missing or unreadable.
        }
    }

    private static void ReadAppPaths(RegistryKey root, string subPath, Action<string?> add, ref int visited)
    {
        try
        {
            using (var key = root.OpenSubKey(subPath))
            {
                if (key == null) return;

                foreach (var name in key.GetSubKeyNames())
                {
                    if (++visited > RegistryKeyLimit) return;

                    try
                    {
                        using (var entry = key.OpenSubKey(name))
                        {
                            if (entry == null) continue;

                            add(entry.GetValue(null) as string);
                            add(entry.GetValue("Path") as string);
                        }
                    }
                    catch
                    {
                        // Skip a single unreadable entry.
                    }
                }
            }
        }
        catch
        {
            // Key missing or unreadable.
        }
    }

    private static void ReadValueTree(
        RegistryKey root,
        string subPath,
        int depth,
        Action<string?> add,
        ref int visited)
    {
        if (depth > 4) return;

        try
        {
            using (var key = root.OpenSubKey(subPath))
            {
                if (key == null) return;
                if (++visited > RegistryKeyLimit) return;

                foreach (var valueName in HintValueNames)
                {
                    add(key.GetValue(valueName) as string);
                }

                foreach (var child in key.GetSubKeyNames())
                {
                    if (visited > RegistryKeyLimit) return;
                    ReadValueTree(key, child, depth + 1, add, ref visited);
                }
            }
        }
        catch
        {
            // Key missing or unreadable.
        }
    }

    private static string? CleanHintPath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        var text = value!.Trim();

        // DisplayIcon commonly looks like: "C:\path\app.exe",0  or  C:\path\app.exe,0
        if (text.StartsWith("\"", StringComparison.Ordinal))
        {
            var end = text.IndexOf('"', 1);
            if (end > 1)
            {
                text = text.Substring(1, end - 1);
            }
        }
        else
        {
            var comma = text.LastIndexOf(',');
            if (comma > 0 && text.IndexOf('\\', comma) < 0)
            {
                text = text.Substring(0, comma);
            }
        }

        text = Environment.ExpandEnvironmentVariables(text.Trim());
        if (text.Length == 0 || !Path.IsPathRooted(text)) return null;

        try
        {
            var full = Path.GetFullPath(text);
            if (full.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)) return null;
            if (File.Exists(full) || Directory.Exists(full)) return full;
        }
        catch
        {
            // Malformed path.
        }

        return null;
    }

    // ------------------------------------------------------------- roots

    /// <summary>
    /// Shallow roots where Adobe applications normally live: Program Files\Adobe,
    /// Common Files\Adobe and the data folders, plus the same folders on other
    /// fixed drives.
    /// </summary>
    private static IEnumerable<string> QuickRoots()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var roots = new List<string>();

        void Add(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;

            try
            {
                var full = Path.GetFullPath(path!);
                if (seen.Add(full) && SafeDirectoryExists(full))
                {
                    roots.Add(full);
                }
            }
            catch
            {
                // Ignore malformed candidates.
            }
        }

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var commonFilesX86 = Environment.GetEnvironmentVariable("CommonProgramFiles(x86)")
                             ?? Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFilesX86);

        Add(Path.Combine(programFiles, "Adobe"));
        Add(Path.Combine(programFilesX86, "Adobe"));
        Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles), "Adobe"));
        Add(Path.Combine(commonFilesX86, "Adobe"));
        Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Adobe"));
        Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Adobe"));
        Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Adobe"));

        foreach (var drive in EnumerateDrives())
        {
            Add(Path.Combine(drive, "Program Files", "Adobe"));
            Add(Path.Combine(drive, "Program Files (x86)", "Adobe"));
            Add(Path.Combine(drive, "Adobe"));
        }

        return roots;
    }

    private static IEnumerable<string> EnumerateDrives()
    {
        DriveInfo[] drives;
        try
        {
            drives = DriveInfo.GetDrives();
        }
        catch
        {
            yield break;
        }

        foreach (var drive in drives)
        {
            bool usable;
            try
            {
                usable = drive.DriveType is DriveType.Fixed or DriveType.Removable && drive.IsReady;
            }
            catch
            {
                usable = false;
            }

            if (usable)
            {
                yield return drive.RootDirectory.FullName;
            }
        }
    }

    private static bool IsSkipped(string name, string fullPath)
    {
        if (SkippedDirectoryNames.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        // Temp folders only ever hold installers or scratch data.
        return fullPath.EndsWith(@"\AppData\Local\Temp", StringComparison.OrdinalIgnoreCase)
               || fullPath.EndsWith(@"\Windows\Temp", StringComparison.OrdinalIgnoreCase);
    }

    private static bool SafeDirectoryExists(string path)
    {
        try
        {
            return Directory.Exists(path);
        }
        catch
        {
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Win32FindData
    {
        public uint FileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint Reserved0;
        public uint Reserved1;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string FileName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)]
        public string AlternateFileName;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindFirstFileExW(
        string fileName,
        int infoLevel,
        out Win32FindData findFileData,
        int searchOp,
        IntPtr searchFilter,
        int flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindNextFileW(IntPtr findHandle, out Win32FindData findFileData);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindClose(IntPtr findHandle);
}
