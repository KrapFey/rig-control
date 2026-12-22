"""RigControl's helper for SteelSeries mice, through rivalcfg (github.com/flozz/rivalcfg). One call per run,
JSON on stdout:

  list                       -> [{"vid", "pid", "name", "stages", "presets", "dpi", "poll", "sleep", "battery",
                                 "buttons": [[name, what it does by itself]], "actions": [..]}]
  battery <vid> <pid>        -> {"level", "charging"}
  apply <vid> <pid> <json>   -> {"ok", "errors"}    json: {"stages": [..], "active": n, "poll": hz, "sleep": minutes,
                                                      "buttons": {name: action}} (buttons left out go back to their own)

Settings are sent live only: rivalcfg's own settings file is never written (a stub replaces it) and the mouse's
flash save command is never sent. RigControl applies its settings again whenever the mouse appears.
"""
import json
import sys

from rivalcfg import devices, usbhid
from rivalcfg.handlers.buttons import layout_qwerty
from rivalcfg.handlers.buttons.buttons import build_layout
from rivalcfg.mouse import Mouse

# The Aerox 9's twelve side keys, which rivalcfg doesn't have: from MouseForge (MIT). Its table is 20 slots of
# {kind, code, 0, 0, 0} in three pages; the side keys are slots 7-18, in this order, and only take keyboard keys.
# The others are written back as SteelSeries' own software does.
AEROX9 = {0x1858, 0x185A, 0x1874, 0x1876}
AEROX9_ORDER = [3, 6, 9, 12, 2, 5, 8, 11, 1, 4, 7, 10]
AEROX9_OWN = ["1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "-", "="]


def aerox9_pages(want):
    keys = build_layout(layout_qwerty)
    slots = [0x01, 0x02, 0x03, 0x33, 0x34, 0x06]
    slots = [[kind, 0, 0, 0, 0] for kind in slots]
    for n in AEROX9_ORDER:
        action = want.get(f"side{n}", "default").lower()
        slots.append([0x51, keys[AEROX9_OWN[n - 1] if action == "default" else action], 0, 0, 0])
    slots += [[0x31, 0, 0, 0, 0], [0x32, 0, 0, 0, 0]]
    return [[page] + sum(slots[a:b], []) for page, (a, b) in enumerate([(0, 6), (6, 12), (12, 20)])]


class NoSettings:
    """Stands in for rivalcfg's settings file: RigControl keeps the settings itself."""

    def set(self, name, value):
        pass

    def get(self, name):
        return None

    def save(self):
        pass


def caps(profile):
    s = profile["settings"]
    out = {"vid": profile["vendor_id"], "pid": profile["product_id"], "name": profile["name"],
           "stages": 0, "presets": "none", "dpi": None, "poll": [], "sleep": None,
           "battery": "battery_level" in profile, "buttons": [], "actions": []}
    if profile["product_id"] in AEROX9:
        out.update(buttons=[[f"side{n + 1}", AEROX9_OWN[n]] for n in range(12)], actions=["keys"])
    elif "buttons_mapping" in s:
        b = s["buttons_mapping"]
        out["buttons"] = [[name.lower(), info["default"].lower()] for name, info in b["buttons"].items() if name.lower() != "button1"]
        kinds = {"disabled": "button_disable", "dpi": "button_dpi_switch", "scroll": "button_scroll_up", "keys": "button_keyboard", "media": "button_multimedia"}
        out["actions"] = ["mouse"] + [k for k, v in kinds.items() if b[v] is not None or (k == "scroll" and "scrollup" in (n.lower() for n in b["buttons"]))]
    if "sensitivity" in s and s["sensitivity"]["value_type"].startswith("multidpi"):
        out.update(stages=s["sensitivity"]["max_preset_count"], presets="list", dpi=s["sensitivity"]["input_range"])
    elif "sensitivity1" in s and "sensitivity2" in s:
        # Rival 95 and 100, Kinzu v2 and Kana v2 only have a few set DPIs.
        few = s["sensitivity1"].get("choices")
        out.update(stages=2, presets="pair", dpi=[min(few), max(few), 50] if few else s["sensitivity1"]["input_range"])
    if "polling_rate" in s and s["polling_rate"]["value_type"] == "choice":
        out["poll"] = sorted(k for k in s["polling_rate"]["choices"] if isinstance(k, int))
    if "sleep_timer" in s and s["sleep_timer"]["value_type"] == "range":
        out["sleep"] = s["sleep_timer"]["input_range"][:2]
    return out


def open_mouse(vid, pid):
    profile = devices.get_profile(vendor_id=vid, product_id=pid)
    return Mouse(usbhid.open_device(vid, pid, profile["endpoint"]), profile, NoSettings())


def main(args):
    if args[0] == "list":
        ids = sorted({(d["vendor_id"], d["product_id"]) for d in devices.list_plugged_devices()})
        return [caps(devices.get_profile(vendor_id=v, product_id=p)) for v, p in ids]
    vid, pid = int(args[1]), int(args[2])
    mouse = open_mouse(vid, pid)
    try:
        if args[0] == "battery":
            b = mouse.battery
            return {"level": b.get("level"), "charging": b.get("is_charging")}
        if args[0] == "apply":
            want, errors = json.loads(args[3]), {}
            c = caps(mouse.mouse_profile)

            def attempt(name, fn):
                try:
                    fn()
                except Exception as e:  # one setting failing mustn't stop the others
                    errors[name] = str(e)

            # Before the DPI: an Aerox 9 forgets the DPI when its polling rate changes.
            if want.get("poll") in c["poll"]:
                attempt("poll", lambda: mouse.set_polling_rate(int(want["poll"])))
            stages = [int(v) for v in want.get("stages") or []][: c["stages"]]
            if stages and c["presets"] == "list":
                active = min(max(int(want.get("active") or 1), 1), len(stages))
                attempt("stages", lambda: mouse.set_sensitivity(",".join(map(str, stages)), active - 1))
            elif stages and c["presets"] == "pair":
                if few := mouse.mouse_profile["settings"]["sensitivity1"].get("choices"):
                    stages = [min(few, key=lambda dpi: abs(dpi - v)) for v in stages]
                attempt("stages", lambda: mouse.set_sensitivity1(stages[0]))
                if len(stages) > 1:
                    attempt("stages", lambda: mouse.set_sensitivity2(stages[1]))
            if want.get("sleep") is not None and c["sleep"]:
                attempt("sleep", lambda: mouse.set_sleep_timer(int(want["sleep"])))
            buttons = {k: v for k, v in (want.get("buttons") or {}).items() if k in dict(c["buttons"])}
            if buttons and pid in AEROX9:
                def pages():
                    flag = mouse.mouse_profile["settings"]["sensitivity"]["command"][0] & 0x40  # through the receiver
                    for page in aerox9_pages(buttons):
                        mouse._hid_write(usbhid.HID_REPORT_TYPE_OUTPUT, data=[0x2A | flag] + page)
                        if not mouse._hid_device.read(64, timeout_ms=200):  # through the receiver it only takes the next one once this is read
                            raise OSError("no answer")
                attempt("buttons", pages)
            elif buttons:
                attempt("buttons", lambda: mouse.set_buttons_mapping({"buttons": buttons}))
            return {"ok": not errors, "errors": errors}
    finally:
        mouse.close()
    raise SystemExit("unknown command")


if __name__ == "__main__":
    try:
        print(json.dumps(main(sys.argv[1:])))
    except Exception as e:
        print(json.dumps({"error": str(e)}))
        sys.exit(1)
