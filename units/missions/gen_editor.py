import json, copy, math, random
B='/mnt/project-files/raptorswarm/units/unity/Missions/'; col=json.load(open(B+'TEST - The Bloom Colony Spectator.json')); land=json.load(open(B+'TEST - The Bloom Landing.json'))
rot=lambda deg: dict(x=0.0,y=math.sin(math.radians(deg)/2),z=0.0,w=math.cos(math.radians(deg)/2)); P=lambda x,y,z: dict(x=float(x),y=float(y),z=float(z)); o=dict(IsOverride=False,Value=0.0)
E=lambda n,f,t,u,r: dict(Type='DestroyUnits',UniqueName=n,Faction=f,DisplayName=t,Hidden=False,Outcomes=[r],completeOrder='CompleteAll',completeSomePercent=.5,targetUnits=u)
END=[dict(Type='EndGame',UniqueName=n,endType='Victory',endDelay=8.0) for n in ('end win','end lost')]
def flyer(d,t,name,x,y,z,h,mounts,speed,faction='Primeva'):
    a=copy.deepcopy(land['aircraft'][0]); a.update(type=t,faction=faction,UniqueName=name,globalPosition=P(x,y,z),rotation=rot(h),playerControlled=False,startingSpeed=float(speed),skill=.8); a['savedLoadout']=dict(Selected=[dict(Key=k) for k in mounts]); d['aircraft'].append(a); return name
QUIL=['Bloom_Quillback_Spit','Bloom_Quillback_Quills']; SKATE=['Bloom_AcidSacs']
def building(t,name,x,z,h,opts='',y=19.9,scenery=False):
    b=dict(type=t,faction='Primeva',UniqueName=name,globalPosition=P(x,y,z),rotation=rot(h),CaptureStrength=dict(o),CaptureDefense=dict(o))
    if scenery: b['indestructible']=False; b['faction']=''
    else: b.update(capturable=False,factoryOptions=dict(productionType=opts,productionTime=0.0))
    return b

# 1. every Bloom thing an author can place, with settings on the hive, nest and reef
d=copy.deepcopy(col); d['aircraft']=copy.deepcopy(land['aircraft']); X,Z=33150,-36250; rnd=random.Random(5)
d['buildings'].append(building('Bloom_Hive','Main hive',X+150,Z-20,270,'bloom:wave=10,first=15,every=100,alive=24,mix=1'))
for b in d['buildings']:
    if b['type']=='Bloom_Nest': b['factoryOptions']['productionType']='bloom:wave=4,first=40,every=80,alive=8,mix=0'
d['buildings'].append(building('Bloom_Reef','Reef Hurler',40900,-37000,-90,'bloom:throw=45,again=150,count=2,wave=8,every=0,alive=20,mix=0',y=0))
kinds='RockSlab RockTooth RockPile BrainCoral StagCoral TableCoral TubeSponge SmallFan EggNest WormTubes CoralSpike Whips'.split(); used=[(b['globalPosition']['x'],b['globalPosition']['z']) for b in d['buildings']]; n=0
while n<48:
    a=rnd.uniform(0,6.283); r=rnd.uniform(60,190); x,z=X+45+r*math.cos(a),Z+r*math.sin(a)*.8
    if any((x-u)**2+(z-v)**2<20**2 for u,v in used) or (x<X-40 and abs(z-Z)<50): continue
    used.append((x,z)); d['scenery'].append(building('Bloom_'+kinds[n%12],f'{kinds[n%12]} {n//12+1}',x,z,rnd.uniform(0,360),scenery=True)); n+=1
q=[flyer(d,'Bloom_Quillback',f'Quillback {i+1}',X+260+i*60,95,Z-80+i*90,270,QUIL,30) for i in range(2)]; [flyer(d,'Bloom_GreatSkate',f'Great Skate {i+1}',X+5200+i*17000,900+i*150,Z+300+i*500,270,SKATE,150) for i in range(3)]
for f in d['factions']:
    f['AIAircraftLimit']=0
    if f['factionName']=='Primeva': f['supplies']=[dict(UnitType=t,Count=c) for t,c in (('Bloom_Skitter',60),('Bloom_Lobber',8),('Bloom_Ironback',6),('Bloom_Matron',4))]
d['missionSettings']['description']='A Bloom colony has taken root in the desert. Fly a Chicane with a small armoured group and burn it out before the reef off the coast throws more hives ashore.'; d['missionSettings']['allowRespawn']=True
goal=[b['UniqueName'] for b in d['buildings'] if b['type'] in ('Bloom_Hive','Bloom_Nest','Bloom_SpitterPolyp','Bloom_SporePolyp')]
d['objectives']=[dict(Type='None',UniqueName='Mission Start',Faction='',DisplayName='',Hidden=True,Outcomes=['start']),E('Burn out the colony','Boscali','Destroy the hive, the nest and the polyps',goal,'end win'),E('Stop the tanks','Primeva','Stop the tanks',[v['UniqueName'] for v in d['vehicles']],'end lost')]
d['outcomes']=[dict(Type='StartObjective',UniqueName='start',objectivesToStart=['Burn out the colony','Stop the tanks'])]+END
json.dump(d,open(B+'TEST - Bloom Colony Assault.json','w'),indent=1)
w=copy.deepcopy(d); w['aircraft'][0].update(playerControlled=False,UniqueName='BDF Chicane 1'); json.dump(w,open(B+'TEST - Bloom Colony Assault Spectator.json','w'),indent=1)

# 2. flyers against stock tanks, air defence and helicopters
f=copy.deepcopy(col); f['buildings']=[]; f['aircraft']=[]
for v in f['vehicles']: v['holdPosition']=True
def add(t,name,x,z):
    v=copy.deepcopy(f['vehicles'][0]); v.update(type=t,UniqueName=name,globalPosition=P(x,21.5,z)); f['vehicles'].append(v)
add('SPAAG1','BDF SPAAG 1',f['vehicles'][0]['globalPosition']['x']-60,-36300); add('SPAAG1','BDF SPAAG 2',f['vehicles'][0]['globalPosition']['x']-60,-36120)
x0=f['vehicles'][0]['globalPosition']['x']; foes=[flyer(f,'Bloom_Quillback',f'Quillback {i+1}',x0+5200+i*70,140+i*12,-36420+i*120,270,QUIL,45) for i in range(4)]+[flyer(f,'Bloom_GreatSkate',f'Great Skate {i+1}',x0+9000+i*900,1100+i*120,-36300+i*260,270,SKATE,160) for i in range(3)]
for i in range(2): a=copy.deepcopy(land['aircraft'][0]); a.update(UniqueName=f'BDF Chicane {i+1}',playerControlled=False,globalPosition=P(x0-1500,110,-36350+i*200)); f['aircraft'].append(a)
for g in f['factions']: g['supplies']=[]; g['AIAircraftLimit']=0
f['missionSettings']['description']='Quillbacks and Great Skates attack a column of tanks.'
f['objectives']=[d['objectives'][0],E('Kill the flyers','Boscali','Kill the flyers',foes,'end win'),E('Stop the column','Primeva','Stop the column',[v['UniqueName'] for v in f['vehicles']],'end lost')]
f['outcomes']=[dict(Type='StartObjective',UniqueName='start',objectivesToStart=['Kill the flyers','Stop the column'])]+END
json.dump(f,open(B+'TEST - The Bloom Flyers Spectator.json','w'),indent=1); print(len(d['buildings']),len(d['scenery']),len(f['aircraft']),len(f['vehicles']))

# 3. do Quillbacks stay in the air with nobody shooting at them
c=copy.deepcopy(f); c['aircraft']=[a for a in c['aircraft'] if a['type']=='Bloom_Quillback'][:2]+[a for a in c['aircraft'] if a['type']=='AttackHelo1'][:1]
for i,a in enumerate(c['aircraft'][:2]): a['globalPosition']=P(x0+2500,140,-36300+i*120)
c['aircraft'][2]['globalPosition']=P(x0-9000,110,-36300); c['aircraft'][2]['savedLoadout']=dict(Selected=[])
t=copy.deepcopy(f['vehicles'][0]); t.update(type='Truck2-L'); c['vehicles']=[]
for i in range(4): v=copy.deepcopy(t); v.update(UniqueName=f'BDF Truck {i+1}',globalPosition=P(x0,21.5,-36350+i*40)); c['vehicles'].append(v)
c['objectives']=[d['objectives'][0],E('Stop the column','Primeva','Stop the column',[v['UniqueName'] for v in c['vehicles']],'end lost')]; c['outcomes']=[dict(Type='StartObjective',UniqueName='start',objectivesToStart=['Stop the column'])]+END
c['missionSettings']['description']='Two Quillbacks hunt a few trucks.'; json.dump(c,open(B+'TEST - The Bloom Quillback Hunt.json','w'),indent=1)

# 4. the floating reefs at sea: one breeds swimmers, one shoots at aircraft, one only feeds the hives
s=json.load(open(B+'TEST - The Bloom Sea Fight Spectator.json')); s['ships']=[v for v in s['ships'] if v['faction']=='Boscali']
s['buildings']=[building('Bloom_ReefSpawner','Reef Brood',-2000,-4300,180,'bloom:wave=3,first=8,every=70,alive=7,mix=1',y=0),building('Bloom_ReefSporeColony','Reef Spore Colony',-2350,-4550,180,y=0),building('Bloom_ReefHarvester','Reef Harvester',-1650,-4600,180,y=0)]
s['aircraft']=[]
for i in range(2): a=copy.deepcopy(land['aircraft'][0]); a.update(UniqueName=f'BDF Chicane {i+1}',playerControlled=False,globalPosition=P(-2200+i*400,120,-9500),rotation=rot(0)); s['aircraft'].append(a)
reefs=[b['UniqueName'] for b in s['buildings']]; ours=[v['UniqueName'] for v in s['ships']]
for g in s['factions']: g['supplies']=[]; g['AIAircraftLimit']=0
s['objectives']=[d['objectives'][0],E('Sink the reefs','Boscali','Sink the three reefs',reefs,'end win'),E('Sink the ships','Primeva','Sink the ships',ours,'end lost')]; s['outcomes']=[dict(Type='StartObjective',UniqueName='start',objectivesToStart=['Sink the reefs','Sink the ships'])]+END
s['missionSettings']['description']='Three floating reefs drift toward the coast. One hatches Snapjaws and Brine Tyrants, one fires spores at aircraft and one gathers food.'; json.dump(s,open(B+'TEST - The Bloom Reef Fleet Spectator.json','w'),indent=1)
# and into the colony mission, off the coast behind the hurler
for name in ('TEST - Bloom Colony Assault','TEST - Bloom Colony Assault Spectator'):
    w=json.load(open(B+name+'.json')); w['buildings']+=[building('Bloom_ReefSpawner','Reef Brood',39750,-36000,-90,'bloom:wave=2,first=20,every=180,alive=4,mix=0',y=0),building('Bloom_ReefSporeColony','Reef Spore Colony',39700,-36600,-90,y=0),building('Bloom_ReefHarvester','Reef Harvester',40100,-36300,-90,y=0)]; json.dump(w,open(B+name+'.json','w'),indent=1)

# 5. flyers against missiles: SAMs spread out so that one pass of acid cannot end the match
m=copy.deepcopy(f); m['aircraft']=[a for a in m['aircraft'] if a['type']!='Bloom_GreatSkate' or a['UniqueName']=='Great Skate 1']; base=copy.deepcopy(f['vehicles'][0]); m['vehicles']=[]
for i,(t,n,x,z) in enumerate([('AFV8_SAM','BDF SAM 1',0,-36650),('AFV8_SAM','BDF SAM 2',0,-35950),('AFV8_SAM','BDF SAM 3',-700,-36300),('RadarSAM1','BDF Radar 1',-1300,-36250),('SAMTrailer1','BDF Launcher 1',-1300,-36100),('SAMTrailer1','BDF Launcher 2',-1300,-36400),('SPAAG1','BDF SPAAG 1',-250,-36300),('MBT1','BDF Tank 1',100,-36450),('MBT1','BDF Tank 2',100,-36150)]):
    v=copy.deepcopy(base); v.update(type=t,UniqueName=n,globalPosition=P(x0+x,21.5,z),holdPosition=True); m['vehicles'].append(v)
m['objectives']=[d['objectives'][0],E('Kill the flyers','Boscali','Kill the flyers',[a['UniqueName'] for a in m['aircraft'] if a['type'].startswith('Bloom_')],'end win'),E('Stop the column','Primeva','Destroy the air defences',[v['UniqueName'] for v in m['vehicles']],'end lost')]
m['missionSettings']['description']='Quillbacks and a Great Skate attack a missile site.'; json.dump(m,open(B+'TEST - The Bloom Flyers vs SAM Spectator.json','w'),indent=1); print([a['UniqueName'] for a in m['aircraft']])

# 6. missile Skates against helicopters and jets, with a hive that shows every way a Bloom unit appears
k=json.load(open(B+'TEST - Bloom Colony Assault Spectator.json')); k['aircraft']=[]; k['ships']=k.get('ships') or []
k['buildings']=[b for b in k['buildings'] if b['type'] not in ('Bloom_Reef','Bloom_ReefSpawner','Bloom_ReefHarvester')]
for b in k['buildings']:
    if b['type']=='Bloom_Hive': b['factoryOptions']['productionType']='bloom:wave=9,first=12,every=70,alive=24,mix=1'
for i,(x,z) in enumerate([(33300,-36000),(33350,-36500),(33020,-36060)]): k['buildings'].append(building('Bloom_SporePolyp',f'Outer Spore Polyp {i+1}',x,z,270))
def jet(t,n,x,y,z,mounts,speed): a=copy.deepcopy(land['aircraft'][0]); a.update(type=t,UniqueName=n,playerControlled=False,globalPosition=P(x,y,z),rotation=rot(90),startingSpeed=float(speed),skill=.8,savedLoadout=dict(Selected=[dict(Key=m) for m in mounts])); k['aircraft'].append(a)
heli=['turret_30mmHE_750','AGM1_quad_internal','RocketPod1_triple','AAM1_single','AAM1_single']; cas=['gun_ammo_35mm_720','','AGM_heavy_single','AGM1_triple','Rocket2_4Podx3','AGM_heavyx2','AAM3_double','AGM_scanner1_double_compact']
for i in range(2): jet('AttackHelo1',f'BDF Chicane {i+1}',28500,150,-36400+i*300,heli,45)
for i in range(3): jet('CAS1',f'BDF Brawler {i+1}',24500-i*2500,900+i*150,-36600+i*350,cas,190)
for i in range(2): jet('SmallFighter1',f'BDF Fighter {i+1}',21000-i*2500,1600+i*200,-36100-i*400,['gun_20mm_internal_500','bomb_glide1_quad_inernal','AAM2_single_internal','Rocket2_4Pod','Rocket2_4Pod'],230)
k['missionSettings']['description']='Jets and helicopters attack a Bloom colony. Its Spore Polyps throw Skates that follow an aircraft before they strike.'
k['objectives']=[o1 for o1 in k['objectives'] if o1['UniqueName']=='Mission Start']+[E('Burn out the colony','Boscali','Destroy the hive',['Main hive'],'end win')]; k['outcomes']=[dict(Type='StartObjective',UniqueName='start',objectivesToStart=['Burn out the colony'])]+END
for g in k['factions']: g['AIAircraftLimit']=0
json.dump(k,open(B+'TEST - The Bloom Missile Skate Spectator.json','w'),indent=1); print('skate mission',len(k['buildings']),len(k['aircraft']))

# 7. the warren, the rookery and a hive side by side, to watch how everything comes into the world
w=json.load(open(B+'TEST - The Bloom Missile Skate Spectator.json')); w['aircraft']=[]; w['ships']=[]
w['buildings']=[building('Bloom_Warren','Brood Warren',33000,-36250,270,'bloom:wave=20,first=8,every=45,alive=50,mix=1'),building('Bloom_Rookery','Skate Rookery',33250,-36870,270,'bloom:wave=4,first=14,every=60,alive=8,mix=1'),building('Bloom_Hive','Main hive',33000,-35720,270,'bloom:wave=9,first=10,every=60,alive=20,mix=2')]
w['aircraft']=copy.deepcopy([a for a in k['aircraft'] if a['type'] in ('CAS1','SmallFighter1')])
w['objectives']=[x for x in w['objectives'] if x['UniqueName']=='Mission Start']+[E('Destroy the structures','Boscali','Destroy the warren, the rookery and the hive',[b['UniqueName'] for b in w['buildings']],'end win')]; w['outcomes']=[dict(Type='StartObjective',UniqueName='start',objectivesToStart=['Destroy the structures'])]+END
w['missionSettings']['description']='A brood warren, a skate rookery and a hive send out their animals against a tank platoon.'
json.dump(w,open(B+'TEST - The Bloom Warren Spectator.json','w'),indent=1); print('warren mission',len(w['vehicles']))

# 8. close combat: animals start beside lightly armed vehicles
q=json.load(open(B+'TEST - The Bloom Warren Spectator.json')); base=copy.deepcopy(q['vehicles'][0]); q['vehicles']=[]; q['buildings']=[]; q['aircraft']=[]
def beast(t,n,x,z,side='Primeva',h=270): v=copy.deepcopy(base); v.update(type=t,faction=side,UniqueName=n,globalPosition=P(x,21.5,z),rotation=rot(h),holdPosition=side=='Boscali'); q['vehicles'].append(v)
# three separate fights, far enough apart that nobody changes over: a pack around a tank, Plowers against APCs, the big ones against a tank
for i in range(6): beast('Bloom_Skitter',f'Skitter {i+1}',32230+(i%3)*14,-36620+(i//3)*22)
beast('MBT1','BDF Tank 1',32170,-36610,'Boscali',90)
for i in range(3): beast('Bloom_Plower',f'Plower {i+1}',32290,-36270+i*45)
for i,(x,z) in enumerate([(32170,-36280),(32150,-36235),(32165,-36185),(32120,-36260),(32110,-36205)]): beast('AFV8_APC',f'BDF APC {i+1}',x,z,'Boscali',90)
beast('Bloom_Matron','Matron 1',32235,-35880); beast('Bloom_Ironback','Ironback 1',32230,-35840)
beast('MBT1','BDF Tank 2',32170,-35870,'Boscali',90); beast('MBT1','BDF Tank 3',32150,-35835,'Boscali',90)
q['objectives']=[x for x in q['objectives'] if x['UniqueName']=='Mission Start']+[E('Kill the animals','Boscali','Kill the animals',[v['UniqueName'] for v in q['vehicles'] if v['faction']=='Primeva'],'end win'),E('Wreck the convoy','Primeva','Wreck the convoy',[v['UniqueName'] for v in q['vehicles'] if v['faction']=='Boscali'],'end lost')]
q['outcomes']=[dict(Type='StartObjective',UniqueName='start',objectivesToStart=['Kill the animals','Wreck the convoy'])]+END; q['missionSettings']['description']='Land animals attack a parked convoy at close range.'
json.dump(q,open(B+'TEST - The Bloom Melee Spectator.json','w'),indent=1); print('melee mission',len(q['vehicles']))

# 9. every kind of large reef in one colony, 520 m apart, under attack from the air and from a tank platoon
z=json.load(open(B+'TEST - The Bloom Warren Spectator.json')); big=[('Bloom_ReefMaw','Reef Maw',''),('Bloom_Nest','Nest','bloom:wave=10,first=8,every=45,alive=30,mix=1'),('Bloom_CoralSpire','Coral Spire',''),('Bloom_AcidWell','Acid Basins',''),('Bloom_ReefNursery','Reef Nursery',''),('Bloom_SmokerVents','Smoker Ridge',''),('Bloom_SeaFan','Fan Ridge','')]
z['buildings']=[building(t,n,33000+(i//3)*520,-36770+(i%3)*520,270,opts) for i,(t,n,opts) in enumerate(big)]
z['objectives']=[x for x in z['objectives'] if x['UniqueName']=='Mission Start']+[E('Burn out the colony','Boscali','Destroy the nest',['Nest'],'end win')]; z['outcomes']=[dict(Type='StartObjective',UniqueName='start',objectivesToStart=['Burn out the colony'])]+END
z['missionSettings']['description']='A Bloom colony of seven large reefs, attacked by a tank platoon and by jets.'
json.dump(z,open(B+'TEST - The Bloom Great Colony Spectator.json','w'),indent=1); print('colony',len(z['buildings']))

# the older colony missions were laid out for small buildings. Their large reefs move back into a row behind the hive
LARGE=('Bloom_ReefMaw','Bloom_CoralSpire','Bloom_ReefNursery','Bloom_AcidWell','Bloom_SmokerVents','Bloom_SeaFan','Bloom_Nest')
for f in ('TEST - Bloom Colony Assault','TEST - Bloom Colony Assault Spectator','TEST - The Bloom Colony Spectator','TEST - The Bloom Missile Skate Spectator'):
    u=json.load(open(B+f+'.json')); n=0
    hx=max(b['globalPosition']['x'] for b in u['buildings'] if b['type'] not in LARGE)
    for b in u['buildings']:
        if b['type'] in LARGE: b['globalPosition'].update(x=float(hx+330+(n//3)*480),z=float(-36300+(n%3-1)*480)); n+=1
    json.dump(u,open(B+f+'.json','w'),indent=1); print(f,n,'large reefs moved')
