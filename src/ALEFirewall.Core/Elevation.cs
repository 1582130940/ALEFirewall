using System.Security.Principal;

namespace ALEFirewall.Core;

/// <summary>
/// Checks whether the current process runs with an elevated token. WFP filter
/// management requires elevation; the window delegates those calls to its worker,
/// while the CLI relaunches itself elevated on demand.
/// </summary>
public static class Elevation
{
    public static bool IsElevated
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
    }
}
