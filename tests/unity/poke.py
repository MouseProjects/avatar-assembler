# blender -b --factory-startup --python-exit-code 1 --python poke.py -- <kept Blender job folder>
import sys, json
sys.dont_write_bytecode = True
d = sys.argv[-1]; sys.path.insert(0, d)
import numpy as np, optimize_avatar as oa
from mathutils.bvhtree import BVHTree
from mathutils.kdtree import KDTree
from mathutils import Vector
from collections import Counter
j = json.load(open(d + "/job.json", encoding="utf-8-sig")); res = {m["id"]: m for m in json.load(open(d + "/result.json", encoding="utf-8-sig"))["meshes"]}
IV = []; IT = []; IL = []; OV = []; OT = []; OL = []; io = oo = 0; N = [m["name"] for m in j["meshes"]]
print("U meshes", N)
for k, m in enumerate(j["meshes"]):
    s = oa.read_surface(m, d); w = s.world.astype(float); IV.append(w); IT.append(s.tris + io); IL += [k] * len(s.tris); io += len(w)
    r = res[m["id"]]; n = r["vertexCount"]
    if not r["changed"]: OV.append(w); OT.append(s.tris + oo); OL += [k] * len(s.tris); oo += len(w); continue
    b = open(d + "/" + r["output"], "rb").read(); p = np.frombuffer(b[:12*n], "<f4").reshape(-1, 3).astype(float)
    o = 12*n*(1+bool(m["hasNormals"])) + 16*n*len(m["uvChannels"]) + 16*n*bool(m["hasColors"]) + 32*n*bool(m["hasWeights"])
    c = sum(r["subMeshIndexCounts"]); t = np.frombuffer(b[o:o+4*c], "<i4").reshape(-1, 3); assert t.min() >= 0 and t.max() < n
    X = np.c_[s.pos, np.ones(len(w))].astype(float); M, *_ = np.linalg.lstsq(X, w, rcond=None); rs = w - X @ M; kd = KDTree(len(w))
    for i, q in enumerate(s.pos.tolist()): kd.insert(q, i)
    kd.balance(); near = [kd.find(q)[1] for q in p.tolist()]; OV.append(np.c_[p, np.ones(n)] @ M + rs[near]); OT.append(t + oo); OL += [k] * len(t); oo += n
A = BVHTree.FromPolygons(np.concatenate(IV).tolist(), np.concatenate(IT).tolist()); B = BVHTree.FromPolygons(np.concatenate(OV).tolist(), np.concatenate(OT).tolist())
skin = {N.index("Body"), N.index("Body_b")}; und = {i for i, n in enumerate(N) if n in ("Bra", "Pants")}
soft = {i for i, n in enumerate(N) if n in ("Hair", "ear", "Tail_mofu9")}          # add the new ears and tail here
seen0 = Counter(); seen1 = Counter(); poke = Counter(); spots = Counter(); upoke = 0; hair = Counter()
g = .005; a = np.arange(-.72, .72, g); b = np.arange(-.05, 1.45, g)
for el in (0, 35):
    for az in range(0, 360, 45):
        e, z = np.radians(el), np.radians(az); D = np.array((np.cos(e)*np.sin(z), np.sin(e), np.cos(e)*np.cos(z))); s = np.cross(D, (0, 1, 0)); s /= np.linalg.norm(s); u = np.cross(s, D)
        L0 = np.full((len(a), len(b)), -1); L1 = L0.copy(); P = np.zeros((len(a), len(b), 3))
        for x, aa in enumerate(a):
            for y, bb in enumerate(b):
                o = Vector(s*aa + u*(bb-.7) + np.array((0, .7, 0)) + D*3); q = A.ray_cast(o, Vector(-D)); r = B.ray_cast(o, Vector(-D))
                if q[0] is not None: L0[x, y] = IL[q[2]]; P[x, y] = q[0]
                if r[0] is not None: L1[x, y] = OL[r[2]]
        for k in range(len(N)): seen0[N[k]] += int((L0 == k).sum()); seen1[N[k]] += int((L1 == k).sum())
        I = np.zeros_like(L0, bool); C = L0[1:-1, 1:-1]
        I[1:-1, 1:-1] = (C == L0[:-2, 1:-1]) & (C == L0[2:, 1:-1]) & (C == L0[1:-1, :-2]) & (C == L0[1:-1, 2:])
        for x, y in zip(*np.nonzero(I & (L0 >= 0) & (L0 != L1))):
            f, t = L0[x, y], L1[x, y]
            if f in skin | soft: continue
            if t in skin: poke[N[f]] += 1; spots[(N[f], *np.round(P[x, y]/.04)*.04)] += 1
            if t in und and f not in und: upoke += 1; spots[("underwear through " + N[f], *np.round(P[x, y]/.04)*.04)] += 1
            if t in soft: hair[N[f]] += 1
print("U rays before", dict(seen0)); print("U after", dict(seen1))
print("U skin through the middle of cloth:", dict(poke), "| underwear through cloth:", upoke, "| hair/ear/tail through cloth:", dict(hair))
for k, n in spots.most_common(14): print("U  ", k[0], [round(float(v), 2) for v in k[1:]], n)
