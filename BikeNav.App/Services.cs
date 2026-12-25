using BikeNav.Core;
using Plugin.BLE;
using Plugin.BLE.Abstractions;
using Plugin.BLE.Abstractions.Contracts;

namespace BikeNav.App;

public record GpsFix(GeoPoint Point, double? Speed, double? Heading);

/// <summary>GPS that keeps running with the screen off. Implemented in Platforms/Android and Platforms/iOS.</summary>
public partial class LocationFeed
{
    public event Action<GpsFix>? Fix;
    public partial void Start();
    public partial void Stop();
}

/// <summary>Each customer's own Google key, kept in the phone's secure storage and never sent to us.</summary>
public static class KeyStore
{
    const string Name = "google-api-key";

    public static async Task<string?> GetAsync()
    {
        try { return await SecureStorage.Default.GetAsync(Name); }
        catch { SecureStorage.Default.Remove(Name); return null; } // unreadable after a phone restore
    }

    public static Task SetAsync(string key) => SecureStorage.Default.SetAsync(Name, key.Trim());
    public static void Remove() => SecureStorage.Default.Remove(Name);

    public static TripCounter Trips { get; } =
        new(n => Preferences.Default.Get(n, 0), (n, v) => Preferences.Default.Set(n, v), Config.GoogleTripsPerMonth);
}

/// <summary>Sends each update to the ESP32. Use from the main thread.</summary>
public class BikeLink
{
    readonly IAdapter _adapter = CrossBluetoothLE.Current.Adapter;
    IDevice? _device;
    ICharacteristic? _write;
    NavUpdate? _waiting;
    bool _sending;

    public bool Connected => _write is not null;
    public event Action? Changed;

    public BikeLink()
    {
        _adapter.DeviceConnectionLost += (_, e) => Lost(e.Device);
        _adapter.DeviceDisconnected += (_, e) => Lost(e.Device);
    }

    void Lost(IDevice device) => MainThread.BeginInvokeOnMainThread(() =>
    {
        if (_device?.Id != device.Id) return;
        _write = null;
        Changed?.Invoke();
    });

    public async Task ConnectAsync()
    {
        if (await Permissions.RequestAsync<Permissions.Bluetooth>() != PermissionStatus.Granted)
            throw new NavException("Bluetooth permission is needed.");
        if (!CrossBluetoothLE.Current.IsOn) throw new NavException("Turn on Bluetooth first.");

        IDevice? found = null;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        void OnFound(object? sender, Plugin.BLE.Abstractions.EventArgs.DeviceEventArgs e)
        {
            found ??= e.Device;
            stop.Cancel();
        }
        _adapter.DeviceDiscovered += OnFound;
        try { await _adapter.StartScanningForDevicesAsync([Config.BleService], cancellationToken: stop.Token); }
        catch (OperationCanceledException) { }
        finally { _adapter.DeviceDiscovered -= OnFound; }
        if (found is null) throw new NavException("Bike display not found. Is it switched on?");

        _device = found;
        await _adapter.ConnectToDeviceAsync(found);
        try { await found.RequestMtuAsync(247); } catch { } // the iPhone chooses its own size
        var service = await found.GetServiceAsync(Config.BleService);
        var write = service is null ? null : await service.GetCharacteristicAsync(Config.BleWrite);
        if (write is null) throw new NavException("This display has different firmware.");
        write.WriteType = CharacteristicWriteType.WithResponse;
        _write = write;
        Changed?.Invoke();
    }

    /// <summary>Keeps only the newest update while Bluetooth is busy, so the display never lags.</summary>
    public async void Send(NavUpdate update)
    {
        _waiting = update;
        if (_sending) return;
        _sending = true;
        try
        {
            while (_waiting is { } next && _write is { } write)
            {
                _waiting = null;
                await write.WriteAsync(BikePacket.Encode(next));
            }
        }
        catch { } // the next GPS update tries again
        finally { _sending = false; }
    }
}
