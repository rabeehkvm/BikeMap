using System.Text.Json;
using BikeNav.Core;

namespace BikeNav.App;

public class MainPage : ContentPage
{
    enum Mode { Free, Google }

    static readonly HttpClient Http = CreateHttp();
    readonly FreeNavigator _free = new(Http, Config.OsrmUrl);
    readonly PlaceSearch _search = new(Http, Config.SearchUrl);
    readonly LocationFeed _gps = new();
    readonly BikeLink _bike = BikeLink.Shared;

    readonly ContentView _mapHolder = new();
    readonly HybridWebView _web = new() { HybridRoot = "wwwroot", DefaultFile = "index.html" };
    readonly Entry _dest = new() { Placeholder = "Search a place", ReturnType = ReturnType.Search };
    readonly Button _find = new() { Text = "Search" };
    readonly VerticalStackLayout _results = new() { Spacing = 6 };
    readonly Button _freeButton = new() { Text = "Free map" }, _googleButton = new() { Text = "Google Maps" };
    readonly Button _create = new() { Text = "Create Google API", BackgroundColor = Colors.Transparent, TextColor = Theme.Accent };
    readonly Button _alerts = new() { Text = "Calls and messages", BackgroundColor = Colors.Transparent, TextColor = Theme.Accent };
    readonly Button _start = new() { Text = "Start" }, _bikeButton = new() { Text = "Connect bike" };
    readonly Button _stop = new() { Text = "Stop" };
    readonly Label _status = new() { TextColor = Colors.White, FontSize = 18, HorizontalTextAlignment = TextAlignment.Center, VerticalTextAlignment = TextAlignment.Center };
    readonly View _plan, _live;

    Mode _mode = Preferences.Default.Get("map", "free") == "google" ? Mode.Google : Mode.Free;
    Mode? _running;
    bool _webReady;
    GeoPoint? _to; // the chosen place, cleared when the text is edited
    bool _settingText;

    public MainPage()
    {
        Title = "Bike navigation";
        BackgroundColor = Theme.Panel;
        SafeAreaEdges = SafeAreaEdges.Container; // stay clear of the status bar when the title bar is hidden
        (_dest.TextColor, _dest.PlaceholderColor) = (Colors.White, Theme.Muted);
        foreach (var b in new[] { _bikeButton, _stop, _find }) (b.BackgroundColor, b.TextColor) = (Theme.Idle, Colors.White);
        (_start.BackgroundColor, _start.TextColor) = (Theme.Accent, Colors.Black);
        var where = new Grid { ColumnSpacing = 10, ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
        where.Add(_dest);
        where.Add(_find, 1);

        _plan = new VerticalStackLayout
        {
            Spacing = 8,
            Children = { Pair(_freeButton, _googleButton), Pair(_create, _alerts), where, _results, Pair(_bikeButton, _start) },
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
        _alerts.Clicked += async (_, _) => await SetUpAlertsAsync();
        _find.Clicked += async (_, _) => await SearchAsync();
        _dest.Completed += async (_, _) => await SearchAsync();
        _dest.TextChanged += (_, _) => { if (!_settingText) _to = null; };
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
        ShowBike();
    }

    async Task SetUpAlertsAsync()
    {
        if (PhoneAlerts.IsAllowed is not { } allowed)
        {
            await DisplayAlertAsync("Calls and messages",
                "1. Connect the bike.\n2. Tap Pair when the iPhone asks.\n3. Tap Allow for notifications.\n\n" +
                "If you missed it: Settings, Bluetooth, tap the i next to BikeMap, then turn on Share System Notifications.", "OK");
            return;
        }
        if (allowed)
        {
            if (await DisplayAlertAsync("Calls and messages", "Calls, messages and reminders are on.", "Change", "OK")) PhoneAlerts.OpenSettings();
            return;
        }
        // Google Play requires this explanation before the settings page opens
        if (await DisplayAlertAsync("Show calls and messages on your bike?",
                "BikeMap needs notification access. It reads who is calling or writing and the app's name, also while BikeMap is closed, " +
                "and sends that by Bluetooth to your bike display. It does not use the message text, and nothing is saved or sent to the internet.",
                "Continue", "Not now")) PhoneAlerts.OpenSettings();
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
            (b.BackgroundColor, b.TextColor) = on ? (Theme.Accent, Colors.Black) : (Theme.Idle, Colors.White);
    }

    void SetDestination(string text, GeoPoint to)
    {
        _settingText = true;
        _dest.Text = text;
        _settingText = false;
        _to = to;
        _results.Children.Clear();
    }

    async Task SearchAsync()
    {
        if (!_find.IsEnabled) return;
        _results.Children.Clear();
        if (Destination.Parse(_dest.Text) is { } typed)
        {
            SetDestination(_dest.Text, typed);
            Web(new { k = "show", p = Pair(typed) });
            return;
        }
        _find.IsEnabled = false;
        try
        {
            GeoPoint? near = null;
            try
            {
                if (await Geolocation.Default.GetLastKnownLocationAsync() is { } l) near = new GeoPoint(l.Latitude, l.Longitude);
            }
            catch { } // no permission yet: search without a position

            var places = await _search.FindAsync(_dest.Text ?? "", near, System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName + ",en");
            foreach (var place in places.Take(4)) _results.Add(ResultRow(place));
            _results.Add(new Label
            {
                Text = places.Count == 0 ? "Nothing found. Press and hold on the map to choose the spot." : "Search data © OpenStreetMap contributors",
                TextColor = Theme.Muted, FontSize = 13,
            });
        }
        catch (NavException e)
        {
            _results.Add(new Label { Text = e.Message, TextColor = Theme.Muted, FontSize = 14 });
        }
        finally { _find.IsEnabled = true; }
    }

    Border ResultRow(Place place)
    {
        var distance = place.MetresAway is { } m ? (m >= 1000 ? $"{m / 1000:F1} km" : $"{m:F0} m") + " away · " : "";
        var row = new Border
        {
            BackgroundColor = Theme.Idle, StrokeThickness = 0, Padding = 10,
            Content = new VerticalStackLayout
            {
                Children =
                {
                    new Label { Text = place.Name, TextColor = Colors.White, FontSize = 16, MaxLines = 1, LineBreakMode = LineBreakMode.TailTruncation },
                    new Label { Text = distance + place.Address, TextColor = Theme.Muted, FontSize = 13, MaxLines = 1, LineBreakMode = LineBreakMode.TailTruncation },
                },
            },
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) =>
        {
            SetDestination(place.Name, place.Point);
            Web(new { k = "show", p = Pair(place.Point) });
        };
        row.GestureRecognizers.Add(tap);
        return row;
    }

    async Task StartAsync()
    {
        if ((_to ?? Destination.Parse(_dest.Text)) is not { } to)
        {
            await DisplayAlertAsync("Destination", "Search and pick a place, or press and hold on the map.", "OK");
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
        NavigationPage.SetHasNavigationBar(this, mode is null); // a bigger map while riding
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
        else if (message?.StartsWith("pick:") == true && _running is null && Destination.Parse(message[5..]) is { } at)
            SetDestination(message[5..], at);
    }

    void SendRoute(BikeRoute route) => Web(new { k = "route", pts = route.Points.Select(Pair) });

    void Web(object message)
    {
        if (_webReady) _web.SendRawMessage(JsonSerializer.Serialize(message));
    }
}
