"""Dresses the shapes of the two older sides for the three younger ones.

A model of the Free Militia ("fm") and the Warlords ("wl") starts from the Dominion shape, one of the Mirror Corps ("mc") from
the Alliance shape. The palette recolours it (kit.Palette) and the functions here add what makes the side recognisable:
    fm   scrap plates in odd colours, tarps, tyres, sandbags, rags on sticks, straw hats
    mc   glowing crystals and light strips, tilted mirror panels
    wl   horns, gold trim, war banners, braziers, capes
Decorations find their place by shooting rays at the finished model, so they work for every shape.
"""
import math
import random

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

from kit import BOB, ROCK, SPIN, WAVE, box, capsule, cyl, mat, sphere

AIR = {"fighter", "bomber", "recon_air", "stealth_air", "heli_attack", "adv_heli", "transport_air"}
SMALL = {"mgbunker", "aiturret", "avturret", "aadefense", "Silo"}


class Surface:
    """Rays against one part of the model (world space)."""

    def __init__(self, part):
        deps = bpy.context.evaluated_depsgraph_get()
        vs, ts = [], []
        for ob in bpy.context.scene.objects:
            if ob.type != "MESH" or ob.get("part", "Body") != part:
                continue
            ev = ob.evaluated_get(deps)
            me = ev.to_mesh()
            me.calc_loop_triangles()
            n = len(vs)
            vs.extend(ob.matrix_world @ v.co for v in me.vertices)
            ts.extend(tuple(n + i for i in t.vertices) for t in me.loop_triangles)
            ev.to_mesh_clear()
        self.ok = bool(ts)
        if not self.ok:
            return
        self.tree = BVHTree.FromPolygons(vs, ts)
        self.lo = Vector([min(v[i] for v in vs) for i in range(3)])
        self.hi = Vector([max(v[i] for v in vs) for i in range(3)])
        self.size = self.hi - self.lo

    def top(self, x, y):
        hit = self.tree.ray_cast(Vector((x, y, self.hi.z + 1)), Vector((0, 0, -1)))
        return (hit[0].z, hit[1]) if hit[0] is not None else (None, None)

    def side(self, s, y, z):
        """The outermost x at this place on the side s (-1 or 1)."""
        hit = self.tree.ray_cast(Vector((s * (abs(self.hi.x) + abs(self.lo.x) + 1), y, z)), Vector((-s, 0, 0)))
        return (hit[0].x, hit[1]) if hit[0] is not None else (None, None)

    def front(self, x, z, d=1):
        """The outermost y, seen from the front (d = 1) or from behind (d = -1)."""
        hit = self.tree.ray_cast(Vector((x, d * (abs(self.hi.y) + abs(self.lo.y) + 1), z)), Vector((0, -d, 0)))
        return (hit[0].y, hit[1]) if hit[0] is not None else (None, None)

    def at(self, fx, fy):
        """A place given as fractions -1..1 of the half size."""
        c = (self.lo + self.hi) / 2
        return c.x + fx * self.size.x / 2, c.y + fy * self.size.y / 2


def dress(P, info, key, footprint):
    if P.faction not in STYLES:
        return
    bpy.context.view_layer.update()
    body = Surface("Body")
    if not body.ok:
        return
    turret = Surface("Turret")
    fn = STYLES[P.faction]
    r = random.Random(key + P.faction)
    if key == "tunnel":
        return
    if footprint:
        fn[3](P, info, key, body, r, footprint)
    elif key.startswith("inf_"):
        fn[0](P, info, key, body, r)
    elif key in AIR:
        fn[2](P, info, key, body, r)
    elif key == "harvester":
        harvester(P, info, body, Surface("Extra"), r)
    else:
        fn[1](P, info, key, body, turret if turret.ok else None, r)
        if key.startswith("hero_"):
            HEROES[P.faction](P, info, body, turret)


def rag(P, info, x, y, z, h, part="Body", w=0.09, tall=0.07, r=0.006, pole=None):
    """A pole with a piece of cloth in the team colour."""
    cyl(r, h, (x, y, z + h / 2), pole or P.leather, seg=6, part=part, bevel=0, name="rag_pole")
    cloth = info.animate(WAVE, 16, (x, y, z), parent=part, phase=(x * 3.1) % 1)
    box((0.004, w, tall), (x, y - w / 2 - r, z + h - tall / 2 - 0.005), P.team, part=cloth, bevel=0, name="rag")


# ============================================================================================ Free Militia

def _scrap(P):
    return [mat("rust", (0.50, 0.27, 0.15), 0.8), mat("paint_blue", (0.26, 0.38, 0.45), 0.7), mat("paint_cream", (0.72, 0.66, 0.50), 0.7), P.hull_lt, P.metal,
            mat("rust_dk", (0.36, 0.21, 0.14), 0.85)]


def _canvas():
    return mat("canvas", (0.48, 0.42, 0.28), 0.95)


def harvester(P, info, body, bed, r):
    """The bed of a harvester tips and has to stay open, so only its outer sides and the cab are decorated."""
    x0, y0 = 0.0, 0.34                                       # on the roof of the cab
    roof, _n = body.top(x0, y0)
    side = bed.hi.x
    yc, zc = bed.at(0, 0)[1] - 0.05, bed.lo.z + 0.1
    if P.faction == "fm":
        fm_patches(P, bed, r, 4, 0.2, 0.45, 0.12, 0.18, part="Extra")
        fm_patches(P, body, r, 3, 0.45, 0.6, 0.07, 0.11)
        rag(P, info, 0.2, 0.3, roof - 0.01, 0.24)
        cyl(0.02, 0.5, (side + 0.02, yc, zc - 0.05), P.leather, axis="Y", seg=8, part="Extra", name="log")
    elif P.faction == "mc":
        for s in (-1, 1):
            for k in range(3):
                y = yc - 0.2 + 0.2 * k
                box((0.012, 0.17, 0.12), (s * (side + 0.02), y, zc + 0.02), _mirror() if k % 2 else P.hull_lt, part="Extra", bevel=0.004, rot=(0, s * -16, 0), name="mirror_panel")
                box((0.014, 0.17, 0.012), (s * (side + 0.036), y, zc - 0.038), _crystal(True), part="Extra", bevel=0, name="panel_edge")
        cluster(0.1, y0, roof, 0.13, 0.024)
    else:
        for s in (-1, 1):
            box((0.012, 0.6, 0.018), (s * (side + 0.004), yc, zc + 0.05), _gold(), part="Extra", bevel=0.002, name="gold_trim")
            for k in range(3):
                y = yc - 0.2 + 0.2 * k
                cyl(0.034, 0.016, (s * (side + 0.008), y, zc), _gold(), axis="X", seg=10, part="Extra", bevel=0.004, name="shield")
                sphere(0.012, (s * (side + 0.018), y, zc), P.dark, seg=8, rings=6, part="Extra", name="boss")
            horn(s * 0.27, 0.4, 0.34, s, 0.17)
        banner(P, info, 0.18, 0.27, roof - 0.02, 0.36, 0.1, 0.17)


def fm_patches(P, body, r, n, z0, z1, a, b, thick=0.012, part="Body"):
    colours = _scrap(P)
    for s in (-1, 1):
        for k in range(n):
            fy = -0.8 + 1.6 * (k + 0.5 + r.uniform(-0.25, 0.25)) / n
            _, y = body.at(0, fy)
            z = body.lo.z + body.size.z * r.uniform(z0, z1)
            x, nrm = body.side(s, y, z)
            if x is None or abs(nrm.x) < 0.75 or abs(x) < body.size.x * 0.25:
                continue
            w, h = r.uniform(a, b), r.uniform(a, b) * 0.62
            c = colours[r.randrange(len(colours))]
            tilt = r.uniform(-7, 7)
            box((thick, w, h), (x + s * thick * 0.35, y, z), c, part=part, bevel=0.003, rot=(tilt, 0, 0), name="scrap")
            for dy in (-1, 1):
                for dz in (-1, 1):
                    box((thick * 1.5, 0.01, 0.01), (x + s * thick * 0.4, y + dy * w * 0.4, z + dz * h * 0.36), P.metal_dk, part=part, bevel=0, name="bolt")


def fm_deck(P, s, r, n, a, b, part="Body"):
    """Scrap plates on the upper side."""
    colours = _scrap(P)
    for _ in range(n):
        x, y = s.at(r.uniform(-0.75, 0.75), r.uniform(-0.8, 0.8))
        z, nrm = s.top(x, y)
        if z is None or z < s.lo.z + s.size.z * 0.45 or nrm.z < 0.55:
            continue
        w, l = r.uniform(a, b), r.uniform(a, b)
        box((w, l, 0.012), (x, y, z + 0.002), colours[r.randrange(len(colours))], part=part, bevel=0.003,
            rot=(math.degrees(math.atan2(-nrm.y, nrm.z)), math.degrees(math.atan2(nrm.x, nrm.z)), r.uniform(-9, 9)), name="scrap")


def fm_bundle(P, body, r, fx, fy, w):
    x, y = body.at(fx, fy)
    z, n = body.top(x, y)
    if z is None or n.z < 0.8:
        return
    cyl(0.032, w, (x, y, z + 0.03), _canvas(), axis="X", seg=9, name="tarp_roll")
    for s in (-1, 1):
        cyl(0.034, 0.012, (x + s * w * 0.3, y, z + 0.03), P.leather, axis="X", seg=9, bevel=0, name="strap")


def fm_infantry(P, info, key, body, r):
    straw = mat("straw", (0.72, 0.58, 0.32), 0.95)
    z, _ = body.top(0, 0.0)
    if key in ("inf_rifle", "inf_at", "inf_engineer", "inf_medic", "inf_sniper"):
        cyl(0.078, 0.012, (0, 0.0, z - 0.022), straw, seg=14, bevel=0, name="brim")
        cyl(0.045, 0.04, (0, 0.0, z + 0.0), straw, seg=12, r2=0.022, bevel=0.002, name="hat")
    else:
        box((0.075, 0.08, 0.02), (0, 0, z - 0.012), P.team, bevel=0.006, name="headband")
    # poncho and scarf
    zc = z - 0.11
    cyl(0.088, 0.075, (0, 0, zc - 0.02), _canvas(), seg=10, r2=0.045, bevel=0.002, name="poncho")
    tail = info.animate(WAVE, 14, (0.02, -0.05, zc), phase=0.2)
    box((0.035, 0.09, 0.006), (0.02, -0.085, zc + 0.005), P.team, part=tail, bevel=0, rot=(20, 0, 0), name="scarf")


def fm_vehicle(P, info, key, body, turret, r):
    n = max(3, int(body.size.y / 0.28))
    fm_patches(P, body, r, n, 0.42, 0.75, 0.12, 0.19)
    fm_deck(P, body, r, 7, 0.1, 0.18)
    if turret:
        fm_patches(P, turret, r, 2, 0.25, 0.6, 0.08, 0.13, 0.01, "Turret")
        fm_deck(P, turret, r, 3, 0.07, 0.12, "Turret")
    fm_bundle(P, body, r, 0, -0.86, body.size.x * 0.55)
    # a log and a jerry can
    _, y = body.at(0, 0)
    x, _n = body.side(1, y, body.lo.z + body.size.z * 0.62)
    if x is not None:
        cyl(0.02, body.size.y * 0.5, (x + 0.02, y, body.lo.z + body.size.z * 0.62), P.leather, axis="Y", seg=8, name="log")
    x, _n = body.side(-1, y - 0.1, body.lo.z + body.size.z * 0.6)
    if x is not None:
        box((0.035, 0.07, 0.09), (x - 0.015, y - 0.1, body.lo.z + body.size.z * 0.6), mat("jerry", (0.62, 0.17, 0.10), 0.6), bevel=0.008, name="jerrycan")
    s, part = (turret, "Turret") if turret else (body, "Body")
    x, y = s.at(-0.5, -0.55)
    z, _n = s.top(x, y)
    if z is not None:
        rag(P, info, x, y, z - 0.01, 0.26, part)


def fm_ship(P, info, key, body, turret, r):
    fm_patches(P, body, r, 6, 0.3, 0.45, 0.12, 0.2)
    if key != "sub":
        for s in (-1, 1):
            for fy in (-0.55, -0.2, 0.15, 0.45):
                _, y = body.at(0, fy)
                z = max(0.05, body.lo.z + body.size.z * 0.2)
                x, _n = body.side(s, y, z)
                if x is not None:
                    cyl(0.045, 0.03, (x + s * 0.012, y, z), P.rubber, axis="X", seg=12, name="fender_tyre")
        fm_bundle(P, body, r, 0, -0.75, body.size.x * 0.45)
    x, y = body.at(0, -0.88)
    z, _n = body.top(x, y)
    if z is not None:
        rag(P, info, x, y, z - 0.01, 0.4, w=0.14, tall=0.1)


def fm_air(P, info, key, body, r):
    colours = _scrap(P)
    for k in range(9):
        x, y = body.at(r.uniform(-0.75, 0.75), r.uniform(-0.7, 0.6))
        z, n = body.top(x, y)
        if z is None or n.z < 0.93:
            continue
        box((r.uniform(0.07, 0.13), r.uniform(0.07, 0.13), 0.008), (x, y, z + 0.001), colours[r.randrange(len(colours))], bevel=0.002, rot=(0, 0, r.uniform(-12, 12)), name="scrap")
    # painted shark teeth would be lost at this size: a team ribbon at the tail reads better
    x, y = body.at(0, -0.8)
    z, _n = body.top(x, y)
    if z is not None:
        t = info.animate(WAVE, 12, (x, y, z), phase=0.4)
        box((0.004, 0.2, 0.035), (x, y - 0.1, z + 0.01), P.team, part=t, bevel=0, name="ribbon")


def fm_building(P, info, key, body, r, fp):
    W, H = fp
    if key in SMALL:
        fm_patches(P, body, r, 2, 0.3, 0.6, 0.12, 0.2)
    else:
        fm_patches(P, body, r, 2 * H, 0.12, 0.55, 0.18, 0.32, 0.016)
        for k in range(2 * W):
            x, _ = body.at(-0.75 + 1.5 * (k + r.random()) / (2 * W), 0)
            z = 0.1 + body.size.z * r.uniform(0.1, 0.4)
            y, n = body.front(x, z, -1)
            if y is not None and abs(n.y) > 0.8 and (key != "Refinery" or y > -0.6):
                colours = _scrap(P)
                box((r.uniform(0.16, 0.28), 0.016, r.uniform(0.1, 0.18)), (x, y - 0.005, z), colours[r.randrange(len(colours))], bevel=0.003, rot=(0, r.uniform(-6, 6), 0), name="scrap")
        # a canvas on poles over the back corner
        cx, cy, a = W * 0.5 - 0.27, H * 0.5 - 0.27, 0.44
        for dx in (-1, 1):
            for dy in (-1, 1):
                h = 0.5 if dy < 0 else 0.62
                cyl(0.012, h, (cx + dx * a / 2, cy + dy * a / 2, h / 2), P.leather, seg=6, bevel=0, name="tent_pole")
        box((a + 0.06, a + 0.09, 0.012), (cx, cy, 0.565), _canvas(), bevel=0.003, rot=(math.degrees(math.atan2(0.12, a)), 0, 0), name="awning")
        box((0.10, a + 0.095, 0.014), (cx - 0.08, cy, 0.566), P.team, bevel=0.002, rot=(math.degrees(math.atan2(0.12, a)), 0, 0), name="awning_stripe")
        for k in range(3):
            box((0.12, 0.12, 0.1), (cx - 0.1 + 0.1 * k, cy + 0.02 * k, 0.12 + (0.08 if k == 1 else 0)), P.leather, bevel=0.006, rot=(0, 0, 14 * k), name="crate")
    # sandbags along the front corners
    sand = mat("sand", (0.62, 0.54, 0.36), 0.95)
    for s in (-1, 1) if key != "Refinery" else ():            # harvesters drive there
        for row in range(2 if key in SMALL else 3):
            for k in range(3 - (row % 2)):
                box((0.11, 0.065, 0.045), (s * (W * 0.5 - 0.09 - 0.115 * k - 0.055 * (row % 2)), -H * 0.5 + 0.06, 0.03 + row * 0.042), sand, bevel=0.014, seg=1, name="sandbag")
    rag(P, info, -W * 0.5 + 0.07, H * 0.5 - 0.09 if key not in SMALL else 0.36, 0.02, 0.7 if key in SMALL else 1.05, w=0.2, tall=0.14, r=0.012)


# ============================================================================================ Mirror Corps

def _crystal(light=False):
    return mat("crystal_lt" if light else "crystal", (0.62, 1.0, 0.96) if light else (0.16, 0.80, 0.80), 0.15, 0.1, emit=1.6 if light else 1.0)


def _mirror():
    return mat("mirror", (0.86, 0.93, 0.95), 0.1, 0.9)


def crystal(x, y, z, h, r, tilt=(0, 0), part="Body", light=False):
    """A six-sided shard standing on (x, y, z)."""
    rot = (math.radians(tilt[0]), math.radians(tilt[1]), 0)
    up = Vector((math.sin(rot[1]), -math.sin(rot[0]), math.cos(rot[0]) * math.cos(rot[1])))
    a = cyl(r, h * 0.7, Vector((x, y, z)) + up * h * 0.35, _crystal(light), part=part, seg=6, r2=r * 0.86, bevel=0, name="crystal")
    b = cyl(r * 0.86, h * 0.3, Vector((x, y, z)) + up * h * 0.85, _crystal(light), part=part, seg=6, r2=0.002, bevel=0, name="crystal_tip")
    for o in (a, b):
        o.rotation_euler = rot
        for p in o.data.polygons:
            p.use_smooth = False


def cluster(x, y, z, h, r, part="Body"):
    crystal(x, y, z - h * 0.05, h, r, part=part, light=True)
    for k, (dx, dy) in enumerate(((1, 0.3), (-0.8, 0.7), (-0.2, -1))):
        crystal(x + dx * r * 1.3, y + dy * r * 1.3, z - h * 0.05, h * (0.62 - 0.08 * k), r * 0.75, (-dy * 24, dx * 24), part)


def mc_infantry(P, info, key, body, r):
    z, _ = body.top(0, 0.0)
    y, _n = body.front(0, z - 0.035)
    if y is not None:
        box((0.07, 0.02, 0.022), (0, y - 0.003, z - 0.035), _crystal(True), bevel=0.004, name="visor")
    back, _n = body.front(0, z - 0.12, -1)
    back = back if back is not None else -0.05
    for k, s in enumerate((-1, 0, 1)):
        crystal(s * 0.036, back - 0.005, z - 0.13, 0.10 if s else 0.135, 0.013, (18, s * 20), light=s == 0)


def mc_strips(P, body, z, y0, y1, n=6, h=0.012):
    for s in (-1, 1):
        for k in range(n):
            _, y = body.at(0, y0 + (y1 - y0) * (k + 0.5) / n)
            x, nrm = body.side(s, y, z)
            if x is None or abs(nrm.x) < 0.6 or abs(x) < body.size.x * 0.25:
                continue
            box((0.008, body.size.y * (y1 - y0) / 2 / n * 0.96, h), (x + s * 0.002, y, z), _crystal(True), bevel=0, name="strip")


def mc_vehicle(P, info, key, body, turret, r):
    # tilted mirror panels hang along the sides
    n = max(3, int(body.size.y / 0.26))
    zc = body.lo.z + body.size.z * 0.6
    for s in (-1, 1):
        for k in range(n):
            _, y = body.at(0, -0.72 + 1.44 * (k + 0.5) / n)
            x, _n = body.side(s, y, zc)
            if x is None or abs(x) < body.size.x * 0.3:
                continue
            box((0.012, body.size.y * 0.72 / n * 0.86, 0.13), (x + s * 0.018, y, zc), _mirror() if k % 2 else P.hull_lt, bevel=0.004, rot=(0, s * -16, 0), name="mirror_panel")
            box((0.014, body.size.y * 0.72 / n * 0.86, 0.012), (x + s * 0.036, y, zc - 0.062), _crystal(True), bevel=0, name="panel_edge")
    s, part = (turret, "Turret") if turret else (body, "Body")
    x, y = s.at(0, -0.62)
    z, _n = s.top(x, y)
    if z is not None:
        cluster(x, y, z, 0.17, 0.028, part)
    x, y = body.at(0, -0.9)
    z, _n = body.top(x, y)
    if z is not None:
        for sx in (-1, 1):
            crystal(x + sx * body.size.x * 0.28, y + 0.03, z - 0.01, 0.12, 0.022, (22, sx * 14))


def mc_ship(P, info, key, body, turret, r):
    mc_strips(P, body, max(0.06, body.lo.z + body.size.z * 0.22), -0.7, 0.55, 8, 0.016)
    for fy in (-0.8, -0.62):
        x, y = body.at(0, fy)
        z, _n = body.top(x, y)
        if z is not None:
            cluster(x, y, z, 0.2, 0.032)


def mc_air(P, info, key, body, r):
    glow = _crystal(True)
    for s in (-1, 1):
        for k in range(7):
            x, y = body.at(s * (0.18 + 0.72 * k / 6), 0)
            # follow the leading edge of the wing
            hits = [body.at(0, f)[1] for f in [0.95 - 0.05 * i for i in range(38)] if body.top(x, body.at(0, f)[1])[0] is not None]
            if not hits:
                continue
            z, n = body.top(x, hits[0] - 0.03)
            if z is not None and n.z > 0.5:
                box((body.size.x * 0.058, 0.02, 0.008), (x, hits[0] - 0.03, z + 0.002), glow, bevel=0, name="wing_light")
    x, y = body.at(0, -0.45)
    z, _n = body.top(x, y)
    if z is not None:
        crystal(x, y, z - 0.015, 0.13, 0.024, (38, 0), light=True)


def mc_building(P, info, key, body, r, fp):
    W, H = fp
    if key in SMALL:
        for sx, sy in ((-1, 1), (1, 1)):
            crystal(sx * 0.4, sy * 0.4, 0.02, 0.36, 0.045, (sy * -8, sx * 8))
    else:
        for sx, sy, h in ((-1, 1, 0.95), (1, 1, 0.75), (1, -1, 0.42), (-1, -1, 0.42)):
            if key == "Refinery" and sy < 0:                 # harvesters drive there
                continue
            x, y = sx * (W * 0.5 - 0.13), sy * (H * 0.5 - 0.13)
            cyl(0.1, 0.09, (x, y, 0.1), P.dark, seg=6, bevel=0.01, name="crystal_base")
            crystal(x, y, 0.1, h, 0.06 if h > 0.5 else 0.045, light=False)
            crystal(x - sx * 0.07, y, 0.1, h * 0.5, 0.034, (0, -sx * 16), light=True)
        # a double-ended shard that turns in its socket on the roof
        x, y = 0.0, 0.0
        z, _n = body.top(x, y)
        if key not in ("Hangar", "AdvancedHangar", "RepairDepot", "Superweapon") and z is not None and z < 2.4:
            spin = info.animate(SPIN, 40, (x, y, z))
            crystal(x, y, z + 0.13, 0.26, 0.075, part=spin)
            c = cyl(0.012, 0.12, (x, y, z + 0.07), _crystal(), part=spin, seg=6, r2=0.075, bevel=0, name="crystal_foot")
            for p in c.data.polygons:
                p.use_smooth = False
            cyl(0.09, 0.03, (x, y, z + 0.01), P.dark, seg=12, bevel=0.005, name="projector")
    for s in (-1, 1):
        box((W * 0.94, 0.02, 0.02), (0, s * (H * 0.485), 0.085), _crystal(True), bevel=0, name="edge_light")
        box((0.02, H * 0.94, 0.02), (s * (W * 0.485), 0, 0.085), _crystal(True), bevel=0, name="edge_light")
    # mirror panels on the walls
    if key not in SMALL:
        for s in (-1, 1):
            for k in range(3 * H):
                _, y = body.at(0, -0.8 + 1.6 * (k + 0.5) / (3 * H))
                z = 0.12 + body.size.z * 0.22
                x, n = body.side(s, y, z)
                if x is not None and abs(n.x) > 0.8 and abs(x) > W * 0.2:
                    box((0.014, 0.17, 0.3 * min(1, body.size.z)), (x + s * 0.012, y, z), _mirror(), bevel=0.004, rot=(0, s * -7, 0), name="mirror_panel")


# ============================================================================================ Warlords

def _gold():
    return mat("gold", (0.86, 0.64, 0.20), 0.3, 0.9)


def _bone():
    return mat("bone", (0.86, 0.80, 0.66), 0.7)


def horn(x, y, z, s, size, part="Body", forward=0.35):
    """A curved horn that starts to the side s and ends pointing up."""
    pts = [Vector((0, 0, 0)), Vector((0.42 * s, 0.1 * forward, 0.08)), Vector((0.66 * s, 0.35 * forward, 0.36)), Vector((0.64 * s, 0.8 * forward, 0.72)), Vector((0.5 * s, 1.1 * forward, 0.98))]
    rs = (0.15, 0.13, 0.1, 0.065, 0.02)
    o = Vector((x, y, z))
    for a, b, r0, r1 in zip(pts, pts[1:], rs, rs[1:]):
        d = (b - a) * size
        ob = cyl(r0 * size, d.length * 1.06, (0, 0, 0), _bone(), part=part, seg=8, r2=r1 * size, bevel=0, name="horn")
        ob.rotation_mode = "XYZ"
        ob.rotation_euler = d.to_track_quat("Z", "Y").to_euler()
        ob.location = o + a * size + d / 2
    cyl(0.17 * size, 0.09 * size, o + Vector((0.03 * s * size, 0, 0)), _gold(), part=part, axis="X", seg=10, bevel=0.002, name="horn_ring")


def banner(P, info, x, y, z, h, w, tall, part="Body", r=0.008):
    """A tall war banner: crossbar, hanging cloth in the team colour, gold tip."""
    cyl(r, h, (x, y, z + h / 2), P.dark, seg=6, part=part, bevel=0, name="banner_pole")
    cyl(r * 0.9, w * 1.15, (x, y, z + h - 0.02), _gold(), axis="X", seg=6, part=part, bevel=0, name="crossbar")
    cyl(r * 2.2, r * 6, (x, y, z + h + r * 3), _gold(), seg=6, r2=0.001, part=part, bevel=0, name="spear_tip")
    cloth = info.animate(ROCK, 7, (x, y, z + h - 0.02), parent=part, phase=(x * 2.3 + y) % 1)
    box((w, 0.005, tall), (x, y - r - 0.004, z + h - 0.025 - tall / 2), P.team, part=cloth, bevel=0, name="banner")
    box((w * 0.34, 0.007, w * 0.34), (x, y - r - 0.004, z + h - 0.025 - tall * 0.45), _gold(), part=cloth, bevel=0, rot=(0, 45, 0), name="emblem")
    for s in (-1, 1):
        box((w * 0.36, 0.005, w * 0.36), (x + s * w * 0.25, y - r - 0.004, z + h - 0.025 - tall), P.team, part=cloth, bevel=0, rot=(0, 45, 0), name="tail")


def wl_infantry(P, info, key, body, r):
    z, _ = body.top(0, 0.0)
    for s in (-1, 1):
        horn(s * 0.03, 0.0, z - 0.025, s, 0.075)
    cyl(0.046, 0.012, (0, 0.0, z - 0.03), _gold(), seg=12, bevel=0, name="circlet")
    zs = z - 0.085
    back, _n = body.front(0, zs - 0.03, -1)
    back = back if back is not None else -0.05
    cape = info.animate(ROCK, 9, (0, back, zs), phase=0.1)
    box((0.13, 0.01, 0.17), (0, back - 0.022, zs - 0.085), P.team, part=cape, bevel=0.002, rot=(-10, 0, 0), name="cape")
    box((0.135, 0.02, 0.02), (0, back - 0.004, zs), _gold(), bevel=0.004, name="cape_clasp")
    if key in ("inf_heavy", "inf_elite", "inf_specialist"):
        banner(P, info, 0.0, back - 0.02, zs - 0.03, 0.27, 0.08, 0.12, r=0.005)


def wl_trim(P, body, z, n):
    for s in (-1, 1):
        for k in range(n):
            _, y = body.at(0, -0.7 + 1.4 * (k + 0.5) / n)
            x, nrm = body.side(s, y, z)
            if x is None or abs(nrm.x) < 0.6 or abs(x) < body.size.x * 0.25:
                continue
            box((0.012, body.size.y * 0.7 / n * 0.97, 0.018), (x + s * 0.002, y, z), _gold(), bevel=0.002, name="gold_trim")
            if k % 2 == 1:
                cyl(0.034, 0.016, (x + s * 0.004, y, z - 0.035), _gold(), axis="X", seg=10, bevel=0.004, name="shield")
                sphere(0.012, (x + s * 0.014, y, z - 0.035), P.dark, seg=8, rings=6, name="boss")


def wl_vehicle(P, info, key, body, turret, r):
    wl_trim(P, body, body.lo.z + body.size.z * 0.68, max(4, int(body.size.y / 0.2)))
    s, part = (turret, "Turret") if turret else (body, "Body")
    fy = 0.3 if turret else 0.62
    size = 0.17 + 0.05 * body.size.x
    done = False
    for f in (fy, fy - 0.25, fy - 0.5):
        _, y = s.at(0, f)
        z = s.lo.z + s.size.z * 0.55 if turret else s.lo.z + s.size.z * 0.7
        x, _n = s.side(1, y, z)
        if x is not None and x > 0.05:
            for k in (-1, 1):
                horn(k * (x - 0.015), y, z, k, size, part)
            done = True
            break
    if not done:
        y, z = body.at(0, 0.6)[1], body.hi.z * 0.6
        for k in (-1, 1):
            horn(k * 0.1, y, z, k, size)
    x, y = s.at(0, -0.72)
    z, _n = s.top(x, y)
    if z is not None:
        for k in (-1, 1):
            banner(P, info, k * s.size.x * 0.26, y, z - 0.02, 0.36, 0.1, 0.19, part)


def wl_ship(P, info, key, body, turret, r):
    wl_trim(P, body, max(0.08, body.lo.z + body.size.z * 0.26), 8)
    if key != "sub":
        _, y = body.at(0, 0.8)
        z, _n = body.top(0, y)
        if z is not None:                       # dragon head at the bow
            capsule((0, y, z - 0.03), (0, y + 0.07, z + 0.16), 0.03, P.leather, name="dragon_neck")
            capsule((0, y + 0.07, z + 0.16), (0, y + 0.18, z + 0.15), 0.032, _gold(), name="dragon_head")
            for k in (-1, 1):
                horn(k * 0.02, y + 0.07, z + 0.18, k, 0.1, forward=-0.4)
    x, y = body.at(0, -0.8)
    z, _n = body.top(x, y)
    if z is not None:
        banner(P, info, x, y, z - 0.02, 0.5, 0.17, 0.26, r=0.011)


def wl_air(P, info, key, body, r):
    x, y = body.at(0, 0.55)
    z, _n = body.top(x, y)
    if z is not None:
        for k in (-1, 1):
            horn(k * 0.035, y, z - 0.02, k, 0.15, forward=0.2)
    for s in (-1, 1):
        for k in range(6):
            x, _ = body.at(s * (0.22 + 0.7 * k / 5), 0)
            hits = [body.at(0, f)[1] for f in [0.95 - 0.05 * i for i in range(38)] if body.top(x, body.at(0, f)[1])[0] is not None]
            if not hits:
                continue
            z, n = body.top(x, hits[0] - 0.035)
            if z is not None and n.z > 0.5:
                box((body.size.x * 0.066, 0.03, 0.01), (x, hits[0] - 0.035, z + 0.001), _gold(), bevel=0, name="gold_edge")
    x, y = body.at(0, -0.8)
    z, _n = body.top(x, y)
    if z is not None:
        for k in (-1, 1):
            t = info.animate(WAVE, 12, (k * 0.03, y, z), phase=0.3 + 0.2 * k)
            box((0.004, 0.24, 0.04), (k * 0.03, y - 0.12, z - 0.005), P.team, part=t, bevel=0, name="streamer")


def wl_building(P, info, key, body, r, fp):
    W, H = fp
    fire = mat("fire", (1.0, 0.55, 0.15), 0.4, 0, emit=2.0)
    if key in SMALL:
        for k in (-1, 1):
            horn(k * 0.33, -0.36, 0.1, k, 0.2, forward=0.0)
        banner(P, info, 0.33, 0.4, 0.02, 0.62, 0.15, 0.26, r=0.01)
    else:
        for k in (-1, 1):
            x, y = k * (W * 0.5 - 0.14), -H * 0.5 + 0.12 if key != "Refinery" else -0.3
            box((0.2, 0.2, 0.12), (x, y, 0.1), P.concrete_dk, bevel=0.015, name="plinth")
            banner(P, info, x, y, 0.14, 1.15, 0.26, 0.58, r=0.017)
            # braziers next to them
            bx = k * (W * 0.5 - 0.36)
            cyl(0.02, 0.16, (bx, y, 0.15), P.dark, seg=6, name="brazier_leg")
            cyl(0.035, 0.06, (bx, y, 0.25), _gold(), seg=10, r2=0.07, bevel=0.003, name="brazier")
            f = info.animate(BOB, 0.012, (bx, y, 0.28), phase=0.3 * k)
            cyl(0.05, 0.13, (bx, y, 0.33), fire, part=f, seg=7, r2=0.004, bevel=0, name="flame")
        # great horns on the front edge of the roof
        if key not in ("Hangar", "AdvancedHangar", "RepairDepot"):
            for fy in (-0.45, -0.3, -0.1, 0.1):
                _, y = body.at(0, fy)
                z, n = body.top(0, y)
                if z is not None and z > 0.35 and n.z > 0.7:
                    for k in (-1, 1):
                        horn(k * 0.09, y, z + 0.05, k, 0.42, forward=-0.15)
                    sphere(0.1, (0, y, z + 0.06), _bone(), seg=12, rings=8, scale=(1, 1, 0.9), name="skull")
                    for k in (-1, 1):
                        sphere(0.026, (k * 0.038, y - 0.085, z + 0.075), P.dark, seg=8, rings=6, name="eye")
                    break
        for k in (-1, 1):
            box((0.05, 0.05, 0.34), (k * (W * 0.5 - 0.06), H * 0.5 - 0.06, 0.2), P.dark, bevel=0.006, name="post")
            cyl(0.045, 0.12, (k * (W * 0.5 - 0.06), H * 0.5 - 0.06, 0.43), _gold(), seg=6, r2=0.002, bevel=0, name="post_tip")
    for s in (-1, 1):
        box((W * 0.95, 0.03, 0.03), (0, s * H * 0.482, 0.085), _gold(), bevel=0.004, name="gold_edge")
        box((0.03, H * 0.95, 0.03), (s * W * 0.482, 0, 0.085), _gold(), bevel=0.004, name="gold_edge")


# ============================================================================================ heroes (on top of the vehicle dressing)

def fm_hero(P, info, body, turret):
    """The digging machine: a big drill at the front."""
    y = body.hi.y
    for k in range(5):
        r0 = 0.17 - 0.033 * k
        cyl(r0, 0.075, (0, y + 0.02 + 0.066 * k, 0.2), P.metal if k % 2 else mat("rust", (0.50, 0.27, 0.15), 0.8), axis="Y", seg=14, r2=r0 - 0.03 if k < 4 else 0.004, bevel=0.002, name="drill")
        for a in range(3):
            t = math.radians(a * 120 + k * 34)
            box((0.03, 0.05, 0.02), (math.cos(t) * r0, y + 0.02 + 0.066 * k, 0.2 + math.sin(t) * r0), P.yellow, bevel=0.003, rot=(0, -math.degrees(t), 0), name="tooth")
    cyl(0.12, 0.08, (0, y - 0.03, 0.2), P.dark, axis="Y", seg=14, name="drill_collar")


def mc_hero(P, info, body, turret):
    """Shards that circle the turret."""
    c = (turret.lo + turret.hi) / 2
    spin = info.animate(SPIN, 50, (c.x, c.y, turret.hi.z))
    for k in range(6):
        a = math.radians(60 * k)
        crystal(c.x + math.cos(a) * 0.36, c.y + math.sin(a) * 0.36, turret.hi.z - 0.02, 0.2 if k % 2 else 0.14, 0.026, part=spin, light=k % 2 == 0)


def wl_hero(P, info, body, turret):
    """A throne of banners and a crown."""
    c = (turret.lo + turret.hi) / 2
    cyl(0.11, 0.05, (c.x, c.y, turret.hi.z + 0.0), _gold(), part="Turret", seg=12, bevel=0.004, name="crown")
    for k in range(6):
        a = math.radians(60 * k)
        cyl(0.02, 0.09, (c.x + math.cos(a) * 0.095, c.y + math.sin(a) * 0.095, turret.hi.z + 0.06), _gold(), part="Turret", seg=5, r2=0.002, bevel=0, name="crown_tip")
    _, y = body.at(0, -0.9)
    z, _n = body.top(0, y)
    if z is not None:
        banner(P, info, 0, y, z - 0.03, 0.85, 0.3, 0.46, r=0.014)


SHIPS = {"patrol", "sub", "destroyer", "battleship", "cruiser", "lst", "tender"}


def _ground_or_ship(vehicle, ship):
    return lambda P, info, key, body, turret, r: (ship if key in SHIPS else vehicle)(P, info, key, body, turret, r)


STYLES = {
    "fm": (fm_infantry, _ground_or_ship(fm_vehicle, fm_ship), fm_air, fm_building),
    "mc": (mc_infantry, _ground_or_ship(mc_vehicle, mc_ship), mc_air, mc_building),
    "wl": (wl_infantry, _ground_or_ship(wl_vehicle, wl_ship), wl_air, wl_building),
}
HEROES = {"fm": fm_hero, "mc": mc_hero, "wl": wl_hero}
