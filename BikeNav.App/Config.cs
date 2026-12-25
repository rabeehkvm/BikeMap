namespace BikeNav.App;

public static class Theme
{
    public static readonly Color Accent = Color.FromArgb("#00D8F5"), Panel = Color.FromArgb("#0B0F14"),
        Idle = Color.FromArgb("#22303D"), Muted = Color.FromArgb("#A9B8C6");
}

public static class Config
{
    public const string Company = "Your company name"; // shown in Google's terms dialog

    /// <summary>OSM's public test server. Use your own OSRM server before you sell the app.</summary>
    public const string OsrmUrl = "https://routing.openstreetmap.de/routed-car/route/v1/driving/";

    /// <summary>
    /// OpenStreetMap's public search. Strict rules, see https://operations.osmfoundation.org/policies/nominatim/
    /// Use your own server or a paid provider before you sell the app. Empty turns search off.
    /// </summary>
    public const string SearchUrl = "https://nominatim.openstreetmap.org/search";

    /// <summary>
    /// Google trips per month on each customer's own key. Google gives 7,000 free with an Indian
    /// billing address but only 1,000 elsewhere, so 900 is safe for everyone.
    /// </summary>
    public const int GoogleTripsPerMonth = 900;

    // The ESP32 firmware must use these same two UUIDs.
    public static readonly Guid BleService = Guid.Parse("7a1c0001-5b0e-4c57-9d2a-3f6b8e2d1a10");
    public static readonly Guid BleWrite = Guid.Parse("7a1c0002-5b0e-4c57-9d2a-3f6b8e2d1a10");
}
