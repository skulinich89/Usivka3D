"""Makes the game's sounds in Assets/Audio from the recordings in SoundSources, plus a few synthesised ones.
pip install numpy scipy av ; python scripts/make_sounds.py"""
import os, wave, sys
import numpy as np, av
from scipy.signal import butter, sosfiltfilt, stft, istft, fftconvolve

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..')
OUT = os.path.join(ROOT, 'Assets', 'Audio')
R = 44100
rng = np.random.default_rng(7)
db = lambda x: 10 ** (x / 20)

def load(name):
    c = av.open(os.path.join(ROOT, 'SoundSources', name))
    rs = av.AudioResampler('flt', 'mono', R)
    return np.concatenate([x.to_ndarray().ravel() for f in c.decode(audio=0) for x in rs.resample(f)]).astype(float)

def lp(a, f, n=2): return sosfiltfilt(butter(n, f, 'low', fs=R, output='sos'), a)
def hp(a, f, n=2): return sosfiltfilt(butter(n, f, 'high', fs=R, output='sos'), a)
def bp(a, lo, hi, n=2): return hp(lp(a, hi, n), lo, n)
def T(s): return np.arange(int(s * R)) / R
def noise(s): return rng.standard_normal(int(s * R))
def cut(a, t0, t1): return a[int(t0 * R):int(t1 * R)].copy()
def fade(a, i, o):
    a = a.copy(); n, m = int(i * R), int(o * R)
    if n: a[:n] *= np.sin(np.linspace(0, np.pi / 2, n)) ** 2
    if m: a[-m:] *= np.cos(np.linspace(0, np.pi / 2, m)) ** 2
    return a
def loop(a, x):
    """Seamless loop by blending the last x seconds into the first."""
    n = int(x * R); k = np.linspace(0, np.pi / 2, n)
    b = a[:-n].copy(); b[:n] = b[:n] * np.sin(k) + a[-n:] * np.cos(k)
    return b
def denoise(a, floor_pct=25, cut_db=-18):
    f, t, z = stft(a, R, nperseg=2048)
    m = np.abs(z); fl = np.percentile(m, floor_pct, axis=1, keepdims=True) * 2.2
    g = np.clip((m - fl) / (m + 1e-9), db(cut_db), 1)
    g = (g + np.roll(g, 1, 1) + np.roll(g, -1, 1)) / 3
    return istft(z * g, R, nperseg=2048)[1]
def room(a, s=1.2, wet=.2, dark=3500):
    ir = lp(noise(s) * np.exp(-T(s) * 5 / s), dark); ir /= np.sqrt((ir ** 2).sum())
    w = fftconvolve(a, ir)
    d = np.zeros(len(w)); d[:len(a)] = a
    return d + w * wet
def rms(a):
    """Loudness of the part that is actually sounding."""
    h = int(.02 * R); e = np.array([(a[i:i + h] ** 2).mean() for i in range(0, max(1, len(a) - h), h)])
    return np.sqrt(e[e > e.max() * .05].mean())
def save(name, a, level=None, peak=.9, rate=R):
    a = a - a.mean()
    if level is not None: a = a * db(level) / rms(a)
    a = a * min(1, peak / np.abs(a).max())
    with wave.open(os.path.join(OUT, name + '.wav'), 'wb') as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(rate); w.writeframes((a * 32767).astype('<i2').tobytes())
    print(f'{name:18} {len(a) / R:6.2f}s  peak {np.abs(a).max():.2f}')

# ---------------------------------------------------------------- footsteps
def steps(a, gap):
    h = int(.01 * R)
    e = np.array([(a[i:i + h] ** 2).mean() for i in range(0, len(a) - h, h)])
    e = np.sqrt(np.convolve(e, np.ones(9) / 9, 'same')); fl = np.percentile(e, 30)
    found = []
    for i in np.argsort(-e):
        if e[i] < fl * 2.5: break
        if all(abs(i - j) * .01 > gap for j in found): found.append(i)
    out = []
    for p in found:
        s = p
        while s > 0 and p - s < 18 and e[s] > fl * 1.8: s -= 1
        x = a[max(0, (s - 1) * h):(s - 1) * h + int(.42 * R)]
        if len(x) < .42 * R: continue
        out.append((np.abs(x).max() / rms(x), tame(x)))
    out.sort(key=lambda c: c[0])        # smooth ones first: no loud twig snaps
    return [x for _, x in out]

def slow(a, k):
    return np.interp(np.arange(0, len(a) - 1, k), np.arange(len(a)), a)
def thump(f, s, d): t = T(s); return np.sin(2 * np.pi * (f * t + f * .35 * (1 - np.exp(-t * 40)) / 40)) * np.exp(-t * d) * np.clip(t / .006, 0, 1)
def mix(*parts):
    n = max(len(p) for p in parts); o = np.zeros(n)
    for p in parts: o[:len(p)] += p
    return o
def unit(a): return a / rms(a)
def tame(a):
    """Round off sharp clicks."""
    r = rms(a) * 2.2
    return r * np.tanh(a / r)

def footsteps():
    pool = steps(hp(load('Forest_track.ogg'), 70), .5) + steps(hp(load('Forest_track_2.ogg'), 70), .35)
    print(len(pool), 'real steps found')
    use = pool[:40]
    g = lambda i: use[i % len(use)]
    N = 8
    for i in range(N):
        soft = lambda x: fade(x, .022, .2)
        # grass: a soft swish, hardly any top
        save(f'step_grass_{i}', mix(unit(soft(lp(g(i * 2), 2600))), .35 * thump(rng.uniform(62, 74), .14, 34)), -25, .5)
        # trodden earth: duller, shorter, more weight
        x = fade(lp(g(i * 2 + 1)[:int(.26 * R)], 1300), .016, .16)
        save(f'step_dirt_{i}', mix(unit(x) * .8, .9 * thump(rng.uniform(72, 88), .16, 30)), -25, .5)
        # forest floor: the leaves as recorded
        save(f'step_leaves_{i}', mix(unit(fade(lp(g(i * 2 + 16), 5200), .02, .18)), .25 * thump(64, .14, 34)), -26, .5)
        # snow: slowed right down into a creaking squash
        x = slow(g(i * 2 + 5), .62); x = bp(x, 250, 2300)
        save(f'step_snow_{i}', mix(unit(fade(x, .05, .22)), .25 * thump(55, .16, 26)), -26, .5)
        # boards: hollow knock with a little scuff
        f = rng.uniform(96, 116); t = T(.3)
        k = sum(a * np.sin(2 * np.pi * f * m * t + m) * np.exp(-t * d) for m, a, d in ((1, 1, 24), (2.3, .45, 34), (3.9, .2, 50))) * np.clip(t / .004, 0, 1)
        save(f'step_wood_{i}', mix(unit(k), .22 * unit(fade(lp(g(i + 3)[:int(.25 * R)], 1800), .012, .15))), -25, .55)
        save(f'step_sand_{i}', unit(fade(bp(slow(g(i * 2 + 9), .85), 180, 1900), .04, .22)), -27, .5)

# ---------------------------------------------------------------- animals and people
def animals():
    hen = hp(load('Hen_announcing_shes_lain_an_egg.ogg'), 250); many = denoise(hp(load('Chickens_demanding_food.ogg'), 300))
    save('cluck_0', fade(lp(cut(hen, 0, 1.9), 6000), .01, .15), -22)
    save('cluck_1', fade(lp(cut(hen, 6.0, 7.35), 6000), .02, .15), -22)
    save('cluck_2', fade(cut(many, 5.55, 6.75), .05, .2), -22)
    save('cluck_3', fade(cut(many, 8.6, 10.3), .05, .3), -22)
    save('rooster', fade(hp(cut(load('Medium_rooster_crowing.ogg'), 2.85, 5.5), 300), .02, .3), -18)
    w = load('Wolf_howls.ogg'); w = denoise(bp(w, 220, 5000), 15, -14)
    save('wolf_howl_0', room(fade(cut(w, 3.3, 6.6), .5, 1.2), 2, .3), -18)
    save('wolf_howl_1', room(fade(cut(w, 13.2, 16.6), .5, 1.2), 2, .3), -18)
    n = hp(load('Common_Nightingale_s_song_2.ogg'), 700)
    for i, (a, b) in enumerate(((0.2, 5.4), (6, 14.8), (15.4, 23))): save(f'nightingale_{i}', room(fade(lp(cut(n, a, b), 8000), .05, .3), 1.8, .35), -24, .5)

# ---------------------------------------------------------------- work, doors, fights
def whoosh(s, f0, f1, sharp=2.2):
    n = noise(s); t = T(s)
    lo, hi = bp(n, f0 * .6, f0 * 1.5), bp(n, f1 * .6, f1 * 1.5)
    k = np.sin(np.pi * t / s) ** sharp
    return (lo * (1 - k) + hi * k) * k

def actions():
    crack = hp(load('Bones_breaking_wood_fire_ice_crackling.ogg'), 120)
    h = int(.005 * R); e = np.array([(crack[i:i + h] ** 2).mean() for i in range(0, len(crack) - h, h)])
    pk = []
    for i in np.argsort(-e):
        if all(abs(i - j) * .005 > 1 for j in pk): pk.append(i)
        if len(pk) == 3: break
    for i, p in enumerate(pk):
        c = fade(lp(crack[max(0, p * h - int(.006 * R)):][:int(.16 * R)], 4200), .002, .12)
        t = T(.28); k = sum(a * np.sin(2 * np.pi * f * t) * np.exp(-t * d) for f, a, d in ((148 + i * 9, 1, 22), (340, .5, 34), (610, .3, 48))) * np.clip(t / .002, 0, 1)
        save(f'chop_{i}', room(mix(unit(k), .5 * unit(c)), .5, .12), -16)
    thud = load('Dull_thud.ogg')
    for i in range(3):
        save(f'hit_{i}', mix(unit(fade(lp(thud, 1500), .001, .1)), .5 * unit(fade(bp(noise(.09), 500, 2600), .001, .085))), -15)
        save(f'swing_{i}', whoosh(.26 + i * .02, 420, 1100 + i * 120), -25, .5)
        s = steps(hp(load('Forest_track_2.ogg'), 70), .35)
        save(f'mow_{i}', mix(unit(whoosh(.4, 600, 2000)), .8 * unit(fade(lp(s[i + 10], 5000), .06, .2))), -22)
        save(f'pick_{i}', fade(bp(s[i + 20][:int(.24 * R)], 400, 4200), .02, .12), -24)
    b = load('Bathtub_water_splashes.ogg')
    save('splash_0', fade(lp(cut(b, 6.55, 8.2), 7000), .01, .6), -19); save('splash_1', fade(lp(cut(b, 12.3, 14), 7000), .02, .6), -19)
    o = np.zeros(int(.8 * R))
    for at, v in ((0, 1), (.2, .85), (.4, 1)):
        t = T(.2); k = sum(a * np.sin(2 * np.pi * f * t) * np.exp(-t * d) for f, a, d in ((185, 1, 32), (420, .5, 45), (760, .22, 60))) * np.clip(t / .002, 0, 1)
        i = int(at * R); o[i:i + len(k)] += v * k
    save('knock', room(o, .4, .15), -17)
    d = hp(load('Door_handle_creaking.ogg'), 120); p = np.argmax(np.convolve(d ** 2, np.ones(int(.8 * R)), 'same'))
    s = max(0, p - int(.5 * R)); save('door', fade(lp(d[s:s + int(1.1 * R)], 4500), .05, .35), -22)
    t = T(1.6); save('shot', room(lp(noise(1.6), 5000) * np.exp(-t * 26) * 1.4 + lp(noise(1.6), 500) * np.exp(-t * 9) * 4 + .8 * np.sin(2 * np.pi * (50 * t + 2.2 * (1 - np.exp(-t * 30)))) * np.exp(-t * 14), 2.2, .5, 1800), -11)
    save('click', mix(fade(bp(noise(.03), 1500, 5000), .001, .025), np.concatenate([np.zeros(int(.04 * R)), fade(bp(noise(.02), 2500, 6000), .001, .015)])), -24)
    bell = load('Church_bells_-_Leverkusen__2007.oga'); save('bells', fade(cut(bell, 18, 29), .4, 4), -17)

# ---------------------------------------------------------------- nature loops
def nature():
    amb = denoise(bp(load('20090610_0_ambience.ogg'), 900, 9000), 35, -22); wood = denoise(bp(load('Birds_forest.ogg'), 1200, 10000), 25, -16)
    L = 64; a = cut(amb, 8, 8 + L)
    a = a / np.sqrt((a ** 2).mean())
    w = fade(wood, 1.5, 2); w = w / np.sqrt((w ** 2).mean())
    for at, v in ((5, .55), (36, .4)): i = int(at * R); a[i:i + len(w)] += w * v
    save('amb_birds', loop(a, 4), -27, .4)
    # crickets: many small voices trilling at about 4.3 kHz
    L = 24; o = np.zeros(int(L * R))
    for v in range(9):
        f = rng.uniform(3900, 4700); gap = rng.uniform(.55, 1.1); vol = rng.uniform(.15, 1) ** 2; at = rng.uniform(0, 1)
        while at < L - .3:
            for q in range(3):
                t = T(.028); i = int((at + q * .042) * R); o[i:i + len(t)] += vol * np.sin(2 * np.pi * f * t) * np.sin(np.pi * t / .028) ** 2
            at += gap * rng.uniform(.95, 1.06)
    save('amb_crickets', loop(room(o, .9, .5, 6000)[:int(L * R)], 2), -33, .25)
    L = 44; t = T(L); n = noise(L)
    k = lambda p: lp(noise(L), .25) ; m1 = k(0); m1 = .5 + .5 * np.clip(m1 / m1.std() / 2, -1, 1); m2 = k(1); m2 = .5 + .5 * np.clip(m2 / m2.std() / 2, -1, 1)
    save('amb_wind', loop(lp(n, 260) * 3 * (.4 + .6 * m1) + bp(noise(L), 300, 900) * (.15 + .85 * m2 ** 2), 5), -27, .4)
    # river: a steady wash with bubbles rising in it
    L = 24; o = bp(noise(L), 250, 1500) * .5 + bp(noise(L), 1500, 4000) * .12
    for _ in range(L * 55):
        f = rng.uniform(380, 1300); s = rng.uniform(.03, .1); t = T(s); i = rng.integers(0, len(o) - len(t))
        o[i:i + len(t)] += rng.uniform(.05, .5) ** 2 * 2.2 * np.sin(2 * np.pi * (f * t + f * 1.6 * t * t)) * np.sin(np.pi * t / s)
    save('amb_river', loop(o, 3), -25, .5)
    save('amb_rain', loop(hp(cut(load('Rain_on_a_veranda_and_t.ogg'), 1, 29), 180), 4), -23, .6)

# ---------------------------------------------------------------- music: a bandura-like plucked tune
def pluck(f, s, v, bright=.5):
    n = int(np.ceil(R / f)); k = f * (n + .5) / R  # the string is a little flat, so it is read back slightly faster
    x = lp(rng.uniform(-1, 1, n * 4), 1500 + 4500 * bright)[n:2 * n]; x -= x.mean(); x /= np.abs(x).max()
    out = np.empty(int(s * R * k) + 2); buf = x.copy(); i = 0; keep = .9965 if f < 300 else .993
    while i < len(out):
        m = min(n, len(out) - i); out[i:i + m] = buf[:m]; i += n
        buf = keep * (.5 * buf + .5 * np.roll(buf, 1))
    out = np.interp(np.arange(int(s * R)) * k, np.arange(len(out)), out)
    return fade(out, .001, s * .4) * v
NOTE = {n: i for i, n in enumerate(['C', 'C#', 'D', 'Eb', 'E', 'F', 'F#', 'G', 'G#', 'A', 'Bb', 'B'])}
def hz(n): return 440 * 2 ** ((NOTE[n[:-1]] + 12 * (int(n[-1]) + 1) - 69) / 12)

def song(name, bpm, bars):
    """bars: (chord notes low to high, melody as 'note:beats' words). Three beats to the bar."""
    q = 60 / bpm; total = sum(3 for _ in bars) * q + 5; o = np.zeros(int(total * R))
    def put(x, at): i = int(max(0, at) * R); x = x[:len(o) - i]; o[i:i + len(x)] += x
    at = 0
    for b, (chord, tune) in enumerate(bars):
        c = chord.split(); put(pluck(hz(c[0]), 3.2, .5, .25), at)
        for j in range(1, 6):
            put(pluck(hz(c[1 + (j - 1) % (len(c) - 1)]), 2, rng.uniform(.13, .19), .3), at + j * q / 2 + rng.normal(0, .008))
        u = at
        for w in tune.split():
            n, d = w.split(':'); d = float(d)
            if n != '-': put(pluck(hz(n), max(1.2, d * q + .9), rng.uniform(.4, .48), .55), u + rng.normal(0, .006))
            u += d * q
        at += 3 * q
    o = room(lp(hp(o, 60), 6500), 1.9, .32, 3000)
    save(name, fade(o, .01, 3), -22, .7)

def music():
    Dm, Am, C, F, G, Gm, A7 = 'D3 A3 D4 F4', 'A2 E3 A3 C4', 'C3 G3 C4 E4', 'F2 C3 F3 A3', 'G2 D3 G3 B3', 'G2 D3 G3 Bb3', 'A2 E3 A3 C#4'
    a = [(Dm, 'A4:1 D5:1 C5:.5 A4:.5'), (C, 'G4:1 E4:1 G4:1'), (Dm, 'F4:.5 G4:.5 A4:1 F4:1'), (Am, 'E4:2 -:1'), (Dm, 'A4:1 D5:1 E5:.5 F5:.5'), (C, 'E5:1 C5:1 G4:1'), (A7, 'A4:.5 G4:.5 F4:1 E4:1'), (Dm, 'D4:3')]
    b = [(F, 'C5:1 A4:1 F4:1'), (C, 'G4:1.5 A4:.5 G4:1'), (Gm, 'Bb4:1 A4:.5 G4:.5 D5:1'), (Dm, 'A4:3'), (F, 'F5:1 E5:.5 D5:.5 C5:1'), (Gm, 'D5:1 Bb4:1 G4:1'), (A7, 'A4:1 G4:.5 F4:.5 E4:1'), (Dm, 'D4:3')]
    rest = [(Dm, '-:3'), (Am, '-:3')]
    save_end = [(Dm, 'D4:3')]
    song('music_0', 88, rest + a + a + b + a + save_end)
    c = [(Am, 'E4:1 A4:1 B4:1'), (Am, 'C5:1.5 B4:.5 A4:1'), (G, 'B4:1 G4:1 D4:1'), (Am, 'E4:3'), (C, 'E5:1 D5:.5 C5:.5 G4:1'), (G, 'D5:1 B4:1 G4:1'), (Am, 'A4:.5 B4:.5 C5:1 B4:1'), (Am, 'A4:3')]
    d = [(F, 'A4:1 C5:1 F5:1'), (C, 'E5:2 D5:.5 C5:.5'), (G, 'B4:1 D5:1 G5:1'), (Am, 'E5:3'), (F, 'F5:.5 E5:.5 D5:1 C5:1'), (C, 'G4:1 C5:1 E5:1'), (G, 'D5:1 B4:.5 A4:.5 G4:1'), (Am, 'A4:3')]
    song('music_1', 76, [(Am, '-:3')] + c + d + c + [(Am, 'A4:3')])
    # quest handed in: one rising strum
    o = np.zeros(int(2.4 * R))
    for i, n in enumerate('D4 F4 A4 D5 F5 A5'.split()):
        x = pluck(hz(n), 2, .4, .6); k = int(i * .07 * R); o[k:k + len(x)] += x[:len(o) - k]
    save('quest', room(o, 1.2, .25), -20)

if __name__ == '__main__':
    footsteps(); animals(); actions(); nature(); music()
