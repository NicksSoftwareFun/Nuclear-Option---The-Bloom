import json, math, copy, os
base = json.load(open('TEST - Bloom Flock vs AeroSentry/TEST - Bloom Flock vs AeroSentry.json'))
meta = json.load(open('TEST - Bloom Flock vs AeroSentry/meta.json'))
name = 'TEST - Bloom Assault South Boscali'
m = copy.deepcopy(base)
m['missionSettings']['description'] = 'Test: the Bloom swarm pours through the pass and over the long bridge toward South Boscali airport. Spectator only.'
m['environment']['timeOfDay'] = 15.5

def quat(yaw):
    h = math.radians(yaw) / 2
    return {"x": 0.0, "y": math.sin(h), "z": 0.0, "w": math.cos(h)}

tmpl = base['vehicles'][0]
def veh(t, fac, x, y, z, yaw, nm, hold=True):
    v = copy.deepcopy(tmpl)
    v.update({"type": t, "faction": fac, "globalPosition": {"x": x, "y": y + 1.0, "z": z}, "rotation": quat(yaw), "UniqueName": nm, "holdPosition": hold, "skill": 1.0, "waypoints": []})
    return v

face_bridge = math.degrees(math.atan2(-7009 + 8430, -10819 + 7519))
V = []
north = [("SPAAG1", -8430, 86, -7519), ("MBT", -8379, 83, -7613), ("MBT", -8318, 78, -7693), ("AFV8_IFV", -8478, 91, -7398),
         ("Linebreaker_IFV", -8510, 97, -7272), ("SPAAG2", -8545, 106, -7085)]
for k, (t, x, y, z) in enumerate(north):
    V.append(veh(t, "Boscali", x, y, z, face_bridge, f"BDF Bridge {t} {k+1}"))
airport = [("Truck2-MLRS", -9852, 136, -6344), ("Truck2-MLRS", -9586, 137, -6298), ("HLT-MART", -9782, 135, -6665), ("MBT", -9950, 135, -6694),
           ("MBT", -10131, 136, -6393), ("SPAAG1", -9743, 137, -6053), ("Truck2-M", -9934, 138, -6086)]
for k, (t, x, y, z) in enumerate(airport):
    V.append(veh(t, "Boscali", x, y, z, 150, f"BDF Airport {t} {k+1}"))
# Big Bloom walking with the swarm, at the south mouth of the pass.
bloom = [("Bloom_Matron", -6179, 111, -14262), ("Bloom_Ironback", -6230, 110, -14200), ("Bloom_Ironback", -6130, 112, -14320),
         ("Bloom_Lobber", -6280, 109, -14150), ("Bloom_Lobber", -6100, 113, -14380)]
for k, (t, x, y, z) in enumerate(bloom):
    V.append(veh(t, "Primeva", x, y, z, -30, f"Bloom {t} {k+1}", hold=False))
m['vehicles'] = V

heli = {"type": "AttackHelo1", "faction": "Boscali", "globalPosition": {"x": -9500.0, "y": 300.0, "z": -6800.0}, "rotation": quat(150),
        "CaptureStrength": {"IsOverride": False, "Value": 0.0}, "CaptureDefense": {"IsOverride": False, "Value": 0.0}, "UniqueName": "BDF Chicane 1",
        "playerControlled": False, "playerControlledPriority": 0,
        "savedLoadout": {"Selected": [{"Key": "turret_30mmHE_750"}, {"Key": "AGM1_quad_internal"}, {"Key": "RocketPod1_triple"}, {"Key": "AAM1_single"}, {"Key": "AAM1_single"}]},
        "livery": 0, "liveryType": "Builtin", "liveryName": "", "fuel": 1.0, "skill": 1.0, "bravery": 1.0, "startingSpeed": 50.0}
A = []
for k in range(3):
    h = copy.deepcopy(heli)
    h['globalPosition'] = {"x": -9500.0 + 150 * k, "y": 300.0 + 20 * k, "z": -6800.0 - 120 * k}
    h['UniqueName'] = f"BDF Chicane {k+1}"
    A.append(h)
m['aircraft'] = A

bld = {"type": "Bloom_Hive", "faction": "Primeva", "UniqueName": "Bloom Hive", "globalPosition": {"x": -5300.0, "y": 95.0, "z": -15800.0}, "rotation": quat(-30),
       "CaptureStrength": {"IsOverride": False, "Value": 0.0}, "CaptureDefense": {"IsOverride": False, "Value": 0.0}, "capturable": False,
       "factoryOptions": {"productionType": "", "productionTime": 0.0}}
m['buildings'] = [bld]
os.makedirs(name, exist_ok=True)
json.dump(m, open(f'{name}/{name}.json', 'w'), indent=1)
meta2 = copy.deepcopy(meta)
for k in list(meta2.keys()):
    if isinstance(meta2[k], str) and 'Flock' in meta2[k]: meta2[k] = meta2[k].replace('Bloom Flock vs AeroSentry', 'Bloom Assault South Boscali')
json.dump(meta2, open(f'{name}/meta.json', 'w'), indent=1)
print(json.dumps(meta2)[:300]); print(len(V), 'vehicles', len(A), 'aircraft')
