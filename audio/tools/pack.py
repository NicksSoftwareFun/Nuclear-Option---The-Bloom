"""Pack Bloom wavs into one IMA ADPCM bank for the DLL (BSND format).
usage: python pack.py wavdir out.bin [rate]
Format (little endian): 'BSND' u32 count; per clip: u16 nameLen, name, u32 rate, u32 samples, u32 bytes, data.
Data = blocks of 1024 samples: i16 predictor, u8 index, u8 0, then 512 bytes of 4-bit codes (first sample = predictor).
"""
import sys, os, struct, glob
import numpy as np
import soundfile as sf
from scipy import signal

STEP = [7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767]
IDX = [-1, -1, -1, -1, 2, 4, 6, 8, -1, -1, -1, -1, 2, 4, 6, 8]
BLOCK = 1024


def enc_block(x):
    pred = int(x[0]); idx = 0
    # pick a starting index that suits the block
    d0 = np.abs(np.diff(x[:16].astype(np.int32))).mean() if len(x) > 1 else 0
    while idx < 88 and STEP[idx] < d0:
        idx += 1
    out = bytearray(struct.pack('<hBB', pred, idx, 0))
    codes = []
    for s in x[1:BLOCK]:
        step = STEP[idx]
        diff = int(s) - pred
        code = 0
        if diff < 0:
            code = 8; diff = -diff
        dq = step >> 3
        if diff >= step: code |= 4; diff -= step; dq += step
        step >>= 1
        if diff >= step: code |= 2; diff -= step; dq += step
        step >>= 1
        if diff >= step: code |= 1; dq += step
        pred = pred - dq if code & 8 else pred + dq
        pred = max(-32768, min(32767, pred))
        idx = max(0, min(88, idx + IDX[code]))
        codes.append(code)
    codes += [0] * (BLOCK - 1 - len(codes))
    codes.append(0)
    for i in range(0, BLOCK, 2):
        out.append(codes[i] | (codes[i + 1] << 4))
    return bytes(out)


def dec_block(b, n):
    pred, idx, _ = struct.unpack('<hBB', b[:4])
    out = [pred]
    codes = []
    for byte in b[4:]:
        codes += [byte & 15, byte >> 4]
    for code in codes[: n - 1]:
        step = STEP[idx]
        dq = step >> 3
        if code & 4: dq += step
        if code & 2: dq += step >> 1
        if code & 1: dq += step >> 2
        pred = pred - dq if code & 8 else pred + dq
        pred = max(-32768, min(32767, pred))
        idx = max(0, min(88, idx + IDX[code]))
        out.append(pred)
    return out


def load(path, rate):
    x, sr = sf.read(path, dtype='float64')
    if x.ndim > 1: x = x.mean(1)
    if sr != rate:
        x = signal.resample_poly(x, rate, sr)
    return np.clip(np.round(x * 32767), -32768, 32767).astype(np.int16)


if __name__ == '__main__':
    src, dst = sys.argv[1], sys.argv[2]
    rate = int(sys.argv[3]) if len(sys.argv) > 3 else 32000
    files = sorted(glob.glob(os.path.join(src, '*.wav')))
    with open(dst, 'wb') as f:
        f.write(b'BSND' + struct.pack('<I', len(files)))
        worst = -999
        for p in files:
            name = os.path.splitext(os.path.basename(p))[0].encode()
            x = load(p, rate)
            data = b''.join(enc_block(x[i:i + BLOCK]) for i in range(0, len(x), BLOCK))
            f.write(struct.pack('<H', len(name)) + name + struct.pack('<III', rate, len(x), len(data)) + data)
            # round trip check
            y = []
            for k, i in enumerate(range(0, len(x), BLOCK)):
                y += dec_block(data[k * (4 + BLOCK // 2):(k + 1) * (4 + BLOCK // 2)], min(BLOCK, len(x) - i))
            y = np.array(y, dtype=np.float64)
            err = 10 * np.log10(np.mean((y - x) ** 2) / (np.mean(x.astype(float) ** 2) + 1e-9) + 1e-12)
            worst = max(worst, err)
    print(len(files), 'clips', os.path.getsize(dst) // 1024, 'KB, worst SNR', f'{-worst:.1f} dB')
