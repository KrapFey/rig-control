# Troubleshooting

| What you see | What to do |
|---|---|
| No motherboard fans or CPU temperature | Install [PawnIO](https://pawnio.eu) and restart RigControl |
| Fans don't follow the curves | Exit FanControl and the board maker's fan app |
| A Razer or SteelSeries device keeps changing back | Quit Razer Synapse or SteelSeries GG |
| No RGB devices | Close OpenRGB if it runs, then Lighting → Rescan |
| An ARGB strip is only partly lit | Lighting → the header → enter how many LEDs are connected |
| A fan is in the wrong place in 3D | Overview → Your PC → Set up your PC |
| Two identical fans are mixed up | Cooling → the fan → Identify, then Swap with… |
| The 3D view stands still | Low mode is on (Settings → General), or Windows' animation effects are off |
| The tray icon is missing | Windows 11 hides it behind the arrow: drag it onto the taskbar |
| A setting went wrong | Ctrl+Z, or Settings → Backups and files |

Automatic low mode notices games that Windows has recognised, games from Steam, Epic, GOG, Ubisoft and Xbox folders, and games that
have the whole screen to themselves. For any other, switch low mode On by hand.

## Report a problem

**Settings → Backups and files → Open** shows the settings folder. `rigcontrol.log` in it says what was found and what failed.
Look through it before you share it: it names your devices and programs. Then open an
[issue](https://github.com/KrapFey/rig-control/issues).
