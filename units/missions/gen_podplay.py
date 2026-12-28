# The Sandrift playtest with the anti-swarm pod already on the player's Brawler. Run in this folder.
import json
m=json.load(open('../../swarm/missions/Bloom Playtest - Sandrift Hive Defence/Bloom Playtest - Sandrift Hive Defence.json'))
w=m['aircraft'][0]['savedLoadout']['Selected']; assert w[1]['Key']=='gun_30mm_rotary_pod'; w[1]['Key']='Bloom_gun_30mm_rotary_pod_HE'
m['missionSettings']['description']='Fly a Brawler with the anti-swarm 30 mm HE gun pod and hold Sandrift Airbase against four waves of 800 to 4000 creatures. Return to base to swap to the stock pod.'
json.dump(m,open('TEST - Bloom HE Gun Pod Playtest.json','w'),indent=1)
