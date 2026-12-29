# [BLOOM] From Bad to Worse (Terminal Control's map, PALA vs the Bloom) and [BLOOM] Inverno Mining Pit Containment (Cold Front's map).
import json, math, copy
from bloom_offshore import *


def strip(m, side):
    for cat in ('aircraft', 'vehicles', 'ships', 'buildings', 'containers'):
        m[cat] = [u for u in m[cat] if u.get('faction') != side]
    for a in m['aircraft']: a['playerControlled'] = False


# Terminal Control: the Bloom takes the BDF's place in the east. Nick 12-28 20:49: outer island airbases off, the
# mainland and the nearby island (Opal) stay. Nick 20:51: overcast, turning stormy after wave 2. Nick 20:55: name.
SRC = 'source/Terminal Control/Terminal Control.json'
m = json.load(open(SRC)); src = {b['UniqueName']: b['globalPosition'] for b in m['buildings']}
strip(m, 'Boscali')
# Nick 12-28 21:00: the main hive starts just outside Feldspar (on the ground the BDF column held, east of the city), and no
# hives at the far starts (Riven Beach, Opal) where units piled up. Shorepoint stays as the second hive.
sites = [(10480.0, 22.0, 2400.0), (src['bdf_depot1']['x'], src['bdf_depot1']['y'], src['bdf_depot1']['z'])]
m['buildings'] += hives('Boscali', sites, (-13590, -912)) + reef('Boscali', 24706, -2496)
for a in m['airbases']:
    if a['UniqueName'] in ('NE Airbase', 'SE Airbase', 'Island14 Airstrip', 'Island9 Airstrip', 'SW Airbase', 'NW Airbase', 'Island7 Airstrip'):
        a['Disabled'] = True
bloom_side(m, 'Boscali', 'Primeva')
storm_o, storm_r = weather(m, 'Primeva')
objectives(m, 'Primeva', "The BDF east has gone silent. The Bloom came ashore there, and it is heading for the capital.", True, storm_o, storm_r)
save(m, '[BLOOM] From Bad to Worse',
     "Terminal Control's map. The BDF is gone from the east and the Bloom has a hive just east of Feldspar and another at Shorepoint. "
     "PALA has to hold the city. After the third wave a hive surfaces offshore: sink it to win.")

# Inverno: the Bloom replaces PALA, main hive on the floor of the Red Belt opencut. Nick 12-28 20:48: airbases too far
# from the pit to matter are off (here: more than 50 km away).
SRC = 'source/Cold Front/Cold Front.json'
m = json.load(open(SRC))
strip(m, 'Primeva')
PIT = (-36300, 711, -28750)  # on the mat over the pit lake (units/plugin/PitMat.cs); the lake floor is at 705.6
sites = [PIT, (-37327, 895, -27197), (-29634, 1355, -27806)]
m['buildings'] += hives('Primeva', sites, (-36458, -8680)) + reef('Primeva', -42396, 15900, 150)
# the usual places of these two, 460 m to either side of the hive, are inside the rock of the pit wall
for b in m['buildings']:
    if b['UniqueName'] == 'Bloom Hive 1 Spire': b['globalPosition'].update(x=-36330.0, z=-28350.0)
    if b['UniqueName'] == 'Bloom Hive 1 Vents': b['globalPosition'].update(x=-36180.0, z=-28480.0)
for a in m['airbases']:
    if math.hypot(a['Center']['x'] - PIT[0], a['Center']['z'] - PIT[2]) > 50000: a['Disabled'] = True
bloom_side(m, 'Primeva', 'Boscali')
objectives(m, 'Boscali', "Something came up out of the Red Belt opencut. It is spreading north from the pit.", True, *weather(m, 'Boscali', 3, 1900.0, 1400.0))  # the pit rim and the hills around it reach 1300 m
# Nick 12-28 21:02: an objective on the pit itself. It shows from the start; the win needs both the pit hive and the offshore hive.
PITU = ['Bloom Hive 1']
m['objectives'].append({"Type": "DestroyUnits", "UniqueName": "Destroy the pit hive", "Faction": "Boscali", "DisplayName": "Destroy the hive in the Red Belt pit",
                        "Hidden": False, "Outcomes": ["msg pit"], "completeOrder": "CompleteAll", "completeSomePercent": 0.5, "targetUnits": PITU})
m['outcomes'].append({"Type": "ShowMessage", "UniqueName": "msg pit", "Message": "The hive in the pit is dead. Whatever is left out there still has to be cleared.", "PlaySound": True, "ObjectiveFactionOnly": False})
next(o for o in m['outcomes'] if o['UniqueName'] == 'start')['objectivesToStart'].append('Destroy the pit hive')
sink = next(o for o in m['objectives'] if o['UniqueName'] == 'Sink the offshore hive')
sink['targetUnits'] = PITU + sink['targetUnits']; sink['DisplayName'] = 'Destroy the offshore hive and the pit hive'

save(m, '[BLOOM] Inverno Mining Pit Containment',
     "Inverno, Cold Front's map. The Bloom has broken out of the mining pit at Red Belt Opencut. "
     "Boscali holds the north. Destroy the hive in the pit. After the third wave a second hive surfaces in the fjord. Both have to die to win.")
