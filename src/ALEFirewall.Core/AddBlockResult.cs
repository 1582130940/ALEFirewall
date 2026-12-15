using System.Runtime.InteropServices;

namespace ALEFirewall.Core;

/// <summary>Names shown for the program that created a rule.</summary>
public static class FilterSources
{
    public const string AleFirewall = "ALE Firewall";
    public const string AppBlock = "AppBlock";
    public const string WindowsServiceHardening = "Windows 服务强化";
    public const string WindowsFirewall = "Windows 防火墙";
    public const string Unknown = "未知来源";
}

/// <summary>One persistent ALE application block filter.</summary>
/// <param name="RuleName">User-facing rule name; empty when the user did not set one.</param>
/// <param name="Source">Program that created the rule, for display.</param>
/// <param name="IsExternal">
/// True when the filter lives in a different sublayer but still blocks an
/// application by ALE AppId; such filters are read and can be removed, but are
/// never recreated or rewritten by this tool.
/// </param>
/// <param name="IsOwn">True when this tool created the filter in its own sublayer.</param>
/// <param name="IsSystem">
/// True for rules managed by Windows itself (for example service-hardening
/// rules) or by another program as a transient filter. They are shown for
/// information only and cannot be edited or removed from this tool.
/// </param>
public sealed record FilterRecord(
    string Path,
    string? RuleName,
    Guid FilterKey,
    NetworkLayer Layer,
    bool IsBlock,
    bool IsPersistent,
    ulong FilterId,
    string Source,
    bool IsExternal = false,
    bool IsOwn = false,
    bool IsSystem = false);

/// <summary>A layer on which installing the filter failed.</summary>
public sealed record LayerFailure(NetworkLayer Layer, string Message);

/// <summary>Outcome of a block request.</summary>
public sealed class AddBlockResult
{
    public AddBlockResult(string path, IReadOnlyList<NetworkLayer> addedLayers, IReadOnlyList<LayerFailure> failures)
    {
        Path = path;
        AddedLayers = addedLayers;
        Failures = failures;
    }

    public string Path { get; }
    public IReadOnlyList<NetworkLayer> AddedLayers { get; }
    public IReadOnlyList<LayerFailure> Failures { get; }

    /// <summary>True when at least one layer was installed; partial coverage is still useful.</summary>
    public bool Success => AddedLayers.Count > 0;

    public bool FullyCovered => AddedLayers.Count == Layers.All.Count;
}

/// <summary>
/// RAII wrapper around an unmanaged buffer: allocates in the constructor and
/// frees deterministically on dispose.
/// </summary>
internal readonly struct NativeBuffer : IDisposable
{
    private NativeBuffer(IntPtr pointer) => Pointer = pointer;

    public IntPtr Pointer { get; }

    public static NativeBuffer StringUni(string? value) =>
        new(Marshal.StringToHGlobalUni(value));

    public static NativeBuffer Struct<T>(T value) where T : struct
    {
        var pointer = Marshal.AllocHGlobal(Marshal.SizeOf<T>());
        Marshal.StructureToPtr(value, pointer, fDeleteOld: false);
        return new NativeBuffer(pointer);
    }

    public void Dispose() => Marshal.FreeHGlobal(Pointer);
}
