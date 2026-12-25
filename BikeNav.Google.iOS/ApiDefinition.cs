using Foundation;
using UIKit;

namespace BikeNavGoogle;

[BaseType(typeof(NSObject), Name = "NavBridge")]
[DisableDefaultCtor]
interface NavBridge
{
    [Static, Export("startWithKey:company:latitude:longitude:onStarted:onUpdate:onError:")]
    void Start(string key, string company, double latitude, double longitude, Action onStarted, Action<NSString> onUpdate, Action<NSString> onError);

    [Static, Export("createMapView")]
    UIView CreateMapView();

    [Static, Export("stop")]
    void Stop();
}
