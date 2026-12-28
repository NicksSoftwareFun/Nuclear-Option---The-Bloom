# Heartland Escalation retooled: BDF (Boscali) as in the stock mission, against an expanding Bloom in PALA's place.
# Stock AI. Waves grow without end until the frame rate or the defenders give out.
import json, math, copy, os
from bloom_offshore import reef, objectives, weather
SRC = 'source/Heartland Escalation/Escalation.json'
U = '/mnt/project-files/raptorswarm/units/unity/Missions/'
m = json.load(open(SRC))
tmpl = json.load(open(U + 'TEST - Bloom Colony Assault.json'))
tb = [b for b in tmpl['buildings'] if b['type'] == 'Bloom_Hive'][0]

def quat(yaw):
    h = math.radians(yaw) / 2
    return {"x": 0.0, "y": math.sin(h), "z": 0.0, "w": math.cos(h)}

BLOOM = 'Primeva'
for cat in ('aircraft', 'vehicles', 'ships', 'buildings', 'containers'):
    m[cat] = [u for u in m[cat] if u.get('faction') != BLOOM]
for a in m['aircraft']:
    a['playerControlled'] = False  # spectator run

# Hives where PALA's forward depots stood (nearest the BDF first). The first carries the wave plan.
sites = {u['UniqueName']: u for u in json.load(open(SRC))['buildings']}
HIVES = ['VehicleDepot1_22', 'VehicleDepot1_33', 'VehicleDepot1_20', 'VehicleDepot1_3', 'palalvf1_factory_large_2']
bos = [(v['globalPosition']['x'], v['globalPosition']['z']) for v in m['vehicles']]
# Nick 12-28 20:10: no wait before the first swarm wave, so players see it already moving as they take off.
# Nick 12-28 21:56-21:57: flocks and full units are special and stay near their caps (16 flyers, Nick 22:37: flock cap 6 with no extra per-wave flocks, 4 Great Skates, 6 Quillbacks, 30 large animals).
settings = ("bloom:wave=8,first=90,every=30,alive=30,mix=1,"
            "swarm=10000/15000/20000,swarmgrow=6000,swarmfirst=0,swarmrest=30,swarmmax=180,swarmflocks=0,swarmflocksize=80,swarmflockcap=6,swarmaircap=GreatSkate:4+Quillback:6,"
            "swarmexpand=180,swarmexpandmax=14,swarmguard=3,swarmguardsize=60")

# Nick 12-28 17:54: every custom mission starts with [BLOOM] so they sit together in the list. Hard mode is at night and
# opens on wave 3 straight away.
VARIANTS = [
    ('[BLOOM] Escalation - Heartland', False),
    ('[BLOOM] Escalation - Heartland Hard Mode', True),
]
BASE = m

def build(name, hard):
    global m
    m = copy.deepcopy(BASE)
    settings_used = settings
    if hard:
        settings_used = settings.replace("first=90", "first=0") + ",swarmstartwave=3"
        m['environment']['timeOfDay'] = 23.0
        m['environment']['moonPhase'] = 14.0
    B = []
    for i, key in enumerate(HIVES):
        s = sites[key]['globalPosition']
        near = min(bos, key=lambda p: math.hypot(p[0] - s['x'], p[1] - s['z']))
        yaw = math.degrees(math.atan2(near[0] - s['x'], near[1] - s['z']))
        def bld(t, dx, dz, nm, st=""):
            b = copy.deepcopy(tb)
            b.update({"type": t, "faction": BLOOM, "UniqueName": nm,
                      "globalPosition": {"x": s['x'] + dx, "y": s['y'], "z": s['z'] + dz}, "rotation": quat(yaw),
                      "factoryOptions": {"productionType": st, "productionTime": 0.0}})
            return b
        B.append(bld("Bloom_Hive", 0, 0, f"Bloom Hive {i + 1}", settings_used if i == 0 else "bloom:wave=4,first=60,every=30,alive=10,mix=1"))
        B.append(bld("Bloom_SpitterPolyp", -90, -20, f"Bloom Hive {i + 1} Spitter"))
        B.append(bld("Bloom_SporePolyp", 60, 100, f"Bloom Hive {i + 1} Spore Polyp"))
        if i == 0:
            B.append(bld("Bloom_CoralSpire", -460, -60, "Bloom Hive 1 Spire"))
            B.append(bld("Bloom_SmokerVents", 460, 60, "Bloom Hive 1 Vents"))
    m['buildings'] += B
    # Nick 12-28 20:50: the normal mission ends when the offshore hive (after wave 3, off Vigil Cay) is sunk.
    # Hard mode keeps endless waves.
    if not hard: m['buildings'] += reef(BLOOM, -29698, -14448)

    for a in m['airbases']:
        if a['faction'] in (BLOOM, 'None', None) and 'Carrier' in a['UniqueName']: a['Disabled'] = True
    # Nick 12-27: start at rank 5 with plenty of money to fly what you like.
    m['missionSettings']['playerStartingRank'] = 5
    for f in m['factions']:
        if f['factionName'] == 'Boscali':
            f['playerJoinAllowance'] = 2000.0
            f['startingBalance'] = 20000.0
            f['regularIncome'] = 20.0
            f['playerTaxRate'] = 0.0
        if f['factionName'] == BLOOM:
            f['supplies'] = [{"UnitType": "Bloom_Skitter", "Count": 40}, {"UnitType": "Bloom_Lobber", "Count": 12},
                             {"UnitType": "Bloom_Ironback", "Count": 6}, {"UnitType": "Bloom_Matron", "Count": 3}]
            f['AIAircraftLimit'] = 0
            f['reserveAirframes'] = 0
            # The Bloom is not a side players can join or fund.
            f['preventJoin'] = True
            f['preventDonation'] = True

    # Nick 12-28 17:02: very low nuclear thresholds so the nuke behaviour can be tested (stock 657 / 1321).
    m['missionSettings']['nuclearEscalationThreshold'] = 10.0
    m['missionSettings']['strategicEscalationThreshold'] = 40.0
    m['missionSettings']['description'] = (("Hard mode: night, and the Bloom opens on its third wave at once. " if hard else "") + "Heartland Escalation with PALA gone. The BDF holds the north as in the stock mission. "
        "In the south five Bloom hives stand where PALA's forward depots were. Their waves keep growing and they fling new hives toward the front." + ("" if hard else " After the third wave a hive surfaces off Vigil Cay: sink it to win."))
    objectives(m, 'Boscali', "PALA's south has gone quiet. The Bloom holds it now, and it is spreading north.", not hard, *weather(m, 'Boscali', 4 if hard else 3))  # hard mode opens on wave 3, so its storm comes one wave later
    os.makedirs(name, exist_ok=True)
    json.dump(m, open(f'{name}/{name}.json', 'w'), indent=1)
    meta = json.load(open('TEST - Bloom Assault South Boscali/meta.json'))
    for k in list(meta.keys()):
        if isinstance(meta[k], str) and 'TEST - Bloom Assault South Boscali' in meta[k]: meta[k] = name
    json.dump(meta, open(f'{name}/meta.json', 'w'), indent=1)
    import collections
    print('ok', {c: len(m[c]) for c in ('aircraft', 'vehicles', 'ships', 'buildings')}, len(B), 'bloom buildings')

for nm, hard in VARIANTS:
    build(nm, hard)
