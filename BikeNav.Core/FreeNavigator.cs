using System.Globalization;

namespace BikeNav.Core;

/// <param name="GapTo">Set while the rider is on a road that is missing from the map data.</param>
public record FreeMapState(GeoPoint Position, double Bearing, GeoPoint? GapTo);

/// <summary>Free navigation: OSM route, live progress, off-route handling. Call everything from one thread.</summary>
public class FreeNavigator(HttpClient http, string osrmUrl, TimeProvider? clock = null)
{
    const double OffRouteMetres = 50;
    static readonly TimeSpan RerouteEvery = TimeSpan.FromSeconds(20);

    readonly TimeProvider _clock = clock ?? TimeProvider.System;
    GeoPoint _destination;
    double _along;
    int _offCount, _session;
    bool _routing;
    DateTimeOffset _lastRoute;

    public BikeRoute? Route { get; private set; }
    public event Action<BikeRoute>? RouteChanged;
    public event Action<NavUpdate, FreeMapState>? Updated;

    public async Task StartAsync(GeoPoint from, GeoPoint destination)
    {
        Stop();
        _destination = destination;
        await FindRouteAsync(from, _session);
    }

    public void Stop()
    {
        _session++;
        Route = null;
        _along = 0;
        _offCount = 0;
    }

    /// <summary>Feed every GPS fix here. Speed in m/s, heading in degrees.</summary>
    public void OnFix(GeoPoint p, double? speed, double? heading)
    {
        if (Route is not { } route) return;
        var s = route.Snap(p, _along - 60, _along + 600);
        if (s.Offset > OffRouteMetres) s = route.Snap(p);

        if (s.Offset > OffRouteMetres)
        {
            var toRoute = Geo.Heading(p, s.Point);
            var plain = route.UpdateAt(s);
            Updated?.Invoke(
                new NavUpdate("off-route", (int)Math.Round(s.Offset), "to the mapped route", plain.Remaining, plain.Minutes, null, toRoute),
                new FreeMapState(p, speed > 1 && heading is { } h ? h : toRoute, s.Point));
            if (++_offCount >= 3 && !_routing && _clock.GetUtcNow() - _lastRoute > RerouteEvery) _ = RerouteAsync(p);
            return;
        }
        _offCount = 0;
        _along = s.Along;
        Updated?.Invoke(route.UpdateAt(s), new FreeMapState(s.Point, s.Bearing, null));
    }

    async Task RerouteAsync(GeoPoint from)
    {
        try { await FindRouteAsync(from, _session); }
        catch (NavException) { } // keep the old route
    }

    async Task FindRouteAsync(GeoPoint from, int session)
    {
        _routing = true;
        _lastRoute = _clock.GetUtcNow();
        try
        {
            var url = string.Create(CultureInfo.InvariantCulture,
                $"{osrmUrl}{from.Lng:F6},{from.Lat:F6};{_destination.Lng:F6},{_destination.Lat:F6}?steps=true&overview=false&geometries=geojson");
            using var response = await http.GetAsync(url);
            if (!response.IsSuccessStatusCode) throw new NavException($"The free route server answered {(int)response.StatusCode}.");
            var route = new BikeRoute(Osrm.Parse(await response.Content.ReadAsStringAsync()));
            if (session != _session) return;
            Route = route;
            _along = 0;
            _offCount = 0;
            RouteChanged?.Invoke(route);
        }
        catch (Exception e) when (e is not NavException)
        {
            throw new NavException("Could not get a free route. Check your internet.");
        }
        finally { _routing = false; }
    }
}
