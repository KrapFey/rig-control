# Getting started

## Install

1. Install [PawnIO](https://pawnio.eu) (`winget install namazso.PawnIO`). Without it there are no motherboard fans or CPU temperatures.
2. Run `rig-control-<version>-setup.exe` from [Releases](https://github.com/KrapFey/rig-control/releases/latest). Windows asks for
   administrator rights once.
3. Exit other fan apps. While FanControl runs, RigControl leaves the fans alone.

**No installer?** The `win-x64.zip` is the same app. Extract it to a folder that only administrators can write to:
RigControl runs as administrator, so nothing else should be able to change its files.

## First steps

- **Coming from FanControl?** Import its setup on the Overview or in Settings → Fans and sensors: curves, fan names and fan settings.
- **Otherwise** choose **Set up cooling…** on the Overview: it suggests curves and shows them before anything changes.
- **Settings → General → Start with Windows** starts RigControl in the tray, without asking for rights each time.

## Your PC

![Your PC: case, cooler, numbered fan places on the drawing, and location and airflow of the chosen fan](screenshots/your-pc.png)

RigControl suggests from their names where the fans are. Correct it under **Overview → Your PC → Set up your PC**:

- Choose a fan, then click its place, or drag it there. **Spin up** shows which fan it is.
- **Airflow** says how the fan is mounted: in or out. This changes the picture, not the fan.
- Pick the case, its colour, the cooler, the memory sticks and the graphics card. The parts are generic, not a copy of yours.

The same menu chooses what else the Overview shows. A wide window lists every fan, temperature, light and device.

## Handy to know

| | |
|---|---|
| **Search** (Ctrl+F) | Finds pages, settings, devices, curves and fans |
| **Undo** (Ctrl+Z) | Takes back a saved setting. What goes straight to a device, like a monitor's brightness, isn't covered |
| **Backups** | The last 30 versions, in Settings → Backups and files |
| **Modes** | Cooling, lighting and device settings that switch together: on the Overview, from the tray, with Ctrl+Alt+Shift+1 to 9, or with a game |
| **Games** | Settings → Games and programs: profiles that apply while a game or program runs |
| **Low mode** | Settings → General: Automatic, On or Off. The 3D view stands still and the window updates about once a second |
| **Tray icon** | Shows a temperature or the airflow. Click it to open RigControl, right-click it to switch profiles |
| **Notifications** | A stopped fan, a low battery, a CPU or graphics card that stays hot |
| **Dark while locked** | Settings → General: lights off while Windows is locked |

Windows 11 hides new tray icons: drag it onto the taskbar to keep it in view.

## Updates

RigControl asks GitHub for a newer release at start and once a day, and updates when you click. It checks the installer against the
SHA-256 that GitHub publishes. Turn this off in Settings → Updates. Uninstalling keeps your settings unless you choose otherwise.
