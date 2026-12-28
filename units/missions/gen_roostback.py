# Roostbacks on the march under air attack. Run in this folder.
import json, copy, math
P=lambda x,z,y=21.5: dict(x=float(x),y=float(y),z=float(z)); rot=lambda d: dict(x=0.0,y=math.sin(math.radians(d)/2),z=0.0,w=math.cos(math.radians(d)/2))
k=json.load(open('[BLOOM] Test - Missile Skate Spectator.json')); t=json.load(open('[BLOOM] Test - Melee Spectator.json'))
beast=[v for v in t['vehicles'] if v['type']=='Bloom_Plower'][0]
k['buildings']=[b for b in k['buildings'] if b['type']=='Bloom_Hive']; k['buildings'][0]['factoryOptions']['productionType']='bloom:wave=3,first=60,every=90,alive=6,mix=0'
k['vehicles']=[]
def put(d,kind,name,x,z,h,side): v=copy.deepcopy(d); v.update(type=kind,UniqueName=name,globalPosition=P(x,z),rotation=rot(h),faction=side,holdPosition=False); k['vehicles'].append(v)
for i in range(6): put(beast,'Bloom_Roostback',f'Roostback {i+1}',32900-55*(i%3),-36420+110*(i//3)+45*(i%3),270,'Primeva')
for i in range(8): put(beast,'Bloom_Skitter',f'Skitter {i+1}',32680-14*(i%4),-36420+40*i,270,'Primeva')
for a in k['aircraft']: a['globalPosition']['x']+=1500 if a['type']=='AttackHelo1' else 4500
# guns, rockets and air-to-air missiles only: with stand-off weapons the attackers kill all six from outside the Roostback's reach
for a in k['aircraft']:
    for slot in a['savedLoadout']['Selected']:
        if slot['Key'].startswith(('AGM','bomb_glide')): slot['Key']=''
for f in k['factions']: f['supplies']=[]
k['missionSettings']['description']='Roostbacks walk west with their flocks while jets and helicopters attack them with guns and rockets.'
json.dump(k,open('[BLOOM] Test - Roostback Spectator.json','w'),indent=1); print(len(k['vehicles']),[(a['type'],a['globalPosition']) for a in k['aircraft']])
