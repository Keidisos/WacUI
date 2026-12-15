using WacUI.Core.Network;

namespace WacUI.Core.Tests.Network;

public sealed class NetworkModelsTests
{
    [Fact]
    public void Summary_Disconnected() =>
        Assert.Equal("Non connecté", NetworkState.Disconnected.Summary);

    [Fact]
    public void Summary_WifiShowsSsid() =>
        Assert.Equal("Maison", new NetworkState(ConnectionKind.WiFi, true, "Maison", 3).Summary);

    [Fact]
    public void Summary_Ethernet() =>
        Assert.Equal("Ethernet · connecté", new NetworkState(ConnectionKind.Ethernet, true, "Réseau 2", 0).Summary);

    [Fact]
    public void Summary_NoInternet() =>
        Assert.Equal("Maison · pas d'accès à Internet", new NetworkState(ConnectionKind.WiFi, false, "Maison", 2).Summary);

    [Fact]
    public void Normalize_DeduplicatesBySsidKeepingStrongestSignal()
    {
        var result = WifiNetworks.Normalize(
        [
            new WifiNetwork("Box", 1, true, false),
            new WifiNetwork("Box", 3, true, false),
        ]);

        var box = Assert.Single(result);
        Assert.Equal(3, box.SignalBars);
    }

    [Fact]
    public void Normalize_KeepsConnectedFlagFromAnyBssid()
    {
        var result = WifiNetworks.Normalize(
        [
            new WifiNetwork("Box", 4, true, false),
            new WifiNetwork("Box", 2, true, true),
        ]);

        Assert.True(Assert.Single(result).IsConnected);
    }

    [Fact]
    public void Normalize_DropsHiddenNetworksAndSortsConnectedThenSignalThenName()
    {
        var result = WifiNetworks.Normalize(
        [
            new WifiNetwork("", 4, true, false),
            new WifiNetwork("Zeta", 2, true, false),
            new WifiNetwork("alpha", 2, false, false),
            new WifiNetwork("Strong", 4, true, false),
            new WifiNetwork("Home", 1, true, true),
        ]);

        Assert.Equal(["Home", "Strong", "alpha", "Zeta"], result.Select(n => n.Ssid));
    }
}
