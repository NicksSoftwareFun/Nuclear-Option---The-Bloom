# Two Brawlers over the Sandrift swarm, one with the stock 30 mm pod and one with the anti-swarm pod. Run in this folder.
import json, copy
m=json.load(open('../../swarm/missions/Bloom Playtest - Sandrift Hive Defence/Bloom Playtest - Sandrift Hive Defence.json'))
base=m['aircraft'][0]; m['aircraft']=[]
for i,(name,pod) in enumerate([('Brawler AP','gun_30mm_rotary_pod'),('Brawler HE','Bloom_gun_30mm_rotary_pod_HE')]):
    a=copy.deepcopy(base); a.update(UniqueName=name,playerControlled=False,skill=1.0,startingSpeed=140.0); a['globalPosition']['x']+=400*i; a['globalPosition']['y']=900.0+100*i
    a['savedLoadout']['Selected']=[{"Type":"Empty"},{"Type":"Weapon","Key":pod}]+[{"Type":"Empty"}]*6
    m['aircraft'].append(a)
h=[b for b in m['buildings'] if b['type']=='Bloom_Hive'][0]
h['factoryOptions']['productionType']='bloom:wave=3,first=600,every=600,alive=3,mix=0,swarm=2500/2500/2500,swarmfirst=15,swarmrest=20,swarmmax=200'
m['buildings']=[h]; m['vehicles']=m['vehicles'][:1]
m['missionSettings']['description']='Two Brawlers fire the stock and the anti-swarm 30 mm gun pod into the same swarm.'
json.dump(m,open('TEST - The Bloom Gun Pod Spectator.json','w'),indent=1)
