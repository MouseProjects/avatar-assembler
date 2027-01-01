# blender -b --factory-startup --python-exit-code 1 --python see2.py -- <points folder> <rank>
# From outside: which surface is met first, and is it met from its back (a look through a hole)? Same rays for Full and the rank.
import numpy as np, sys, os, glob
from mathutils.bvhtree import BVHTree
from mathutils import Vector
from collections import Counter
tag = sys.argv[-1]; P = sys.argv[-2] + "/"
def rd(f):
    b = open(f, "rb").read(); n, m = np.frombuffer(b[:8], "<i4")
    return np.frombuffer(b[8:8+12*n], "<f4").reshape(-1, 3).astype(float), np.frombuffer(b[8+12*n:], "<i4").reshape(-1, 3)
F = {os.path.basename(f)[5:-4]: rd(f) for f in glob.glob(P + "Full_*.bin")}; print("U", tag, "meshes", list(F))
fv = []; ft = []; who = []; o = 0
for n, (v, t) in F.items(): fv.append(v); ft.append(t + o); who += [n] * len(t); o += len(v)
fv = np.concatenate(fv); ft = np.concatenate(ft); rv = []; rt = []; o = 0      # every mesh of the rank: Poor keeps several
for f in glob.glob(P + tag + "_*.bin"): v, t = rd(f); rv.append(v); rt.append(t + o); o += len(v)
rv = np.concatenate(rv); rt = np.concatenate(rt)
A = BVHTree.FromPolygons(fv.tolist(), ft.tolist()); R = BVHTree.FromPolygons(rv.tolist(), rt.tolist())
def nrm(v, t): x = np.cross(v[t[:, 1]]-v[t[:, 0]], v[t[:, 2]]-v[t[:, 0]]); return x / np.maximum(np.linalg.norm(x, axis=1)[:, None], 1e-15)
def vol(v, t): c = v[t] - v.mean(0); return np.einsum("ij,ij->", c[:, 0], np.cross(c[:, 1], c[:, 2]))
sg = np.sign(vol(*F["Body_b"])); fn = nrm(fv, ft) * sg; rn = nrm(rv, rt) * sg
dirs = [(np.cos(np.radians(el))*np.sin(np.radians(az)), np.sin(np.radians(el)), np.cos(np.radians(el))*np.cos(np.radians(az))) for el in (-10, 10, 30, 60) for az in range(0, 360, 30)]
skin = ("Body", "Body_b"); out = []; rays = 0
for d in np.array(dirs):
    s = np.cross(d, (0, 1, 0)); s /= np.linalg.norm(s); u = np.cross(s, d); c = np.array((0, .75, 0))
    for a in np.arange(-.75, .75, .006):
        for b in np.arange(-.85, .85, .006):
            p = Vector(c + s*a + u*b + d*3); q = A.ray_cast(p, Vector(-d))
            if q[0] is None: continue
            rays += 1
            if fn[q[2]] @ d <= .05: continue
            r = R.ray_cast(p, Vector(-d)); back = r[0] is not None and rn[r[2]] @ d < -.05; deep = r[0] is None or r[3] - q[3] > .012
            if deep and (back or r[0] is None): out.append((who[q[2]], *q[0], r[0] is None))
print("U", tag, "rays on the avatar", rays, "deeper than 12 mm and into a back face or nothing:", len(out))
print("U SKIN back face", Counter(o[0] for o in out if o[0] in skin and not o[4]), "nothing", Counter(o[0] for o in out if o[0] in skin and o[4]))
g = Counter((o[0], *(round(x/.04)*.04 for x in o[1:4])) for o in out if o[0] in skin)
for k, n in g.most_common(14): print("U   skin", k[0], [round(x, 2) for x in k[1:]], n)
