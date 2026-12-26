using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Locations;
using Android.OS;
using Android.Runtime;
using Android.Service.Notification;
using AndroidX.Core.App;
using BikeNav.Core;
using Location = Android.Locations.Location;

namespace BikeNav.App;

[Application]
public class MainApplication(IntPtr handle, JniHandleOwnership ownership) : MauiApplication(handle, ownership)
{
    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity;

public partial class LocationFeed
{
    public partial void Start()
    {
        NavLocationService.Fix = f => Fix?.Invoke(f);
        var c = Android.App.Application.Context;
        AndroidX.Core.Content.ContextCompat.StartForegroundService(c, new Intent(c, typeof(NavLocationService)));
    }

    public partial void Stop()
    {
        NavLocationService.Fix = null;
        var c = Android.App.Application.Context;
        c.StopService(new Intent(c, typeof(NavLocationService)));
    }
}

[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeLocation)]
public class NavLocationService : Service, ILocationListener
{
    internal static Action<GpsFix>? Fix;
    const string Channel = "navigation";
    LocationManager? _manager;

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
            ((NotificationManager)GetSystemService(NotificationService)!)
                .CreateNotificationChannel(new NotificationChannel(Channel, "Navigation", NotificationImportance.Low));
        var open = PendingIntent.GetActivity(this, 0, new Intent(this, typeof(MainActivity)), PendingIntentFlags.Immutable);
        var note = new NotificationCompat.Builder(this, Channel)
            .SetContentTitle("Bike navigation")!
            .SetContentText("Sending directions to your bike")!
            .SetSmallIcon(Android.Resource.Drawable.IcMenuDirections)!
            .SetContentIntent(open)!
            .SetOngoing(true)!
            .Build()!;
        if (OperatingSystem.IsAndroidVersionAtLeast(29)) StartForeground(1, note, ForegroundService.TypeLocation);
        else StartForeground(1, note);
        if (_manager is null)
        {
            _manager = (LocationManager)GetSystemService(LocationService)!;
            _manager.RequestLocationUpdates(LocationManager.GpsProvider, 1000, 0, this, Looper.MainLooper);
        }
        return StartCommandResult.NotSticky;
    }

    public override void OnDestroy()
    {
        _manager?.RemoveUpdates(this);
        _manager = null;
        base.OnDestroy();
    }

    public void OnLocationChanged(Location l) =>
        Fix?.Invoke(new GpsFix(new GeoPoint(l.Latitude, l.Longitude), l.HasSpeed ? l.Speed : null, l.HasBearing ? l.Bearing : null));

    public void OnProviderDisabled(string provider) { }
    public void OnProviderEnabled(string provider) { }
    public void OnStatusChanged(string? provider, [GeneratedEnum] Availability status, Bundle? extras) { }
}

public static partial class PhoneAlerts
{
    public static partial bool? IsAllowed
    {
        get
        {
            var c = Android.App.Application.Context;
            return NotificationManagerCompat.GetEnabledListenerPackages(c).Contains(c.PackageName!);
        }
    }

    public static partial void OpenSettings()
    {
        var open = new Intent(Android.Provider.Settings.ActionNotificationListenerSettings);
        open.AddFlags(ActivityFlags.NewTask);
        Android.App.Application.Context.StartActivity(open);
    }
}

/// <summary>Android starts this by itself once the user has given notification access.</summary>
[Service(Label = "BikeMap calls and messages", Permission = "android.permission.BIND_NOTIFICATION_LISTENER_SERVICE", Exported = true)]
[IntentFilter(["android.service.notification.NotificationListenerService"])]
public class PhoneAlertService : NotificationListenerService
{
    readonly AlertFilter _filter = new();

    public override void OnNotificationPosted(StatusBarNotification? s)
    {
        if (s?.Notification is not { } n || s.Key is not { } key || s.PackageName == PackageName) return;
        var type = n.Extras?.GetInt("android.callType", 0) ?? 0; // Android 12+: 1 incoming, 2 ongoing, 3 screening
        var ringing = type == 0 ? n.FullScreenIntent is not null : type is 1 or 3;
        PhoneAlerts.Raise(_filter.Posted(key, n.Category, n.Extras?.GetCharSequence(Notification.ExtraTitle)?.ToString(),
            AppName(s.PackageName ?? ""), ringing, (n.Flags & NotificationFlags.GroupSummary) != 0, n.When));
    }

    public override void OnNotificationRemoved(StatusBarNotification? s)
    {
        if (s?.Key is { } key) PhoneAlerts.Raise(_filter.Removed(key));
    }

    string AppName(string package)
    {
        try
        {
            var info = PackageManager!.GetApplicationInfo(package, 0)!;
            return PackageManager.GetApplicationLabel(info)?.ToString() ?? "";
        }
        catch (PackageManager.NameNotFoundException) { return ""; } // hidden from us: the display says "New message"
    }
}

public static partial class AppIdentity
{
    public static partial string Text
    {
        get
        {
            var c = Android.App.Application.Context;
#pragma warning disable CA1422, CS0618 // the old call works on every Android version we support
            var info = c.PackageManager!.GetPackageInfo(c.PackageName!, PackageInfoFlags.Signatures);
            var signature = info?.Signatures?.FirstOrDefault()?.ToByteArray();
#pragma warning restore CA1422, CS0618
            var sha = signature is null ? "unknown" : Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(signature));
            return $"Package name: {c.PackageName}\nSHA-1: {string.Join(':', sha.Chunk(2).Select(x => new string(x)))}";
        }
    }
}

#if GOOGLE_NAV
public static partial class GoogleNavigation
{
    class Callback(Action started, Action<string> update, Action<string> error) : Java.Lang.Object, Com.Bikenav.Google.INavCallback
    {
        public void OnStarted() => started();
        public void OnUpdate(string json) => update(json);
        public void OnError(string message) => error(message);
    }

    static partial void StartNative(string key, GeoPoint to, Action started, Action<string> update, Action<string> error) =>
        Com.Bikenav.Google.NavBridge.Start(Platform.CurrentActivity!, key, Config.Company, to.Lat, to.Lng, new Callback(started, update, error));

    public static partial void Stop() => Com.Bikenav.Google.NavBridge.Stop();
    public static partial View CreateMap() => new NativeMap();

    class NativeMap : View;

    /// <summary>Registered in MauiProgram with AddHandler when GOOGLE_NAV is on.</summary>
    class NativeMapHandler() : Microsoft.Maui.Handlers.ViewHandler<NativeMap, Android.Views.View>(ViewMapper)
    {
        protected override Android.Views.View CreatePlatformView() => Com.Bikenav.Google.NavBridge.CreateMapView(Platform.CurrentActivity!)!;
    }

    public static void Register(IMauiHandlersCollection handlers) => handlers.AddHandler<NativeMap, NativeMapHandler>();
}
#endif
