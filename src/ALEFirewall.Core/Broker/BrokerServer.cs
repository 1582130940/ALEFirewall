using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;

namespace ALEFirewall.Core.Broker
{
    /// <summary>
    /// Elevated worker. The window runs at the user's normal integrity level (so
    /// Explorer drag-and-drop works) and sends every WFP operation here over a
    /// named pipe.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The pipe is created by the un-elevated window and this process connects to
    /// it. That direction matters: a pipe created by a high-integrity process
    /// carries a high mandatory label, and a medium-integrity client is then
    /// denied access. Creating it at medium integrity and connecting upward avoids
    /// the integrity-level wall.
    /// </para>
    /// <para>
    /// The window passes a random token on the command line; the first line written
    /// here must match it, which proves this process is the one the window started.
    /// </para>
    /// </remarks>
    public static class BrokerServer
    {
        public static int Run(string pipeName, string token)
        {
            using (var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.None))
            {
                try
                {
                    pipe.Connect(30_000);
                }
                catch
                {
                    // The window went away before we attached.
                    return 4;
                }

                var encoding = new UTF8Encoding(false);
                using (var reader = new StreamReader(pipe, encoding))
                using (var writer = new StreamWriter(pipe, encoding) { AutoFlush = true })
                {
                    writer.WriteLine(token);

                    WfpEngine? engine = null;
                    try
                    {
                        string? line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            var request = BrokerJson.Deserialize<BrokerRequest>(line);
                            if (request == null)
                            {
                                Write(writer, new BrokerResponse { Ok = false, Error = "无法解析请求" });
                                continue;
                            }

                            if (request.Command == BrokerCommands.Shutdown)
                            {
                                Write(writer, new BrokerResponse { Ok = true });
                                break;
                            }

                            if (engine == null)
                            {
                                string? openError;
                                engine = TryOpenEngine(out openError);
                                if (engine == null)
                                {
                                    Write(writer, new BrokerResponse { Ok = false, Error = openError });
                                    continue;
                                }
                            }

                            Write(writer, Handle(engine, request));
                        }
                    }
                    catch (IOException)
                    {
                        // Window closed the pipe; nothing left to do.
                    }
                    finally
                    {
                        if (engine != null)
                        {
                            engine.Dispose();
                        }
                    }
                }
            }

            return 0;
        }

        private static WfpEngine? TryOpenEngine(out string? error)
        {
            try
            {
                error = null;
                return new WfpEngine();
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
        }

        private static BrokerResponse Handle(WfpEngine engine, BrokerRequest request)
        {
            var notices = new List<string>();
            var skipped = 0;

            try
            {
                switch (request.Command)
                {
                    case BrokerCommands.Add:
                        var foreign = request.SkipForeignExisting
                            ? engine.GetOtherBlockedPaths()
                            : null;

                        foreach (var target in request.Targets)
                        {
                            try
                            {
                                if (foreign != null && foreign.Contains(target.Path))
                                {
                                    skipped++;
                                    continue;
                                }

                                var result = engine.AddBlock(target.Path, target.RuleName);
                                if (!result.FullyCovered)
                                {
                                    notices.Add(Path.GetFileName(target.Path) + " 仅 "
                                                + result.AddedLayers.Count + "/" + Layers.All.Count + " 层");
                                }

                                foreach (var failure in result.Failures)
                                {
                                    notices.Add(failure.Layer.Name + "：" + failure.Message);
                                }
                            }
                            catch (Exception ex)
                            {
                                // One bad path must not abort the rest of the batch.
                                notices.Add(Path.GetFileName(target.Path) + "：" + ex.Message);
                            }
                        }

                        break;

                    case BrokerCommands.Remove:
                        foreach (var target in request.Targets)
                        {
                            try
                            {
                                if (engine.RemoveBlock(target.Path) == 0)
                                {
                                    notices.Add(Path.GetFileName(target.Path) + "：未找到对应的阻断规则");
                                }
                            }
                            catch (Exception ex)
                            {
                                notices.Add(Path.GetFileName(target.Path) + "：" + ex.Message);
                            }
                        }

                        break;

                    case BrokerCommands.Rename:
                        foreach (var target in request.Targets)
                        {
                            try
                            {
                                if (!engine.RenameRule(target.Path, target.RuleName))
                                {
                                    notices.Add(Path.GetFileName(target.Path) + "：未找到对应的阻断规则");
                                }
                            }
                            catch (Exception ex)
                            {
                                notices.Add(Path.GetFileName(target.Path) + "：" + ex.Message);
                            }
                        }

                        break;

                    case BrokerCommands.Purge:
                        var purge = engine.Purge();
                        notices.Add("已清理 " + purge.FiltersDeleted + " 条过滤器，子层"
                                    + (purge.SublayerDeleted ? "已删除。" : "不存在。"));
                        break;

                    case BrokerCommands.SetFirewall:
                        SystemStatusReader.SetFirewallEnabled(request.Enabled);
                        notices.Add(request.Enabled ? "已开启 Windows 防火墙。" : "已关闭 Windows 防火墙。");
                        break;

                    case BrokerCommands.SelfTest:
                        var report = Diagnostics.SelfTest.Run();
                        return Snapshot(engine, report.Passed, null, notices, report.Checks
                            .Select(c => new CheckSnapshot { Name = c.Name, Passed = c.Passed, Detail = c.Detail })
                            .ToArray(), skipped);

                    case BrokerCommands.Hello:
                        break;

                    default:
                        return new BrokerResponse { Ok = false, Error = "未知命令：" + request.Command };
                }

                return Snapshot(engine, true, null, notices, new CheckSnapshot[0], skipped);
            }
            catch (Exception ex)
            {
                return Snapshot(engine, false, ex.Message, notices, new CheckSnapshot[0], skipped);
            }
        }

        private static BrokerResponse Snapshot(
            WfpEngine engine,
            bool ok,
            string? error,
            List<string> notices,
            CheckSnapshot[] checks,
            int skipped = 0)
        {
            var apps = new List<AppSnapshot>();

            try
            {
                foreach (var app in WfpEngine.GetBlockedApps(engine.GetFilters()))
                {
                    apps.Add(new AppSnapshot
                    {
                        Path = app.Path,
                        FileName = app.FileName,
                        RuleName = app.RuleName,
                        FileExists = app.FileExists,
                        CoveredLayers = app.CoveredLayerCount,
                        TotalLayers = Layers.All.Count,
                        AllBlock = app.AllBlock,
                        AllPersistent = app.AllPersistent,
                        Source = app.SourceText,
                        CanRename = app.CanRename,
                        CanRemove = app.CanRemove,
                        System = app.IsSystem,
                        Filters = app.Filters.Count,
                        PersistentFilters = app.Filters.Count(f => f.IsPersistent),
                    });
                }
            }
            catch (Exception ex)
            {
                if (error == null)
                {
                    error = ex.Message;
                    ok = false;
                }
            }

            return new BrokerResponse
            {
                Ok = ok,
                Error = error,
                Notices = notices.ToArray(),
                Apps = apps.ToArray(),
                Checks = checks,
                Skipped = skipped,
            };
        }

        private static void Write(StreamWriter writer, BrokerResponse response) =>
            writer.WriteLine(BrokerJson.Serialize(response));
    }
}
