using Microsoft.Extensions.Logging;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;

namespace WacUI.Core.Network;

public enum BluetoothDeviceKind
{
    Other,
    Audio,
    Keyboard,
    Mouse,
    Phone,
    Computer,
}

/// <summary>A paired Bluetooth device.</summary>
public sealed record BluetoothDeviceInfo(string Id, string Name, bool IsConnected, BluetoothDeviceKind Kind);

/// <summary>
/// The Bluetooth radio (on/off) and the paired devices with their connection state, followed
/// with a <see cref="DeviceWatcher"/> (documented Windows.Devices.Enumeration): no polling.
/// </summary>
public sealed class BluetoothService(ILogger<BluetoothService> logger)
    : RadioServiceBase(logger, RadioKind.Bluetooth), IBluetoothService, IDisposable
{
    private const string IsConnectedKey = "System.Devices.Aep.IsConnected";
    private const string ContainerKey = "System.Devices.Aep.ContainerId";
    private const string MajorClassKey = "System.Devices.Aep.Bluetooth.Cod.Major";
    private const string MinorClassKey = "System.Devices.Aep.Bluetooth.Cod.Minor";
    private const string LeCategoryKey = "System.Devices.Aep.Bluetooth.Le.Appearance.Category";
    private const string LeSubcategoryKey = "System.Devices.Aep.Bluetooth.Le.Appearance.Subcategory";

    private readonly object _gate = new();
    private readonly Dictionary<string, Endpoint> _endpoints = new(StringComparer.OrdinalIgnoreCase);
    private DeviceWatcher? _watcher;
    private IReadOnlyList<BluetoothDeviceInfo> _devices = [];

    public IReadOnlyList<BluetoothDeviceInfo> Devices
    {
        get { lock (_gate) { return _devices; } }
    }

    public event EventHandler? DevicesChanged;

    public new async Task InitializeAsync()
    {
        await base.InitializeAsync();
        if (HasAdapter)
        {
            StartWatcher();
        }
    }

    public void Dispose()
    {
        if (_watcher is { } watcher)
        {
            _watcher = null;
            try
            {
                if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
                {
                    watcher.Stop();
                }
            }
            catch (Exception ex)
            {
                Logger.LogDebug(ex, "Bluetooth: could not stop the device watcher");
            }
        }
    }

    private void StartWatcher()
    {
        if (_watcher is not null)
        {
            return;
        }

        try
        {
            // Paired classic and Low Energy devices; a dual-mode device shows once (container).
            var selector = $"({BluetoothDevice.GetDeviceSelectorFromPairingState(true)}) OR ({BluetoothLEDevice.GetDeviceSelectorFromPairingState(true)})";
            var watcher = DeviceInformation.CreateWatcher(
                selector,
                [IsConnectedKey, ContainerKey, MajorClassKey, MinorClassKey, LeCategoryKey, LeSubcategoryKey],
                DeviceInformationKind.AssociationEndpoint);
            watcher.Added += (_, info) => Update(info.Id, e => e.Apply(info.Name, info.Properties));
            watcher.Updated += (_, update) => Update(update.Id, e => e.Apply(null, update.Properties));
            watcher.Removed += (_, update) => Remove(update.Id);
            watcher.EnumerationCompleted += (_, _) =>
                Logger.LogInformation("Bluetooth: {Count} paired device(s), {Connected} connected",
                    Devices.Count, Devices.Count(d => d.IsConnected));
            watcher.Start();
            _watcher = watcher;
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Bluetooth: could not list the paired devices");
        }
    }

    private void Update(string id, Action<Endpoint> change)
    {
        lock (_gate)
        {
            if (!_endpoints.TryGetValue(id, out var endpoint))
            {
                endpoint = new Endpoint(id);
                _endpoints[id] = endpoint;
            }

            change(endpoint);
        }

        Publish();
    }

    private void Remove(string id)
    {
        lock (_gate)
        {
            if (!_endpoints.Remove(id))
            {
                return;
            }
        }

        Publish();
    }

    private void Publish()
    {
        IReadOnlyList<BluetoothDeviceInfo> devices;
        lock (_gate)
        {
            devices = BluetoothDevices.Merge(_endpoints.Values.Select(e => (e.Container ?? e.Id, e.ToInfo())));
            if (devices.SequenceEqual(_devices))
            {
                return;
            }

            var newlyConnected = devices.Where(d => d.IsConnected && !_devices.Any(o => o.Id == d.Id && o.IsConnected)).ToList();
            _devices = devices;
            foreach (var device in newlyConnected)
            {
                Logger.LogInformation("Bluetooth: {Name} connected", device.Name);
            }
        }

        DevicesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>One association endpoint, as the watcher reports it.</summary>
    private sealed class Endpoint(string id)
    {
        public string Id { get; } = id;

        public string Name { get; private set; } = string.Empty;

        public string? Container { get; private set; }

        public bool IsConnected { get; private set; }

        public uint? Major { get; private set; }

        public uint? Minor { get; private set; }

        public ushort? LeCategory { get; private set; }

        public ushort? LeSubcategory { get; private set; }

        public void Apply(string? name, IReadOnlyDictionary<string, object> properties)
        {
            if (!string.IsNullOrWhiteSpace(name))
            {
                Name = name;
            }

            if (properties.TryGetValue(IsConnectedKey, out var connected) && connected is bool isConnected)
            {
                IsConnected = isConnected;
            }

            if (properties.TryGetValue(ContainerKey, out var container) && container is Guid guid)
            {
                Container = guid.ToString();
            }

            if (properties.TryGetValue(MajorClassKey, out var major) && major is not null)
            {
                Major = Convert.ToUInt32(major, System.Globalization.CultureInfo.InvariantCulture);
            }

            if (properties.TryGetValue(MinorClassKey, out var minor) && minor is not null)
            {
                Minor = Convert.ToUInt32(minor, System.Globalization.CultureInfo.InvariantCulture);
            }

            if (properties.TryGetValue(LeCategoryKey, out var category) && category is not null)
            {
                LeCategory = Convert.ToUInt16(category, System.Globalization.CultureInfo.InvariantCulture);
            }

            if (properties.TryGetValue(LeSubcategoryKey, out var subcategory) && subcategory is not null)
            {
                LeSubcategory = Convert.ToUInt16(subcategory, System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        public BluetoothDeviceInfo ToInfo() => new(Id, Name, IsConnected, BluetoothDevices.KindOf(Major, Minor, LeCategory, LeSubcategory));
    }
}

public static class BluetoothDevices
{
    /// <summary>
    /// One entry per physical device (a dual-mode device has a classic and a Low Energy
    /// endpoint in the same container), named, connected first, then by name.
    /// </summary>
    public static IReadOnlyList<BluetoothDeviceInfo> Merge(IEnumerable<(string Container, BluetoothDeviceInfo Device)> endpoints) =>
        endpoints
            .Where(e => !string.IsNullOrWhiteSpace(e.Device.Name))
            .GroupBy(e => e.Container, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var best = g.Select(e => e.Device).OrderByDescending(d => d.Kind != BluetoothDeviceKind.Other).ThenBy(d => d.Id, StringComparer.Ordinal).First();
                return best with { IsConnected = g.Any(e => e.Device.IsConnected) };
            })
            .OrderByDescending(d => d.IsConnected)
            .ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

    /// <summary>
    /// What a device is, from its Bluetooth class of device (major 1 computer, 2 phone, 4 audio,
    /// 5 peripheral with keyboard/pointing bits in the minor class) or its Low Energy appearance
    /// category (1 phone, 2 computer, 15 HID: subcategory 1 keyboard, 2 mouse).
    /// </summary>
    public static BluetoothDeviceKind KindOf(uint? major, uint? minor, ushort? leCategory, ushort? leSubcategory = null) => major switch
    {
        1 => BluetoothDeviceKind.Computer,
        2 => BluetoothDeviceKind.Phone,
        4 => BluetoothDeviceKind.Audio,
        5 when ((minor ?? 0) & 0x20) != 0 => BluetoothDeviceKind.Mouse,
        5 => BluetoothDeviceKind.Keyboard,
        _ => leCategory switch
        {
            1 => BluetoothDeviceKind.Phone,
            2 => BluetoothDeviceKind.Computer,
            15 when leSubcategory == 1 => BluetoothDeviceKind.Keyboard,
            15 => BluetoothDeviceKind.Mouse,
            _ => BluetoothDeviceKind.Other,
        },
    };
}
