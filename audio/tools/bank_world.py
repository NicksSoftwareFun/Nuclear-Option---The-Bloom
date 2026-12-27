"""Weapons, flyers, swarm, buildings and effects for The Bloom."""
import sys
import numpy as np
from synth import *
import synth as S
from bank_creatures import skitter_shriek, skitter_chitter, creature_voice, big_voice, gurgle_voice, snort, jit

OUT = sys.argv[1] if len(sys.argv) > 1 else '/tmp/snd/out'
LOOPS = set()


def loop(name, fn, dur, xf=0.5):
    LOOPS.add(name)
    return lambda: make_loop(pad(fn(dur + xf), dur + xf), xf)


def thump(f=60, dur=0.5, decay=0.08, sweep=1.5):
    t = t_axis(dur)
    return np.sin(2 * np.pi * np.cumsum(f * (1 + sweep * np.exp(-t / 0.015))) / SR) * np.exp(-t / decay)


def whoosh(dur, f0=300, f1=1500, q=1.5):
    n = int(dur * SR)
    fc = curve([(0, f0), (0.5, f1), (1, f0)], dur)
    return tv_filter(pink(n), fc, 'bp', q) * curve([(0, 0), (0.5, 1), (1, 0)], dur)


# ---------------- weapons ----------------

def bite():
    d = 0.45
    t = t_axis(d)
    n = len(t)
    clack = bp(noise(n), 2400, 3) * np.exp(-t / 0.006) * 1.5 + thump(140, d, 0.03) * 0.7
    crunch = np.zeros(n)
    for k in range(int(S.rng.integers(4, 9))):  # bone crunch crackles
        o = int(S.rng.uniform(0.01, 0.12) * SR)
        L = int(0.01 * SR)
        crunch[o:o + L] += bp(noise(L), S.rng.uniform(800, 3000), 3) * S.rng.uniform(0.3, 0.8)
    tear = mix((squelch(0.3, 1.0, 1.0), 0.03), dur=d)
    return reverb(clack + crunch + tear * 0.9, 0.3, 0.08)


def spit():
    d = jit(0.6)
    n = int(d * SR)
    f0 = curve([(0, 220), (0.3, 160), (1, 120)], d)
    hork = creature_voice(0.25, f0[: int(0.25 * SR)], [600 + 0 * f0[: int(0.25 * SR)], 1500 + 0 * f0[: int(0.25 * SR)]], rough=1.0, breath=0.9, drive=3) * env(0.25, 0.01, 0.12)
    release = tv_filter(pink(n), curve([(0, 3500), (1, 900)], d), 'bp', 1.8) * np.exp(-t_axis(d) / 0.08)
    wet = bubbles(d, 120, (1, 6), (0.1, 0.5)) * np.exp(-t_axis(d) / 0.15)
    return reverb(mix((hork * 0.6, 0), (release * 1.2, 0.12), (wet * 0.6, 0.12), (squelch(0.2, 1.3) * 0.7, 0.1)), 0.5, 0.1)


def lob():
    d = 1.1
    gulp = glub(1.3, 0.35)
    pop = thump(75, 0.6, 0.12, 2.5) * 1.2 + lp(noise(int(0.6 * SR)), 500) * np.exp(-t_axis(0.6) / 0.05)
    spray = tv_filter(pink(int(0.5 * SR)), curve([(0, 2500), (1, 600)], 0.5), 'bp', 1.5) * np.exp(-t_axis(0.5) / 0.1)
    gurg = bubbles(0.8, 60, (3, 14), (0.1, 0.6)) * np.exp(-t_axis(0.8) / 0.3)
    return reverb(mix((gulp * 0.8, 0), (pop, 0.18), (spray * 0.7, 0.2), (gurg * 0.5, 0.25), dur=d), 0.8, 0.15)


def spines():
    d = 0.6
    out = np.zeros(int(d * SR))
    for k in range(int(S.rng.integers(4, 7))):
        L = int(0.12 * SR)
        t = t_axis(0.12)
        th = tv_filter(noise(L), 4500 * np.exp(-t / 0.03) + 700, 'bp', 3) * np.exp(-t / 0.035)
        th += np.sin(2 * np.pi * np.cumsum(1800 * np.exp(-t / 0.02) + 300) / SR) * np.exp(-t / 0.02) * 0.3
        o = int(S.rng.uniform(0, 0.35) * SR)
        out[o:o + L] += th * S.rng.uniform(0.5, 1)
    snap = bp(noise(len(out)), 1200, 2) * np.exp(-t_axis(d) / 0.01) * 0.8
    return reverb(out + snap, 0.5, 0.1)


def spray():
    d = jit(0.35)
    n = int(d * SR)
    s = tv_filter(noise(n), 2800 + 800 * smooth_noise(n, 30), 'bp', 1.2) * env(d, 0.01, 0.2)
    return lp(mix((s, 0), (sizzle(d, 900) * 0.5 * env(d, 0.05, 0.2), 0), (bubbles(d, 200, (0.8, 4), (0.1, 0.4)) * 0.4, 0)), 6000)


def spray_grain():
    d = S.rng.uniform(0.09, 0.14)
    n = int(d * SR)
    s = tv_filter(noise(n), S.rng.uniform(2200, 3400) + 0 * np.arange(n), 'bp', 1.3) * env(d, 0.004, d * 0.7)
    return lp(s + bubbles(d, 300, (0.8, 3), (0.1, 0.4)) * 0.5 + thump(160, d, 0.015, 1) * 0.3, 7000)


def sprayer_loop(d):
    n = int(d * SR)
    pulses = 0.6 + 0.4 * np.abs(np.sin(2 * np.pi * 10 * t_axis(d)))  # 20 shots per second texture
    s = tv_filter(noise(n), 2600 + 900 * smooth_noise(n, 12), 'bp', 1.1) * pulses
    gurg = lp(bubbles(d, 220, (1, 6), (0.1, 0.6)), 5000) * 0.5
    return lp(s + sizzle(d, 1200) * 0.4 + gurg, 6000) + lp(noise(n), 200) * 0.3


def acid_hit():
    d = jit(1.4)
    sp = splat(0.6, 0.6)
    fizz = sizzle(d, 1500) * curve([(0, 0), (0.1, 1), (1, 0)], d) ** 1.5
    return reverb(mix((sp, 0), (fizz * 0.6, 0.05)), 0.5, 0.12)


def glob_impact():
    d = 2.2
    sp = splat(1.8, 1.2)
    boom = thump(45, 1.0, 0.2, 2) * 1.2 + lp(noise(int(1.0 * SR)), 300) * np.exp(-t_axis(1.0) / 0.1)
    fizz = sizzle(d, 2000) * curve([(0, 0), (0.1, 1), (1, 0)], d) ** 1.5
    return reverb(mix((boom, 0), (sp, 0), (fizz * 0.5, 0.1)), 1.2, 0.18)


def mortar_fire():
    d = 2.0
    n = int(d * SR)
    swell = glub(2.2, 0.6) * 0.9  # throat swells
    boom = thump(38, 1.2, 0.25, 3) * 1.5 + lp(noise(int(1.2 * SR)), 400) * np.exp(-t_axis(1.2) / 0.08) * 1.2
    f0 = curve([(0, 60), (1, 35)], 0.8)
    groan = big_voice(0.8, f0, [200 + 0 * f0, 500 + 0 * f0], rough=1, sub=1, breath=0.3, drive=2) * env(0.8, 0.01, 0.5) * 0.5
    gurg = bubbles(1.2, 80, (4, 20), (0.2, 0.8), rate_curve=np.exp(-np.linspace(0, 3, 20))) * 0.6
    return reverb(mix((swell, 0), (boom, 0.35), (groan, 0.35), (gurg, 0.45), dur=d + 0.5), 1.5, 0.25)


def spore_burst():
    d = 1.2
    t = t_axis(d)
    pop = thump(110, 0.3, 0.04, 2) + bp(noise(int(0.3 * SR)), 900, 1) * np.exp(-t_axis(0.3) / 0.02)
    puff = tv_filter(pink(len(t)), 1800 * np.exp(-t / 0.3) + 300, 'lp', 0.7) * curve([(0, 0), (0.03, 1), (1, 0)], d) ** 2
    crack = hp(clicks(d, 60, (3000, 7000)), 2000) * np.exp(-t / 0.4) * 0.3
    return reverb(mix((pop, 0), (puff * 0.8, 0), (crack, 0.05)), 0.8, 0.15)


def missile_skate_loop(d):
    n = int(d * SR)
    t = t_axis(d)
    flap = 0.5 + 0.5 * np.sin(2 * np.pi * 14 * t + 2 * smooth_noise(n, 2))
    wings = tv_filter(pink(n), 700 + 900 * flap, 'bp', 1.5) * (0.3 + flap)
    f0 = 1150 * wobble(n, 0.06, 3) * (1 + 0.04 * np.sin(2 * np.pi * 7 * t))
    scream = creature_voice(d, f0, [2300 * wobble(n, 0.1, 2), 3900 + 0 * t], rough=0.5, breath=0.5, drive=3.5)
    return wings * 0.8 + scream * 0.5


# ---------------- flyers ----------------

def skate_wings_loop(d):
    """a flock: many small leathery wings out of phase + distant chatter"""
    n = int(d * SR)
    t = t_axis(d)
    out = np.zeros(n)
    for k in range(10):
        rate = S.rng.uniform(5, 8)
        ph = S.rng.uniform(0, 6.28)
        beat = np.maximum(0, np.sin(2 * np.pi * rate * t + ph + 0.8 * smooth_noise(n, 1))) ** 3
        out += tv_filter(pink(n), 500 + 700 * beat, 'bp', 1.3) * beat * S.rng.uniform(0.4, 1)
    chirps = np.zeros(n)
    for k in range(int(d * 2.5)):
        c = skitter_shriek(S.rng.uniform(0.12, 0.25), S.rng.uniform(1800, 2600), 0.7) * S.rng.uniform(0.05, 0.15)
        o = int(S.rng.uniform(0, d - 0.3) * SR)
        chirps[o:o + len(c)] += c
    return lp(out, 4000) + chirps


def skate_dive():
    d = jit(1.1)
    n = int(d * SR)
    f0 = curve([(0, 1400), (0.3, 2200), (1, 1500)], d) * wobble(n, 0.03, 20)
    v = creature_voice(d, f0, [curve([(0, 2000), (1, 2800)], d), 4300 + 0 * f0], rough=0.4, breath=0.4, drive=3.5) * env(d, 0.05, 0.3)
    air = tv_filter(noise(n), curve([(0, 600), (1, 2500)], d), 'bp', 1.5) * curve([(0, 0), (0.8, 1), (1, 0)], d) * 0.7
    return reverb(v * 0.6 + air, 0.6, 0.12)


def skate_splat():
    d = jit(0.25)
    f0 = curve([(0, 2600), (1, 1200)], d)
    sq = creature_voice(d, f0, [3000 + 0 * f0], rough=0.8, breath=0.4, drive=4) * env(d, 0.003, d)
    return mix((sq * 0.4, 0), (splat(0.5, 0.7), 0.05))


def great_skate_glide_loop(d):
    n = int(d * SR)
    t = t_axis(d)
    swell = 0.5 + 0.5 * np.sin(2 * np.pi * 0.35 * t) ** 2
    air = tv_filter(pink(n), 350 + 250 * swell + 80 * smooth_noise(n, 2), 'bp', 1.2) * (0.5 + swell)
    flutter = tv_filter(noise(n), 1300 + 400 * smooth_noise(n, 3), 'bp', 4) * (0.4 + 0.6 * np.abs(np.sin(2 * np.pi * 23 * t))) * 0.15 * swell
    hum = lp(sat(np.sin(2 * np.pi * 38 * t) * 2, 2), 300) * 0.15
    return lp(air + flutter + hum, 3500)


def great_skate_call():
    d = jit(2.6)
    n = int(d * SR)
    f0 = curve([(0, 180), (0.3, 260), (0.7, 240), (1, 140)], d) * wobble(n, 0.02, 4)
    fm = [curve([(0, 500), (0.4, 900), (1, 600)], d), curve([(0, 1300), (0.4, 1900), (1, 1400)], d), 2800 + 0 * f0]
    v = creature_voice(d, f0, fm, rough=0.3, breath=0.3, sub=0.3, drive=1.8, tilt=1.3) * env(d, 0.3, 0.8)
    v2 = creature_voice(d, f0 * 1.5, fm, rough=0.2, breath=0.2, drive=1.5) * env(d, 0.5, 0.9) * 0.35
    return reverb(v + v2, 2.0, 0.3)


def quillback_loop(d):
    n = int(d * SR)
    t = t_axis(d)
    buzz = sat(np.sin(2 * np.pi * np.cumsum(52 * wobble(n, 0.03, 1)) / SR) * 3, 3)  # stiff membrane thrum
    buzz = tv_filter(buzz, 400 + 150 * smooth_noise(n, 2), 'bp', 1.5)
    air = tv_filter(pink(n), 800 + 300 * smooth_noise(n, 3), 'bp', 1.0) * (0.6 + 0.4 * np.sin(2 * np.pi * 26 * t) ** 2)
    rattle = lp(clicks(d, 45, (900, 2500)), 4000) * 0.3  # quills rattling
    return buzz * 0.6 + air * 0.6 + rattle


def quillback_call():
    d = jit(1.3)
    n = int(d * SR)
    f0 = curve([(0, 260), (0.2, 420), (0.5, 380), (1, 200)], d) * wobble(n, 0.04, 9)
    fm = [curve([(0, 700), (0.3, 1200), (1, 800)], d), curve([(0, 2000), (0.3, 2800), (1, 2100)], d), 3600 + 0 * f0]
    v = creature_voice(d, f0, fm, rough=0.7, breath=0.5, drive=3) * env(d, 0.03, 0.5)
    return reverb(mix((v, 0), (lp(clicks(0.5, 80, (900, 2500)), 4000) * 0.4, 0)), 1.0, 0.2)


def flyer_death_big():
    d = jit(1.6)
    n = int(d * SR)
    f0 = curve([(0, 420), (0.15, 500), (1, 120)], d) * wobble(n, 0.04, 8)
    v = creature_voice(d, f0, [curve([(0, 1100), (1, 500)], d), curve([(0, 2500), (1, 1200)], d)], rough=0.9, breath=0.5, drive=3) * env(d, 0.01, d * 0.8, 1)
    return reverb(mix((v * 0.7, 0), (splat(1.6, 1.4), 0.3)), 1.2, 0.18)


# ---------------- swarm ----------------

def swarm_crowd_loop(d):
    """a pack of dozens of Skitters: dense chitter, trills, clicks, shuffling"""
    n = int(d * SR)
    out = np.zeros(n)
    for k in range(14):
        c = skitter_chitter(d) * S.rng.uniform(0.3, 1.0)
        # random pitch spread by resampling a little
        r = S.rng.uniform(0.85, 1.2)
        idx = np.clip((np.arange(n) * r).astype(int), 0, n - 1)
        out += np.roll(c[idx], int(S.rng.integers(0, n)))
    patter = np.zeros(n)
    for k in range(int(d * 50)):
        s = squelch(0.08, S.rng.uniform(0.8, 1.6), 0.4) * S.rng.uniform(0.1, 0.4)
        o = int(S.rng.uniform(0, d - 0.1) * SR)
        patter[o:o + len(s)] += s
    return lp(out, 7000) * 0.6 + patter + lp(pink(n), 250) * 0.15


def swarm_charge():
    d = 2.6
    parts = []
    for k in range(16):
        dd = S.rng.uniform(0.3, 0.7)
        parts.append((skitter_shriek(dd, S.rng.uniform(1100, 2100), S.rng.uniform(0.6, 0.9)) * S.rng.uniform(0.3, 1), S.rng.uniform(0, 1.5) ** 1.3))
    parts.append((swarm_crowd_loop(d) * curve([(0, 0.3), (0.3, 1), (1, 0)], d) * 0.8, 0))
    return reverb(mix(*parts, dur=d), 1.2, 0.2)


def swarm_mass_death():
    """a bomb lands in a pack: a chorus of squeals cut short, dozens of splats, a wet rain"""
    d = 3.2
    parts = []
    for k in range(10):
        parts.append((skitter_shriek(S.rng.uniform(0.2, 0.4), S.rng.uniform(1300, 2400), 0.5) * S.rng.uniform(0.2, 0.6), S.rng.uniform(0, 0.25)))
    for k in range(14):
        parts.append((splat(S.rng.uniform(0.6, 1.6), 1.2) * S.rng.uniform(0.3, 0.8), S.rng.uniform(0.05, 0.6) ** 1.4))
    rain = lp(bubbles(2.5, 220, (1, 8), (0.1, 0.6), rate_curve=np.exp(-np.linspace(0, 3, 30))), 6000) * 0.5
    parts.append((rain, 0.3))
    parts.append((thump(50, 1.0, 0.2, 2) * 0.8, 0.0))
    return reverb(mix(*parts, dur=d), 1.4, 0.2)


def swarm_footsteps_loop(d):
    n = int(d * SR)
    out = np.zeros(n)
    for k in range(int(d * 90)):
        s = squelch(S.rng.uniform(0.05, 0.1), S.rng.uniform(0.7, 1.5), 0.5) * S.rng.uniform(0.1, 0.5)
        s = mix((s, 0), (lp(clicks(0.03, 300, (2000, 4000)), 5000) * 0.2, 0))
        o = int(S.rng.uniform(0, d - 0.12) * SR)
        out[o:o + len(s)] += s
    return out + lp(pink(n), 180) * 0.25


# ---------------- buildings and world ----------------

def heartbeat(d, bpm=40, f=45):
    n = int(d * SR)
    out = np.zeros(n)
    per = 60 / bpm
    t = 0.0
    while t < d:
        for off, a in ((0, 1.0), (0.28, 0.7)):
            b = thump(f, 0.4, 0.09, 0.6) * a + lp(noise(int(0.4 * SR)), 150) * np.exp(-t_axis(0.4) / 0.05) * 0.4 * a
            o = int((t + off) * SR)
            if o < n:
                out[o:o + len(b)] += b[: n - o]
        t += per * S.rng.uniform(0.95, 1.05)
    return out


def hive_loop(d):
    n = int(d * SR)
    t = t_axis(d)
    beat = heartbeat(d, 38, 42) * 0.9
    breath = tv_filter(pink(n), 300 + 150 * np.sin(2 * np.pi * t / 4.0), 'bp', 1.2) * (0.4 + 0.6 * np.sin(np.pi * t / 4.0) ** 2) * 0.35
    goo = lp(bubbles(d, 18, (4, 22), (0.2, 0.9)), 2500) * 0.7
    glubs = np.zeros(n)
    for k in range(int(d / 2.2)):
        g = glub(S.rng.uniform(0.8, 2.0), 0.6) * S.rng.uniform(0.3, 0.7)
        o = int(S.rng.uniform(0, d - 0.6) * SR)
        glubs[o:o + len(g)] += g
    drone = lp(sat(np.sin(2 * np.pi * 31 * t + 0.4 * np.sin(2 * np.pi * 0.2 * t)) * 2, 2), 200) * 0.25
    return beat + breath + goo + glubs + drone


def warren_loop(d):
    n = int(d * SR)
    under = lp(skitter_chitter(d), 1800) * 0.5  # muffled crowd under ground
    goo = lp(bubbles(d, 25, (3, 15), (0.2, 0.8)), 2500) * 0.6
    scrape = tv_filter(pink(n), 400 + 300 * smooth_noise(n, 1), 'bp', 2) * np.maximum(0, smooth_noise(n, 0.8)) * 0.4
    return under + goo + scrape + heartbeat(d, 55, 60) * 0.4


def rookery_loop(d):
    n = int(d * SR)
    wings = skate_wings_loop(d) * 0.6
    goo = lp(bubbles(d, 15, (3, 15), (0.2, 0.8)), 2500) * 0.5
    return wings + goo + lp(pink(n), 200) * 0.2


def vents_loop(d):
    n = int(d * SR)
    boil = lp(bubbles(d, 160, (2, 18), (0.2, 1.0)), 4000)
    hiss = tv_filter(noise(n), 1800 + 600 * smooth_noise(n, 0.5), 'bp', 0.8) * (0.4 + 0.3 * np.maximum(0, smooth_noise(n, 0.3)))
    rumble = lp(noise(n), 90) * 0.8
    return boil * 0.8 + hiss * 0.35 + rumble


def acidwell_loop(d):
    n = int(d * SR)
    boil = lp(bubbles(d, 90, (2, 14), (0.2, 1.0)), 4000)
    return boil * 0.7 + sizzle(d, 500, 0.8) * 0.5 + lp(noise(n), 120) * 0.4


def egg_loop(d):
    n = int(d * SR)
    t = t_axis(d)
    beat = heartbeat(d, 70, 70) * 0.8
    stretch = tv_filter(pink(n), 250 + 120 * np.sin(2 * np.pi * t * 70 / 60), 'bp', 3) * 0.25
    return lp(beat + stretch + bubbles(d, 8, (3, 10), (0.2, 0.6)) * 0.4, 2000)


def egg_burst():
    d = 2.4
    tear = tv_filter(noise(int(0.5 * SR)), curve([(0, 600), (1, 2200)], 0.5), 'bp', 2) * curve([(0, 0), (0.7, 1), (1, 0.6)], 0.5)
    sp = splat(2.4, 1.8)
    gush = lp(bubbles(1.8, 140, (2, 15), (0.2, 1.0), rate_curve=np.exp(-np.linspace(0, 3, 20))), 4000)
    return reverb(mix((tear * 0.7, 0), (sp, 0.45), (gush * 0.6, 0.5), (glub(1.6, 1.0) * 0.6, 0.7), dur=d), 1.0, 0.15)


def spawn_burp():
    d = 1.6
    return reverb(mix((glub(1.8, 0.8), 0), (squelch(0.5, 0.7, 1.0) * 0.8, 0.25), (glub(1.2, 0.6) * 0.5, 0.5), dur=d), 0.8, 0.15)


def burrow_erupt():
    d = 2.2
    n = int(d * SR)
    rumble = lp(noise(n), 120) * curve([(0, 0), (0.25, 1), (0.5, 0.6), (1, 0)], d) * 1.5
    dirt = np.zeros(n)
    for k in range(70):
        L = int(0.03 * SR)
        g = bp(noise(L), S.rng.uniform(500, 2500), 2) * np.exp(-t_axis(0.03) / 0.008) * S.rng.uniform(0.1, 0.5)
        o = int(S.rng.uniform(0.4, 1.8) ** 1.2 * SR)
        if o + L < n:
            dirt[o:o + L] += g
    burst = lp(pink(n), 1500) * curve([(0, 0), (0.2, 0), (0.25, 1), (1, 0)], d) ** 2
    return reverb(mix((rumble, 0), (dirt, 0), (burst * 0.8, 0), (squelch(0.5, 0.6) * 0.8, 0.55), (skitter_chitter(1.0) * 0.4, 0.8)), 1.0, 0.15)


def building_hurt():
    d = 0.9
    return reverb(mix((thump(70, 0.5, 0.08, 1) * 1.2, 0), (squelch(0.4, 0.6, 1.0), 0.02), (glub(1.3, 0.5) * 0.5, 0.15), dur=d), 0.8, 0.15)


def building_death():
    d = 4.5
    n = int(d * SR)
    groan = big_voice(2.5, curve([(0, 60), (1, 28)], 2.5), [curve([(0, 300), (1, 150)], 2.5), 700 + 0 * t_axis(2.5)], rough=1, sub=1, breath=0.4, drive=2) * env(2.5, 0.2, 1.5) * 0.6
    tear = tv_filter(pink(int(1.5 * SR)), curve([(0, 300), (0.5, 1200), (1, 500)], 1.5), 'bp', 1.5) * env(1.5, 0.1, 0.8)
    sp = splat(4.0, 2.5)
    collapse = lp(noise(n), 150) * curve([(0, 0), (0.3, 1), (1, 0)], d) * 1.5
    gush = lp(bubbles(3.0, 160, (3, 25), (0.2, 1.0), rate_curve=np.exp(-np.linspace(0, 2.5, 20))), 3500)
    return reverb(mix((groan, 0), (tear * 0.6, 0.3), (sp, 0.8), (collapse, 0.6), (gush * 0.6, 1.0), (glub(2.2, 1.2) * 0.7, 1.8), (glub(1.6, 1.0) * 0.5, 2.6), dur=d), 1.8, 0.25)


def crumble():
    """stone/coral cracking then rumble, 0 to ~2 s (Crumble.Start)"""
    d = 3.0
    n = int(d * SR)
    cracks = np.zeros(n)
    for k in range(40):
        L = int(0.05 * SR)
        c = bp(noise(L), S.rng.uniform(1500, 5000), 4) * np.exp(-t_axis(0.05) / S.rng.uniform(0.003, 0.012))
        o = int((S.rng.uniform(0, 1.0) ** 0.7 * 1.6) * SR)
        cracks[o:o + L] += c * S.rng.uniform(0.2, 1)
    groan = tv_filter(pink(n), 180 + 80 * smooth_noise(n, 2), 'bp', 4) * curve([(0, 0), (0.2, 0.6), (0.5, 1), (1, 0)], d)
    rumble = lp(noise(n), 100) * curve([(0, 0), (0.4, 0.3), (0.65, 1.2), (1, 0)], d) * 2
    return reverb(cracks * 0.8 + groan * 0.6 + rumble, 1.5, 0.25)


def rubble_dust():
    d = 0.7
    return reverb(mix((thump(60, 0.4, 0.06, 1.5), 0), (lp(noise(int(0.5 * SR)), 900) * np.exp(-t_axis(0.5) / 0.05) * 0.6, 0), (hp(pink(int(0.6 * SR)), 800) * np.exp(-t_axis(0.6) / 0.2) * 0.15, 0.02), dur=d), 0.7, 0.15)


def poof():
    d = 0.9
    t = t_axis(d)
    n = len(t)
    p = tv_filter(pink(n), 1200 * np.exp(-t / 0.15) + 200, 'lp', 0.7) * curve([(0, 0), (0.04, 1), (1, 0)], d) ** 2
    return mix((p, 0), (thump(90, 0.2, 0.03, 1) * 0.4, 0))


def creep_loop(d):
    n = int(d * SR)
    out = np.zeros(n)
    for k in range(int(d * 4)):
        s = squelch(S.rng.uniform(0.2, 0.5), S.rng.uniform(0.3, 0.7), 1.0) * S.rng.uniform(0.2, 0.6)
        o = int(S.rng.uniform(0, d - 0.5) * SR)
        out[o:o + len(s)] += s
    return lp(out, 3000) + lp(bubbles(d, 12, (3, 12), (0.1, 0.5)), 2500) * 0.4 + lp(pink(n), 200) * 0.15


def hive_rock_impact():
    d = 4.0
    n = int(d * SR)
    boom = thump(32, 2.0, 0.4, 3) * 2 + lp(noise(int(2.0 * SR)), 250) * np.exp(-t_axis(2.0) / 0.3) * 1.5
    rocks = np.zeros(n)
    for k in range(60):
        o = int(S.rng.uniform(0.05, 2.5) ** 1.3 * SR)
        r = thump(S.rng.uniform(80, 200), 0.1, 0.02, 1) * S.rng.uniform(0.1, 0.4) + bp(noise(int(0.1 * SR)), S.rng.uniform(800, 3000), 2) * np.exp(-t_axis(0.1) / 0.01) * 0.3
        if o + len(r) < n:
            rocks[o:o + len(r)] += r
    sp = splat(3.0, 2.0)
    return reverb(mix((boom, 0), (rocks, 0), (sp * 0.7, 0.1), (crumble() * 0.4, 0.3), dur=d), 2.5, 0.3)


def hive_rock_flight(d):
    n = int(d * SR)
    t = t_axis(d)
    tumble = 0.6 + 0.4 * np.sin(2 * np.pi * 2.2 * t) ** 2
    return tv_filter(pink(n), 500 + 300 * tumble, 'bp', 0.9) * tumble + lp(noise(n), 120) * 0.5


ALL = {
    'bite_1': bite, 'bite_2': bite, 'bite_3': bite,
    'spit_1': spit, 'spit_2': spit, 'lob': lob, 'spines_1': spines, 'spines_2': spines, 'spray': spray, 'spray_grain_1': spray_grain, 'spray_grain_2': spray_grain, 'spray_grain_3': spray_grain,
    'sprayer_loop': loop('sprayer_loop', sprayer_loop, 3.0, 0.3),
    'acid_hit_1': acid_hit, 'acid_hit_2': acid_hit, 'acid_hit_3': acid_hit, 'glob_impact': glob_impact,
    'mortar_fire': mortar_fire, 'spore_burst': spore_burst,
    'missile_skate_loop': loop('missile_skate_loop', missile_skate_loop, 2.0, 0.3),
    'skate_wings_loop': loop('skate_wings_loop', skate_wings_loop, 5.0),
    'skate_dive_1': skate_dive, 'skate_dive_2': skate_dive, 'skate_splat_1': skate_splat, 'skate_splat_2': skate_splat, 'skate_splat_3': skate_splat,
    'great_skate_glide_loop': loop('great_skate_glide_loop', great_skate_glide_loop, 6.0, 0.8), 'great_skate_call': great_skate_call,
    'quillback_loop': loop('quillback_loop', quillback_loop, 4.0), 'quillback_call': quillback_call, 'flyer_death_big': flyer_death_big,
    'swarm_crowd_loop': loop('swarm_crowd_loop', swarm_crowd_loop, 6.0), 'swarm_charge': swarm_charge, 'swarm_mass_death_1': swarm_mass_death, 'swarm_mass_death_2': swarm_mass_death,
    'swarm_footsteps_loop': loop('swarm_footsteps_loop', swarm_footsteps_loop, 4.0),
    'hive_loop': loop('hive_loop', hive_loop, 9.0, 0.8), 'warren_loop': loop('warren_loop', warren_loop, 7.0),
    'rookery_loop': loop('rookery_loop', rookery_loop, 6.0), 'vents_loop': loop('vents_loop', vents_loop, 6.0),
    'acidwell_loop': loop('acidwell_loop', acidwell_loop, 5.0), 'egg_loop': loop('egg_loop', egg_loop, 6.0),
    'egg_burst': egg_burst, 'spawn_burp_1': spawn_burp, 'spawn_burp_2': spawn_burp, 'burrow_erupt': burrow_erupt,
    'building_hurt_1': building_hurt, 'building_hurt_2': building_hurt, 'building_death': building_death,
    'crumble': crumble, 'rubble_dust_1': rubble_dust, 'rubble_dust_2': rubble_dust, 'poof_1': poof, 'poof_2': poof,
    'creep_loop': loop('creep_loop', creep_loop, 6.0), 'hive_rock_impact': hive_rock_impact,
    'hive_rock_flight_loop': loop('hive_rock_flight_loop', hive_rock_flight, 3.0),
}

if __name__ == '__main__':
    import os, time
    os.makedirs(OUT, exist_ok=True)
    only = sys.argv[2:] if len(sys.argv) > 2 else None
    for i, (k, f) in enumerate(ALL.items()):
        if only and not any(k.startswith(o) for o in only):
            continue
        S.seed(50000 + i * 7919)
        t0 = time.time()
        save(f'{OUT}/{k}.wav', f(), loop=k in LOOPS, rms_db=-19 if k in LOOPS else -17)
        print(k, f'{time.time()-t0:.1f}s', flush=True)
