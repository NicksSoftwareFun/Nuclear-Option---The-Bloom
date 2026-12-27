"""Dump the Inverno (Inland) dam flood setup from an AssetRipper export.
usage: python dam_dump.py <ExportedProject/Assets> <out.txt> <out.json>"""
import sys, re, glob, os, json, math
import numpy as np
A, OUT, OUTJ = sys.argv[1:]
scene = open(f'{A}/Terrain/Terrain_inland/Terrain_inland_additive.unity', encoding='utf8', errors='replace').read()
docs = {}
for m in re.finditer(r'^--- !u!(\d+) &(-?\d+)[^\n]*\n(.*?)(?=^--- |\Z)', scene, re.M | re.S):
    docs[m.group(2)] = (m.group(1), m.group(3))
guidmap = {}
for f in glob.glob(A + '/**/*.meta', recursive=True):
    if '/Scripts/' in f.replace('\\', '/') or f.endswith(('.controller.meta', '.anim.meta', '.cs.meta', '.overrideController.meta')):
        g = re.search(r'guid: (\w+)', open(f, encoding='utf8', errors='replace').read())
        if g: guidmap[g.group(1)] = f[:-5]
L = []
def P(*a): L.append(' '.join(str(x) for x in a))

def field(b, n):
    m = re.search(r'^\s*' + n + r': (.*)$', b, re.M); return m.group(1).strip() if m else None
def vec(b, n):
    m = re.search(n + r': \{x: ([^,]+), y: ([^,]+), z: ([^,}]+)(?:, w: ([^}]+))?\}', b)
    return [float(x) for x in m.groups() if x is not None]
def go_of(cid): return re.search(r'm_GameObject: \{fileID: (-?\d+)', docs[cid][1]).group(1)
def name_of_go(gid): return field(docs[gid][1], 'm_Name')
tr_of_go = {}
for i, (c, b) in docs.items():
    if c in ('4', '224'): tr_of_go[go_of(i)] = i
def father(tid): return re.search(r'm_Father: \{fileID: (-?\d+)\}', docs[tid][1]).group(1)
def path(tid):
    n = []
    while tid != '0': n.append(name_of_go(go_of(tid))); tid = father(tid)
    return '/'.join(reversed(n))

def qmat(q):
    x, y, z, w = q
    return np.array([[1-2*(y*y+z*z), 2*(x*y-z*w), 2*(x*z+y*w)], [2*(x*y+z*w), 1-2*(x*x+z*z), 2*(y*z-x*w)], [2*(x*z-y*w), 2*(y*z+x*w), 1-2*(x*x+y*y)]])
def emat(e):  # Unity euler degrees: applied Z, then X, then Y  => R = Ry*Rx*Rz
    x, y, z = [math.radians(a) for a in e]
    Rx = np.array([[1, 0, 0], [0, math.cos(x), -math.sin(x)], [0, math.sin(x), math.cos(x)]])
    Ry = np.array([[math.cos(y), 0, math.sin(y)], [0, 1, 0], [-math.sin(y), 0, math.cos(y)]])
    Rz = np.array([[math.cos(z), -math.sin(z), 0], [math.sin(z), math.cos(z), 0], [0, 0, 1]])
    return Ry @ Rx @ Rz
def trs(p, R, s):
    M = np.eye(4); M[:3, :3] = R @ np.diag(s); M[:3, 3] = p; return M
def local(tid, override=None):
    b = docs[tid][1]
    p, q, s = vec(b, 'm_LocalPosition'), vec(b, 'm_LocalRotation'), vec(b, 'm_LocalScale')
    R = qmat(q)
    if override and tid in override:
        o = override[tid]
        if 'p' in o: p = o['p']
        if 'r' in o: R = emat(o['r'])
        if 's' in o: s = o['s']
    return trs(p, R, s)
def world(tid, override=None):
    M = np.eye(4)
    while tid != '0': M = local(tid, override) @ M; tid = father(tid)
    return M
def box(M):
    c = M[:3, 3]; ax = M[:3, :3]
    size = np.linalg.norm(ax, axis=0)
    corners = [M @ np.array([sx, sy, sz, 1]) for sx in (-.5, .5) for sy in (-.5, .5) for sz in (-.5, .5)]
    ys = [k[1] for k in corners]
    top = [M @ np.array([sx, .5, sz, 1]) for sx, sz in ((-.5, -.5), (.5, -.5), (.5, .5), (-.5, .5))]
    up = ax[:, 1] / (size[1] or 1)
    return dict(center=[round(float(v), 1) for v in c], size=[round(float(v), 2) for v in size], topY_max=round(float(max(ys)), 1), bottomY_min=round(float(min(ys)), 1),
                top_face_corners_xz_y=[[round(float(k[0])), round(float(k[2])), round(float(k[1]), 1)] for k in top],
                up_axis=[round(float(v), 4) for v in up], forward_axis=[round(float(v), 4) for v in (ax[:, 2] / (size[2] or 1))])
def fmt(d): return '\n'.join(f'      {k}: {v}' for k, v in d.items())

# ---- Dam component
dam = [i for i, (c, b) in docs.items() if c == '114' and '3c2c337d9a02a309ddcc62332d06db27' in b][0]
db = docs[dam][1]
J = {'source': 'AssetRipper export of game 0.35 (Assets/Terrain/Terrain_inland/Terrain_inland_additive.unity)', 'notes': []}
damgo = go_of(dam); damtr = tr_of_go[damgo]
P('Dam component (class Dam) on GameObject', path(damtr), f'(fileID {dam})')
Mdam = world(damtr); P('  dam GameObject world position', [round(float(v), 1) for v in Mdam[:3, 3]])
unit = field(db, 'unit'); uid = re.search(r'-?\d+', unit).group(0)
ub = docs[uid][1]; P('  unit component', uid, 'on', path(tr_of_go[go_of(uid)]), 'MapUniqueName:', field(ub, 'MapUniqueName'))
Mu = world(tr_of_go[go_of(uid)]); P('  unit world position', [round(float(v), 1) for v in Mu[:3, 3]])
defn = re.search(r'definition: \{fileID: \d+, guid: (\w+)', ub)
if defn:
    for f in glob.glob(A + '/MonoBehaviour/*.asset.meta'):
        if defn.group(1) in open(f, encoding='utf8').read():
            t = open(f[:-5], encoding='utf8', errors='replace').read(); P('  unit definition', os.path.basename(f[:-5]), 'jsonKey:', field(t, 'jsonKey'), 'unitName:', field(t, 'unitName')); break
for k in ('floodTime', 'maxForce', 'referenceDist', 'onsetTime', 'rolloffTime'): P(f'  {k}:', field(db, k)); J[k] = float(field(db, k))
J['dam'] = dict(gameObject=path(damtr), position=[round(float(v), 1) for v in Mdam[:3, 3]], unit_MapUniqueName=field(ub, 'MapUniqueName'), unit_position=[round(float(v), 1) for v in Mu[:3, 3]])
fp = re.search(r'forcePoint: \{fileID: (-?\d+)', db).group(1)
if fp != '0': P('  forcePoint', path(fp), [round(float(v), 1) for v in world(fp)[:3, 3]])
dest = re.findall(r'- \{fileID: (-?\d+)\}', re.search(r'destructionObjects:\n(.*?)\n  \w', db, re.S).group(1))
P('  destructionObjects (enabled when the dam dies):', [path(tr_of_go[g]) for g in dest])
rbs = re.findall(r'- \{fileID: (-?\d+)\}', re.search(r'\n  rbs:\n(.*?)\n  \w', db, re.S).group(1))
P('  rbs (dam debris rigidbodies pushed away from forcePoint):', len(rbs))
fr = re.search(r'floodRenderer: \{fileID: (-?\d+)', db).group(1)
P('  floodRenderer', path(tr_of_go[go_of(fr)]), "(shader _Progression goes 0->1 over floodTime)")

def wb_info(wid):
    b = docs[wid][1]; t = tr_of_go[go_of(wid)]
    return t, {k: field(b, k) for k in ('reportKills', 'floodKillDepth', 'floodCheckInterval', 'floodMaxKillPerFrame')}

# ---- animatedTransforms
J['animatedTransforms'] = []
sect = re.search(r'animatedTransforms:\n(.*?)\n  floodAnimators:', db, re.S).group(1)
for k, blk in enumerate(re.split(r'\n  - transform: ', '\n' + sect)[1:]):
    tid = re.match(r'\{fileID: (-?\d+)\}', blk).group(1)
    kfs = []
    for m in re.finditer(r'- Duration: ([^\n]+)\n\s+Position: \{x: ([^,]+), y: ([^,]+), z: ([^}]+)\}\n\s+Rotation: \{x: ([^,]+), y: ([^,]+), z: ([^}]+)\}\n\s+Scale: \{x: ([^,]+), y: ([^,]+), z: ([^}]+)\}', blk):
        g = [float(x) for x in m.groups()]; kfs.append(dict(Duration=g[0], Position=g[1:4], Rotation=g[4:7], Scale=g[7:10]))
    flags = {f: field(blk, f) == '1' for f in ('position', 'rotation', 'scale')}
    wid = re.search(r'floodBlock: \{fileID: (-?\d+)', blk).group(1)
    P(f'\nanimatedTransforms[{k}] transform', path(tid), f'(fileID {tid})', 'animates', [f for f, v in flags.items() if v])
    P('  parent world position', [round(float(v), 1) for v in world(father(tid))[:3, 3]] if father(tid) != '0' else 'root')
    P('  scene-saved local TRS:', vec(docs[tid][1], 'm_LocalPosition'), vec(docs[tid][1], 'm_LocalRotation'), vec(docs[tid][1], 'm_LocalScale'))
    e = dict(transform=path(tid), animates=[f for f, v in flags.items() if v], keyframes=kfs, floodBlock=None, frames=[])
    wt = None
    if wid != '0':
        wt, wf = wb_info(wid); P('  floodBlock WaterBlock on', path(wt), wf); e['floodBlock'] = dict(path=path(wt), **wf)
        P('  WaterBlock scene-saved local TRS:', vec(docs[wt][1], 'm_LocalPosition'), vec(docs[wt][1], 'm_LocalRotation'), vec(docs[wt][1], 'm_LocalScale'))
    T = 0.0
    for i, kf in enumerate(kfs):
        T += kf['Duration']
        o = {}
        if flags['position']: o['p'] = kf['Position']
        if flags['rotation']: o['r'] = kf['Rotation']
        if flags['scale']: o['s'] = kf['Scale']
        P(f'  keyframe {i}: ends at t={T:g} s after the dam dies; local {o}')
        if wt:
            bx = box(world(wt, {tid: o})); P(fmt(bx)); e['frames'].append(dict(t=T, local=o, waterBlockWorld=bx))
    J['animatedTransforms'].append(e)

# ---- floodAnimators
J['floodAnimators'] = []
sect = re.search(r'floodAnimators:\n(.*?)\n  floodRenderer:', db, re.S).group(1)
for k, (aid, wid) in enumerate(re.findall(r'animator: \{fileID: (-?\d+)\}\s+floodBlock: \{fileID: (-?\d+)\}', sect)):
    ab = docs[aid][1]; at = tr_of_go[go_of(aid)]
    P(f'\nfloodAnimators[{k}] Animator on', path(at), 'world', [round(float(v), 1) for v in world(at)[:3, 3]])
    wt, wf = wb_info(wid); P('  floodBlock WaterBlock on', path(wt), wf)
    bx0 = box(world(wt)); P('  WaterBlock as saved in the scene (before the animator runs):'); P(fmt(bx0))
    e = dict(animator=path(at), floodBlock=dict(path=path(wt), **wf), sceneSaved=bx0, clips=[])
    cg = re.search(r'm_Controller: \{fileID: (-?\d+), guid: (\w+)', ab)
    if cg and cg.group(2) in guidmap:
        cf = guidmap[cg.group(2)]; P('  controller', os.path.basename(cf)); ct = open(cf, encoding='utf8', errors='replace').read()
        for clipg in dict.fromkeys(re.findall(r'm_Motion: \{fileID: \d+, guid: (\w+)', ct)):
            if clipg not in guidmap: P('  clip guid not found', clipg); continue
            clf = guidmap[clipg]; cl = open(clf, encoding='utf8', errors='replace').read()
            P('  clip', os.path.basename(clf), 'length(stop):', field(cl, 'm_StopTime'), 'sampleRate:', field(cl, 'm_SampleRate'), 'loop:', field(cl, 'm_LoopTime'))
            ce = dict(clip=os.path.basename(clf), stopTime=field(cl, 'm_StopTime'), curves=[])
            for kind in ('m_PositionCurves', 'm_ScaleCurves', 'm_EulerCurves', 'm_RotationCurves', 'm_FloatCurves'):
                s = re.search(r'\n  ' + kind + r':(.*?)(?=\n  m_\w+:)', cl, re.S)
                if not s or s.group(1).strip() in ('[]', ''): continue
                for cm in re.split(r'\n  - curve:', s.group(1))[1:]:
                    pth = field(cm, 'path'); attr = field(cm, 'attribute')
                    keys = re.findall(r'time: ([^\n]+)\n\s+value: (\{[^}]+\}|[^\n]+)', cm)
                    P(f'    {kind} path="{pth}"' + (f' attr={attr}' if attr else ''))
                    P(f'      {len(keys)} keys from t={keys[0][0]} to t={keys[-1][0]} s' if len(keys) > 6 else '')
                    for t, v in (keys if len(keys) <= 6 else []): P(f'      t={t}  value={v}')
                    ce['curves'].append(dict(kind=kind, path=pth, attribute=attr, keys=[[t, v] for t, v in keys]))
            e['clips'].append(ce)
            # world track of the flood-front WaterBlock: the clip animates the Animator's own transform (empty path)
            def keyvals(kind):
                for c in ce['curves']:
                    if c['kind'] == kind and not (c['path'] or '').strip("' ") or (c['kind'] == kind and c['path'] in ('None', "''")):
                        return [(float(t), [float(x) for x in re.findall(r'[xyzw]: ([^,}]+)', v)]) for t, v in c['keys']]
            def interp(kv, t):
                if not kv: return None
                if t <= kv[0][0]: return kv[0][1]
                for (t0, a), (t1, b2) in zip(kv, kv[1:]):
                    if t0 <= t <= t1:
                        f = (t - t0) / (t1 - t0) if t1 > t0 else 0; return [x + (y - x) * f for x, y in zip(a, b2)]
                return kv[-1][1]
            pk, rk, sk = keyvals('m_PositionCurves'), keyvals('m_RotationCurves'), keyvals('m_ScaleCurves')
            stop = float(ce['stopTime']); track = []
            P('  Animator m_ApplyRootMotion:', field(ab, 'm_ApplyRootMotion'), '- clip root curves act as motion from the scene-saved start pose. Saved local y is', vec(docs[at][1], 'm_LocalPosition')[1], 'and clip t=0 y is', pk[0][1][1] if pk else None, ', so the track below is the clip path shifted by that difference (here +100 m). If the game instead applied the clip values directly, every topY below would be 100 m lower.')
            P('  flood-front WaterBlock world box over the clip (sampled every 20 s):')
            P('      t_s  center_x  center_z  topY  size_x  size_z  heading_deg  (heading = direction of the block forward axis, 0 = +z/north, 90 = +x/east)')
            ts = list(range(0, int(stop) + 1, 20)) + ([stop] if stop % 20 else [])
            for t in ts:
                o = {}
                bA = docs[at][1]; p0, q0, s0 = vec(bA, 'm_LocalPosition'), vec(bA, 'm_LocalRotation'), vec(bA, 'm_LocalScale')
                p = [a + b2 - c for a, b2, c in zip(p0, interp(pk, t), pk[0][1])] if pk else p0; q = interp(rk, t) or q0; sc = interp(sk, t) or s0
                n = math.sqrt(sum(x * x for x in q)); q = [x / n for x in q]
                M = np.eye(4); tt = father(at)
                Mp = world(tt) if tt != '0' else np.eye(4)
                Ml = trs(p, qmat(q), sc)
                Mw = Mp @ Ml
                rel = np.linalg.inv(world(at)) @ world(wt)  # WaterBlock relative to Animator (scene-saved)
                bx = box(Mw @ rel)
                fwd = bx['forward_axis']; hd = round((math.degrees(math.atan2(fwd[0], fwd[2])) + 360) % 360, 1)
                P(f'      {t:6g}  {bx["center"][0]:9.0f}  {bx["center"][2]:9.0f}  {bx["topY_max"]:6.1f}  {bx["size"][0]:7.0f}  {bx["size"][2]:7.0f}  {hd}')
                track.append(dict(t=t, heading_deg=hd, **bx))
            e['floodFrontTrack_every20s'] = track
    else: P('  controller not found in export', cg.groups() if cg else None)
    J['floodAnimators'].append(e)
open(OUT, 'w', encoding='utf8').write('\n'.join(L) + '\n')
json.dump(J, open(OUTJ, 'w', encoding='utf8'), indent=1)
print('\n'.join(L))
