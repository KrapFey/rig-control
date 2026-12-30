# Building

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

## Hardware diagnostics

They only read, unless a line says otherwise. `--probe` and `--lhm` need administrator rights.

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

## Test build and demo mode

`-p:UiTest=true` builds a copy that runs without admin and never touches fans, for UI automation
(`tools\ui.ps1`, `tools\shot.ps1`, `tools\tray.ps1`). Start it with `RIGCONTROL_DEMO=1` for demo mode: made-up
fans, sensors, devices and RGB devices in their own settings folder, which is how the screenshots are made.

`tools\make-icon.py` draws the icon, each size on its own (needs Pillow).

Settings live in `%APPDATA%\RigControl\config.json`; every load and save is logged to `rigcontrol.log` beside it.
