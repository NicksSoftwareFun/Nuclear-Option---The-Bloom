"""Dump the game's built-in mission JSON files (TextAssets in resources.assets).
usage: python extract_missions.py <resources.assets> <outdir>"""
import sys, os, struct, re
d = open(sys.argv[1], 'rb').read(); out = sys.argv[2]; os.makedirs(out, exist_ok=True)
seen = {}
for m in re.finditer(rb'\{\s*"JsonVersion"', d):
    s = m.start(); n = struct.unpack_from('<I', d, s-4)[0]
    body = d[s:s+n]
    # TextAsset: aligned m_Name (len+bytes+pad) precedes the 4-byte script length
    for L in range(1, 120):
        p = s-4-((L+3)//4*4)-4
        if struct.unpack_from('<I', d, p)[0] == L:
            name = d[p+4:p+4+L].decode('utf8', 'replace'); break
    else: name = 'unknown_%d' % s
    open(os.path.join(out, re.sub(r'[<>:"/\\|?*]', '_', name)+'.json'), 'wb').write(body)
    print(n, name)
