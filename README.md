# RigControl

<img src="src/RigControl/Assets/RigControl.png" width="72" align="right">

An open-source Windows app for your PC's fans, RGB lighting and gaming peripherals. Build temperature-based fan
curves for motherboard, GPU, fan-controller and AIO fans, light every RGB device in sync, set up your mouse,
headset and keyboard, and watch it all live on a 3D drawing of your own PC.

![Overview: the PC in 3D with its temperatures and fan speeds on it, every fan and light beside it, and the last hour below](docs/screenshots/overview.png)

| | |
|---|---|
| ![Cooling: a curve in its editor, the part it cools in 3D, and a strip for each fan](docs/screenshots/cooling.png) | ![Lighting: every light live on the 3D PC, with the effects below](docs/screenshots/lighting.png) |
| ![Devices: a mouse in 3D with its settings on lines](docs/screenshots/device-mouse.png) | ![Devices: keys picked on the drawn keyboard, with their actuation depth below](docs/screenshots/device-keyboard.png) |
| ![Your PC: the case, its cooler, and where each fan is](docs/screenshots/your-pc.png) | ![Supported devices, fuzzy search for "kraken x"](docs/screenshots/supported.png) |

<sub>Screenshots use RigControl's demo mode (made-up hardware), not a real PC.</sub>

## Features

- **Your PC in 3D:** built from your own fans, cooler, graphics card and lights.
  Fans turn with their speed, rings take the colour of their temperature or their lighting, and air goes in and out where it does in yours.
  - **Location and airflow per fan** (Overview → Set up your PC): RigControl suggests them from the fans' names; you set where
    each one is and whether it takes air in or lets it out, or drag it to another place. Case, colour, radiator and memory too.
  - **The last 3 minutes, 15 minutes or hour** of temperatures and airflow under it.
  - The drawing shows the kind of part or device, not your exact model.
- **Low mode** (Settings → General): Automatic, On or Off. While a game runs, the 3D view stands still and the window updates about
  once a second. Fan control, lights and warnings work as always.
- **Fans:** every motherboard fan chip, CPU and GPU that
  [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) supports, plus a
  native driver for the NZXT HUE 2 family (Smart Device V2, RGB & Fan Controller, 3+6 channel models). 
  LibreHardwareMonitor also drives the Razer PWM PC Fan Controller (8 fans; quit Razer Synapse first).
- **More controllers and AIOs through [liquidctl](https://github.com/liquidctl/liquidctl):** Corsair Commander
  and Hydro, NZXT Kraken and Smart Device, Asetek-based coolers, ASUS Ryujin, Lian Li Uni hubs, MSI coolers and more.
  - A bundled copy runs as a small helper, started only when such a device is plugged in.
  - Pumps never go below 50%.
  - Lighting-only devices are never touched.
  - Any NZXT HUE 2 controller can be switched to liquidctl's driver in **Settings → Fans and sensors**.
- **Curves:** graph curves you drag in place, mix (max/min/average of other curves) and flat curves.
  Deadband and response time per curve; minimum, start, stop and step limits per fan.
- **Graphics card fans** are always shown and stay on the card's own control until you switch them to RigControl in Cooling;
  they go back to it when RigControl stops.
- **Safe by default:**
  - A fan whose temperature sensor disappears goes to 100%.
  - On exit or crash every fan goes back to the hardware's own control. NZXT controllers hold the last speed they were given, so they're set to a safe 60%.
  - RigControl stays hands-off while FanControl is running.
- **Lighting:** hundreds of RGB devices (RAM, GPUs, motherboards, keyboards, mice, controllers…) through a
  bundled, headless [OpenRGB](https://codeberg.org/OpenRGB/OpenRGB) 1.1, plus a native Razer Seiren V3 Chroma driver.
  - **Synced effects across every device:** rainbow wave, colour cycle, breathing, static and gradients.
  - **Temperature lighting:** colour follows any sensor.
  - **Audio lighting:** a level meter, a spectrum (bass to treble) or a beat pulse, following what your PC plays or
    a microphone. Only loudness and pitch are measured; nothing is recorded, saved or sent, and it listens only while
    an audio effect is on.
  - **Per device:** keep the synced effect, give it its own effect (any of RigControl's effects, with its own colours
    and speed), use one of the device's built-in effects, or turn it off.
  - **Per fan:** on controllers that report their fans (NZXT hubs, for example) each fan plays the whole effect by itself
    instead of one slice of it; an effect can also run per zone or once across the whole device.
  - **Per zone and per LED:** any zone (fans, motherboard headers…) can show its own colour, a colour for each LED
    (paint them with a brush), or stay off while the rest follow the synced effect.
  - **ARGB headers:** set how many LEDs hang off each addressable header (the board can't detect it); RigControl keeps
    the count and applies it whenever the lighting engine starts.
  - **Profiles,** live LED previews, and **Identify**, which pulses one device.
  - **Philips Hue:** pair a bridge (Lighting → Philips Hue…) and its colour lamps join in, about twice a second.
  - RigControl steps aside while another OpenRGB is running.
- **Devices:** every mouse, keyboard, headset and more drawn in 3D with its settings on it, and live battery in the tray tooltip.
  - **Mice:** 137 Razer mice: DPI (type it, step it, presets or slider), on-device DPI stages that follow the
    mouse's DPI button live, polling rate (up to 8000 Hz, mouse and receiver), sleep and low-battery thresholds,
    the Basilisk V3 and V4's scroll wheel (tactile or free spin, Smart Reel, acceleration), lift-off distance, sensor
    rotation, and what each button does, kept in the mouse itself: another button, a key or shortcut, media, DPI, or a
    second layer while a HyperShift button is held. Settings go to the profile the mouse is on.
  - **SteelSeries mice** (Rival, Sensei, Aerox, Prime, Kana, Kinzu: about 75 models, through
    [rivalcfg](https://github.com/flozz/rivalcfg) in the bundled Python): DPI presets, polling rate, sleep timer,
    battery, and on most what each button does (the Aerox 9's twelve side keys too). Settings are sent live, never saved
    to the mouse's flash, and sent again when the mouse appears.
  - **ASUS ROG and TUF mice** (21 models: Chakram, Gladius, Keris, Harpe, Spatha, Strix Impact, Pugio, TUF M3/M4…):
    DPI presets and polling rate, read back from the mouse; protocol and model data from libratbag.
  - **Logitech mice** (wired, Lightspeed, Unifying, Bolt) over HID++ 2.0: DPI, report rate, battery. The mouse stays
    in its onboard-profile mode, so its own DPI button keeps working. Older G mice on HID++ 1.0 (G5, G500/G500s,
    G700/G700s, G9/G9x): current DPI, from libratbag's protocol; their onboard profiles are left alone.
  - **Headsets:** about 50 headsets through a bundled [HeadsetControl](https://github.com/Sapd/HeadsetControl):
    battery, sidetone, mic volume, auto-off, EQ preset, noise cancelling, lights, voice prompts, rotate to mute.
    RigControl itself adds the SteelSeries Arctis Nova Elite, Nova 4 and 4X, newer Nova 5X and Pro Wireless X versions, the wired
    Nova Pro and GameBuds X (so far only tried against simulated ones).
  - **SteelSeries Alias and Alias Pro microphones:** levels, monitoring, sample rate, a live meter and the lights (so far
    only tried against a simulated one).
  - **VIA keyboards** (QMK firmware with VIA, protocol 12+: Keychron and many others): lighting brightness,
    effect, speed and colour, asked from the keyboard itself, set live.
  - **Logitech keyboards** (HID++ 2.0): F-key/media-key swap, Windows-key lock, backlight brightness, report rate
    and battery, each only when the keyboard lists that feature (details from Solaar).
  - **Razer keyboards** (97 models): game mode (the keyboard's own Windows-key lock, also
    followed when you press Fn+F10), polling rate up to 8000 Hz on newer models, switch optimisation on the Huntsman
    V2 and BlackWidow V4 HyperSpeeds, battery and sleep timer on wireless ones, and on the analog Huntsmans actuation
    (one depth for every key) with rapid trigger on the V3s.
  - **Razer headsets** (36 connections: BlackShark V2 HyperSpeed, V2 Pro (2023), V3, V3 Pro and V3 X, Kraken V4 family,
    Barracuda, Kraken Kitty V3): sidetone, auto-off, battery on most, EQ presets on the V3 X family.
  - **Older Razer headsets:** Nari family, the first BlackShark V2 Pro, wired Krakens (Kitty, X USB, V3, V3 X, V3
    HyperSense, V4 X) and the Kraken V3 Pro: light brightness, haptics, sidetone and auto-off, where they have them.
  - **Razer Seiren V3 Chroma:** a live input meter, microphone, headphone and monitoring levels, sample rate, gain
    control, what the front dial does and the indicator lights.
  - **Razer gamepads** (Wolverine V3 and V4, Raiju V3 Pro, Kitsune): stick deadzones, triggers as analog or button with
    rapid trigger, vibration, opposite directions, polling rate up to 8000 Hz, sleep and battery.
  - **Razer speakers, earbuds, chairs and more:** Leviathan V2, Nommo V2 and Pro, Clio, Hammerhead V3 HyperSpeed, Soma
    and Freyja haptics, Stream Controllers: subwoofer, EQ, gestures, haptic zones, sleep, brightness.
  - **Webcams** of any brand: picture, exposure, white balance, focus and zoom, as far as the camera has them, without
    starting it; on Razer's Kiyos also HDR, field of view and noise reduction.
  - **Monitors** of any brand that take commands over their video cable (DDC/CI): brightness and contrast; the picture
    modes of Razer's Raptor 27.
  - **Keyboards with adjustable switches:** actuation depth for every analog key and rapid trigger on the SteelSeries
    Apex Pro keyboards: the original, TKL (2019), Gen 3 (all firmware 4.16.8), TKL (2023), TKL Gen 3 and Mini (both 1.19.7),
    TKL Cyber, TKL Steel and Mini Gen 3,
    and the TKL Wireless (2023), TKL Wireless Gen 3 and Mini Wireless (both 3.24.1) through their receiver or cable, with
    rapid tap, their configs and battery. Bluetooth isn't supported, and the cable and the receiver keep their own settings.
    Click a key in the drawing of the keyboard (Ctrl + click for more) to give it its own depth and rapid trigger. The first
    three also get rapid tap between any two keys, what each key does, a second action when it's pressed deep, and switching
    between the five configs kept in the keyboard. The screen, on those that have one, can show temperatures, the time,
    what's playing (title, artist and progress, from any player Windows knows about) or a picture or GIF of yours. Settings are
    live; a config in the keyboard is only overwritten when you pick "Save the settings in use to" and confirm. Tried on an
    original Apex Pro.
- **Razer Blade laptops** (48 models, 2016–2026): performance mode (Balanced, Custom with CPU and GPU boost, and Silent,
  Gaming, Performance and others where the model has them), a fixed fan speed in Balanced, and battery care (stop
  charging at 80%) where it's known. A fixed fan speed goes back to the laptop's control when RigControl stops. Quit
  Razer Synapse first.
- **Supported devices** (Devices, or Settings → About): a searchable list (fuzzy: "dthaddr v2" finds the DeathAdder V2) of every device and
  device family RigControl handles, built by `tools/gen-supported-devices.py` from each source's own data.
- **Sensor names:** rename any temperature sensor in Cooling → Sensors; the name is used everywhere (overview,
  curves, temperature lighting).
- **Import from FanControl:** curves, fan names and fan settings, including NZXT controllers driven through
  the FanControl.Liquidctl plugin (matched by the plugin's own device ids).
- **Identify** stops one fan for 8 seconds so you can see which it is; **Swap with…** exchanges two fans'
  settings; **Calibrate…** finds where a fan stops and where it starts again (about a minute) and sets its
  Minimum and Start limits from that. Pumps are never calibrated.
- **Modes:** cooling, lighting and device settings switched together, e.g. "Quiet" and "Gaming". Make them on the
  Overview; switch there, from the tray, with Ctrl+Alt+Shift+1…9, or when a game or program starts.
- **Undo** (Ctrl+Z) for any saved setting, and **settings backups:** the last 30 versions are kept (Settings → Backups and files).
- **Search** (Ctrl+F) finds pages, settings, devices, curves and fans.
- **Your Overview:** choose what it shows beside the PC (the button at its lower right); wide windows show every fan, sensor and light.
- **Profiles that follow games and apps** (Settings): pick a cooling and a lighting profile for games, and they're in
  use while any game runs; the ones from before come back when it closes. Games are found by themselves: the ones
  Windows has recognised, and anything run from a Steam, Epic, GOG, Ubisoft or Xbox library. A program you list
  yourself gets its own profiles, or is left out.
- **Notifications:** a fan that stops, a mouse, keyboard or headset battery that runs low, a CPU or graphics card
  that stays hot. The battery and temperature limits are in Settings (0 turns one off).
- **Dark while locked** (Settings, off by default): every light RigControl drives goes off while Windows is locked.
- **Tray icon:** shows a live CPU or GPU temperature or the airflow, coloured by how hot it is; its tooltip has the
  rest and device batteries. Clicking it opens RigControl; right-click it to switch the cooling profile (or start one from a preset) or the lighting. Windows 11 hides new tray icons at first: drag it onto the
  taskbar to keep it in view.
- Start with Windows (scheduled task, admin without a UAC prompt).

## Requirements

- Windows 10 1904x or Windows 11, x64.
- [PawnIO](https://pawnio.eu) for motherboard fans and CPU temperatures (`winget install namazso.PawnIO`).
- RigControl runs as administrator (hardware access).

## Install

1. Install [PawnIO](https://pawnio.eu) (`winget install namazso.PawnIO`).
2. Download `rig-control-<version>-setup.exe` from [Releases](https://github.com/KrapFey/rig-control/releases) and run it.
   It installs into `Program Files\RigControl` (one admin prompt) and adds a Start menu shortcut. RigControl runs as
   administrator, so its files live where only administrators can change them. Updating from 0.7.0 or older moves
   RigControl there from `%LOCALAPPDATA%\Programs` by itself, keeping your settings and Start with Windows. Prefer no
   installer? The `rig-control-<version>-win-x64.zip` is the same app: extract it somewhere permanent, ideally a
   folder only administrators can write to.
3. Optional:
   - **Import FanControl setup** on the Overview, or in Settings → Fans and sensors, brings over your curves and fan names.
   - **Settings → Start with Windows** starts RigControl in the tray at logon.

RigControl checks GitHub for a newer release at start and once a day, and offers to update in one click (the
installer is checked against the SHA-256 GitHub publishes for it). Turn it off in **Settings → Updates**.
Uninstalling keeps your settings unless you choose to remove them.

If another fan app is running, exit it first. RigControl stays hands-off while FanControl runs.
## Build

Needs the .NET 10 SDK, and Python 3.13 x64 to build the bundled liquidctl runtime. Without `build\liquidctl`,
`build\openrgb` or `build\headsetcontrol` the app still builds; those features are then unavailable.

```powershell
tools\fetch-liquidctl.ps1                                    # build\liquidctl: Python + liquidctl, SHA-256 pinned (optional)
tools\fetch-openrgb.ps1                                      # build\openrgb: OpenRGB 1.1 engine, SHA-256 pinned (optional)
tools\fetch-headsetcontrol.ps1                               # build\headsetcontrol: HeadsetControl 4.4.0, SHA-256 pinned (optional)
dotnet run --project tests\RigControl.Checks                 # self-checks
dotnet build src\RigControl                                  # app (asks for admin when started)
tools\build-release.ps1                                      # build\release: app folder, zip and installer (needs Inno Setup 6)
```

Read-only hardware diagnostics (admin for `--probe` / `--lhm`):

```powershell
tests\RigControl.Checks\bin\Debug\net10.0-windows10.0.26100.0\RigControl.Checks.exe --probe   # all sensors and fan channels
tests\RigControl.Checks\bin\Debug\net10.0-windows10.0.26100.0\RigControl.Checks.exe --watch   # NZXT duty/RPM for 8 s
tests\RigControl.Checks\bin\Debug\net10.0-windows10.0.26100.0\RigControl.Checks.exe --lqprobe # would the liquidctl helper start here?
tests\RigControl.Checks\bin\Debug\net10.0-windows10.0.26100.0\RigControl.Checks.exe --logitech # Logitech mice found and their state
tests\RigControl.Checks\bin\Debug\net10.0-windows10.0.26100.0\RigControl.Checks.exe --via      # VIA keyboards found and their lighting
tests\RigControl.Checks\bin\Debug\net10.0-windows10.0.26100.0\RigControl.Checks.exe --timing   # how long reading each sensor chip takes
tests\RigControl.Checks\bin\Debug\net10.0-windows10.0.26100.0\RigControl.Checks.exe --seiren   # Seiren V3 Chroma: lights its LEDs one at a time (writes lighting; exit RigControl first)
tests\RigControl.Checks\bin\Debug\net10.0-windows10.0.26100.0\RigControl.Checks.exe --razer-try   # Razer mice and Seiren: changes each setting, reads it back and puts it back (exit RigControl first)
```

`-p:UiTest=true` builds a copy that runs without admin and never touches fans, for UI automation
(`tools\ui.ps1`, `tools\shot.ps1`, `tools\tray.ps1`). Start it with `RIGCONTROL_DEMO=1` for demo mode: made-up
fans, sensors, devices and RGB devices in their own settings folder, which is how the screenshots are made.

Settings live in `%APPDATA%\RigControl\config.json`; every load and save is logged to `rigcontrol.log` beside it.

## Credits and licence

GPL-3.0-or-later, see [LICENSE](LICENSE).

- [OpenRGB](https://codeberg.org/OpenRGB/OpenRGB) 1.1 (GPL-2.0): bundled unmodified as a separate program; its
  licence and source link ship beside it (`openrgb\SOURCE.txt`).
- [HeadsetControl](https://github.com/Sapd/HeadsetControl) 4.4.0 (GPL-3.0): bundled unmodified as a separate
  program, with its licence and source link (`headsetcontrol\SOURCE.txt`).
- Logitech HID++ 2.0 protocol details: from [Solaar](https://github.com/pwr-Solaar/Solaar) (GPL-2.0-or-later) and
  [libratbag](https://github.com/libratbag/libratbag) (MIT).
- SteelSeries Apex Pro keyboard protocols: TKL (2023) frames as documented by
  [OpenMouse keyboard-protocol](https://github.com/OpenMouse-Project/keyboard-protocol) (reimplemented, no code
  copied) and confirmed by [steelseriesgg-rs](https://github.com/Ven0m0/steelseriesgg-rs), which also has the screens'
  layout; original, TKL (2019) and Gen 3 commands and actuation tables from
  [steelmc](https://github.com/milescoviello/steelmc) (MIT), as are the Alias Pro microphone's; TKL Gen 3 from [omni](https://github.com/FujiwaraChoki/omni) (MIT) and Mini
  from [websteel](https://github.com/riotw/websteel-pages) (0BSD); wireless ones as documented by
  [OpenGG](https://github.com/GUHPY/SteelSeries-OpenGG) (reimplemented, no code copied) and steelseriesgg-rs, with SteelSeries GG's own depth tables.
- SteelSeries headsets HeadsetControl doesn't have: commands from [Arctis Sound Manager](https://github.com/loteran/Arctis-Sound-Manager) (GPL-3.0), partly derived from
  [Linux Arctis Manager](https://github.com/elegos/Linux-Arctis-Manager) (GPL-3.0). Alias microphone: commands documented by
  [AliasMic](https://github.com/Sebastianbrg/AliasMic). Aerox 9 side keys: from [MouseForge](https://github.com/WilliamWinterDev/mouseforge) (MIT).
- VIA protocol: [QMK firmware](https://github.com/qmk/qmk_firmware) `quantum/via.h` (GPL-2.0-or-later).
- [rivalcfg](https://github.com/flozz/rivalcfg) (WTFPL): bundled in the Python runtime for SteelSeries mice.
- ASUS and Logitech HID++ 1.0 mouse protocols and model data: from [libratbag](https://github.com/libratbag/libratbag) (MIT).
- Razer mouse protocol and device table: from [openrazer](https://github.com/openrazer/openrazer) (GPL-2.0-or-later).
- Razer Blade laptop commands and model list: from
  [razer-laptop-control](https://github.com/Razer-Linux/razer-laptop-control-no-dkms) (GPL-2.0), checked against
  [razer-ctl](https://github.com/stvnksslr/razer-laptop-tools) (MIT).
- Many Razer models and settings (headsets, Seiren, gamepads, speakers, earbuds, chairs,
  Kiyo webcams, Raptor monitors, Stream Controllers, lift-off, buttons, actuation, Blade modes): from
  [UnSynapsed](https://github.com/remesis/UnSynapsed) (MIT, © 2026 UnSynapsed contributors). Most of them haven't been
  tried on the devices themselves, there or here.
- Razer Seiren V3 Chroma lighting protocol: from [openrazer PR #2896](https://github.com/openrazer/openrazer/pull/2896).
- [liquidctl](https://github.com/liquidctl/liquidctl) (GPL-3.0-or-later): bundled, and the source of the
  NZXT HUE 2 fan protocol; bundled with [Python](https://www.python.org) (PSF licence) and its dependencies
  (hidapi, pyusb, libusb, Pillow and others, under their own licences).
- [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (MPL-2.0),
  [HidSharp](https://www.zer7.com/software/hidsharp) (Apache-2.0),
  [NAudio](https://github.com/naudio/NAudio) (MIT, audio capture),
  [Vortice.Windows](https://github.com/amerkoleci/Vortice.Windows) and
  [SharpGenTools](https://github.com/SharpGenTools/SharpGenTools) (MIT, Direct3D for the 3D view; licence in `LICENSE-Vortice.txt`),
  [H.NotifyIcon](https://github.com/HavenDV/H.NotifyIcon) (MIT).

Not affiliated with NZXT, Razer, Logitech, SteelSeries, ASUS, OpenRGB, FanControl or any hardware vendor.
