# Devices

![Devices: a keyboard in 3D with the depth of each key on it, and the actuation settings below](screenshots/device-keyboard.png)

Pick a device on the left. Its drawing carries the main settings on lines; click one to change it. **All settings** opens the full list.
The drawing shows the kind of device, not your exact model.

- **Mice:** DPI, DPI stages, polling rate, scroll wheel, lift-off distance, sleep and what the buttons do.
- **Keyboards:** key depth and rapid trigger, lighting, the small screen, polling rate. Click a key to give it its own settings, drag
  over several, or add keys with Ctrl + click.
- **Headsets and microphones:** sidetone, levels, equaliser, noise cancelling, auto-off, a live input meter.
- **Laptops, monitors, webcams, gamepads:** performance mode and charging limit, brightness, picture, sticks and triggers.

Each setting appears only when the device has it. [Supported hardware](supported-hardware.md) says what works where.

## Where settings are kept

RigControl sends them again when a device comes back. Some also live in the device:

- **Razer mice:** button assignments are kept in the mouse.
- **SteelSeries mice:** settings are sent live and never written to the mouse's memory.
- **Apex Pro keyboards:** settings are live. A config in the keyboard is only overwritten when you choose
  **Save the settings in use to** and confirm.
- **Logitech mice:** they stay in their onboard mode, so their own DPI button keeps working.

Quit the maker's own app (Razer Synapse, SteelSeries GG) if the two disagree.

## Is my device supported?

![Supported devices: a search for "kraken x" with 17 matches](screenshots/supported.png)

**Devices → Supported devices** searches every device and family RigControl handles.
