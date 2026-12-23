"""Sound effects. Each entry in SFX is key -> (variations, function(r, variation) -> signal).
File names are <key>_<n>.ogg; the game picks one at random."""
import numpy as np

from dsp import (SR, bp, decay, fade, fit, grains, hp, loop, lp, mix, noise, norm, reverb, rng, sat, sweep, t_, trim)

SFX = {}


def sfx(key, n=1):
    def reg(fn):
        SFX[key] = (n, fn)
        return fn
    return reg


# ------------------------------------------------------------------------------------------------ guns

def gun(r, sec, crack=(900, 7000, 0.012), body=(180, 1100, 0.035), thump=(150, 55, 0.03, 0.05), mech=0.12, drive=3.0,
        tail=0.7, wet=0.22, dark=2600, echo=0.0):
    """Muzzle blast: a sharp crack, a mid 'body', a low thump that drops in pitch, the action cycling, and an outdoor tail."""
    j = r.uniform(0.93, 1.07)
    c = bp(noise(r, sec), crack[0] * j, crack[1] * j) * decay(sec, crack[2], 0.0002)
    b = bp(noise(r, sec), body[0] * j, body[1] * j) * decay(sec, body[2])
    th = sweep(sec, thump[0] * j, thump[1] * j, thump[2]) * decay(sec, thump[3])
    x = sat(c * 3.6 + b * 2.2 + th * 0.55, drive)
    if mech:
        m = np.zeros(len(x))
        for k in range(2):
            i = int((0.03 + 0.03 * k + r.uniform(0, 0.008)) * SR)
            f = r.uniform(2200, 4200)
            g = np.sin(2 * np.pi * f * t_(0.03)) * decay(0.03, 0.005) + noise(r, 0.03) * decay(0.03, 0.003)
            m[i:i + len(g)] += g[: max(0, len(m) - i)]
        x = x + m * mech
    e = ((0.11, echo), (0.23, echo * 0.6)) if echo else ()
    return norm(trim(fade(reverb(x, r, tail, wet, dark, echoes=e))))


sfx("rifle", 4)(lambda r, v: gun(r, 0.22, tail=0.8, wet=0.25))
sfx("rifle_heavy", 4)(lambda r, v: gun(r, 0.26, crack=(650, 5200, 0.014), body=(140, 850, 0.05), thump=(130, 48, 0.035, 0.07), tail=0.9, wet=0.28))
sfx("pistol", 3)(lambda r, v: gun(r, 0.18, crack=(1200, 8000, 0.008), body=(300, 1500, 0.022), thump=(190, 80, 0.02, 0.03), tail=0.5, wet=0.18))
sfx("sniper", 3)(lambda r, v: gun(r, 0.5, crack=(900, 9000, 0.02), body=(120, 900, 0.07), thump=(120, 40, 0.05, 0.1), tail=2.0, wet=0.42, dark=2000, echo=0.14, mech=0.05))
sfx("shotgun", 3)(lambda r, v: gun(r, 0.4, crack=(500, 4500, 0.022), body=(110, 700, 0.075), thump=(110, 42, 0.05, 0.1), tail=0.9, wet=0.28))


def burst(r, shots, gap, **k):
    """Automatic fire: several shots with small timing and level differences."""
    one = [gun(np.random.default_rng(r.integers(1 << 30)), 0.12, wet=0.0, tail=0.05, **k) for _ in range(3)]
    sec = shots * gap + 0.2
    x = mix(sec, *[(one[i % 3], r.uniform(0.75, 1.0), max(0, i * gap + r.uniform(-0.004, 0.004))) for i in range(shots)])
    return norm(trim(fade(reverb(x, r, 0.7, 0.2, 2400))))


sfx("smg", 3)(lambda r, v: burst(r, 3, 0.07, crack=(1100, 7500, 0.008), body=(260, 1400, 0.022), thump=(170, 75, 0.02, 0.025)))
sfx("mg", 4)(lambda r, v: burst(r, 3, 0.085, crack=(800, 6500, 0.01), body=(180, 1000, 0.03), thump=(140, 55, 0.025, 0.04)))
sfx("mg_heavy", 4)(lambda r, v: burst(r, 3, 0.11, crack=(500, 4800, 0.014), body=(120, 750, 0.045), thump=(115, 42, 0.03, 0.06)))
sfx("minigun", 3)(lambda r, v: burst(r, 9, 0.03, crack=(700, 5500, 0.008), body=(150, 900, 0.02), thump=(120, 55, 0.02, 0.025), mech=0.0))
sfx("autocannon", 4)(lambda r, v: gun(r, 0.32, crack=(420, 4200, 0.016), body=(95, 620, 0.06), thump=(115, 38, 0.04, 0.09), tail=0.9, wet=0.26, mech=0.2))


@sfx("flak", 3)
def flak(r, v):
    a = gun(r, 0.3, crack=(400, 4000, 0.016), body=(100, 700, 0.05), thump=(120, 40, 0.04, 0.08), tail=0.6, wet=0.2)
    b = boom(r, 0.7, 0.5, 14)
    return norm(mix(1.3, (a, 0.8, 0), (b, 0.55, 0.28)))


def cannon(r, sec, low=1.0, tail=1.8, wet=0.35, ring=0.12, echo=0.1):
    j = r.uniform(0.94, 1.06)
    blast = bp(noise(r, sec), 250 * j, 5000) * decay(sec, 0.02, 0.0003)
    body = lp(noise(r, sec), 520 / low * j) * decay(sec, 0.11 * low)
    th = sweep(sec, 150 / low ** 0.6 * j, 50 / low ** 0.25, 0.05 * low) * decay(sec, 0.2 * low)
    # breech and barrel ring
    rg = sum(np.sin(2 * np.pi * f * j * t_(sec)) * decay(sec, 0.07) for f in (412, 655, 1090)) * ring
    x = sat(blast * 4.0 + body * 4.6 + th * 0.9 + rg, 2.6)
    return norm(trim(fade(reverb(x, r, tail, wet, 1500, echoes=((0.16, echo), (0.34, echo * 0.6))))))


sfx("cannon", 4)(lambda r, v: cannon(r, 0.7))
sfx("cannon_heavy", 3)(lambda r, v: cannon(r, 0.9, 1.35, 2.2, 0.4))
sfx("cannon_huge", 3)(lambda r, v: cannon(r, 1.3, 1.8, 2.8, 0.45, 0.08, 0.16))
sfx("naval_gun", 3)(lambda r, v: cannon(r, 0.95, 1.4, 2.6, 0.48, 0.16, 0.18))
sfx("naval_huge", 3)(lambda r, v: cannon(r, 1.5, 2.0, 3.2, 0.5, 0.1, 0.22))
sfx("artillery", 3)(lambda r, v: cannon(r, 1.0, 1.5, 2.6, 0.45, 0.1, 0.2))
sfx("artillery_heavy", 3)(lambda r, v: cannon(r, 1.3, 1.9, 3.0, 0.5, 0.1, 0.22))


@sfx("mortar_huge", 2)
def mortar(r, v):
    """Hollow launch tube."""
    s = 0.9
    tube = sum(np.sin(2 * np.pi * f * t_(s)) * decay(s, 0.16) * g for f, g in ((74, 1.0), (148, 0.6), (231, 0.3)))
    x = sat(tube * 1.1 + bp(noise(r, s), 90, 900) * decay(s, 0.06) * 3 + sweep(s, 110, 34, 0.08) * decay(s, 0.25), 2.2)
    return norm(trim(fade(reverb(x, r, 2.4, 0.42, 1300, echoes=((0.2, 0.15),)))))


# ------------------------------------------------------------------------------------------------ explosions

def boom(r, sec, size, debris, water=False):
    """size 0.4 (grenade) .. 3 (superweapon). Bands of noise that decay at different speeds make the sound darken."""
    j = r.uniform(0.92, 1.08)
    x = np.zeros(int(sec * SR))
    for lo, hi, tau, g in ((1800, 9000, 0.045, 1.8), (600, 2200, 0.11, 2.3), (200, 800, 0.2, 2.9), (70, 260, 0.34, 2.9)):
        swell = 1 + 0.35 * lp(noise(r, sec), 9) * 6
        x += bp(noise(r, sec), lo * j, hi * j) * decay(sec, tau * size ** 0.8, 0.001) * g * swell
    x += sweep(sec, 120 / size ** 0.3, 44 / size ** 0.15, 0.1 * size) * decay(sec, 0.22 * size) * 0.9
    if size > 1:        # a second, later pressure wave gives big blasts weight
        i = int(0.07 * size * SR)
        x[i:] += (lp(noise(r, sec), 180) * decay(sec, 0.35 * size, 0.03) * 5)[: len(x) - i]
    x = sat(x, 1.9)
    if debris:
        x = x + fit(np.concatenate([np.zeros(int(0.12 * SR)), grains(r, sec * 0.8, debris, 300, 3800)]), len(x)) * (0.16 if not water else 0.05)
    if water:
        x = lp(x, 1500) + bp(noise(r, sec), 900, 6000) * np.sin(np.clip(t_(sec) / (sec * 0.7), 0, 1) * np.pi) ** 2 * 0.35
    return norm(trim(fade(reverb(x, r, min(3.5, 1.0 + size), 0.3, 1400, echoes=((0.19, 0.08), (0.41, 0.05))), 0.0005, 0.2)))


sfx("explosion_small", 4)(lambda r, v: boom(r, 0.9, 0.5, 14))
sfx("explosion_medium", 4)(lambda r, v: boom(r, 1.6, 1.0, 34))
sfx("explosion_large", 3)(lambda r, v: boom(r, 2.6, 1.7, 70))
sfx("explosion_huge", 2)(lambda r, v: boom(r, 5.0, 3.0, 130))
sfx("depthcharge", 2)(lambda r, v: boom(r, 1.8, 1.2, 0, True))


@sfx("building_collapse", 3)
def collapse(r, v):
    s = 4.0
    rumble = lp(noise(r, s), 170) * np.clip(t_(s) / 0.15, 0, 1) * np.exp(-t_(s) / 1.1) * 6
    blast = fit(boom(r, 2.4, 1.6, 0), int(s * SR))
    rubble = grains(r, s, 260, 160, 2200, 0.025, 1.1)
    metal = np.zeros(int(s * SR))
    for _ in range(9):
        i = int(r.uniform(0.2, 2.4) * SR)
        f = r.uniform(180, 900)
        g = sum(np.sin(2 * np.pi * f * m * t_(0.7)) * decay(0.7, 0.12 / m) for m in (1, 2.76, 5.4)) * r.uniform(0.1, 0.4)
        metal[i:i + len(g)] += g[: len(metal) - i]
    return norm(trim(fade(reverb(sat(blast * 0.9 + rumble * 0.6 + rubble * 0.5 + metal * 0.3, 1.5), r, 1.8, 0.25, 1500), 0.001, 0.5)))


@sfx("splash", 3)
def splash(r, v):
    s = 1.1
    t = t_(s)
    x = bp(noise(r, s), 500, 5200) * np.clip(t / 0.03, 0, 1) * np.exp(-t / 0.22) + lp(noise(r, s), 260) * decay(s, 0.08) * 3
    bub = np.zeros(len(x))
    for _ in range(22):
        i = int(r.uniform(0.08, 0.85) * SR)
        f = r.uniform(400, 1300)
        n = int(0.05 * SR)
        g = np.sin(2 * np.pi * np.cumsum(np.linspace(f, f * 1.7, n)) / SR) * np.hanning(n) * r.uniform(0.05, 0.25)
        bub[i:i + n] += g[: len(bub) - i]
    return norm(fade(x + bub, 0.001, 0.2), 0.8)


@sfx("impact", 4)
def impact(r, v):
    s = 0.35
    f = r.uniform(1700, 3400)
    ping = sum(np.sin(2 * np.pi * f * m * t_(s)) * decay(s, 0.035 / m) for m in (1, 1.51, 2.3)) * 0.22
    return norm(fade(bp(noise(r, s), 700, 7000) * decay(s, 0.012) * 2 + ping + lp(noise(r, s), 400) * decay(s, 0.03) * 1.5), 0.75)


@sfx("crush", 2)
def crush(r, v):
    s = 0.6
    return norm(fade(grains(r, s, 60, 150, 1600, 0.016, 1.0) + lp(noise(r, s), 300) * decay(s, 0.12, 0.01) * 3), 0.8)


@sfx("unload", 2)
def unload(r, v):
    """Ore that slides out of a tipped bed into a steel pit."""
    s = 2.4
    t = t_(s)
    env = np.clip(t / 0.25, 0, 1) * np.clip((s - t) / 0.9, 0, 1)
    slide = bp(noise(r, s), 350, 2600) * env * 0.5 + lp(noise(r, s), 200) * env * 2.2
    stones = grains(r, s, 420, 300, 2400, 0.018, 1.4) * env
    gate = np.zeros(len(t))
    for at, f in ((0.05, 310), (0.13, 240)):
        g = sum(np.sin(2 * np.pi * f * r.uniform(0.95, 1.05) * m * t_(0.4)) * decay(0.4, 0.07 / m) for m in (1, 2.76, 5.4)) * 0.4
        gate[int(at * SR):int(at * SR) + len(g)] += g
    return norm(fade(slide * 0.5 + stones + gate * 0.5, 0.005, 0.3), 0.75)


# ------------------------------------------------------------------------------------------------ rockets, energy, flame

def rocket(r, sec, lo=180, hi=2600, tau=0.3, pop=1.0, wob=0.0):
    t = t_(sec)
    roar = np.zeros(len(t))
    for k, (a, b) in enumerate(((hi * 0.5, hi * 2), (lo * 2, hi * 0.6), (lo * 0.4, lo * 2.2))):
        roar += bp(noise(r, sec), a, b) * np.exp(-t / (tau * (0.6 + 0.5 * k))) * (0.9 + 0.5 * k)
    roar *= np.clip(t / 0.02, 0, 1) * (1 + wob * np.sin(2 * np.pi * 31 * t))
    p = bp(noise(r, 0.15), 200, 3500) * decay(0.15, 0.02) * 2.5 + sweep(0.15, 140, 50, 0.03) * decay(0.15, 0.04)
    return norm(trim(fade(reverb(sat(mix(sec, (roar, 2.0, 0), (p, pop, 0)), 1.8), r, 1.4, 0.28, 2200), 0.0005, 0.1)))


sfx("rocket", 4)(lambda r, v: rocket(r, 1.0))
sfx("missile_aa", 3)(lambda r, v: rocket(r, 1.0, 320, 4200, 0.26))
sfx("cruise_missile", 2)(lambda r, v: rocket(r, 2.2, 120, 1800, 0.7, 1.3, 0.15))


@sfx("rocket_salvo", 3)
def salvo(r, v):
    one = [rocket(r, 0.9, 200, 2800, 0.22) for _ in range(3)]
    return norm(mix(2.2, *[(one[i % 3], r.uniform(0.7, 1), i * 0.14 + r.uniform(0, 0.03)) for i in range(4)]))


@sfx("torpedo", 2)
def torpedo(r, v):
    s = 1.3
    hiss = bp(noise(r, s), 300, 2400) * decay(s, 0.12, 0.01) * 2
    prop = lp(noise(r, s), 320) * (0.6 + 0.4 * np.sin(2 * np.pi * 24 * t_(s))) * np.exp(-t_(s) / 0.6) * 4
    return norm(fade(mix(1.8, (hiss + prop, 1, 0), (splash(r, v), 0.7, 0.2)), 0.002, 0.3))


@sfx("bomb", 3)
def bomb(r, v):
    """Falling whistle."""
    s = 0.9
    t = t_(s)
    f = np.linspace(1500, 620, len(t)) * r.uniform(0.92, 1.08)
    w = np.sin(2 * np.pi * np.cumsum(f) / SR) * 0.35 + bp(noise(r, s), 500, 2200) * 0.5
    return norm(fade(w * np.sin(np.pi * np.clip(t / s, 0, 1)) ** 0.8, 0.02, 0.05), 0.55)


def rail(r, s, low):
    t = t_(s)
    crack = hp(noise(r, s), 1500) * decay(s, 0.012, 0.0002) * 2.5
    mod = np.sin(2 * np.pi * np.cumsum(180 + 900 * np.exp(-t / 0.06)) / SR)
    zing = np.sin(2 * np.pi * np.cumsum(500 / low + 3600 / low * np.exp(-t / 0.07)) / SR + mod * 3.2) * decay(s, 0.13 * low)
    th = sweep(s, 150 / low, 34, 0.05 * low) * decay(s, 0.16 * low)
    fizz = bp(noise(r, s), 3000, 9000) * (r.random(len(t)) > 0.6) * np.exp(-t / 0.18) * 0.5
    return norm(trim(fade(reverb(sat(crack + zing * 0.6 + th * 1.4 + fizz, 2.0), r, 1.8, 0.35, 3200, echoes=((0.14, 0.1),)))))


sfx("railgun", 3)(lambda r, v: rail(r, 0.7, 1.0))
sfx("railgun_heavy", 3)(lambda r, v: rail(r, 1.0, 1.6))


@sfx("arc", 4)
def arc(r, v):
    s = 0.75
    t = t_(s)
    gate = lp((r.random(len(t)) > 0.9985).astype(float), 220) * 60
    buzz = np.sign(np.sin(2 * np.pi * 110 * t + 2.5 * lp(noise(r, s), 60) * 8)) * 0.35
    x = (bp(noise(r, s), 1200, 9500) * 1.8 + buzz) * (0.35 + np.clip(gate, 0, 1.6)) * decay(s, 0.22, 0.001)
    x += hp(noise(r, s), 900) * decay(s, 0.01) * 3
    return norm(trim(fade(reverb(sat(x, 2.2), r, 0.9, 0.22, 4000))))


@sfx("thermal", 3)
def thermal(r, v):
    s = 0.9
    t = t_(s)
    hum = sum(np.sin(2 * np.pi * f * t + 1.5 * np.sin(2 * np.pi * 6 * t)) / (k + 1) for k, f in enumerate((92, 184, 279, 553)))
    x = hum * 0.5 * np.clip(t / 0.05, 0, 1) * np.exp(-t / 0.3) + bp(noise(r, s), 400, 3800) * np.clip(t / 0.03, 0, 1) * np.exp(-t / 0.25)
    return norm(fade(sat(x, 1.8), 0.002, 0.1), 0.8)


@sfx("flame", 4)
def flame(r, v):
    s = 0.85
    t = t_(s)
    flut = 0.7 + 1.8 * lp(noise(r, s), 16) * 4
    x = (bp(noise(r, s), 90, 900) * 2.4 + bp(noise(r, s), 900, 4200) * 0.55) * np.clip(flut, 0.1, 2) * np.clip(t / 0.05, 0, 1) * np.clip((s - t) / 0.35, 0, 1)
    return norm(fade(sat(x, 1.6), 0.005, 0.05), 0.75)


@sfx("lance")
def lance(r, v):
    """Orbital beam."""
    s = 3.6
    t = t_(s)
    beam = np.sin(2 * np.pi * np.cumsum(70 + 2200 * np.exp(-t / 0.35)) / SR + 2.2 * np.sin(2 * np.pi * 47 * t))
    x = beam * np.exp(-t / 1.1) * 0.8 + bp(noise(r, s), 1500, 9000) * np.exp(-t / 0.7) * 1.1 + lp(noise(r, s), 140) * np.exp(-t / 1.3) * 5
    return norm(fade(reverb(sat(x, 2), r, 2.5, 0.35, 2500), 0.001, 0.4))


@sfx("emp")
def emp(r, v):
    s = 2.0
    t = t_(s)
    x = np.sin(2 * np.pi * np.cumsum(45 + 1700 * np.exp(-t / 0.22)) / SR + 3 * np.sin(2 * np.pi * 90 * t)) * np.exp(-t / 0.55)
    return norm(fade(reverb(sat(x + bp(noise(r, s), 2500, 9000) * np.exp(-t / 0.25) * 0.8, 1.8), r, 2.0, 0.4, 3500), 0.001, 0.3))


@sfx("superweapon_charge")
def charge(r, v):
    s = 3.2
    t = t_(s)
    f = 50 + 720 * (t / s) ** 2.2
    ph = 2 * np.pi * np.cumsum(f) / SR
    x = (np.sin(ph) + 0.5 * np.sin(ph * 1.5) + 0.35 * np.sin(ph * 2.01)) * (0.2 + 0.8 * t / s)
    x += bp(noise(r, s), 300, 4500) * (t / s) ** 2 * 0.8
    return norm(fade(reverb(sat(x * 0.7, 1.6), r, 1.6, 0.3, 3000), 0.05, 0.6))


# ------------------------------------------------------------------------------------------------ interface

def bell(f, s, tau, bright=0.4):
    t = t_(s)
    return (np.sin(2 * np.pi * f * t) + bright * np.sin(2 * np.pi * f * 2.0 * t) * np.exp(-t / (tau * 0.5))
            + bright * 0.5 * np.sin(2 * np.pi * f * 3.01 * t) * np.exp(-t / (tau * 0.25))) * decay(s, tau, 0.003)


def chime(r, notes, gap, tau=0.22, wet=0.2, peak=0.6):
    s = len(notes) * gap + tau * 4
    return norm(trim(fade(reverb(mix(s, *[(bell(f, tau * 4, tau), 0.6, i * gap) for i, f in enumerate(notes)]), r, 0.9, wet, 5000), 0.001, 0.05)), peak)


@sfx("click", 2)
def click(r, v):
    s = 0.07
    return norm(fade(bp(noise(r, s), 1800, 7000) * decay(s, 0.004) * 1.5 + np.sin(2 * np.pi * (820 + 90 * v) * t_(s)) * decay(s, 0.012) * 0.5
                     + np.sin(2 * np.pi * 210 * t_(s)) * decay(s, 0.015) * 0.5, 0.0005), 0.5)


@sfx("click_soft", 2)
def click_soft(r, v):
    s = 0.06
    return norm(fade(np.sin(2 * np.pi * (560 + 60 * v) * t_(s)) * decay(s, 0.011) + bp(noise(r, s), 900, 3500) * decay(s, 0.004) * 0.7, 0.0005), 0.35)


sfx("build_start")(lambda r, v: chime(r, (392, 587), 0.08, 0.12, 0.15, 0.5))
sfx("ready")(lambda r, v: chime(r, (523, 784, 1047), 0.09, 0.2, 0.25, 0.55))
sfx("promote")(lambda r, v: chime(r, (587, 784, 988, 1175), 0.075, 0.25, 0.3, 0.55))
sfx("money")(lambda r, v: chime(r, (1568, 2093), 0.045, 0.06, 0.1, 0.4))
sfx("heal")(lambda r, v: chime(r, (880, 1319), 0.09, 0.16, 0.3, 0.35))


@sfx("denied")
def denied(r, v):
    s = 0.13
    b = lp(np.sign(np.sin(2 * np.pi * 165 * t_(s))) + np.sign(np.sin(2 * np.pi * 174 * t_(s))), 1300) * decay(s, 0.09, 0.003)
    return norm(fade(mix(0.36, (b, 0.5, 0), (b, 0.5, 0.15))), 0.5)


@sfx("place", 2)
def place(r, v):
    """Heavy prefab set down: thud, metal clank, settling dust."""
    s = 1.1
    clank = sum(np.sin(2 * np.pi * f * t_(s)) * decay(s, 0.09) for f in (310, 497, 842, 1270)) * 0.16
    x = sweep(s, 105, 36, 0.05) * decay(s, 0.16) * 1.4 + lp(noise(r, s), 420) * decay(s, 0.09) * 3.5 + clank + bp(noise(r, s), 700, 3500) * np.exp(-t_(s) / 0.3) * 0.14
    return norm(trim(fade(reverb(sat(x, 1.8), r, 0.9, 0.22, 1800))), 0.8)


@sfx("sell")
def sell(r, v):
    s = 0.9
    rat = mix(s, *[(bp(noise(r, 0.05), 900, 5000) * decay(0.05, 0.008), 0.9, 0.05 * i) for i in range(7)])
    return norm(rat + fit(chime(r, (988, 784, 1319), 0.09, 0.14), len(rat)) * 0.7, 0.55)


@sfx("alarm")
def alarm(r, v):
    s = 1.7
    t = t_(s)
    f = 430 + 210 * np.clip(np.sin(2 * np.pi * 1.2 * t - 1.2) * 1.6, -1, 1)
    ph = 2 * np.pi * np.cumsum(f) / SR
    x = lp(np.sign(np.sin(ph)) * 0.5 + np.sin(ph), 2200)
    return norm(fade(reverb(x * np.clip((s - t) / 0.3, 0, 1), r, 1.4, 0.35, 2200), 0.03, 0.3), 0.55)


@sfx("power_down")
def power_down(r, v):
    s = 1.5
    t = t_(s)
    ph = 2 * np.pi * np.cumsum(38 + 330 * np.exp(-t / 0.45)) / SR
    x = (np.sin(ph) + 0.5 * np.sin(2 * ph) + 0.3 * np.sin(3 * ph)) * np.exp(-t / 0.7) + mix(s, (bp(noise(r, 0.2), 200, 2500) * decay(0.2, 0.02) * 2, 1, 0))
    return norm(fade(reverb(sat(x, 1.4), r, 1.2, 0.25), 0.002, 0.3), 0.65)


@sfx("power_up")
def power_up(r, v):
    s = 1.3
    t = t_(s)
    ph = 2 * np.pi * np.cumsum(370 - 330 * np.exp(-t / 0.4)) / SR
    x = (np.sin(ph) + 0.5 * np.sin(2 * ph) + 0.25 * np.sin(3 * ph)) * np.clip(t / 0.2, 0, 1) * np.clip((s - t) / 0.4, 0, 1)
    return norm(fade(reverb(sat(x, 1.4), r, 1.0, 0.25), 0.01, 0.3), 0.6)


@sfx("radio")
def radio(r, v):
    """Squelch opening under a subtitle."""
    s = 0.42
    n = bp(noise(r, s), 500, 3200)
    t = t_(s)
    env = np.where(t < 0.09, 1.0, 0.18) * np.clip((s - t) / 0.05, 0, 1)
    b = np.sin(2 * np.pi * 1180 * t) * ((t > 0.1) & (t < 0.16)) * 0.35 + np.sin(2 * np.pi * 1570 * t) * ((t > 0.18) & (t < 0.24)) * 0.35
    return norm(fade(n * env + b), 0.4)


SFX["radio_long"] = SFX["radio"]
SFX["ack"] = SFX["radio"]


# ------------------------------------------------------------------------------------------------ loops

def engine(r, s, fire, rough, noise_g, cut):
    """Diesel: one pressure pulse per cylinder firing, each a little different, through a resonant exhaust."""
    n = int(s * SR)
    x = np.zeros(n)
    per = SR / fire
    k = 0
    pos = 0.0
    lens = int(per * 1.6)
    pulse = np.exp(-np.arange(lens) / (per * 0.22)) * np.sin(2 * np.pi * np.arange(lens) / (per * 0.75))
    cyl = r.uniform(1 - rough, 1 + rough, 8)
    while pos < n:
        i = int(pos)
        m = min(lens, n - i)
        x[i:i + m] += pulse[:m] * cyl[k % 8] * r.uniform(1 - rough * 0.4, 1 + rough * 0.4)
        pos += per * r.uniform(0.985, 1.015)
        k += 1
    x = lp(x, cut) + bp(x, 180, 620) * 0.6
    return x + lp(noise(r, s), cut * 1.3) * noise_g * (0.7 + 0.3 * np.sin(2 * np.pi * fire / 4 * t_(s)))


@sfx("loop_track")
def loop_track(r, v):
    s = 4.4
    x = engine(r, s, 58, 0.35, 0.8, 480)
    links = mix(s, *[(sum(np.sin(2 * np.pi * f * r.uniform(0.96, 1.04) * t_(0.09)) * decay(0.09, 0.013) for f in (640, 1130, 1870)) * 0.3
                      + bp(noise(r, 0.09), 700, 4200) * decay(0.09, 0.01), r.uniform(0.35, 0.8), i / 13.0) for i in range(int(s * 13))])
    squeal = np.sin(2 * np.pi * 1450 * t_(s) + 5 * lp(noise(r, s), 5) * 20) * np.clip(lp(noise(r, s), 1.5) * 12, 0, 0.3) * 0.12
    return norm(loop(sat(x * 0.8 + links * 0.45 + squeal, 1.3)), 0.75)


@sfx("loop_wheel")
def loop_wheel(r, v):
    s = 4.4
    return norm(loop(sat(engine(r, s, 92, 0.2, 0.6, 700) + bp(noise(r, s), 350, 1500) * 0.45, 1.2)), 0.7)


@sfx("loop_rotor")
def loop_rotor(r, v):
    rate = 13.0
    s = 52 / rate + 0.4
    t = t_(s)
    saw = (t * rate) % 1
    chop = np.exp(-saw * 6.5) * (1 - np.exp(-saw * 90))
    x = bp(noise(r, s), 70, 900) * chop * 4 + np.sin(2 * np.pi * 62 * t) * chop * 1.6 + bp(noise(r, s), 1200, 5000) * (0.2 + chop) * 0.35
    x += np.sin(2 * np.pi * 1130 * t + 0.4 * np.sin(2 * np.pi * 5 * t)) * 0.035
    return norm(loop(sat(x, 1.5)), 0.75)


@sfx("loop_jet")
def loop_jet(r, v):
    s = 4.4
    x = bp(noise(r, s), 120, 1800) * 1.6 + bp(noise(r, s), 1800, 7000) * 0.4 + np.sin(2 * np.pi * 2350 * t_(s) + 0.7 * np.sin(2 * np.pi * 3 * t_(s))) * 0.05
    return norm(loop(x), 0.7)


@sfx("loop_ship")
def loop_ship(r, v):
    s = 5.4
    swell = 0.6 + 0.4 * np.sin(2 * np.pi * 0.6 * t_(s))
    return norm(loop(engine(r, s, 27, 0.25, 0.7, 260) + bp(noise(r, s), 400, 3000) * swell * 0.5, 1.0), 0.7)


@sfx("loop_fire")
def loop_fire(r, v):
    s = 4.4
    return norm(loop(bp(noise(r, s), 80, 700) * (0.8 + 5 * lp(noise(r, s), 6)) + grains(r, s, 120, 900, 5000, 0.004, 1.0) * 1.2), 0.6)


@sfx("amb_wind")
def amb_wind(r, v):
    s = 16
    g1, g2 = (0.6 + 9 * lp(noise(r, s), 0.35) for _ in range(2))
    x = bp(noise(r, s), 120, 520) * np.clip(g1, 0.1, 2) + bp(noise(r, s), 500, 1500) * np.clip(g2, 0, 2) * 0.35
    return norm(loop(x, 2.0), 0.5)


@sfx("amb_birds")
def amb_birds(r, v):
    s = 18
    x = np.zeros(int(s * SR))
    for _ in range(16):
        i = int(r.uniform(0.3, s - 1.6) * SR)
        f = r.uniform(2400, 4700)
        g = r.uniform(0.08, 0.5)
        for k in range(r.integers(2, 7)):
            n = int(r.uniform(0.04, 0.11) * SR)
            c = np.sin(2 * np.pi * np.cumsum(np.linspace(f * r.uniform(0.85, 1.2), f * r.uniform(0.8, 1.25), n)) / SR) * np.hanning(n) * g
            j = i + int(k * r.uniform(0.1, 0.15) * SR)
            x[j:j + n] += c[: max(0, len(x) - j)]
    return norm(loop(reverb(x, r, 1.6, 0.5, 5000)[: len(x)], 1.0), 0.35)


@sfx("amb_sea")
def amb_sea(r, v):
    s = 16
    t = t_(s)
    sw = 0.35 + 0.65 * np.sin(np.pi * t / 5.0) ** 4
    return norm(loop(bp(noise(r, s), 200, 2600) * sw + lp(noise(r, s), 200) * 1.2, 1.5), 0.5)


def render(key, v):
    """Applies the finish shared by every effect: no inaudible sub-bass (it only eats headroom on normal speakers) and a
    little extra presence so weapons cut through the music."""
    _, fn = SFX[key]
    x = fn(rng(f"{key}{v}"), v)
    if key.startswith(("amb_", "loop_")):
        return norm(hp(np.concatenate([x, x]), 42)[len(x):], np.max(np.abs(x)))     # run twice so the loop stays seamless
    peak = np.max(np.abs(x))
    x = hp(x, 48)
    return norm(fade(sat(norm(x + 0.5 * hp(x, 1500, 1)), 1.3), 0.0003, 0.02), peak)
