# The seven large reefs stood in the sea after the old colony missions were spread out: back onto the plain, and out of the missile Skate test.
import json, copy
BIG={'Bloom_Nest','Bloom_ReefMaw','Bloom_CoralSpire','Bloom_ReefNursery','Bloom_AcidWell','Bloom_SmokerVents','Bloom_SeaFan'}
for n in ('[BLOOM] Test - Colony Assault','[BLOOM] Test - Colony Assault Spectator'):
    m=json.load(open(n+'.json'))
    for b in m['buildings']:
        if b['type'] in BIG and b['globalPosition']['x']>39000: b['globalPosition']['x']-=6200
    json.dump(m,open(n+'.json','w'),indent=1)
n='[BLOOM] Test - Missile Skate Spectator'; m=json.load(open(n+'.json'))
m['buildings']=[b for b in m['buildings'] if b['type'] not in BIG and b['type']!='Bloom_ReefSporeColony']
jets=[a for a in m['aircraft'] if a['type']!='AttackHelo1']; m['aircraft']=[a for a in m['aircraft'] if not a['UniqueName'].startswith('BDF Late')]
for i in range(5):
    a=copy.deepcopy(jets[i%len(jets)]); a['UniqueName']=f'BDF Late {i+1}'; a['globalPosition']=dict(x=15000.0-3500*i,y=1500.0+200*i,z=-36900.0+350*i); m['aircraft'].append(a)
json.dump(m,open(n+'.json','w'),indent=1); print(len(m['buildings']),len(m['aircraft']))
