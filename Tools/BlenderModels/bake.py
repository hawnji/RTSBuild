"""Bakes soft shading into vertex colours at export: ambient occlusion in corners and under overhangs, and lighter,
worn edges. Large faces are split first so the shading has vertices to live on.

Team-coloured vertices stay recognisable: the magenta marker (255, 0, 255) becomes (k, 0, k), where k is the shading.
"""
import math

from mathutils import Vector
from mathutils.bvhtree import BVHTree

GOLDEN = math.pi * (3 - math.sqrt(5))


def _hemisphere(n):
    """n cosine-weighted directions around +Z."""
    out = []
    for i in range(n):
        r = math.sqrt((i + 0.5) / n)
        a = i * GOLDEN
        out.append((r * math.cos(a), r * math.sin(a), math.sqrt(max(0.0, 1 - r * r))))
    return out


def subdivide(p, max_edge):
    """Splits edges longer than max_edge at their middle until none are left. Edges are judged by position only, so
    neighbouring faces split alike and no cracks appear."""
    v, n, c, t = p["v"], p["n"], p["c"], p["t"]
    t = [i for k in range(0, len(t), 3) if len({t[k], t[k + 1], t[k + 2]}) == 3 for i in t[k:k + 3]]   # drop slivers
    p["t"] = t
    lim = max_edge * max_edge
    for _ in range(6):
        cache, out, changed = {}, [], False

        def mid(a, b):
            k = (a, b) if a < b else (b, a)
            m = cache.get(k)
            if m is None:
                m = len(v)
                v.append(tuple((x + y) / 2 for x, y in zip(v[a], v[b])))
                nn = Vector([(x + y) / 2 for x, y in zip(n[a], n[b])])
                n.append(tuple(nn.normalized()) if nn.length > 1e-6 else n[a])
                c.append(tuple((x + y) / 2 for x, y in zip(c[a], c[b])))
                cache[k] = m
            return m

        def long(a, b):
            return sum((x - y) ** 2 for x, y in zip(v[a], v[b])) > lim

        for i in range(0, len(t), 3):
            a, b, d = t[i], t[i + 1], t[i + 2]
            s = (long(a, b), long(b, d), long(d, a))
            k = sum(s)
            if k == 0:
                out += (a, b, d)
                continue
            changed = True
            if k == 3:
                x, y, z = mid(a, b), mid(b, d), mid(d, a)
                out += (a, x, z, x, b, y, z, y, d, x, y, z)
                continue
            while not s[0] or (k == 2 and s[2]):      # rotate so the split edges come first
                a, b, d = b, d, a
                s = (s[1], s[2], s[0])
            x = mid(a, b)
            if k == 1:
                out += (a, x, d, x, b, d)
            else:
                y = mid(b, d)
                out += (x, b, y, a, x, y, a, y, d)
        p["t"] = t = out
        if not changed:
            break


def bake(info, parts, to_unity, max_edge=0.2, rays=40, ao_dist=0.7, strength=0.62, wear=0.16, ground=True):
    pivots = {k: Vector(to_unity(info.pivots.get(k, (0, 0, 0)))) for k in parts}
    for p in parts.values():
        subdivide(p, max_edge)
    # occluders: the whole model at rest, plus the ground
    vs, ts = [], []
    for k, p in parts.items():
        off = len(vs)
        vs += [Vector(x) + pivots[k] for x in p["v"]]
        ts += [(p["t"][i] + off, p["t"][i + 1] + off, p["t"][i + 2] + off) for i in range(0, len(p["t"]), 3)]
    if ground and not info.floating:
        o = len(vs)
        vs += [Vector((-9, -0.002, -9)), Vector((9, -0.002, -9)), Vector((9, -0.002, 9)), Vector((-9, -0.002, 9))]
        ts += [(o, o + 1, o + 2), (o, o + 2, o + 3)]
    tree = BVHTree.FromPolygons(vs, ts, epsilon=0.0)
    cast = tree.ray_cast
    outer, inner = _hemisphere(rays), _hemisphere(14)
    done = {}
    for k, p in parts.items():
        piv = pivots[k]
        cols = p["c"]
        for i, q in enumerate(p["v"]):
            r, g, b, a = cols[i]
            if a < 0.999:
                continue                                    # lights keep their colour
            n = Vector(p["n"][i])
            pos = Vector(q) + piv
            key = (round(pos.x, 4), round(pos.y, 4), round(pos.z, 4), round(n.x, 2), round(n.y, 2), round(n.z, 2))
            sh = done.get(key)
            if sh is None:
                t1 = n.orthogonal().normalized()
                t2 = n.cross(t1)
                org = pos + n * 0.004
                occ = 0.0
                for x, y, z in outer:
                    hit = cast(org, t1 * x + t2 * y + n * z, ao_dist)
                    if hit[0] is not None:
                        occ += 1 - (hit[3] / ao_dist) ** 0.7
                occ /= len(outer)
                # a point just under the surface sees out again on convex edges, but not in the middle of a face
                org = pos - n * 0.012
                free = 0
                for x, y, z in inner:
                    if cast(org, -(t1 * x + t2 * y + n * z), 0.045)[0] is not None:
                        free += 1
                edge = max(0.0, free / len(inner) - 0.35) / 0.65
                sh = (1 - strength * min(1.0, occ * 1.35), edge * (1 - occ))
                done[key] = sh
            k_ao, edge = sh
            if r > 0.99 and g < 0.01 and b > 0.99:
                m = max(0.3, min(1.0, k_ao))
                cols[i] = (m, 0.0, m, a)
                continue
            lift = wear * edge
            cols[i] = tuple(min(1.0, x * k_ao * (1 + lift) + lift * 0.35 * k_ao) for x in (r, g, b)) + (a,)
