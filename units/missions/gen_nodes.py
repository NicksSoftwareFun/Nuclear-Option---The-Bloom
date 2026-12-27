# Test missions for the Bloom Waves / Bloom Status nodes and for the mortar and the acid sprayer. Run in this folder.
import json, copy, math
w=json.load(open('TEST - The Bloom Warren Spectator.json'))
P=lambda x,z,y=19.9: dict(x=float(x),y=float(y),z=float(z)); rot=lambda d: dict(x=0.0,y=math.sin(math.radians(d)/2),z=0.0,w=math.cos(math.radians(d)/2))
KIND=dict(started=0,beaten=1,all=2,killed=3,alive=4)
score=lambda kind,n: float((8388608+KIND[kind]*131072+n)*2**60)                       # see Question in plugin/Nodes.cs
def status(name,text,kind,n,out,side='Boscali'): return dict(Type='FactionScore',UniqueName=name,Faction=side,DisplayName=text,Hidden=False,Outcomes=out,score=score(kind,n))
def waves(name,orders,units=()): return dict(Type='ModifyFactory',UniqueName=name,UnitsToModify=list(units),productionType=dict(IsOverride=False,Value='bloom:'+orders),productionTime=dict(IsOverride=False,Value=900.0),productionChangeType='Set')
wait=lambda name,s,out: dict(Type='WaitSeconds',UniqueName=name,Faction='',DisplayName=name,Hidden=True,Outcomes=out,seconds=float(s))
begin=lambda name,l: dict(Type='StartObjective',UniqueName=name,objectivesToStart=l)
head=dict(Type='None',UniqueName='Mission Start',Faction='',DisplayName='',Hidden=True,Outcomes=['start']); win=dict(Type='EndGame',UniqueName='end win',endType='Victory',endDelay=8.0)
def save(m,name,text): m['missionSettings']['description']=text; json.dump(m,open(name+'.json','w'),indent=1)

# 1. nothing comes out until a node says so, wave 2 sends an extra pack from the hive, twelve kills stop it all, and the last animal ends the mission
n=copy.deepcopy(w); n['buildings']=[b for b in n['buildings'] if b['type']!='Bloom_Rookery']
for b in n['buildings']: b['factoryOptions']['productionType']='bloom:hold=1,wave=20,first=0,every=300,alive=40,mix=0'
for f in n['factions']: f['supplies']=[]
base=[v for v in n['vehicles'] if v['type']=='MBT1'][0]
for i in range(6): v=copy.deepcopy(base); v.update(UniqueName=f'BDF Tank extra {i+1}',globalPosition=P(31800-40*(i%2),-36480+90*i,21.5)); n['vehicles'].append(v)
n['objectives']=[head,wait('Calm',20,['open']),status('Second wave','Hold until the second wave','started',2,['extra']),status('First wave gone','Beat the first wave','beaten',1,['calmer']),status('Twelve kills','Kill twelve Bloom','killed',12,['close','last']),status('The end','Kill what is left','all',0,['end win'])]
n['outcomes']=[begin('start',['Calm','Second wave','First wave gone','Twelve kills']),waves('open','do=start,wave=4,every=35'),waves('extra','do=now',['Main hive']),waves('calmer','do=set,wave=3'),waves('close','do=stop'),begin('last',['The end']),win]
save(n,'TEST - The Bloom Nodes Spectator','Mission nodes start, change and stop the waves of a warren and a hive.')

# 2. the same nodes without anything of the mod in the mission, to be opened in a game that has no mods
s=copy.deepcopy(n); s['buildings']=[]; s['scenery']=[]
for o in s['outcomes']:
    if o['Type']=='ModifyFactory': o['UnitsToModify']=[]
s['objectives'].append(dict(wait('Done',40,['end win']),Faction='Boscali'))   # the game ends a mission only for a side; s['outcomes'][0]['objectivesToStart'].append('Done')
save(s,'TEST - Bloom Nodes Without The Mod','Nodes of the mod in a game without it: the mission has to load and end in victory after 40 seconds.')

# 3. the mortar reef and two acid sprayers against a parked battery, a column, jets and cruise missiles
a=copy.deepcopy(w); mk=lambda t,name,x,z,h,o='': dict(copy.deepcopy(w['buildings'][0]),type=t,UniqueName=name,globalPosition=P(x,z),rotation=rot(h),factoryOptions=dict(productionType=o,productionTime=0.0))
a['buildings']=[mk('Bloom_Mortar','Mortar Reef',36000,-36250,270,'bloom:hold=0,first=10,every=25,shots=5,range=8'),mk('Bloom_AcidSprayer','Acid Sprayer 1',35740,-36100,270),mk('Bloom_AcidSprayer','Acid Sprayer 2',35740,-36400,270)]
for v in a['vehicles']: v['holdPosition']=True   # 4 km away, out of reach of the tank guns; the hill further west would bury them
for f in a['factions']: f['supplies']=[]
a['aircraft']=[v for v in a['aircraft'] if v['UniqueName'] in ('BDF Brawler 3','BDF Fighter 2')]   # two jets, so that the reef lives long enough to fire several times
goal=[b['UniqueName'] for b in a['buildings']]
a['objectives']=[head,dict(Type='DestroyUnits',UniqueName='Break the reef',Faction='Boscali',DisplayName='Destroy the mortar reef and the sprayers',Hidden=False,Outcomes=['end win'],completeOrder='CompleteAll',completeSomePercent=.5,targetUnits=goal)]
a['outcomes']=[begin('start',['Break the reef']),win]
save(a,'TEST - The Bloom Mortar Spectator','A mortar reef shells a parked battery while two acid sprayers defend it against jets and missiles.')

# 4. spore polyps along the way of ten jets that carry only guns and air to air missiles, to see missile Skates against flares
k=json.load(open('TEST - The Bloom Missile Skate Spectator.json'))
polyp=[b for b in k['buildings'] if b['type']=='Bloom_SporePolyp'][0]; hive=[b for b in k['buildings'] if b['type']=='Bloom_Hive'][0]
k['buildings']=[hive]
for i in range(12): b=copy.deepcopy(polyp); b.update(UniqueName=f'Spore Polyp {i+1}',globalPosition=P(31600+150*i,-36270+(700 if i%2 else -500)+90*(i%3))); k['buildings'].append(b)
jets=[v for v in k['aircraft'] if v['type'] in ('CAS1','SmallFighter1')]; k['aircraft']=[]; k['vehicles']=[]
for i,v in enumerate(jets):
    v['UniqueName']=f'BDF Jet {i+1}'; v['globalPosition']=P(27000-1500*i,-36270+(900 if i%2 else -900),900+120*i)   # far apart, they flew into each other before
    for w_ in v['savedLoadout']['Selected']:
        if not w_['Key'].startswith(('gun','AAM')): w_['Key']=''
    k['aircraft'].append(v)
for f in k['factions']: f['supplies']=[]
save(k,'TEST - The Bloom Skate Flares Spectator','Ten jets without bombs meet twelve spore polyps, which throw missile Skates.')
