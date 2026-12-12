# Tiny Horizon

*A little world on your desk.*

Tiny Horizon turns a [Waveshare ESP32-S3-Touch-LCD-3.49 V2](https://docs.waveshare.com/ESP32-S3-Touch-LCD-3.49) into a 640 × 172 desk clock with an animated landscape. Clouds drift across the mountains, snow falls over the lake, and stars come out after sunset.

![Eight example weather scenes rendered by Tiny Horizon](weather.png)

## Four pages, one USB cable

| Page | What you see |
| --- | --- |
| Clock | Local time and date, a seconds bar, outdoor temperature in °F and a scene that follows the weather |
| System | CPU, memory and GPU utilization with the last 60 samples |
| Graphics | NVIDIA GPU temperature in °C, power draw and video memory use |
| Weather | Current conditions, today’s high and low, and a three-day forecast |

Swipe left or right to change pages. Swipe right from the clock to jump to the forecast. Hold for about a second and release to cycle brightness. A short press of BOOT while running also advances one page.

[See the dashboard previews](preview.png) with sample readings.

## Getting started

You’ll need the **V2 board** (V2 case sticker or Rev1.1 PCB), a USB data cable and a 64-bit Windows PC. V1 uses different display wiring. This source release targets a specific 16 MiB Waveshare factory layout.

1. Follow the [installation and recovery guide](INSTALL.md) to build the firmware, back up the original flash and verify the partition layout. **Avoid Arduino Upload and merged flash images.** They can overwrite the factory app.
2. Run `.\windows\Install.ps1` from the project root in PowerShell. **Tiny Horizon Link** opens Settings on first use. Select your display, optionally enable weather and startup at sign-in, then choose **Save changes**.
3. Double-click the mountain icon in the Windows notification area or right-click it and select **Settings**. Check the USB connection and forecast status or change your preferences without reinstalling.

[Preview the Windows settings window](assets/link-settings.png)

## How it works

The ESP32 draws every frame, handles gestures and keeps time on its hardware clock. Tiny Horizon Link syncs the clock and sends a checksummed USB message once per second. PC metrics stay local. NVIDIA readings use NVML device 0. Unsupported counters show dashes.

Search for a city or postal code in Settings, or enter approximate coordinates. Searches go to [Open-Meteo](https://open-meteo.com/en/docs/geocoding-api) using location data from [GeoNames](https://www.geonames.org/). With weather enabled, Link sends the selected coordinates to Open-Meteo every 15 minutes for a forecast. The board itself needs no Wi-Fi credentials. No SD card is required.

If the USB feed stops, the stats pages show an offline message after five seconds. The clock keeps running while powered. After 30 minutes without weather, the temperature disappears and the clock uses a 6 AM to 7 PM daytime fallback. The forecast expires after one hour.

## Development

Build the Windows app without installing it with `.\windows\Install.ps1 -BuildOnly`. Run `.\tests\settings.ps1` to check preferences, migration, validation and the settings window. Add `-Online` to exercise a sample postal-code lookup and forecast. Add `-Preview settings.local.png` to render the window using sample data.

The portable renderer lives in [Horizon/dashboard.h](Horizon/dashboard.h). The [Arduino sketch](Horizon/Horizon.ino) handles the hardware and [Tiny Horizon Link](windows/Horizon.cs) supplies data.

Run the desktop tests from the project root with a C++17 compiler. They exercise swipes, packet checksums, weather parsing and stale readings without a board.

```powershell
g++ -std=c++17 -O2 tests/preview.cpp -o preview.exe
.\preview.exe
g++ -std=c++17 -O2 tests/weather.cpp -o weather.exe
.\weather.exe
```

The programs output RGB24 files. To regenerate the PNGs, install Pillow and run `python tests/render.py`. The font atlas is already included. To rebuild it, run `python assets/glyphs.py`.

## Credits and license

- Original Tiny Horizon code is available under the [MIT License](LICENSE).
- [Space Grotesk](https://github.com/floriankarsten/space-grotesk) and the generated glyph atlas retain the [SIL Open Font License](assets/OFL.txt).
- Weather data comes from [Open-Meteo](https://open-meteo.com/). Review its [terms](https://open-meteo.com/en/terms) before deploying a commercial weather integration.
- The display setup and touch mapping follow [Waveshare’s V2 hardware example](https://github.com/waveshareteam/ESP32-S3-Touch-LCD-3.49-V2/tree/1c157e6e8e68b89fd4dc400f46bf1724cb64a57e/Arduino/examples/09_LVGL_V8_Test).
