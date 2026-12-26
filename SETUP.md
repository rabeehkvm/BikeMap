# Bike Navigation (.NET MAUI, Android and iPhone)

| Project | What it is |
|---|---|
| BikeNav.App | The MAUI app |
| BikeNav.Core | Route, progress, rerouting, Bluetooth packet. Plain .NET 10 |
| BikeNav.Core.Tests | `dotnet run --project BikeNav.Core.Tests` |
| BikeNav.Google.Android | Kotlin bridge to Google's Navigation SDK |
| BikeNav.Google.iOS | Swift bridge to the same SDK |

## Part 1: free map (do this first)

1. Install the .NET 10 SDK, then `dotnet workload install maui`. iPhone builds need a Mac with Xcode.
2. In `BikeNav.App.csproj` set your own `ApplicationId`. In `Config.cs` set your company name.
3. Android: `dotnet build BikeNav.App -t:Run -f net10.0-android`
4. iPhone (on the Mac): `dotnet build BikeNav.App -t:Run -f net10.0-ios`

Search for a place, press and hold on the map, or type latitude, longitude.

> **Place search uses OpenStreetMap's public Nominatim server. Read its policy: https://operations.osmfoundation.org/policies/nominatim/**
> One request a second for all your users together, no search-as-you-type, visible OpenStreetMap credit, and access can end at any time.
> It is fine for testing. For a product, run your own server or use a paid provider: change `SearchUrl` in `Config.cs`.
> Many small shops are not in OpenStreetMap, so press and hold on the map stays as the backup.

Google Maps can be selected and a key saved, but it falls back to the free map until Part 2 is done.

## Part 2: Google mode

Google publishes no .NET package for its Navigation SDK, so two small bridges call it. Turn them on one phone type at a time.

### Android

1. Install Android Studio (for JDK 17+ and the SDK). Create the Gradle wrapper once in
   `BikeNav.Google.Android/native`: `gradle wrapper --gradle-version 9.1.0`
2. Build: `dotnet build BikeNav.Google.Android`. The first build reports missing Java dependencies
   (XA4241 / XA4242) and names a NuGet package for each. Add those packages and build again until it is clean.
3. Set `<GoogleNav>true</GoogleNav>` in `BikeNav.App.csproj` and run.

### iPhone (needs a Mac)

1. In Xcode create a **Framework** project named `NavBridge` in `BikeNav.Google.iOS/native`, language Swift, iOS 17.
2. Delete its sample file and add `NavBridge.swift`.
3. Add these Swift packages, version 11.4.0: `https://github.com/googlemaps/ios-navigation-sdk` (GoogleNavigation)
   and `https://github.com/googlemaps/ios-maps-sdk` (GoogleMaps).
4. Set *Build Libraries for Distribution* to No, build it in Xcode, then `dotnet build BikeNav.Google.iOS`.
5. Set the app's iOS minimum version to 17.0 and `<GoogleNav>true</GoogleNav>`.
   Google's resource bundles must end up in the app. If the map is blank, add them as `BundleResource`.

## How customer keys work

- **Create Google API** opens each Google Cloud page in order. The customer makes the key and pastes it in.
- The key is stored in Android Keystore / iPhone Keychain, on that phone only.
- One started Google trip = one billed request. Rerouting in the same trip is not billed.
- The app stops at 900 trips a month per phone (`Config.GoogleTripsPerMonth`).
- Changing a key needs an app restart, because Google's SDK reads it once.
- The SHA-1 on the key page is the build's signing key. Play Store builds use Google Play's signing key.

## Before you sell it

- Ask Google in writing whether your customers may use their own keys in your paid product.
- Replace the public search server (see the note in Part 1).
- Replace the public OSRM address in `Config.cs` with your own server.
- Keep Google routes on the Google map only. The app already does.

## Bluetooth packet for the ESP32

One UTF-8 JSON line per update, at most 180 bytes, written to the characteristic in `Config.cs`:

    {"t":"left","m":350,"r":"Malappuram Bypass Road NH966","d":5200,"e":9,"b":126}

t = turn, m = metres to it, r = road, d = metres left, e = minutes left, x = roundabout exit, b = heading (free map only).
Turns: straight, left, right, slight-left, slight-right, sharp-left, sharp-right, uturn, roundabout, arrive, off-route.

Calls and messages (Android only, the iPhone display reads these from iOS itself):

    {"k":"msg","a":"WhatsApp","n":"Rashid"}

k = call, missed, msg, remind, or end (call finished). n = name, a = app. The iPhone app sends `{"k":"ios"}` once after connecting.

**Play Store:** notification access is a sensitive permission. The app shows the required explanation first, but you also need a privacy policy that says the same.
