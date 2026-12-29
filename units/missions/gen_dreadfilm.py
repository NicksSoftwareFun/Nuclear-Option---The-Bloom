# Film mission for the Dreadmaw: it starts 350 m from a tank group on From Bad to Worse and both sides drive at each other.
# The hive's first crowd wave waits 10 minutes so the fight stays clear for the camera. Run in this folder.
import json, copy
src = '../../swarm/missions/[BLOOM] From Bad to Worse/[BLOOM] From Bad to Worse.json'
m = json.load(open(src))
hive = [b for b in m['buildings'] if b['UniqueName'] == 'Bloom Hive 1'][0]
pt = hive['factoryOptions']['productionType']
pt = pt.replace('swarm=10000/15000/20000', 'swarm=500/500/500').replace('swarmfirst=0', 'swarmfirst=600')
hive['factoryOptions']['productionType'] = pt
bloom = hive['faction']
tanks = [v for v in m['vehicles'] if v['UniqueName'] in ('MBT1', 'MBT1_1', 'MBT1_2', 'MBT1_3')]
c = tanks[0]['globalPosition']
d = copy.deepcopy(tanks[0]); d.update(type='Bloom_Dreadmaw', faction=bloom, UniqueName='Film Dreadmaw', holdPosition=False, skill=1.0,
    waypoints=[{'position': dict(c), 'objective': 'Unit Spawn'}])
d['globalPosition'] = {'x': c['x'] + 350, 'y': c['y'] + 4, 'z': c['z']}
d['rotation'] = {'x': 0.0, 'y': -0.7071, 'z': 0.0, 'w': 0.7071}
m['vehicles'].append(d)
ifv = [v for v in m['vehicles'] if v['type'] == 'Linebreaker_IFV'][0]
for i in range(4):
    v = copy.deepcopy(ifv); v['UniqueName'] = f'Film IFV {i}'
    v['globalPosition'] = {'x': c['x'] - 30, 'y': c['y'], 'z': c['z'] + 25 * (i - 1.5)}
    m['vehicles'].append(v)
for v in tanks + m['vehicles'][-4:]:
    v['holdPosition'] = False
    v['waypoints'] = [{'position': dict(d['globalPosition']), 'objective': 'Unit Spawn'}]
m['missionSettings']['description'] = 'Film: the Dreadmaw against a tank and IFV group.'
json.dump(m, open('[BLOOM] Test - Dreadmaw Film.json', 'w'), indent=1)
print('ok', c)
