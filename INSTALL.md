# Install Tiny Horizon on Windows

These instructions target the Waveshare ESP32-S3-Touch-LCD-3.49 **V2** with 16 MiB flash and 8 MiB PSRAM. Check the case for V2 or the PCB for Rev1.1. See [Waveshare’s revision guide](https://docs.waveshare.com/ESP32-S3-Touch-LCD-3.49).

The installation keeps the original bootloader and uses a verified blank area at the end of flash. It changes which application boots by replacing one partition-table sector. **Stop if the board revision, factory layout or security checks do not match.** Never use Arduino Upload, a merged image or a whole-chip erase with this guide.

## 1. Build

Install [Arduino CLI](https://arduino.github.io/arduino-cli/latest/installation/) and Python 3.11. Open PowerShell in the project root. Run each command separately. Stop on any error.

```powershell
python -m venv .venv
$py = ".\.venv\Scripts\python.exe"
& $py -m pip install esptool==5.7.0
arduino-cli core update-index
arduino-cli core install esp32:esp32@3.3.0
arduino-cli compile --fqbn "esp32:esp32:esp32s3:FlashSize=16M,PSRAM=opi,USBMode=hwcdc,CDCOnBoot=cdc,FlashMode=dio" --build-path build Horizon
```

## 2. Identify and back up the board

Connect a USB data cable. Close any serial monitors and exit Tiny Horizon Link if running. Use Device Manager to find the Espressif USB serial port. Replace the example port below. The following commands reset the board.

```powershell
$port = "COM7"
$board = @("--chip","esp32s3","--port",$port,"--baud","921600")
& $py -m esptool @board flash-id
& $py -m esptool @board get-security-info
& $py -m esptool @board read-mac
```

Confirm ESP32-S3, 16 MB flash, secure boot disabled and flash encryption disabled. Record the MAC shown by esptool so you can identify the display in Settings. Keep this board connected throughout.

Create a fresh private backup directory for this board. The images can contain Wi-Fi credentials. Never publish them.

```powershell
$backup = Join-Path $env:LOCALAPPDATA ("ESP32LCD\Backups\" + (Get-Date -Format yyyyMMdd-HHmmss))
New-Item -ItemType Directory -Path $backup
& $py -m esptool @board --after no-reset read-flash 0 ALL "$backup\original.bin"
& $py -m esptool @board --before no-reset read-flash 0 ALL "$backup\second.bin"
& $py tools\check_layout.py "$backup\original.bin" "$backup\second.bin" build
```

The two reads may take several minutes. Continue only after **Layout verified**. The checker compares both images, validates the factory partition table, checks the factory app name and blank tail, and checks the build layout and app size. It saves the original partition sector as `factory-table.bin`. It cannot identify the physical board revision. Retain the backup folder and printed hash.

## 3. Install the app and select it at boot

Check the COM port and MAC again if you disconnected anything. Run the app write first and wait for successful verification before the partition-table write.

```powershell
& $py -m esptool @board --after no-reset write-flash 0xec0000 build\Horizon.ino.bin
if ($LASTEXITCODE -ne 0) { throw "Application write failed" }
& $py -m esptool @board --before no-reset write-flash 0x8000 build\Horizon.ino.partitions.bin
```

The screen should show the clock or a sync prompt. The first startup can take a few seconds.

## 4. Pair Tiny Horizon Link

Use 64-bit Windows 10 version 1809 or later with .NET Framework 4.8. From 64-bit PowerShell, run the installer from the project root. It uses the Windows media metadata supplied with the OS and compiles and launches the tray app under `%LOCALAPPDATA%\ESP32LCD`.

```powershell
.\windows\Install.ps1
```

Settings opens on first use. To reopen it, double-click the mountain icon in the notification area or right-click it and choose **Settings**.

1. Pick a display from the list. To use the MAC from step 2, select **Enter serial manually**.
2. Enable weather, type a city or postal code and select **Search**. Pick a match if several appear. You can also enter coordinates manually using a period as the decimal separator.
3. Choose whether to start Link when you sign in. Select **Save changes** to apply your choices immediately. Settings stays open and shows **Saved** until you edit again. Select **Close** when finished.

Settings shows the connection and weather status. Disabling weather stops new forecast requests. The board can keep showing the last temperature for 30 minutes and forecast for up to an hour after the last update. Some earlier firmware builds have a fixed place name that stays on screen even when you change the forecast location.

### Updating the Windows app

Exit Link from the tray menu, then rerun `.\windows\Install.ps1`. The clock, metrics and forecast still work with earlier firmware. **Now Playing needs both the new firmware and Link.** Follow the update procedure below for a board already running Tiny Horizon. Link imports existing `device.txt` and `location.txt` settings and saves preferences in `%LOCALAPPDATA%\ESP32LCD\settings.json`. Keep this file private. The sign-in option controls the `Horizon ESP32LCD.lnk` shortcut in `shell:startup`.

Swipe left from the clock while a supported player is open. If you see **No Media**, start playback on this PC and check whether the app appears in Windows media controls. Run `.\tests\media.ps1 -Live` to check what Windows exposes. If the screen stays on **Connecting**, verify both updates are installed and Link reports **Now Playing**. See [controls and player selection](README.md#now-playing).

For scripted installs, the original options still work. Omitted options preserve existing settings. Replace these example values with your own.

```powershell
.\windows\Install.ps1 -SerialNumber "AA:BB:CC:DD:EE:FF" -Latitude 40.71 -Longitude -74.01 -StartAtLogin
```

If the clock runs but stats are offline, check the USB cable, serial number and port availability. The app expects the native Espressif USB Serial/JTAG interface. The tray tooltip reports connection state. Local files `status.txt` and `weather.txt` contain the most recent status change and forecast acknowledgment.

If **Connecting** interrupts playback, check `%LOCALAPPDATA%\ESP32LCD\link-health.txt`. It holds the latest connection event and counters since Link started. A missed reply increments `missed`. Link skips that update and continues on the same port. Three consecutive timeouts or a port error trigger a reconnect. A rising `reconnects` count means Link is trying to reopen the connection. The packet labels are `MD1` for media, `HZ1` for the clock and PC stats, and `WX1` for weather. The file contains no media metadata.

## Firmware updates and rollback

Exit the tray app first. In a new PowerShell session, set `$py`, `$port`, `$board` and `$backup` as above using **the original backup folder for this exact device**. Verify the board MAC before writing.

- **Update** only if Tiny Horizon already boots and the partition layout is unchanged. Rebuild and run the layout checker against the original backups and the new build. Write only the app with `& $py -m esptool @board write-flash 0xec0000 build\Horizon.ino.bin`.
- **Return to the factory app** by restoring the saved partition sector with `& $py -m esptool @board write-flash 0x8000 "$backup\factory-table.bin"`. This keeps the dashboard bytes in unused space. The original blank-tail check will therefore reject a fresh install on that device.
- **Diagnostics** are available over USB serial at 115200 baud with newline-terminated commands. `HORIZON?` returns status, `TOUCH?` returns the last touch report and `SD?` counts top-level entries on a supported FAT32 or exFAT card. This optional check reads sectors without mounting or writing to the card.
