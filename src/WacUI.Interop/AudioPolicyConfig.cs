using System.Runtime.InteropServices;

namespace WacUI.Interop;

/// <summary>
/// Changes the default audio output. Windows has no documented API for this: it goes through
/// the <b>undocumented</b> IPolicyConfig COM interface (PolicyConfigClient), as EarTrumpet or
/// SoundSwitch do. Approved by the user; failures only make the device list read-only.
/// </summary>
public static class AudioPolicyConfig
{
    private enum ERole
    {
        Console = 0,
        Multimedia = 1,
        Communications = 2,
    }

    /// <summary>Makes <paramref name="deviceId"/> the default for every role. Returns false on failure.</summary>
    public static bool TrySetDefaultEndpoint(string deviceId)
    {
        object? client = null;
        try
        {
            client = new PolicyConfigClient();
            var config = (IPolicyConfig)client;
            foreach (var role in new[] { ERole.Console, ERole.Multimedia, ERole.Communications })
            {
                Marshal.ThrowExceptionForHR(config.SetDefaultEndpoint(deviceId, role));
            }
            return true;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return false;
        }
        finally
        {
            if (client is not null)
            {
                Marshal.ReleaseComObject(client);
            }
        }
    }

    [ComImport]
    [Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class PolicyConfigClient
    {
    }

    // Vtable order matters: only SetDefaultEndpoint is used, the others are placeholders.
    [ComImport]
    [Guid("f8679f50-850a-41cf-9c72-430f290290c8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat(nint a, nint b);
        [PreserveSig] int GetDeviceFormat(nint a, int b, nint c);
        [PreserveSig] int ResetDeviceFormat(nint a);
        [PreserveSig] int SetDeviceFormat(nint a, nint b, nint c);
        [PreserveSig] int GetProcessingPeriod(nint a, int b, nint c, nint d);
        [PreserveSig] int SetProcessingPeriod(nint a, nint b);
        [PreserveSig] int GetShareMode(nint a, nint b);
        [PreserveSig] int SetShareMode(nint a, nint b);
        [PreserveSig] int GetPropertyValue(nint a, int b, nint c, nint d);
        [PreserveSig] int SetPropertyValue(nint a, int b, nint c, nint d);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, ERole role);
        [PreserveSig] int SetEndpointVisibility(nint a, int b);
    }
}
