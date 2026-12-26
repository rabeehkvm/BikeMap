# BikeMap

Bike navigation app for Android and iPhone in .NET MAUI. It sends turn directions over Bluetooth to a small ESP32 display on the handlebar, with calls, messages and reminders.

- **Free map**: MapLibre, OpenStreetMap data and an OSRM route. No key needed.
- **Google Maps**: Google Navigation SDK, using each customer's own API key.

## Status

| Part | State |
|---|---|
| `BikeNav.Core` (navigation logic) | Builds, all 31 tests pass |
| `BikeNav.App` (MAUI app) | Not yet built or run on a phone |
| Google bridges (Kotlin, Swift) | Not yet built, off by default |
| `firmware` (ESP32-C3 round display) | Reader and screens tested on a PC. Not yet compiled for the chip |

## Start

    dotnet workload install maui
    dotnet run --project BikeNav.Core.Tests
    dotnet build BikeNav.App -t:Run -f net10.0-android

Display wiring and firmware: [firmware/README.md](firmware/README.md).

See [SETUP.md](SETUP.md) for iPhone, Google mode and the Bluetooth packet format.

## Third-party

MapLibre GL JS is included in `BikeNav.App/Resources/Raw/wwwroot` under its own licence (`maplibre-LICENSE.txt`).
Map and search data © OpenStreetMap contributors.
