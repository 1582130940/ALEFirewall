using System.Security.Cryptography;
using System.Text;

namespace ALEFirewall.Core;

/// <summary>
/// Derives stable WFP filter keys from (application path, layer).
/// </summary>
/// <remarks>
/// The key is a deterministic 128-bit id, so the same app/layer pair always maps
/// to the same filter — that is what makes "add" idempotent and "remove"
/// possible without keeping a local database.
///
/// Two schemes exist:
/// <list type="bullet">
///   <item><c>ALEFirewall|v1|</c> — current.</item>
///   <item><c>AppBlock|v1|</c> — AppBlock 2.x. Kept so those filters can be
///   located and deleted; they are read as-is and never rewritten.</item>
/// </list>
/// MD5 is used purely as a fast, deterministic id function over a short string;
/// it is not a security primitive here.
/// </remarks>
internal static class FilterKeys
{
    private const string SchemePrefix = "ALEFirewall|v1|";
    private const string LegacySchemePrefix = "AppBlock|v1|";

    public static Guid For(string fullPath, Guid layerKey) =>
        Derive(SchemePrefix, fullPath, layerKey);

    /// <summary>The key AppBlock 2.x would have used for this path/layer.</summary>
    public static Guid LegacyFor(string fullPath, Guid layerKey) =>
        Derive(LegacySchemePrefix, fullPath, layerKey);

    private static Guid Derive(string prefix, string fullPath, Guid layerKey)
    {
        var material = prefix
            + fullPath.Trim().ToLowerInvariant()
            + "|"
            + layerKey.ToString("D");

        using (var md5 = MD5.Create())
        {
            var hash = md5.ComputeHash(Encoding.Unicode.GetBytes(material));
            return new Guid(hash);
        }
    }
}
