using System.ComponentModel;
using System.Runtime.InteropServices;
using ALEFirewall.Core.Wfp;

namespace ALEFirewall.Core;

/// <summary>
/// Owns the unmanaged AppId blob returned by <c>FwpmGetAppIdFromFileName0</c>.
/// The blob is the canonical identity WFP compares against for
/// <c>FWPM_CONDITION_ALE_APP_ID</c>.
/// </summary>
internal sealed class AppIdBlob : IDisposable
{
    private IntPtr _handle;

    private AppIdBlob(IntPtr handle) => _handle = handle;

    public IntPtr Pointer => _handle;

    public uint Size => Marshal.PtrToStructure<FwpByteBlob>(_handle).Size;

    public static AppIdBlob FromFile(string fullPath)
    {
        var status = NativeMethods.FwpmGetAppIdFromFileName0(fullPath, out var handle);
        if (status != WfpConstants.ErrorSuccess)
        {
            throw new Win32Exception(
                (int)status,
                $"无法解析程序身份，文件可能不存在：{fullPath}");
        }

        if (handle == IntPtr.Zero)
        {
            throw new Win32Exception(0, $"系统未返回程序身份：{fullPath}");
        }

        return new AppIdBlob(handle);
    }

    public void Dispose()
    {
        if (_handle == IntPtr.Zero)
        {
            return;
        }

        NativeMethods.FwpmFreeMemory0(ref _handle);
        _handle = IntPtr.Zero;
    }
}
