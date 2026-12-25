using System.Text.Json;

namespace BikeNav.Core;

public readonly record struct GeoPoint(double Lat, double Lng);

/// <summary>One update, the same in both map modes. This is what the bike display gets.</summary>
public record NavUpdate(string Turn, int Metres, string Road, int Remaining, int Minutes, int? Exit = null, double? Bearing = null);

public class NavException(string message) : Exception(message);

public class RouteStep(IReadOnlyList<GeoPoint> points, double seconds, string turn, string road, int? exit)
{
    public IReadOnlyList<GeoPoint> Points { get; } = points;
    public double Seconds { get; } = seconds;
    public string Turn { get; } = turn;
    public string Road { get; } = road;
    public int? Exit { get; } = exit;
    internal double At, Length;
}

public record SnapPoint(GeoPoint Point, double Along, double Offset, double Bearing);

public static class Geo
{
    const double Rad = Math.PI / 180;
    public const double MetresPerDegree = 111320;

    public static double Metres(GeoPoint a, GeoPoint b)
    {
        var x = (b.Lng - a.Lng) * Math.Cos((a.Lat + b.Lat) / 2 * Rad);
        var y = b.Lat - a.Lat;
        return Math.Sqrt(x * x + y * y) * MetresPerDegree;
    }

    public static double Heading(GeoPoint a, GeoPoint b) =>
        (Math.Atan2((b.Lng - a.Lng) * Math.Cos(a.Lat * Rad), b.Lat - a.Lat) / Rad + 360) % 360;

    internal static double LngScale(double lat) => Math.Cos(lat * Rad) * MetresPerDegree;
}

/// <summary>Route geometry and progress along it.</summary>
public class BikeRoute
{
    readonly List<GeoPoint> _points = [];
    readonly List<double> _cumulative = [];

    public BikeRoute(IReadOnlyList<RouteStep> steps)
    {
        Steps = steps;
        double total = 0;
        foreach (var s in steps)
        {
            double? start = null;
            foreach (var p in s.Points)
            {
                if (_points.Count > 0)
                {
                    var d = Geo.Metres(_points[^1], p);
                    if (d < 0.01) { start ??= total; continue; }
                    total += d;
                }
                start ??= total;
                _points.Add(p);
                _cumulative.Add(total);
            }
            s.At = start ?? total;
        }
        Length = total;
        for (var i = 0; i < steps.Count; i++)
            steps[i].Length = (i + 1 < steps.Count ? steps[i + 1].At : total) - steps[i].At;
        if (steps.Count < 2 || _points.Count < 2) throw new NavException("You are already at the destination.");
    }

    public IReadOnlyList<RouteStep> Steps { get; }
    public IReadOnlyList<GeoPoint> Points => _points;
    public double Length { get; }

    public SnapPoint Snap(GeoPoint p, double from = 0, double to = double.PositiveInfinity)
    {
        SnapPoint? best = null;
        double kx = Geo.LngScale(p.Lat), ky = Geo.MetresPerDegree;
        for (var i = 1; i < _points.Count; i++)
        {
            if (_cumulative[i] < from || _cumulative[i - 1] > to) continue;
            GeoPoint a = _points[i - 1], b = _points[i];
            double dx = (b.Lng - a.Lng) * kx, dy = (b.Lat - a.Lat) * ky, l = dx * dx + dy * dy;
            var t = l == 0 ? 0 : Math.Clamp(((p.Lng - a.Lng) * kx * dx + (p.Lat - a.Lat) * ky * dy) / l, 0, 1);
            var q = new GeoPoint(a.Lat + (b.Lat - a.Lat) * t, a.Lng + (b.Lng - a.Lng) * t);
            var off = Geo.Metres(p, q);
            if (best is null || off < best.Offset)
                best = new SnapPoint(q, _cumulative[i - 1] + (_cumulative[i] - _cumulative[i - 1]) * t, off, Geo.Heading(a, b));
        }
        return best ?? Snap(p);
    }

    public NavUpdate UpdateAt(SnapPoint s)
    {
        var left = Length - s.Along;
        var n = Steps.Count - 1;
        for (var i = 1; i < Steps.Count; i++)
            if (Steps[i].At > s.Along + 3) { n = i; break; }
        RouteStep next = Steps[n], current = Steps[n - 1];
        var distance = Math.Max(0, next.At - s.Along);
        var seconds = current.Length > 0 ? current.Seconds * Math.Min(1, distance / current.Length) : 0;
        for (var i = n; i < Steps.Count; i++) seconds += Steps[i].Seconds;
        return new NavUpdate(left < 20 ? "arrive" : next.Turn, Round(distance), next.Road, Round(left), Round(seconds / 60), next.Exit, s.Bearing);
    }

    static int Round(double v) => (int)Math.Round(v);
}

public static class Osrm
{
    public static List<RouteStep> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.GetProperty("code").GetString() != "Ok") throw new NavException("No road route found.");
        var steps = new List<RouteStep>();
        foreach (var s in root.GetProperty("routes")[0].GetProperty("legs")[0].GetProperty("steps").EnumerateArray())
        {
            var m = s.GetProperty("maneuver");
            var type = m.GetProperty("type").GetString()!;
            var points = s.GetProperty("geometry").GetProperty("coordinates").EnumerateArray()
                .Select(c => new GeoPoint(c[1].GetDouble(), c[0].GetDouble())).ToList();
            var road = type == "arrive" ? "Destination" : string.Join(' ', new[] { Text(s, "name"), Text(s, "ref") }.Where(x => x != ""));
            steps.Add(new RouteStep(points, s.GetProperty("duration").GetDouble(), Turn(type, Text(m, "modifier")), road,
                m.TryGetProperty("exit", out var e) ? e.GetInt32() : null));
        }
        return steps;
    }

    static string Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.GetString() ?? "" : "";

    static string Turn(string type, string modifier) => type switch
    {
        "roundabout" or "rotary" => "roundabout",
        "arrive" => "arrive",
        "depart" => "straight",
        _ when type.StartsWith("exit") => "straight",
        _ => modifier == "" ? "straight" : modifier.Replace(' ', '-'),
    };
}
