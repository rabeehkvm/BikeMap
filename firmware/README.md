# Handlebar display (ESP32-C3 + round GC9A01)

![Display screens](../docs/display.png)

Shows the turn, distance, road name, time and distance left. The phone app does the navigation.

![Calls and messages](../docs/alerts.png)

Also shows calls, missed calls, messages and reminders: who and which app, never the message text.

**Status:** the message reader and all screens are tested on a PC. The full firmware has not yet been compiled for the chip or run on a board.

## Parts

- ESP32-C3 SuperMini
- 1.28" round GC9A01 display, 240 x 240, SPI, 7 pins
- 7 jumper wires and a USB-C data cable

## Wiring

| Display | ESP32-C3 |
|---|---|
| VCC | 3V3 (not 5V) |
| GND | GND |
| SCL | GPIO4 |
| SDA | GPIO6 |
| DC | GPIO5 |
| CS | GPIO7 |
| RST | GPIO10 |

Keep the wires under about 10 cm. Wire it with USB unplugged.

## Load the firmware

1. Install VS Code with the PlatformIO extension.
2. Open this `firmware` folder and connect the board by USB.
3. Click Upload, or run `pio run -t upload`.
4. If the board is not found: hold BOOT, press and release RESET, release BOOT, and upload again. Then press RESET.

## Test

1. **Without a phone:** after the "BikeMap" screen appears, press BOOT once. It plays seven sample screens, with a sample message and call.
2. **With the phone:** open the app, tap Connect bike, choose a destination and tap Start.

| Problem | Try |
|---|---|
| Black screen | Check VCC, GND and RST, then DC and CS |
| Colours like a photo negative | `p.invert = false` in `src/Board.h` |
| Red and blue swapped | `p.rgb_order = true` in `src/Board.h` |
| Noise or stripes | `b.freq_write = 20000000` in `src/Board.h` |

## Calls and messages

- **Android:** in the app tap Calls and messages, then Continue, and turn on BikeMap. If Android says the setting is restricted (apps not from the Play Store): Settings, Apps, BikeMap, three dots, Allow restricted settings.
- **iPhone:** connect the bike in the app, tap Pair, then Allow. The display reads iOS notifications directly (Apple's ANCS). If it stops working, choose Forget This Device for BikeMap in Bluetooth settings and connect again.
- A call stays until it is answered or ends, at most 45 seconds. Others show for 6 seconds.
- Within 200 m of a turn, the call or message takes the road name's place, so the turn stays visible.
- You cannot answer or reject a call from the display yet.

## Behaviour

- Ring: fills up over the last 300 m before a turn.
- No update for 10 seconds, or Bluetooth lost: the turn goes grey with "No update from phone". After 60 seconds it is cleared.
- Road names: English letters only. Malayalam words are left out, road numbers such as NH966 stay.
- Android sends without Bluetooth encryption yet, so someone close by with special equipment could read caller names. Add pairing before selling it.

Power it by USB for now. Do not connect it to a motorcycle's 12 V: that needs a fused 12 V to 5 V converter.
