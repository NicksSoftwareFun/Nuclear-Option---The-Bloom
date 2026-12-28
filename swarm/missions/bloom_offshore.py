# Shared pieces for the [BLOOM] campaign maps: hives, Bloom side setup, and the offshore hive that ends the mission.
# Phases key off a wave STARTING (wave 4 = after wave 3): "beaten" needs a wave down to a tenth, which the timed endless waves never reach.
# Nick 12-28 20:50: on the normal maps an offshore hive appears after wave 3, defended by sea creatures and flocks.
# Once it is up the land waves get smaller so the AI aircraft turn to help sink it. Killing it wins.
import json, math, copy, os

U = '/mnt/project-files/raptorswarm/units/unity/Missions/'
TMPL = json.load(open(U + 'TEST - Bloom Colony Assault.json'))
HIVE = [b for b in TMPL['buildings'] if b['type'] == 'Bloom_Hive'][0]

# Endless land waves as in Escalation; guard flocks stay over the offshore reef once it exists.
SETTINGS = ("bloom:wave=8,first=90,every=30,alive=30,mix=1,"
            "swarm=10000/15000/20000,swarmgrow=6000,swarmfirst=0,swarmrest=30,swarmmax=180,swarmflocks=0,swarmflocksize=80,swarmflockcap=6,swarmaircap=GreatSkate:4+Quillback:6,"
            "swarmexpand=180,swarmexpandmax=14,swarmguard=3,swarmguardsize=60")
# After the reef appears: 3000 a wave on land, no growth, no new hive rocks, no land flocks.
CALM = "do=set,swarm=" + "/".join(["3000"] * 30) + ",swarmgrow=0,swarmexpand=0,swarmflocks=0,swarmflockcap=2,swarmaircap=GreatSkate:2+Quillback:3"
# The other hives send their own large animals too (only a hive with a wave setting refills).
SIDE_HIVE = "bloom:wave=4,first=60,every=30,alive=10,mix=1"
SUPPLIES = [{"UnitType": "Bloom_Skitter", "Count": 40}, {"UnitType": "Bloom_Lobber", "Count": 12},
            {"UnitType": "Bloom_Ironback", "Count": 6}, {"UnitType": "Bloom_Matron", "Count": 3}]
KIND = dict(started=0, beaten=1, all=2, killed=3, alive=4)
score = lambda kind, n: float((8388608 + KIND[kind] * 131072 + n) * 2 ** 60)


def quat(yaw):
    h = math.radians(yaw) / 2
    return {"x": 0.0, "y": math.sin(h), "z": 0.0, "w": math.cos(h)}


def building(t, side, name, x, y, z, yaw, orders=""):
    b = copy.deepcopy(HIVE)
    b.update({"type": t, "faction": side, "UniqueName": name, "globalPosition": {"x": float(x), "y": float(y), "z": float(z)},
              "rotation": quat(yaw), "factoryOptions": {"productionType": orders, "productionTime": 0.0}})
    return b


def hives(side, sites, toward):
    """sites: list of (x, y, z); the first carries the wave plan. toward: (x, z) the hives face."""
    B = []
    for i, (x, y, z) in enumerate(sites):
        yaw = math.degrees(math.atan2(toward[0] - x, toward[1] - z))
        B.append(building("Bloom_Hive", side, f"Bloom Hive {i + 1}", x, y, z, yaw, SETTINGS if i == 0 else SIDE_HIVE))
        B.append(building("Bloom_SpitterPolyp", side, f"Bloom Hive {i + 1} Spitter", x - 90, y, z - 20, yaw))
        B.append(building("Bloom_SporePolyp", side, f"Bloom Hive {i + 1} Spore Polyp", x + 60, y, z + 100, yaw))
        if i == 0:
            B.append(building("Bloom_CoralSpire", side, "Bloom Hive 1 Spire", x - 460, y, z - 60, yaw))
            B.append(building("Bloom_SmokerVents", side, "Bloom Hive 1 Vents", x + 460, y, z + 60, yaw))
    return B


def reef(side, x, z, spread=300):
    """The offshore hive: reef buildings at sea level. They are spawned by the mission after wave 3."""
    return [building("Bloom_ReefSpawner", side, "Offshore Hive", x, 0, z, 0, "bloom:wave=4,first=10,every=60,alive=8,mix=1"),
            building("Bloom_ReefSporeColony", side, "Offshore Spore Colony", x - spread, 0, z - spread * 0.7, 120),
            building("Bloom_ReefHarvester", side, "Offshore Harvester", x + spread, 0, z - spread * 0.9, 240)]


def bloom_side(m, side, human):
    m['missionSettings']['playerStartingRank'] = 5
    for f in m['factions']:
        if f['factionName'] == human:
            f.update(playerJoinAllowance=2000.0, startingBalance=20000.0, regularIncome=20.0, playerTaxRate=0.0)
        if f['factionName'] == side:
            f.update(supplies=copy.deepcopy(SUPPLIES), AIAircraftLimit=0, reserveAirframes=0, preventJoin=True, preventDonation=True)


def weather(m, human, wave=3, cloud=1200.0, storm=700.0):
    """Overcast at the start, a storm when the given wave starts. Nick 12-28 20:51 for From Bad to Worse, 23:01 for every [BLOOM] mission.
    cloud and storm are cloud base heights above the sea."""
    m['environment'].update(weatherIntensity=0.55, cloudAltitude=cloud, cloudRandom=0.0, windSpeed=6.0, windTurbulence=0.2, windRandom=0.0)
    return ([{"Type": "FactionScore", "UniqueName": "Storm", "Faction": human, "DisplayName": "Storm", "Hidden": True,
              "Outcomes": ["storm", "msg storm"], "score": score("started", wave)}],
            [{"Type": "ModifyEnvironment", "UniqueName": "storm", "timeOfDay": {"IsOverride": False, "Value": 0.0},
              "weather": {"IsOverride": True, "Value": 1.0}, "cloudAltitude": {"IsOverride": True, "Value": storm},
              "windSpeed": {"IsOverride": True, "Value": 16.0}, "windTurbulence": {"IsOverride": True, "Value": 0.7},
              "windHeading": {"IsOverride": False, "Value": 0.0}, "changeDelay": {"IsOverride": True, "Value": 180.0}},
             {"Type": "ShowMessage", "UniqueName": "msg storm", "Message": "A storm is coming in off the sea.", "PlaySound": True, "ObjectiveFactionOnly": False}])


def objectives(m, human, intro, offshore=True, extra_obj=(), extra_out=()):
    O = [{"Type": "None", "UniqueName": "Mission Start", "Faction": "", "DisplayName": "", "Hidden": True, "Outcomes": ["start"]},
         {"Type": "WaitSeconds", "UniqueName": "wait intro", "Faction": human, "DisplayName": "wait intro", "Hidden": True, "Outcomes": ["msg intro"], "seconds": 3.0}]
    R = [{"Type": "ShowMessage", "UniqueName": "msg intro", "Message": intro, "PlaySound": True, "ObjectiveFactionOnly": False}]
    first = ["wait intro"] + [o["UniqueName"] for o in extra_obj]
    O += list(extra_obj); R += list(extra_out)
    if offshore:
        first.append("Hold three waves")
        O.append({"Type": "FactionScore", "UniqueName": "Hold three waves", "Faction": human, "DisplayName": "Hold out through three waves",
                  "Hidden": False, "Outcomes": ["spawn reef", "msg reef", "calm land", "start sink"], "score": score("started", 4)})
        O.append({"Type": "DestroyUnits", "UniqueName": "Sink the offshore hive", "Faction": human, "DisplayName": "Destroy the offshore hive",
                  "Hidden": False, "Outcomes": ["end win"], "completeOrder": "CompleteAll", "completeSomePercent": 0.5,
                  "targetUnits": ["Offshore Hive", "Offshore Spore Colony", "Offshore Harvester"]})
        R += [{"Type": "SpawnUnit", "UniqueName": "spawn reef", "UnitsToSpawn": ["Offshore Hive", "Offshore Spore Colony", "Offshore Harvester"]},
              {"Type": "ShowMessage", "UniqueName": "msg reef", "Message": "A hive has surfaced offshore and is feeding the swarm. The land waves are thinning out. Every aircraft that can, go and sink it.", "PlaySound": True, "ObjectiveFactionOnly": False},
              {"Type": "ModifyFactory", "UniqueName": "calm land", "UnitsToModify": [], "productionType": {"IsOverride": False, "Value": "bloom:" + CALM},
               "productionTime": {"IsOverride": False, "Value": 900.0}, "productionChangeType": "Set"},
              {"Type": "StartObjective", "UniqueName": "start sink", "objectivesToStart": ["Sink the offshore hive"]},
              {"Type": "EndGame", "UniqueName": "end win", "endType": "Victory", "endDelay": 10.0}]
    R.insert(0, {"Type": "StartObjective", "UniqueName": "start", "objectivesToStart": first})
    m['objectives'] = O
    m['outcomes'] = R


def save(m, name, description):
    m['missionSettings']['description'] = description
    os.makedirs(name, exist_ok=True)
    json.dump(m, open(f'{name}/{name}.json', 'w'), indent=1)
    meta = json.load(open('TEST - Bloom Assault South Boscali/meta.json'))
    for k in list(meta.keys()):
        if isinstance(meta[k], str) and 'TEST - Bloom Assault South Boscali' in meta[k]: meta[k] = name
    json.dump(meta, open(f'{name}/meta.json', 'w'), indent=1)
    print('ok', name, {c: len(m[c]) for c in ('aircraft', 'vehicles', 'ships', 'buildings')}, sum(1 for a in m['airbases'] if not a.get('Disabled')), 'airbases on')
