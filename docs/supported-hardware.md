# Supported hardware

**Devices → Supported devices** in the app searches the full list, 2,449 devices and families.

## Cooling

| Hardware | Through |
|---|---|
| Motherboard fans, CPU and graphics card sensors and fans | [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) |
| NZXT HUE 2 family: Smart Device V2, RGB & Fan Controller, 3+6 channel models | RigControl, or liquidctl if you choose it in Settings → Fans and sensors |
| Corsair Commander and Hydro, NZXT Kraken and Smart Device, Asetek-based coolers, ASUS Ryujin, Lian Li Uni hubs, MSI coolers and more | [liquidctl](https://github.com/liquidctl/liquidctl), started only when such a device is found |
| Razer PWM PC Fan Controller, 8 fans | LibreHardwareMonitor. Quit Razer Synapse first |

## Lighting

| Hardware | Through |
|---|---|
| Memory, graphics cards, motherboards, keyboards, mice, controllers and more | [OpenRGB](https://codeberg.org/OpenRGB/OpenRGB) 1.1, included |
| Philips Hue colour lamps | the bridge |
| Razer Seiren V3 Chroma | RigControl |

## Mice

| Models | Settings |
|---|---|
| Razer, 137 models | DPI, on-device stages, polling rate up to 8000 Hz, sleep, low-battery warning, lift-off, sensor rotation, buttons with a HyperShift layer. Scroll wheel of the Basilisk V3 and V4 |
| SteelSeries Rival, Sensei, Aerox, Prime, Kana, Kinzu, about 75 models | DPI presets, polling rate, sleep, battery. Buttons on most, with the Aerox 9's side keys |
| ASUS ROG and TUF, 21 models: Chakram, Gladius, Keris, Harpe, Spatha, Strix Impact, Pugio, M3, M4 and more | DPI presets, polling rate |
| Logitech with HID++ 2.0: wired, Lightspeed, Unifying, Bolt | DPI, report rate, battery |
| Logitech G5, G9, G9x, G500, G500s, G700, G700s | the DPI in use |

## Keyboards

| Models | Settings |
|---|---|
| SteelSeries Apex Pro: original, TKL (2019), Gen 3 (firmware 4.16.8) | key depth, rapid trigger, rapid tap between any two keys, what a key does, a second action when pressed deep, the five configs |
| Apex Pro TKL (2023), TKL Gen 3 and Mini (both 1.19.7), TKL Cyber, TKL Steel, Mini Gen 3 | key depth, rapid trigger |
| Apex Pro TKL Wireless (2023), TKL Wireless Gen 3 and Mini Wireless (both 3.24.1), by cable or receiver, not Bluetooth | key depth, rapid trigger, rapid tap, configs, battery. Cable and receiver keep their own settings |
| Razer, 97 models | game mode, polling rate up to 8000 Hz on newer models, battery and sleep. Switch optimisation on Huntsman V2 and BlackWidow V4 HyperSpeed. Depth on analog Huntsman, rapid trigger on the V3 |
| Logitech with HID++ 2.0 | F-keys or media keys, Windows-key lock, backlight, report rate, battery |
| VIA keyboards, protocol 12 or newer: Keychron and many others | lighting brightness, effect, speed, colour |

An Apex Pro with a screen can show temperatures, the time, what's playing, or a picture or GIF of yours.
Only the original Apex Pro was tried on the real device.

## Headsets, microphones, speakers

| Models | Settings | Not tried on the real device |
|---|---|---|
| About 50 headsets through [HeadsetControl](https://github.com/Sapd/HeadsetControl) | battery, sidetone, microphone volume, auto-off, equaliser, noise cancelling, lights, voice prompts | |
| SteelSeries Arctis Nova Elite, Nova 4 and 4X, newer Nova 5X and Pro Wireless X, wired Nova Pro, GameBuds X | the same, as far as they have it | all, simulated only |
| Razer BlackShark V2 HyperSpeed, V2 Pro (2023), V3, V3 Pro, V3 X, Kraken V4 family, Barracuda, Kraken Kitty V3 | sidetone, auto-off, battery on most, equaliser on the V3 X family | most |
| Razer Nari family, first BlackShark V2 Pro, wired Kraken models, Kraken V3 Pro | light, haptics, sidetone, auto-off | most |
| Razer Seiren V3 Chroma | levels, monitoring, meter, sample rate, gain, front dial, lights | |
| SteelSeries Alias, Alias Pro | levels, monitoring, meter, sample rate, lights | all, simulated only |
| Razer Leviathan V2, Nommo V2, Clio, Hammerhead V3 HyperSpeed, Soma, Freyja, Stream Controllers | subwoofer, equaliser, gestures, haptics, sleep, brightness | most |

## Others

| Models | Settings |
|---|---|
| Razer Wolverine V3 and V4, Raiju V3 Pro, Kitsune | stick deadzones, triggers, vibration, polling rate up to 8000 Hz, sleep, battery |
| Razer Blade laptops, 48 models, 2016 to 2026 | performance mode, a fixed fan speed in Balanced, charging limit of 80 % where known. The laptop gets its fan back when RigControl stops. Quit Razer Synapse first |
| Webcams of any brand | picture, exposure, white balance, focus, zoom. HDR, field of view and noise reduction on Razer's Kiyo |
| Monitors with DDC/CI | brightness, contrast. Picture modes of Razer's Raptor 27 |

Most of the Razer models in these last two tables come from [UnSynapsed](https://github.com/remesis/UnSynapsed)'s data.
