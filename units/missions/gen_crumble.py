# Test mission: one of every Bloom building on open desert, each brought down in front of the film camera (Demolish in probe/Film.cs). Run in this folder.
import json, copy, math
m=json.load(open('TEST - The Bloom Great Colony Spectator.json')); g=json.load(open('TEST - The Bloom Reef Fleet Spectator.json')); base=copy.deepcopy(m['buildings'][0])
rot=lambda d: dict(x=0.0,y=math.sin(math.radians(d)/2),z=0.0,w=math.cos(math.radians(d)/2)); n=0
m['buildings']=[]; m['scenery']=[]; m['aircraft']=[]
def put(t,name,x,z,h=270,y=19.9):
    global n; n+=1; b=copy.deepcopy(base); b.update(type='Bloom_'+t,UniqueName=f'{n:02d} {name}',globalPosition=dict(x=float(x),y=y,z=float(z)),rotation=rot(h)); b['factoryOptions']=dict(productionType='bloom:hold=1',productionTime=0.0); m['buildings'].append(b)
big='Nest|Warren piecewise|CoralSpire|ReefMaw close|Rookery|Mortar close|AcidWell|ReefNursery close|SmokerVents|SeaFan|Warren close|Nest close'.split('|')
for i,s in enumerate(big): put(s.split()[0],s,32480+(i%4)*560,-36880+(i//4)*560)
X,Z=31700,-36500
put('Hive','Hive',X,Z); put('SpitterPolyp','SpitterPolyp',X,Z+220); put('SporePolyp','SporePolyp',X,Z+420); put('AcidSprayer','AcidSprayer',X,Z+620); put('ReefWallA','ReefWallA',X,Z+860); put('ReefWallB','ReefWallB',X,Z+1100)
for i,s in enumerate(['Reef','ReefSpawner','ReefSporeColony','ReefHarvester']): put(s,s,40900 if i==0 else 39700,-37000 if i==0 else -36900+i*400,270,0.0)
sc=json.load(open('TEST - Bloom Colony Assault Spectator.json'))['scenery']; k=0
for s in sc:                                                                          # corals around the hive
    if not s['type'].startswith('Bloom_') or k>=24: continue
    a=k*2.4; r=48+k*2.2; c=copy.deepcopy(s); c.update(UniqueName=f'coral {k}',globalPosition=dict(x=X+r*math.cos(a),y=19.9,z=Z+r*math.sin(a))); m['scenery'].append(c); k+=1
for i,v in enumerate(m['vehicles']): v['globalPosition'].update(x=27000.0-40*i,z=-36000.0); v['holdPosition']=True
m['objectives']=[dict(Type='None',UniqueName='Mission Start',Faction='',DisplayName='',Hidden=True,Outcomes=[])]; m['outcomes']=[]
for f in m['factions']: f['supplies']=[]; f['AIAircraftLimit']=0
m['missionSettings']['description']='Every Bloom building falls, one after another.'
json.dump(m,open('TEST - The Bloom Crumble Spectator.json','w'),indent=1); print(n,k)
