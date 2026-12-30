# RigControl

<img src="src/RigControl/Assets/RigControl.png" width="72" align="right" alt="RigControl's icon: a case fan with an orange ring">

A Windows app for your PC's fans, RGB lighting, mouse, keyboard and headset. Free and open source.

![Overview: a PC in 3D with spinning fans, temperatures and fan speeds on lines, and the last 3 minutes below](docs/screenshots/overview.webp)

<sub>Every picture here shows demo mode: made-up hardware, not a real PC.</sub>

## Install

1. Install [PawnIO](https://pawnio.eu), which reads the sensors: `winget install namazso.PawnIO`
2. Run `rig-control-<version>-setup.exe` from [Releases](https://github.com/KrapFey/rig-control/releases/latest).
3. Close other fan or RGB apps. RigControl can take over your FanControl curves.

Windows 10 (1904x) or 11, x64. More in [Getting started](docs/getting-started.md).

## Before you start

- RigControl runs **as administrator**: fans and sensors can't be reached otherwise.
- **A lost temperature sensor means 100 %** for the fans whose curve follows it. Graphics card fans go back to the card if its
  temperature can't be read.
- **Pumps:** RigControl keeps a pump at 50 % or more only on coolers it runs through liquidctl. On a motherboard header a curve can go
  lower, so set the pump's **Minimum** to what its maker advises. [More](docs/cooling.md#pumps)
- **Graphics card fans stay on the card's own control** until you switch them over in Cooling.
- When RigControl exits, fans go back to the hardware. NZXT controllers and liquidctl devices can't do that: their fans are set to
  60 %, pumps to 100 %.

## Overview

Your PC in 3D, built from your own fans, cooler and lights. Fans turn at their real speed and glow by temperature.
You choose [where each fan is](docs/getting-started.md#your-pc) and which way it blows. Below it: up to an hour of temperatures.

## Cooling

![Cooling: a fan curve, the cooler it runs in 3D, and a strip with a slider for each fan](docs/screenshots/cooling.png)

Drag the points of a curve, then pick a curve for each fan. Mix curves, set limits, keep several profiles.
[More about cooling](docs/cooling.md)

## Lighting

![Lighting: the PC with every light live, the list of devices, and the effects below](docs/screenshots/lighting.png)

One effect across every device, or its own for each device, zone and LED. Lights can follow a temperature or your music.
[More about lighting](docs/lighting.md)

## Devices

![Devices: a mouse in 3D with its scroll wheel, polling rate, buttons, DPI and battery on lines](docs/screenshots/device-mouse.png)

Click a part of the drawing to change it: DPI, buttons, key depth, equaliser, battery limits.
The drawing shows the kind of device, not your exact model. [More about devices](docs/devices.md)

## Settings and low mode

![Settings: start with Windows, what the tray icon shows, low mode, dark while locked](docs/screenshots/settings.png)

**Low mode** stops the 3D animation while a game runs and leaves the graphics card to it; fans and lights carry on.
Settings are backed up by themselves, and Ctrl+Z takes back a change.

## Supported hardware

| Kind | What works |
|---|---|
| Fans and pumps | Motherboards, graphics cards, NZXT, Corsair, Lian Li, MSI, ASUS and Razer controllers |
| Lighting | Hundreds of devices through OpenRGB, Philips Hue, Razer Seiren V3 Chroma |
| Mice | Razer, SteelSeries, ASUS, Logitech |
| Keyboards | SteelSeries Apex Pro, Razer, Logitech, any with VIA |
| Audio | About 50 headsets, Razer and SteelSeries microphones, Razer speakers and earbuds |
| Others | Razer gamepads and Blade laptops, webcams, monitors (DDC/CI) |

[The full table](docs/supported-hardware.md) says which models, and which were never tried on the real device.

## More

[Getting started](docs/getting-started.md) · [Cooling](docs/cooling.md) · [Lighting](docs/lighting.md) ·
[Devices](docs/devices.md) · [Supported hardware](docs/supported-hardware.md) ·
[Troubleshooting](docs/troubleshooting.md) · [Building](docs/building.md) · [Credits](docs/credits.md)

GPL-3.0-or-later, see [LICENSE](LICENSE). Not affiliated with any hardware vendor or with OpenRGB or FanControl.
