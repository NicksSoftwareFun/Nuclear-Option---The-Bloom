# Boscali, Primeva and the Bloom, each against the other two. Run in this folder.
import json, copy, math
P=lambda x,z,y=21.5: dict(x=float(x),y=float(y),z=float(z)); rot=lambda d: dict(x=0.0,y=math.sin(math.radians(d)/2),z=0.0,w=math.cos(math.radians(d)/2))
SIDE='The Bloom'
def third(m):
    # moves every Bloom unit from Primeva to its own side, with the creature supplies
    pala=[f for f in m['factions'] if f['factionName']=='Primeva'][0]
    side=copy.deepcopy(pala); side.update(factionName=SIDE,preventJoin=True); pala['supplies']=[]
    m['factions'].append(side)
    for k in ('vehicles','buildings','ships','aircraft'):
        for u in m[k]:
            if u['type'].startswith('Bloom_'): u['faction']=SIDE
def save(m,name,text): m['missionSettings']['description']=text; json.dump(m,open(name+'.json','w'),indent=1)

w=json.load(open('[BLOOM] Test - Warren Spectator.json')); third(w)
tank=[v for v in w['vehicles'] if v['type']=='MBT1'][0]
# Primeva comes from the other end, the Bloom sit in the middle, and a small group of each army faces the other north of them
def put(kind,name,x,z,h,side): v=copy.deepcopy(tank); v.update(type=kind,UniqueName=name,globalPosition=P(x,z),rotation=rot(h),faction=side); w['vehicles'].append(v)
for i,k in enumerate(['MBT','MBT','MBT','MBT','AFV8_IFV','AFV8_IFV','AFV8_APC','AFV8_APC']): put(k,f'PALA {k} {i+1}',34150+70*(i//4),-36420+125*(i%4),270,'Primeva')
for i in range(3): put('MBT1',f'BDF North {i+1}',32450,-34700+60*i,90,'Boscali'); put('MBT',f'PALA North {i+1}',33650,-34700+60*i,270,'Primeva')
# four more waves of each army drive up later, 80 seconds apart
start=next(o for o in w['outcomes'] if o['UniqueName']=='start')
for n in range(1,5):
    new=[]
    for i in range(6):
        for kind,name,x,h,side in (('MBT1' if i<4 else 'Linebreaker_IFV',f'BDF Wave {n} {i+1}',31150-60*(i//3),90,'Boscali'),('MBT' if i<4 else 'AFV8_IFV',f'PALA Wave {n} {i+1}',34850+60*(i//3),270,'Primeva')): put(kind,name,x,-36500+130*(i%3),h,side); new.append(name)
    w['objectives'].append(dict(Type='WaitSeconds',UniqueName=f'Wave {n}',Faction='',DisplayName=f'Wave {n}',Hidden=True,Outcomes=[f'spawn wave {n}'],seconds=80.0*n)); w['outcomes'].append(dict(Type='SpawnUnit',UniqueName=f'spawn wave {n}',UnitsToSpawn=new)); start['objectivesToStart'].append(f'Wave {n}')
for v in w['vehicles']: v['holdPosition']=False
jets=[a for a in w['aircraft'] if a['type']=='CAS1']
for i,a in enumerate(jets): b=copy.deepcopy(a); b.update(UniqueName=f'PALA Brawler {i+1}',faction='Primeva',globalPosition=P(41500+2500*i,-36600+350*i,900+150*i),rotation=rot(270)); w['aircraft'].append(b)
save(w,'[BLOOM] Test - Three Way Spectator','Boscali from the west, Primeva from the east, the Bloom in between, everyone against everyone.')

# the same as a mission to fly: the colony assault with a Primeva column coming down from the north against both
c=json.load(open('[BLOOM] Test - Colony Assault.json')); third(c)
tank=[v for v in c['vehicles'] if v['type']=='MBT1'][0]
for i,k in enumerate(['MBT','MBT','MBT','AFV8_IFV','AFV8_IFV','SPAAG2']):
    v=copy.deepcopy(tank); v.update(type=k,UniqueName=f'PALA {k} {i+1}',globalPosition=P(32500+110*(i%3),-34500+90*(i//3)),rotation=rot(180),faction='Primeva',holdPosition=False); c['vehicles'].append(v)
heli=[a for a in c['aircraft'] if a['UniqueName']=='BDF Chicane 2'][0]
v=copy.deepcopy(heli); v.update(UniqueName='PALA Chicane 1',globalPosition=P(32600,-31500,heli['globalPosition']['y']),rotation=rot(180),faction='Primeva'); c['aircraft'].append(v)
for o in c['objectives']:
    if o['Faction']=='Primeva': o['Faction']=SIDE
save(c,'[BLOOM] Test - Three Way Battle','You fly for Boscali. Primeva comes from the north, the Bloom hold the colony in the east, and all three fight each other.')
