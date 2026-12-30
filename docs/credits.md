# Credits and licence

GPL-3.0-or-later, see [LICENSE](../LICENSE).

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
