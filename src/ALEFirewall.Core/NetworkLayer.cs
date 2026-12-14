namespace ALEFirewall.Core;

/// <summary>
/// One ALE authorization layer we install block filters on.
/// </summary>
/// <param name="Key">WFP layer GUID.</param>
/// <param name="Name">Short technical name, used in logs and diagnostics.</param>
/// <param name="DisplayName">Localised name shown in the UI.</param>
/// <param name="Direction">Whether the layer authorises outbound or inbound traffic.</param>
/// <param name="AddressFamily">"IPv4" or "IPv6".</param>
public sealed record NetworkLayer(
    Guid Key,
    string Name,
    string DisplayName,
    NetworkDirection Direction,
    string AddressFamily)
{
    public override string ToString() => DisplayName;
}

public enum NetworkDirection
{
    Outbound,
    Inbound,
}
