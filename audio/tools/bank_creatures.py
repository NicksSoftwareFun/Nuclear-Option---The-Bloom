"""Creature vocal sounds for The Bloom."""
import sys
import numpy as np
from synth import *
import synth as S

OUT = sys.argv[1] if len(sys.argv) > 1 else '/tmp/snd/out'


def jit(v, p=0.08):
    return v * (1 + S.rng.uniform(-p, p))


# ---------------- Skitter (small, fast swarm hunter; NS2 skulk-like chitter + shriek) ----------------

def skitter_chitter(dur=1.2):
    n = int(dur * SR)
    t = t_axis(dur)
    c = lp(clicks(dur, 30, (1800, 5200), bursty=0.8), 7000) * 0.35
    # short throaty trills
    f0 = 340 * wobble(n, 0.15, 6) * (1 + 0.3 * np.sin(2 * np.pi * 23 * t))
    fm = [900 * wobble(n, 0.2, 5), 2400 * wobble(n, 0.15, 5), 3600 + 0 * t]
    v = creature_voice(dur, f0, fm, rough=0.6, breath=0.5, drive=3)
    gate = (smooth_noise(n, 9) > 0.35).astype(float)
    gate = 0.12 + lp(gate, 14)
    hiss = bp(noise(n), 5000, 1.5) * 0.12 * lp((smooth_noise(n, 3) > 0.6).astype(float), 10)
    return c + v * gate * 0.45 + hiss


def skitter_shriek(dur=0.7, top=1500, drop=0.6):
    """sharp squealing screech used for alert"""
    n = int(dur * SR)
    f0 = curve([(0, top * 0.6), (0.12, top), (0.6, top * 0.92), (1, top * drop)], dur) * wobble(n, 0.03, 30)
    fm = [curve([(0, 1400), (0.2, 2600), (1, 1900)], dur), curve([(0, 3200), (0.3, 4300), (1, 3500)], dur), 6200 + 0 * f0]
    v = creature_voice(dur, f0, fm, rough=0.35, breath=0.45, tilt=0.9, drive=3.5, q=(4, 5, 4))
    t = t_axis(dur)
    e = env(dur, 0.015, dur * 0.5, 1.5)
    scr = tv_filter(noise(n), f0 * 2.2, 'bp', 10) * 0.3
    return (v + scr) * e


def skitter_alert():
    a = skitter_shriek(jit(0.55), jit(1700, 0.12), 0.7)
    c = lp(clicks(0.25, 50, (2000, 4500)), 6000) * 0.15
    return mix((c, 0), (a, 0.1))


def skitter_charge():
    """rising multi-pulse scream: attack rally"""
    parts = []
    off = 0
    for i in range(3):
        d = jit(0.22 + 0.1 * i)
        parts.append((skitter_shriek(d, jit(1300 + 300 * i), 0.85) * (0.7 + 0.15 * i), off))
        off += d * 0.75
    parts.append((clicks(off + 0.3, 90, (2000, 6000), bursty=1.0) * 0.35, 0))
    return reverb(mix(*parts), 0.4, 0.12)


def skitter_pain():
    d = jit(0.3)
    n = int(d * SR)
    f0 = curve([(0, 2100), (0.3, 1500), (1, 900)], d)
    fm = [curve([(0, 2400), (1, 1500)], d), 3800 + 0 * f0]
    v = creature_voice(d, f0, fm, rough=0.7, breath=0.6, drive=4)
    return mix((v * env(d, 0.004, d * 0.6), 0), (squelch(0.15, 1.2, 0.5) * 0.6, 0))


def skitter_death():
    d = jit(0.35)
    f0 = curve([(0, 1800), (0.2, 2300), (1, 600)], d)
    fm = [curve([(0, 2600), (1, 1100)], d), curve([(0, 4200), (1, 2500)], d)]
    v = creature_voice(d, f0, fm, rough=0.8, breath=0.5, drive=4) * env(d, 0.005, d * 0.8, 1)
    sp = splat(0.7)
    return reverb(mix((v * 0.55, 0), (sp * 1.3, d * 0.45)), 0.5, 0.12)


def skitter_step():
    return mix((squelch(jit(0.12), jit(1.3, 0.2), 0.5), 0), (clicks(0.05, 200, (3000, 6000)) * 0.4, 0))


# ---------------- Lobber (ranged artillery beast, gurgling throat sac) ----------------

def gurgle_voice(dur, f0, fm, wet=1.0, rough=0.5, drive=2.5):
    n = int(dur * SR)
    v = creature_voice(dur, f0, fm, rough=rough, breath=0.35, sub=0.2, drive=drive)
    am = 1 + 0.8 * np.maximum(0, smooth_noise(n, 18))  # liquid flutter
    b = bubbles(dur, 70 * wet, (2, 14), (0.2, 0.8)) * 0.4 * wet
    return v * am * 0.8 + b


def lobber_idle():
    d = jit(1.6)
    n = int(d * SR)
    f0 = curve([(0, 95), (0.4, 120), (1, 85)], d) * wobble(n, 0.06, 4)
    fm = [420 * wobble(n, 0.25, 3), 1100 * wobble(n, 0.2, 3), 2300 + 0 * f0]
    v = gurgle_voice(d, f0, fm, wet=1.2) * env(d, 0.15, 0.6)
    return reverb(v, 0.5, 0.1)


def lobber_alert():
    d = jit(0.9)
    f0 = curve([(0, 150), (0.25, 330), (0.6, 300), (1, 160)], d)
    fm = [curve([(0, 500), (0.3, 900), (1, 600)], d), curve([(0, 1300), (0.3, 2100), (1, 1500)], d), 3000 + 0 * f0]
    v = gurgle_voice(d, f0, fm, wet=0.8, rough=0.7, drive=3) * env(d, 0.03, 0.4)
    return reverb(v, 0.6, 0.15)


def lobber_pain():
    d = jit(0.45)
    f0 = curve([(0, 380), (1, 180)], d)
    fm = [curve([(0, 900), (1, 500)], d), curve([(0, 2200), (1, 1300)], d)]
    v = gurgle_voice(d, f0, fm, wet=1.0, rough=0.9, drive=3.5) * env(d, 0.005, 0.3)
    return mix((v, 0), (squelch(0.2, 0.8) * 0.5, 0))


def lobber_death():
    d = jit(1.1)
    f0 = curve([(0, 300), (0.2, 360), (1, 70)], d)
    fm = [curve([(0, 900), (1, 350)], d), curve([(0, 2100), (1, 900)], d)]
    v = gurgle_voice(d, f0, fm, wet=1.5, rough=0.9, drive=3) * env(d, 0.01, d * 0.7, 1)
    sp = splat(1.4)
    sac = glub(0.7, 0.6) * 0.8  # throat sac bursts
    return reverb(mix((v, 0), (sac, 0.45), (sp, 0.55)), 0.7, 0.15)


# ---------------- Ironback (armoured bone bruiser; NS2 onos-like snorts and bellows) ----------------

def big_voice(dur, f0, fm, rough=0.6, sub=0.5, breath=0.4, drive=2.2, tilt=1.0):
    return creature_voice(dur, f0, fm, rough=rough, breath=breath, sub=sub, drive=drive, tilt=tilt, q=(5, 6, 7, 8))


def snort(dur=0.6, f=500):
    n = int(dur * SR)
    t = t_axis(dur)
    s = tv_filter(pink(n), f * (1 + 0.3 * np.sin(2 * np.pi * 3 * t)) + 200 * smooth_noise(n, 12), 'bp', 2.2)
    e = curve([(0, 0), (0.08, 1), (0.4, 0.7), (1, 0)], dur)
    flap = 1 + 0.6 * np.sin(2 * np.pi * 34 * t) * np.maximum(0, smooth_noise(n, 5))  # nostril flutter
    return lp(s * e * flap, 2600)


def ironback_idle():
    d = jit(2.2)
    a = snort(jit(0.7), jit(420)) * 0.9
    b = snort(jit(0.9), jit(300)) * 0.6
    n = int(d * SR)
    f0 = 48 * wobble(n, 0.05, 2)
    fm = [260 + 0 * f0, 700 + 0 * f0]
    rum = big_voice(d, f0, fm, rough=0.8, sub=0.6, breath=0.2, drive=1.8) * curve([(0, 0), (0.3, 0.5), (0.7, 0.4), (1, 0)], d) * 0.5
    return reverb(mix((rum, 0), (a, 0.1), (b, 1.1)), 0.7, 0.1)


def ironback_alert():
    d = jit(1.4)
    n = int(d * SR)
    f0 = curve([(0, 70), (0.2, 135), (0.7, 120), (1, 65)], d) * wobble(n, 0.03, 8)
    fm = [curve([(0, 380), (0.3, 650), (1, 420)], d), curve([(0, 900), (0.3, 1400), (1, 1000)], d), 2300 + 0 * f0]
    v = big_voice(d, f0, fm, rough=0.7, sub=0.6, drive=2.8) * env(d, 0.06, 0.5)
    return reverb(mix((snort(0.4, 600) * 0.6, 0), (v, 0.15)), 0.9, 0.18)


def ironback_charge():
    d = jit(1.8)
    n = int(d * SR)
    f0 = curve([(0, 90), (0.15, 170), (0.8, 150), (1, 90)], d) * wobble(n, 0.04, 10)
    fm = [curve([(0, 450), (0.2, 800), (1, 500)], d), curve([(0, 1100), (0.2, 1700), (1, 1200)], d), 2600 + 0 * f0, 3500 + 0 * f0]
    v = big_voice(d, f0, fm, rough=0.9, sub=0.7, breath=0.5, drive=3.2) * env(d, 0.05, 0.6)
    return reverb(v, 1.0, 0.2)


def ironback_pain():
    d = jit(0.6)
    f0 = curve([(0, 160), (1, 80)], d)
    fm = [curve([(0, 700), (1, 400)], d), curve([(0, 1500), (1, 900)], d)]
    v = big_voice(d, f0, fm, rough=1.0, sub=0.4, drive=3) * env(d, 0.01, 0.35)
    return mix((v, 0), (snort(0.3, 700) * 0.4, 0))


def ironback_death():
    d = jit(2.0)
    n = int(d * SR)
    f0 = curve([(0, 130), (0.15, 150), (1, 40)], d) * wobble(n, 0.04, 6)
    fm = [curve([(0, 600), (1, 250)], d), curve([(0, 1300), (1, 600)], d), 2200 + 0 * f0]
    v = big_voice(d, f0, fm, rough=1.0, sub=0.8, breath=0.6, drive=2.5) * env(d, 0.02, d * 0.8, 1)
    fall = lp(noise(int(1.0 * SR)), 180) * np.exp(-t_axis(1.0) / 0.15) * 2.5  # body hits ground
    sp = splat(2.0)
    return reverb(mix((v, 0), (sp, 0.9), (fall, 1.1), (glub(1.4, 1.0) * 0.6, 1.3)), 1.2, 0.2)


def heavy_step():
    d = 0.4
    t = t_axis(d)
    th = np.sin(2 * np.pi * np.cumsum(55 * (1 + np.exp(-t / 0.02))) / SR) * np.exp(-t / 0.07)
    return mix((th * 1.3 + lp(noise(len(t)), 300) * np.exp(-t / 0.04) * 0.6, 0), (squelch(0.25, 0.6, 0.8) * 0.5, 0))


# ---------------- Matron (big purple brood mother; layered choir drone + clicks) ----------------

def matron_layer(d, f0, fm, rough=0.6):
    return big_voice(d, f0, fm, rough=rough, sub=0.8, breath=0.45, drive=2.5)


def matron_idle():
    d = jit(3.0)
    n = int(d * SR)
    f0 = 62 * wobble(n, 0.04, 1.5)
    fm = [320 * wobble(n, 0.2, 1), 850 * wobble(n, 0.15, 1), 2100 + 0 * f0]
    v = matron_layer(d, f0, fm, 0.5) * curve([(0, 0), (0.25, 0.6), (0.75, 0.5), (1, 0)], d)
    c = clicks(d, 9, (900, 2500), q=5) * 0.5
    g = bubbles(d, 25, (4, 16), (0.2, 0.6)) * 0.35
    return reverb(v + c + g, 1.0, 0.15)


def matron_alert():
    d = jit(1.8)
    parts = []
    for k, ratio in enumerate([1.0, 1.5, 2.04]):  # unsettling stacked voices
        n = int(d * SR)
        f0 = curve([(0, 80), (0.25, 160), (0.8, 140), (1, 70)], d) * ratio * wobble(n, 0.03, 5)
        fm = [curve([(0, 400), (0.3, 700), (1, 450)], d) * (1 + 0.1 * k), curve([(0, 1000), (0.3, 1600), (1, 1100)], d), 2600 + 0 * f0]
        parts.append((matron_layer(d, f0, fm, 0.7) * env(d, 0.08, 0.6) * (1 / (k + 1)), 0.03 * k))
    return reverb(mix(*parts), 1.3, 0.22)


def matron_pain():
    d = jit(0.8)
    f0 = curve([(0, 220), (1, 90)], d)
    fm = [curve([(0, 800), (1, 450)], d), curve([(0, 1800), (1, 1000)], d)]
    return mix((matron_layer(d, f0, fm, 1.0) * env(d, 0.01, 0.4), 0), (squelch(0.3, 0.6) * 0.5, 0))


def matron_death():
    d = jit(2.8)
    n = int(d * SR)
    parts = []
    for k, ratio in enumerate([1.0, 1.33, 1.9]):
        f0 = curve([(0, 180), (0.15, 200), (1, 45)], d) * ratio * wobble(n, 0.05, 4)
        fm = [curve([(0, 700), (1, 280)], d), curve([(0, 1600), (1, 700)], d)]
        parts.append((matron_layer(d, f0, fm, 1.0) * env(d, 0.02, d * 0.85, 1) / (k + 1), 0.02 * k))
    v = mix(*parts)
    sp = splat(3.0, 2.2)
    return reverb(mix((v, 0), (sp, 1.2), (glub(1.6, 1.2) * 0.8, 1.5), (glub(1.2, 0.9) * 0.6, 1.9)), 1.4, 0.2)


# ---------------- Snapjaw / Brine Tyrant (huge sea beasts) ----------------

def sea_growl(d, base, rough=0.9, wet=1.0):
    n = int(d * SR)
    f0 = base * wobble(n, 0.06, 3)
    fm = [base * 5 * wobble(n, 0.2, 2), base * 12 * wobble(n, 0.15, 2), base * 26 + 0 * f0]
    v = big_voice(d, f0, fm, rough=rough, sub=0.9, breath=0.3, drive=2.6)
    water = lp(bubbles(d, 50 * wet, (5, 25), (0.2, 0.9)), 1800) * 0.6 * wet
    return v + water


def snapjaw_idle():
    d = jit(2.5)
    return reverb(sea_growl(d, jit(42)) * curve([(0, 0), (0.3, 1), (0.8, 0.7), (1, 0)], d), 1.0, 0.15)


def snapjaw_alert():
    d = jit(1.4)
    n = int(d * SR)
    f0 = curve([(0, 60), (0.2, 120), (1, 55)], d)
    fm = [curve([(0, 300), (0.3, 600), (1, 350)], d), curve([(0, 900), (0.3, 1500), (1, 900)], d), 2400 + 0 * f0]
    v = big_voice(d, f0, fm, rough=1.0, sub=0.8, breath=0.8, drive=3) * env(d, 0.03, 0.6)
    hiss = hp(noise(n), 2500) * curve([(0, 0), (0.1, 0.5), (1, 0)], d) * 0.4
    return reverb(v + hiss, 1.2, 0.2)


def snapjaw_death():
    d = jit(2.4)
    n = int(d * SR)
    f0 = curve([(0, 100), (1, 32)], d) * wobble(n, 0.05, 4)
    fm = [curve([(0, 500), (1, 200)], d), curve([(0, 1200), (1, 500)], d)]
    v = big_voice(d, f0, fm, rough=1.0, sub=0.9, drive=2.5) * env(d, 0.02, d * 0.8, 1)
    sp = splat(3.0, 2.0)
    water = lp(bubbles(2.5, 120, (4, 30), (0.3, 1.0), rate_curve=np.exp(-np.linspace(0, 3, 30))), 2000)
    return reverb(mix((v, 0), (sp, 0.9), (water, 1.0)), 1.4, 0.2)


def tyrant_roar():
    d = jit(3.0)
    parts = []
    n = int(d * SR)
    for k, ratio in enumerate([1.0, 0.5, 1.5]):
        f0 = curve([(0, 45), (0.15, 85), (0.75, 75), (1, 38)], d) * ratio * wobble(n, 0.04, 6)
        fm = [curve([(0, 250), (0.2, 500), (1, 280)], d), curve([(0, 700), (0.2, 1200), (1, 800)], d), 2000 + 0 * f0, 3100 + 0 * f0]
        parts.append((big_voice(d, f0, fm, rough=1.0, sub=0.9, breath=0.6, drive=3.0) * env(d, 0.1, 0.9) / (1 + k * 0.6), 0))
    return reverb(mix(*parts), 1.8, 0.25)


def tyrant_idle():
    d = jit(3.5)
    return reverb(sea_growl(d, jit(28), 0.8, 1.4) * curve([(0, 0), (0.4, 1), (1, 0)], d), 1.5, 0.15)


def tyrant_death():
    d = jit(3.5)
    n = int(d * SR)
    f0 = curve([(0, 80), (0.1, 90), (1, 22)], d) * wobble(n, 0.06, 3)
    fm = [curve([(0, 400), (1, 150)], d), curve([(0, 1000), (1, 400)], d)]
    v = big_voice(d, f0, fm, rough=1.0, sub=1.0, drive=2.5) * env(d, 0.05, d * 0.8, 1)
    sp = splat(4.0, 2.5)
    water = lp(bubbles(3.5, 160, (6, 40), (0.3, 1.0), rate_curve=np.exp(-np.linspace(0, 3, 30))), 1500)
    return reverb(mix((v, 0), (sp, 1.4), (water, 1.4)), 2.0, 0.22)


# ---------------- Plower (charging ram) ----------------

def plower_charge():
    d = jit(1.5)
    n = int(d * SR)
    f0 = curve([(0, 70), (0.3, 120), (1, 105)], d) * wobble(n, 0.04, 9)
    fm = [curve([(0, 380), (0.3, 700), (1, 600)], d), curve([(0, 900), (0.3, 1500), (1, 1300)], d), 2400 + 0 * f0]
    v = big_voice(d, f0, fm, rough=1.0, sub=0.8, breath=0.6, drive=3.5) * env(d, 0.15, 0.7, 1.2)
    return reverb(mix((snort(0.5, 500), 0), (v, 0.3)), 1.0, 0.18)


ALL = {
    'skitter_idle_1': lambda: skitter_chitter(1.2), 'skitter_idle_2': lambda: skitter_chitter(0.9), 'skitter_idle_3': lambda: skitter_chitter(1.5),
    'skitter_alert_1': skitter_alert, 'skitter_alert_2': skitter_alert,
    'skitter_charge_1': skitter_charge, 'skitter_charge_2': skitter_charge,
    'skitter_pain_1': skitter_pain, 'skitter_pain_2': skitter_pain,
    'skitter_death_1': skitter_death, 'skitter_death_2': skitter_death, 'skitter_death_3': skitter_death,
    'skitter_step_1': skitter_step, 'skitter_step_2': skitter_step, 'skitter_step_3': skitter_step,
    'lobber_idle_1': lobber_idle, 'lobber_idle_2': lobber_idle, 'lobber_alert': lobber_alert,
    'lobber_pain_1': lobber_pain, 'lobber_pain_2': lobber_pain, 'lobber_death': lobber_death,
    'ironback_idle_1': ironback_idle, 'ironback_idle_2': ironback_idle, 'ironback_alert': ironback_alert, 'ironback_charge': ironback_charge,
    'ironback_pain_1': ironback_pain, 'ironback_pain_2': ironback_pain, 'ironback_death': ironback_death,
    'heavy_step_1': heavy_step, 'heavy_step_2': heavy_step,
    'matron_idle': matron_idle, 'matron_alert': matron_alert, 'matron_pain_1': matron_pain, 'matron_pain_2': matron_pain, 'matron_death': matron_death,
    'snapjaw_idle': snapjaw_idle, 'snapjaw_alert': snapjaw_alert, 'snapjaw_death': snapjaw_death,
    'tyrant_idle': tyrant_idle, 'tyrant_roar': tyrant_roar, 'tyrant_death': tyrant_death,
    'plower_charge': plower_charge,
}

if __name__ == '__main__':
    import os, time
    os.makedirs(OUT, exist_ok=True)
    only = sys.argv[2:] if len(sys.argv) > 2 else None
    for i, (k, f) in enumerate(ALL.items()):
        if only and not any(k.startswith(o) for o in only):
            continue
        S.seed(1000 + i * 7919)
        t0 = time.time()
        save(f'{OUT}/{k}.wav', f())
        print(k, f'{time.time()-t0:.1f}s', flush=True)
