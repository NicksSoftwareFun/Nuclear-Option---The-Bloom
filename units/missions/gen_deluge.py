# The Bloom version of the stock mission "17. Deluge": the valley under Baftan Dam (Inverno) is full of Bloom and Boscali blows its own dam.
# Needs /tmp/fl/g.npy and /tmp/fl/f.npz (10 m ground grid and the time at which the flood is 2 and 10 m deep), made from units/reference/deluge.
import json, copy, math, random, sys
import numpy as np
R='/home/user/nuclear-option---the-bloom/units/'; col=json.load(open(R+'missions/TEST - The Bloom Warren Spectator.json')); src=json.load(open(R+'reference/deluge/Deluge.json'))
g=np.load('/tmp/fl/g.npy'); f=np.load('/tmp/fl/f.npz'); t10=f['t10']; top=f['top']; S=10
I=lambda x,z:(int(round((z+12000)/S)),int(round((x+45000)/S))); H=lambda x,z: float(g[I(x,z)])
P=lambda x,z,up=0.: dict(x=float(x),y=H(x,z)+up,z=float(z)); rot=lambda a: dict(x=0.,y=math.sin(math.radians(a)/2),z=0.,w=math.cos(math.radians(a)/2)); o=dict(IsOverride=False,Value=0.0)
rnd=random.Random(11); gy,gx=np.gradient(g,S); slope=np.degrees(np.arctan(np.hypot(gx,gy)))
A=np.array([-24700.,-6830.]); B=np.array([-28500.,-3680.]); u=(B-A)/np.linalg.norm(B-A); n=np.array([-u[1],u[0]]); L=np.linalg.norm(B-A)
def disc(x,z,r):
    i,j=I(x,z); k=int(r//S); yy,xx=np.mgrid[-k:k+1,-k:k+1]; m=xx*xx+yy*yy<=k*k; s=(slice(i-k,i+k+1),slice(j-k,j+k+1)); return (t10[s]<300)[m].mean(),slope[s][m].mean(),top[i,j]-g[i,j]
# large reefs: as many as fit on the flooded ground, 530 m apart
cand=[]
for a in np.arange(650,L,40):
    for b in np.arange(-900,901,40):
        x,z=A+u*a+n*b; wet,sl,deep=disc(x,z,230)
        if wet>.8 and deep>13: cand.append((round(wet*10)+(-sl/6)-a/900,a,b,x,z,deep))
reefs=[]
kinds=['Bloom_SmokerVents','Bloom_CoralSpire','Bloom_ReefMaw','Bloom_Warren','Bloom_Nest','Bloom_SeaFan','Bloom_Rookery','Bloom_AcidWell','Bloom_ReefNursery']
for s,a,b,x,z,deep in sorted(cand,key=lambda c:(c[1]//270,-c[0])):
    if all(math.hypot(x-r[0],z-r[1])>=530 for r in reefs): reefs.append((x,z,deep,a))
d={k:copy.deepcopy(col[k]) for k in col}; d['MapKey']=src['MapKey']; d['JsonVersion']=src['JsonVersion']; d['airbases']=src['airbases'][:2]
for k in ('aircraft','vehicles','buildings','scenery','missiles','ships','containers','pilots'): d[k]=[]
down=math.degrees(math.atan2(u[0],u[1]))
def building(t,name,x,z,h,opts='',scenery=False):
    b=dict(type=t,faction='' if scenery else 'Primeva',UniqueName=name,globalPosition=P(x,z),rotation=rot(h),CaptureStrength=dict(o),CaptureDefense=dict(o))
    if scenery: b['indestructible']=False
    else: b.update(capturable=False,factoryOptions=dict(productionType=opts,productionTime=0.))
    d['scenery' if scenery else 'buildings'].append(b)
opt={'Bloom_Warren':'bloom:wave=8,first=20,every=60,alive=40,mix=1','Bloom_Nest':'bloom:wave=5,first=25,every=60,alive=25,mix=2','Bloom_Rookery':'bloom:wave=4,first=15,every=45,alive=12,mix=1'}
for i,(x,z,deep,a) in enumerate(reefs):
    k=kinds[i%len(kinds)]; building(k,f'{k[6:]} {i//len(kinds)+1}',x,z,down+rnd.choice([0,0,180,90,-90])+rnd.uniform(-20,20),opt.get(k,'') if i<9 else '')
used=[(x,z,235) for x,z,_,_ in reefs]
def free(r,wet=.95,steep=16,lo=350,hi=None,tries=4000,wide=850):
    for _ in range(tries):
        a=rnd.uniform(lo,hi or L); b=rnd.uniform(-wide,wide); x,z=A+u*a+n*b
        i,j=I(x,z)
        if t10[i,j]>300 or slope[i,j]>steep or any(math.hypot(x-p,z-q)<r+s for p,q,s in used): continue
        used.append((x,z,r)); return x,z
mid=A+u*L*.5; best=min(((math.hypot(x-mid[0],z-mid[1]),x,z) for x,z in (free(40) or (0,0) for _ in range(60)))); hx,hz=best[1:]; used=[q for q in used if q[2]!=40]+[(hx,hz,60)]
line=[*(A+u*300),*(A+u*(L-100))]
building('Bloom_Hive','Great hive',hx,hz,down,'bloom:wave=6,first=20,every=60,alive=20,mix=2,swarmstart=5000,swarmline='+'/'.join(str(round(v)) for v in line)+',swarmspread=480,swarmhold=150')
used=[(x,z,150) if r==235 else (x,z,r) for x,z,r in used]
for i in range(26):
    p=free(16)
    if p: building('Bloom_SpitterPolyp' if i%2 else 'Bloom_SporePolyp',f'Polyp {i+1}',*p,rnd.uniform(0,360))
corals='RockSlab RockTooth RockPile BrainCoral StagCoral TableCoral TubeSponge SmallFan EggNest WormTubes CoralSpike Whips'.split()
for i in range(150):
    p=free(14)
    if p: building('Bloom_'+corals[i%12],f'{corals[i%12]} {i//12+1}',*p,rnd.uniform(0,360),scenery=True)
base=copy.deepcopy(col['vehicles'][0])
def vehicle(t,name,x,z,h,side='Primeva'): v=copy.deepcopy(base); v.update(type=t,faction=side,UniqueName=name,globalPosition=P(x,z,1.5),rotation=rot(h),holdPosition=True); d['vehicles'].append(v)
for t,c,r in (('Bloom_Matron',10,18),('Bloom_Ironback',14,14),('Bloom_Plower',12,12),('Bloom_Lobber',20,9),('Bloom_Skitter',40,7)):
    for i in range(c):
        p=free(r)
        if p: vehicle(t,f'{t[6:]} {i+1}',*p,rnd.uniform(0,360))
# Boscali holds dry ledges above the valley, in sight of the hive
posts=[]
cells=[]
for a in np.arange(700,L+300,20):
    for b in np.arange(-2200,2201,20):
        x,z=A+u*a+n*b; i,j=I(x,z)
        if t10[i,j]<1e8 or slope[i-1:i+2,j-1:j+2].max()>22: continue
        up=g[i,j]-top[i,j]
        if not 6<up<260: continue
        e=g[i,j]+3; seen=0
        for rx,rz,_,_ in reefs:
            q=np.linspace(.05,.95,40); hh=[H(x+(rx-x)*k,z+(rz-z)*k) for k in q]
            if all(e+(H(rx,rz)+35-e)*k>v for k,v in zip(q,hh)): seen+=1
        cells.append((seen,x,z,up))
spots=[]
for seen,x,z,up in sorted(cells,key=lambda c:-c[0]+c[3]/25):
    if seen>=4 and all(math.hypot(x-p,z-q)>650 for p,q in spots): spots.append((x,z))
    if len(spots)>=5: break
for p,q in spots:
    k=0
    for _,x,z,up in sorted(cells,key=lambda c:math.hypot(c[1]-p,c[2]-q)):
        if k<3 and math.hypot(x-p,z-q)<150 and all(math.hypot(x-v,z-w)>26 for v,w in posts): posts.append((x,z)); k+=1
types=['MBT1','AFV8_IFV','SPAAG1','MBT1','AFV8_IFV','MBT1','SPAAG1']
for i,(x,z) in enumerate(posts):
    rx,rz=min(((r[0],r[1]) for r in reefs),key=lambda r:math.hypot(r[0]-x,r[1]-z)); vehicle(types[i%7],f'BDF {types[i%7]} {i+1}',x,z,math.degrees(math.atan2(rx-x,rz-z)),'Boscali')
# the bombers, the dam (it belongs to the hive's side, so that Boscali's bombers attack it) and two spare bombs, as in the stock mission
dam=copy.deepcopy(next(b for b in src['buildings'] if b['type']=='Dam1')); dam['faction']='Primeva'; d['buildings'].append(dam)
for a in src['aircraft'][:2]: a=copy.deepcopy(a); a['faction']='Boscali'; d['aircraft'].append(a)
d['missiles']=copy.deepcopy(src['missiles'])
d['environment']=dict(timeOfDay=1.5,timeFactor=0.,weatherIntensity=1.,cloudAltitude=900.,cloudRandom=0.,windSpeed=14.,windTurbulence=.8,windHeading=down%360,windRandom=0.,moonPhase=14.)
d['missionSettings']=copy.deepcopy(src['missionSettings']); d['missionSettings'].update(allowRespawn=True,description='The Bloom has filled the valley below Baftan Dam. Nothing on the ground can clear a colony of this size, so Boscali is going to blow its own dam and drown it.')
for x in d['factions']:
    x['AIAircraftLimit']=0
    if x['factionName']=='Primeva': x.update(preventJoin=True,supplies=[dict(UnitType=t,Count=c) for t,c in (('Bloom_Skitter',90),('Bloom_Lobber',20),('Bloom_Ironback',12),('Bloom_Matron',8),('Bloom_GreatSkate',3),('Bloom_Quillback',6))])
D='<MAP_UNIT>++dam1'; big=[b['UniqueName'] for b in d['buildings'] if b['type'] in kinds+['Bloom_Hive']]
W=lambda name,s,out: dict(Type='WaitSeconds',UniqueName=name,Faction='',DisplayName=name,Hidden=True,Outcomes=out,seconds=float(s))
K=lambda name,fac,text,units,out,how='CompleteAll': dict(Type='DestroyUnits',UniqueName=name,Faction=fac,DisplayName=text,Hidden=False,Outcomes=out,completeOrder=how,completeSomePercent=.5,targetUnits=units)
def write(name,bombers,spare,end):
    m=copy.deepcopy(d)
    m['objectives']=[dict(Type='None',UniqueName='Mission Start',Faction='',DisplayName='',Hidden=True,Outcomes=['start']),K('Break the dam','Boscali','Destroy Baftan Dam',[D],['breach','no spare','flood on']),K('Drown the colony','Boscali','Drown the colony',big,['end win'])]
    m['outcomes']=[dict(Type='StartObjective',UniqueName='flood on',objectivesToStart=['Drown the colony']),dict(Type='ShowMessage',UniqueName='breach',**{k:v for k,v in next(q for q in src['outcomes'] if q['UniqueName']=='MessageDamBreak').items() if k not in('Type','UniqueName')}),dict(Type='EndGame',UniqueName='end win',endType='Victory',endDelay=float(end))]
    begin=['Break the dam']
    if bombers: m['objectives'].append(W('Bombers',bombers,['spawn bombers'])); m['outcomes'].append(dict(Type='SpawnUnit',UniqueName='spawn bombers',UnitsToSpawn=[a['UniqueName'] for a in m['aircraft']])); begin.append('Bombers')
    if spare: m['objectives'].append(W('Spare bombs',spare,['spawn bombs'])); m['outcomes'].append(dict(Type='SpawnUnit',UniqueName='spawn bombs',UnitsToSpawn=[a['UniqueName'] for a in m['missiles']])); begin.append('Spare bombs'); m['outcomes'].append(dict(Type='StopOrCompleteObjective',UniqueName='no spare',options='Stop',objectivesToStart=['Spare bombs']))
    else: m['missiles']=[]; m['objectives'][1]['Outcomes'].remove('no spare')
    m['outcomes'].append(dict(Type='StartObjective',UniqueName='start',objectivesToStart=begin))
    if not bombers: m['aircraft'][0].update(playerControlled=True,playerControlledPriority=1)
    json.dump(m,open(R+'missions/'+name+'.json','w'),indent=1)
write('TEST - The Bloom Deluge Spectator',35,100,45); write('TEST - The Bloom Deluge',0,0,20)
import collections
print(len(reefs),'reefs',[(round(a),round(p)) for _,_,p,a in reefs]); print(collections.Counter(b['type'] for b in d['buildings']),len(d['scenery']),collections.Counter(v['type'] for v in d['vehicles'])); print('hive',hx,hz,'line',line,'posts',len(posts),[c[0] for c in sorted(cells,key=lambda c:-c[0])[:5]])
from PIL import Image,ImageDraw
im=Image.open('/tmp/fl/map.png'); q=ImageDraw.Draw(im); X=lambda x,z:((x+32000)/S,(5000-z)/S)
def dot(x,z,r,c): a,b=X(x,z); q.ellipse([a-r,b-r,a+r,b+r],outline=c,fill=None if r>9 else c)
for x,z,_,_ in reefs: dot(x,z,24,(255,60,60))
for b in d['buildings']+d['scenery']+d['vehicles']:
    p=b['globalPosition']; dot(p['x'],p['z'],2 if b['faction']!='Boscali' else 4,(255,220,0) if b['faction']=='Primeva' else (0,255,0) if b['faction']=='Boscali' else (255,120,255))
dot(hx,hz,6,(255,255,255)); im.crop((200,750,900,1350)).resize((1400,1200)).save('/tmp/fl/lay.png')
