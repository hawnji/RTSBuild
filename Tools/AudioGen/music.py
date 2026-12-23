"""Orchestral-industrial score, written and rendered from code. Each theme has its own key, tempo, chords and motif, and
a 40-bar form (intro, A, B, break, C) that loops."""
import numpy as np

from dsp import SR, bp, fftconvolve, hp, loop, lp, norm, rng, sat, t_

MINOR, MAJOR, PHRYG = (0, 2, 3, 5, 7, 8, 10), (0, 2, 4, 5, 7, 9, 11), (0, 1, 3, 5, 7, 8, 10)
DORIAN, LYDIAN = (0, 2, 3, 5, 7, 9, 10), (0, 2, 4, 6, 7, 9, 11)

# bpm, root (midi), scale, chords A, chords B, motif (degree, beats), drive (drum weight), arp speed (notes per beat)
THEMES = {
    "menu": (84, 45, MINOR, (0, 5, 2, 6), (3, 5, 0, 4), ((0, 1.5), (2, .5), (4, 2), (3, 1.5), (2, .5), (1, 2)), 0.55, 2),
    "alliance": (116, 50, MAJOR, (0, 4, 5, 3), (3, 4, 2, 5), ((4, 1), (4, .5), (5, .5), (7, 2), (6, 1), (5, 1), (4, 2)), 0.9, 4),
    "dominion": (104, 40, PHRYG, (0, 0, 1, 0), (5, 6, 1, 0), ((0, 1), (0, .5), (1, .5), (0, 1), (-2, 1), (0, 2), (3, 1), (1, 1)), 1.15, 2),
    "militia": (120, 45, DORIAN, (0, 3, 0, 6), (2, 3, 6, 0), ((0, .5), (2, .5), (3, .5), (4, 1), (3, .5), (2, 1), (0, 1), (-1, 1), (0, 2)), 0.95, 3),
    "mirror": (100, 49, LYDIAN, (0, 1, 5, 1), (2, 5, 1, 4), ((7, 1.5), (6, .5), (4, 1), (3, 1), (4, 1.5), (1, .5), (2, 2)), 0.72, 6),
    "warlords": (92, 38, MINOR, (0, 0, 6, 5), (3, 6, 5, 0), ((0, 1.5), (0, .5), (4, 1.5), (3, .5), (2, 1), (1, 1), (0, 2)), 1.3, 2),
    "battle": (126, 45, MINOR, (0, 5, 6, 4), (3, 6, 2, 4), ((0, .5), (0, .5), (2, 1), (4, 1), (3, 1), (2, 1), (1, 1), (0, 2)), 1.05, 4),
    "tension": (78, 42, PHRYG, (0, 1, 0, 6), (0, 3, 1, 0), ((0, 3), (1, 1), (0, 2), (-1, 2)), 0.4, 2),
    "naval": (98, 47, MINOR, (0, 5, 6, 3), (5, 2, 6, 4), ((0, 1.5), (4, 1.5), (3, 1), (2, 1), (1, 1), (2, 2)), 0.8, 3),
    "finale": (134, 43, MINOR, (0, 6, 5, 4), (3, 0, 5, 4), ((4, 1), (3, .5), (2, .5), (4, 1), (7, 1), (6, 2), (5, 1), (4, 1)), 1.25, 4),
    "victory": (100, 48, MAJOR, (0, 3, 4, 0), (5, 3, 4, 4), ((0, 1), (2, .5), (4, .5), (7, 2), (5, 1), (6, 1), (7, 2)), 0.8, 2),
    "defeat": (62, 41, MINOR, (0, 5, 3, 4), (0, 6, 5, 4), ((4, 2), (3, 1), (2, 1), (1, 2), (0, 2)), 0.15, 1),
}


def hz(m):
    return 440.0 * 2 ** ((m - 69) / 12)


def saw(f, n, ph=0.0):
    """Sawtooth with softened corners (polyBLEP), to avoid harsh aliasing."""
    dt = f / SR
    x = (ph + np.arange(n) * dt) % 1.0
    y = 2 * x - 1
    a = x < dt
    u = x[a] / dt
    y[a] -= u + u - u * u - 1
    b = x > 1 - dt
    u = (x[b] - 1) / dt
    y[b] -= u * u + u + u + 1
    return y


class Song:
    def __init__(self, name):
        self.r = rng("music" + name)
        self.bpm, self.root, self.scale, self.pa, self.pb, self.motif, self.drive, self.arp = THEMES[name]
        self.beat = 60 / self.bpm
        self.short = name in ("victory", "defeat")
        self.bars = 24 if self.short else 40
        self.n = int((self.bars * 4 * self.beat + 3.0) * SR)
        self.dry = np.zeros((self.n, 2))
        self.wet = np.zeros((self.n, 2))
        self.cache = {}

    def note(self, chord, deg):
        i = chord + deg
        return self.root + self.scale[i % 7] + 12 * (i // 7)

    def put(self, sig, beat, gain, pan=0.0, send=0.3):
        i = int(beat * self.beat * SR)
        m = min(len(sig), self.n - i)
        if m <= 0 or i < 0:
            return
        g = np.array([np.cos((pan + 1) * np.pi / 4), np.sin((pan + 1) * np.pi / 4)]) * gain
        s = sig[:m, None] * g
        self.dry[i:i + m] += s
        self.wet[i:i + m] += s * send

    # ---- instruments (cached by pitch and length)
    def strings(self, m, beats, cut=1500, att=0.25, rel=0.7):
        def make():
            L = beats * self.beat
            n = int((L + rel) * SR)
            t = np.arange(n) / SR
            x = sum(saw(hz(m) * (1 + d), n, p) for d, p in ((-0.0045, .1), (0.0, .47), (0.005, .8), (0.0095, .31)))
            env = np.clip(t / att, 0, 1) * np.clip((L + rel - t) / rel, 0, 1)
            return lp(x * env, cut + hz(m)) * 0.25
        return self._c(("s", m, beats, cut, att), make)

    def brass(self, m, beats, bright=2600):
        def make():
            L = beats * self.beat
            n = int((L + 0.18) * SR)
            t = np.arange(n) / SR
            vib = 1 + 0.003 * np.sin(2 * np.pi * 5 * t) * np.clip((t - 0.3) / 0.4, 0, 1)
            ph = 2 * np.pi * np.cumsum(hz(m) * vib) / SR
            x = np.zeros(n)
            for h in range(1, 14):          # harmonics open up with loudness, as a horn does
                if hz(m) * h > 9000:
                    break
                x += np.sin(ph * h) / h ** 0.8 * np.clip(t / (0.02 + 0.012 * h), 0, 1) * np.exp(-hz(m) * h / bright) * np.exp(-t * 0.12 * h)
            return x * np.clip((L + 0.18 - t) / 0.18, 0, 1) * 0.55
        return self._c(("b", m, beats, bright), make)

    def bass(self, m, beats):
        def make():
            L = beats * self.beat
            n = int((L + 0.06) * SR)
            t = np.arange(n) / SR
            x = saw(hz(m), n) * 0.7 + saw(hz(m) * 1.006, n, .5) * 0.5
            x = lp(x, 260) * 0.8 + lp(x, 1300) * np.exp(-t / 0.09) * 0.8 + np.sin(2 * np.pi * hz(m) * t) * 0.7
            return sat(x * np.clip(t / 0.004, 0, 1) * np.exp(-t / (L * 1.4)) * np.clip((L + .06 - t) / .06, 0, 1), 1.6) * 0.6
        return self._c(("ba", m, beats), make)

    def pluck(self, m):
        def make():
            t = t_(0.42)
            x = saw(hz(m), len(t)) + saw(hz(m) * 1.008, len(t), .4)
            return (lp(x, 3000) * np.exp(-t / 0.05) + lp(x, 1100) * np.exp(-t / 0.13)) * np.clip(t / .002, 0, 1) * 0.35
        return self._c(("p", m), make)

    def drum(self, kind, v=0):
        def make():
            r = self.r
            if kind == "taiko":
                t = t_(0.9)
                f = 62 + 60 * np.exp(-t / 0.035)
                x = np.sin(2 * np.pi * np.cumsum(f * r.uniform(.97, 1.03)) / SR) * np.exp(-t / 0.2)
                return sat(x * 1.6 + lp(r.standard_normal(len(t)), 900) * np.exp(-t / 0.02) * 1.0 + bp(r.standard_normal(len(t)), 100, 420) * np.exp(-t / 0.09) * .8, 1.6)
            if kind == "kick":
                t = t_(0.4)
                x = np.sin(2 * np.pi * np.cumsum(46 + 130 * np.exp(-t / 0.02)) / SR) * np.exp(-t / 0.1)
                return sat(x * 1.8 + hp(r.standard_normal(len(t)), 2000) * np.exp(-t / 0.003) * .3, 1.8)
            if kind == "snare":
                t = t_(0.35)
                n = r.standard_normal(len(t))
                return sat(bp(n, 900, 7500) * np.exp(-t / 0.055) * 1.1 + np.sin(2 * np.pi * 190 * t) * np.exp(-t / 0.04) + bp(n, 250, 900) * np.exp(-t / 0.05), 1.5)
            if kind == "metal":             # anvil hit for the Dominion's foundries
                t = t_(0.9)
                return sum(np.sin(2 * np.pi * f * t) * np.exp(-t / d) for f, d in ((523, .2), (1187, .14), (1723, .1), (2890, .06))) * 0.4 \
                    + hp(r.standard_normal(len(t)), 3000) * np.exp(-t / 0.006) * .5
            if kind == "hat":
                t = t_(0.09)
                return hp(r.standard_normal(len(t)), 7000) * np.exp(-t / 0.018) * .5
            t = t_(2.6)                     # crash
            return hp(r.standard_normal(len(t)), 3200) * np.exp(-t / 0.65) * np.clip(t / .003, 0, 1) * .45
        return self._c((kind, v), make)

    def _c(self, k, make):
        if k not in self.cache:
            self.cache[k] = make()
        return self.cache[k]

    # ---- arrangement
    def section(self, bar0, bars, prog, pad=1.0, bass=0.0, drums=0.0, melody=0.0, counter=0.0, arp=0.0, high=0.0, stabs=0.0):
        r, name_metal = self.r, self.scale is PHRYG
        for b in range(bars):
            c = prog[b % len(prog)]
            at = (bar0 + b) * 4
            for k, (d, pan) in enumerate(((0, -.5), (2, .5), (4, -.2), (7, .3))):
                if pad:
                    self.put(self.strings(self.note(c, d) + 12, 4, 1100), at, 0.075 * pad, pan, .5)
            if pad:
                self.put(self.strings(self.note(c, 0), 4, 700), at, 0.12 * pad, 0, .3)
            if high:
                for d, pan in ((4, .6), (9, -.6)):
                    self.put(self.strings(self.note(c, d) + 24, 4, 3000, .5), at, 0.05 * high, pan, .7)
            if bass:
                pat = (0, .5, 1, 1.5, 2, 2.5, 3, 3.5) if self.drive > .7 else (0, 1.5, 2, 3)
                ln = .5 if self.drive > .7 else 1
                for s in pat:
                    d = 7 if s == 3.5 else (4 if s == 2.5 and not name_metal else 0)
                    self.put(self.bass(self.note(c, d) - 12, ln), at + s, 0.17 * bass * (1.12 if s % 1 == 0 else .9), 0, .06)
            if stabs:
                for s in ((0, 1.5, 3) if b % 2 == 0 else (0, 2.5)):
                    for d, pan in ((0, -.3), (4, 0), (7, .3)):
                        self.put(self.brass(self.note(c, d), .5, 1700), at + s, 0.075 * stabs, pan, .45)
            if arp:
                step = 1 / self.arp
                seq = (0, 4, 7, 9, 11, 9, 7, 4)
                for i in range(4 * self.arp):
                    self.put(self.pluck(self.note(c, seq[i % 8]) + 12), at + i * step, 0.075 * arp * (1.2 if i % self.arp == 0 else .8), .5 * np.sin(i * .9), .4)
            if drums:
                g = drums * self.drive
                for s in (0, 2) if self.drive < .7 else (0, 1.5, 2, 3.5):
                    self.put(self.drum("taiko", int(s) % 2), at + s, 0.24 * g * (1 if s == 0 else .75), -.15, .35)
                if self.drive > .7:
                    for s in (0, 1, 2, 3):
                        self.put(self.drum("kick"), at + s, 0.2 * g, 0, .05)
                    for s in (1, 3):
                        self.put(self.drum("snare", s), at + s, 0.15 * g, .1, .3)
                    for i in range(16):
                        ghost = r.random() < .35
                        if i % 4 != 0 and ghost:
                            self.put(self.drum("snare", 1), at + i / 4, 0.045 * g, .15, .3)
                        if i % 2 == 0:
                            self.put(self.drum("hat", i % 3), at + i / 4, 0.055 * g * (1.2 if i % 4 == 2 else .7), .35, .1)
                if name_metal and self.drive > .7:
                    self.put(self.drum("metal"), at + 1, 0.06 * g, .5, .5)
                    self.put(self.drum("metal"), at + 3, 0.075 * g, .5, .5)
                if b % 8 == 0:
                    self.put(self.drum("crash"), at, 0.12 * g, .3, .4)
                if b == bars - 1:           # fill into the next section
                    for i in range(8):
                        self.put(self.drum("taiko", i % 2), at + 2 + i / 4, 0.09 * g * (1 + i * .13), -.4 + i * .1, .4)
        if melody or counter:
            span = sum(d for _, d in self.motif)
            for rep in range(int(bars * 4 / span)):
                pos = bar0 * 4 + rep * span
                for i, (deg, ln) in enumerate(self.motif):
                    c = prog[int((pos - bar0 * 4) // 4) % len(prog)]
                    shift = c if rep % 2 == 0 else (c if i < len(self.motif) - 2 else c + 2)
                    if melody:
                        self.put(self.brass(self.note(shift, deg) + 12, ln * .94), pos, 0.15 * melody, -.1, .45)
                        self.put(self.brass(self.note(shift, deg), ln * .94, 1800), pos, 0.09 * melody, -.25, .45)
                    if counter:
                        self.put(self.strings(self.note(shift, deg + 2) + 24, ln, 3400, .05, .2), pos, 0.075 * counter, .4, .6)
                    pos += ln

    def render(self):
        a, b = self.pa, self.pb
        if self.short:
            self.section(0, 8, a, pad=1, melody=1, drums=.7, bass=.6, high=.5)
            self.section(8, 8, b, pad=1, melody=1, counter=.9, drums=.9, bass=.8, high=.8)
            self.section(16, 8, a, pad=1, high=.8, arp=.5)
        else:
            self.section(0, 4, a, pad=.9, arp=.7, drums=.35)
            self.section(4, 4, a, pad=.8, arp=.6, bass=.9, drums=.6)
            self.section(8, 8, a, pad=.8, bass=1, drums=.9, melody=1, stabs=.4)
            self.section(16, 8, b, pad=.9, bass=1, drums=1, melody=.35, counter=1, stabs=.7, high=.5)
            self.section(24, 8, b, pad=1, arp=1, drums=.25, high=.9)
            self.section(32, 8, a, pad=.9, bass=1, drums=1.05, melody=1, counter=.8, stabs=.9, high=.6)
        ir_n = int(2.4 * SR)
        t = np.arange(ir_n) / SR
        out = self.dry
        for ch in range(2):
            ir = lp(self.r.standard_normal(ir_n), 3800) * np.exp(-t / 0.55) * np.clip(t / .015, 0, 1)
            ir /= np.sqrt(np.sum(ir ** 2))
            out[:, ch] += hp(fftconvolve(self.wet[:, ch], ir)[: self.n], 160)
        out = hp(out, 42)
        out += 0.7 * hp(out, 900, 1)                # presence
        body = int(self.bars * 4 * self.beat * SR)
        out[: self.n - body] += out[body:]          # the reverb tail of the end rings on over the start
        out = out[:body]
        out = out / np.percentile(np.abs(out), 99.7)
        return norm(np.tanh(out * 0.75), 0.85)


def render(name):
    return Song(name).render()
