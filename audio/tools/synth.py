"""Procedural organic sound kit for The Bloom (all sounds generated from scratch)."""
import numpy as np
from scipy import signal
import soundfile as sf

SR = 44100
rng = np.random.default_rng(1)


def seed(s):
    global rng
    rng = np.random.default_rng(s)


def t_axis(dur):
    return np.arange(int(dur * SR)) / SR


def curve(points, dur):
    """piecewise-linear curve from [(t, v), ...] with t in 0..1 of dur"""
    t = np.linspace(0, 1, int(dur * SR), endpoint=False)
    xs = [p[0] for p in points]
    ys = [p[1] for p in points]
    return np.interp(t, xs, ys)


def env(dur, a=0.01, r=0.1, shape=2.0, hold=None):
    n = int(dur * SR)
    e = np.ones(n)
    na = max(1, int(a * SR))
    nr = max(1, int(r * SR))
    e[:na] = np.linspace(0, 1, na) ** 0.7
    if nr < n:
        e[-nr:] *= np.linspace(1, 0, nr) ** shape
    return e


def smooth_noise(n, rate, amount=1.0):
    """slow random wander, rate in Hz"""
    k = max(2, int(n / SR * rate) + 2)
    pts = rng.standard_normal(k)
    x = np.linspace(0, k - 1, n)
    return np.interp(x, np.arange(k), pts) * amount


def noise(n):
    return rng.standard_normal(n)


def pink(n):
    w = rng.standard_normal(n)
    b = [0.049922035, -0.095993537, 0.050612699, -0.004408786]
    a = [1, -2.494956002, 2.017265875, -0.522189400]
    return signal.lfilter(b, a, w) * 3


def bp(x, f, q=2.0):
    f = min(max(f, 20), SR / 2 * 0.95)
    b, a = signal.iirpeak(f, q, fs=SR) if False else signal.butter(2, [max(20, f / (1 + 0.5 / q)), min(SR / 2 * 0.98, f * (1 + 0.5 / q))], 'bandpass', fs=SR)
    return signal.lfilter(b, a, x)


def lp(x, f, order=2):
    b, a = signal.butter(order, min(f, SR / 2 * 0.98), 'low', fs=SR)
    return signal.lfilter(b, a, x)


def hp(x, f, order=2):
    b, a = signal.butter(order, f, 'high', fs=SR)
    return signal.lfilter(b, a, x)


def tv_filter(x, fc, kind='bp', q=4.0, block=128):
    """time-varying 2-pole filter: fc array same length as x"""
    y = np.zeros_like(x)
    zi = np.zeros(2)
    for i in range(0, len(x), block):
        f = float(np.clip(fc[min(i + block // 2, len(fc) - 1)], 30, SR * 0.45))
        w0 = 2 * np.pi * f / SR
        alpha = np.sin(w0) / (2 * q)
        cw = np.cos(w0)
        if kind == 'bp':
            b = np.array([alpha, 0, -alpha])
        elif kind == 'lp':
            b = np.array([(1 - cw) / 2, 1 - cw, (1 - cw) / 2])
        else:
            b = np.array([(1 + cw) / 2, -(1 + cw), (1 + cw) / 2])
        a = np.array([1 + alpha, -2 * cw, 1 - alpha])
        seg, zi = signal.lfilter(b / a[0], a / a[0], x[i:i + block], zi=zi)
        y[i:i + block] = seg
    return y


def glottal(f0, rough=0.0, jitter=0.01, tilt=1.2, sub=0.0, max_h=120):
    """band-limited pulse source following f0 array; rough = period-doubling growl"""
    n = len(f0)
    f = f0 * (1 + jitter * smooth_noise(n, 40) + jitter * 0.5 * noise(n) * 0.2)
    ph = 2 * np.pi * np.cumsum(f) / SR
    out = np.zeros(n)
    fmax = f.max()
    H = int(min(max_h, (SR * 0.45) / max(fmax, 20)))
    for h in range(1, H + 1):
        amp = 1.0 / h ** tilt
        lim = np.clip((SR * 0.45 - f * h) / 2000, 0, 1)  # fade near nyquist
        out += amp * lim * np.sin(h * ph + rng.uniform(0, 0.3))
    if sub > 0:
        out += sub * np.sin(ph / 2) * (1 + 0.5 * np.sin(ph * 1.5))
        out += sub * 0.5 * np.sin(ph * 1.5 / 2)
    if rough > 0:
        # amplitude flutter at irregular low rate = rasp
        am = 1 + rough * 0.8 * np.sin(ph / 2) + rough * 0.4 * np.sin(ph / 3 + 1) + rough * lp(noise(n), 60) * 3
        out *= am
    return out


def formants(src, fl, bw=None, gains=None):
    """fl: list of formant freq arrays; returns sum of bandpasses"""
    out = np.zeros_like(src)
    for i, fc in enumerate(fl):
        q = (bw[i] if bw else 5.0)
        g = gains[i] if gains else 1.0 / (i + 1) ** 0.5
        out += g * tv_filter(src, fc, 'bp', q)
    return out


def sat(x, drive=2.0):
    return np.tanh(x * drive) / np.tanh(drive)


def norm(x, peak=0.89):
    m = np.max(np.abs(x)) + 1e-9
    return x / m * peak


def fade(x, a=0.003, r=0.02):
    n = len(x)
    na, nr = int(a * SR), int(r * SR)
    if na:
        x[:na] *= np.linspace(0, 1, na)
    if nr:
        x[-nr:] *= np.linspace(1, 0, nr)
    return x


def mix(*parts, dur=None):
    n = max(len(p) for p, _ in parts) if dur is None else int(dur * SR)
    out = np.zeros(n)
    for p, off in parts:
        o = int(off * SR)
        if o >= n:
            continue
        m = min(len(p), n - o)
        out[o:o + m] += p[:m]
    return out


def pad(x, dur):
    n = int(dur * SR)
    if len(x) >= n:
        return x[:n]
    return np.concatenate([x, np.zeros(n - len(x))])


_ir_cache = {}


def reverb(x, size=0.6, wet=0.2, damp=4000, predelay=0.01):
    key = (size, damp)
    if key not in _ir_cache:
        r = np.random.default_rng(int(size * 1000 + damp))
        n = int(size * SR)
        ir = r.standard_normal(n) * np.exp(-np.linspace(0, 7, n))
        ir = lp(ir, damp)
        ir[: int(predelay * SR)] = 0
        _ir_cache[key] = ir / np.sqrt(np.sum(ir ** 2))
    ir = _ir_cache[key]
    y = signal.fftconvolve(x, ir)[: len(x) + len(ir)]
    dry = np.concatenate([x, np.zeros(len(y) - len(x))])
    return dry + wet * y


# ---------------- wet building blocks ----------------

def bubble(r_mm, dur=None, rise=None, amp=1.0):
    """Minnaert bubble: f = 3.26/r, rising chirp, exp decay"""
    f0 = 3260.0 / r_mm
    tau = 0.0006 * r_mm * (1 + rng.uniform(-0.3, 0.3)) + 0.012
    dur = dur or min(0.6, tau * 6)
    t = t_axis(dur)
    sigma = rise if rise is not None else rng.uniform(0.4, 2.2)
    f = f0 * (1 + sigma * t / max(dur, 1e-3) * 0.6)
    ph = 2 * np.pi * np.cumsum(f) / SR
    e = np.exp(-t / tau) * (1 - np.exp(-t / 0.0015))
    return amp * np.sin(ph) * e


def bubbles(dur, rate, r_range=(1.5, 12), amp_range=(0.2, 1.0), rate_curve=None, skew=1.5):
    """field of random bubbles; rate per second (can follow rate_curve 0..1)"""
    n = int(dur * SR)
    out = np.zeros(n + SR)
    t = 0.0
    while t < dur:
        rc = 1.0 if rate_curve is None else max(0.02, float(np.interp(t / dur, np.linspace(0, 1, len(rate_curve)), rate_curve)))
        t += rng.exponential(1.0 / (rate * rc))
        if t >= dur:
            break
        u = rng.uniform() ** skew
        r = r_range[0] + (r_range[1] - r_range[0]) * u
        b = bubble(r, amp=rng.uniform(*amp_range) * (r / r_range[1]) ** 0.3)
        o = int(t * SR)
        out[o:o + len(b)] += b
    return out[:n]


def glub(size=1.0, dur=0.5):
    """one big viscous blob burp: low bubble + muffled thump + slurp"""
    t = t_axis(dur)
    f0 = rng.uniform(70, 110) / size
    f = f0 * (1 + 1.8 * t / dur) * (1 + 0.04 * np.sin(2 * np.pi * 9 * t))
    ph = 2 * np.pi * np.cumsum(f) / SR
    body = np.sin(ph) + 0.35 * np.sin(2 * ph + 0.5) + 0.12 * np.sin(3 * ph)
    e = (1 - np.exp(-t / 0.01)) * np.exp(-t / (0.09 * size + 0.03))
    thump = lp(noise(len(t)), 220) * np.exp(-t / 0.03) * 2
    slurp = tv_filter(noise(len(t)), 300 + 1600 * (t / dur), 'bp', 6) * np.exp(-t / 0.12) * 0.35
    pops = bubbles(dur, 30 / size, (3, 14), (0.1, 0.4)) * 0.6
    return sat(body * e * 0.9 + thump * 0.3 + slurp + pops * np.exp(-t / 0.2), 1.5)


def squelch(dur=0.35, bright=1.0, wet=1.0):
    """foot/flesh squish: filtered noise with fast resonant sweep + suction bubbles"""
    t = t_axis(dur)
    n = len(t)
    fc = (2200 * bright) * np.exp(-t / 0.06) + 250
    s = tv_filter(pink(n), fc, 'bp', 3.5) * (1 - np.exp(-t / 0.004)) * np.exp(-t / (dur * 0.35))
    s += tv_filter(noise(n), 900 + 2500 * bright * (t / dur), 'bp', 9) * np.exp(-((t - dur * 0.4) / (dur * 0.15)) ** 2) * 0.25 * wet
    s += bubbles(dur, 45 * wet, (1.0, 6), (0.1, 0.5)) * np.exp(-t / (dur * 0.5)) * 0.5 * wet
    return s


def splat(size=1.0, dur=None):
    """flesh burst: thump + crack + wet spray + droplets raining down"""
    dur = dur or (0.6 + 0.9 * size)
    t = t_axis(dur)
    n = len(t)
    thump_f = 120 / size ** 0.4
    thump = np.sin(2 * np.pi * np.cumsum(thump_f * (1 + 2 * np.exp(-t / 0.02))) / SR) * np.exp(-t / (0.05 * size ** 0.5 + 0.02))
    crack = hp(noise(n), 600) * np.exp(-t / 0.012) * 0.8
    burst = tv_filter(pink(n), 3000 * np.exp(-t / 0.08) + 400, 'bp', 1.6) * np.exp(-t / (0.12 * size ** 0.5)) * 1.4
    rip = tv_filter(noise(n), 1200 + 800 * smooth_noise(n, 25), 'bp', 5) * np.exp(-t / 0.18) * 0.5
    drops = np.zeros(n)
    for _ in range(int(25 * size ** 0.6)):
        o = rng.uniform(0.05, dur * 0.85) ** 1.3 / dur ** 0.3
        sq = squelch(rng.uniform(0.04, 0.12), rng.uniform(0.6, 1.6), 0.6) * rng.uniform(0.05, 0.3) * np.exp(-o / (dur * 0.5))
        k = int(min(o, dur - 0.13) * SR)
        drops[k:k + len(sq)] += sq[: n - k]
    goo = bubbles(dur, 90 * size ** 0.5, (1.2, 9), (0.1, 0.6), rate_curve=np.exp(-np.linspace(0, 4, 20))) * 0.5
    return thump * 1.1 + crack + burst + rip + drops + goo


def sizzle(dur, density=600, bright=1.0):
    """acid hiss/crackle"""
    n = int(dur * SR)
    crackle = np.zeros(n)
    k = rng.random(n) < density / SR
    crackle[k] = rng.standard_normal(k.sum()) * rng.uniform(0.2, 1, k.sum())
    crackle = hp(crackle, 1500 * bright)
    hiss = hp(noise(n), 3500 * bright) * 0.15 * (1 + 0.5 * smooth_noise(n, 8))
    return crackle + hiss


def clicks(dur, rate, f_range=(1800, 5000), q=8, amp_jit=0.6, bursty=0.0):
    """mandible/chitin clicks: tiny ringing impulses"""
    n = int(dur * SR)
    out = np.zeros(n + 2000)
    t = 0
    while t < dur:
        r = rate * (1 + bursty * np.sin(t * 13) ** 2 * 3)
        t += rng.exponential(1 / r)
        if t >= dur:
            break
        f = rng.uniform(*f_range)
        L = int(SR * rng.uniform(0.004, 0.012))
        tt = np.arange(L) / SR
        c = np.sin(2 * np.pi * f * tt) * np.exp(-tt / rng.uniform(0.0008, 0.003))
        c += hp(noise(L), 2500) * np.exp(-tt / 0.0003) * 0.08
        o = int(t * SR)
        out[o:o + L] += c * (1 - amp_jit * rng.random())
    return out[:n]


def creature_voice(dur, f0, fm, rough=0.3, breath=0.3, sub=0.0, tilt=1.1, drive=2.0, q=(6, 7, 8, 9), jitter=0.02, gains=None, lpf=None):
    """f0: array; fm: list of formant arrays. Formants are 4th order (two passes) so harmonics stay clear."""
    src = glottal(f0, rough=rough * 0.6, jitter=jitter, tilt=tilt + 0.3, sub=sub)
    src = src / (np.max(np.abs(src)) + 1e-9)
    asp = lp(noise(len(f0)), 7000) * breath * 0.5
    v = np.zeros(len(f0))
    for i, fc in enumerate(fm):
        qq = list(q)[i] if i < len(q) else 8
        g = gains[i] if gains else 1.0 / (i + 1) ** 0.7
        a = tv_filter(src + asp, fc, 'bp', qq * 0.8, 32)
        v += g * tv_filter(a, fc, 'bp', qq * 0.8, 32)
    v = v / (np.max(np.abs(v)) + 1e-9)
    v = sat(v, drive)
    top = lpf or min(SR * 0.45, float(np.max([np.max(f) for f in fm])) * 1.6 + 800)
    return lp(v, top, 4)


def wobble(n, depth, rate):
    return 1 + depth * smooth_noise(n, rate)


def save(path, x, peak=0.89, sr=SR, rms_db=-17.0, loop=False):
    """loudness-match: scale to target RMS (active part), then soft-limit to peak"""
    x = np.asarray(x, dtype=np.float64)
    x = x - np.mean(x)
    a = np.abs(x)
    active = x[a > np.max(a) * 0.05]
    r = np.sqrt(np.mean(active ** 2)) + 1e-9
    x = x / r * 10 ** (rms_db / 20)
    x = np.tanh(x / peak) * peak
    if not loop:
        x = fade(x)
    sf.write(path, x.astype(np.float32), sr, subtype='PCM_16')


def make_loop(x, xfade=0.4):
    """x has xfade extra seconds; returns a clip whose end flows into its start"""
    n = int(xfade * SR)
    L = len(x) - n
    out = x[:L].copy()
    w = np.linspace(0, 1, n)
    out[:n] = x[:n] * np.sin(w * np.pi / 2) + x[L:L + n] * np.cos(w * np.pi / 2)
    return out
