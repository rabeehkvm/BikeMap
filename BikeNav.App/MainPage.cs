using System.Text.Json;
using BikeNav.Core;

namespace BikeNav.App;

public class MainPage : ContentPage
{
    enum Mode { Free, Google }

    readonly FreeNavigator _free = new(CreateHttp(), Config.OsrmUrl);
    readonly LocationFeed _gps = new();
    readonly BikeLink _bike = new();

    readonly ContentView _mapHolder = new();
    readonly HybridWebView _web = new() { HybridRoot = "wwwroot", DefaultFile = "index.html" };
    readonly Entry _dest = new() { Text = "11.08297, 76.08046", Placeholder = "Latitude, longitude" };
    readonly Button _freeButton = new() { Text = "Free map" }, _googleButton = new() { Text = "Google Maps" };
    readonly Button _create = new() { Text = "Create Google API", BackgroundColor = Colors.Transparent, TextColor = Accent };
    readonly Button _start = new() { Text = "Start" }, _bikeButton = new() { Text = "Connect bike" };
    readonly Button _stop = new() { Text = "Stop" };
    readonly Label _status = new() { TextColor = Colors.White, FontSize = 18, HorizontalTextAlignment = TextAlignment.Center, VerticalTextAlignment = TextAlignment.Center };
    readonly View _plan, _live;

    static readonly Color Accent = Color.FromArgb("#00D8F5"), Panel = Color.FromArgb("#0B0F14"), Idle = Color.FromArgb("#22303D");

    Mode _mode = Preferences.Default.Get("map", "free") == "google" ? Mode.Google : Mode.Free;
    Mode? _running;
    bool _webReady;

    public MainPage()
    {
        Title = "Bike navigation";
        BackgroundColor = Panel;
        _dest.TextColor = Colors.White;
        foreach (var b in new[] { _bikeButton, _stop }) (b.BackgroundColor, b.TextColor) = (Idle, Colors.White);
        (_start.BackgroundColor, _start.TextColor) = (Accent, Colors.Black);

        _plan = new VerticalStackLayout
        {
            Spacing = 8,
            Children = { Pair(_freeButton, _googleButton), _create, _dest, Pair(_bikeButton, _start) },
        };
        _live = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)], Children = { _stop } };
        ((Grid)_live).Add(_status, 1);
        var bottom = new VerticalStackLayout { Padding = 14, Children = { _plan, _live } };
        var page = new Grid { RowDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
        page.Add(_mapHolder);
        page.Add(bottom, 0, 1);
        Content = page;
        _mapHolder.Content = _web;

        _freeButton.Clicked += (_, _) => Choose(Mode.Free);
        _googleButton.Clicked += async (_, _) =>
        {
            Choose(Mode.Google);
            if (await KeyStore.GetAsync() is null) await Navigation.PushAsync(new GoogleKeyPage());
        };
        _create.Clicked += async (_, _) => await Navigation.PushAsync(new GoogleKeyPage());
        _start.Clicked += async (_, _) => await StartAsync();
        _stop.Clicked += (_, _) => Stop();
        _bikeButton.Clicked += async (_, _) => await ConnectBikeAsync();
        _bike.Changed += ShowBike;
        _web.RawMessageReceived += (_, e) => MainThread.BeginInvokeOnMainThread(() => OnWebMessage(e.Message));
        _gps.Fix += f => MainThread.BeginInvokeOnMainThread(() => _free.OnFix(f.Point, f.Speed, f.Heading));
        _free.RouteChanged += SendRoute;
        _free.Updated += (u, s) =>
        {
            ShowUpdate(u);
            Web(new { k = "pos", p = Pair(s.Position), b = s.Bearing, gap = s.GapTo is { } g ? Pair(g) : null, turn = u.Turn, m = u.Metres, road = u.Road, exit = u.Exit });
        };
        Choose(_mode);
        ShowRunning(null);
    }

    static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("BikeNav/0.1");
        return http;
    }

    static Grid Pair(View a, View b)
    {
        var g = new Grid { ColumnSpacing = 10, ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)] };
        g.Add(a);
        g.Add(b, 1);
        return g;
    }

    static double[] Pair(GeoPoint p) => [p.Lng, p.Lat];

    void Choose(Mode mode)
    {
        _mode = mode;
        Preferences.Default.Set("map", mode == Mode.Google ? "google" : "free");
        foreach (var (b, on) in new[] { (_freeButton, mode == Mode.Free), (_googleButton, mode == Mode.Google) })
            (b.BackgroundColor, b.TextColor) = on ? (Accent, Colors.Black) : (Idle, Colors.White);
    }

    async Task StartAsync()
    {
        if (Destination.Parse(_dest.Text) is not { } to)
        {
            await DisplayAlertAsync("Destination", "Enter latitude, longitude. Or press and hold on the map.", "OK");
            return;
        }
        _start.IsEnabled = false;
        try
        {
            if (await Permissions.RequestAsync<Permissions.LocationWhenInUse>() != PermissionStatus.Granted)
                throw new NavException("Location permission is needed.");
            if (_mode == Mode.Google && await TryGoogleAsync(to)) return;

            var here = await Geolocation.Default.GetLocationAsync(new GeolocationRequest(GeolocationAccuracy.Best, TimeSpan.FromSeconds(25)))
                ?? throw new NavException("No GPS position yet. Move into the open.");
            var from = new GeoPoint(here.Latitude, here.Longitude);
            await _free.StartAsync(from, to);
            if (DeviceInfo.Platform == DevicePlatform.Android) await Permissions.RequestAsync<Permissions.PostNotifications>();
            _gps.Start();
            ShowRunning(Mode.Free);
            _free.OnFix(from, here.Speed, here.Course);
        }
        catch (Exception e)
        {
            _free.Stop();
            _gps.Stop();
            await DisplayAlertAsync("Could not start", e is NavException ? e.Message : "Check that location is on. " + e.Message, "OK");
        }
        finally { _start.IsEnabled = true; }
    }

    /// <summary>False means: use the free map for this trip.</summary>
    async Task<bool> TryGoogleAsync(GeoPoint to)
    {
        string problem;
        if (!GoogleNavigation.IsBuilt) problem = "Google mode is not in this build yet.";
        else if (await KeyStore.GetAsync() is not { } key) problem = "Tap Create Google API to add your key.";
        else if (!KeyStore.Trips.TryTake()) problem = $"You reached {KeyStore.Trips.Limit} Google trips this month.";
        else
        {
            try
            {
                await GoogleNavigation.StartAsync(key, to, ShowUpdate);
                _mapHolder.Content = GoogleNavigation.CreateMap();
                ShowRunning(Mode.Google);
                return true;
            }
            catch (Exception e)
            {
                GoogleNavigation.Stop();
                problem = e is TimeoutException ? "Google took too long to answer." : e.Message;
            }
        }
        return !await DisplayAlertAsync("Google Maps", problem, "Use free map", "Cancel");
    }

    void Stop()
    {
        if (_running == Mode.Google)
        {
            _mapHolder.Content = _web;
            GoogleNavigation.Stop();
        }
        _gps.Stop();
        _free.Stop();
        Web(new { k = "clear" });
        ShowRunning(null);
    }

    void ShowRunning(Mode? mode)
    {
        _running = mode;
        _plan.IsVisible = mode is null;
        _live.IsVisible = mode is not null;
        _status.Text = "…";
    }

    void ShowUpdate(NavUpdate u)
    {
        _bike.Send(u);
        _status.Text = u.Turn == "arrive" && u.Remaining < 20 ? "Arrived"
            : $"{Math.Max(1, u.Minutes)} min · {(u.Remaining >= 1000 ? $"{u.Remaining / 1000.0:F1} km" : $"{u.Remaining} m")}";
    }

    async Task ConnectBikeAsync()
    {
        _bikeButton.IsEnabled = false;
        _bikeButton.Text = "Searching…";
        try { await _bike.ConnectAsync(); }
        catch (Exception e) { await DisplayAlertAsync("Bike display", e.Message, "OK"); }
        finally { ShowBike(); }
    }

    void ShowBike()
    {
        _bikeButton.Text = _bike.Connected ? "Bike connected" : "Connect bike";
        _bikeButton.IsEnabled = !_bike.Connected;
    }

    // ---- MapLibre page ----
    void OnWebMessage(string? message)
    {
        if (message == "ready")
        {
            _webReady = true;
            if (_free.Route is { } r) SendRoute(r);
        }
        else if (message?.StartsWith("pick:") == true && _running is null) _dest.Text = message[5..];
    }

    void SendRoute(BikeRoute route) => Web(new { k = "route", pts = route.Points.Select(Pair) });

    void Web(object message)
    {
        if (_webReady) _web.SendRawMessage(JsonSerializer.Serialize(message));
    }
}
