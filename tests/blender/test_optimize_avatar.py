"""Tests for the Blender step, on a made-up avatar (no Booth files needed).

    pip install bpy numpy          # Blender as a Python module (5.2 LTS needs Python 3.13)
    python tests/blender/test_optimize_avatar.py
or  blender --background --factory-startup --python-exit-code 1 --python tests/blender/test_optimize_avatar.py
"""
import importlib.util
import json
import os
import sys
import tempfile

import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
SCRIPT = os.path.join(HERE, "..", "..", "Packages", "com.miffin.avatar-assembler", "Blender~", "optimize_avatar.py")
spec = importlib.util.spec_from_file_location("optimize_avatar", SCRIPT)
oa = importlib.util.module_from_spec(spec)
spec.loader.exec_module(oa)


def grid(f, nu, nv, wrap):
    """A (u,v) sheet the way Unity stores it: the wrap column is there twice, with different UVs."""
    u, v = np.meshgrid(np.linspace(0, 1, nu + 1), np.linspace(0, 1, nv + 1), indexing="ij")
    uv = np.c_[u.ravel(), v.ravel()]
    pos = f(uv[:, 0] % 1.0 if wrap else uv[:, 0], uv[:, 1])
    a = (np.arange(nu)[:, None] * (nv + 1) + np.arange(nv)).ravel()
    tris = np.r_[np.c_[a, a + nv + 1, a + 1], np.c_[a + 1, a + nv + 1, a + nv + 2]]
    n = np.zeros_like(pos)
    fn = np.cross(pos[tris[:, 1]] - pos[tris[:, 0]], pos[tris[:, 2]] - pos[tris[:, 0]])
    for k in range(3):
        np.add.at(n, tris[:, k], fn)
    if wrap:
        n[:nv + 1] += n[-nv - 1:]
        n[-nv - 1:] = n[:nv + 1]
    n /= np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-12)
    return pos.astype("f4"), n.astype("f4"), uv.astype("f4"), tris.astype("i4")


def around(radius, z):
    return lambda u, v: np.c_[radius(u, v) * np.cos(2 * np.pi * u), radius(u, v) * np.sin(2 * np.pi * u), z(v)]


def surface(parts, bones, shapes=()):
    s = oa.Surface()
    s.pos, s.normal, uv, _ = (np.concatenate([p[k] for p in parts]) for k in range(4))
    start = np.cumsum([0] + [len(p[0]) for p in parts])
    s.tris = np.concatenate([p[3] + o for p, o in zip(parts, start)])
    s.material = np.zeros(len(s.tris), "i8")
    s.world = s.pos.copy()
    s.uvs = [np.c_[uv, np.zeros_like(uv)]]
    s.color = np.c_[uv, uv].astype("f4")
    s.bone_index, s.bone_weight = bones(s.pos)
    s.shapes = [(i.astype("i4"), d.astype("f4"), n.astype("f4")) for i, d, n in (f(s.pos) for f in shapes)]
    return s


def two_bones(first, second, middle, soft=0.1):
    def f(pos):
        t = np.clip((pos[:, 2] - middle) / soft + 0.5, 0, 1)
        i = np.tile(np.array([first, second, 0, 0], "i4"), (len(pos), 1))
        return i, np.c_[1 - t, t, 0 * t, 0 * t].astype("f4")
    return f


def mouth_shape(k):
    def f(pos):
        near = np.linalg.norm(pos - np.array([0, -0.1, 1.42]), axis=1)
        i = np.where(near < 0.045)[0]
        d = np.zeros((len(i), 3))
        d[:, 2] = -0.01 * (1 - near[i] / 0.045) * (1 + k * 0.1)
        return i, d, d * 5
    return f


def avatar():
    neck = 0.05
    head = grid(around(lambda u, v: np.sqrt(np.maximum(0, 1 - (v * 1.9 - 0.9) ** 2)) * 0.115 * (1 + 0.04 * np.sin(6 * np.pi * u) * v * (1 - v) * 4),
                       lambda v: 1.35 + v * 0.22), 120, 100, True)
    # Bend the head's lower rim onto the neck ring, exactly where the body ends.
    rim = np.isclose(head[2][:, 1], 0)
    a = 2 * np.pi * (head[2][rim, 0] % 1.0)
    ring = np.c_[neck * np.cos(a), neck * np.sin(a), np.full(len(a), 1.35)].astype("f4")
    head[0][rim] = ring
    body = grid(around(lambda u, v: np.where(v > 0.98, neck, 0.05 + 0.1 * np.sin(np.pi * np.minimum(v, .98)) + 0.008 * np.sin(10 * np.pi * u) * np.sin(np.pi * v)),
                       lambda v: v * 1.35), 120, 160, True)
    top = np.isclose(body[2][:, 1], 1)
    a = 2 * np.pi * (body[2][top, 0] % 1.0)
    body[0][top] = np.c_[neck * np.cos(a), neck * np.sin(a), np.full(len(a), 1.35)]
    skirt = grid(around(lambda u, v: 0.16 + 0.16 * (1 - v) + 0.02 * np.sin(16 * np.pi * u) * (1 - v), lambda v: 0.55 + 0.35 * v), 160, 60, True)
    lining = (skirt[0], -skirt[1], skirt[2], skirt[3][:, ::-1])          # the same sheet facing inward
    strands = []
    for k in range(40):
        t = 2 * np.pi * k / 40
        strands.append(grid(lambda u, v, t=t: np.c_[(0.12 + 0.03 * v) * np.cos(t + 0.12 * (u - .5) * (1 - v * 0.4)), (0.12 + 0.03 * v) * np.sin(t + 0.12 * (u - .5) * (1 - v * 0.4)), 1.55 - 0.5 * v], 4, 30, False))
    ball = grid(around(lambda u, v: 0.08 * np.sin(np.pi * np.clip(v, 1e-9, 1)), lambda v: 0.6 - 0.08 * np.cos(np.pi * v)), 120, 90, True)
    ball[0][:, 0] += 0.45
    return [
        ("Head", surface([head], two_bones(1, 2, 1.4), [mouth_shape(k) for k in range(12)]), False),
        ("Body", surface([body], two_bones(0, 1, 0.9)), False),
        ("Skirt", surface([skirt, lining], two_bones(3, 0, 0.7, 0.3)), False),
        ("Hair", surface(strands, two_bones(4, 2, 1.3)), False),
        ("Bag", surface([ball], two_bones(5, 5, 0)), True),
    ]


def run(meshes, target, foot=()):
    folder = tempfile.mkdtemp()
    job = {"height": 1.6, "targetTriangles": target, "meshes": []}
    for i, (name, s, prop) in enumerate(meshes):
        path = os.path.join(folder, f"in_{i}.bin")
        counts = [int((s.material == m).sum() * 3) for m in range(s.material.max() + 1)]
        with open(path, "wb") as f:
            for a in [s.pos, s.world, s.normal, *s.uvs, s.color]:
                f.write(np.asarray(a, "<f4").tobytes())
            f.write(s.bone_index.astype("<i4").tobytes() + s.bone_weight.astype("<f4").tobytes())
            for m in range(len(counts)):
                f.write(s.tris[s.material == m].astype("<i4").tobytes())
            for index, d, n in s.shapes:
                f.write(np.array([len(index)], "<i4").tobytes() + index.tobytes() + d.tobytes() + n.tobytes())
            if hasattr(s, "paint"):
                f.write((s.paint * 255).astype("u1").tobytes())
        job["meshes"].append({"id": i, "name": name, "prop": prop, "input": f"in_{i}.bin", "vertexCount": len(s.pos),
                              "hasNormals": True, "hasColors": True, "hasWeights": True, "uvChannels": [{"size": 2}],
                              "subMeshIndexCounts": counts, "detailBones": [], "hasPaint": hasattr(s, "paint"), "leftFoot": list(foot), "shapeFrames": [{"shape": n} for n in getattr(s, "names", [""] * len(s.shapes))]})
    with open(os.path.join(folder, "job.json"), "w") as f:
        json.dump(job, f)
    oa.main(os.path.join(folder, "job.json"))
    with open(os.path.join(folder, "result.json")) as f:
        result = json.load(f)
    out = []
    for i, (entry, (name, s, _)) in enumerate(zip(result["meshes"], meshes)):
        if not entry["changed"]:
            out.append(s)
            continue
        r = oa.Reader(os.path.join(folder, entry["output"]))
        n = entry["vertexCount"]
        o = oa.Surface()
        o.pos, o.normal = r.take("<f4", n, 3), r.take("<f4", n, 3)
        o.uvs, o.color = [r.take("<f4", n, 4)], r.take("<f4", n, 4)
        o.bone_index, o.bone_weight = r.take("<i4", n, 4), r.take("<f4", n, 4)
        tris = [r.take("<i4", c // 3, 3) for c in entry["subMeshIndexCounts"]]
        o.tris, o.material = np.concatenate(tris), np.repeat(np.arange(len(tris)), [len(t) for t in tris])
        o.shapes = []
        for _ in s.shapes:
            c = int(r.take("<i4", 1)[0])
            o.shapes.append((r.take("<i4", c), r.take("<f4", c, 3), r.take("<f4", c, 3)))
        assert r.at == len(r.data), name
        out.append(o)
    return result, out


def welded_rim(s):
    label = oa.rows(np.round(s.pos / 1e-6).astype("i8"))
    t = label[s.tris]
    e = oa.boundary_points(t[(t[:, 0] != t[:, 1]) & (t[:, 1] != t[:, 2]) & (t[:, 0] != t[:, 2])])
    first = np.zeros(label.max() + 1, "i8")
    first[label] = np.arange(len(label))
    return s.pos[first[np.unique(e)]] if len(e) else np.zeros((0, 3))


def uv_error(old, new):
    """How far the texture slid, sampled in the middle of the new triangles (seam triangles left out)."""
    tree = BVHTree.FromPolygons(old.pos.tolist(), old.tris.tolist())
    err = []
    for t in new.tris[:: max(1, len(new.tris) // 2000)]:
        p = new.pos[t].mean(axis=0)
        q, _, f, _ = tree.find_nearest(Vector(p))
        a, b, c = old.pos[old.tris[f]].astype("f8")
        share = np.linalg.lstsq(np.c_[np.stack([a, b, c]), np.ones(3)].T, np.r_[np.array(q), 1.0], rcond=None)[0]
        err.append(np.abs(share @ old.uvs[0][old.tris[f]] - new.uvs[0][t].mean(axis=0)).max())
    err = np.array(err)
    return np.median(err), np.percentile(err, 95), (err > 0.1).mean()


def test(target):
    meshes = avatar()
    before = sum(len(s.tris) for _, s, _ in meshes)
    result, out = run(meshes, target)
    after = sum(len(o.tris) for o in out)
    print(f"\n{before:,} -> {after:,} (limit {target:,})")
    assert after <= target and after > target * 0.93, after
    by = {name: (s, o) for (name, s, _), o in zip(meshes, out)}
    for name, (s, o) in by.items():
        assert np.isfinite(o.pos).all() and o.tris.min() >= 0 and o.tris.max() < len(o.pos)
        assert np.allclose(np.linalg.norm(o.normal, axis=1), 1, atol=1e-3)
        assert np.allclose(o.bone_weight.sum(axis=1), 1, atol=1e-4)
        assert set(np.unique(o.bone_index)) <= set(np.unique(s.bone_index)) | {0}
        assert len(o.pos) < len(o.tris) * 1.4, f"{name}: {len(o.pos)} vertices for {len(o.tris)} triangles"
        med, p95, bad = uv_error(s, o)
        fn = np.cross(o.pos[o.tris[:, 1]] - o.pos[o.tris[:, 0]], o.pos[o.tris[:, 2]] - o.pos[o.tris[:, 0]])
        turned = (np.einsum("ij,ij->i", fn, o.normal[o.tris].mean(axis=1)) < 0).mean()
        print(f"  {name}: {len(s.tris):,} -> {len(o.tris):,}  uv median {med:.4f} p95 {p95:.4f} off {bad:.2%}  flipped {turned:.2%}  verts {len(s.pos):,} -> {len(o.pos):,}")
        assert turned < 0.01 and bad < 0.03, name
    # The body is closed except at the ankles and the neck: no other open edge may appear.
    s, o = by["Body"]
    z = welded_rim(o)[:, 2]
    assert ((z < 0.02) | (z > 1.349)).all(), "the body has a hole"
    # Head and body still meet all the way round the neck.
    ring = lambda m: {tuple(p) for p in np.round(m.pos[np.isclose(m.pos[:, 2], 1.35, atol=1e-6)], 5)}
    assert ring(by["Head"][0]) == ring(by["Head"][1]) == ring(o), "the neck no longer lines up"
    # The mouth shapes still open the mouth, by the same amount.
    s, o = by["Head"]
    for a, b in zip(s.shapes, o.shapes):
        assert abs(a[1][:, 2].min() - b[1][:, 2].min()) < 0.0003 and len(b[2]) == len(b[0])
    # The bag gives way before the avatar does (props stop at a fifth).
    keep = {n: len(o.tris) / len(s.tris) for n, (s, o) in by.items()}
    assert keep["Bag"] <= min(v for n, v in keep.items() if n != "Bag") + 0.01 or keep["Bag"] <= oa.PROP_FLOOR, keep


def fussy_clothes():
    """What real clothes are full of: thin trims with their own texture, buttons, pockets, and skin left in patches."""
    rng = np.random.default_rng(4)
    wave = lambda u, v: 0.13 + 0.012 * np.sin(14 * np.pi * u) * np.sin(3 * np.pi * v) + 0.004 * np.sin(46 * np.pi * u + 9 * v)
    pos, n, uv, tris = grid(around(wave, lambda v: 0.8 + 0.5 * v), 200, 100, True)
    row = (tris.min(axis=1) % 101)
    stripe = np.isin(row, [30, 31, 36, 37, 80])
    # The trims get their own place in the texture: their vertices are there twice.
    own = np.unique(tris[stripe])
    remap = np.zeros(len(pos), "i4")
    remap[own] = len(pos) + np.arange(len(own))
    tris = tris.copy()
    tris[stripe] = remap[tris[stripe]]
    shirt = (np.r_[pos, pos[own]], np.r_[n, n[own]], np.r_[uv * [1, 0.5], uv[own] * [1, 0.2] + [0, 0.7]].astype("f4"), tris)
    parts = [shirt]
    for k in range(6):
        b = grid(around(lambda u, v: 0.006 * np.sin(np.pi * np.clip(v, 1e-9, 1)), lambda v: 0.85 + 0.07 * k - 0.006 * np.cos(np.pi * v)), 16, 10, True)
        b[0][:, 1] -= 0.145
        parts.append(b)
    pocket = grid(lambda u, v: np.c_[0.03 + 0.05 * u, -np.sqrt(0.15 ** 2 - (0.03 + 0.05 * u) ** 2), 0.95 + 0.06 * v], 14, 14, False)
    parts.append(pocket)
    # Skin under the clothes was removed in patches: ragged edges and loose shards are left.
    skin = grid(around(lambda u, v: 0.1 + 0.02 * np.sin(np.pi * v), lambda v: 1.3 * v), 140, 140, True)
    centre = skin[0][skin[3]].mean(axis=1)
    holes = rng.uniform([-.12, -.12, 0], [.12, .12, 1.3], (260, 3))
    near = np.min(np.linalg.norm(centre[:, None] - holes[None], axis=2), axis=1)
    keep = near > 0.03
    skin = (*skin[:3], skin[3][keep])
    return [("Shirt", surface(parts, two_bones(0, 1, 1.0)), False), ("Skin", surface([skin], two_bones(0, 1, 0.7)), False)]


def double_sided_face():
    """A face mesh of which nearly all moves with blend shapes, with lashes drawn from both sides on the same vertices."""
    head = grid(around(lambda u, v: 0.1 * np.sin(np.pi * np.clip(v, 1e-6, 1)) + 0.004 * np.sin(12 * np.pi * u) * np.sin(np.pi * v), lambda v: 1.4 + 0.2 * v), 120, 80, True)
    lash = grid(lambda u, v: np.c_[-0.04 + 0.08 * u, np.full(len(u), -0.108) - 0.01 * v, 1.5 + 0.012 * v + 0.004 * np.sin(np.pi * u)], 30, 6, False)
    lash = (*lash[:3], np.r_[lash[3], lash[3][:, ::-1]])
    def everywhere(k):
        def f(pos):
            i = np.where(pos[:, 1] < 0.08)[0]
            d = np.zeros((len(i), 3))
            d[:, k % 3] = 0.004 * np.sin(40 * pos[i, 2] + k)
            return i, d, d * 0
        return f
    return [("Face", surface([head, lash], two_bones(1, 1, 0), [everywhere(k) for k in range(12)]), False),
            ("Coat", fussy_clothes()[1][1], False)]


def test_untouched():
    """The checks must be happy with a mesh nobody has reduced."""
    for name, s, _ in avatar() + fussy_clothes() + double_sided_face():
        info = {"name": name, "prop": False, "detailBones": [], "uvChannels": [{"size": 2}]}
        w = oa.prepare(info, s)
        oa.build(w, oa.importance_of(w, [], 1.6))
        w.object.data.calc_loop_triangles()
        bad, gap, why = oa.check(w, w.object, 1.6, 1.0)
        assert not bad.any(), f"{name}: {bad.sum()} points fail before any reduction: {why}"


def test_face(share):
    meshes = double_sided_face()
    before = sum(len(s.tris) for _, s, _ in meshes)
    result, out = run(meshes, int(before * share))
    after = sum(len(o.tris) for o in out)
    keep = [len(o.tris) / len(s.tris) for (_, s, _), o in zip(meshes, out)]
    print(f"\ndouble-sided face: {before:,} -> {after:,} (limit {int(before * share):,}), face keeps {keep[0]:.0%}, coat {keep[1]:.0%}")
    assert before * share * 0.9 < after <= before * share, after
    assert keep[0] > keep[1] * 1.3, "the face should keep more than the coat"
    # The lashes are still seen from both sides.
    o = out[0]
    t = o.tris[(o.pos[o.tris][:, :, 1] < -0.1075).all(axis=1)]
    facing = np.cross(o.pos[t[:, 1]] - o.pos[t[:, 0]], o.pos[t[:, 2]] - o.pos[t[:, 0]])[:, 2]
    assert (facing > 0).any() and (facing < 0).any(), "a side of the lashes is gone"


def test_mouth_line(share):
    """A mouth drawn as a half-millimetre row of dark triangles, with a texture seam between it and the pink inside of
    the mouth, long slivers behind it, a nose mark that lies on the skin as a piece of its own, and eyes full of thin
    lines: the mouth and the nose are still there, also when the mouth opens."""
    ys = np.sort(np.r_[np.linspace(0, 1, 90), 0.35, 0.3555])          # that row is 0.0005 m high
    v_of = np.linspace(0, 1, len(ys))

    def shape(u, v):
        x, z = 0.12 * (u - 0.5), 0.09 * np.interp(v, v_of, ys)
        eye = (z > 0.06) & (z < 0.075) & (np.abs(x) > 0.012)
        return np.c_[x, -0.1 + 0.4 * (u - 0.5) ** 2 - eye * 0.001 * np.sin(900 * x), 1.4 + z + 3 * x ** 2]

    face = grid(shape, 90, len(ys) - 1, False)

    def opens(k):
        def f(pos):
            z = pos[:, 2] - 1.4 - 3 * pos[:, 0] ** 2
            i = np.flatnonzero((np.abs(pos[:, 0]) < 0.0135) & (z > 0.012) & (z < 0.0335))
            d = np.zeros((len(i), 3))
            d[:, 2] = -0.0012 * (k + 1) * np.cos(pos[i, 0] / 0.0135 * np.pi / 2) * (z[i] - 0.012) / 0.02
            return i, d, d * 0
        return f

    slivers = []
    for k in range(15):
        z = 1.413 + 0.0008 * k
        pos = np.array([[-0.0134, -0.09, z], [0.0134, -0.09, z + 0.008], [0.0134, -0.09, z + 0.0084], [-0.0134, -0.09, z + 0.0004]], "f4")
        slivers.append((pos, np.tile(np.array([0, -1, 0], "f4"), (4, 1)), np.array([[5, k], [6, k], [6, k + .5], [5, k + .5]], "f4"), np.array([[0, 1, 2], [0, 2, 3]], "i4")))
    # The whole sheet twice: the part below the line uses the second copy, with its own place in the texture.
    lower = (face[0], face[1], face[2] + np.array([2, 0], "f4"), face[3])
    s = surface([face, lower, *slivers], two_bones(1, 2, 1.0), [opens(k) for k in range(8)])
    count, sheet = len(face[0]), len(face[3])
    s.names = [f"vrc.v_{n}" for n in ("aa", "e", "ih", "oh", "ou", "ch", "dd", "kk")]
    uv = lambda m: m.uvs[0][m.tris][:, :, :2]
    at = uv(s)[:sheet].mean(axis=1)
    x, z = 0.12 * (at[:, 0] - 0.5), 0.09 * np.interp(at[:, 1], v_of, ys)
    line = (z > 0.0315) & (z < 0.031995) & (np.abs(x) < 0.0135)
    nose = (np.abs(x) < 0.0015) & (np.abs(z - 0.052) < 0.0012)
    s.paint = np.tile(np.array([1, 0.85, 0.8, 1], "f4"), (sheet, 1))
    s.paint[(z > 0.027) & (z < 0.0315) & (np.abs(x) < 0.0135)] = [0.8, 0.4, 0.4, 1]
    s.paint[(z > 0.06) & (z < 0.075) & (np.abs(x) > 0.012) & (np.floor(at[:, 1] * (len(ys) - 1)) % 2 == 0)] = [0.2, 0.2, 0.5, 1]
    s.paint[line | nose] = [0.3, 0.1, 0.1, 1]
    # The nose mark has its own copy of its points, a hair in front of the skin.
    mark = s.tris[:sheet][nose].copy()
    s.paint[nose] = [1, 0.85, 0.8, 1]
    below = z < 0.0315
    tris = s.tris[:sheet].copy()
    tris[below] += count
    s.tris = np.concatenate([tris, mark + len(s.pos), s.tris[2 * sheet:]])
    s.paint = np.concatenate([s.paint, np.tile([0.3, 0.1, 0.1, 1], (len(mark), 1)), np.tile([[0.9, 0.2, 0.5, 1], [0.3, 0.1, 0.4, 1]], (15, 1))[np.repeat(np.arange(15), 2)]]).astype("f4")
    s.material = np.zeros(len(s.tris), "i8")
    double = lambda a: np.concatenate([a, a])
    s.pos, s.normal, s.color, s.bone_index, s.bone_weight, s.uvs = double(s.pos), double(s.normal), double(s.color), double(s.bone_index), double(s.bone_weight), [double(u) for u in s.uvs]
    s.pos[len(s.world):, 1] -= 0.0002
    s.uvs[0][len(s.world):, 1] += 3
    s.world = s.pos.copy()
    line = np.r_[line, np.zeros(len(s.tris) - sheet, bool)]
    nose = np.zeros(len(s.tris), bool)
    nose[sheet:sheet + len(mark)] = True

    coat = grid(around(lambda u, v: 0.2 + 0.02 * np.sin(12 * np.pi * u), lambda v: v), 160, 100, True)
    meshes = [("Face", s, False), ("Coat", surface([coat], two_bones(0, 1, 0.5)), False)]
    o = run(meshes, int(sum(len(m.tris) for _, m, _ in meshes) * share))[1][0]

    def posed(m, k):
        p = m.pos.astype("f8")
        if k is not None:
            p[m.shapes[k][0]] += m.shapes[k][1]
        return p

    def area(p, t):
        return np.linalg.norm(np.cross(p[t[:, 1]] - p[t[:, 0]], p[t[:, 2]] - p[t[:, 0]]), axis=1).sum() / 2

    # The texture is what shows: a triangle is dark where its texture coordinates lie in the drawn line.
    for name, mask in (("mouth line", line), ("nose mark", nose)):
        low, high = uv(s)[mask].min(axis=(0, 1)) - 1e-4, uv(s)[mask].max(axis=(0, 1)) + 1e-4
        inside = ((uv(o) >= low) & (uv(o) <= high)).all(axis=(1, 2))
        for k in (None, 7):
            p, q = posed(s, k), posed(o, k)
            left = area(q, o.tris[inside]) / area(p, s.tris[mask])
            width = np.ptp(q[o.tris[inside]].reshape(-1, 3)[:, 0]) / np.ptp(p[s.tris[mask]].reshape(-1, 3)[:, 0])
            tree = BVHTree.FromPolygons(p.tolist(), s.tris[mask].tolist())
            off = max(tree.find_nearest(Vector(c))[3] for c in q[o.tris[inside]].mean(axis=1).tolist())
            print(f"face at {share:.0%} ({len(s.tris):,} -> {len(o.tris):,}): {name}{' open' if k else ''} {left:.0%} left, {width:.0%} wide, {inside.sum()} of {mask.sum()} triangles, off by {off * 1000:.2f} mm")
            assert 0.85 < left < 1.15 and width > 0.97 and off < 0.0003, name


def test_blink(share):
    """Two eyelids, both rolled inward, that meet along a curve when the eye closes: both keep enough points along it to stay
    together. (A real face at a low rank showed the white of the eye there; this clean one never does.)"""
    curve = lambda x: 1.45 + 0.006 * np.cos(x / 0.015 * np.pi / 2)
    # From the skin to the rim and then back into the head.
    lid = lambda up: lambda u, v: np.c_[0.03 * (u - 0.5), np.where(v < 0.7, -0.1 + 0.4 * (0.03 * (u - 0.5)) ** 2, -0.1 + 0.02 * (v - 0.7)),
                                        curve(0.03 * (u - 0.5)) - 0.012 * (1 - up) + (0.03 if up else -0.03) * np.maximum(0, 0.7 - v)]
    outward = lambda g: (g[0], -g[1], g[2], g[3][:, ::-1]) if g[1][:, 1].sum() > 0 else g
    s = surface([outward(grid(lid(1), 60, 60, False)), outward(grid(lid(0), 43, 50, False))], two_bones(1, 2, 1.0), [
        lambda pos, k=k: (np.arange(61 * 61), np.c_[np.zeros((61 * 61, 2)), -0.012 * np.clip(1 - (pos[:61 * 61, 2] - curve(pos[:61 * 61, 0])) / 0.018, 0, 1)] * (1 if k == 0 else 0.1), np.zeros((61 * 61, 3))) for k in range(8)])
    s.names = ["vrc.blink"] + [f"other_{k}" for k in range(7)]
    coat = grid(around(lambda u, v: 0.2 + 0.02 * np.sin(12 * np.pi * u), lambda v: v), 160, 100, True)
    meshes = [("Eyes", s, False), ("Coat", surface([coat], two_bones(0, 1, 0.5)), False)]
    o = run(meshes, int(sum(len(m.tris) for _, m, _ in meshes) * share))[1][0]
    pos = o.pos.astype("f8")
    pos[o.shapes[0][0]] += o.shapes[0][1]
    tree = BVHTree.FromPolygons(pos.tolist(), o.tris.tolist())
    # Straight ahead through the line where the lids meet: skin must be there, not the eye behind it.
    x = np.linspace(-0.0145, 0.0145, 200)
    shows = [tree.ray_cast(Vector((a, -0.2, b)), Vector((0, 1, 0)))[0] is None for d in (-0.0001, 0.0001) for a, b in zip(x, curve(x) - 0.012 + d)]
    print(f"blink at {share:.0%} ({len(s.tris):,} -> {len(o.tris):,}): the eye shows through at {np.mean(shows):.1%} of the closed lids")
    # Both rims keep points at a steady distance, so that neither can cut a corner the other one follows.
    for name, rim in (("upper", curve(x)), ("lower", curve(x) - 0.012)):
        on = o.pos[(np.abs(o.pos[:, 2] - np.interp(o.pos[:, 0], x, rim)) < 2e-4) & (np.abs(o.pos[:, 1] + 0.1) < 2e-4)]
        apart = max(np.abs(on[:, 0] - a).min() for a in x) * 2 if len(on) else 1
        print(f"  {name} lid: {len(on)} points along the rim, at most {apart * 1000:.1f} mm apart")
        assert apart < 0.0055, name
    assert np.mean(shows) < 0.01


def test_ribbing():
    """A cardigan with hundreds of two-triangle ribs: they stay, and don't keep the rest of it from being reduced."""
    wave = lambda u, v: 0.15 + 0.012 * np.sin(14 * np.pi * u) * np.sin(3 * np.pi * v)
    parts = [grid(around(wave, lambda v: 0.6 + 0.6 * v), 130, 60, True)]
    for row in range(4):
        for k in range(100):
            u0, z0 = k / 100, 0.602 + 0.15 * row
            rib = grid(lambda u, v: np.c_[(wave(u0 + u * 0.006, (z0 + v * 0.018 - 0.6) / 0.6) + 0.002) * np.cos(2 * np.pi * (u0 + u * 0.006)),
                                          (wave(u0 + u * 0.006, (z0 + v * 0.018 - 0.6) / 0.6) + 0.002) * np.sin(2 * np.pi * (u0 + u * 0.006)), z0 + v * 0.018], 1, 1, False)
            parts.append((rib[0], rib[1], rib[2] + np.array([2 + k, row], "f4"), rib[3]))
    s = surface(parts, two_bones(0, 1, 0.9))
    limit = int(len(s.tris) * 0.15)
    result, (o,) = run([("Cardigan", s, False)], limit)
    ribs = int((o.uvs[0][o.tris][:, :, 0] >= 2).all(axis=1).sum())
    print(f"\nribbing: {len(s.tris):,} -> {len(o.tris):,} (limit {limit:,}), {ribs} of 800 rib triangles left, gap {result['meshes'][0]['worstGap']}")
    assert len(o.tris) <= limit and ribs == 800
    assert result["meshes"][0]["worstGap"] < 0.005


def test_streak():
    """One large triangle in place of an arched strand of hair: fine when lit like the strand, not when its corners all
    face sideways, although the surface is in the same place."""
    def strand(u, v):
        t = (u - 0.5) * 2.4
        return np.c_[0.05 * np.sin(t) / np.sin(1.2), -0.002 * np.cos(t) - 0.1, 1.5 - 0.3 * v]
    pos, _, uv, tris = grid(strand, 24, 60, False)
    out = -np.sign(np.cross(pos[tris[0, 1]] - pos[tris[0, 0]], pos[tris[0, 2]] - pos[tris[0, 0]])[1])
    t = (uv[:, 0] - 0.5) * 2.4
    s = surface([(pos, np.c_[np.sin(t), -out * np.cos(t), 0 * t].astype("f4"), uv, tris)], two_bones(1, 2, 1.0))
    w = oa.prepare({"uvChannels": [{"size": 2}], "shapes": [], "name": "Hair"}, s)
    w.hair = True
    corners = np.array([[-0.045, -0.101, 1.49], [0.045, -0.101, 1.49], [0.0, -0.102, 1.21]])
    if np.cross(corners[1] - corners[0], corners[2] - corners[0])[1] * -out < 0:
        corners = corners[::-1]
    for name, light, wanted in (("lit like the strand", corners[:, 0] / 0.05 * 1.2, False), ("facing sideways", np.full(3, 1.1), True)):
        me = oa.bpy.data.meshes.new("one")
        me.from_pydata(corners.tolist(), [], [(0, 1, 2)])
        me.attributes.new("chart", "INT", "FACE").data.foreach_set("value", [0])
        me.attributes.new("facing", "FLOAT_COLOR", "CORNER").data.foreach_set(
            "color", np.c_[np.sin(light), -out * np.cos(light), 0 * light, 1 + 0 * light].astype("f4").ravel())
        bad, _, why = oa.check(w, oa.bpy.data.objects.new("one", me), 1.6, 2.5)
        print(f"\nstreak, {name}: {why or 'fine'}, {int(bad.sum())} points marked")
        assert ("the light changed" in str(why)) == wanted


def test_hair():
    """Hair is told from the face, ears, clothes and props by what it hangs on and its size, not by its name."""
    def one(name, bone, size, prop=False, shapes=()):
        s = surface([grid(around(lambda u, v: 0.1 + 0 * u, lambda v: 1.2 + 0.3 * v), size, 40, True)], two_bones(bone, bone, 0.5))
        return oa.prepare({"uvChannels": [{"size": 2}], "name": name, "prop": prop, "faceBones": [2],
                           "shapeFrames": [{"shape": x} for x in shapes]}, s)
    face, back, front = one("a", 2, 60, shapes=["vrc.v_aa"]), one("b", 2, 40), one("c", 2, 25)
    ears, skirt, toy = one("d", 2, 12), one("e", 1, 80), one("f", 2, 90, prop=True)
    found = [w.info["name"] for w in oa.is_hair([face, back, front, ears, skirt, toy])]
    print("\nhair:", found)
    assert found == ["b", "c"]
    assert not oa.is_hair([back, front])          # no head known


def test_layers(share):
    """A foot in a stocking in a shoe with a lining, under 1 mm apart. The reduced shoe is dented by 2 mm on one side, as
    real ones are: the inner ones show then, and may not once the step that keeps them under it has run."""
    bumpy = lambda u, v: 0.045 + 0.012 * np.sin(4 * np.pi * u) * np.sin(np.pi * v) + 0.004 * np.sin(18 * np.pi * u + 5 * v)
    leg = lambda inset: grid(around(lambda u, v: bumpy(u, v) - inset, lambda v: 0.3 * v), 160, 90, True)
    low = lambda out: grid(around(lambda u, v: bumpy(u, 0.1 + 0.4 * v) + out, lambda v: 0.03 + 0.12 * v), 160, 40, True)
    lining = [a.copy() for a in low(0.0004)]
    lining[1], lining[3] = -lining[1], lining[3][:, ::-1]
    skin = surface([leg(0.0007)], two_bones(0, 1, 0.2))
    # Clothes shrink the foot in the scene: the mesh itself has a thicker one, by a different amount at each height.
    fat = lambda z: 0.004 + 0.003 * np.sin(40 * z)
    outward = lambda p: np.c_[p[:, :2] / np.linalg.norm(p[:, :2], axis=1, keepdims=True), np.zeros(len(p))]
    skin.pos += (outward(skin.pos) * fat(skin.pos[:, 2:]) * (skin.pos[:, 2:] < 0.25)).astype("f4")
    skin.pos[:, 0] += np.clip(skin.pos[:, 2] - 0.25, 0, None).astype("f4") * 3        # the knee is posed in the scene
    meshes = [("Skin", skin, False), ("Stocking", surface([leg(0)], two_bones(0, 1, 0.2)), False),
              ("Shoe", surface([low(0.0007), lining], two_bones(0, 0, 0)), False)]
    limit = int(sum(len(s.tris) for _, s, _ in meshes) * share)
    tuck = oa.tuck

    def reduced(foot, step):
        def dent(works, results, height):
            me = results[id(works[2])]["object"].data
            for v in me.vertices:
                out = Vector((v.co.x, v.co.y, 0)).normalized()
                v.co -= out * 0.002 * max(0.0, out.x)
            step(works, results, height)
        oa.tuck = dent
        try:
            return run(meshes, limit, foot)[1]
        finally:
            oa.tuck = tuck

    def shows(inner, over):
        front = (np.einsum("ij,ij->i", over.pos[over.tris].mean(axis=1)[:, :2], over.normal[over.tris].mean(axis=1)[:, :2]) > 0)
        tree = BVHTree.FromPolygons(over.pos.tolist(), over.tris[front].tolist())
        # Points all over the inner one where the shoe covers it, clear of the shoe's rims.
        rng = np.random.default_rng(1)
        t = inner.tris[rng.integers(0, len(inner.tris), 6000)]
        p = np.einsum("ij,ijk->ik", rng.dirichlet([1, 1, 1], 6000), inner.pos[t])
        seen = []
        for q in map(Vector, p[(p[:, 2] > 0.036) & (p[:, 2] < 0.144)].tolist()):
            at, n, _, _ = tree.find_nearest(q)
            seen.append((q - at).dot(n) * np.sign(n.dot(Vector((at.x, at.y, 0)))) > 0.0003)
        return np.mean(seen)

    off = reduced([0], lambda *_: None)
    elsewhere = reduced([], tuck)
    assert all(np.array_equal(a.pos, b.pos) for a, b in zip(off, elsewhere)), "layers away from the feet were moved"
    on = reduced([0], tuck)
    for m in (off[0], on[0]):                        # back to the scene, where the shapes are on
        m.pos = m.pos - outward(m.pos) * fat(m.pos[:, 2:]) * (m.pos[:, 2:] < 0.25)
    assert np.array_equal(on[2].pos, off[2].pos), "the shoe was moved"
    for name, i, j in (("stocking through shoe", 1, 2), ("skin through shoe", 0, 2), ("skin through stocking", 0, 1)):
        before, after = shows(off[i], off[j]), shows(on[i], on[j])
        print(f"layers at {share:.0%}: {name} {before:.2%} -> {after:.2%}")
        assert after < 0.01 and (before > 0.1 or j == 1), name


def test_fussy(share):
    meshes = fussy_clothes()
    before = sum(len(s.tris) for _, s, _ in meshes)
    result, out = run(meshes, int(before * share))
    after = sum(len(o.tris) for o in out)
    print(f"\nfussy clothes: {before:,} -> {after:,} (limit {int(before * share):,})")
    assert after <= before * share, after
    s, o = meshes[0][1], out[0]
    # Every button and the pocket are still there, at about their size.
    for k in range(6):
        at = np.array([0, -0.145, 0.85 + 0.07 * k])
        mine = o.pos[np.linalg.norm(o.pos - at, axis=1) < 0.0065]
        assert len(mine) >= 4 and np.ptp(mine, axis=0).min() > 0.006, f"button {k} is gone"
    flat = o.pos[(np.abs(np.hypot(o.pos[:, 0], o.pos[:, 1]) - 0.15) < 1e-4) & (o.pos[:, 0] > 0.02) & (o.pos[:, 1] < 0)]
    assert np.ptp(flat[:, 0]) > 0.045 and np.ptp(flat[:, 2]) > 0.055, "the pocket shrank"
    # The trims cover the same area of the surface as before.
    def trims(m):
        t = m.tris[(m.uvs[0][m.tris][:, :, 1] > 0.69).all(axis=1) & (np.hypot(m.pos[m.tris][:, :, 0], m.pos[m.tris][:, :, 1]).max(axis=1) < 0.1465)]
        return np.linalg.norm(np.cross(m.pos[t[:, 1]] - m.pos[t[:, 0]], m.pos[t[:, 2]] - m.pos[t[:, 0]]), axis=1).sum() / 2
    print(f"  trims {trims(s):.4f} -> {trims(o):.4f} m2")
    assert abs(trims(o) / trims(s) - 1) < 0.08, "the trims changed width"


def test_mixed(share):
    """Meshes that can't go far beside ones that can: the limit is still met."""
    meshes = avatar() + fussy_clothes()
    limit = int(sum(len(s.tris) for _, s, _ in meshes) * share)
    out = run(meshes, limit)[1]
    after = sum(len(o.tris) for o in out)
    print(f"\nmixed at {share:.0%}: {after:,} (limit {limit:,})")
    assert after <= limit, after
    bag = next(len(o.tris) / len(s.tris) for (_, s, prop), o in zip(meshes, out) if prop)
    assert bag > oa.PROP_FLOOR * 0.95, f"the bag was cut to {bag:.0%}"


TESTS = {
    "untouched": test_untouched, "70000": lambda: test(70000), "32000": lambda: test(32000), "14000": lambda: test(14000),
    "face": lambda: (test_face(0.35), test_face(0.16)), "streak": test_streak, "hair": test_hair, "ribbing": test_ribbing, "blink": lambda: (test_blink(0.12), test_blink(0.03)), "mouth": lambda: (test_mouth_line(0.17), test_mouth_line(0.08)),
    "layers": lambda: (test_layers(0.2), test_layers(0.06)),
    "mixed": lambda: test_mixed(0.07),
    "fussy": lambda: (test_fussy(0.4), test_fussy(0.18)),
}

if __name__ == "__main__":
    # "-- face layers" runs only those. Before the "--" are Blender's own arguments.
    for name in (sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []) or TESTS:
        TESTS[name]()
    print("\nAll Blender step tests passed.")
