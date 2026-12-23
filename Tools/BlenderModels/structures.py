"""Structures. Centred on their footprint (W cells along X, H cells along Y), entrance facing -Y.
Core parts keep the game's existing behaviour: Turret (defences aim it), Extra (construction yard crane, repair arm,
radar dish and superweapon pieces are driven by the game)."""
import math
import random

from mathutils import Vector

from kit import (BLINK, BOB, RECOIL, ROCK, SPIN, SPIN_X, TREAD_BOTTOM, WAVE, box, capsule, cyl, hull, mat, octo, poly_prism, sphere)
from models import antenna, barrel, door, flag, foundation, mat_glow, mat_red, model, rivet_row, sandbags, window_row


# ============================================================================================ helpers

def _rng(*k):
    """Repeatable variety: the same block always gets the same details."""
    return random.Random("|".join("%.2f" % v for v in k))


def roof_unit(P, x, y, z, r):
    """A small piece of rooftop equipment."""
    kind = r.randrange(3)
    if kind == 0:
        box((0.15, 0.12, 0.09), (x, y, z + 0.045), P.metal, bevel=0.008, name="ac_unit")
        cyl(0.042, 0.012, (x + 0.025, y, z + 0.095), P.dark, seg=10, bevel=0, name="ac_grille")
        box((0.004, 0.09, 0.05), (x - 0.077, y, z + 0.045), P.metal_dk, bevel=0, name="ac_slats")
    elif kind == 1:
        for k in (-0.04, 0.04):
            cyl(0.022, 0.1, (x + k, y, z + 0.05), P.metal, seg=8, name="vent_pipe")
            cyl(0.034, 0.018, (x + k, y, z + 0.105), P.metal_dk, seg=8, bevel=0, name="vent_cap")
    else:
        box((0.13, 0.15, 0.035), (x, y, z + 0.018), P.metal_dk, bevel=0.005, name="roof_hatch_rim")
        box((0.1, 0.12, 0.03), (x, y, z + 0.04), P.glass, bevel=0.005, name="skylight")


def block(P, x, y, z, w, d, h, m=None, roof=None, bevel=0.015, name="block"):
    """Building block: walls with a plinth, corner posts and side windows, and a contrasting roof with a parapet and
    some equipment in the corners. Returns top height."""
    r = _rng(x, y, w, d, h)
    wall = m or P.hull
    box((w, d, h), (x, y, z + h / 2), wall, bevel=bevel, name=name)
    big = w > 0.7 and d > 0.7 and h > 0.25
    if h > 0.2 and w > 0.35:
        box((w + 0.05, d + 0.05, 0.05), (x, y, z + 0.025), P.concrete_dk, bevel=0.008, name=name + "_plinth")
        for sx in (-1, 1):
            for sy in (-1, 1):
                box((0.07, 0.07, h), (x + sx * (w / 2 - 0.02), y + sy * (d / 2 - 0.02), z + h / 2), P.hull_dk, bevel=0.01,
                    name=name + "_post")
    if big:
        n = max(2, int(d / 0.34))
        for sx in (-1, 1):
            for i in range(n):
                yy = y - d / 2 + d * (i + 0.5) / n
                if i:
                    box((0.03, 0.035, h), (x + sx * (w / 2 + 0.004), yy - d / n / 2, z + h / 2), P.hull_dk, bevel=0.005, name="rib")
                box((0.014, 0.17, 0.09), (x + sx * (w / 2 + 0.002), yy, z + h * 0.62), P.dark, bevel=0.003, name="side_frame")
                lit = mat("window_lit", (1.0, 0.78, 0.42), 0.3, 0.0, emit=1.2) if r.random() < 0.4 else P.glass
                box((0.018, 0.145, 0.066), (x + sx * (w / 2 + 0.004), yy, z + h * 0.62), lit, bevel=0, name="side_window")
    if roof is False:
        return z + h
    top = z + h + 0.03
    box((w + 0.03, d + 0.03, 0.03), (x, y, z + h + 0.015), roof or P.hull_dk, bevel=0.006, name=name + "_roof")
    if w > 0.35 and d > 0.35:
        for s in (-1, 1):
            box((w + 0.05, 0.035, 0.05), (x, y + s * d / 2, top + 0.012), wall, bevel=0.007, name=name + "_parapet")
            box((0.035, d + 0.05, 0.05), (x + s * w / 2, y, top + 0.012), wall, bevel=0.007, name=name + "_parapet")
    if big:
        corners = [(-1, -1), (1, -1), (-1, 1), (1, 1)]
        r.shuffle(corners)
        for sx, sy in corners[:3 if w * d > 1.5 else 2]:
            roof_unit(P, x + sx * (w / 2 - 0.13), y + sy * (d / 2 - 0.13), top, r)
    return top


def team_stripe(P, x, y, z, w, d):
    box((w, d, 0.02), (x, y, z + 0.01), P.team, bevel=0.002, name="team_stripe")


def lamp(P, info, x, y, z, rate=0.6, phase=0.0, colour=(1.0, 0.25, 0.15)):
    m = mat("lamp_%d%d%d" % tuple(int(c * 9) for c in colour), colour, 0.3, 0.0, emit=3.0)
    part = info.animate(BLINK, rate, (x, y, z), phase=phase)
    sphere(0.018, (x, y, z), m, seg=8, rings=6, part=part, name="lamp")


def vent_fan(P, info, x, y, z, r=0.08, speed=300):
    cyl(r * 1.15, 0.04, (x, y, z + 0.02), P.metal_dk, seg=16, name="fan_housing")
    fan = info.animate(SPIN, speed, (x, y, z + 0.045))
    cyl(r * 0.25, 0.012, (x, y, z + 0.045), P.metal, part=fan, seg=10, name="fan_hub")
    for k in range(4):
        box((r * 1.9, r * 0.32, 0.006), (x, y, z + 0.045), P.metal, part=fan, bevel=0, rot=(0, 12, k * 45), name="fan_blade")


def stack(P, x, y, z, r, h, m=None, band=True):
    cyl(r, h, (x, y, z + h / 2), m or P.concrete, seg=14, r2=r * 0.85, name="stack")
    cyl(r * 0.88, 0.03, (x, y, z + h), P.metal_dk, seg=14, name="stack_rim")
    if band:
        cyl(r * 0.95, 0.04, (x, y, z + h * 0.8), P.team, seg=14, bevel=0, name="stack_band")


def pipe(P, a, b, r=0.02, m=None):
    from kit import capsule
    capsule(a, b, r, m or P.metal, name="pipe")


def tank(P, x, y, z, r, h, m=None):
    cyl(r, h, (x, y, z + h / 2), m or P.hull_lt, seg=18, name="tank")
    sphere(r, (x, y, z + h), m or P.hull_lt, seg=18, rings=8, scale=(1, 1, 0.4), half=True, name="tank_cap")
    for k in (0.3, 0.7):
        cyl(r * 1.02, 0.02, (x, y, z + h * k), P.metal_dk, seg=18, bevel=0, name="tank_band")


def garage_door(P, x, y, z, w, h):
    box((w + 0.06, 0.04, h + 0.04), (x, y, z + h / 2), P.dark, bevel=0.008, name="door_frame")
    box((w, 0.045, h), (x, y - 0.004, z + h / 2), P.metal, bevel=0.004, name="garage_door")
    for i in range(int(h / 0.05)):
        box((w * 0.98, 0.05, 0.006), (x, y - 0.006, z + 0.03 + i * 0.05), P.metal_dk, bevel=0, name="door_rib")
    for s in (-1, 1):
        box((0.03, 0.05, 0.2), (x + s * (w / 2 + 0.05), y - 0.004, z + 0.1), P.yellow, bevel=0.004, name="hazard_post")


def dish(P, x, y, z, r, part="Body", tilt=-40, m=None):
    d = cyl(r, r * 0.25, (x, y, z), m or P.white, part=part, seg=18, r2=r * 0.55, name="dish")
    d.rotation_euler = (math.radians(tilt), 0, 0)
    cyl(r * 0.06, r * 0.6, (x, y + r * 0.2, z + r * 0.15), P.metal_dk, part=part, seg=6, name="dish_feed")


def helipad(P, x, y, z, r):
    cyl(r, 0.02, (x, y, z + 0.01), P.concrete_dk, seg=24, name="pad")
    cyl(r * 0.85, 0.024, (x, y, z + 0.012), mat("pad_ring", (0.92, 0.85, 0.3), 0.6), seg=24, bevel=0, cap=False, name="pad_ring")
    box((0.05, r * 0.9, 0.006), (x - r * 0.25, y, z + 0.024), P.white, bevel=0, name="pad_h")
    box((0.05, r * 0.9, 0.006), (x + r * 0.25, y, z + 0.024), P.white, bevel=0, name="pad_h")
    box((r * 0.5, 0.05, 0.006), (x, y, z + 0.024), P.white, bevel=0, name="pad_h")


# ============================================================================================ base

@model("ConstructionYard", footprint=(3, 3))
def construction_yard(P, info):
    W = H = 3.0
    foundation(P, W, H)
    b = 0.08
    if P.ca:
        t = block(P, -0.35, 0.15, b, 1.5, 1.4, 0.55)
        hull(octo(1.1, 1.0, 0.15), octo(0.8, 0.7, 0.12), t, t + 0.25, loc=(-0.35, 0.15, 0), material=P.hull_lt, name="upper_deck")
        box((1.0, 0.03, 0.12), (-0.35, 0.15 - 0.7, b + 0.4), P.glass, bevel=0.006, name="front_glass")
        team_stripe(P, -0.35, 0.15, t + 0.25, 0.7, 0.12)
        vent_fan(P, info, 0.1, 0.5, t)
        vent_fan(P, info, -0.8, 0.5, t, speed=-260)
    else:
        t = block(P, -0.35, 0.15, b, 1.6, 1.45, 0.6, m=P.concrete_dk)
        box((1.1, 1.0, 0.3), (-0.35, 0.25, t + 0.15), P.hull, bevel=0.012, name="upper_block")
        rivet_row(P, (-1.1, -0.58, b + 0.5), (0.4, -0.58, b + 0.5), 12, axis_normal="Y")
        box((1.62, 0.12, 0.08), (-0.35, -0.58, b + 0.5), P.team, bevel=0.006, name="team_band")
        stack(P, -0.9, 0.6, t, 0.08, 0.5)
    garage_door(P, -0.35, 0.15 - 0.73, b, 0.6, 0.38)
    # control tower
    tx, ty = 0.85, -0.7
    block(P, tx, ty, b, 0.4, 0.4, 0.9, m=P.hull_dk)
    box((0.42, 0.42, 0.14), (tx, ty, b + 0.85), P.glass, bevel=0.01, name="tower_glass")
    box((0.48, 0.48, 0.04), (tx, ty, b + 0.94), P.dark, bevel=0.008, name="tower_cap")
    antenna(P, tx + 0.1, ty, b + 0.96, 0.4, part="Body")
    lamp(P, info, tx + 0.1, ty, b + 1.37, rate=0.5)
    flag(P, info, -1.3, -1.3, b, 0.8)
    # crane on Extra (the game swings it slowly)
    ep = (0.95, 0.9, 0.1)
    info.pivots["Extra"] = ep
    info.extra_spins = True
    y_ = mat("crane", (0.92, 0.72, 0.15), 0.5)
    for k in range(6):
        box((0.12, 0.12, 0.2), (ep[0], ep[1], ep[2] + 0.1 + k * 0.22), y_, part="Extra", bevel=0.006, name="mast_section")
        box((0.13, 0.13, 0.015), (ep[0], ep[1], ep[2] + 0.2 + k * 0.22), P.metal_dk, part="Extra", bevel=0, name="mast_ring")
    box((0.08, 1.4, 0.08), (ep[0], ep[1] + 0.45, ep[2] + 1.42), y_, part="Extra", bevel=0.008, name="jib")
    box((0.2, 0.25, 0.18), (ep[0], ep[1] - 0.3, ep[2] + 1.42), P.dark, part="Extra", bevel=0.01, name="counterweight")
    box((0.14, 0.14, 0.12), (ep[0], ep[1], ep[2] + 1.36), P.glass, part="Extra", bevel=0.01, name="crane_cab")
    cyl(0.004, 0.55, (ep[0], ep[1] + 1.05, ep[2] + 1.12), P.metal_dk, part="Extra", seg=4, bevel=0, name="cable")
    box((0.06, 0.06, 0.05), (ep[0], ep[1] + 1.05, ep[2] + 0.83), P.metal_dk, part="Extra", bevel=0.008, name="hook")
    info.height = 1.6


@model("Power", footprint=(2, 2))
def power(P, info):
    plant(P, info, 2.0, 2.0, False)


@model("AdvancedPower", footprint=(3, 2))
def adv_power(P, info):
    plant(P, info, 3.0, 2.0, True)


def plant(P, info, W, H, adv):
    foundation(P, W, H)
    b = 0.08
    if P.ca:
        # fusion-style generator halls with glowing cores
        n = 2 if adv else 1
        for i in range(n):
            x = (i - (n - 1) / 2) * 1.1
            t = block(P, x, 0.25, b, 0.9, 0.9, 0.3)
            cyl(0.32, 0.4, (x, 0.25, t + 0.2), P.hull_lt, seg=24, r2=0.26, name="reactor_dome")
            sphere(0.26, (x, 0.25, t + 0.4), P.hull_lt, seg=24, rings=10, half=True, scale=(1, 1, 0.6), name="dome_cap")
            glow = info.animate(BOB, 0.03, (x, 0.25, t + 0.1), phase=i * 0.3)
            cyl(0.34, 0.05, (x, 0.25, t + 0.1), mat_glow(P), part=glow, seg=24, bevel=0, name="core_ring")
            team_stripe(P, x, 0.25 - 0.46, b + 0.2, 0.5, 0.02)
            vent_fan(P, info, x + 0.33, -0.15, t, r=0.07, speed=420)
        for s in (-1, 1):
            for k in range(3 if adv else 2):
                box((0.1, 0.06, 0.4), (s * (W * 0.42), -0.6 + k * 0.4, b + 0.2), P.metal, bevel=0.01, name="pylon")
                box((0.2, 0.02, 0.02), (s * (W * 0.42), -0.6 + k * 0.4, b + 0.38), P.metal_dk, bevel=0, name="insulator")
        door(P, 0, 0.25 - 0.46, b, 0.18, 0.2)
    else:
        # coal-and-turbine plant: cooling towers with a turbine hall
        n = 2 if adv else 1
        for i in range(n):
            x = (i - (n - 1) / 2) * 1.2
            cyl(0.42, 0.9, (x - 0.1, 0.35, b + 0.45), P.concrete, seg=24, r2=0.3, name="cooling_tower")
            cyl(0.31, 0.06, (x - 0.1, 0.35, b + 0.93), P.concrete_dk, seg=24, name="tower_lip")
            cyl(0.43, 0.06, (x - 0.1, 0.35, b + 0.25), P.team, seg=24, bevel=0, name="team_band")
            steam = info.animate(BOB, 0.06, (x - 0.1, 0.35, b + 0.98), phase=0.4 * i)
            sphere(0.22, (x - 0.1, 0.35, b + 1.02), mat("steam", (0.85, 0.85, 0.85), 1.0), part=steam, seg=12, rings=6, scale=(1, 1, 0.45), name="steam")
        t = block(P, 0.0, -0.5, b, W * 0.7, 0.55, 0.35, m=P.hull, roof=P.accent)
        rivet_row(P, (-W * 0.33, -0.78, b + 0.3), (W * 0.33, -0.78, b + 0.3), 10, axis_normal="Y")
        turbine = info.animate(SPIN_X, 220, (W * 0.38, -0.5, b + 0.15))
        cyl(0.12, 0.04, (W * 0.38, -0.5, b + 0.15), P.metal, axis="X", part=turbine, seg=12, name="flywheel")
        for k in range(4):
            box((0.012, 0.22, 0.03), (W * 0.38 + 0.025, -0.5, b + 0.15), P.metal_dk, part=turbine, bevel=0, rot=(k * 45, 0, 0), name="spoke")
        stack(P, -W * 0.38, -0.5, b, 0.07, 0.8)
        door(P, -0.2, -0.79, b, 0.18, 0.2)
    lamp(P, info, W * 0.45, -H * 0.45, b + 0.04, rate=0.8, colour=(1.0, 0.8, 0.2))
    info.height = 1.2


@model("Refinery", footprint=(3, 3))
def refinery(P, info):
    W = H = 3.0
    foundation(P, W, H)
    b = 0.08
    m = P.hull if P.ca else P.concrete_dk
    t = block(P, -0.5, 0.35, b, 1.6, 1.4, 0.5, m=m)
    tank(P, 0.85, 0.9, b, 0.3, 0.6)
    tank(P, 0.85, 0.25, b, 0.24, 0.5)
    pipe(P, (0.55, 0.9, b + 0.4), (0.3, 0.9, b + 0.4))
    pipe(P, (0.6, 0.25, b + 0.35), (0.3, 0.25, b + 0.35))
    stack(P, -1.0, 0.85, t, 0.09, 0.55, band=False)
    team_stripe(P, -0.5, 0.35, t, 1.2, 0.15)
    # The lane for the harvesters: a ramp at both ends, level in the middle, with the pit under a grate. Its middle line and
    # height must match ServiceSystem.DockLane and EntityViews.OnRamp.
    lane, top = -H / 2 + 0.62, b + 0.16
    prof = [(-1.49, 0.03), (1.49, 0.03), (1.49, b + 0.005), (0.85, top), (-0.85, top), (-1.49, b + 0.005)]
    poly_prism(prof, 0.88, loc=(0, lane, 0), material=P.concrete_dk, axis="Y", bevel=0.008, name="ramp")
    slope = math.degrees(math.atan2(top - b, 0.64))
    for s in (-1, 1):
        for k in range(4):                                  # arrows up the ramps
            x = s * (1.36 - 0.13 * k)
            z = b + (1.49 - abs(x)) / 0.64 * (top - b) + 0.004
            for d in (-1, 1):
                box((0.035, 0.2, 0.004), (x + s * 0.03, lane + d * 0.08, z - 0.002), P.yellow, bevel=0, rot=(0, s * slope, d * s * 28), name="arrow")
        for d in (-1, 1):                                   # tread plates where the tracks run
            box((0.56, 0.17, 0.006), (s * 0.55, lane + d * 0.27, top + 0.002), P.metal_dk, bevel=0, name="tread_plate")
        box((0.03, 0.66, 0.012), (s * 0.255, lane, top + 0.004), P.yellow, bevel=0, name="pit_edge")
    box((0.48, 0.66, 0.006), (0, lane, top + 0.001), P.dark, bevel=0, name="pit")
    ore = mat("ore", (0.85, 0.7, 0.25), 0.4, 0.3)
    for k in range(14):
        sphere(0.04, (-0.19 + (k % 5) * 0.095, lane - 0.24 + (k // 5) * 0.2 + 0.05 * (k % 2), top - 0.022), ore, seg=7, rings=4, name="pit_ore")
    for k in range(6):
        box((0.014, 0.66, 0.014), (-0.2 + k * 0.08, lane, top + 0.009), P.metal, bevel=0, name="grate")
    # kerb behind the lane
    box((1.7, 0.05, 0.1), (0, lane + 0.44, top + 0.03), P.hull_dk, bevel=0.008, name="kerb")
    for k in range(9):
        box((0.09, 0.054, 0.05), (-0.76 + k * 0.19, lane + 0.44, top + 0.06), P.yellow, bevel=0, name="kerb_mark")
    # covered conveyor that lifts the ore from the pit into the building
    x0, y0, z0, y1, z1 = 0.43, lane + 0.42, top, 0.62, t + 0.2
    length, up = math.hypot(y1 - y0, z1 - z0), math.degrees(math.atan2(z1 - z0, y1 - y0))
    box((0.2, length, 0.13), (x0, (y0 + y1) / 2, (z0 + z1) / 2 + 0.03), P.hull_lt if P.ca else P.metal, bevel=0.01, rot=(up, 0, 0), name="conveyor")
    box((0.12, length * 0.96, 0.02), (x0, (y0 + y1) / 2, (z0 + z1) / 2 + 0.108), P.team, bevel=0.003, rot=(up, 0, 0), name="conveyor_stripe")
    for k in (0.4, 0.75):
        y, z = y0 + (y1 - y0) * k, z0 + (z1 - z0) * k
        for s in (-1, 1):
            box((0.025, 0.025, z), (x0 + s * 0.09, y, z / 2), P.metal_dk, bevel=0, name="conveyor_leg")
    box((0.34, 0.26, 0.26), (x0 - 0.08, y1 + 0.02, z1 + 0.02), P.hull_dk, bevel=0.012, name="conveyor_head")
    wheel = info.animate(SPIN_X, 150, (x0 + 0.1, y1 + 0.02, z1 + 0.03))
    cyl(0.085, 0.025, (x0 + 0.1, y1 + 0.02, z1 + 0.03), P.metal, axis="X", part=wheel, seg=14, name="drive_wheel")
    for k in range(3):
        box((0.032, 0.15, 0.02), (x0 + 0.1, y1 + 0.02, z1 + 0.03), P.yellow, part=wheel, bevel=0, rot=(k * 60, 0, 0), name="spoke")
    for k in range(6):
        sphere(0.07, (1.12 + (k % 3) * 0.1, -0.22 + (k // 3) * 0.1, b + 0.03), ore, seg=8, rings=5, scale=(1, 1, 0.7), name="ore_pile")
    garage_door(P, -0.5, 0.35 - 0.72, b, 0.5, 0.3)
    for s in (-1, 1):
        box((0.04, 0.04, 0.34), (s * 0.8, lane + 0.47, 0.25), P.metal_dk, bevel=0.004, name="light_post")
        lamp(P, info, s * 0.8, lane + 0.47, 0.42, rate=1.0, phase=0.5 if s > 0 else 0.0, colour=(1.0, 0.8, 0.2))
    vent_fan(P, info, -0.1, 0.7, t)
    info.height = 1.2


@model("Silo", footprint=(1, 1))
def silo(P, info):
    foundation(P, 1.0, 1.0)
    b = 0.08
    for x, y in ((-0.2, -0.2), (0.2, -0.2), (-0.2, 0.2), (0.2, 0.2)):
        tank(P, x, y, b, 0.17, 0.42, m=P.hull_lt if P.ca else P.hull)
    box((0.06, 0.6, 0.04), (0, 0, b + 0.5), P.metal_dk, bevel=0.006, name="catwalk")
    team_stripe(P, 0, 0, b + 0.52, 0.2, 0.2)
    gauge = info.animate(BOB, 0.03, (0.36, -0.36, b + 0.2))
    box((0.04, 0.02, 0.1), (0.36, -0.37, b + 0.2), mat_glow(P, (0.95, 0.75, 0.2)), part=gauge, bevel=0, name="fill_gauge")
    info.height = 0.8


# ============================================================================================ production

@model("AdvancedBarracks", footprint=(2, 3))
def adv_barracks(P, info):
    W, H = 2.0, 3.0
    foundation(P, W, H)
    b = 0.08
    if P.ca:
        t = block(P, 0, 0.3, b, 1.5, 1.8, 0.5)
        hull(octo(1.2, 1.4, 0.2), octo(1.0, 1.1, 0.2), t, t + 0.18, loc=(0, 0.3, 0), material=P.hull_lt, name="upper")
        box((1.2, 0.03, 0.1), (0, 0.3 - 0.91, b + 0.36), P.glass, bevel=0.006, name="glass_band")
        helipad(P, 0, 0.45, t + 0.18, 0.4)
        lamp(P, info, 0.55, 0.0, t + 0.2, rate=0.7, colour=(0.3, 0.8, 1.0))
        lamp(P, info, -0.55, 0.0, t + 0.2, rate=0.7, phase=0.5, colour=(0.3, 0.8, 1.0))
    else:
        t = block(P, 0, 0.3, b, 1.6, 1.9, 0.55, m=P.concrete_dk)
        poly_prism([(-0.85, 0), (0.85, 0), (0, 0.3)], 1.95, loc=(0, 0.3, t), material=P.hull, axis="Y", bevel=0.01, name="roof")
        for x in (-0.82, 0.82):
            box((0.12, 0.12, 0.9), (x, -0.65, b + 0.45), P.concrete, bevel=0.012, name="gate_tower")
            box((0.16, 0.16, 0.05), (x, -0.65, b + 0.92), P.hull_dk, bevel=0.008, name="tower_cap")
        for x in (-0.4, 0.4):
            box((0.24, 0.012, 0.36), (x, 0.3 - 0.96, b + 0.3), P.team, bevel=0.002, name="banner")
        stack(P, 0.55, 0.9, t, 0.06, 0.4)
    door(P, 0, 0.3 - 0.92, b, 0.3, 0.3)
    sandbags(P, -0.95, -1.4, -0.3, -1.4)
    sandbags(P, 0.3, -1.4, 0.95, -1.4)
    flag(P, info, 0.85, -1.2, b, 0.8)
    info.height = 1.2


@model("Factory", footprint=(3, 3))
def factory(P, info):
    plant_factory(P, info, 3.0, 3.0, False)


@model("AdvancedFactory", footprint=(3, 4))
def adv_factory(P, info):
    plant_factory(P, info, 3.0, 4.0, True)


def plant_factory(P, info, W, H, adv):
    foundation(P, W, H)
    b = 0.08
    hh = 0.85 if not adv else 1.0
    m = P.hull if P.ca else P.concrete_dk
    t = block(P, 0, 0.15, b, W * 0.8, H * 0.68, hh * 0.8, m=m, roof=False)
    # saw-tooth roof
    n = 4 if not adv else 5
    d = H * 0.68 / n
    for i in range(n):
        y = 0.15 - H * 0.34 + d * (i + 0.5)
        poly_prism([(y - d / 2, 0), (y + d / 2, 0), (y + d / 2, 0.22)], W * 0.82, loc=(0, 0, t), material=P.hull_dk if P.ca else P.hull,
                   axis="X", bevel=0.006, name="sawtooth")
        box((W * 0.78, 0.015, 0.18), (0, y + d / 2 - 0.006, t + 0.1), P.glass, bevel=0, name="skylight")
    garage_door(P, 0, 0.15 - H * 0.34 - 0.02, b, W * 0.4, hh * 0.55)
    team_stripe(P, 0, 0.15 - H * 0.34 - 0.03, b + hh * 0.7, W * 0.5, 0.04)
    # vehicle exit apron with flashing warning lights
    box((W * 0.5, 0.55, 0.012), (0, -H * 0.36, b + 0.006), P.concrete_dk, bevel=0, name="apron")
    for k in range(5):
        box((0.06, 0.4, 0.004), (-W * 0.2 + k * W * 0.1, -H * 0.36, b + 0.014), P.yellow, bevel=0, rot=(0, 0, 35), name="hazard_stripe")
    lamp(P, info, -W * 0.25, 0.15 - H * 0.34 - 0.04, b + hh * 0.62, rate=1.5, colour=(1.0, 0.6, 0.1))
    lamp(P, info, W * 0.25, 0.15 - H * 0.34 - 0.04, b + hh * 0.62, rate=1.5, phase=0.5, colour=(1.0, 0.6, 0.1))
    # rooftop gantry crane that rocks back and forth
    gx = W * 0.32
    for y in (-H * 0.2, H * 0.3):
        box((0.06, 0.06, 0.5), (gx, y, t + 0.25), P.yellow, bevel=0.006, name="gantry_leg")
    box((0.06, H * 0.55, 0.06), (gx, H * 0.05, t + 0.5), P.yellow, bevel=0.006, name="gantry_beam")
    trolley = info.animate(ROCK, 0.0, (gx, H * 0.05, t + 0.5))
    box((0.12, 0.12, 0.08), (gx, H * 0.05, t + 0.45), P.dark, part=trolley, bevel=0.008, name="trolley")
    if P.ca:
        vent_fan(P, info, -W * 0.25, H * 0.25, t)
        vent_fan(P, info, -W * 0.05, H * 0.25, t, speed=-300)
    else:
        stack(P, -W * 0.3, H * 0.28, t, 0.09, 0.6)
        stack(P, -W * 0.12, H * 0.28, t, 0.07, 0.45, band=False)
    if adv:
        tank(P, W * 0.42, H * 0.38, b, 0.16, 0.4)
        antenna(P, -W * 0.38, -H * 0.1, t, 0.4, part="Body")
        lamp(P, info, -W * 0.38, -H * 0.1, t + 0.42, rate=0.5)
    info.height = 1.3 if adv else 1.1


@model("RepairDepot", footprint=(3, 3))
def repair_depot(P, info):
    W = H = 3.0
    foundation(P, W, H)
    b = 0.08
    # The game drives vehicles across this pad (ServiceSystem): the front and both sides stay clear, the workshop is at the back.
    cyl(0.9, 0.05, (0, 0, b + 0.025), P.concrete_dk, seg=8, name="service_pad")
    for k in range(8):
        a = k * math.tau / 8 + math.tau / 16
        box((0.2, 0.04, 0.006), (math.cos(a) * 0.75, math.sin(a) * 0.75, b + 0.053), P.yellow, bevel=0, rot=(0, 0, math.degrees(a) + 90),
            name="pad_mark")
    # lanes with arrows and a ramp on the three open sides
    for ang in (-90, 0, 180):
        c, s = math.cos(math.radians(ang)), math.sin(math.radians(ang))
        box((0.16, 1.0, 0.05), (c * 1.45, s * 1.45, b - 0.025), P.metal_dk, bevel=0.012, rot=(0, 0, ang), name="ramp")
        for side in (-0.45, 0.45):
            box((0.5, 0.03, 0.006), (c * 1.18 - s * side, s * 1.18 + c * side, b + 0.004), P.white, bevel=0, rot=(0, 0, ang), name="lane")
        for k in (1.08, 1.24):
            for t in (-1, 1):
                box((0.16, 0.035, 0.006), (c * k - s * t * 0.05, s * k + c * t * 0.05, b + 0.004), P.yellow, bevel=0, rot=(0, 0, ang + t * 40), name="arrow")
    for x, y in ((-1.2, -1.2), (1.2, -1.2), (-1.2, 1.15), (1.2, 1.15)):
        box((0.12, 0.12, 0.7), (x, y, b + 0.35), P.hull_dk if P.ca else P.concrete, bevel=0.012, name="post")
        lamp(P, info, x, y, b + 0.73, rate=1.2, phase=(x + y) * 0.1, colour=(0.3, 1.0, 0.4))
    block(P, 0, 1.22, b, 1.6, 0.38, 0.4, m=P.hull if P.ca else P.concrete_dk)
    team_stripe(P, 0, 1.02, b + 0.3, 1.2, 0.02)
    # overhead service arm on Extra (the game spins it while a vehicle is on the pad), high enough for a heavy tank
    z = 1.25
    info.pivots["Extra"] = (0, 0, z)
    info.extra_spins = True
    cyl(0.06, z - b, (0, 1.2, b + (z - b) / 2), P.metal_dk, seg=10, name="arm_column")
    box((0.08, 1.25, 0.06), (0, 0.6, z + 0.07), P.metal_dk, bevel=0.008, name="arm_boom")
    cyl(0.1, 0.08, (0, 0, z), P.metal, part="Extra", seg=14, name="arm_hub")
    for s in (-1, 1):
        box((0.06, 0.62, 0.05), (0, s * 0.31, z), P.yellow, part="Extra", bevel=0.006, name="arm")
        cyl(0.04, 0.2, (0, s * 0.6, z - 0.1), P.metal_dk, part="Extra", seg=10, name="tool_head")
        sphere(0.025, (0, s * 0.6, z - 0.21), mat_glow(P, (0.4, 0.9, 1.0)), part="Extra", seg=8, rings=6, name="welder")
    info.height = 1.32


@model("Hangar", footprint=(5, 4))
def hangar(P, info):
    airfield(P, info, False)


@model("AdvancedHangar", footprint=(5, 4))
def adv_hangar(P, info):
    airfield(P, info, True)


def airfield(P, info, adv):
    """Runway with two parking spots along the front, hangar and tower behind it. The positions have to match
    ServiceSystem: aircraft stand at (1.0, 0.55) and (2.75, 1.4) and roll into the hangar at x = 1.5, all from the
    front left corner."""
    W, H = 5.0, 4.0
    b = 0.08
    X, Y = (lambda x: x - W / 2), (lambda y: y - H / 2)
    box((W * 0.985, H * 0.985, b), (0, 0, b / 2), P.concrete, bevel=0.02, name="foundation")
    box((W * 0.998, H * 0.998, b * 0.45), (0, 0, b * 0.225), P.concrete_dk, bevel=0.015, name="footing")
    # ---- runway
    asphalt = mat("asphalt", (0.17, 0.175, 0.185) if P.ca else (0.19, 0.18, 0.165), 0.95)
    box((W * 0.97, 1.86, 0.012), (0, Y(1.0), b + 0.004), asphalt, bevel=0.003, name="runway")
    top = b + 0.0125
    for y in (0.12, 1.88):
        box((W * 0.94, 0.03, 0.004), (0, Y(y), top), P.white, bevel=0, name="edge_line")
    for k in range(8):
        box((0.28, 0.035, 0.004), (X(0.62 + k * 0.54), Y(0.98), top), P.white, bevel=0, name="centre_line")
    for x in (0.2, 4.8):
        for k in range(8):
            y = 0.27 + k * 0.2 + (0.05 if k > 3 else 0)
            box((0.22, 0.08, 0.004), (X(x), Y(y), top), P.white, bevel=0, name="threshold")
    for x, y in ((1.0, 0.55), (2.75, 1.4)):
        # parking box: a yellow T for the nose wheel and corner marks
        box((0.5, 0.03, 0.005), (X(x), Y(y), top + 0.001), P.yellow, bevel=0, name="spot")
        box((0.03, 0.3, 0.005), (X(x) + 0.25, Y(y), top + 0.001), P.yellow, bevel=0, name="spot")
    for k in range(7):
        for y in (0.06, 1.94):
            lamp(P, info, X(0.35 + k * 0.717), Y(y), b + 0.02, rate=0.8, phase=k / 7.0, colour=(1.0, 0.85, 0.45) if y > 1 else (0.4, 0.8, 1.0))
    # taxiway to the hangar
    box((0.03, 0.42, 0.004), (X(1.5), Y(2.0), top), P.yellow, bevel=0, name="taxi_line")
    # ---- hangar: an open arched shed, so that aircraft really go inside
    hx, y0, y1 = X(1.5), 2.2, 3.86
    r, zs = 1.12, 0.74                      # half width and height of the arch
    m = P.hull if P.ca else P.hull_dk
    n = 20
    outer = [(r * math.cos(math.pi * k / n), zs * math.sin(math.pi * k / n) ** 0.8 if 0 < k < n else 0.0) for k in range(n + 1)]
    inner = [(x * 0.94, z * 0.93) for x, z in reversed(outer)]
    depth = y1 - y0
    poly_prism(outer + inner, depth, loc=(hx, Y((y0 + y1) / 2), b), material=m, axis="Y", bevel=0, name="hangar", smooth=True)
    poly_prism([(x * 0.93, z * 0.93) for x, z in outer], 0.04, loc=(hx, Y(y1 - 0.05), b), material=P.hull_dk, axis="Y", bevel=0, name="back_wall")
    box((r * 1.85, depth, 0.01), (hx, Y((y0 + y1) / 2), b + 0.005), P.dark, bevel=0, name="hangar_floor")
    for k in range(5):                      # ribs over the roof
        yy = y0 + 0.04 + k * (depth - 0.08) / 4
        rib = [(x * 1.02, z * 1.025) for x, z in outer] + [(x * 1.06, z * 1.07) for x, z in inner]
        poly_prism(rib, 0.05, loc=(hx, Y(yy), b), material=P.hull_dk if P.ca else P.hull, axis="Y", bevel=0, name="rib")
    team_stripe(P, hx, Y((y0 + y1) / 2), b + zs * 1.0, 0.16, depth * 0.86)
    for s in (-1, 1):                       # sliding doors pushed aside, hazard edges and floodlights
        box((0.17, 0.035, 0.36), (hx + s * (r - 0.02), Y(y0) - 0.03, b + 0.18), P.metal, bevel=0.005, name="door_leaf")
        box((0.03, 0.045, 0.36), (hx + s * (r - 0.115), Y(y0) - 0.03, b + 0.18), P.yellow, bevel=0.004, name="hazard")
        box((0.09, 0.05, 0.03), (hx + s * 0.45, Y(y0) - 0.03, b + zs * 0.93), P.light, bevel=0.004, name="floodlight")
        box((0.03, depth * 0.8, 0.02), (hx + s * 0.55, Y((y0 + y1) / 2), b + zs * 0.76), P.light, bevel=0.003, name="ceiling_light")
    # ---- tower block on the right
    t = block(P, X(3.75), Y(3.2), b, 1.3, 0.95, 0.34, m=P.hull if P.ca else P.concrete_dk)
    window_row(P, X(3.25), X(4.25), Y(3.2) - 0.48, b + 0.2, 5)
    door(P, X(3.75), Y(3.2) - 0.48, b, 0.16, 0.2)
    tx, ty = X(3.4), Y(3.35)
    hull(octo(0.3, 0.3, 0.07), octo(0.24, 0.24, 0.06), t, t + 0.55, loc=(tx, ty, 0), material=P.concrete if P.ca else P.hull, name="tower")
    hull(octo(0.36, 0.36, 0.09), octo(0.46, 0.46, 0.12), t + 0.55, t + 0.74, loc=(tx, ty, 0), material=P.glass, name="tower_cab")
    hull(octo(0.52, 0.52, 0.13), octo(0.44, 0.44, 0.11), t + 0.74, t + 0.79, loc=(tx, ty, 0), material=P.hull_dk, name="tower_roof")
    box((0.3, 0.3, 0.012), (tx, ty, t + 0.796), P.team, bevel=0.003, name="tower_team")
    beacon = info.animate(SPIN, 240, (tx, ty, t + 0.84))
    box((0.13, 0.03, 0.045), (tx, ty, t + 0.84), mat_glow(P, (1.0, 0.9, 0.4)), part=beacon, bevel=0.004, name="beacon")
    antenna(P, X(4.2), Y(3.45), t, 0.45, part="Body")
    # fuel tanks, a bowser and a windsock
    for k in range(2):
        tank(P, X(4.72), Y(3.55 - k * 0.36), b, 0.13, 0.3)
    box((0.34, 0.15, 0.05), (X(3.95), Y(2.32), b + 0.06), P.metal_dk, bevel=0.008, name="bowser_bed")
    cyl(0.075, 0.24, (X(4.0), Y(2.32), b + 0.15), P.yellow, axis="X", seg=12, name="bowser_tank")
    box((0.09, 0.14, 0.12), (X(3.8), Y(2.32), b + 0.13), P.hull, bevel=0.014, name="bowser_cab")
    cyl(0.012, 0.5, (X(4.8), Y(2.25), b + 0.25), P.metal, seg=8, name="sock_mast")
    sock = info.animate(WAVE, 12, (X(4.8), Y(2.25), b + 0.48))
    cyl(0.045, 0.26, (X(4.8) + 0.14, Y(2.25), b + 0.48), mat("windsock", (0.95, 0.4, 0.1), 0.7), axis="X", part=sock, seg=10, r2=0.022, bevel=0, name="windsock")
    if adv:
        # strategic command: a big dish, a second operations block and munitions
        cyl(0.03, 0.3, (X(4.15), Y(3.0), t + 0.1), P.metal_dk, seg=8, name="dish_post")
        sat = info.animate(SPIN, 25, (X(4.15), Y(3.0), t + 0.3))
        dish(P, X(4.15), Y(3.0), t + 0.33, 0.24, part=sat)
        block(P, X(3.55), Y(3.72), b, 1.1, 0.3, 0.5, m=P.hull_dk)
        for k in range(4):
            cyl(0.03, 0.26, (X(3.0) + (k % 2) * 0.08, Y(2.35) + (k // 2) * 0.09, b + 0.04), P.accent, axis="Y", seg=8, name="munition")
        for s in (-1, 1):
            lamp(P, info, hx + s * 0.95, Y(y0) - 0.05, b + 0.62, rate=1.0, phase=0.25 + s * 0.25)
    info.height = 1.3


@model("Shipyard", footprint=(3, 3))
def shipyard(P, info):
    naval_yard(P, info, 3.0, 3.0, False)


@model("AdvancedShipyard", footprint=(4, 3))
def adv_shipyard(P, info):
    naval_yard(P, info, 4.0, 3.0, True)


def naval_yard(P, info, W, H, adv):
    b = 0.06
    # piers around an open berth (shipyards sit on water)
    box((W * 0.97, 0.4, 0.12), (0, H * 0.3, b), P.concrete, bevel=0.012, name="pier_back")
    for s in (-1, 1):
        box((0.3, H * 0.8, 0.114), (s * (W * 0.485 - 0.15), -H * 0.05, b - 0.004), P.concrete, bevel=0.012, name="pier_side")
        for k in range(4):
            cyl(0.03, 0.2, (s * (W * 0.485 - 0.15), -H * 0.4 + k * 0.25, b), P.metal_dk, seg=8, name="bollard")
    t = block(P, 0, H * 0.38, b + 0.06, W * 0.6, 0.3, 0.35, m=P.hull if P.ca else P.concrete_dk)
    team_stripe(P, 0, H * 0.38 - 0.16, b + 0.3, W * 0.4, 0.02)
    # dock crane that rocks while working
    cx = -W * 0.32
    for y in (-0.1, 0.2):
        box((0.06, 0.06, 0.9), (cx, y, b + 0.5), P.yellow, bevel=0.006, name="crane_leg")
    box((0.08, 0.5, 0.08), (cx, 0.05, b + 0.96), P.yellow, bevel=0.008, name="crane_top")
    jib = info.animate(ROCK, 12, (cx, 0.05, b + 0.96))
    box((0.06, 0.06, 0.9), (cx + 0.45, 0.05, b + 0.98), P.yellow, part=jib, bevel=0.006, rot=(0, 90, 0), name="jib")
    cyl(0.004, 0.45, (cx + 0.75, 0.05, b + 0.74), P.metal_dk, part=jib, seg=4, bevel=0, name="cable")
    # floating buoys bob on the water
    for k, (x, y) in enumerate(((-0.4, -H * 0.45), (0.4, -H * 0.45))):
        buoy = info.animate(BOB, 0.03, (x, y, 0.02), phase=k * 0.5)
        cyl(0.05, 0.08, (x, y, 0.02), mat_red(P), part=buoy, seg=10, name="buoy")
        lamp(P, info, x, y, 0.08, rate=0.6, phase=k * 0.5)
    if adv:
        dish(P, W * 0.35, H * 0.35, b + 0.6, 0.15)
        cyl(0.03, 0.45, (W * 0.35, H * 0.35, b + 0.3), P.metal_dk, seg=8, name="dish_post")
    flag(P, info, W * 0.42, H * 0.1, b + 0.06, 0.7)
    info.height = 1.2


# ============================================================================================ tech

@model("TechCenter", footprint=(2, 2))
def tech_center(P, info):
    W = H = 2.0
    foundation(P, W, H)
    b = 0.08
    if P.ca:
        hull(octo(1.4, 1.4, 0.35), octo(1.1, 1.1, 0.28), b, b + 0.45, material=P.hull, name="hall")
        sphere(0.45, (0, 0, b + 0.45), P.glass, seg=24, rings=10, half=True, scale=(1, 1, 0.55), name="glass_dome")
    else:
        block(P, 0, 0, b, 1.4, 1.4, 0.5, m=P.concrete_dk)
        box((0.8, 0.8, 0.2), (0, 0.1, b + 0.63), P.hull, bevel=0.012, name="upper")
        rivet_row(P, (-0.6, -0.71, b + 0.4), (0.6, -0.71, b + 0.4), 10, axis_normal="Y")
    team_stripe(P, 0, -0.71, b + 0.25, 0.8, 0.02)
    door(P, 0, -0.72, b, 0.2, 0.22)
    sat = info.animate(SPIN, 30, (0.55, 0.55, b + 0.55))
    cyl(0.03, 0.4, (0.55, 0.55, b + 0.3), P.metal_dk, seg=8, name="sat_post")
    dish(P, 0.55, 0.55, b + 0.6, 0.18, part=sat)
    lamp(P, info, -0.6, 0.6, b + 0.6, rate=0.5, colour=(0.3, 0.8, 1.0))
    info.height = 1.2


@model("ResearchLab", footprint=(3, 3))
def research_lab(P, info):
    W = H = 3.0
    foundation(P, W, H)
    b = 0.08
    m = P.hull if P.ca else P.concrete_dk
    t = block(P, -0.3, 0.2, b, 1.6, 1.6, 0.45, m=m)
    # glowing reactor column with a floating ring
    cx, cy = 0.75, -0.6
    cyl(0.25, 0.08, (cx, cy, b + 0.04), P.metal_dk, seg=20, name="column_base")
    cyl(0.12, 0.9, (cx, cy, b + 0.5), P.glass, seg=16, name="column_glass")
    cyl(0.06, 0.88, (cx, cy, b + 0.5), mat_glow(P, (0.3, 1.0, 0.6) if P.ca else (1.0, 0.4, 0.2)), seg=10, bevel=0, name="column_core")
    ring = info.animate(BOB, 0.25, (cx, cy, b + 0.45))
    cyl(0.22, 0.04, (cx, cy, b + 0.45), P.metal, part=ring, seg=20, name="float_ring")
    spin = info.animate(SPIN, 60, (cx, cy, b + 0.97))
    for k in range(3):
        a = k * math.tau / 3
        box((0.04, 0.2, 0.03), (cx + math.cos(a) * 0.15, cy + math.sin(a) * 0.15, b + 0.97), P.hull_dk, part=spin, bevel=0.004,
            rot=(0, 0, math.degrees(a) + 90), name="emitter")
    for s in (-1, 1):
        pipe(P, (cx + s * 0.2, cy, b + 0.1), (-0.3 + s * 0.4, 0.2 - 0.8, b + 0.3))
    window_row(P, -1.0, 0.4, 0.2 - 0.81, b + 0.3, 4)
    team_stripe(P, -0.3, 0.2, t, 1.0, 0.12)
    vent_fan(P, info, -0.7, 0.6, t)
    vent_fan(P, info, 0.1, 0.6, t, speed=-350)
    info.height = 1.3


@model("Radar", footprint=(2, 2))
def radar(P, info):
    W = H = 2.0
    foundation(P, W, H)
    b = 0.08
    t = block(P, -0.25, -0.2, b, 1.1, 1.0, 0.4, m=P.hull if P.ca else P.concrete_dk)
    window_row(P, -0.7, 0.2, -0.71, b + 0.25, 3)
    team_stripe(P, -0.25, -0.2, t, 0.6, 0.1)
    # lattice tower carrying the dish (Extra, spun by the game)
    tx, ty = 0.45, 0.45
    for sx in (-1, 1):
        for sy in (-1, 1):
            cyl(0.02, 1.0, (tx + sx * 0.12, ty + sy * 0.12, b + 0.5), P.metal, seg=6, name="tower_leg")
    for k in range(4):
        box((0.28, 0.28, 0.015), (tx, ty, b + 0.2 + k * 0.25), P.metal_dk, bevel=0, name="tower_brace")
    info.pivots["Extra"] = (tx, ty, 1.1)
    info.extra_spins = True
    d = cyl(0.42, 0.06, (tx, ty + 0.05, 1.3), P.white, part="Extra", seg=24, r2=0.3, name="dish")
    d.rotation_euler = (math.radians(-70), 0, 0)
    box((0.08, 0.2, 0.08), (tx, ty - 0.02, 1.15), P.dark, part="Extra", bevel=0.01, name="dish_mount")
    cyl(0.012, 0.3, (tx, ty + 0.25, 1.3), P.metal_dk, axis="Y", part="Extra", seg=6, name="feed")
    lamp(P, info, tx, ty, b + 1.0, rate=0.5)
    info.height = 1.6


@model("CommCenter", footprint=(2, 2))
def comm_center(P, info):
    W = H = 2.0
    foundation(P, W, H)
    b = 0.08
    t = block(P, 0, -0.25, b, 1.3, 0.9, 0.45, m=P.hull if P.ca else P.concrete_dk)
    window_row(P, -0.5, 0.5, -0.71, b + 0.3, 4)
    team_stripe(P, 0, -0.25, t, 0.9, 0.1)
    # tall antenna mast with blinking aircraft warning lights
    mx, my = 0.0, 0.45
    for k in range(5):
        h = 2.2 - k * 0.0
        cyl(0.07 - k * 0.012, 0.44, (mx, my, b + 0.22 + k * 0.44), P.metal if k % 2 == 0 else mat_red(P), seg=8, r2=0.06 - k * 0.012,
            name="mast_section")
    for k in range(3):
        lamp(P, info, mx, my, b + 0.75 + k * 0.7, rate=0.7, phase=k * 0.15)
    dishes = info.animate(SPIN, 20, (mx, my, b + 1.2))
    for s in (-1, 1):
        dish(P, mx + s * 0.15, my, b + 1.2, 0.12, part=dishes, tilt=-90 + s * 10)
    for s in (-1, 1):
        cyl(0.004, 1.6, (mx + s * 0.6, my, b + 0.9), P.metal_dk, seg=4, bevel=0, name="guy_wire").rotation_euler = (0, math.radians(s * 20), 0)
    info.height = 2.4


@model("Superweapon", footprint=(3, 3))
def superweapon(P, info):
    W = H = 3.0
    foundation(P, W, H)
    b = 0.08
    if P.ca:
        # Helios uplink: pylons around an emitter, with a ring on Extra that the game spins
        block(P, 0, 0, b, 2.2, 2.2, 0.3, m=P.hull)
        for k in range(4):
            a = k * math.tau / 4 + math.pi / 4
            x, y = math.cos(a) * 0.85, math.sin(a) * 0.85
            box((0.18, 0.18, 1.2), (x, y, b + 0.3 + 0.6), P.hull_lt, bevel=0.02, rot=(0, 0, math.degrees(a)), name="pylon")
            lamp(P, info, x, y, b + 1.52, rate=0.4, phase=k * 0.25, colour=(0.3, 0.8, 1.0))
        cyl(0.25, 0.6, (0, 0, b + 0.6), P.metal_dk, seg=20, name="emitter_base")
        cyl(0.12, 0.8, (0, 0, b + 1.2), mat_glow(P, (0.4, 0.9, 1.0)), seg=16, r2=0.04, bevel=0, name="emitter")
        info.pivots["Extra"] = (0, 0, 1.4)
        info.extra_spins = True
        cyl(0.7, 0.06, (0, 0, 1.4), P.hull_dk, part="Extra", seg=32, name="ring")
        for k in range(8):
            a = k * math.tau / 8
            box((0.08, 0.08, 0.1), (math.cos(a) * 0.7, math.sin(a) * 0.7, 1.4), mat_glow(P, (0.4, 0.9, 1.0)), part="Extra", bevel=0.01,
                name="ring_node")
        team_stripe(P, 0, -1.1, b + 0.2, 1.0, 0.02)
    else:
        # Hammerfall silo: armoured doors around a missile that rises as it charges (Extra)
        block(P, 0, 0, b, 2.3, 2.3, 0.35, m=P.concrete_dk)
        for s in (-1, 1):
            box((0.45, 0.9, 0.06), (s * 0.48, 0, b + 0.38), P.hull, bevel=0.01, rot=(0, s * 65, 0), name="silo_door")
            rivet_row(P, (s * 0.3, -0.4, b + 0.5), (s * 0.3, 0.4, b + 0.5), 6, axis_normal="X")
        box((0.8, 0.8, 0.02), (0, 0, b + 0.36), P.dark, bevel=0, name="silo_mouth")
        for k in range(4):
            a = k * math.tau / 4
            lamp(P, info, math.cos(a) * 0.95, math.sin(a) * 0.95, b + 0.4, rate=1.2, phase=k * 0.25)
        box((2.32, 0.12, 0.1), (0, -1.0, b + 0.25), P.team, bevel=0.006, name="team_band")
        info.pivots["Extra"] = (0, 0, -0.6)
        cyl(0.12, 1.3, (0, 0, -0.6 + 0.65), P.white, part="Extra", seg=16, name="missile")
        cyl(0.12, 0.35, (0, 0, -0.6 + 1.47), mat_red(P), part="Extra", seg=16, r2=0.0, name="warhead")
        for k in range(4):
            box((0.02, 0.18, 0.22), (0, 0, -0.6 + 0.12), P.dark, part="Extra", bevel=0.004, rot=(0, 0, k * 45), name="fin")
        box((0.2, 0.2, 0.9), (1.05, 0.8, b + 0.45), P.hull_dk, bevel=0.012, name="gantry")
    info.height = 2.2


@model("SpecialPower", footprint=(2, 2))
def special_power(P, info):
    W = H = 2.0
    foundation(P, W, H)
    b = 0.08
    t = block(P, 0, 0.2, b, 1.3, 1.1, 0.4, m=P.hull if P.ca else P.concrete_dk)
    team_stripe(P, 0, 0.2, t, 0.8, 0.12)
    garage_door(P, 0, 0.2 - 0.57, b, 0.4, 0.26)
    # tracking dish that rocks to scan the sky
    cyl(0.05, 0.5, (0.4, 0.4, t + 0.25), P.metal_dk, seg=10, name="dish_post")
    scan = info.animate(ROCK, 20, (0.4, 0.4, t + 0.55))
    dish(P, 0.4, 0.4, t + 0.6, 0.28, part=scan, tilt=-55)
    lamp(P, info, -0.5, 0.6, t + 0.05, rate=0.8, colour=(0.3, 1.0, 0.4))
    info.height = 1.5


@model("Countermeasure", footprint=(2, 2))
def countermeasure(P, info):
    W = H = 2.0
    foundation(P, W, H)
    b = 0.08
    t = block(P, 0, 0, b, 1.2, 1.2, 0.35, m=P.hull if P.ca else P.concrete_dk)
    team_stripe(P, 0, -0.61, b + 0.25, 0.8, 0.02)
    # phased-array radar that turns and interceptor launch tubes
    radar_ = info.animate(SPIN, 45, (0, 0.2, t))
    cyl(0.12, 0.1, (0, 0.2, t + 0.05), P.metal_dk, part=radar_, seg=12, name="radar_base")
    box((0.5, 0.06, 0.4), (0, 0.2, t + 0.32), P.hull_lt, part=radar_, bevel=0.012, rot=(-15, 0, 0), name="array")
    box((0.42, 0.065, 0.32), (0, 0.17, t + 0.32), P.dark, part=radar_, bevel=0.004, rot=(-15, 0, 0), name="array_face")
    for i in range(3):
        for j in range(2):
            cyl(0.06, 0.3, (-0.3 + i * 0.3, -0.35 + j * 0.15, t + 0.12), P.metal, seg=10, name="launch_tube").rotation_euler = (math.radians(-20), 0, 0)
    lamp(P, info, 0.55, -0.55, t + 0.04, rate=0.5, colour=(0.3, 0.8, 1.0))
    info.height = 1.3


# ============================================================================================ defences

@model("mgbunker", footprint=(1, 1))
def mg_bunker(P, info):
    b = 0.0
    if P.ca:
        hull(octo(0.85, 0.85, 0.25), octo(0.6, 0.6, 0.18), b, b + 0.32, material=P.concrete, bevel=0.02, name="pillbox")
    else:
        sandbags(P, -0.42, -0.42, 0.42, -0.42, rows=3)
        sandbags(P, -0.42, 0.42, 0.42, 0.42, rows=3)
        sandbags(P, -0.42, -0.42, -0.42, 0.42, rows=3)
        sandbags(P, 0.42, -0.42, 0.42, 0.42, rows=3)
        box((0.7, 0.7, 0.24), (0, 0, b + 0.12), P.concrete_dk, bevel=0.02, name="pit")
        box((0.3, 0.012, 0.08), (0, -0.452, b + 0.2), P.team, bevel=0.002, name="team_banner")
    box((0.36, 0.03, 0.05), (0, -0.39, b + 0.18), P.team, bevel=0.004, name="team_band") if P.ca else None
    piv = (0, 0, 0.33)
    info.pivots["Turret"] = piv
    cyl(0.16, 0.12, (0, 0, piv[2] + 0.06), P.hull_dk, part="Turret", seg=14, name="cupola")
    box((0.18, 0.04, 0.04), (0, 0.14, piv[2] + 0.07), P.dark, part="Turret", bevel=0.008, name="slit")
    barrel(P, 0, 0.16, 0.2, 0.012, piv[2] + 0.07, brake=False, sleeve=False, info=info, recoil=0.03)
    info.height = 0.7
    info.muzzle_forward = 0.36
    info.muzzle_height = piv[2] + 0.07


def turret_base(P, r=0.38):
    if P.ca:
        hull(octo(0.85, 0.85, 0.22), octo(0.7, 0.7, 0.2), 0.0, 0.3, material=P.concrete, bevel=0.015, name="turret_base")
    else:
        box((0.85, 0.85, 0.3), (0, 0, 0.15), P.concrete_dk, bevel=0.02, name="turret_base")
        rivet_row(P, (-0.38, -0.43, 0.22), (0.38, -0.43, 0.22), 6, axis_normal="Y")
    cyl(r * 0.7, 0.1, (0, 0, 0.35), P.metal_dk, seg=18, name="turret_ring")
    box((0.4, 0.03, 0.05), (0, -0.375 if P.ca else -0.43, 0.2), P.team, bevel=0.004, name="team_band")


@model("aiturret", footprint=(1, 1))
def ai_turret(P, info):
    turret_base(P)
    piv = (0, 0, 0.4)
    info.pivots["Turret"] = piv
    if P.ca:
        # sentry gun: rotary barrels that spin when firing
        sphere(0.17, (0, 0, piv[2] + 0.1), P.hull, part="Turret", seg=16, rings=8, scale=(1, 1.1, 0.8), name="sentry_head")
        box((0.08, 0.05, 0.04), (0, 0.16, piv[2] + 0.16), P.glass, part="Turret", bevel=0.008, name="sensor")
        spin = info.animate(RECOIL, 0.02, (0, 0.16, piv[2] + 0.08), parent="Turret")
        for k in range(4):
            a = k * math.tau / 4
            cyl(0.01, 0.28, (math.cos(a) * 0.025, 0.3, piv[2] + 0.08 + math.sin(a) * 0.025), P.metal_dk, axis="Y", part=spin, seg=6, name="rotary")
        info.muzzle_forward = 0.45
    else:
        # incinerator: fuel drum on a mount with a glowing nozzle
        cyl(0.13, 0.28, (0, -0.05, piv[2] + 0.12), P.accent, axis="Y", part="Turret", seg=14, name="fuel_drum")
        cyl(0.04, 0.25, (0, 0.2, piv[2] + 0.12), P.metal_dk, axis="Y", part="Turret", seg=10, name="nozzle")
        flame = info.animate(BOB, 0.01, (0, 0.33, piv[2] + 0.12), parent="Turret")
        sphere(0.025, (0, 0.33, piv[2] + 0.12), mat_glow(P, (1.0, 0.55, 0.15)), part=flame, seg=8, rings=6, name="pilot")
        info.muzzle_forward = 0.4
    info.muzzle_height = 0.55
    info.height = 0.9


@model("avturret", footprint=(1, 1))
def av_turret(P, info):
    turret_base(P)
    piv = (0, 0, 0.4)
    info.pivots["Turret"] = piv
    if P.ca:
        hull(octo(0.36, 0.42, 0.1), octo(0.28, 0.3, 0.08), 0.0, 0.16, loc=(0, 0, piv[2]), material=P.hull, part="Turret", bevel=0.01, name="rail_house")
        for s in (-1, 1):
            box((0.03, 0.5, 0.05), (s * 0.04, 0.38, piv[2] + 0.08), P.metal_dk, part="Turret", bevel=0.006, name="rail")
        for k in range(3):
            cyl(0.06, 0.02, (0, 0.25 + k * 0.12, piv[2] + 0.08), mat_glow(P), axis="Y", part="Turret", seg=12, bevel=0, name="coil")
        info.muzzle_forward = 0.8
    else:
        box((0.36, 0.4, 0.18), (0, 0, piv[2] + 0.09), P.hull, part="Turret", bevel=0.012, name="gun_house")
        barrel(P, 0, 0.2, 0.55, 0.03, piv[2] + 0.1, info=info, recoil=0.08)
        info.muzzle_forward = 0.8
    info.muzzle_height = 0.55
    info.height = 0.9


@model("aadefense", footprint=(1, 1))
def aa_defense(P, info):
    turret_base(P)
    piv = (0, 0, 0.4)
    info.pivots["Turret"] = piv
    cyl(0.1, 0.1, (0, 0, piv[2] + 0.05), P.hull_dk, part="Turret", seg=12, name="mount")
    if P.ca:
        for s in (-1, 1):
            pod = box((0.12, 0.3, 0.14), (s * 0.13, 0.05, piv[2] + 0.2), P.hull, part="Turret", bevel=0.012, rot=(35, 0, 0), name="missile_pod")
            for k in (-0.03, 0.03):
                c = cyl(0.022, 0.03, (s * 0.13 + k, 0.2, piv[2] + 0.31), P.white, axis="Y", part="Turret", seg=8, r2=0.004, bevel=0, name="missile_tip")
                c.rotation_euler = (math.radians(-90 + 35), 0, 0)
    else:
        for s in (-1, 1):
            for k in (-0.025, 0.025):
                b_ = cyl(0.012, 0.42, (s * 0.1 + k, 0.15, piv[2] + 0.22), P.metal_dk, axis="Y", part="Turret", seg=6, name="flak_barrel")
                b_.rotation_euler = (math.radians(-90 + 40), 0, 0)
        box((0.3, 0.12, 0.12), (0, -0.05, piv[2] + 0.14), P.hull, part="Turret", bevel=0.01, name="breech")
    radar_ = info.animate(SPIN, 180, (0, -0.15, piv[2] + 0.25), parent="Turret")
    box((0.14, 0.02, 0.06), (0, -0.15, piv[2] + 0.28), P.metal, part=radar_, bevel=0.004, name="radar")
    info.muzzle_forward = 0.35
    info.muzzle_height = 0.6
    info.height = 0.9


@model("artillery", footprint=(2, 2))
def artillery(P, info):
    b = 0.0
    if P.ca:
        hull(octo(1.8, 1.8, 0.5), octo(1.4, 1.4, 0.4), b, b + 0.35, material=P.concrete, bevel=0.02, name="citadel")
    else:
        cyl(0.9, 0.25, (0, 0, b + 0.125), P.concrete_dk, seg=24, name="mortar_pit")
        sandbags(P, -0.8, -0.8, 0.8, -0.8, rows=2)
        for k in range(4):
            box((0.16, 0.16, 0.12), (-0.6 + k * 0.4, 0.75, b + 0.31), P.leather, bevel=0.012, name="shell_crate")
    box((1.0, 0.1, 0.05), (0, -0.85, b + 0.3), P.team, bevel=0.006, name="team_band")
    piv = (0, 0, 0.4)
    info.pivots["Turret"] = piv
    cyl(0.35, 0.1, (0, 0, piv[2] + 0.05), P.metal_dk, part="Turret", seg=20, name="traverse_ring")
    box((0.5, 0.55, 0.25), (0, -0.05, piv[2] + 0.22), P.hull, part="Turret", bevel=0.015, name="gun_house")
    gun = info.animate(RECOIL, 0.1, (0, 0.25, piv[2] + 0.25), parent="Turret")
    b_ = cyl(0.045, 0.75, (0, 0.25 + 0.34, piv[2] + 0.25 + 0.16), P.metal, axis="Y", part=gun, seg=14, name="barrel")
    b_.rotation_euler = (math.radians(-90 + 25), 0, 0)
    br = cyl(0.065, 0.08, (0, 0.25 + 0.68, piv[2] + 0.25 + 0.32), P.metal_dk, axis="Y", part=gun, seg=14, name="brake")
    br.rotation_euler = (math.radians(-90 + 25), 0, 0)
    info.muzzle_forward = 0.95
    info.muzzle_height = 0.75
    info.height = 0.9


# ============================================================================================ civilian and tech (neutral)

@model("civ_house", footprint=(2, 2))
def civ_house(P, info):
    house(P, info, 2.0, 2.0, (0.85, 0.8, 0.68), (0.55, 0.25, 0.2))


@model("civ_barn", footprint=(2, 3))
def civ_barn(P, info):
    house(P, info, 2.0, 3.0, (0.6, 0.22, 0.18), (0.35, 0.3, 0.28), barn=True)


def house(P, info, W, H, wall, roof, barn=False):
    wm, rm = mat("wall", wall, 0.9), mat("roof", roof, 0.8)
    box((W * 0.95, H * 0.95, 0.02), (0, 0, 0.01), mat("yard", (0.35, 0.42, 0.22), 1.0), bevel=0, name="yard")
    w, d = W * 0.6, H * 0.55
    box((w, d, 0.38), (0, 0, 0.19), wm, bevel=0.01, name="walls")
    poly_prism([(-w / 2 - 0.06, 0), (w / 2 + 0.06, 0), (0, 0.32 if not barn else 0.4)], d + 0.1, loc=(0, 0, 0.38), material=rm, axis="Y",
               bevel=0.008, name="roof")
    if barn:
        box((0.36, 0.03, 0.32), (0, -d / 2 - 0.01, 0.16), mat("barn_door", (0.45, 0.16, 0.12), 0.9), bevel=0.006, name="barn_door")
        for s in (-1, 1):
            box((0.03, 0.035, 0.42), (s * 0.12, -d / 2 - 0.02, 0.16), P.white, bevel=0, rot=(0, s * 37, 0), name="door_brace")
        cyl(0.16, 0.7, (w / 2 + 0.25, 0.2, 0.35), mat("silo_grain", (0.7, 0.72, 0.7), 0.5, 0.4), seg=16, name="grain_silo")
        sphere(0.16, (w / 2 + 0.25, 0.2, 0.7), mat("silo_grain", (0.7, 0.72, 0.7), 0.5, 0.4), seg=16, rings=8, half=True, name="silo_cap")
        vane = info.animate(SPIN, 15, (0, 0, 0.82))
        box((0.012, 0.16, 0.04), (0, 0.02, 0.82), P.metal_dk, part=vane, bevel=0, name="weather_vane")
    else:
        door(P, -w * 0.2, -d / 2 - 0.005, 0.0, 0.1, 0.18)
        window_row(P, 0.0, w * 0.4, -d / 2 - 0.005, 0.2, 2, w=0.08, h=0.08)
        box((0.1, 0.1, 0.25), (w * 0.3, d * 0.2, 0.62), mat("brick", (0.5, 0.28, 0.2), 0.9), bevel=0.006, name="chimney")
        smoke = info.animate(BOB, 0.06, (w * 0.3, d * 0.2, 0.8))
        sphere(0.06, (w * 0.3, d * 0.2, 0.8), mat("smoke", (0.6, 0.6, 0.6), 1.0), part=smoke, seg=8, rings=5, name="smoke")
        for k in range(6):
            cyl(0.012, 0.12, (-W * 0.45 + k * 0.17, -H * 0.45, 0.06), mat("fence", (0.55, 0.42, 0.3), 0.9), seg=5, name="fence_post")
        box((1.0, 0.012, 0.02), (-W * 0.45 + 0.43, -H * 0.45, 0.09), mat("fence", (0.55, 0.42, 0.3), 0.9), bevel=0, name="fence_rail")
    info.height = 0.9


# ---- shelters: empty strongpoints on generated maps that infantry can occupy

def bag_wall(x0, y0, x1, y1, z=0.0, rows=3, gap=0.085):
    """Low wall of sandbags from one point to another."""
    m = mat("sandbag", (0.62, 0.55, 0.40), 0.95)
    m2 = mat("sandbag_dk", (0.52, 0.46, 0.33), 0.95)
    d = Vector((x1 - x0, y1 - y0, 0))
    n = max(1, int(d.length / gap))
    ang = math.degrees(math.atan2(d.y, d.x))
    for r in range(rows):
        for k in range(n - (r % 2)):
            p = Vector((x0, y0, 0)) + d * ((k + 0.5 + 0.5 * (r % 2)) / n)
            box((gap * 0.95, 0.06, 0.042), (p.x, p.y, z + 0.02 + r * 0.038), m if (k + r) % 3 else m2, bevel=0.012, seg=1, rot=(0, 0, ang), name="sandbag")


def rubble_heap(cx, cy, r, n, m, seed, z=0.0):
    rnd = _rng(901, seed)
    for _ in range(n):
        a, d = rnd.random() * 6.283, r * rnd.random() ** 0.7
        k = 0.04 + rnd.random() * 0.07
        box((k * 1.5, k, k), (cx + math.cos(a) * d, cy + math.sin(a) * d, z + k * 0.35 + max(0.0, (r - d)) * 0.18), m, bevel=0.006, seg=1,
            rot=(rnd.random() * 40, rnd.random() * 40, rnd.random() * 180), name="rubble")


@model("shelter_bunker", footprint=(2, 2))
def shelter_bunker(P, info):
    con, old = mat("bunker_concrete", (0.56, 0.55, 0.50), 0.95), mat("bunker_stained", (0.43, 0.42, 0.37), 0.95)
    dark = mat("slit_dark", (0.04, 0.04, 0.045), 1.0)
    turf = mat("turf", (0.33, 0.37, 0.20), 1.0)
    hull(octo(1.9, 1.9, 0.5), octo(1.62, 1.62, 0.42), 0.0, 0.09, material=turf, bevel=0.03, name="earth_bank")
    hull(octo(1.46, 1.46, 0.42), octo(1.32, 1.32, 0.38), 0.03, 0.30, material=con, bevel=0.02, name="lower_wall")
    hull(octo(1.24, 1.24, 0.36), octo(1.24, 1.24, 0.36), 0.29, 0.40, material=dark, bevel=0, name="firing_gap")
    for k in range(8):                                                           # posts between the firing slits
        a = math.radians(22.5 + k * 45)
        box((0.13, 0.13, 0.13), (math.cos(a) * 0.62, math.sin(a) * 0.62, 0.345), con, bevel=0.01, rot=(0, 0, math.degrees(a)), name="post")
    hull(octo(1.50, 1.50, 0.44), octo(1.18, 1.18, 0.36), 0.39, 0.56, material=con, bevel=0.025, name="roof_slab")
    hull(octo(1.0, 1.0, 0.3), octo(0.8, 0.8, 0.26), 0.55, 0.60, material=turf, bevel=0.02, name="roof_turf")
    box((0.34, 0.10, 0.30), (0, -0.72, 0.15), old, bevel=0.012, name="door_frame")
    box((0.22, 0.03, 0.24), (0, -0.775, 0.13), mat("rust_door", (0.36, 0.24, 0.17), 0.8, 0.4), bevel=0.006, name="steel_door")
    for x in (-0.05, 0.05):
        box((0.02, 0.02, 0.22), (x, -0.795, 0.13), P.metal_dk, bevel=0, name="door_rib")
    bag_wall(-0.66, -0.90, -0.24, -0.90)
    bag_wall(0.24, -0.90, 0.66, -0.90)
    bag_wall(-0.36, 0.30, 0.36, 0.30, z=0.57, rows=2)
    cyl(0.055, 0.12, (0.28, -0.12, 0.65), P.metal_dk, seg=10, name="vent_pipe")
    cyl(0.085, 0.03, (0.28, -0.12, 0.715), P.metal, seg=10, name="vent_cap")
    rubble_heap(0.74, 0.62, 0.16, 9, old, 1, z=0.06)
    flag(P, info, -0.42, -0.30, 0.56, 0.42)
    info.height = 1.0


@model("shelter_tower", footprint=(1, 1))
def shelter_tower(P, info):
    stone, dk = mat("tower_stone", (0.60, 0.57, 0.50), 0.95), mat("tower_stone_dk", (0.45, 0.42, 0.37), 0.95)
    wood, dark = mat("tower_wood", (0.42, 0.30, 0.19), 0.9), mat("slit_dark", (0.04, 0.04, 0.045), 1.0)
    hull(octo(0.86, 0.86, 0.14), octo(0.80, 0.80, 0.13), 0.0, 0.07, material=dk, bevel=0.012, name="footing")
    hull(octo(0.64, 0.64, 0.10), octo(0.52, 0.52, 0.09), 0.06, 0.92, material=stone, bevel=0.012, name="shaft")
    rnd = _rng(902, 3)
    for k in range(16):                                                          # odd stones that stand out of the wall
        z = 0.14 + rnd.random() * 0.7
        half = 0.32 - 0.06 * (z - 0.06) / 0.86
        t, side = (rnd.random() - 0.5) * 0.36, k % 4
        p = ((t, -half), (half, t), (t, half), (-half, t))[side]
        box((0.11, 0.022, 0.05) if side % 2 == 0 else (0.022, 0.11, 0.05), (p[0], p[1], z), dk, bevel=0.004, name="stone")
    box((0.15, 0.03, 0.24), (0, -0.325, 0.18), wood, bevel=0.006, name="door")
    for z in (0.5, 0.74):
        for sx, sy in ((0, -1), (0, 1), (1, 0), (-1, 0)):
            h = 0.325 - 0.06 * (z - 0.06) / 0.86
            box((0.045, 0.02, 0.13) if sx == 0 else (0.02, 0.045, 0.13), (sx * h, sy * h, z), dark, bevel=0, name="loophole")
    box((0.76, 0.76, 0.05), (0, 0, 0.945), wood, bevel=0.008, name="platform")
    for s in (-1, 1):
        for t in (-1, 1):
            box((0.05, 0.05, 0.46), (s * 0.33, t * 0.33, 1.19), wood, bevel=0.006, name="roof_post")
            capsule((s * 0.26, t * 0.26, 0.74), (s * 0.35, t * 0.35, 0.92), 0.018, wood, name="brace")
    for x0, y0, x1, y1 in ((-0.33, -0.34, 0.33, -0.34), (-0.33, 0.34, 0.33, 0.34), (-0.34, -0.33, -0.34, 0.33), (0.34, -0.33, 0.34, 0.33)):
        bag_wall(x0, y0, x1, y1, z=0.965, rows=4)
    hull(octo(0.94, 0.94, 0.02), octo(0.10, 0.10, 0.02), 1.41, 1.63, material=mat("tower_roof", (0.36, 0.23, 0.18), 0.9), bevel=0.008, name="roof")
    box((0.3, 0.014, 0.16), (0, -0.385, 1.03), P.team, bevel=0.002, name="team_banner")
    box((0.3, 0.014, 0.16), (0, 0.385, 1.03), P.team, bevel=0.002, name="team_banner")
    info.height = 1.7


@model("shelter_block", footprint=(3, 2))
def shelter_block(P, info):
    brick, brick_dk = mat("ruin_brick", (0.52, 0.29, 0.21), 0.95), mat("ruin_brick_dk", (0.40, 0.23, 0.17), 0.95)
    con, dark = mat("ruin_concrete", (0.52, 0.50, 0.46), 0.95), mat("slit_dark", (0.04, 0.04, 0.045), 1.0)
    roof = mat("ruin_roof", (0.30, 0.31, 0.32), 0.9)
    box((2.84, 1.84, 0.05), (0, 0, 0.025), con, bevel=0.01, name="floor")
    box((2.30, 1.30, 0.66), (0, 0, 0.36), dark, bevel=0, name="inside")
    # two storeys of piers and bands, so that the openings are real gaps in the wall
    def wall(x0, y0, x1, y1, z0, z1, bays):
        d = Vector((x1 - x0, y1 - y0, 0))
        ang = math.degrees(math.atan2(d.y, d.x))
        L = d.length
        vertical = abs(d.y) > abs(d.x)
        for k in range(bays + 1):
            p = Vector((x0, y0, 0)) + d * (k / bays)
            if vertical and k in (0, bays):
                continue                                                         # the corner belongs to the other wall
            box((0.15, 0.13, z1 - z0), (p.x, p.y, (z0 + z1) / 2), brick, bevel=0.006, seg=1, rot=(0, 0, ang), name="pier")
        mid = Vector((x0, y0, 0)) + d * 0.5
        box((L - 0.14, 0.10, 0.13), (mid.x, mid.y, z0 + 0.065), brick, bevel=0.006, seg=1, rot=(0, 0, ang), name="sill")
        box((L - 0.14 if vertical else L + 0.16, 0.14, 0.07), (mid.x, mid.y, z1 - 0.02), con, bevel=0.008, seg=1, rot=(0, 0, ang), name="band")
    W, D = 1.25, 0.76
    for z0, z1 in ((0.05, 0.42), (0.42, 0.80)):
        wall(-W, -D, W, -D, z0, z1, 6)
        wall(-W, D, W, D, z0, z1, 6)
        wall(-W, -D, -W, D, z0, z1, 4)
        wall(W, -D, W, D, z0, z1, 4)
    # half of the third storey is gone
    wall(-W, -D, -0.2, -D, 0.80, 1.16, 3)
    wall(-W, D, -0.2, D, 0.80, 1.16, 3)
    wall(-W, -D, -W, D, 0.80, 1.16, 4)
    box((1.0, 1.36, 0.34), (-0.72, 0, 0.97), dark, bevel=0, name="inside_top")
    box((1.22, 1.68, 0.06), (-0.72, 0, 1.18), roof, bevel=0.01, name="roof")
    box((1.36, 1.50, 0.05), (0.56, 0, 0.80), roof, bevel=0.01, name="open_floor")
    rnd = _rng(903, 7)
    for y in (-D, D):                                                            # broken wall ends
        for k in range(7):
            h = 0.30 - k * 0.04 + rnd.random() * 0.05
            box((0.09, 0.10, h), (-0.10 + k * 0.09, y, 0.80 + h / 2), brick if k % 2 else brick_dk, bevel=0.006, name="broken")
    for k in range(5):
        capsule((-0.12, -0.6 + k * 0.3, 1.14), (0.02 + rnd.random() * 0.16, -0.6 + k * 0.3, 1.08 + rnd.random() * 0.12), 0.008, P.metal_dk, seg=5, name="rebar")
    rubble_heap(0.75, 0.25, 0.36, 26, brick_dk, 2, z=0.82)
    rubble_heap(1.30, -0.80, 0.14, 8, brick, 5)
    rubble_heap(-1.28, 0.82, 0.12, 7, brick_dk, 6)
    bag_wall(0.25, -0.62, 1.10, -0.62, z=0.83, rows=3)
    bag_wall(1.12, -0.55, 1.12, 0.10, z=0.83, rows=3)
    for x in (-0.83, 0.0, 0.83):
        bag_wall(x - 0.17, -0.80, x + 0.17, -0.80, z=0.18, rows=2)
    bag_wall(-0.30, -0.93, 0.30, -0.93, z=0.05, rows=2)
    cyl(0.10, 0.62, (-0.95, 0.45, 1.50), brick, seg=12, r2=0.08, name="chimney")
    cyl(0.095, 0.04, (-0.95, 0.45, 1.79), con, seg=12, name="chimney_rim")
    box((0.50, 0.016, 0.22), (-0.72, -0.845, 1.00), P.team, bevel=0.002, name="team_banner")
    box((0.50, 0.016, 0.22), (-0.72, 0.845, 1.00), P.team, bevel=0.002, name="team_banner")
    info.height = 1.5


@model("civ_chapel", footprint=(2, 2))
def civ_chapel(P, info):
    stone, roof = mat("stone", (0.72, 0.7, 0.64), 0.9), mat("slate", (0.3, 0.32, 0.36), 0.8)
    box((0.7, 1.2, 0.45), (0, 0.1, 0.225), stone, bevel=0.01, name="nave")
    poly_prism([(-0.4, 0), (0.4, 0), (0, 0.35)], 1.25, loc=(0, 0.1, 0.45), material=roof, axis="Y", bevel=0.008, name="roof")
    box((0.32, 0.32, 0.9), (0, -0.62, 0.45), stone, bevel=0.01, name="tower")
    cyl(0.23, 0.4, (0, -0.62, 1.1), roof, seg=4, r2=0.0, bevel=0, name="spire").rotation_euler = (0, 0, math.radians(45))
    bell = info.animate(ROCK, 20, (0, -0.62, 0.8))
    sphere(0.06, (0, -0.62, 0.74), mat("bronze", (0.7, 0.5, 0.2), 0.4, 0.8), part=bell, seg=10, rings=6, half=True, scale=(1, 1, -1.2), name="bell")
    box((0.12, 0.02, 0.2), (0, -0.79, 0.12), mat("chapel_door", (0.4, 0.25, 0.15), 0.9), bevel=0.004, name="door")
    for s in (-1, 1):
        for k in range(3):
            box((0.02, 0.08, 0.16), (s * 0.355, -0.2 + k * 0.3, 0.27), mat("stained", (0.5, 0.3, 0.8), 0.2, 0.0, emit=0.5), bevel=0.004, name="window")
    info.height = 1.4


@model("civ_watertower", footprint=(1, 1))
def civ_watertower(P, info):
    for sx in (-1, 1):
        for sy in (-1, 1):
            cyl(0.025, 0.75, (sx * 0.2, sy * 0.2, 0.375), P.metal_dk, seg=6, name="leg")
    for k in range(2):
        box((0.44, 0.44, 0.012), (0, 0, 0.25 + k * 0.3), P.metal_dk, bevel=0, name="brace")
    cyl(0.3, 0.32, (0, 0, 0.91), mat("tank_paint", (0.7, 0.72, 0.68), 0.6, 0.3), seg=20, name="water_tank")
    cyl(0.32, 0.14, (0, 0, 1.14), P.metal_dk, seg=20, r2=0.03, bevel=0, name="tank_roof")
    lamp(P, info, 0, 0, 1.22, rate=0.4)
    info.height = 1.3


@model("tech_derrick", footprint=(2, 2))
def tech_derrick(P, info):
    foundation(P, 2.0, 2.0)
    b = 0.08
    # pump jack: walking beam rocks on its frame
    for s in (-1, 1):
        box((0.04, 0.3, 0.5), (s * 0.08, 0.0, b + 0.25), P.metal_dk, bevel=0.004, rot=(0, 0, 0), name="samson_post")
    beam = info.animate(ROCK, 14, (0, 0.0, b + 0.5))
    box((0.08, 1.0, 0.06), (0, 0.0, b + 0.52), mat("pump", (0.85, 0.6, 0.15), 0.5), part=beam, bevel=0.008, name="walking_beam")
    hull(octo(0.12, 0.2, 0.0), octo(0.12, 0.2, 0.0), b + 0.4, b + 0.6, loc=(0, 0.52, 0), material=mat("pump", (0.85, 0.6, 0.15), 0.5), part=beam,
         bevel=0.01, name="horse_head")
    box((0.2, 0.2, 0.2), (0, -0.52, b + 0.45), P.metal_dk, part=beam, bevel=0.01, name="counterweight")
    cyl(0.04, 0.3, (0, 0.55, b + 0.15), P.metal, seg=8, name="wellhead")
    tank(P, -0.6, 0.5, b, 0.22, 0.4)
    tank(P, -0.6, -0.1, b, 0.18, 0.35)
    pipe(P, (0, 0.55, b + 0.05), (-0.45, 0.5, b + 0.05))
    flag(P, info, 0.7, -0.7, b, 0.6)
    info.height = 1.7


@model("tech_hospital", footprint=(2, 2))
def tech_hospital(P, info):
    foundation(P, 2.0, 2.0)
    b = 0.08
    t = block(P, 0, 0.1, b, 1.4, 1.2, 0.45, m=P.white, roof=P.concrete_dk)
    for s in (-1, 1):
        box((0.3, 0.02, 0.08), (0, 0.1 - 0.61, b + 0.33), mat_red(P), bevel=0.002, name="cross_h")
    box((0.08, 0.02, 0.3), (0, 0.1 - 0.61, b + 0.33), mat_red(P), bevel=0.002, name="cross_v")
    window_row(P, -0.6, -0.2, 0.1 - 0.61, b + 0.3, 2)
    window_row(P, 0.2, 0.6, 0.1 - 0.61, b + 0.3, 2)
    door(P, 0, 0.1 - 0.62, b, 0.2, 0.18)
    helipad(P, 0.0, 0.2, t, 0.35)
    lamp(P, info, 0.6, 0.65, t + 0.03, rate=0.8)
    lamp(P, info, -0.6, 0.65, t + 0.03, rate=0.8, phase=0.5)
    info.height = 1.0


@model("tech_relay", footprint=(2, 2))
def tech_relay(P, info):
    foundation(P, 2.0, 2.0)
    b = 0.08
    block(P, -0.45, -0.45, b, 0.6, 0.5, 0.3, m=P.concrete)
    for sx in (-1, 1):
        for sy in (-1, 1):
            cyl(0.02, 1.6, (0.3 + sx * 0.15, 0.3 + sy * 0.15, b + 0.8), P.metal, seg=6, name="mast_leg")
    for k in range(5):
        box((0.34, 0.34, 0.012), (0.3, 0.3, b + 0.2 + k * 0.33), P.metal_dk, bevel=0, name="mast_brace")
    turn = info.animate(SPIN, 35, (0.3, 0.3, b + 1.62))
    dish(P, 0.3, 0.3, b + 1.75, 0.25, part=turn, tilt=-60)
    lamp(P, info, 0.3, 0.3, b + 1.62, rate=0.6)
    info.height = 2.0


@model("tech_depot", footprint=(3, 2))
def tech_depot(P, info):
    foundation(P, 3.0, 2.0)
    b = 0.08
    t = block(P, -0.4, 0.2, b, 1.6, 1.1, 0.5, m=P.concrete_dk)
    garage_door(P, -0.4, 0.2 - 0.57, b, 0.6, 0.35)
    for i in range(3):
        for j in range(2):
            box((0.2, 0.2, 0.18), (0.85 + j * 0.25, -0.5 + i * 0.3, b + 0.09), mat("crate", (0.45, 0.36, 0.2), 0.8), bevel=0.01, name="crate")
    box((0.2, 0.2, 0.18), (0.97, -0.2, b + 0.27), mat("crate", (0.45, 0.36, 0.2), 0.8), bevel=0.01, name="crate")
    lamp(P, info, -0.4, 0.2 - 0.58, b + 0.42, rate=0.5, colour=(1.0, 0.8, 0.2))
    info.height = 1.0


@model("tunnel", footprint=(2, 2))
def tunnel(P, info):
    """Free Militia tunnel entrance: a timbered hole in a heap of earth."""
    earth, earth_dk = mat("earth", (0.40, 0.31, 0.21), 0.95), mat("earth_dk", (0.30, 0.23, 0.16), 0.95)
    black = mat("hole", (0.03, 0.03, 0.03), 1.0)
    r = random.Random(4)
    for x, y, rad, h in ((0, 0.18, 0.78, 0.62), (-0.42, 0.25, 0.5, 0.42), (0.45, 0.2, 0.48, 0.46), (0.05, 0.5, 0.45, 0.5)):
        sphere(rad, (x, y, 0), earth, seg=18, rings=10, scale=(1, 0.8, h / rad), half=True, name="heap")
    for k in range(16):
        a = r.uniform(0, 2 * math.pi)
        x, y = math.cos(a) * 0.8, 0.1 + math.sin(a) * 0.66
        if y < -0.25 and abs(x) < 0.45:
            continue
        s = r.uniform(0.06, 0.13)
        box((s, s * 1.2, s * 0.8), (x, y, s * 0.3), P.concrete_dk if k % 3 else earth_dk, bevel=0.02, rot=(r.uniform(-20, 20), r.uniform(-20, 20), r.uniform(0, 90)), name="rock")
    # the shaft: dark opening, timber frames, planks and rails
    box((0.62, 0.8, 0.50), (0, -0.18, 0.25), earth_dk, bevel=0.03, name="porch")
    box((0.48, 0.02, 0.42), (0, -0.585, 0.21), black, bevel=0, name="hole")
    for y in (-0.6, -0.72, -0.84):
        for s in (-1, 1):
            box((0.06, 0.06, 0.48), (s * 0.27, y, 0.24), P.leather, bevel=0.008, name="post")
        box((0.68, 0.07, 0.07), (0, y, 0.5), P.leather, bevel=0.008, name="lintel")
    for k in range(5):
        box((0.12, 0.34, 0.02), (-0.26 + 0.13 * k, -0.73, 0.545), P.accent if k % 2 else P.leather, bevel=0.003, rot=(0, 0, r.uniform(-3, 3)), name="roof_plank")
    for k in range(6):
        box((0.42, 0.04, 0.02), (0, -0.93 + 0.07 * k, 0.012), P.leather, bevel=0.003, name="sleeper")
    for s in (-1, 1):
        box((0.02, 0.42, 0.02), (s * 0.12, -0.76, 0.03), P.metal, bevel=0, name="rail")
    # lantern, sandbags, spoil and a hidden hatch at the back
    cyl(0.01, 0.08, (0.2, -0.86, 0.43), P.metal_dk, seg=6, bevel=0, name="lantern_hook")
    glow = info.animate(BLINK, 0.6, (0.2, -0.86, 0.37))
    cyl(0.03, 0.06, (0.2, -0.86, 0.37), P.light, part=glow, seg=8, bevel=0.004, name="lantern")
    sand = mat("sand", (0.62, 0.54, 0.36), 0.95)
    for s in (-1, 1):
        for row in range(4):
            for k in range(4 - row // 2):
                box((0.12, 0.07, 0.05), (s * (0.4 + 0.12 * k + 0.06 * (row % 2)), -0.82, 0.03 + row * 0.045), sand, bevel=0.016, seg=1, rot=(0, 0, r.uniform(-4, 4)), name="sandbag")
    cyl(0.17, 0.05, (0.35, 0.3, 0.45), P.metal, seg=16, bevel=0.01, name="hatch")
    cyl(0.03, 0.03, (0.35, 0.3, 0.485), P.accent, axis="X", seg=8, name="hatch_grip")
    # a net over poles with the team colour on it
    for s in (-1, 1):
        cyl(0.012, 0.62, (s * 0.72, -0.5, 0.31), P.leather, seg=6, bevel=0, name="net_pole")
    flag(P, info, -0.72, -0.5, 0.0, h=0.95)
    box((0.3, 0.02, 0.1), (0, -0.885, 0.505), P.team, bevel=0.003, name="team_board")
    info.height = 0.8
