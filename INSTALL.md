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

Confirm ESP32-S3, 16 MB flash, secure boot disabled and flash encryption disabled. Record the MAC shown by esptool for the Windows installer. Keep this board connected throughout.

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

Use the same PC and a 64-bit Windows installation with .NET Framework 4.8. Replace the sample serial number with the MAC from step 2. For weather, substitute your own approximate city coordinates. The example uses New York City.

```powershell
.\windows\Install.ps1 -SerialNumber "AA:BB:CC:DD:EE:FF" -Latitude 40.71 -Longitude -74.01 -StartAtLogin
```

Omitting both coordinates disables weather. Omit `-StartAtLogin` to skip shortcut creation. The installer compiles and launches the companion under `%LOCALAPPDATA%\ESP32LCD`. To change settings, exit the app from its tray menu and rerun the installer. Remove `Horizon ESP32LCD.lnk` from `shell:startup` to disable an existing sign-in shortcut.

If the clock runs but stats are offline, check the USB cable, serial number and port availability. The app expects the native Espressif USB Serial/JTAG interface. The tray tooltip reports connection state. Local files `status.txt` and `weather.txt` contain the most recent status change and forecast acknowledgment.

## Updates and rollback

Exit the tray app first. In a new PowerShell session, set `$py`, `$port`, `$board` and `$backup` as above using **the original backup folder for this exact device**. Verify the board MAC before writing.

- **Update** only if Tiny Horizon already boots and the partition layout is unchanged. Rebuild and run the layout checker against the original backups and the new build. Write only the app with `& $py -m esptool @board write-flash 0xec0000 build\Horizon.ino.bin`.
- **Return to the factory app** by restoring the saved partition sector with `& $py -m esptool @board write-flash 0x8000 "$backup\factory-table.bin"`. This keeps the dashboard bytes in unused space. The original blank-tail check will therefore reject a fresh install on that device.
- **Diagnostics** are available over USB serial at 115200 baud with newline-terminated commands. `HORIZON?` returns status, `TOUCH?` returns the last touch report and `SD?` counts top-level entries on a supported FAT32 or exFAT card. This optional check reads sectors without mounting or writing to the card.
