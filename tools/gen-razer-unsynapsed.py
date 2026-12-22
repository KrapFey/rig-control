"""Adds UnSynapsed's Razer devices and settings to razer-mice.json, razer-keyboards.json and razer-laptops.json.

Run it after gen-razer-devices.py, gen-razer-keyboards.py and gen-razer-laptops.py: those write the tables from
openrazer and razer-laptop-control, and this one
  - adds the mice, keyboards, keypads and laptops they don't have;
  - adds settings they don't know (profile slots, lift-off, rotation, button memory, sleep, actuation);
  - corrects what the two sources disagree on, always to the more careful value (a lower maximum DPI, the fan
    speeds both accept).
Running it twice changes nothing.

Usage:  python -I tools/gen-razer-unsynapsed.py [commit]
Source: https://github.com/remesis/UnSynapsed (MIT, (c) 2026 UnSynapsed contributors). Its device facts come from
Synapse's own device files; it says only two Naga mice and a dock were tried on hardware.
"""
import collections
import json
import re
import sys
import urllib.request
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

REF = 'c31c22a220025054d8b5e4fa0df95cdbffd44b48'
ref = sys.argv[1] if len(sys.argv) > 1 else REF
base = f'https://raw.githubusercontent.com/remesis/UnSynapsed/{ref}/'
RAZER = Path(__file__).resolve().parent.parent / 'src' / 'RigControl.Core' / 'Razer'


FILES = ('devices/catalog.tsv', 'devices/onboard.tsv', 'devices/cooling.tsv', 'devices/panels.json', 'devices/layouts.json',
         'src/catalog/calibration.rs', 'src/catalog/advanced.rs', 'src/catalog/scroll.rs', 'src/catalog/buttons/stored/keyboard.rs')


def download(path):
    with urllib.request.urlopen(base + path, timeout=60) as r:
        return r.read().decode('utf-8')


with ThreadPoolExecutor() as pool:
    source = dict(zip(FILES, pool.map(download, FILES)))
fetch = source.__getitem__


def table(path, columns):
    rows = [line.split('\t') for line in fetch(path).splitlines() if line.strip() and not line.startswith('#')]
    if any(len(r) != columns for r in rows):
        raise SystemExit(f'{path} changed shape - update the generator')
    return rows


def ids(text):
    """The numbers of a Rust pattern: `158 | 165 | 0xbe..=0xc1`."""
    out = set()
    for a, b in re.findall(r'(0x[0-9a-f]+|\d+)(?:\s*\.\.=\s*(0x[0-9a-f]+|\d+))?', text):
        out.update(range(int(a, 0), int(b or a, 0) + 1))
    return out


def must(pattern, text, what):
    m = re.search(pattern, text, re.S)
    if not m:
        raise SystemExit(f'{what} not found - UnSynapsed changed; update the generator')
    return m.group(1)


catalog = table('devices/catalog.tsv', 12)
onboard = {int(r[0], 16): r for r in table('devices/onboard.tsv', 7)}
panels = json.loads(fetch('devices/panels.json'))
layouts = json.loads(fetch('devices/layouts.json'))

# Lift-off sensor families, by model.
calibration = fetch('src/catalog/calibration.rs')
sensor = {}
for name, rust in (('pixart', 'Pixart'), ('orca', 'Orca'), ('height', 'PixartHeight'), ('lowhigh', 'LowHigh'), ('standard', 'Standard')):
    # the numbers between the previous arm and this one
    arms = [part.rsplit(',', 1)[-1].rsplit('{', 1)[-1].rsplit('\n            //', 1)[-1].split('\n', 1)[-1]
            for part in calibration.split(f'=> Some(Self::{rust})')[:-1]]
    if not arms:
        raise SystemExit(f'sensor family {rust} not found - update the generator')
    for arm in arms:
        for model in ids(arm):
            sensor[model] = name
rotation = ids(must(r'pub fn supported\(pid: u16\) -> bool \{\s*matches!\(\s*pid,(.*?)\)\s*\}', fetch('src/catalog/advanced.rs'), 'rotation list'))
levels = ids(must(r'matches!\(model, ([\d| ]+)\) \{\s*controls\.push\(Control::Scroll\(Field::Reel', fetch('src/catalog/scroll.rs'), 'wheel levels'))
switches = {m.group(1): int(m.group(2)) for m in re.finditer(r'"(KEY_\w+)" => (\d+)', fetch('src/catalog/buttons/stored/keyboard.rs'))}
for m in re.finditer(r'((?:"KEY_\w+"\s*\|\s*)+"KEY_\w+") => (\d+)', fetch('src/catalog/buttons/stored/keyboard.rs')):
    for key in re.findall(r'KEY_\w+', m.group(1)):
        switches[key] = int(m.group(2))
no_charging = {0x62, 0x83, 0x94, 0x9c, 0xb4, 0xb8, 0xb9, 0xd3, 0xd4, 0xe0}
ACTUATION_MAX = {580: 36, 614: 36, 642: 36, 742: 28}

tid = lambda s: '0x' + s.lower()
load = lambda name: json.loads((RAZER / name).read_text(encoding='utf-8'))
mice, keyboards, laptops = load('razer-mice.json'), load('razer-keyboards.json'), load('razer-laptops.json')
added = collections.Counter()


def title(name, variant):
    return f"Razer {name.replace('|', '').strip()}" + {'Receiver': ' (Receiver)', 'Wired': ' (Wired)'}.get(variant, '')


def sleep_choices(model):
    """The sleep minutes the model's Power page offers: a list, or (min, max)."""
    for panel in panels.get(str(model), {}).get('Power', []):
        if panel['title'] in ('Power Saving', 'Wireless Power Saving'):
            for f in panel['fields']:
                if f['label'] == 'Timeout' and f.get('unit') == 'min':
                    return [int(x) for x in f['options']] if f.get('options') else list(range(f['min'], f['max'] + 1))
    return None


for pid_s, model_s, variant, family, interface, dpi_max, primary, poll, battery, _, options, name in catalog:
    pid, model = int(pid_s, 16), int(model_s, 16)
    if interface == '-' or variant in ('BLE', 'Shared'):
        continue  # no USB route
    opts = dict((o.split('=') + [''])[:2] for o in options.split(','))
    slots = int(onboard[model][2]) if model in onboard and onboard[model][1] == 'rz25' else 0
    slot_tid = tid(onboard[model][3]) if slots else None

    if family == 'Mouse' and int(dpi_max):
        d = mice['devices'].get(pid_s)
        new = d is None
        if new:
            d = mice['devices'][pid_s] = {'name': title(name, variant), 'dpiMax': int(dpi_max), 'pollRates': None}
            added['mice'] += 1
            d['dpi_read'] = {'cmd': 'get_dpi_xy', 'tid': tid(primary)}
            d['dpi_write'] = {'cmd': 'set_dpi_xy', 'tid': tid(primary)}
            if '/' in poll:
                t, limit, store = poll.split('/')
                d['pollRates'] = [r for r in (125, 500, 1000, 2000, 4000, 8000) if r <= int(limit)]
                d['poll_read'] = {'cmd': 'get_polling_rate2', 'tid': tid(t)}
                d['poll_write'] = {'cmd': 'set_polling_rate2', 'tid': tid(t), 'receiverTid': tid(store)}
            elif poll.startswith('P'):
                d['poll_read'] = {'cmd': 'get_polling_profile', 'tid': tid(poll[1:])}
                d['poll_write'] = {'cmd': 'set_polling_profile', 'tid': tid(poll[1:])}
            elif poll != '-':
                d['poll_read'] = {'cmd': 'get_polling_rate', 'tid': tid(poll)}
                d['poll_write'] = {'cmd': 'set_polling_rate', 'tid': tid(poll)}
            if battery != '-':
                d['battery'] = {'cmd': 'get_battery_level', 'tid': tid(battery)}
                if pid not in no_charging:
                    d['charging'] = {'cmd': 'get_charging_status', 'tid': tid(battery)}
            for feat, opt, cmd in (('idle', 'sleep', 'idle_time'), ('idle', 'timers', 'idle_time'), ('lowbat', 'threshold', 'low_battery_threshold')):
                if opt in opts:
                    d[feat + '_read'] = {'cmd': 'get_' + cmd, 'tid': tid(opts[opt])}
                    d[feat + '_write'] = {'cmd': 'set_' + cmd, 'tid': tid(opts[opt])}
        elif d.get('dpiMax') and int(dpi_max) < d['dpiMax']:
            d['dpiMax'] = int(dpi_max)
            added['lower DPI maximum'] += 1
        if 'battery' in d and battery == '-':
            # Synapse shows no battery for it (the wired Basilisk V3 35K).
            for f in ('battery', 'charging', 'idle_read', 'idle_write', 'lowbat_read', 'lowbat_write'):
                d.pop(f, None)
            added['battery removed'] += 1
        if 'stages' in opts and 'stages_write' not in d:
            d['stages_read'] = {'cmd': 'get_dpi_stages', 'tid': tid(opts['stages']), 'varstore': True}
            d['stages_write'] = {'cmd': 'set_dpi_stages', 'tid': tid(opts['stages']), 'varstore': True}
            added['DPI stages'] += 1
        if 'scroll' in opts:
            if 'scroll_mode' not in d:
                added['scroll wheel'] += 1
            for feat in ('scroll_mode', 'scroll_accel', 'smart_reel'):
                d.setdefault(feat, {'cmd': feat, 'tid': '0x1f', 'varstore': True})
            if model == 226:
                d['scroll_mode']['cmd'] = 'scroll_mode2'  # three modes, class 0x02 command 0x30
            if model in levels:
                d['wheel_levels'] = {'cmd': 'levels', 'tid': '0x1f'}
        if slots > 1:
            d['active_profile'] = {'cmd': 'active_profile', 'tid': slot_tid}
        if slots:
            d['buttons'] = {'cmd': 'profiles' if slots > 1 else 'single', 'tid': slot_tid}
            added['button memory'] += 1
        if model in sensor:
            d['sensor'] = {'cmd': sensor[model], 'tid': tid(primary)}
            added['lift-off'] += 1
        if pid in rotation:
            d['rotation'] = {'cmd': 'rotation', 'tid': '0x1f'}
            added['rotation'] += 1
        for feat, opt in (('left_handed', 'hand'), ('battery_type', 'cell'), ('receiver_leds', 'receiver-leds')):
            if opt in opts:
                d[feat] = {'cmd': feat, 'tid': tid(opts[opt]) if opts[opt] else '0x1f'}

    elif family in ('Keyboard', 'Keypad') and 'blade' not in opts:
        d = keyboards['devices'].get(pid_s)
        new = d is None
        e = {} if new else d
        if new:
            if 'game-live' in opts:
                e['game_read'] = e['game_write'] = {'tid': '0x1f'}
            elif 'game' in opts:
                e['game_read'] = e['game_write'] = {'tid': '0xff', 'varstore': True}
            if battery != '-':
                e['battery'] = e['charging'] = {'tid': tid(battery)}
        rates = None if new else d['pollRates']
        if '/' in poll and 'poll_write' not in e:
            t, limit = poll.split('/')[:2]
            rates = [r for r in (125, 250, 500, 1000, 2000, 4000, 8000) if r <= int(limit)]
            e['poll_read'] = e['poll_write'] = {'tid': tid(t)}
            added['keyboard polling'] += 1
        if 'switches' in opts and 'keyswitch_write' not in e:
            t = '0x9f' if pid in (0x2c9, 0x2d2, 0x2d5) else '0x1f'
            e['keyswitch_read'] = e['keyswitch_write'] = {'tid': t}
            e['keyswitch_mechanical'] = {'tid': t}
            added['switch optimisation'] += 1
        if 'timers' in opts and (choices := sleep_choices(model)):
            e['idle'] = {'tid': tid(opts['timers'])}
            e['sleepMinutes'] = choices
        if 'fn-swap' in opts:
            e['fn_swap'] = {'tid': '0x9f' if variant == 'Receiver' else '0x1f'}
        features = onboard[model][5].split(',') if model in onboard else []
        if slots and ('analogKeyboardV3' in features or 'analogKeyboard' in features):
            v3 = 'analogKeyboardV3' in features
            keys = sorted({switches[b['input']] for b in layouts[str(model)]['buttons'] if b.get('enabled') and b['input'] in switches})
            if not keys or min(keys) < 1 or max(keys) > 254:
                raise SystemExit(f'{pid_s}: no usable switch list')
            if family == 'Keyboard':  # the Tartarus' arrow keys are a separate control
                e['actuation'] = {'tid': slot_tid}
                e['analog'] = {'generation': 3 if v3 else 1, 'maxTenths': ACTUATION_MAX.get(model, 40), 'keys': keys}
                added['analog keyboards'] += 1
        if new and e:
            keyboards['devices'][pid_s] = {'name': title(name, variant), 'pollRates': rates, **e}
            added['keyboards'] += 1
        elif not new:
            d['pollRates'] = rates

cooling = collections.defaultdict(list)
for pid_s, mode, code, source, lo, _, hi, flags in table('devices/cooling.tsv', 8):
    cooling[pid_s.upper()].append((mode, int(code), source, int(lo) * 100, int(hi) * 100, flags.split(',')))
names = {r[0]: r[11] for r in catalog}
LABELS = {'BatterySaver': 'Battery Saver', 'LowPower': 'Low Power'}
for pid_s, rows in cooling.items():
    balanced = next(r for r in rows if r[0] == 'Balanced')
    d = laptops['devices'].get(pid_s)
    if d is None:
        d = laptops['devices'][pid_s] = {'name': f'Razer {names[pid_s]}', 'fanMin': balanced[3], 'fanMax': balanced[4], 'cpuBoost': False, 'batteryCare': False}
        added['laptops'] += 1
    lo, hi = max(d['fanMin'], balanced[3]), min(d['fanMax'], balanced[4])
    if lo >= hi:
        raise SystemExit(f'{pid_s}: the two sources share no fan speed')
    if (lo, hi) != (d['fanMin'], d['fanMax']):
        added['tighter fan range'] += 1
    d['fanMin'], d['fanMax'] = lo, hi
    # Balanced and Custom first: saved settings keep the mode's place in the list. HyperBoost needs Razer's cooling pad.
    order = {'Balanced': 0, 'Custom': 1}
    d['modes'] = [{'name': LABELS.get(m, m), 'code': c, 'power': 'both' if s == 'Both' else s.lower()}
                  for m, c, s, _, _, f in sorted(rows, key=lambda r: order.get(r[0], 2)) if 'pad' not in f]

# Headsets, by the way they're asked (src/catalog/audio.rs, modern_audio/mod.rs and sound.rs): "t3" numbered feature
# reports, "audio" output reports with an inner command, "v4" output reports laid out like t3, "mxic" the PA/PI frames.
NEVER_AND_ANY = [0, *range(15, 61, 5)]
HEADSETS = {
    't3': (0x57c, 0x57d, 0xa54, 0xa5b, 0x1021, 0x1022, 0x5b2, 0x5b3, 0x5a4),
    'audio': (0x567, 0x568, 0x56b, 0x56c, 0x56e, 0x565, 0x574, 0x576, 0x579, 0xa4e, 0xa51, 0x101c, 0x577, 0x57a, 0xa55, 0xa58, 0x101b, 0x101e, 0x587, 0x588),
    'v4': (0x592, 0x593),
    'mxic': (0x539, 0x53b, 0x555, 0x583, 0x584),
}
RECEIVERS = {0x57d, 0xa5b, 0x1021, 0x5b2, 0x568, 0x56c, 0x565, 0x574, 0x577, 0x57a, 0xa55, 0xa58, 0x101b, 0x101e, 0x588, 0x592}
headsets = {}
for pid_s, _, variant, family, interface, *_, options, name in catalog:
    pid = int(pid_s, 16)
    link = next((k for k, pids in HEADSETS.items() if pid in pids), None)
    if link is None:
        continue
    if family != 'Audio' or options not in ('valkyrie', 'headset', 'sound'):
        raise SystemExit(f'{pid_s}: no longer a headset with these commands - update the generator')
    idle = ([15, 30, 45, 60] if link in ('t3', 'v4') else NEVER_AND_ANY if pid in (0x565, 0x56b, 0x56c, 0x56e) or link == 'mxic'
            else [0, 15, 20, 25, 30, 45, 60] if pid in (0x567, 0x568) else [0, 5, 15, 30, 45, 60] if pid == 0x574 else [0, 15, 30, 45, 60])
    headsets[pid_s] = {'name': title(name, variant), 'link': link, 'interface': int(interface), 'receiver': pid in RECEIVERS, 'idle': idle}
if len(headsets) != sum(map(len, HEADSETS.values())):
    raise SystemExit('a headset is missing from the catalogue - update the generator')
(RAZER / 'razer-headsets.json').write_text(json.dumps({
    'source': f'UnSynapsed ({ref}): https://github.com/remesis/UnSynapsed - generated by tools/gen-razer-unsynapsed.py',
    'vendorId': '1532',
    'devices': dict(sorted(headsets.items())),
}, indent=1, ensure_ascii=False) + '\n', encoding='utf-8')

note = f' + UnSynapsed ({ref}): https://github.com/remesis/UnSynapsed - added by tools/gen-razer-unsynapsed.py'
for data, file in ((mice, 'razer-mice.json'), (keyboards, 'razer-keyboards.json'), (laptops, 'razer-laptops.json')):
    data['source'] = data['source'].split(' + UnSynapsed')[0] + note
    data['devices'] = dict(sorted(data['devices'].items()))
    text = json.dumps(data, indent=1, ensure_ascii=False)
    text = re.sub(r'\[\s+(\d+(?:,\s+\d+)*)\s+\]', lambda m: '[' + re.sub(r'\s+', ' ', m.group(1)) + ']', text)  # number lists on one line
    (RAZER / file).write_text(text + '\n', encoding='utf-8')
print(', '.join(f'{k} {v}' for k, v in added.items()))
print(f"{len(mice['devices'])} mice, {len(keyboards['devices'])} keyboards, {len(laptops['devices'])} laptops, {len(headsets)} headsets")
