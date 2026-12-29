# The new units on the From Bad to Worse map: a Spewer and two Tuskers by the main hive, a Warbell by the offshore hive with a patrol
# boat sent at it, Riptail packs from the second wave and the Dreadmaw with the second wave. Run in this folder.
import json, copy, os
src = '../../swarm/missions/[BLOOM] From Bad to Worse/[BLOOM] From Bad to Worse.json'
m = json.load(open(src))
hive = [b for b in m['buildings'] if b['UniqueName'] == 'Bloom Hive 1'][0]
reef = [b for b in m['buildings'] if b['UniqueName'] == 'Offshore Hive'][0]
pt = hive['factoryOptions']['productionType']
pt = pt.replace('swarm=10000/15000/20000', 'swarm=3000/4000/6000').replace('swarmfirst=0', 'swarmfirst=20')
hive['factoryOptions']['productionType'] = pt + ',swarmboss=Dreadmaw@2,swarmriptail=1/2/2'
bloom = hive['faction']
v0 = m['vehicles'][0]
def veh(kind, name, dx, dz, base=hive):
    v = copy.deepcopy(v0); v.update(type=kind, faction=bloom, UniqueName=name, holdPosition=False, skill=0.9, waypoints=[])
    v['globalPosition'] = {'x': base['globalPosition']['x'] + dx, 'y': base['globalPosition']['y'] + 2, 'z': base['globalPosition']['z'] + dz}
    v['rotation'] = {'x': 0.0, 'y': 0.0, 'z': 0.0, 'w': 1.0}
    return v
m['vehicles'] += [veh('Bloom_Spewer', 'Test Spewer', -600, 200), veh('Bloom_Tusker', 'Test Tusker 1', -250, 300), veh('Bloom_Tusker', 'Test Tusker 2', -400, 450)]
s0 = [s for s in m['ships'] if s['type'] == 'PatrolBoat1'][0]
w = copy.deepcopy(s0); w.update(type='Bloom_Warbell', faction=bloom, UniqueName='Test Warbell', holdPosition=False, waypoints=[])
w['globalPosition'] = {'x': reef['globalPosition']['x'] - 900, 'y': 0.0, 'z': reef['globalPosition']['z'] + 400}
m['ships'].append(w)
b = copy.deepcopy(s0); b.update(UniqueName='Test Boat To Warbell', holdPosition=False, waypoints=[{'position': {'x': w['globalPosition']['x'], 'y': 0.0, 'z': w['globalPosition']['z']}, 'objective': 'Unit Spawn'}])
b['globalPosition'] = {'x': w['globalPosition']['x'] - 2500, 'y': 0.0, 'z': w['globalPosition']['z']}
m['ships'].append(b)
m['missionSettings']['description'] = 'Test of the new Bloom units: Spewer, Tuskers, Warbell, Riptails from the sea and the Dreadmaw with wave 2.'
json.dump(m, open('[BLOOM] Test - New Units Spectator.json', 'w'), indent=1)
print('ok', bloom, pt[:80])
