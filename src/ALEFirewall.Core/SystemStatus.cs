using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ALEFirewall.Core;

/// <summary>Point-in-time view of the machine, shown in the status bar.</summary>
public sealed class SystemStatus
{
    public string MachineName { get; init; } = string.Empty;

    /// <summary>Every usable IPv4 address, primary first.</summary>
    public IReadOnlyList<string> Ipv4Addresses { get; init; } = [];

    public bool FirewallEnabled { get; init; }
    public bool ProxyEnabled { get; init; }
    public string? ProxyServer { get; init; }
    public string? ProxySoftware { get; init; }
    public bool Elevated { get; init; }

    /// <summary>
    /// The address a human cares about: the one on the interface that carries the
    /// default route. Machines routinely have several NICs (VMware, Hyper-V, WSL,
    /// VPN), and listing them all overflows the status bar.
    /// </summary>
    public string? PrimaryIpv4 => Ipv4Addresses.Count == 0 ? null : Ipv4Addresses[0];

    /// <summary>Primary address only; full list is available via <see cref="IpDetail"/>.</summary>
    public string IpText => PrimaryIpv4 ?? "无 IPv4 地址";

    /// <summary>Full list, for the status bar tooltip.</summary>
    public string IpDetail => Ipv4Addresses.Count == 0
        ? "未检测到 IPv4 地址"
        : string.Join(Environment.NewLine, Ipv4Addresses);

    public string FirewallText => FirewallEnabled ? "已开启" : "已关闭";

    public string ProxyText => ProxyEnabled
        ? ProxySoftware is null ? $"已开启 {ProxyServer}" : $"已开启 · {ProxySoftware}"
        : ProxySoftware is null ? "未开启" : $"未开启 · 检测到 {ProxySoftware}";
}

/// <summary>
/// Reads and toggles the two OS-level switches that interact with per-app
/// blocking: Windows Firewall and the system (WinINet) proxy.
/// </summary>
/// <remarks>
/// Firewall state comes from <c>INetFwPolicy2</c> rather than parsing
/// <c>netsh</c> output, because that output is localized and breaks on non-English
/// Windows. Proxy state lives in the current user's registry key and is changed
/// directly by the UI process, which needs no elevation.
/// </remarks>
public static class SystemStatusReader
{
    private const int InternetOptionRefresh = 37;
    private const int InternetOptionSettingsChanged = 39;

    private const string ProxyKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";

    /// <summary>Process names of common proxy clients, lower-case.</summary>
    private static readonly string[] KnownProxyClients =
    [
        "clash", "clash-verge", "clashverge", "mihomo", "verge-mihomo",
        "v2ray", "v2rayn", "xray", "sing-box", "nekoray", "nekobox",
        "shadowsocks", "ss-local", "ssr", "qv2ray", "hiddify",
        "surge", "proxifier", "netch", "sstap", "trojan",
        "fiddler", "charles", "mitmproxy", "burp",
    ];

    public static SystemStatus Read()
    {
        var proxy = ReadProxyState();

        return new SystemStatus
        {
            MachineName = Environment.MachineName,
            Ipv4Addresses = GetIpv4Addresses(),
            FirewallEnabled = GetFirewallEnabled(),
            ProxyEnabled = proxy.Enabled,
            ProxyServer = proxy.Server,
            ProxySoftware = DetectProxySoftware(),
            Elevated = Elevation.IsElevated,
        };
    }

    // ------------------------------------------------------------------ IP

    /// <summary>
    /// IPv4 addresses, ordered so index 0 is the one on the default-route
    /// interface. Virtual adapters (VMware/Hyper-V/WSL/VPN) come last, because on
    /// a developer machine they are usually the majority and never the answer.
    /// </summary>
    private static IReadOnlyList<string> GetIpv4Addresses()
    {
        try
        {
            var candidates = new List<(string Address, int Score)>();

            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up)
                {
                    continue;
                }

                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                IPInterfaceProperties properties;
                try
                {
                    properties = nic.GetIPProperties();
                }
                catch
                {
                    continue;
                }

                var hasGateway = properties.GatewayAddresses.Any(
                    g => g.Address.AddressFamily == AddressFamily.InterNetwork
                         && !g.Address.Equals(System.Net.IPAddress.Any));

                // Lower score wins: routed physical NICs first, virtual adapters last.
                var score = (hasGateway ? 0 : 10) + (IsVirtual(nic) ? 20 : 0);

                foreach (var unicast in properties.UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork)
                    {
                        continue;
                    }

                    if (System.Net.IPAddress.IsLoopback(unicast.Address))
                    {
                        continue;
                    }

                    var text = unicast.Address.ToString();
                    if (text.StartsWith("169.254.", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    candidates.Add((text, score));
                }
            }

            return candidates
                .OrderBy(c => c.Score)
                .Select(c => c.Address)
                .Distinct()
                .ToArray();
        }
        catch
        {
            return [];
        }
    }

    private static bool IsVirtual(NetworkInterface nic)
    {
        var haystack = nic.Name + " " + nic.Description;

        string[] markers =
        [
            "vmware", "virtualbox", "hyper-v", "vethernet", "wsl", "docker",
            "tap-", "tun", "loopback", "bluetooth", "npcap", "wireguard", "openvpn",
        ];

        return markers.Any(m => haystack.IndexOf(m, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    // ------------------------------------------------------------ firewall

    /// <summary>
    /// True only when all three firewall profiles are on.
    /// </summary>
    /// <remarks>
    /// Uses late binding against <c>HNetCfg.FwPolicy2</c> rather than an interop
    /// interface declaration. A hand-written INetFwPolicy2 projection needs an
    /// exact vtable match; on .NET Framework the QueryInterface fails with
    /// E_NOINTERFACE, which surfaced as a bogus "firewall off". Late binding has
    /// no such dependency and works on every Windows version this app targets.
    /// </remarks>
    public static bool GetFirewallEnabled()
    {
        object? policy = null;
        try
        {
            policy = CreateFirewallPolicy();
            if (policy == null)
            {
                return false;
            }

            foreach (var profile in Profiles)
            {
                // A single disabled profile is enough to let traffic through.
                if (!IsProfileEnabled(policy, profile))
                {
                    return false;
                }
            }

            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            Release(policy);
        }
    }

    /// <summary>Enables or disables all three firewall profiles. Requires elevation.</summary>
    public static void SetFirewallEnabled(bool enabled)
    {
        object? policy = null;
        try
        {
            policy = CreateFirewallPolicy();
            if (policy == null)
            {
                throw new InvalidOperationException("无法访问 Windows 防火墙配置");
            }

            foreach (var profile in Profiles)
            {
                SetProfileEnabled(policy, profile, enabled);
            }
        }
        finally
        {
            Release(policy);
        }
    }

    private static object? CreateFirewallPolicy()
    {
        var type = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
        return type == null ? null : Activator.CreateInstance(type);
    }

    private static bool IsProfileEnabled(object policy, int profile)
    {
        var value = policy.GetType().InvokeMember(
            "FirewallEnabled",
            BindingFlags.GetProperty,
            null,
            policy,
            new object[] { profile });

        return value is bool enabled && enabled;
    }

    private static void SetProfileEnabled(object policy, int profile, bool enabled)
    {
        policy.GetType().InvokeMember(
            "FirewallEnabled",
            BindingFlags.SetProperty,
            null,
            policy,
            new object[] { profile, enabled });
    }

    private static void Release(object? instance)
    {
        if (instance != null && Marshal.IsComObject(instance))
        {
            Marshal.FinalReleaseComObject(instance);
        }
    }

    // NET_FW_PROFILE2_* values.
    private static readonly int[] Profiles = { 1, 2, 4 };

    // --------------------------------------------------------------- proxy

    private readonly record struct ProxyState(bool Enabled, string? Server);

    private static ProxyState ReadProxyState()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(ProxyKeyPath);
            if (key is null)
            {
                return new ProxyState(false, null);
            }

            var enabled = key.GetValue("ProxyEnable") is int value && value != 0;

            var server = key.GetValue("ProxyServer") as string;
            var pacUrl = key.GetValue("AutoConfigURL") as string;

            return new ProxyState(enabled, string.IsNullOrWhiteSpace(server) ? pacUrl : server);
        }
        catch
        {
            return new ProxyState(false, null);
        }
    }

    /// <summary>Turns the WinINet proxy on or off and tells running apps to re-read it.</summary>
    public static void SetProxyEnabled(bool enabled)
    {
        using (var key = Registry.CurrentUser.OpenSubKey(ProxyKeyPath, writable: true)
                         ?? Registry.CurrentUser.CreateSubKey(ProxyKeyPath))
        {
            key.SetValue("ProxyEnable", enabled ? 1 : 0, RegistryValueKind.DWord);
        }

        // Without this, browsers keep the old configuration until they restart.
        InternetSetOption(IntPtr.Zero, InternetOptionSettingsChanged, IntPtr.Zero, 0);
        InternetSetOption(IntPtr.Zero, InternetOptionRefresh, IntPtr.Zero, 0);
    }

    private static string? DetectProxySoftware()
    {
        try
        {
            foreach (var process in Process.GetProcesses())
            {
                try
                {
                    var name = process.ProcessName.ToLowerInvariant();

                    foreach (var candidate in KnownProxyClients)
                    {
                        if (name.Contains(candidate))
                        {
                            return process.ProcessName;
                        }
                    }
                }
                catch
                {
                    // Protected process; ignore.
                }
                finally
                {
                    process.Dispose();
                }
            }
        }
        catch
        {
            // Enumeration unavailable.
        }

        return null;
    }

    [DllImport("wininet.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InternetSetOption(IntPtr internet, int option, IntPtr buffer, int bufferLength);
}
