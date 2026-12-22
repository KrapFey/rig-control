"""Builds src/RigControl.Core/supported-devices.json: every device RigControl knows how to handle, for the app's
searchable Supported devices page.

Sources (read as text, nothing from them is run):
  - OpenRGB 1.1 source at the exact commit RigControl bundles: its device detector names (lighting)
  - liquidctl drivers from the bundled runtime (build\\liquidctl): fan/pump devices the bridge uses
  - HeadsetControl 4.4.0 source: headset names
  - razer-mice.json (generated from openrazer by gen-razer-devices.py)
  - rivalcfg device profiles from the bundled runtime: SteelSeries mice
  - libratbag-mice.json (generated from libratbag by gen-libratbag-devices.py): ASUS and older Logitech mice
  - RigControl's own drivers (NZXT HUE 2, SteelSeries keyboards, headsets and microphones, Seiren) and families matched by protocol, listed by hand

Run: python -I tools/gen-supported-devices.py   (needs build\\liquidctl from tools\\fetch-liquidctl.ps1)
"""
import ast
import io
import json
import pathlib
import re
import tarfile
import urllib.request

ROOT = pathlib.Path(__file__).resolve().parent.parent
OUT = ROOT / "src" / "RigControl.Core" / "supported-devices.json"
OPENRGB = "https://codeberg.org/OpenRGB/OpenRGB/archive/8e16de27858cf2be6af54a33ce003df74cb9fd3e.tar.gz"
HEADSETCONTROL = "https://codeload.github.com/Sapd/HeadsetControl/tar.gz/refs/tags/4.4.0"

# Must match FAN_MODULES in src/RigControl.Core/liquidctl/bridge.py.
FAN_MODULES = {
    "smart_device", "kraken2", "kraken3", "commander_pro", "commander_core", "hydro_platinum",
    "asetek", "asetek_pro", "coolit", "aquacomputer", "asus_ryujin", "asus_ryuo", "lianli_uni",
    "msi", "control_hub", "corsair_hid_psu", "nzxt_epsu",
}


def fetch_tar(url):
    with urllib.request.urlopen(url, timeout=120) as r:
        return tarfile.open(fileobj=io.BytesIO(r.read()), mode="r:gz")


def text_files(tar, part, suffixes):
    for m in tar.getmembers():
        if m.isfile() and part in m.name and m.name.endswith(suffixes):
            yield tar.extractfile(m).read().decode("utf-8", "replace")


entries = {}


def add(name, kind, features, source):
    """One row per device name: a mouse that OpenRGB also lights gets "Mouse · Lighting", features and sources merged."""
    name = re.sub(r"\s+", " ", name).strip()
    if not name or "test device" in name.lower() or "(broken)" in name.lower():
        return
    e = entries.setdefault(name.lower(), {"name": name, "kind": kind, "features": features, "source": source})
    for field, value, sep in (("kind", kind, " · "), ("features", features, ", "), ("source", source, " · ")):
        items = e[field].split(sep)
        items += [v for v in value.split(sep) if v not in items]
        e[field] = sep.join(items)


# --- fans and pumps: liquidctl drivers in the bundled runtime
drivers = next((ROOT / "build" / "liquidctl").rglob("liquidctl/driver"), None)
if drivers is None:
    raise SystemExit("build\\liquidctl not found: run tools\\fetch-liquidctl.ps1 first")
for py in sorted(drivers.glob("*.py")):
    if py.stem not in FAN_MODULES:
        continue
    for node in ast.walk(ast.parse(py.read_text(encoding="utf-8"))):
        if isinstance(node, ast.Assign) and any(isinstance(t, ast.Name) and t.id == "_MATCHES" for t in node.targets):
            for item in getattr(node.value, "elts", []):
                for el in getattr(item, "elts", []):
                    if isinstance(el, ast.Constant) and isinstance(el.value, str):
                        add(el.value, "Fans & cooling", "fan and pump speed", "liquidctl")
                        break

# --- headsets: HeadsetControl
name_after = re.compile(r'getDeviceName[^{]*\{[^"]*"([^"]+)"', re.S)
for src in text_files(fetch_tar(HEADSETCONTROL), "/lib/devices/", (".hpp", ".h")):
    for name in name_after.findall(src):
        add(name, "Headset", "battery, sidetone and more (per headset)", "HeadsetControl 4.4.0")

# --- mice: Razer table
razer = json.loads((ROOT / "src" / "RigControl.Core" / "Razer" / "razer-mice.json").read_text(encoding="utf-8"))
for d in razer["devices"].values():
    feats = ["DPI"] if "dpi_write" in d else []
    feats += ["DPI stages"] if "stages_write" in d else []
    feats += ["polling rate"] if "poll_write" in d else []
    feats += ["scroll wheel"] if "scroll_mode" in d else []
    feats += ["lift-off distance"] if "sensor" in d else []
    feats += ["buttons"] if "buttons" in d else []
    feats += ["battery"] if "battery" in d else []
    add(d["name"], "Mouse", ", ".join(feats) or "detected", "Razer protocol (openrazer and UnSynapsed data)")

# --- keyboards: Razer table (generated from openrazer by gen-razer-keyboards.py)
kbds = json.loads((ROOT / "src" / "RigControl.Core" / "Razer" / "razer-keyboards.json").read_text(encoding="utf-8"))
for d in kbds["devices"].values():
    feats = ["game mode"] if "game_write" in d else []
    feats += ["polling rate"] if "poll_write" in d else []
    feats += ["switch optimisation"] if "keyswitch_write" in d else []
    feats += ["actuation"] if "analog" in d else []
    feats += ["rapid trigger"] if d.get("analog", {}).get("generation") == 3 else []
    feats += ["sleep"] if "idle" in d else []
    feats += ["battery"] if "battery" in d else []
    add(d["name"], "Keyboard", ", ".join(feats), "Razer protocol (openrazer and UnSynapsed data)")

# --- laptops: Razer Blade table (generated from razer-laptop-control by gen-razer-laptops.py)
laptops = json.loads((ROOT / "src" / "RigControl.Core" / "Razer" / "razer-laptops.json").read_text(encoding="utf-8"))
for d in laptops["devices"].values():
    feats = ["performance mode", "CPU and GPU boost", f"fixed fan speed ({d['fanMin']}–{d['fanMax']} RPM)"]
    feats += ["battery care"] if d["batteryCare"] else []
    add(d["name"], "Laptop", ", ".join(feats), "Razer protocol (razer-laptop-control and UnSynapsed data)")

# --- headsets: Razer table (generated from UnSynapsed by gen-razer-unsynapsed.py)
headsets = json.loads((ROOT / "src" / "RigControl.Core" / "Razer" / "razer-headsets.json").read_text(encoding="utf-8"))
for pid, d in headsets["devices"].items():
    feats = ["battery"] if d["link"] != "mxic" else []
    feats += ["sidetone"] if pid != "05A4" else []
    feats += ["auto-off"] + (["EQ preset"] if d["link"] == "t3" else [])
    add(d["name"], "Headset", ", ".join(feats), "Razer protocol (UnSynapsed data)")
add("Razer Seiren V3 Chroma", "Microphone", "levels, monitoring, sample rate, live meter, gain control, front dial, indicator lights", "Razer protocol (UnSynapsed data)")
add("Razer Seiren V3 Mini", "Microphone", "mute, levels, sample rate, live meter", "Razer protocol (UnSynapsed data)")

# --- Razer gamepads, speakers, chairs, earbuds, older headsets, serial devices: names from the C# tables
def names(file, table):
    text = (ROOT / "src" / "RigControl.Core" / "Razer" / file).read_text(encoding="utf-8")
    body = text[text.index(f" {table} = new()"):]
    return re.findall(r'\] = (?:new)?\(?((?:"[^"]*"(?:, )?)+)', body[:body.index("};")])
UNSYNAPSED = "Razer protocol (UnSynapsed data)"
for table, file, kind, features in (("Models", "RazerGamepad.cs", "Gamepad", "sticks, triggers, vibration, polling rate and more (per gamepad)"),
                                    ("Numbered", "RazerGear.cs", "", "sound, haptics and sleep (per device)"), ("Earbuds", "RazerGear.cs", "Earbuds", "gestures, auto-pause, prompts, sleep"),
                                    ("Avnera", "RazerGear.cs", "Headset", "auto-off, lights or haptics (per headset)"), ("Kraken", "RazerGear.cs", "Headset", "light brightness, haptics (per headset)"),
                                    ("Names", "RazerSerial.cs", "", "")):
    found = names(file, table)
    assert found, table
    for entry in found:
        name, *more = re.findall(r'"([^"]*)"', entry)
        serial = "Stream controller" if "Stream" in name else "Headset"
        add(re.sub(r" \(Receiver\)", "", name), kind or (more[0] if more else serial), features or ("screen brightness" if serial != "Headset" else "sidetone, haptics, light, auto-off, battery"), UNSYNAPSED)
for name in ("Kiyo Pro", "Kiyo Pro Ultra", "Kiyo V2 Pro", "Kiyo V2", "Kiyo V2 X"):
    add(f"Razer {name}", "Webcam", "picture, exposure, focus, HDR and noise reduction (per camera)", "Windows camera controls, " + UNSYNAPSED)
add("Webcams (any with Windows' standard camera controls)", "Webcam", "picture, exposure, white balance, focus, zoom (what the camera has)", "Windows camera controls")
add("Monitors with DDC/CI", "Monitor", "brightness, contrast", "DDC/CI")
add("Razer Raptor 27", "Monitor", "brightness, contrast, game mode, overdrive, gamma, colour", "DDC/CI (UnSynapsed data)")
add("Philips Hue colour lamps (with a bridge)", "Lighting", "RGB lighting", "OpenRGB 1.1")

# --- SteelSeries mice: rivalcfg profiles in the bundled runtime
model = re.compile(r'"name":\s*"([^"]+)",\s*"vendor_id"')
for py in sorted(next((ROOT / "build" / "liquidctl").rglob("rivalcfg/devices")).glob("*.py")):
    src = py.read_text(encoding="utf-8")
    feats = ["DPI presets"] if "sensitivity" in src else []
    feats += ["polling rate"] if "polling_rate" in src else []
    feats += ["sleep timer"] if "sleep_timer" in src else []
    feats += ["buttons"] if "buttons_mapping" in src or py.stem.startswith("aerox9") else []
    feats += ["battery"] if "battery_level" in src else []
    for name in model.findall(src):
        add(re.sub(r"\s*\((wired|(2\.4\s*GHz\s*)?(wireless)?)\s*mode\)", "", name), "Mouse", ", ".join(feats), "rivalcfg")

# --- mice ported from libratbag (libratbag-mice.json, tools/gen-libratbag-devices.py)
for m in json.loads((ROOT / "src" / "RigControl.Core" / "libratbag-mice.json").read_text(encoding="utf-8"))["mice"]:
    if m["driver"] == "asus":
        add(m["name"], "Mouse", f"DPI presets ({m['presets']}), polling rate", "ASUS protocol (libratbag data)")
    elif m["driver"] == "hidpp10":
        name = m["name"] if m["name"].lower().startswith("logitech") else "Logitech " + m["name"]
        add(name, "Mouse", "current DPI", "Logitech HID++ 1.0 (libratbag data)")

# --- RigControl's own drivers and protocol families
for name in ["NZXT Smart Device V2", "NZXT RGB & Fan Controller", "NZXT RGB & Fan Controller (3+6 channels)"]:
    add(name, "Fans & cooling", "fan speed (built-in driver)", "RigControl")
add("Motherboard fan headers (Nuvoton, ITE, Fintek and other Super I/O chips)", "Fans & cooling", "fan speed, temperatures", "LibreHardwareMonitor")
add("NVIDIA and AMD graphics cards", "Fans & cooling", "fan speed, temperatures", "LibreHardwareMonitor")
add("CPUs (Intel and AMD)", "Fans & cooling", "temperatures", "LibreHardwareMonitor")
add("Razer PWM PC Fan Controller", "Fans & cooling", "fan speed (8 fans)", "LibreHardwareMonitor")
add("Razer Seiren V3 Chroma", "Lighting", "RGB lighting (built-in driver)", "RigControl")
add("Logitech mice and keyboards (HID++ 2.0: wired, Lightspeed, Unifying, Bolt)", "Mouse", "DPI, report rate, battery", "Logitech HID++ 2.0")
add("Logitech keyboards (HID++ 2.0: G and MX series, wired, Lightspeed, Unifying, Bolt)", "Keyboard", "Fn-key swap, Windows-key lock, backlight brightness, report rate, battery", "Logitech HID++ 2.0")
APEX = "actuation depth and rapid trigger per key, rapid tap, key remapping, onboard configs, screen"
for name in ("Apex Pro", "Apex Pro TKL (2019)", "Apex Pro Gen 3"):
    add(f"SteelSeries {name} (firmware 4.16.8)", "Keyboard", APEX, "SteelSeries protocol (steelmc data)")
add("SteelSeries Apex Pro TKL (2023, wired)", "Keyboard", "actuation depth and rapid trigger per key, screen", "SteelSeries protocol")
add("SteelSeries Apex Pro TKL Gen 3 (wired, firmware 1.19.7)", "Keyboard", "actuation depth and rapid trigger per key, screen", "SteelSeries protocol (omni data)")
add("SteelSeries Apex Pro Mini (wired, firmware 1.19.7)", "Keyboard", "actuation depth and rapid trigger per key, rapid tap, onboard configs", "SteelSeries protocol (websteel data)")
for name in ("Cyber", "Steel"):
    add(f"SteelSeries Apex Pro TKL {name} (wired)", "Keyboard", "actuation depth and rapid trigger per key, screen", "SteelSeries protocol (GG data)")
add("SteelSeries Apex Pro Mini Gen 3 (wired)", "Keyboard", "actuation depth and rapid trigger per key, rapid tap, onboard configs", "SteelSeries protocol (GG data)")
air = "actuation depth and rapid trigger per key, rapid tap, onboard configs, battery"
add("SteelSeries Apex Pro TKL Wireless (2023, receiver or cable)", "Keyboard", air + ", screen", "SteelSeries protocol (OpenGG data)")
add("SteelSeries Apex Pro TKL Wireless Gen 3 (receiver or cable, firmware 3.24.1)", "Keyboard", air + ", screen", "SteelSeries protocol (OpenGG data)")
add("SteelSeries Apex Pro Mini Wireless (receiver or cable, firmware 3.24.1)", "Keyboard", air, "SteelSeries protocol (OpenGG data)")
gear = "SteelSeries protocol (Arctis Sound Manager data)"
for name in ("Nova Elite", "Nova Pro Wireless X"):
    add(f"SteelSeries Arctis {name}", "Headset", "battery, microphone, sidetone, noise cancelling, gain, Bluetooth, auto-off", gear)
for name in ("Nova 4", "Nova 4X", "Nova 5X"):
    add(f"SteelSeries Arctis {name}", "Headset", "battery, microphone, sidetone, mute light, volume limiter, auto-off", gear)
for name in ("Nova Pro", "Nova Pro for Xbox"):
    add(f"SteelSeries Arctis {name}", "Headset", "microphone, sidetone, gain, line out, screen saver", gear)
add("SteelSeries Arctis GameBuds X", "Earbuds", "battery, microphone, sidetone, noise cancelling, volume limiter, auto-off", gear)
add("SteelSeries Alias", "Microphone", "levels, monitoring, sample rate, live meter, lights", "SteelSeries protocol (AliasMic data)")
add("SteelSeries Alias Pro", "Microphone", "levels, monitoring, sample rate, live meter, lights", "SteelSeries protocol (steelmc data)")
add("QMK keyboards with VIA (protocol 12+): Keychron and many others", "Keyboard", "lighting brightness, effect, speed, colour", "VIA")

# --- lighting: OpenRGB detectors
detector = re.compile(r'REGISTER_[A-Z0-9_]*DETECTOR[A-Z0-9_]*\s*\(\s*"([^"]+)"')
for src in text_files(fetch_tar(OPENRGB), "/Controllers/", (".cpp", ".h")):
    for name in detector.findall(src):
        add(name, "Lighting", "RGB lighting", "OpenRGB 1.1")

out = sorted(entries.values(), key=lambda e: (e["kind"], e["name"].lower()))
OUT.write_text(json.dumps({"generated_by": "tools/gen-supported-devices.py", "devices": out}, indent=0, ensure_ascii=False) + "\n", encoding="utf-8")
by_kind = {}
for e in out:
    for k in e["kind"].split(" · "):
        by_kind[k] = by_kind.get(k, 0) + 1
print(f"{len(out)} entries -> {OUT}: " + ", ".join(f"{k} {v}" for k, v in sorted(by_kind.items())))
