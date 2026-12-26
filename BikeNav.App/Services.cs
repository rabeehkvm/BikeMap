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

/// <summary>
/// Calls, messages and reminders. Android: read by our notification service. iPhone: the display
/// reads them from iOS itself, because iOS does not let an app read other apps' notifications.
/// </summary>
public static partial class PhoneAlerts
{
    public static event Action<PhoneAlert>? Raised;
    internal static void Raise(PhoneAlert? alert) { if (alert is not null) Raised?.Invoke(alert); }

    /// <summary>Null on iPhone, where the app cannot check.</summary>
    public static partial bool? IsAllowed { get; }
    public static partial void OpenSettings();
}

/// <summary>Sends each update to the ESP32. Use from the main thread.</summary>
public class BikeLink
{
    public static BikeLink Shared { get; } = new(); // one connection, even if Android recreates the page

    readonly IAdapter _adapter = CrossBluetoothLE.Current.Adapter;
    IDevice? _device;
    ICharacteristic? _write;
    NavUpdate? _waiting;
    readonly Queue<byte[]> _alerts = new();
    bool _sending;

    public bool Connected => _write is not null;
    public event Action? Changed;

    BikeLink()
    {
        PhoneAlerts.Raised += a => MainThread.BeginInvokeOnMainThread(() => Send(a));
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
        _alerts.Clear();
        _write = write;
        if (DeviceInfo.Platform == DevicePlatform.iOS)
        {
            _alerts.Enqueue(AlertPacket.IPhoneHello);
            Pump();
        }
        Changed?.Invoke();
    }

    void Send(PhoneAlert alert)
    {
        if (!Connected) return; // old alerts are of no use later
        if (_alerts.Count > 5) _alerts.Dequeue();
        _alerts.Enqueue(AlertPacket.Encode(alert));
        Pump();
    }

    /// <summary>Keeps only the newest update while Bluetooth is busy, so the display never lags.</summary>
    public void Send(NavUpdate update)
    {
        _waiting = update;
        Pump();
    }

    async void Pump()
    {
        if (_sending) return;
        _sending = true;
        try
        {
            while (_write is { } write)
            {
                if (_alerts.TryDequeue(out var alert)) await write.WriteAsync(alert);
                else if (_waiting is { } next)
                {
                    _waiting = null;
                    await write.WriteAsync(BikePacket.Encode(next));
                }
                else break;
            }
        }
        catch { } // the next GPS update tries again
        finally { _sending = false; }
    }
}
