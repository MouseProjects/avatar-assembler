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


def run(meshes, target):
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
        job["meshes"].append({"id": i, "name": name, "prop": prop, "input": f"in_{i}.bin", "vertexCount": len(s.pos),
                              "hasNormals": True, "hasColors": True, "hasWeights": True, "uvChannels": [{"size": 2}],
                              "subMeshIndexCounts": counts, "detailBones": [], "shapeFrames": [{} for _ in s.shapes]})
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
    for t in new.tris:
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
        assert abs(a[1][:, 2].min() - b[1][:, 2].min()) < 0.0012 and len(b[2]) == len(b[0])
    # The bag gives way before the avatar does (props stop at a fifth).
    keep = {n: len(o.tris) / len(s.tris) for n, (s, o) in by.items()}
    assert keep["Bag"] <= min(v for n, v in keep.items() if n != "Bag") + 0.01 or keep["Bag"] <= oa.PROP_FLOOR, keep


if __name__ == "__main__":
    # "-- 32000" runs one size on its own. Before the "--" are Blender's own arguments.
    wanted = [int(a) for a in sys.argv[sys.argv.index("--") + 1:]] if "--" in sys.argv else []
    for target in wanted or (70000, 32000, 14000):
        test(target)
    print("\nAll Blender step tests passed.")
