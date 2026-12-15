using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using ALEFirewall.Core;
using ALEFirewall.Core.Diagnostics;
using ALEFirewall.Core.Presets;
using ALEFirewall.Core.Shell;

namespace ALEFirewall.App
{
    /// <summary>
    /// Command-line mode of the single executable: no arguments starts the window,
    /// any argument runs one of these commands against the same WFP store.
    /// </summary>
    internal static class CliRunner
    {
        private const int Ok = 0;
        private const int Failure = 1;
        private const int Usage = 2;

        // Internal switch: an elevated child writes its output here and the parent
        // prints it. Needed because ShellExecute("runas") gives the child its own
        // console, so its stdout and stderr would otherwise be lost.
        private const string OutputFileSwitch = "--elevated-out";

        private static readonly string ProgramName = ResolveProgramName();

        public static int Run(string[] args)
        {
            TryUseUtf8Console();

            // Child half of the elevation hand-off: capture all console output into
            // the file the parent is waiting on, then run normally.
            if (args.Length >= 2 && args[0] == OutputFileSwitch)
            {
                var outPath = args[1];
                var innerArgs = args.Skip(2).ToArray();

                using (var writer = new StreamWriter(outPath, false, new UTF8Encoding(false)))
                {
                    var originalOut = Console.Out;
                    var originalError = Console.Error;
                    Console.SetOut(writer);
                    Console.SetError(writer);
                    try
                    {
                        return Execute(innerArgs);
                    }
                    finally
                    {
                        Console.SetOut(originalOut);
                        Console.SetError(originalError);
                    }
                }
            }

            if (NeedsElevation(args) && !Elevation.IsElevated)
            {
                return RelaunchElevated(args);
            }

            return Execute(args);
        }

        /// <summary>
        /// Commands that open the WFP engine need an elevated token; version and
        /// help work in a normal shell.
        /// </summary>
        private static bool NeedsElevation(string[] args)
        {
            if (args.Length == 0)
            {
                return false;
            }

            var command = args[0].ToLowerInvariant();
            return Is(command, "add", "block", "del", "delete", "remove", "unblock",
                "rename", "purge", "selftest", "scan", "dump", "list", "ls", "status");
        }

        /// <summary>
        /// Runs the same command in an elevated copy of this executable and relays
        /// its output and exit code: one UAC prompt, output in the caller's terminal.
        /// </summary>
        private static int RelaunchElevated(string[] args)
        {
            var outputFile = Path.Combine(Path.GetTempPath(), "alefirewall-cli-" + Guid.NewGuid().ToString("N") + ".txt");

            try
            {
                var self = Process.GetCurrentProcess().MainModule.FileName;
                var quotedArgs = string.Join(" ", args.Select(Quote).ToArray());

                var startInfo = new ProcessStartInfo
                {
                    FileName = self,
                    Arguments = OutputFileSwitch + " " + Quote(outputFile) + " " + quotedArgs,
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden,
                };

                using (var child = Process.Start(startInfo))
                {
                    if (child == null)
                    {
                        Console.Error.WriteLine("需要管理员权限，但无法启动提权进程。");
                        return Failure;
                    }

                    child.WaitForExit();

                    if (File.Exists(outputFile))
                    {
                        Console.Out.Write(File.ReadAllText(outputFile, Encoding.UTF8));
                    }

                    return child.ExitCode;
                }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // User dismissed the UAC prompt.
                Console.Error.WriteLine("需要管理员权限，已取消授权。");
                return Failure;
            }
            finally
            {
                if (File.Exists(outputFile))
                {
                    File.Delete(outputFile);
                }
            }
        }

        /// <summary>Quotes one argument using the Windows command-line rules.</summary>
        private static string Quote(string value)
        {
            if (value.Length > 0 && value.IndexOfAny(new[] { ' ', '\t', '"' }) < 0)
            {
                return value;
            }

            var sb = new StringBuilder("\"");
            var backslashes = 0;

            foreach (var c in value)
            {
                if (c == '\\')
                {
                    backslashes++;
                    continue;
                }

                if (c == '"')
                {
                    sb.Append('\\', backslashes * 2 + 1).Append('"');
                }
                else
                {
                    if (backslashes > 0)
                    {
                        sb.Append('\\', backslashes);
                    }

                    sb.Append(c);
                }

                backslashes = 0;
            }

            if (backslashes > 0)
            {
                sb.Append('\\', backslashes * 2);
            }

            return sb.Append('"').ToString();
        }

        private static string ResolveProgramName()
        {
            try
            {
                var name = Path.GetFileName(Process.GetCurrentProcess().MainModule?.FileName);
                return string.IsNullOrEmpty(name) ? "ALEFirewall.exe" : name;
            }
            catch
            {
                return "ALEFirewall.exe";
            }
        }

        private static int Execute(string[] args)
        {
            if (args.Length == 0 || Is(args[0], "help", "-h", "--help", "/?"))
            {
                PrintHelp();
                return args.Length == 0 ? Usage : Ok;
            }

            if (Is(args[0], "--version", "-v", "version"))
            {
                Console.WriteLine(AppVersion.Display);
                return Ok;
            }

            try
            {
                var command = args[0].ToLowerInvariant();

                switch (command)
                {
                    case "add":
                    case "block":
                        return Add(args.Skip(1).ToArray());
                    case "del":
                    case "delete":
                    case "remove":
                    case "unblock":
                        return Remove(args.Skip(1).ToArray());
                    case "list":
                    case "ls":
                        return List();
                    case "rename":
                        return Rename(args.Skip(1).ToArray());
                    case "scan":
                        return Scan(args.Skip(1).ToArray());
                    case "status":
                        return Status();
                    case "dump":
                        return Dump();
                    case "purge":
                        return Purge();
                    case "selftest":
                        return RunSelfTest();
                    default:
                        return Unknown(args[0]);
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("[失败] " + ex.Message);
                return Failure;
            }
        }

        // ------------------------------------------------------------------ add

        private static int Add(string[] rawPaths)
        {
            // --name applies to every path in this invocation.
            string? ruleName = null;
            var paths = new List<string>();

            for (var i = 0; i < rawPaths.Length; i++)
            {
                if (rawPaths[i] == "--name" || rawPaths[i] == "-n")
                {
                    if (i + 1 >= rawPaths.Length)
                    {
                        Console.Error.WriteLine("缺少规则名称：--name 后需要提供名称。");
                        return Usage;
                    }

                    ruleName = rawPaths[++i];
                    continue;
                }

                paths.Add(rawPaths[i]);
            }

            if (paths.Count == 0)
            {
                Console.Error.WriteLine("用法：" + ProgramName + " add <程序路径> [更多路径...] [--name <规则名称>]");
                return Usage;
            }

            var succeeded = 0;
            var failed = 0;

            using (var engine = OpenEngine())
            {
                foreach (var raw in paths)
                {
                    var path = ResolveTarget(raw, true);
                    if (path == null)
                    {
                        Console.Error.WriteLine("  [跳过] 文件不存在或路径无效：" + raw);
                        failed++;
                        continue;
                    }

                    Console.WriteLine("正在阻断：" + path);

                    var result = engine.AddBlock(path, ruleName);
                    if (!result.Success)
                    {
                        Console.Error.WriteLine("  [失败] 所有授权层均未添加成功");
                        foreach (var failure in result.Failures)
                        {
                            Console.Error.WriteLine("    - " + failure.Layer.Name + "：" + failure.Message);
                        }

                        failed++;
                        continue;
                    }

                    succeeded++;
                    Console.WriteLine("  已添加 " + result.AddedLayers.Count + "/" + Layers.All.Count
                                      + " 条持久化阻断过滤器。");

                    foreach (var failure in result.Failures)
                    {
                        Console.WriteLine("  [部分失败] " + failure.Layer.Name + "：" + failure.Message);
                    }
                }
            }

            Console.WriteLine();
            Console.WriteLine("完成：成功 " + succeeded + " 个，失败 " + failed + " 个。");

            if (succeeded > 0)
            {
                Console.WriteLine("提示：正在运行的程序需重启后才会断开现有连接。");
                Console.WriteLine("      规则保存在系统 BFE 中，删除本工具后仍然生效；如需解除，请执行 del 命令。");
            }

            return failed == 0 ? Ok : Failure;
        }

        // --------------------------------------------------------------- remove

        private static int Remove(string[] rawPaths)
        {
            if (rawPaths.Length == 0)
            {
                Console.Error.WriteLine(
                    "用法：" + ProgramName + " del <程序路径> [...]  或  " + ProgramName + " del --all");
                return Usage;
            }

            using (var engine = OpenEngine())
            {
                if (rawPaths.Length == 1 && Is(rawPaths[0], "--all", "-a", "all"))
                {
                    var all = engine.GetFilters();
                    var removable = all.Where(f => !f.IsSystem).ToList();
                    var system = all.Count - removable.Count;
                    var removed = removable.Count(f => engine.DeleteFilter(f.FilterKey));
                    Console.WriteLine("已删除 " + removed + " 条过滤器（共找到 " + all.Count + " 条"
                                      + (system > 0 ? "，跳过 " + system + " 条系统只读规则" : string.Empty) + "）。");
                    return Ok;
                }

                var succeeded = 0;
                var failed = 0;
                var notFound = 0;

                foreach (var raw in rawPaths)
                {
                    var path = ResolveTarget(raw, false);
                    if (path == null)
                    {
                        Console.Error.WriteLine("  [跳过] 路径无效：" + raw);
                        failed++;
                        continue;
                    }

                    var removed = engine.RemoveBlock(path);
                    Console.WriteLine("正在解除：" + path);

                    if (removed == 0)
                    {
                        var hasSystem = engine.GetFilters().Any(f => f.IsSystem
                            && string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase));
                        Console.WriteLine(hasSystem
                            ? "  系统创建的规则仅作展示，无法解除。"
                            : "  未找到对应的阻断规则。");
                        notFound++;
                    }
                    else
                    {
                        Console.WriteLine("  已删除 " + removed + " 条过滤器。");
                        succeeded++;
                    }
                }

                Console.WriteLine();
                Console.WriteLine("完成：解除 " + succeeded + " 个，未找到规则 " + notFound + " 个，失败 " + failed + " 个。");
                return failed == 0 ? Ok : Failure;
            }
        }

        // ----------------------------------------------------------------- list

        private static int List()
        {
            using (var engine = OpenEngine())
            {
                var apps = engine.GetBlockedApps();

                if (apps.Count == 0)
                {
                    Console.WriteLine("当前没有任何阻断规则。");
                    return Ok;
                }

                Console.WriteLine("已阻断的程序（" + apps.Count + " 个，共 "
                                  + apps.Sum(a => a.Filters.Count) + " 条过滤器）：");
                Console.WriteLine();

                for (var i = 0; i < apps.Count; i++)
                {
                    var app = apps[i];
                    var state = app.FullyCovered ? "全部层" : app.CoveredLayerCount + "/" + Layers.All.Count + " 层";
                    var missing = app.FileExists ? string.Empty : "  [文件已不存在]";
                    var label = app.HasRuleName ? app.RuleName + "（" + app.FileName + "）" : app.FileName;

                    Console.WriteLine("  " + (i + 1).ToString().PadLeft(2) + ") " + label + missing);
                    Console.WriteLine("      " + app.Path);
                    Console.WriteLine("      覆盖：" + state
                                      + " | 动作：" + (app.AllBlock ? "BLOCK" : "混合")
                                      + " | 持久化：" + (app.AllPersistent ? "是" : "否")
                                      + " | 来源：" + app.SourceText
                                      + (app.IsSystem ? " | 只读：是" : string.Empty));
                }

                return Ok;
            }
        }

        // --------------------------------------------------------------- rename

        private static int Rename(string[] args)
        {
            if (args.Length < 1)
            {
                Console.Error.WriteLine(
                    "用法：" + ProgramName + " rename <程序路径> [新名称]   （省略名称即清除）");
                return Usage;
            }

            var path = ResolveTarget(args[0], false);
            if (path == null)
            {
                Console.Error.WriteLine("路径无效：" + args[0]);
                return Failure;
            }

            var newName = args.Length > 1 ? string.Join(" ", args.Skip(1)).Trim() : null;
            if (string.IsNullOrWhiteSpace(newName))
            {
                newName = null;
            }

            using (var engine = OpenEngine())
            {
                if (!engine.RenameRule(path, newName))
                {
                    Console.Error.WriteLine("未找到对应的阻断规则，或该规则由系统/其他程序创建，无法重命名。");
                    return Failure;
                }
            }

            Console.WriteLine(string.IsNullOrWhiteSpace(newName) ? "已清除规则名称。" : "规则已重命名为「" + newName + "」。");
            return Ok;
        }

        // ----------------------------------------------------------------- scan

        private static int Scan(string[] args)
        {
            var block = args.Any(a => string.Equals(a, "--block", StringComparison.OrdinalIgnoreCase));
            var store = ScanRuleStore.Load();
            var preset = store.ToPreset();

            Console.WriteLine("正在扫描 " + preset.Name + "（按文件名匹配，不读取文件内容）…");

            var progress = new Progress<ScanProgress>(p =>
                Console.Write("\r  已扫描 " + p.DirectoriesScanned.ToString("N0") + " 个目录，找到 "
                              + p.Found.Count + " 个   "));

            var result = PresetScanner.ScanAsync(preset, progress).GetAwaiter().GetResult();
            Console.WriteLine();

            if (result.Found.Count == 0)
            {
                Console.WriteLine("扫描完成：已扫描 " + result.DirectoriesScanned.ToString("N0") + " 个目录，未找到清单中的程序。");
                return Ok;
            }

            Console.WriteLine("找到 " + result.Found.Count + " 个程序（用时 "
                              + result.Elapsed.TotalSeconds.ToString("F1") + " 秒）：");

            foreach (var path in result.Found)
            {
                Console.WriteLine("  " + preset.RuleNameFor(path) + "\t" + path);
            }

            if (!block)
            {
                Console.WriteLine();
                Console.WriteLine("添加 --block 参数可按上述名称直接添加阻断规则。");
                return Ok;
            }

            var blocked = 0;
            var partial = 0;
            var skipped = 0;

            using (var engine = OpenEngine())
            {
                var foreign = engine.GetOtherBlockedPaths();

                foreach (var path in result.Found)
                {
                    if (foreign.Contains(path))
                    {
                        skipped++;
                        Console.WriteLine("  跳过（已存在其他程序创建的阻断规则）：" + path);
                        continue;
                    }

                    var add = engine.AddBlock(path, preset.RuleNameFor(path));

                    if (add.FullyCovered)
                    {
                        blocked++;
                        continue;
                    }

                    if (add.Success)
                    {
                        partial++;
                    }

                    Console.Error.WriteLine("  [部分失败] " + Path.GetFileName(path) + "："
                                            + add.AddedLayers.Count + "/" + Layers.All.Count + " 层");

                    foreach (var failure in add.Failures)
                    {
                        Console.Error.WriteLine("    - " + failure.Layer.Name + "：" + failure.Message);
                    }
                }
            }

            Console.WriteLine();
            Console.WriteLine("已阻断 " + blocked + "/" + result.Found.Count + " 个程序"
                              + (skipped > 0 ? "，跳过 " + skipped + " 个已有其他程序规则的条目" : string.Empty)
                              + (partial > 0 ? "，其中 " + partial + " 个仅部分层生效" : string.Empty) + "。");

            return blocked + skipped == result.Found.Count ? Ok : Failure;
        }

        // --------------------------------------------------------------- status

        private static int Status()
        {
            using (var engine = OpenEngine())
            {
                var apps = engine.GetBlockedApps();
                var filters = apps.Sum(a => a.Filters.Count);
                var persistent = apps.Sum(a => a.Filters.Count(f => f.IsPersistent));
                var complete = apps.Count(a => a.FullyCovered && a.AllBlock);
                var missing = apps.Count(a => !a.FileExists);
                var systemApps = apps.Count(a => a.IsSystem);

                Console.WriteLine("已阻断程序：" + apps.Count + " 个");
                Console.WriteLine("过滤器：" + filters + " 条（持久化 " + persistent + " 条）");
                Console.WriteLine("完整覆盖：" + complete + " 个");
                Console.WriteLine("部分覆盖：" + (apps.Count - complete) + " 个");
                Console.WriteLine("文件缺失：" + missing + " 个");
                Console.WriteLine("系统规则：" + systemApps + " 个程序（只读展示）");
                var bySource = apps
                    .SelectMany(a => a.Filters)
                    .GroupBy(f => f.Source)
                    .OrderByDescending(g => g.Count())
                    .Select(g => g.Key + " " + g.Count() + " 条")
                    .ToArray();
                Console.WriteLine("规则来源：" + (bySource.Length == 0 ? "无" : string.Join("、", bySource)));
                Console.WriteLine("子层：" + (engine.SublayerExists() ? "已创建" : "未创建"));
                return Ok;
            }
        }

        // ----------------------------------------------------------------- dump

        /// <summary>Raw filter dump; handy when rules look wrong or for bug reports.</summary>
        private static int Dump()
        {
            using (var engine = OpenEngine())
            {
                var filters = engine.GetFilters();

                Console.WriteLine("子层：" + (engine.SublayerExists() ? "存在" : "不存在"));
                Console.WriteLine("过滤器：" + filters.Count);
                Console.WriteLine();

                foreach (var f in filters.OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase))
                {
                    Console.WriteLine("  id=" + f.FilterId + " layer=" + f.Layer.Name
                                      + " persistent=" + (f.IsPersistent ? "是" : "否")
                                      + " block=" + (f.IsBlock ? "是" : "否")
                                      + " readonly=" + (f.IsSystem ? "是" : "否"));

                    var name = string.IsNullOrWhiteSpace(f.RuleName) ? "（未命名）" : f.RuleName;
                    Console.WriteLine("      name=" + name + "  source=" + f.Source
                                      + "  key=" + f.FilterKey.ToString("D"));
                    Console.WriteLine("      " + f.Path);
                }

                return Ok;
            }
        }

        // ---------------------------------------------------------------- purge

        private static int Purge()
        {
            using (var engine = new WfpEngine())
            {
                var result = engine.Purge();

                Console.WriteLine("已删除 " + result.FiltersDeleted + " 条过滤器；子层"
                                  + (result.SublayerDeleted ? "已删除" : "不存在") + "。");
                Console.WriteLine("系统已恢复到安装本工具之前的状态。");
                return Ok;
            }
        }

        // ------------------------------------------------------------- selftest

        private static int RunSelfTest()
        {
            var report = SelfTest.Run();

            Console.WriteLine("=== 状态自检 ===");
            foreach (var check in report.Checks)
            {
                Console.WriteLine("  [" + (check.Passed ? "OK" : "!!") + "] " + check.Name + "：" + check.Detail);
            }

            Console.WriteLine();
            Console.WriteLine(report.Passed ? "自检通过。" : "自检发现 " + report.FailedCount + " 处异常。");
            return report.Passed ? Ok : Failure;
        }

        // --------------------------------------------------------------- helper

        private static WfpEngine OpenEngine() => new WfpEngine();

        private static int Unknown(string command)
        {
            Console.Error.WriteLine("未知命令：" + command);
            PrintHelp();
            return Usage;
        }

        /// <summary>Accepts exe paths and .lnk shortcuts (same rules as the GUI drop target).</summary>
        private static string? ResolveTarget(string raw, bool requireExists)
        {
            var expanded = Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"'));

            var fromShortcut = ShortcutResolver.ResolveExecutable(expanded);
            if (fromShortcut != null && (!requireExists || File.Exists(fromShortcut)))
            {
                return fromShortcut;
            }

            return NormalizePath(expanded, requireExists);
        }

        private static string? NormalizePath(string raw, bool requireExists)
        {
            try
            {
                var full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"')));
                return !requireExists || File.Exists(full) ? full : null;
            }
            catch
            {
                return null;
            }
        }

        private static bool Is(string value, params string[] candidates) =>
            candidates.Any(c => string.Equals(c, value, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Makes Chinese output readable regardless of the console code page.
        /// A redirected stream gets UTF-8 without a BOM; an interactive console
        /// switches to code page 65001.
        /// </summary>
        private static void TryUseUtf8Console()
        {
            try
            {
                Console.OutputEncoding = Console.IsOutputRedirected
                    ? new UTF8Encoding(false)
                    : Encoding.UTF8;
            }
            catch
            {
                // Encoding is not settable here; keep the default and carry on.
            }
        }

        private static void PrintHelp()
        {
            var p = ProgramName;
            Console.WriteLine(AppVersion.Display + " — 程序联网阻断工具 (WFP ALE)");
            Console.WriteLine();
            Console.WriteLine("用法：");
            Console.WriteLine("  " + p + " add <路径|快捷方式>    阻断一个或多个程序（.lnk 自动解析）");
            Console.WriteLine("  " + p + " add <路径> --name 名称 同时设置规则名称");
            Console.WriteLine("  " + p + " del <路径> [路径...]   解除指定程序的阻断");
            Console.WriteLine("  " + p + " del --all              解除全部阻断");
            Console.WriteLine("  " + p + " rename <路径> [名称]   设置或清除规则名称");
            Console.WriteLine("  " + p + " scan [--block]         扫描本机磁盘查找清单中的程序（可选直接阻断）");
            Console.WriteLine("  " + p + " status                 查看当前阻断规则统计");
            Console.WriteLine("  " + p + " list                   查看已阻断的程序");
            Console.WriteLine("  " + p + " dump                   输出每条过滤器的标识、授权层及状态");
            Console.WriteLine("  " + p + " purge                  清理全部规则及自定义子层");
            Console.WriteLine("  " + p + " selftest               执行状态自检");
            Console.WriteLine("  " + p + " --version              显示版本号");
            Console.WriteLine();
            Console.WriteLine("说明：");
            Console.WriteLine("  * 在 WFP 的 ALE 授权层按可执行文件身份添加持久化阻断过滤器");
            Console.WriteLine("  * 与 VPN / TUN / 代理无关，按可执行文件路径生效");
            Console.WriteLine("  * 规则存于系统 BFE，重启后仍生效；删除本工具不会解除阻断");
            Console.WriteLine("  * 不带参数运行时打开图形界面");
        }
    }
}
