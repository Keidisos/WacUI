using WacUI.Core.Network;

namespace WacUI.Core.Tests.Network;

public class BluetoothDevicesTests
{
    [Fact]
    public void Merge_ShowsADualModeDeviceOnce_ConnectedIfEitherEndpointIs()
    {
        var devices = BluetoothDevices.Merge(
        [
            ("box", new BluetoothDeviceInfo("classic", "WH-1000XM5", false, BluetoothDeviceKind.Audio)),
            ("box", new BluetoothDeviceInfo("le", "WH-1000XM5", true, BluetoothDeviceKind.Other)),
        ]);

        var device = Assert.Single(devices);
        Assert.True(device.IsConnected);
        Assert.Equal(BluetoothDeviceKind.Audio, device.Kind);
    }

    [Fact]
    public void Merge_PutsConnectedDevicesFirst_ThenByName_AndDropsNamelessOnes()
    {
        var devices = BluetoothDevices.Merge(
        [
            ("1", new BluetoothDeviceInfo("1", "Zeta", false, BluetoothDeviceKind.Other)),
            ("2", new BluetoothDeviceInfo("2", "alpha", false, BluetoothDeviceKind.Other)),
            ("3", new BluetoothDeviceInfo("3", "Mouse", true, BluetoothDeviceKind.Mouse)),
            ("4", new BluetoothDeviceInfo("4", "", true, BluetoothDeviceKind.Other)),
        ]);

        Assert.Equal(["Mouse", "alpha", "Zeta"], devices.Select(d => d.Name));
    }

    [Theory]
    [InlineData(4u, 0u, null, null, BluetoothDeviceKind.Audio)]
    [InlineData(2u, 0u, null, null, BluetoothDeviceKind.Phone)]
    [InlineData(1u, 0u, null, null, BluetoothDeviceKind.Computer)]
    [InlineData(5u, 0x10u, null, null, BluetoothDeviceKind.Keyboard)]
    [InlineData(5u, 0x20u, null, null, BluetoothDeviceKind.Mouse)]
    [InlineData(null, null, (ushort)15, (ushort)1, BluetoothDeviceKind.Keyboard)]
    [InlineData(null, null, (ushort)15, (ushort)2, BluetoothDeviceKind.Mouse)]
    [InlineData(null, null, null, null, BluetoothDeviceKind.Other)]
    public void KindOf_ReadsTheClassOfDeviceOrTheLowEnergyAppearance(uint? major, uint? minor, ushort? category, ushort? subcategory, BluetoothDeviceKind expected) =>
        Assert.Equal(expected, BluetoothDevices.KindOf(major, minor, category, subcategory));
}
