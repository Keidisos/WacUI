using Windows.Win32;
using Windows.Win32.Foundation;

namespace WacUI.Interop;

/// <summary>Wi-Fi profiles through the documented Native Wifi API (wlanapi.dll).</summary>
public static class WlanProfiles
{
    private const uint ClientVersion = 2; // Windows Vista and later

    /// <summary>
    /// Deletes the profile named <paramref name="profileName"/> on the Wi-Fi interface
    /// <paramref name="interfaceId"/>. Returns the Win32 error (0 when deleted).
    /// </summary>
    public static unsafe uint Delete(Guid interfaceId, string profileName)
    {
        HANDLE client;
        uint negotiated;
        var opened = PInvoke.WlanOpenHandle(ClientVersion, null, &negotiated, &client);
        if (opened != 0)
        {
            return opened;
        }

        try
        {
            fixed (char* name = profileName)
            {
                return PInvoke.WlanDeleteProfile(client, &interfaceId, name, null);
            }
        }
        finally
        {
            PInvoke.WlanCloseHandle(client, null);
        }
    }
}
