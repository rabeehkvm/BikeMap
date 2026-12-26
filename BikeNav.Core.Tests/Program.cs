// Plain console tests: dotnet run --project BikeNav.Core.Tests
using System.Net;
using System.Text;
using System.Text.Json;
using BikeNav.Core;

var failed = 0;
void Check(string name, bool ok) { Console.WriteLine((ok ? "ok    " : "FAIL  ") + name); if (!ok) failed++; }

// Simplified Up Hill -> Cafe Kolayi route in OSRM's format
(string type, string mod, string name, double sec, double[][] pts)[] raw =
[
    ("depart", "right", "", 2, [[76.08009, 11.041904], [76.080151, 11.041903]]),
    ("exit roundabout", "left", "Tirur - Malappuram - Manjeri Road", 166, [[76.080151, 11.041903], [76.084755, 11.043396], [76.084794, 11.046398], [76.089992, 11.052058]]),
    ("turn", "left", "Malappuram Bypass Road", 59, [[76.089992, 11.052058], [76.082695, 11.05731]]),
    ("roundabout", "slight left", "Calicut Highway", 128, [[76.082695, 11.05731], [76.078043, 11.063176], [76.074094, 11.072108]]),
    ("turn", "slight right", "", 43, [[76.074094, 11.072108], [76.07712, 11.073655]]),
    ("end of road", "left", "", 121, [[76.07712, 11.073655], [76.080509, 11.080973], [76.080075, 11.082844]]),
    ("arrive", "right", "", 0, [[76.080075, 11.082844], [76.080075, 11.082844]]),
];
var json = JsonSerializer.Serialize(new
{
    code = "Ok",
    routes = new[] { new { legs = new[] { new { steps = raw.Select(s => new {
        maneuver = s.type == "roundabout" ? (object)new { type = s.type, modifier = s.mod, exit = 2 } : new { type = s.type, modifier = s.mod },
        s.name, duration = s.sec, geometry = new { coordinates = s.pts } }) } } } },
});

var route = new BikeRoute(Osrm.Parse(json));
var turns = new List<string>();
NavUpdate last = null!;
for (var i = 1; i < route.Points.Count; i++)
    for (var t = 0.0; t <= 1; t += 0.02)
    {
        GeoPoint a = route.Points[i - 1], b = route.Points[i];
        last = route.UpdateAt(route.Snap(new GeoPoint(a.Lat + (b.Lat - a.Lat) * t, a.Lng + (b.Lng - a.Lng) * t)));
        if (turns.Count == 0 || turns[^1] != last.Turn) turns.Add(last.Turn);
    }
Check("turn order: " + string.Join(" ", turns), turns.SequenceEqual(["straight", "left", "roundabout", "slight-right", "left", "arrive"]));
Check("arrives with nothing left", last is { Turn: "arrive", Remaining: < 20 });

// Navigator with a fake server and clock
var server = new FakeServer(json);
var clock = new FakeClock();
var nav = new FreeNavigator(new HttpClient(server), "https://routes.test/", clock);
NavUpdate? update = null; FreeMapState? state = null; var routes = 0;
nav.Updated += (u, s) => (update, state) = (u, s);
nav.RouteChanged += _ => routes++;
await nav.StartAsync(new GeoPoint(11.0419, 76.0801), new GeoPoint(11.08297, 76.08046));
Check("url puts longitude first", server.Urls[0].StartsWith("https://routes.test/76.080100,11.041900;76.080460,11.082970?"));
nav.OnFix(new GeoPoint(11.05206, 76.08999), 8, 40);
nav.OnFix(new GeoPoint(11.0548, 76.0862), 8, 300);
Check("follows the route: " + update, update is { Turn: "roundabout", Exit: 2 } && state!.GapTo is null);
var away = new GeoPoint(11.0500, 76.0700);
for (var i = 0; i < 5; i++) nav.OnFix(away, 0, null);
Check("missing road gives a dashed line, no early reroute", update!.Turn == "off-route" && state!.GapTo is not null && routes == 1);
clock.Now += TimeSpan.FromSeconds(30);
nav.OnFix(away, 0, null);
Check("reroutes after the wait", routes == 2);
server.Status = HttpStatusCode.BadGateway;
clock.Now += TimeSpan.FromSeconds(30);
for (var i = 0; i < 4; i++) nav.OnFix(away, 0, null);
Check("keeps the old route when the server fails", nav.Route is not null && routes == 2);
nav.Stop(); update = null; nav.OnFix(away, 0, null);
Check("silent after stop", update is null);
var message = "";
try { await nav.StartAsync(away, away); } catch (NavException e) { message = e.Message; }
Check("clear error: " + message, message.Contains("502"));

// Bluetooth packet
var packet = BikePacket.Encode(new NavUpdate("left", 350, string.Concat(Enumerable.Repeat("മലപ്പുറം ", 20)), 5200, 9, 2, 359.9));
var text = Encoding.UTF8.GetString(packet);
Check($"packet is {packet.Length} bytes and valid", packet.Length <= 180 && JsonDocument.Parse(text).RootElement.GetProperty("b").GetInt32() == 0 && !text.Contains('\uFFFD') && text.Contains("മലപ്പുറം"));

// Google helpers
Check("key check", GoogleKey.LooksValid(" AIza" + new string('x', 35) + " ") && !GoogleKey.LooksValid("AIza123") && !GoogleKey.LooksValid(null));
var store = new Dictionary<string, int>();
var trips = new TripCounter(k => store.GetValueOrDefault(k), (k, v) => store[k] = v, 3, clock);
var granted = Enumerable.Range(0, 5).Count(_ => trips.TryTake());
clock.Now += TimeSpan.FromDays(32);
Check("trip limit resets monthly", granted == 3 && trips.TryTake() && trips.Used == 1);
var g = GoogleUpdate.Parse("""{"turn":"left","metres":120,"road":"NH966","remaining":4000,"seconds":610,"exit":null}""");
Check("google update: " + g, g is { Turn: "left", Minutes: 10, Exit: null });
Check("destination text", Destination.Parse("11.08, 76.08") is not null && Destination.Parse("abc") is null && Destination.Parse("NaN, 1") is null && Destination.Parse("99, 1") is null);

// Place search: real Nominatim answer for "melmuri", shortened
var melmuri = """[{"lat":"11.1798755","lon":"76.0176654","name":"Melmuri","display_name":"Melmuri, Pakkulam, Kondotty, Malappuram, Kerala, India"},{"lat":"11.0137141","lon":"76.0524205","name":"Melmuri","display_name":"Melmuri, Ponmala, Ernad, Malappuram, Kerala, India"},{"lat":"11.05","lon":"76.9","name":"","display_name":"12, Main Road, Kerala"}]""";
var osm = new FakeServer(melmuri);
var search = new PlaceSearch(new HttpClient(osm), "https://search.test/search", clock);
var places = await search.FindAsync(" melmuri ", new GeoPoint(11.0418, 76.0801), "en");
Check("nearest place first, with address", places[0] is { Name: "Melmuri", Address: "Ponmala, Ernad, Malappuram, Kerala, India", MetresAway: > 4000 and < 5000 });
Check("place without a name", places[2] is { Name: "12", Address: "Main Road, Kerala" });
Check("search url: " + osm.Urls[0], osm.Urls[0].Contains("q=melmuri&") && osm.Urls[0].Contains("viewbox=75.6,11.5,76.6,10.5"));
await search.FindAsync("melmuri", new GeoPoint(11.0418, 76.0801), "en");
Check("same search is cached", osm.Urls.Count == 1);
async Task<string> SearchError(string q) { try { await search.FindAsync(q, null, "en"); return ""; } catch (NavException e) { return e.Message; } }
Check("one request a second", (await SearchError("manjeri")).StartsWith("Wait") && osm.Urls.Count == 1);
clock.Now += TimeSpan.FromSeconds(2);
Check("works again after the wait", await SearchError("manjeri & co") == "" && osm.Urls[1].Contains("manjeri%20%26%20co"));
Check("short text is refused", (await SearchError("ab")).StartsWith("Type"));

// Calls and messages
var filter = new AlertFilter();
Check("message", filter.Posted("a", "msg", "Rashid", "WhatsApp", false, false, 1) == new PhoneAlert(AlertKind.Message, "Rashid", "WhatsApp"));
Check("same message posted again is ignored", filter.Posted("a", "msg", "Rashid", "WhatsApp", false, false, 1) is null);
Check("next message from the same person", filter.Posted("a", "msg", "Rashid", "WhatsApp", false, false, 2) is not null);
Check("summaries, music and navigation are ignored", filter.Posted("b", "msg", "3 chats", "WhatsApp", false, true, 1) is null
    && filter.Posted("c", "transport", "Song", "Music", false, false, 1) is null && filter.Posted("d", "navigation", "200 m", "Maps", false, false, 1) is null
    && filter.Posted("e", null, "Sale", "Shop", false, false, 1) is null);
Check("call rings once", filter.Posted("p", "call", "Amma", "Phone", true, false, 1) is { Kind: AlertKind.Call, Name: "Amma" } && filter.Posted("p", "call", "Amma", "Phone", true, false, 1) is null);
Check("answered call ends", filter.Posted("p", "call", "Amma", "Phone", false, false, 1) is { Kind: AlertKind.End } && filter.Removed("p") is null);
Check("rejected call ends", filter.Posted("p", "call", "Amma", "Phone", true, false, 2) is not null && filter.Removed("p") is { Kind: AlertKind.End });
Check("dialled call is ignored", filter.Posted("q", "call", "Amma", "Phone", false, false, 3) is null);
var alertBytes = AlertPacket.Encode(new PhoneAlert(AlertKind.Message, string.Concat(Enumerable.Repeat("മലപ്പുറം\"", 30)), new string('W', 60)));
var alertJson = JsonDocument.Parse(alertBytes).RootElement;
Check($"alert packet is {alertBytes.Length} bytes and valid", alertBytes.Length <= 180 && alertJson.GetProperty("k").GetString() == "msg" && !alertJson.GetProperty("n").GetString()!.Contains('\uFFFD'));
Check("end packet", Encoding.UTF8.GetString(AlertPacket.Encode(new PhoneAlert(AlertKind.End))) == "{\"k\":\"end\"}\n");
Console.WriteLine(failed == 0 ? "All passed" : failed + " failed");
return failed;

class FakeServer(string body) : HttpMessageHandler
{
    public List<string> Urls = [];
    public HttpStatusCode Status = HttpStatusCode.OK;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c)
    {
        Urls.Add(r.RequestUri!.AbsoluteUri);
        return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(body) });
    }
}

class FakeClock : TimeProvider
{
    public DateTimeOffset Now = new(2026, 12, 10, 0, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Now;
}
