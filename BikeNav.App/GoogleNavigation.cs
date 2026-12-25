using BikeNav.Core;

namespace BikeNav.App;

/// <summary>
/// Google Navigation SDK through our small native bridges. Google does not allow live navigation
/// built from its ordinary Directions and Maps APIs, so this mode has to use that SDK.
/// </summary>
public static partial class GoogleNavigation
{
#if GOOGLE_NAV
    public const bool IsBuilt = true;
    static string? _keyInUse;

    public static async Task StartAsync(string key, GeoPoint to, Action<NavUpdate> onUpdate)
    {
        if (_keyInUse is not null && _keyInUse != key)
            throw new NavException("Close and reopen the app to use the new Google key.");
        var started = new TaskCompletionSource();
        _keyInUse = key;
        StartNative(key, to,
            () => started.TrySetResult(),
            json => MainThread.BeginInvokeOnMainThread(() => onUpdate(GoogleUpdate.Parse(json))),
            error => started.TrySetException(new NavException(error)));
        await started.Task.WaitAsync(TimeSpan.FromMinutes(2)); // includes the time to read Google's terms
    }

    static partial void StartNative(string key, GeoPoint to, Action started, Action<string> update, Action<string> error);
    public static partial void Stop();
    public static partial View CreateMap();
#else
    public const bool IsBuilt = false;
    public static Task StartAsync(string key, GeoPoint to, Action<NavUpdate> onUpdate) =>
        throw new NavException("Google mode is not in this build yet.");
    public static void Stop() { }
    public static View CreateMap() => new ContentView();
#endif
}
