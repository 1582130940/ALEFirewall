using System.Runtime.InteropServices;
using System.Text;

namespace ALEFirewall.Core.Wfp;

/// <summary>
/// Constants shared by the Windows Filtering Platform (WFP) calls we use.
/// Values mirror the Windows SDK headers (fwptypes.h / fwpmu.h).
/// </summary>
internal static class WfpConstants
{
    public const string Library = "fwpuclnt.dll";

    // Win32 / WFP status codes.
    public const uint ErrorSuccess = 0;
    public const uint ErrorNotFound = 1168;              // ERROR_NOT_FOUND
    public const uint ECalloutNotFound = 0x80320001;      // FWP_E_CALLOUT_NOT_FOUND
    public const uint EConditionNotFound = 0x80320002;    // FWP_E_CONDITION_NOT_FOUND
    public const uint EFilterNotFound = 0x80320003;       // FWP_E_FILTER_NOT_FOUND
    public const uint ELayerNotFound = 0x80320004;        // FWP_E_LAYER_NOT_FOUND
    public const uint EProviderNotFound = 0x80320005;     // FWP_E_PROVIDER_NOT_FOUND
    public const uint EProviderContextNotFound = 0x80320006;
    public const uint ESublayerNotFound = 0x80320007;     // FWP_E_SUBLAYER_NOT_FOUND
    public const uint ENotFound = 0x80320008;             // FWP_E_NOT_FOUND
    public const uint EAlreadyExists = 0x80320009;        // FWP_E_ALREADY_EXISTS

    // FWP_DATA_TYPE
    public const uint FwpEmpty = 0;
    public const uint FwpByteBlob = 12;            // FWP_BYTE_BLOB_TYPE

    // FWP_MATCH_TYPE
    public const uint FwpMatchEqual = 0;

    // FWP_ACTION_TYPE
    public const uint FwpActionBlock = 0x00001001; // FWP_ACTION_FLAG_TERMINATING | FWP_ACTION_TYPE_BLOCK

    // FWPM_FILTER_FLAGS / FWPM_SUBLAYER_FLAGS
    public const uint FilterFlagPersistent = 0x00000001;
    public const uint SublayerFlagPersistent = 0x00000001;

    // FWP_FILTER_ENUM_TYPE
    public const uint FwpFilterEnumFullyContained = 0;

    // RPC_C_AUTHN_WINNT: authenticate to BFE with the local machine account.
    public const uint RpcCAuthnWinnt = 10;

    /// <summary>Highest possible sublayer weight, so our filters win over built-in sublayers.</summary>
    public const ushort SublayerWeight = ushort.MaxValue;

    public const string SublayerName = "ALE Firewall Persistent Sublayer";
    public const string SublayerDescription = "Persistent per-application network block rules managed by ALE Firewall";

    /// <summary>Display-name prefix that lets us recognise our own filters.</summary>
    public const string FilterNamePrefix = "ALEFirewall|";

    /// <summary>
    /// Prefix used by AppBlock 2.x. Filters carrying it are read as-is and can be
    /// removed, but are never rewritten.
    /// </summary>
    public const string LegacyFilterNamePrefix = "AppBlock|";

    /// <summary>Both prefixes, newest first.</summary>
    public static readonly string[] AllFilterNamePrefixes = [FilterNamePrefix, LegacyFilterNamePrefix];

    /// <summary>
    /// FWPM_CONDITION_ALE_APP_ID — identifies the process by the image path it was launched from.
    /// This is evaluated before routing, so the block is independent of VPN / proxy / interface.
    /// </summary>
    public static readonly Guid ConditionAleAppId = new("d78e1e87-8644-4ea5-9437-d809ecefc971");

    /// <summary>Stable sublayer key so rules survive restarts and remain shared across versions.</summary>
    public static readonly Guid SublayerKey = new("e0a1c6d2-5b8f-4c31-9a7e-2f4d6b8c1a03");

    /// <summary>Built-in Windows Defender Firewall service-hardening sublayer.</summary>
    public static readonly Guid SublayerKeyMpssvcWsh = new("b3cdd441-af90-41ba-a745-7c6008ff2300");

    /// <summary>Built-in Windows Defender Firewall sublayer.</summary>
    public static readonly Guid SublayerKeyMpssvcWf = new("b3cdd441-af90-41ba-a745-7c6008ff2301");
}

/// <summary>
/// Raised for a failed WFP call. Carries the raw native status so callers can
/// distinguish "not found" style outcomes from real failures.
/// </summary>
public sealed class WfpException : Exception
{
    public uint NativeError { get; }

    public WfpException(string message, uint nativeError)
        : base($"{message} (0x{nativeError:X8})")
    {
        NativeError = nativeError;
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct FwpmDisplayData0
{
    public IntPtr Name;
    public IntPtr Description;
}

[StructLayout(LayoutKind.Sequential)]
internal struct FwpByteBlob
{
    public uint Size;
    public IntPtr Data;
}

/// <summary>FWP_VALUE0 / FWP_CONDITION_VALUE0 share the same memory layout.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct FwpValue0
{
    public uint Type;
    public IntPtr Value;
}

[StructLayout(LayoutKind.Sequential)]
internal struct FwpmFilterCondition0
{
    public Guid FieldKey;
    public uint MatchType;
    public FwpValue0 ConditionValue;
}

[StructLayout(LayoutKind.Sequential)]
internal struct FwpmAction0
{
    public uint Type;
    public Guid FilterType;
}

[StructLayout(LayoutKind.Sequential)]
internal struct FwpmSublayer0
{
    public Guid SubLayerKey;
    public FwpmDisplayData0 DisplayData;
    public uint Flags;
    public IntPtr ProviderKey;
    public FwpByteBlob ProviderData;
    public ushort Weight;
}

/// <summary>Union field of <c>FWPM_FILTER0</c>: 8-byte raw context or 16-byte GUID.</summary>
[StructLayout(LayoutKind.Explicit, Size = 16)]
internal struct FwpmFilterContext0
{
    [FieldOffset(0)]
    public ulong RawContext;

    [FieldOffset(0)]
    public Guid ProviderContextKey;
}

[StructLayout(LayoutKind.Sequential)]
internal struct FwpmFilter0
{
    public Guid FilterKey;
    public FwpmDisplayData0 DisplayData;
    public uint Flags;
    public IntPtr ProviderKey;
    public FwpByteBlob ProviderData;
    public Guid LayerKey;
    public Guid SubLayerKey;
    public FwpValue0 Weight;
    public uint NumFilterConditions;
    public IntPtr FilterCondition;
    public FwpmAction0 Action;
    public FwpmFilterContext0 Context;
    public IntPtr Reserved;
    public ulong FilterId;
    public FwpValue0 EffectiveWeight;
}

[StructLayout(LayoutKind.Sequential)]
internal struct FwpmFilterEnumTemplate0
{
    public IntPtr ProviderKey;
    public Guid LayerKey;
    public uint EnumType;
    public uint Flags;
    public IntPtr ProviderContextTemplate;
    public uint NumFilterConditions;
    public IntPtr FilterCondition;
    public uint ActionMask;
    public IntPtr CalloutKey;
}

internal static class NativeMethods
{
    [DllImport(WfpConstants.Library, ExactSpelling = true)]
    public static extern uint FwpmEngineOpen0(
        [MarshalAs(UnmanagedType.LPWStr)] string? serverName,
        uint authnService,
        IntPtr authIdentity,
        IntPtr session,
        out IntPtr engineHandle);

    [DllImport(WfpConstants.Library, ExactSpelling = true)]
    public static extern uint FwpmEngineClose0(IntPtr engineHandle);

    [DllImport(WfpConstants.Library, ExactSpelling = true)]
    public static extern uint FwpmSubLayerAdd0(
        IntPtr engineHandle,
        ref FwpmSublayer0 subLayer,
        IntPtr sd);

    [DllImport(WfpConstants.Library, ExactSpelling = true)]
    public static extern uint FwpmSubLayerGetByKey0(
        IntPtr engineHandle,
        ref Guid key,
        out IntPtr subLayer);

    [DllImport(WfpConstants.Library, ExactSpelling = true)]
    public static extern uint FwpmSubLayerDeleteByKey0(IntPtr engineHandle, ref Guid key);

    [DllImport(WfpConstants.Library, ExactSpelling = true)]
    public static extern uint FwpmFilterAdd0(
        IntPtr engineHandle,
        ref FwpmFilter0 filter,
        IntPtr sd,
        out ulong id);

    [DllImport(WfpConstants.Library, ExactSpelling = true)]
    public static extern uint FwpmFilterDeleteByKey0(IntPtr engineHandle, ref Guid key);

    [DllImport(WfpConstants.Library, ExactSpelling = true)]
    public static extern uint FwpmFilterCreateEnumHandle0(
        IntPtr engineHandle,
        ref FwpmFilterEnumTemplate0 enumTemplate,
        out IntPtr enumHandle);

    [DllImport(WfpConstants.Library, ExactSpelling = true)]
    public static extern uint FwpmFilterEnum0(
        IntPtr engineHandle,
        IntPtr enumHandle,
        uint numEntriesRequested,
        out IntPtr entries,
        out uint numEntriesReturned);

    [DllImport(WfpConstants.Library, ExactSpelling = true)]
    public static extern uint FwpmFilterDestroyEnumHandle0(IntPtr engineHandle, ref IntPtr enumHandle);

    [DllImport(WfpConstants.Library, ExactSpelling = true)]
    public static extern uint FwpmGetAppIdFromFileName0(
        [MarshalAs(UnmanagedType.LPWStr)] string fileName,
        out IntPtr appId);

    [DllImport(WfpConstants.Library, ExactSpelling = true)]
    public static extern void FwpmFreeMemory0(ref IntPtr p);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern uint QueryDosDeviceW(
        string lpDeviceName,
        StringBuilder lpTargetPath,
        uint ucchMax);
}
