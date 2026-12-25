using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BikeNav.Core;

public static class BikePacket
{
    static readonly JsonSerializerOptions Raw = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>One JSON line, at most 180 bytes. The road name is cut to fit (Malayalam uses 3 bytes a letter).</summary>
    public static byte[] Encode(NavUpdate u)
    {
        var road = u.Road.EnumerateRunes().ToList();
        while (true)
        {
            var o = new JsonObject
            {
                ["t"] = u.Turn, ["m"] = u.Metres, ["r"] = string.Concat(road), ["d"] = u.Remaining, ["e"] = u.Minutes,
            };
            if (u.Exit is { } x) o["x"] = x;
            if (u.Bearing is { } b) o["b"] = (int)Math.Round(b) % 360;
            var bytes = Encoding.UTF8.GetBytes(o.ToJsonString(Raw) + "\n");
            if (bytes.Length <= 180 || road.Count == 0) return bytes;
            road.RemoveAt(road.Count - 1);
        }
    }
}

public static partial class GoogleKey
{
    /// <summary>Catches copy mistakes only. Google itself decides whether the key works.</summary>
    public static bool LooksValid(string? key) => key is not null && Pattern().IsMatch(key.Trim());

    [GeneratedRegex("^AIza[0-9A-Za-z_-]{35}$")]
    private static partial Regex Pattern();
}

/// <summary>Counts Google trips on this phone, for the owner of the key. One started trip = one count.</summary>
public class TripCounter(Func<string, int> read, Action<string, int> write, int limit, TimeProvider? clock = null)
{
    readonly TimeProvider _clock = clock ?? TimeProvider.System;
    // Google bills by Pacific time. UTC-8 all year is close enough because the limit has a margin.
    string Name => "google-trips-" + _clock.GetUtcNow().ToOffset(TimeSpan.FromHours(-8)).ToString("yyyy-MM", CultureInfo.InvariantCulture);
    public int Used => read(Name);
    public int Limit => limit;

    public bool TryTake()
    {
        if (Used >= limit) return false;
        write(Name, Used + 1);
        return true;
    }
}

public static class GoogleUpdate
{
    /// <summary>Reads the JSON sent by the Android and iPhone bridges.</summary>
    public static NavUpdate Parse(string json)
    {
        var o = JsonNode.Parse(json)!;
        int Int(string n) => (int?)o[n] ?? 0;
        return new NavUpdate((string?)o["turn"] ?? "straight", Int("metres"), (string?)o["road"] ?? "", Int("remaining"),
            (int)Math.Round(Int("seconds") / 60.0), (int?)o["exit"]);
    }
}

public static class Destination
{
    public static GeoPoint? Parse(string? text)
    {
        var parts = (text ?? "").Split(',');
        if (parts.Length != 2 ||
            !double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) ||
            !double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var lng) ||
            !(Math.Abs(lat) <= 90) || !(Math.Abs(lng) <= 180)) return null;
        return new GeoPoint(lat, lng);
    }
}
