using BikeNav.Core;
using CoreLocation;
using Foundation;
using UIKit;

namespace BikeNav.App;

[Register("AppDelegate")]
public class AppDelegate : MauiUIApplicationDelegate
{
    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}

[Register("SceneDelegate")]
public class SceneDelegate : MauiUISceneDelegate;

public class Program
{
    static void Main(string[] args) => UIApplication.Main(args, null, typeof(AppDelegate));
}

public partial class LocationFeed
{
    CLLocationManager? _manager;

    public partial void Start()
    {
        Stop();
        _manager = new CLLocationManager
        {
            DesiredAccuracy = CLLocation.AccurracyBestForNavigation, // spelled this way in .NET
            ActivityType = CLActivityType.AutomotiveNavigation,
            PausesLocationUpdatesAutomatically = false,
            AllowsBackgroundLocationUpdates = true, // needs UIBackgroundModes = location in Info.plist
            ShowsBackgroundLocationIndicator = true,
        };
        _manager.LocationsUpdated += (_, e) =>
        {
            var l = e.Locations[^1];
            if (l.HorizontalAccuracy is < 0 or > 100) return;
            Fix?.Invoke(new GpsFix(new GeoPoint(l.Coordinate.Latitude, l.Coordinate.Longitude),
                l.Speed >= 0 ? l.Speed : null, l.Course >= 0 ? l.Course : null));
        };
        _manager.StartUpdatingLocation();
    }

    public partial void Stop()
    {
        _manager?.StopUpdatingLocation();
        _manager?.Dispose();
        _manager = null;
    }
}

public static partial class PhoneAlerts
{
    public static partial bool? IsAllowed => null;
    public static partial void OpenSettings() { }
}

public static partial class AppIdentity
{
    public static partial string Text => "Bundle ID: " + AppInfo.Current.PackageName;
}

#if GOOGLE_NAV
public static partial class GoogleNavigation
{
    static partial void StartNative(string key, GeoPoint to, Action started, Action<string> update, Action<string> error) =>
        BikeNavGoogle.NavBridge.Start(key, Config.Company, to.Lat, to.Lng, started, s => update(s.ToString()), s => error(s.ToString()));

    public static partial void Stop() => BikeNavGoogle.NavBridge.Stop();
    public static partial View CreateMap() => new NativeMap();

    class NativeMap : View;

    class NativeMapHandler() : Microsoft.Maui.Handlers.ViewHandler<NativeMap, UIView>(ViewMapper)
    {
        protected override UIView CreatePlatformView() => BikeNavGoogle.NavBridge.CreateMapView();
    }

    public static void Register(IMauiHandlersCollection handlers) => handlers.AddHandler<NativeMap, NativeMapHandler>();
}
#endif
