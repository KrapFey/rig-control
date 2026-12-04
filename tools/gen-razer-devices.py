"""Generates src/RigControl.Core/Razer/razer-mice.json from openrazer's sources.

For every Razer mouse openrazer supports, records which command variant and transaction id it uses for each
setting (DPI, DPI stages, polling rate up to 8000 Hz, sleep timeout, low-battery threshold, battery, charging),
plus its name and maximum DPI. Devices that need special handling in openrazer (not a plain command) get no entry for
that setting, so RigControl never guesses.

Usage:  py -3 tools/gen-razer-devices.py [openrazer-commit]
Source: https://github.com/openrazer/openrazer (GPL-2.0). This extracts facts about the protocol, not code.
"""
import json
import re
import sys
import urllib.request
from pathlib import Path

ref = sys.argv[1] if len(sys.argv) > 1 else 'master'
base = f'https://raw.githubusercontent.com/openrazer/openrazer/{ref}/'


def fetch(path):
    with urllib.request.urlopen(base + path) as r:
        return r.read().decode('utf-8')


driver = fetch('driver/razermouse_driver.c')
header = fetch('driver/razermouse_driver.h')
daemon = fetch('daemon/openrazer_daemon/hardware/mouse.py')

pids = {m.group(1): int(m.group(2), 16)
        for m in re.finditer(r'#define\s+USB_DEVICE_ID_RAZER_(\w+)\s+0x([0-9A-Fa-f]{4})', header)}

# setting -> sysfs handler in the driver
HANDLERS = {
    'dpi_read': 'razer_attr_read_dpi',
    'dpi_write': 'razer_attr_write_dpi',
    'stages_read': 'razer_attr_read_dpi_stages',
    'stages_write': 'razer_attr_write_dpi_stages',
    'poll_read': 'razer_attr_read_poll_rate',
    'poll_write': 'razer_attr_write_poll_rate',
    'idle_read': 'razer_attr_read_device_idle_time',
    'idle_write': 'razer_attr_write_device_idle_time',
    'lowbat_read': 'razer_attr_read_charge_low_threshold',
    'lowbat_write': 'razer_attr_write_charge_low_threshold',
    'battery': 'razer_attr_read_charge_level',
    'charging': 'razer_attr_read_charge_status',
}


def body(name):
    m = re.search(r'^static ssize_t ' + name + r'\(.*?^\}', driver, re.S | re.M)
    if not m:
        raise SystemExit(f'handler {name} not found - openrazer changed; update the generator')
    return m.group(0)


def parse(fn, text=None):
    """{pid name or 'default': (builder, transaction id)} for one handler's switch(usb_pid), or the one in `text`.

    A group is a run of `case X:` labels followed by statements; its first `request = razer_chroma_misc_*()`
    and first `transaction_id.id = 0x..` are what openrazer sends for those devices.
    """
    groups, labels, stmts = [], [], []
    outside = []  # lines not under any case label: where a shared builder lives
    for line in (text or body(fn)).splitlines():
        s = line.strip()
        m = re.match(r'case USB_DEVICE_ID_RAZER_(\w+):', s)
        if m or s.startswith('default:'):
            if stmts:
                groups.append((labels, stmts))
                labels, stmts = [], []
            labels.append(m.group(1) if m else 'default')
        elif labels and s:
            stmts.append(s)
            if s.startswith('break;'):
                groups.append((labels, stmts))
                labels, stmts = [], []
        elif s:
            outside.append(s)
    if labels:
        groups.append((labels, stmts))
    # Pattern 2: the request is built once outside the switch; the switch only picks the transaction id.
    shared = re.search(r'request = razer_chroma_misc_(\w+)\(([^,)]*)', '\n'.join(outside))
    out, varstore = {}, set()
    for labels, stmts in groups:
        text = '\n'.join(stmts)
        if 'varstore = VARSTORE' in text:
            varstore.update(labels)
        b = re.search(r'request = razer_chroma_misc_(\w+)\(([^,)]*)', text) or shared
        t = re.search(r'transaction_id\.id = (0x[0-9A-Fa-f]+)', text)
        if b and t:
            for l in labels:
                store = b.group(2).strip() if b.group(2).strip() in ('VARSTORE', 'NOSTORE') else None
                out.setdefault(l, (b.group(1), t.group(1).lower(), l in varstore or store == 'VARSTORE'))
    return out

features = {k: parse(v) for k, v in HANDLERS.items()}
# 8 kHz (polling_rate2) mice with a receiver get the write twice: 0x00 sets the mouse, then a second switch
# sends 0x01 for the receiver, sometimes with another transaction id.
first, _, second = body(HANDLERS['poll_write']).partition('Razer sends each request once')
if not second:
    raise SystemExit('second polling-rate switch not found - openrazer changed; update the generator')
features['poll_write'] = parse(None, first)
receiver_poll = parse(None, second)


def created(attr):
    """Devices the driver's probe gives `attr` to: for settings whose handler has no per-device switch."""
    out, labels, fresh = set(), [], True
    for line in driver.splitlines():
        s = line.strip()
        m = re.match(r'case USB_DEVICE_ID_RAZER_(\w+):', s)
        if m:
            labels = labels + [m.group(1)] if fresh else [m.group(1)]
            fresh = True
        elif s:
            fresh = False
            if s.startswith('break;'):
                labels = []
            elif f'&dev_attr_{attr})' in s:
                out.update(labels)
    return out


def fixed_tid(name):
    """The one transaction id of a handler that sends the same command to every device."""
    text = body(name)
    tids = set(re.findall(r'transaction_id\.id = (0x[0-9A-Fa-f]+)', text))
    if len(tids) != 1 or 'switch' in text:
        raise SystemExit(f'{name} is no longer one plain command - openrazer changed; update the generator')
    return tids.pop().lower()


# Scroll wheel (Basilisk V3 family): one command each (read and write), for the mice the probe gives it to.
for feat, attr in (('scroll_mode', 'scroll_mode'), ('scroll_accel', 'scroll_acceleration'), ('smart_reel', 'scroll_smart_reel')):
    tid = fixed_tid(f'razer_attr_read_{attr}')
    if fixed_tid(f'razer_attr_write_{attr}') != tid:
        raise SystemExit(f'{attr}: read and write use different transaction ids - update the generator')
    features[feat] = {n: (attr, tid, True) for n in created(attr)}

# Names and max DPI from the daemon's device classes. A wireless model is often a subclass of its wired one
# (class XWireless(XWired)) and inherits what it doesn't set.
parsed = {}
for m in re.finditer(r'^class (Razer\w+)\((\w+)\):(.*?)(?=^class |\Z)', daemon, re.S | re.M):
    cls, parent, text = m.groups()
    pid = re.search(r'USB_PID\s*=\s*0x([0-9A-Fa-f]+)', text)
    dpi = re.search(r'DPI_MAX\s*=\s*(\d+)', text)
    rates = re.search(r'POLL_RATES\s*=\s*\[([^\]]*)\]', text)
    doc = re.search(r'"""\s*Class for the (.*?)\s*"""', text, re.S)
    parsed[cls] = {
        'parent': parent,
        'pid': int(pid.group(1), 16) if pid else None,
        'name': doc.group(1).strip().replace('\n', ' ') if doc else re.sub(r'(?<=[a-z0-9])(?=[A-Z])', ' ', cls),
        'dpiMax': int(dpi.group(1)) if dpi else None,
        'pollRates': [int(x) for x in re.findall(r'\d+', rates.group(1))] if rates else None,
    }


def inherited(cls, key):
    while cls in parsed:
        if parsed[cls][key] is not None:
            return parsed[cls][key]
        cls = parsed[cls]['parent']
    return None


by_pid = {c['pid']: {'name': c['name'], 'dpiMax': inherited(k, 'dpiMax'), 'pollRates': inherited(k, 'pollRates')}
          for k, c in parsed.items() if c['pid'] is not None}

devices = {}
for name, pid in sorted(pids.items(), key=lambda kv: kv[1]):
    entry = {}
    for feat, table in features.items():
        hit = table.get(name)
        if hit:
            entry[feat] = {'cmd': hit[0], 'tid': hit[1]}
            if feat == 'poll_write' and name in receiver_poll:
                entry[feat]['receiverTid'] = receiver_poll[name][1]
            if hit[2]:
                entry[feat]['varstore'] = True
    if not entry:
        continue
    info = by_pid.get(pid, {})
    devices[f'{pid:04X}'] = {
        'name': info.get('name') or name.replace('_', ' ').title(),
        'dpiMax': info.get('dpiMax'),
        'pollRates': info.get('pollRates'),
        **entry,
    }

out = Path(__file__).resolve().parent.parent / 'src' / 'RigControl.Core' / 'Razer' / 'razer-mice.json'
out.parent.mkdir(parents=True, exist_ok=True)
out.write_text(json.dumps({
    'source': f'openrazer ({ref}): https://github.com/openrazer/openrazer - generated by tools/gen-razer-devices.py',
    'vendorId': '1532',
    'devices': devices,
}, indent=1, ensure_ascii=False) + '\n', encoding='utf-8')
print(f'{len(devices)} devices -> {out}')
