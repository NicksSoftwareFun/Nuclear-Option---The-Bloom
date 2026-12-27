# Playtest: defend Sandrift Airbase (Heartland) in a Brawler against six growing swarm waves.
import json, math, copy, os
U = '/mnt/project-files/raptorswarm/units/unity/Missions/'
base = json.load(open(U + 'TEST - Bloom Colony Assault.json'))
ref = json.load(open('/mnt/project-files/aisim/missions/AI Compare - Defended Convoy.json'))
name = 'Bloom Playtest - Sandrift Hive Defence'

def quat(yaw):
    h = math.radians(yaw) / 2
    return {"x": 0.0, "y": math.sin(h), "z": 0.0, "w": math.cos(h)}

def yaw_to(ax, az, bx, bz):
    return math.degrees(math.atan2(bx - ax, bz - az))

HIVE = (29520.0, 86.0, -23830.0)
BASE = (27808.0, 135.4, -18907.0)
m = copy.deepcopy(base)
m['missionSettings']['description'] = ("A Bloom hive has broken through the ground on the coast south of Sandrift Airbase. "
    "Fly a Brawler with a gun pod, rockets and bombs and hold the base with the ground forces there through four waves: "
    "800, 1600, 3200 and 4000 creatures. Reinforcements arrive for the last two waves.")
m['missionSettings']['allowRespawn'] = True
m['environment']['timeOfDay'] = 15.5

# Player Brawler, in the air over the base heading for the hive.
tmpl_air = [a for a in base['aircraft'] if a.get('playerControlled')][0]
pl = copy.deepcopy(tmpl_air)
hdg = yaw_to(BASE[0], BASE[2], HIVE[0], HIVE[2])
pl.update({"type": "CAS1", "faction": "Boscali", "UniqueName": "Player Brawler", "playerControlled": True,
           "globalPosition": {"x": 27650.0, "y": 950.0, "z": -18500.0}, "rotation": quat(hdg),
           "startingSpeed": 140.0, "skill": 1.0, "fuel": 1.0,
           "savedLoadout": {"Selected": [
               {"Type": "Weapon", "Key": "gun_ammo_35mm_720"},
               {"Type": "Weapon", "Key": "gun_30mm_rotary_pod"},
               {"Type": "Empty"},
               {"Type": "Weapon", "Key": "Rocket2_4Pod"},
               {"Type": "Weapon", "Key": "bomb_500_double"},
               {"Type": "Weapon", "Key": "bomb_250_triple"},
               {"Type": "Weapon", "Key": "Rocket2_4Pod"},
               {"Type": "Weapon", "Key": "Rocket2_4Pod"}]}})
m['aircraft'] = [pl]

# Ground forces at Sandrift, along the road the swarm will come up.
tv = base['vehicles'][0] if base['vehicles'] else json.load(open(U + 'TEST - The Bloom Landing.json'))['vehicles'][0]
def veh(t, x, y, z, nm, face=None):
    v = copy.deepcopy(tv)
    f = face if face is not None else yaw_to(x, z, HIVE[0], HIVE[2])
    v.update({"type": t, "faction": "Boscali", "globalPosition": {"x": x, "y": y + 1.0, "z": z}, "rotation": quat(f),
              "UniqueName": nm, "holdPosition": True, "skill": 0.8, "waypoints": []})
    return v
ground = [
    # forward line where road 641 tops out south of the base
    ("MBT1", 27325, 108, -20880), ("MBT1", 27360, 107, -20905), ("Linebreaker_IFV", 27300, 109, -20850),
    ("Linebreaker_IFV", 27385, 106, -20950), ("AFV8_IFV", 27345, 110, -20830),
    # inner line at the base road junction
    ("MBT1", 27405, 129, -19380), ("AFV8_IFV", 27330, 128, -19445), ("AFV8_IFV", 27200, 127, -19500),
    ("SPAAG1", 27380, 129, -19330), ("SPAAG2", 27300, 128, -19400), ("AFV8_SAM", 27460, 129, -19300),
    # artillery behind the base
    ("HLT-MART", 27500, 128, -18860), ("HLT-MART", 27470, 128, -18930),
]
counts = {}
V = []
for t, x, y, z in ground:
    counts[t] = counts.get(t, 0) + 1
    V.append(veh(t, float(x), float(y), float(z), f"Sandrift {t} {counts[t]}"))
m['vehicles'] = V

# The hive and its growth on the coast.
tb = [b for b in base['buildings'] if b['type'] == 'Bloom_Hive'][0]
def bld(t, dx, dz, nm, settings=""):
    b = copy.deepcopy(tb)
    b.update({"type": t, "UniqueName": nm, "globalPosition": {"x": HIVE[0] + dx, "y": HIVE[1], "z": HIVE[2] + dz},
              "rotation": quat(yaw_to(HIVE[0], HIVE[2], BASE[0], BASE[2])),
              "factoryOptions": {"productionType": settings, "productionTime": 0.0}})
    return b
hive_settings = ("bloom:wave=3,first=90,every=150,alive=12,mix=1,"
                 "swarm=800/1600/3200/4000,swarmfirst=45,swarmrest=40,swarmmax=420,swarmflocks=1/1/2/3,"
                 "reinforce3=MBT1+MBT1+AFV8_IFV+AFV8_IFV+SPAAG1+HLT-MART,"
                 "reinforce4=MBT1+MBT1+MBT1+Linebreaker_IFV+Linebreaker_IFV+AFV8_SAM+HLT-MART+HLT-MART,"
                 "reinforceat=27880/-18350")
B = [bld("Bloom_Hive", 0, 0, "Sandrift Hive", hive_settings),
     # Big reefs from Bloom 0.1.31 (350-500 m): set 460 m out to the sides, clear of the way north.
     bld("Bloom_CoralSpire", -460, -60, "Hive Spire"),
     bld("Bloom_SmokerVents", 460, 60, "Hive Vents"),
     bld("Bloom_SpitterPolyp", -90, -20, "Hive Spitter 1"),
     bld("Bloom_SpitterPolyp", 20, 95, "Hive Spitter 2"),
     bld("Bloom_SporePolyp", -40, 110, "Hive Spore Polyp 1"),
     bld("Bloom_SporePolyp", 110, -40, "Hive Spore Polyp 2")]
m['buildings'] = B
for k in ('ships', 'scenery', 'containers', 'pilots', 'missiles'):
    m[k] = []

# Sandrift belongs to Boscali so the player can respawn there in another Brawler.
abs_ = copy.deepcopy(ref['airbases'])
for a in abs_:
    a['Disabled'] = a['UniqueName'] != 'Sandrift Airbase'
    if a['UniqueName'] == 'Sandrift Airbase': a['faction'] = 'Boscali'
m['airbases'] = abs_
for f in m['factions']:
    if f['factionName'] == 'Boscali':
        f['supplies'] = [{"UnitType": "CAS1", "Count": 8}]
        f['startingBalance'] = 400.0
        f['AIAircraftLimit'] = 0
    else:
        f['supplies'] = [{"UnitType": "Bloom_Skitter", "Count": 40}, {"UnitType": "Bloom_Lobber", "Count": 12},
                         {"UnitType": "Bloom_Ironback", "Count": 6}, {"UnitType": "Bloom_Matron", "Count": 3}]
        f['AIAircraftLimit'] = 0

key_units = [v['UniqueName'] for v in V]
m['objectives'] = [
    {"Type": "None", "UniqueName": "Mission Start", "Faction": "", "DisplayName": "", "Hidden": True, "Outcomes": ["start"]},
    {"Type": "WaitSeconds", "UniqueName": "wait intro", "Faction": "Boscali", "DisplayName": "wait intro", "Hidden": True, "Outcomes": ["reveal", "msg intro"], "seconds": 3.0},
    {"Type": "WaitSeconds", "UniqueName": "wait tip", "Faction": "Boscali", "DisplayName": "wait tip", "Hidden": True, "Outcomes": ["msg tip"], "seconds": 25.0},
    {"Type": "DestroyUnits", "UniqueName": "Hold Sandrift", "Faction": "Primeva", "DisplayName": "Overrun Sandrift", "Hidden": False,
     "Outcomes": ["msg lost", "end lost"], "completeOrder": "CompleteAll", "completeSomePercent": 1.0, "targetUnits": key_units},
]
m['outcomes'] = [
    {"Type": "StartObjective", "UniqueName": "start", "objectivesToStart": ["wait intro", "wait tip", "Hold Sandrift"]},
    {"Type": "RevealUnit", "UniqueName": "reveal", "UnitsToReveal": ["Sandrift Hive"]},
    {"Type": "ShowMessage", "UniqueName": "msg intro", "Message": "A Bloom hive has broken out of the ground on the coast 5 km south of Sandrift. Four waves are coming, from 800 up to 4000. Hold the base.", "PlaySound": True, "ObjectiveFactionOnly": False},
    {"Type": "ShowMessage", "UniqueName": "msg tip", "Message": "Bombs work best on the packs while they are bunched on the road. Your ground forces hold the line at the top of the hill.", "PlaySound": True, "ObjectiveFactionOnly": False},
    {"Type": "ShowMessage", "UniqueName": "msg lost", "Message": "Sandrift's defenders have been wiped out.", "PlaySound": True, "ObjectiveFactionOnly": False},
    {"Type": "EndGame", "UniqueName": "end lost", "endType": "Victory", "endDelay": 8.0},
]

os.makedirs(name, exist_ok=True)
json.dump(m, open(f'{name}/{name}.json', 'w'), indent=1)
meta_src = 'TEST - Bloom Assault South Boscali/meta.json'
meta = json.load(open(meta_src))
for k in list(meta.keys()):
    if isinstance(meta[k], str) and 'TEST - Bloom Assault South Boscali' in meta[k]: meta[k] = name
json.dump(meta, open(f'{name}/meta.json', 'w'), indent=1)
print('ok', len(V), 'vehicles', len(B), 'buildings', 'heading', round(hdg))
