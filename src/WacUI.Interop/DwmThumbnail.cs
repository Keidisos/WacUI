using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;

namespace WacUI.Interop;

/// <summary>
/// A live picture of another app's window, drawn by DWM into one of our windows (documented
/// DWM thumbnail API, the one the taskbar previews use). DWM draws it above the window's own
/// content, at a rectangle given in physical pixels of the destination's client area.
/// </summary>
public sealed class DwmThumbnail : IDisposable
{
    // DWM_TNP_* flags (dwmapi.h).
    private const uint RectDestination = 0x1;
    private const uint Opacity = 0x4;
    private const uint Visible = 0x8;
    private const uint SourceClientAreaOnly = 0x10;

    private nint _handle;

    private DwmThumbnail(nint handle) => _handle = handle;

    /// <summary>Registers a thumbnail of <paramref name="source"/> in <paramref name="destination"/>; null if DWM refuses.</summary>
    public static DwmThumbnail? Create(nint destination, nint source) =>
        PInvoke.DwmRegisterThumbnail(new HWND(destination), new HWND(source), out var handle).Succeeded && handle != 0
            ? new DwmThumbnail(handle)
            : null;

    /// <summary>Size of the source window in pixels (what the thumbnail will show), or null.</summary>
    public (int Width, int Height)? SourceSize =>
        _handle != 0 && PInvoke.DwmQueryThumbnailSourceSize(_handle, out var size).Succeeded && size.Width > 0 && size.Height > 0
            ? (size.Width, size.Height)
            : null;

    /// <summary>Shows the thumbnail at <paramref name="destination"/> (client pixels), with an opacity from 0 to 255.</summary>
    public bool Update(PixelRect destination, byte opacity, bool visible = true)
    {
        if (_handle == 0)
        {
            return false;
        }

        var properties = new DWM_THUMBNAIL_PROPERTIES
        {
            dwFlags = RectDestination | Opacity | Visible | SourceClientAreaOnly,
            rcDestination = new RECT(destination.Left, destination.Top, destination.Right, destination.Bottom),
            opacity = opacity,
            fVisible = visible,
            fSourceClientAreaOnly = false,
        };
        return PInvoke.DwmUpdateThumbnailProperties(_handle, in properties).Succeeded;
    }

    public void Dispose()
    {
        if (_handle != 0)
        {
            PInvoke.DwmUnregisterThumbnail(_handle);
            _handle = 0;
        }
    }
}
