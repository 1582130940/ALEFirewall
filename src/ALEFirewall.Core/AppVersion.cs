using System.Reflection;

namespace ALEFirewall.Core;

/// <summary>
/// Single source of truth for the running build's version string.
/// </summary>
/// <remarks>
/// The value comes from MSBuild (Directory.Build.props) and reads as
/// <c>major.minor.patch-commit12</c>, e.g. <c>1.0.0-0123456789ab</c>.
///
/// The same string is written into the executable's Product version metadata, so
/// the title bar, the About dialog, <c>--version</c> and the file properties in
/// Explorer all agree. The numeric File version stays <c>1.0.0.0</c> because
/// Windows stores it as four 16-bit integers.
/// </remarks>
public static class AppVersion
{
    public static string Current { get; } = ReadVersion();

    /// <summary>e.g. "ALE Firewall 1.0.0-0123456789ab".</summary>
    public static string Display => $"ALE Firewall {Current}";

    private static string ReadVersion()
    {
        var assembly = typeof(AppVersion).Assembly;

        var informational = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;

        if (!string.IsNullOrWhiteSpace(informational))
        {
            // Some toolchains append "+<sha>"; the commit is already in our suffix.
            var value = informational!;
            var plus = value.IndexOf('+');
            return plus > 0 ? value.Substring(0, plus) : value;
        }

        return assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    }
}
