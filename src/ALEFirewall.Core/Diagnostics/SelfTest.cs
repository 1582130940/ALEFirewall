using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using ALEFirewall.Core.Wfp;

namespace ALEFirewall.Core.Diagnostics
{
    public sealed class SelfTestCheck
    {
        public SelfTestCheck(string name, bool passed, string detail)
        {
            Name = name;
            Passed = passed;
            Detail = detail;
        }

        public string Name { get; }
        public bool Passed { get; }
        public string Detail { get; }
    }

    public sealed class SelfTestReport
    {
        public SelfTestReport(IReadOnlyList<SelfTestCheck> checks) => Checks = checks;

        public IReadOnlyList<SelfTestCheck> Checks { get; }

        public bool Passed => Checks.All(c => c.Passed);

        public int FailedCount => Checks.Count(c => !c.Passed);
    }

    /// <summary>
    /// Verifies the interop assumptions (struct layout, engine access, AppId
    /// resolution) and reports the current rule state.
    /// </summary>
    public static class SelfTest
    {
        public static SelfTestReport Run()
        {
            var checks = new List<SelfTestCheck>();

            checks.Add(new SelfTestCheck(
                "运行平台",
                IntPtr.Size == 8,
                IntPtr.Size == 8 ? "64 位" : "仅支持 64 位 Windows"));

            checks.Add(new SelfTestCheck(
                "管理员权限",
                Elevation.IsElevated,
                Elevation.IsElevated ? "已提升" : "未提升，无法管理 WFP"));

            CheckSize<FwpmDisplayData0>(checks, "FWPM_DISPLAY_DATA0", 16);
            CheckSize<FwpByteBlob>(checks, "FWP_BYTE_BLOB", 16);
            CheckSize<FwpmSublayer0>(checks, "FWPM_SUBLAYER0", 72);
            CheckSize<FwpValue0>(checks, "FWP_VALUE0", 16);
            CheckSize<FwpmAction0>(checks, "FWPM_ACTION0", 20);
            CheckSize<FwpmFilterCondition0>(checks, "FWPM_FILTER_CONDITION0", 40);
            CheckSize<FwpmFilter0>(checks, "FWPM_FILTER0", 200);
            CheckSize<FwpmFilterEnumTemplate0>(checks, "FWPM_FILTER_ENUM_TEMPLATE0", 72);

            try
            {
                using (var engine = new WfpEngine())
                {
                    checks.Add(new SelfTestCheck("WFP 引擎", true, "已连接 BFE"));

                    var sublayerExists = engine.SublayerExists();
                    checks.Add(new SelfTestCheck(
                        "自定义子层",
                        true,
                        sublayerExists ? "已创建" : "尚未创建（添加规则后创建）"));

                    // Resolve this executable's own AppId: it is guaranteed to
                    // exist and makes the check obviously about the running tool.
                    var self = Process.GetCurrentProcess().MainModule?.FileName;

                    if (self is null || self.Length == 0)
                    {
                        checks.Add(new SelfTestCheck("自身程序身份", false, "无法获取当前程序路径"));
                    }
                    else
                    {
                        try
                        {
                            using (var appId = AppIdBlob.FromFile(self))
                            {
                                checks.Add(new SelfTestCheck(
                                    "自身程序身份",
                                    appId.Size > 0,
                                    appId.Size + " 字节（" + self + "）"));
                            }
                        }
                        catch (Exception ex)
                        {
                            checks.Add(new SelfTestCheck("自身程序身份", false, ex.Message));
                        }
                    }

                    var apps = engine.GetBlockedApps();
                    var filters = apps.Sum(a => a.Filters.Count);
                    checks.Add(new SelfTestCheck(
                        "阻断规则",
                        true,
                        apps.Count + " 个程序 / " + filters + " 条过滤器"));
                }
            }
            catch (Exception ex)
            {
                checks.Add(new SelfTestCheck("WFP 引擎", false, ex.Message));
            }

            return new SelfTestReport(checks);
        }

        private static void CheckSize<T>(List<SelfTestCheck> checks, string name, int expected)
            where T : struct
        {
            var actual = Marshal.SizeOf(typeof(T));
            checks.Add(new SelfTestCheck(
                name,
                actual == expected,
                actual == expected ? actual + " 字节" : "期望 " + expected + "，实际 " + actual));
        }
    }
}
