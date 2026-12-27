import json, math, copy, os
SRC = '/mnt/project-files/raptorswarm/units/unity/Missions/TEST - The Bloom Flyers vs SAM Spectator.json'
sam = json.load(open(SRC))
base_name = 'TEST - Bloom Assault South Boscali'
m = json.load(open(f'{base_name}/{base_name}.json'))
meta = json.load(open(f'{base_name}/meta.json'))
name = 'TEST - Bloom Assault South Boscali Heavy'
m['missionSettings']['description'] = 'Test: 4000 Bloom, flocks and Bloom flyers against a heavily defended bridge and South Boscali airport. Spectator only.'

def quat(yaw):
    h = math.radians(yaw) / 2
    return {"x": 0.0, "y": math.sin(h), "z": 0.0, "w": math.cos(h)}

tmpl = m['vehicles'][0]
def veh(t, fac, x, y, z, yaw, nm, hold=True):
    v = copy.deepcopy(tmpl)
    v.update({"type": t, "faction": fac, "globalPosition": {"x": x, "y": y + 1.0, "z": z}, "rotation": quat(yaw), "UniqueName": nm, "holdPosition": hold, "skill": 1.0, "waypoints": []})
    return v

face_bridge = math.degrees(math.atan2(-7009 + 8430, -10819 + 7519))
V = list(m['vehicles'])
# Extra guns at the north end of the bridge (names keep the "BDF Bridge" prefix the plugin looks for).
extra_north = [("MBT1", -8395, 84, -7560), ("MBT1", -8290, 77, -7740), ("AFV8_SAM", -8560, 100, -7330), ("SPAAG1", -8470, 92, -7460),
               ("AFV8_IFV", -8350, 80, -7660), ("Linebreaker_IFV", -8440, 88, -7500)]
for k, (t, x, y, z) in enumerate(extra_north):
    V.append(veh(t, "Boscali", x, y, z, face_bridge, f"BDF Bridge Extra {t} {k+1}"))
# Airport air defence and armour.
extra_air = [("RadarSAM1", -9700, 137, -6200), ("SAMTrailer1", -9660, 137, -6160), ("SAMTrailer1", -9740, 137, -6240),
             ("AFV8_SAM", -9900, 136, -6550), ("AFV8_SAM", -9620, 137, -6420), ("SPAAG1", -10000, 136, -6300),
             ("MBT1", -9820, 135, -6600), ("MBT1", -9700, 136, -6560), ("AFV8_IFV", -9890, 136, -6480), ("Linebreaker_IFV", -9760, 136, -6500)]
for k, (t, x, y, z) in enumerate(extra_air):
    V.append(veh(t, "Boscali", x, y, z, 150, f"BDF Airport Extra {t} {k+1}"))
m['vehicles'] = V

A = list(m['aircraft'])
heli = copy.deepcopy(A[0])
for k in range(3, 5):
    h = copy.deepcopy(heli)
    h['globalPosition'] = {"x": -9500.0 + 150 * k, "y": 300.0 + 20 * k, "z": -6800.0 - 120 * k}
    h['UniqueName'] = f"BDF Chicane {k+1}"
    A.append(h)
qb = [a for a in sam['aircraft'] if a['type'] == 'Bloom_Quillback'][0]
gs = [a for a in sam['aircraft'] if a['type'] == 'Bloom_GreatSkate'][0]
for k in range(4):
    q = copy.deepcopy(qb)
    q['globalPosition'] = {"x": -5600.0 - 60 * k, "y": 260.0 + 15 * k, "z": -15200.0 + 50 * k}
    q['rotation'] = quat(-25)
    q['UniqueName'] = f"Quillback {k+1}"
    A.append(q)
for k in range(2):
    g = copy.deepcopy(gs)
    g['globalPosition'] = {"x": -5200.0 - 200 * k, "y": 1100.0, "z": -16200.0 - 150 * k}
    g['rotation'] = quat(-25)
    g['UniqueName'] = f"Great Skate {k+1}"
    A.append(g)
m['aircraft'] = A

# Spore Polyps on the hive side (they get the missile Skate in a later Bloom build).
bt = m['buildings'][0]
for k, (x, z) in enumerate([(-5600, -15500), (-5900, -15300), (-6100, -14900)]):
    b = copy.deepcopy(bt)
    b.update({"type": "Bloom_SporePolyp", "UniqueName": f"Bloom Spore Polyp {k+1}", "globalPosition": {"x": float(x), "y": 100.0, "z": float(z)}})
    m['buildings'].append(b)

os.makedirs(name, exist_ok=True)
json.dump(m, open(f'{name}/{name}.json', 'w'), indent=1)
meta2 = copy.deepcopy(meta)
for k in list(meta2.keys()):
    if isinstance(meta2[k], str) and base_name in meta2[k]: meta2[k] = meta2[k].replace(base_name, name)
json.dump(meta2, open(f'{name}/meta.json', 'w'), indent=1)
print(len(V), 'vehicles', len(A), 'aircraft', [a['type'] for a in A])
