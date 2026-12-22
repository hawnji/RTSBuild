"""Small synthesis toolbox: noise, filters, envelopes, reverb and file output. Everything is mono float at 44.1 kHz
unless a function says otherwise."""
import os
import subprocess

import numpy as np
from scipy.signal import butter, fftconvolve, sosfilt

SR = 44100


def rng(name):
    """A repeatable random source per sound, so a rebuild gives the same files."""
    return np.random.default_rng(sum((i + 1) * ord(c) for i, c in enumerate(name)))


def t_(sec):
    return np.arange(int(sec * SR)) / SR


def noise(r, sec):
    return r.standard_normal(int(sec * SR)) * 0.5


def lp(x, f, order=2):
    return sosfilt(butter(order, min(f, SR * 0.45), "low", fs=SR, output="sos"), x, axis=0)


def hp(x, f, order=2):
    return sosfilt(butter(order, f, "high", fs=SR, output="sos"), x, axis=0)


def bp(x, lo, hi, order=2):
    return sosfilt(butter(order, [lo, min(hi, SR * 0.45)], "band", fs=SR, output="sos"), x, axis=0)


def decay(sec, tau, attack=0.0006):
    t = t_(sec)
    return np.exp(-t / tau) * np.clip(t / attack, 0, 1)


def sweep(sec, f0, f1, tau):
    """Sine that falls (or rises) from f0 to f1 with time constant tau."""
    t = t_(sec)
    f = f1 + (f0 - f1) * np.exp(-t / tau)
    return np.sin(2 * np.pi * np.cumsum(f) / SR)


def fit(x, n):
    return x[:n] if len(x) >= n else np.concatenate([x, np.zeros(n - len(x))])


def mix(sec, *layers):
    """layers: (signal, gain, start seconds)."""
    out = np.zeros(int(sec * SR))
    for sig, gain, at in layers:
        i = int(at * SR)
        n = min(len(sig), len(out) - i)
        if n > 0:
            out[i:i + n] += sig[:n] * gain
    return out


def reverb(x, r, sec=1.2, wet=0.25, dark=2500, pre=0.012, echoes=()):
    """Outdoor-style tail: filtered noise that gets darker, plus optional discrete echoes (delay, gain)."""
    n = int(sec * SR)
    t = np.arange(n) / SR
    ir = lp(r.standard_normal(n), dark) * np.exp(-t / (sec * 0.22)) + 1.6 * lp(r.standard_normal(n), dark * 0.3) * np.exp(-t / (sec * 0.35))
    ir[: int(pre * SR)] = 0
    ir /= np.sqrt(np.sum(ir ** 2)) + 1e-9
    for d, g in echoes:
        ir[min(n - 1, int(d * SR))] += g
    tail = fftconvolve(x, ir)[: len(x) + n]
    out = tail * wet
    out[: len(x)] += x
    return out


def sat(x, drive=2.0):
    return np.tanh(x * drive) / np.tanh(drive)


def norm(x, peak=0.9):
    return x * (peak / (np.max(np.abs(x)) + 1e-9))


def fade(x, a=0.002, b=0.02):
    x = x.copy()
    na, nb = int(a * SR), int(b * SR)
    if na:
        x[:na] = (x[:na].T * np.linspace(0, 1, na)).T
    if nb:
        x[-nb:] = (x[-nb:].T * np.linspace(1, 0, nb)).T
    return x


def trim(x, floor=0.0012):
    """Cuts the inaudible end of a tail."""
    a = np.abs(x) if x.ndim == 1 else np.max(np.abs(x), axis=1)
    idx = np.nonzero(a > floor)[0]
    return x[: min(len(x), idx[-1] + int(0.03 * SR))] if len(idx) else x


def loop(x, cross=0.4):
    """Equal-power crossfade of the end into the start: the result repeats without a click."""
    n = int(cross * SR)
    k = np.linspace(0, np.pi / 2, n)
    if x.ndim == 2:
        k = k[:, None]
    head = x[:n] * np.sin(k) + x[-n:] * np.cos(k)
    return np.concatenate([head, x[n:-n]])


def grains(r, sec, count, lo, hi, tau=0.012, bias=1.6):
    """Scattered tiny clicks: falling debris, crackle, fire."""
    out = np.zeros(int(sec * SR))
    for _ in range(count):
        at = (r.random() ** bias) * sec * 0.95
        f = np.exp(r.uniform(np.log(lo), np.log(hi)))
        ln = tau * r.uniform(0.4, 2.2)
        g = noise(r, ln * 5) * np.exp(-t_(ln * 5) / ln)
        g = g * 0.6 + np.sin(2 * np.pi * f * np.arange(len(g)) / SR) * np.exp(-np.arange(len(g)) / SR / ln) * 0.5
        i = int(at * SR)
        n = min(len(g), len(out) - i)
        out[i:i + n] += g[:n] * r.uniform(0.15, 1.0) * (1 - at / sec)
    return out


def save(path, x, quality=4, rate=SR):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    ch = 1 if x.ndim == 1 else 2
    pcm = (np.clip(x, -1, 1) * 32767).astype("<i2").tobytes()
    subprocess.run(["ffmpeg", "-v", "error", "-y", "-f", "s16le", "-ar", str(SR), "-ac", str(ch), "-i", "-", "-ar", str(rate),
                    "-map_metadata", "-1", "-fflags", "+bitexact", "-flags:a", "+bitexact", "-c:a", "libvorbis", "-q:a", str(quality), path],
                   input=pcm, check=True)
