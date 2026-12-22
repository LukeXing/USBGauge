# USB Gauge

USB Gauge shows connected USB devices, their ports and available battery readings in one small Windows panel. It runs on demand and exits when you close it.

[Download the portable EXE](https://github.com/LukeXing/USBGauge/releases/latest/download/USBGauge.exe) · [Download the install package](https://github.com/LukeXing/USBGauge/releases/latest/download/USBGauge-windows-x64.zip) · [Release notes and checksums](https://github.com/LukeXing/USBGauge/releases/latest)

![USB Gauge showing example devices, battery percentages and charging status](docs/preview.png)

## Get started

Requires Windows 10 or 11 x64 with .NET Framework 4.8. The executable and PowerShell scripts are unsigned. You can check the download against `SHA256SUMS.txt` with `Get-FileHash` in PowerShell.

- **Portable** — Open `USBGauge.exe` directly.
- **Install for your account** — Extract the entire ZIP. Review the scripts and run `.\install.ps1` from PowerShell in the extracted folder. If local policy blocks unsigned scripts, use the portable executable.

After installing, open **USB Gauge** from Start or press **Win+R**, type `usbgauge`, and press Enter. Running the command again brings back the existing window.

## Using the panel

- **All devices** shows one entry per physical USB connection. Expand **Hubs & system devices** for the rest. A mouse connected by cable and a separate wireless receiver have different ports and readings.
- **Batteries** shows only devices with a current reading. A low battery turns amber at 20% and red at 10%. Charging uses a lightning bolt.
- Click any device to star it, set a local display name, copy its Windows instance ID, or open its Windows properties. Clear the name and save to restore the original. Favorites and names follow the Windows instance, which can change if you move a device to another port.
- Drag the header to move the panel. The pin keeps it above other windows. The panel remembers the last tab, so choosing Batteries before closing gives you a compact battery widget next time.
- **Minimize** keeps it in the notification area. Hover for a summary, click to restore, or right-click for refresh and exit. In the tray, USB Gauge asks Windows to notify you once per low-battery episode at 20% or below while the device isn't reporting that it's charging.
- **Close** exits completely. No service, sign-in startup, scheduled task, administrator rights or network connection is required.

| Shortcut | Action |
| --- | --- |
| Ctrl+1 / Ctrl+2 / Ctrl+3 | All devices / Batteries / Favorites |
| F5 | Refresh now |
| F2, then Enter | Edit and save a name in device details |
| Tab, then Space or Enter | Select and activate a control |
| Up / Down, Page Up / Page Down | Scroll a long list |
| Ctrl+M | Minimize to tray |
| Esc | Go back from details or exit the panel |

## How readings work

The app refreshes when opened, when Windows reports hardware changes or resume, and once a minute while running. It uses [present Windows device instances](https://learn.microsoft.com/en-us/windows/win32/api/cfgmgr32/nf-cfgmgr32-cm_get_device_id_listw) and their parent relationships to group the interfaces of composite devices. Host controller root hubs and paired Bluetooth accessories are outside the USB list. A USB Bluetooth adapter appears as a device.

| Source | Coverage |
| --- | --- |
| Windows | Device battery percentage when available and [USB battery-class devices](https://learn.microsoft.com/en-us/windows/win32/power/enumerating-battery-devices) such as compatible UPS units |
| USB HID | Standard feature reports declaring [Battery Strength](https://usb.org/sites/default/files/hut1_2.pdf#page=78) or [Relative State of Charge](https://usb.org/sites/default/files/pdcv10_0.pdf#page=29) |
| Razer | Basilisk V3 Pro (`1532:00AA/00AB`) and BlackShark V2 HyperSpeed (`1532:056E/0565`). Model-specific battery and charging queries based on [OpenRazer](https://github.com/openrazer/openrazer/blob/master/driver/razermouse_driver.c) and [BlackShark WebHID](https://github.com/justik13/razer-blackshark-v2-hyperspeed-webhid). Both cable modes and the Basilisk receiver were tested with live hardware. The BlackShark receiver remains unverified. |
| Codex Micro | With a single `303A:8360` attached, reads the latest Work Louder Input status from the last 64 KiB of `%APPDATA%\input\logs\main.log`. Requires recent status logging in the expected format. A disconnect or a reading over two minutes old invalidates it. Tested with recorded status data. |

USB charging alone doesn't supply a percentage. A receiver may stay plugged in when its peripheral is asleep or charging by cable. No reading is displayed when the hardware, driver, app or protocol can't provide one. A reported zero is a real value. The app doesn't configure hardware or change driver settings. Windows properties are opened through [Device Manager](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/invoking-a-device-properties-dialog-box-from-a-command-line-prompt).

## Build from source

Use Windows 10 or 11 x64 with the built-in .NET Framework 4.8 compiler and Windows PowerShell 5.1 or later. From this folder, run the following commands.

```powershell
.\build.ps1 -Tests
.\install.ps1
```

The build has no package downloads. `dist\USBGauge.exe` also runs directly. Checks exercise the live inventory and use fixtures to verify filtering, names, favorites, unplugging and stale readings. They write preview images to the ignored `build` directory. Run `.\build\Checks.exe --scan` for a console report after building with tests.

The installer copies the program and uninstaller into `%LOCALAPPDATA%\Programs\USBGauge`. It creates a Start Menu shortcut, a per-user [App Paths registration](https://learn.microsoft.com/en-us/windows/win32/shell/app-registration), and an Installed apps entry. Preferences are kept in `HKCU\Software\USBGauge` under hashed device identifiers. Close the app before updating or removing it. Uninstall via **Settings → Apps → Installed apps → USB Gauge**, or run `.\uninstall.ps1` to remove the install and preferences.
