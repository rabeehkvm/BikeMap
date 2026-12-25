using System.Globalization;
using System.Text.Json;

namespace BikeNav.Core;

public record Place(string Name, string Address, GeoPoint Point, double? MetresAway);

/// <summary>
/// Place search with OpenStreetMap's Nominatim. READ THE POLICY BEFORE RELEASE:
/// https://operations.osmfoundation.org/policies/nominatim/
/// The public server allows 1 request a second for ALL users of the app together, forbids
/// search-as-you-type, needs a real User-Agent, caching and visible OpenStreetMap attribution,
/// and can be withdrawn at any time. A paid product should use its own server or a paid provider.
/// </summary>
public class PlaceSearch(HttpClient http, string url, TimeProvider? clock = null)
{
    readonly TimeProvider _clock = clock ?? TimeProvider.System;
    readonly Dictionary<string, List<Place>> _cache = [];
    DateTimeOffset _last = DateTimeOffset.MinValue;

    /// <summary>Call only when the user presses Search, never while typing.</summary>
    public async Task<IReadOnlyList<Place>> FindAsync(string text, GeoPoint? near, string language)
    {
        text = text.Trim();
        if (text.Length < 3) throw new NavException("Type at least 3 letters.");
        if (url == "") throw new NavException("Search is off. Press and hold on the map instead.");
        var area = near is { } n
            ? string.Create(CultureInfo.InvariantCulture, $"&viewbox={n.Lng - 0.5:F1},{n.Lat + 0.5:F1},{n.Lng + 0.5:F1},{n.Lat - 0.5:F1}")
            : "";
        var query = $"{url}?q={Uri.EscapeDataString(text)}&format=jsonv2&limit=5&accept-language={Uri.EscapeDataString(language)}{area}";
        if (!_cache.TryGetValue(query, out var places))
        {
            if (_clock.GetUtcNow() - _last < TimeSpan.FromSeconds(1)) throw new NavException("Wait a second, then search again.");
            _last = _clock.GetUtcNow();
            try
            {
                using var response = await http.GetAsync(query);
                if (!response.IsSuccessStatusCode) throw new NavException($"Search is not available now ({(int)response.StatusCode}).");
                places = Parse(await response.Content.ReadAsStringAsync());
            }
            catch (Exception e) when (e is not NavException)
            {
                throw new NavException("Could not search. Check your internet.");
            }
            _cache[query] = places;
        }
        return places
            .Select(p => p with { MetresAway = near is { } me ? Geo.Metres(me, p.Point) : null })
            .OrderBy(p => p.MetresAway ?? 0) // stable, so the server's order stays when we have no position
            .ToList();
    }

    static List<Place> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<Place>();
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            var full = e.GetProperty("display_name").GetString() ?? "";
            var name = e.TryGetProperty("name", out var v) ? v.GetString() ?? "" : "";
            if (name == "") name = full.Split(',')[0];
            var address = full.StartsWith(name + ", ") ? full[(name.Length + 2)..] : full;
            list.Add(new Place(name, address, new GeoPoint(
                double.Parse(e.GetProperty("lat").GetString()!, CultureInfo.InvariantCulture),
                double.Parse(e.GetProperty("lon").GetString()!, CultureInfo.InvariantCulture)), null));
        }
        return list;
    }
}
