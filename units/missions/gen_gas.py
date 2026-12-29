# AI aircraft with stock Kingpins and PAB-125 racks over the Sandrift swarm: they should take off with the gas versions. Run in this folder.
import json, copy
m=json.load(open('../../swarm/missions/Bloom Playtest - Sandrift Hive Defence/Bloom Playtest - Sandrift Hive Defence.json'))
base=m['aircraft'][0]; m['aircraft']=[]
W=lambda k: {"Type":"Weapon","Key":k} if k else {"Type":"Empty"}
P4,P12='Rocket2_4Pod','Rocket2_4Podx3'
crew=[('Brawler Kingpin','CAS1',[None,None,P4,P4,P12,P4,P4,P4]),
      ('Brawler PAB','CAS1',[None,None,'bomb_125_double','bomb_125_triple','bomb_125_triple','bomb_125_triple','bomb_125_double','bomb_125_double']),
      ('Cricket Mixed','COIN',[None,None,P4,'bomb_125_double','bomb_125_single','bomb_125_single']),
      ('Compass PAB','trainer',['bomb_125_internalx4','bomb_125_triple','bomb_125_double','bomb_125_double'])]
for i,(name,kind,racks) in enumerate(crew):
    a=copy.deepcopy(base); a.update(type=kind,UniqueName=name,playerControlled=False,skill=1.0,startingSpeed=110.0); a['globalPosition']['x']+=400*i; a['globalPosition']['y']=900.0+100*i
    a['savedLoadout']['Selected']=[W(k) for k in racks]
    m['aircraft'].append(a)
h=[b for b in m['buildings'] if b['type']=='Bloom_Hive'][0]
h['factoryOptions']['productionType']='bloom:wave=3,first=30,every=90,alive=12,mix=0,swarm=1500/1500/1500,swarmfirst=15,swarmrest=20,swarmmax=200'
m['missionSettings']['description']='AI aircraft carry gas Kingpins and PAB-125 against the Bloom.'
json.dump(m,open('[BLOOM] Test - Gas Spectator.json','w'),indent=1)
# the same place for a player's Brawler with both weapons
p=json.load(open('[BLOOM] HE Gun Pod Test.json'))
p['aircraft'][0]['savedLoadout']['Selected']=[W('gun_ammo_35mm_720'),W('Bloom_gun_30mm_rotary_pod_HE'),W('Bloom_Rocket2_4Pod_GAS'),W('Bloom_Rocket2_4Pod_GAS'),W('Bloom_Rocket2_4Podx3_GAS'),W('Bloom_bomb_125_triple_GAS'),W('Bloom_bomb_125_double_GAS'),W('Bloom_bomb_125_double_GAS')]
p['missionSettings']['description']='Fly a Brawler with gas Kingpins and gas PAB-125 bombs and hold Sandrift Airbase against four waves of 800 to 4000 creatures.'
json.dump(p,open('[BLOOM] Gas Weapons Test.json','w'),indent=1)
