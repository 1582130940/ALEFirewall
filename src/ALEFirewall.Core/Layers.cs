namespace ALEFirewall.Core;

/// <summary>
/// The four ALE authorization layers that together cover all unicast traffic
/// for a process: outbound/inbound over IPv4/IPv6.
/// </summary>
/// <remarks>
/// ALE (Application Layer Enforcement) layers are evaluated after the process
/// image identity is known but before routing decisions are made. A BLOCK
/// filter on <c>FWPM_CONDITION_ALE_APP_ID</c> therefore applies regardless of
/// VPN, proxy, TUN adapter or which interface the traffic would use.
/// </remarks>
public static class Layers
{
    public static NetworkLayer OutboundV4 { get; } = new(
        new Guid("c38d57d1-05a7-4c33-904f-7fbceee60e82"),
        "ALE_AUTH_CONNECT_V4",
        "出站 IPv4",
        NetworkDirection.Outbound,
        "IPv4");

    public static NetworkLayer OutboundV6 { get; } = new(
        new Guid("4a72393b-319f-44bc-84c3-ba54dcb3b6b4"),
        "ALE_AUTH_CONNECT_V6",
        "出站 IPv6",
        NetworkDirection.Outbound,
        "IPv6");

    public static NetworkLayer InboundV4 { get; } = new(
        new Guid("e1cd9fe7-f4b5-4273-96c0-592e487b8650"),
        "ALE_AUTH_RECV_ACCEPT_V4",
        "入站 IPv4",
        NetworkDirection.Inbound,
        "IPv4");

    public static NetworkLayer InboundV6 { get; } = new(
        new Guid("a3b42c97-9f04-4672-b87e-cee9c483257f"),
        "ALE_AUTH_RECV_ACCEPT_V6",
        "入站 IPv6",
        NetworkDirection.Inbound,
        "IPv6");

    public static IReadOnlyList<NetworkLayer> All { get; } =
        [OutboundV4, OutboundV6, InboundV4, InboundV6];
}
