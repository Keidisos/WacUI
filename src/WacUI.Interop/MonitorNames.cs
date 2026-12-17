using Windows.Win32;
using Windows.Win32.Devices.Display;
using Windows.Win32.Foundation;

namespace WacUI.Interop;

/// <summary>
/// The names Windows shows for the connected monitors (Settings › Display), read from their
/// EDID through the documented Display Configuration API (QueryDisplayConfig).
/// </summary>
public static class MonitorNames
{
    /// <summary>Monitor name by GDI device name (\\.\DISPLAY1...), for the active displays.</summary>
    public static unsafe IReadOnlyDictionary<string, string> Get()
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        const QUERY_DISPLAY_CONFIG_FLAGS flags = QUERY_DISPLAY_CONFIG_FLAGS.QDC_ONLY_ACTIVE_PATHS;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (PInvoke.GetDisplayConfigBufferSizes(flags, out var pathCount, out var modeCount) != WIN32_ERROR.ERROR_SUCCESS)
            {
                return names;
            }

            var paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
            var modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
            WIN32_ERROR result;
            fixed (DISPLAYCONFIG_PATH_INFO* pathPointer = paths)
            fixed (DISPLAYCONFIG_MODE_INFO* modePointer = modes)
            {
                result = PInvoke.QueryDisplayConfig(flags, &pathCount, pathPointer, &modeCount, modePointer, null);
            }

            if (result == WIN32_ERROR.ERROR_INSUFFICIENT_BUFFER)
            {
                continue; // displays changed in between: ask again
            }

            if (result != WIN32_ERROR.ERROR_SUCCESS)
            {
                return names;
            }

            for (var i = 0; i < pathCount; i++)
            {
                var path = paths[i];
                var source = new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
                source.header.type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
                source.header.size = (uint)sizeof(DISPLAYCONFIG_SOURCE_DEVICE_NAME);
                source.header.adapterId = path.sourceInfo.adapterId;
                source.header.id = path.sourceInfo.id;
                var target = new DISPLAYCONFIG_TARGET_DEVICE_NAME();
                target.header.type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
                target.header.size = (uint)sizeof(DISPLAYCONFIG_TARGET_DEVICE_NAME);
                target.header.adapterId = path.targetInfo.adapterId;
                target.header.id = path.targetInfo.id;
                if (PInvoke.DisplayConfigGetDeviceInfo(&source.header) != 0 || PInvoke.DisplayConfigGetDeviceInfo(&target.header) != 0)
                {
                    continue;
                }

                var device = source.viewGdiDeviceName.ToString();
                var name = target.monitorFriendlyDeviceName.ToString();
                if (device.Length > 0 && name.Length > 0)
                {
                    names.TryAdd(device, name);
                }
            }

            return names;
        }

        return names;
    }
}
