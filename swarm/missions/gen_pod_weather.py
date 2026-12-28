# The gun pod test comes from units/missions. This gives it the same weather as the other [BLOOM] missions.
import json, os
from bloom_offshore import weather
N = '[BLOOM] HE Gun Pod Test'
m = json.load(open(f'../../units/missions/{N}.json', encoding='utf-8-sig'))
o, r = weather(m, 'Boscali')
m['objectives'] += o
m['outcomes'] += r
next(x for x in m['outcomes'] if x['UniqueName'] == 'start')['objectivesToStart'].append('Storm')
os.makedirs(N, exist_ok=True)
json.dump(m, open(f'{N}/{N}.json', 'w'), indent=1)
