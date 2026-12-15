using WacUI.Core.Network;

namespace WacUI.ViewModels;

/// <summary>Segoe Fluent Icons code points used by the status items.</summary>
internal static class StatusGlyphs
{
    public const string Muted = "";
    public const string Ethernet = "";
    public const string Offline = "";
    public const string Bluetooth = "";
    public const string Lock = "";
    public const string Check = "";
    public const string WifiFull = "";

    private static readonly string[] Volume = ["", "", "", ""];
    private static readonly string[] Wifi = ["", "", "", "", ""];

    public static string ForVolume(int level, bool muted) =>
        muted ? Muted : Volume[Math.Clamp(level, 0, 3)];

    public static string ForWifi(int bars) => Wifi[Math.Clamp(bars, 0, 4)];

    public static string ForConnection(NetworkState state) => state.Kind switch
    {
        ConnectionKind.None => Offline,
        ConnectionKind.WiFi or ConnectionKind.Cellular => ForWifi(state.SignalBars),
        _ => Ethernet,
    };
}
