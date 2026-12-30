"""Mouseembler's Blender step: reduces one avatar's meshes to a triangle limit. Runs without a window:

    blender --background --factory-startup --python-exit-code 1 --python optimize_avatar.py -- job.json

Unity (Editor/Core/BlenderOptimizer.cs) writes job.json and one raw mesh file per renderer into a temporary
folder, and builds new mesh assets from the files this script writes back. Nothing else is read or written, so
the imported avatar can't be changed from here. Bones, bind poses and materials stay in Unity; only the surface
(positions, normals, UVs, colours, bone weights, blend shapes, triangles) makes the trip.

Why it doesn't tear meshes:
  * Unity stores a vertex once per UV seam and hard edge. Those copies are welded first, so a seam is a normal
    edge that can't open up. Copies whose blend shapes or bone weights differ (closed lips, eyelids) stay apart.
  * Open edges that meet another mesh (the neck, wrists) are locked, so the two still line up afterwards.
  * Every result is compared with the original, one UV island at a time. Where surface went missing, moved too far,
    slid onto its neighbour's texture or got a new open edge, that spot is kept as it was and the mesh is reduced
    again around it. A mesh that still fails keeps more triangles, and the others make up the difference.
"""
import copy
import json
import os
import re
import sys
import time

import bmesh
import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree
from mathutils.kdtree import KDTree

IMPORTANCE = "mouseembler_importance"
PROP_FLOOR = 0.2          # props go down to a fifth before the avatar and clothes lose anything
DETAIL_KEEP = 2.0         # faces and hands keep about this many times the share the rest of the mesh keeps
FAIR = 0.7                # no mesh is cut below this part of its fair share to make up for one that can't be cut
UNDER = 0.006             # of avatar height: a foot or stocking this close under a shoe counts as covered by it
CLEAR = 0.0015            # and is kept at least this far under it
PEAKS = 60                # points of a face kept in place because a blend shape moves them furthest
FINE = 0.0012             # of avatar height: strips and specks of another colour thinner than this, such as a mouth line
FINE_POINTS = 300         # are kept, up to this many points per face, the mouth first
MOUTH_GAP = 0.001         # how far lips may be from where they were while the mouth is open
LID_STEP = 0.0012         # one point per lid is held for every such step across a closing eye
LINE_ERROR = 0.0001       # and their outline may move this much
MIN_TRIANGLES = 60        # tiny pieces are not worth cutting
# Shares of the avatar's height (0.01 is 1.4 cm on a 1.4 m avatar):
WORST_GAP = 0.008         # how far any bit of the original may end up from the new surface
WORST_SLIDE = 0.002       # how far a texture's edge (stripes, eyes, trims) may move over the surface
SHADE_AREA = 0.0003       # of the height squared (9 cm2 at 1.73 m): from this size on, a triangle must be lit like the original
SHADE_TURN = 30           # degrees its light may be off
SPECK = 0.0015            # loose pieces smaller than this may go
REPAIRS = 7               # tries per mesh, each keeping the spots that went wrong in the last one
MOST_KEPT = 0.1           # of a mesh's points: with more trouble spots than this, the mesh needs a bigger share
SKIN_SLACK = 1.6          # the body's skin may never drift more than this many times the limit: necks and shoulders show it
FACE_FAIR = 0.55          # like FAIR, for a face with held points, until the very last round
HELD_COST = 2             # extra triangles a face gets per point held in place, so its eyes don't pay for its mouth
# When the limit can't be reached, in this order: drift allowed (times the normal), for meshes that kept more than this
# many times their fair share, and the part of its fair share no mesh is cut below. Holes stay forbidden throughout.
ROUNDS = ((1.0, 0, FAIR), (1.6, 1.05, FAIR), (1.6, 0, FAIR), (1.6, 0, FAIR / 2), (2.5, 2, FAIR / 2), (2.5, 1.05, FAIR / 2), (2.5, 0, 0.0))


def log(text):
    print("[Blender] " + text, flush=True)


# ---------------------------------------------------------------- mesh files

class Reader:
    def __init__(self, path):
        self.data = open(path, "rb").read()
        self.at = 0

    def take(self, dtype, *shape):
        count = int(np.prod(shape))
        a = np.frombuffer(self.data, dtype, count, self.at).reshape(shape)
        self.at += a.nbytes
        return a.copy()


class Surface:
    """A mesh the way Unity stores it."""


def read_surface(info, folder):
    r = Reader(os.path.join(folder, info["input"]))
    n = info["vertexCount"]
    s = Surface()
    s.pos = r.take("<f4", n, 3)
    s.world = r.take("<f4", n, 3)
    s.normal = r.take("<f4", n, 3) if info["hasNormals"] else None
    s.uvs = [r.take("<f4", n, 4) for _ in info["uvChannels"]]
    s.color = r.take("<f4", n, 4) if info["hasColors"] else None
    s.bone_index = r.take("<i4", n, 4) if info["hasWeights"] else None
    s.bone_weight = r.take("<f4", n, 4) if info["hasWeights"] else None
    tris = [r.take("<i4", c // 3, 3) for c in info["subMeshIndexCounts"]]
    s.tris = np.concatenate(tris) if tris else np.zeros((0, 3), "i4")
    s.material = np.repeat(np.arange(len(tris)), [len(t) for t in tris])
    s.shapes = []
    for _ in info["shapeFrames"]:
        count = int(r.take("<i4", 1)[0])
        s.shapes.append((r.take("<i4", count), r.take("<f4", count, 3), r.take("<f4", count, 3)))
    # One colour per triangle, sampled from its texture. Only for faces.
    s.paint = r.take("u1", len(s.tris), 4).astype("f4") / 255 if info.get("hasPaint") else None
    if r.at != len(r.data):
        raise ValueError(f"{info['name']}: mesh file has {len(r.data)} bytes, expected {r.at}")
    return s


def write_surface(s, submeshes, path):
    with open(path, "wb") as f:
        def put(a, dtype):
            f.write(np.ascontiguousarray(a, dtype).tobytes())
        put(s.pos, "<f4")
        if s.normal is not None:
            put(s.normal, "<f4")
        for uv in s.uvs:
            put(uv, "<f4")
        if s.color is not None:
            put(s.color, "<f4")
        if s.bone_index is not None:
            put(s.bone_index, "<i4")
            put(s.bone_weight, "<f4")
        counts = []
        for m in range(submeshes):
            t = s.tris[s.material == m]
            counts.append(int(t.size))
            put(t, "<i4")
        for index, dpos, dnormal in s.shapes:
            put([len(index)], "<i4")
            put(index, "<i4")
            put(dpos, "<f4")
            put(dnormal, "<f4")
    return counts


# ---------------------------------------------------------------- welding

def rows(a):
    """Labels equal rows of an integer array with the same number."""
    a = np.ascontiguousarray(a)
    _, label = np.unique(a.view(np.dtype((np.void, a.dtype.itemsize * a.shape[1]))).ravel(), return_inverse=True)
    return label.ravel()


def weld(s):
    """Vertex -> welded point. Only copies that move together in every pose and blend shape become one point."""
    n = len(s.pos)
    size = max(float(np.ptp(s.pos, axis=0).max()), 1e-9)
    label = rows(np.round(s.pos / (size * 1e-6)).astype("i8"))
    if s.bone_index is not None:
        order = np.argsort(-s.bone_weight, axis=1, kind="stable")
        w = np.round(np.take_along_axis(s.bone_weight, order, 1) * 200).astype("i8")
        b = np.where(w > 0, np.take_along_axis(s.bone_index, order, 1), -1).astype("i8")
        # Order equal weights by bone, so the same weights always compare equal.
        key = np.sort(w * 1000000 + b + 1, axis=1)
        label = rows(np.c_[label, key])
    for index, dpos, _ in s.shapes:
        if len(index) == 0:
            continue
        d = np.zeros((n, 3), "i8")
        d[index] = np.round(dpos / (size * 1e-5))
        label = rows(np.c_[label, d])
    # A sheet and its back side (double-sided cloth) share positions but face opposite ways: two surfaces.
    if s.normal is not None:
        first = np.zeros(label.max() + 1, "i8")
        first[label[::-1]] = np.arange(n)[::-1]
        back = np.einsum("ij,ij->i", s.normal, s.normal[first[label]]) < -0.3
        label = rows(np.c_[label, back.astype("i8")])
    tri = label[s.tris]
    # Two triangles on the same three points (layered decals) can't share points in Blender: the later one gets its own.
    good = (tri[:, 0] != tri[:, 1]) & (tri[:, 1] != tri[:, 2]) & (tri[:, 0] != tri[:, 2])
    _, first = np.unique(np.sort(tri[good], axis=1), axis=0, return_index=True)
    twin = np.ones(good.sum(), bool)
    twin[first] = False
    twins = np.where(good)[0][twin]
    return label, tri, good, twins


# ---------------------------------------------------------------- Blender mesh

class Work:
    """One renderer's mesh, ready in Blender."""


def boundary_points(tri):
    e = np.sort(np.concatenate([tri[:, [0, 1]], tri[:, [1, 2]], tri[:, [2, 0]]]), axis=1)
    u, c = np.unique(e, axis=0, return_counts=True)
    return u[c == 1]


def charts(tri, count):
    """A number per triangle: triangles joined through Unity vertices (no seam or hard edge between) share it."""
    label = np.arange(count)
    while True:
        low = label[tri].min(axis=1)
        new = label.copy()
        for k in range(3):
            np.minimum.at(new, tri[:, k], low)
        new = new[new]
        if (new == label).all():
            return np.unique(label[tri[:, 0]], return_inverse=True)[1].ravel()
        label = new


def seam_points(tri, spot):
    """Points on an edge between two triangles whose textures don't run on across it."""
    e = np.concatenate([tri[:, [0, 1]], tri[:, [1, 2]], tri[:, [2, 0]]]).astype("i8")
    t = np.concatenate([spot[:, [0, 1]], spot[:, [1, 2]], spot[:, [2, 0]]]).astype("i8")
    turn = e[:, 0] > e[:, 1]
    e[turn], t[turn] = e[turn][:, ::-1], t[turn][:, ::-1]
    u, which, count = np.unique(e, axis=0, return_inverse=True, return_counts=True)
    different = len(u) and len(np.unique(np.c_[which.ravel(), t], axis=0)) != len(u)
    if not different:
        return np.zeros(0, "i8")
    pairs = np.unique(np.c_[which.ravel(), t], axis=0)[:, 0]
    sides = np.bincount(pairs, minlength=len(u))
    return np.unique(u[sides > 1])


def prepare(info, s):
    w = Work()
    w.info, w.source, w.hair = info, s, False
    w.triangles = len(s.tris)
    label, tri, good, twins = weld(s)
    points = int(label.max()) + 1
    source_of = np.zeros(points, "i8")
    source_of[label[::-1]] = np.arange(len(label))[::-1]
    if len(twins):
        own = np.unique(s.tris[twins])
        remap = np.full(len(label), -1, "i8")
        remap[own] = points + np.arange(len(own))
        tri[twins] = remap[s.tris[twins]]
        source_of = np.r_[source_of, own]
        points += len(own)
    used, tri_used = np.unique(tri[good], return_inverse=True)
    w.tri = tri_used.reshape(-1, 3)
    w.corner = s.tris[good]              # the Unity vertex behind each triangle corner
    w.good, w.lines = good, np.zeros(0, "i8")
    w.material = s.material[good]
    w.paint = s.paint[good] if getattr(s, "paint", None) is not None else None
    w.chart = charts(w.corner, len(s.pos))
    w.locked = np.zeros(len(used), bool)
    w.open_edges = boundary_points(w.tri) if len(w.tri) else np.zeros((0, 2), "i8")
    w.frozen, w.small = np.zeros(len(used), bool), np.zeros(len(used), bool)
    w.vertex = source_of[used]           # one Unity vertex behind each welded point
    w.pos = s.pos[w.vertex]
    w.world = s.world[w.vertex]
    w.peaks, w.extra, w.skin = np.zeros(0, "i8"), 0.0, False
    if len(used) == 0:
        return w                         # only zero-size triangles: left as it is
    # UV islands: triangles joined by an edge the texture runs across.
    uv = np.round(s.uvs[0][w.corner.ravel(), :2] * 8192).astype("i8") if s.uvs else np.zeros((w.tri.size, 2), "i8")
    spot = rows(np.c_[w.tri.ravel(), uv]).reshape(-1, 3)
    w.island = charts(spot, int(spot.max()) + 1)
    # A sheet drawn from both sides with the same Unity vertices is two surfaces here but one chart. Kept together,
    # because a reduced triangle only knows its chart.
    first = int(w.island.max()) + 1
    w.island = charts(np.c_[w.island, w.chart + first, w.island], first + int(w.chart.max()) + 1)
    w.island_of_chart = np.zeros(w.chart.max() + 1, "i8")
    w.island_of_chart[w.chart] = w.island
    w.seams = seam_points(w.tri, spot)
    w.trees, w.posed = {}, {}
    w.scale = float(np.ptp(w.world, axis=0).max()) / max(float(np.ptp(w.pos, axis=0).max()), 1e-9)
    return w


# ---------------------------------------------------------------- lines drawn on a face

VISEME = re.compile(r"(?:^|[^a-z])v[_.]?(aa|ih|ou|oh|e)$|^(あ|い|う|え|お)$|^jawOpen$", re.IGNORECASE)
BLINK = re.compile(r"blink|wink|eye_?s?_?close|まばたき|ウィンク|ウインク", re.IGNORECASE)


def face_share(w):
    s = w.source
    if s.bone_index is None or w.info.get("faceBones") is None:
        return np.ones(len(s.pos))
    return (np.isin(s.bone_index, w.info["faceBones"]) * s.bone_weight).sum(axis=1)


def talking(w):
    """The blend shapes that open the mouth."""
    return [i for i, f in enumerate(w.info.get("shapeFrames", [])) if VISEME.search(f.get("shape", "")) and len(w.source.shapes[i][0])]


def is_hair(works):
    """The meshes to treat as hair, whatever they are called: carried by the head, not the face, and not much smaller
    than the biggest of those (ears and hats are)."""
    on_head = [w for w in works if len(w.tri) and w.source.bone_index is not None and w.info.get("faceBones")
               and face_share(w).mean() > 0.5]
    if len(on_head) == len(works):
        return []                        # the head isn't known: every bone counts as one of its own
    on_head = [w for w in on_head if not w.info["prop"] and not any(
        (VISEME.search(f.get("shape", "")) or BLINK.search(f.get("shape", ""))) for f in w.info.get("shapeFrames", []))]
    return [w for w in on_head if w.triangles * 2 >= max(o.triangles for o in on_head)]


def thin_pieces(w, height):
    """Thin strips and specks that differ in colour from the skin around them: a mouth line, a nose mark, eyelashes.
    Returns (thickness, triangles) of each."""
    corner = w.world[w.tri].astype("f8")
    center = corner.mean(axis=1)
    n = np.cross(corner[:, 1] - corner[:, 0], corner[:, 2] - corner[:, 0])
    area = np.linalg.norm(n, axis=1) / 2
    n /= np.maximum(2 * area[:, None], 1e-20)
    here = np.flatnonzero((face_share(w)[w.vertex][w.tri] > 0.5).all(axis=1) & (w.paint[:, 3] > 0.3))
    tree = KDTree(len(here))
    for k, t in enumerate(here.tolist()):
        tree.insert(center[t], k)
    tree.balance()
    different = np.zeros(len(w.tri), bool)
    for t in here.tolist():
        near = here[[k for _, k, _ in tree.find_range(center[t], 4 * FINE * height)]]
        near = near[n[near] @ n[t] > 0.3]            # not the inside of the mouth behind the lips
        around = (w.paint[near, :3] * area[near, None]).sum(axis=0) / max(area[near].sum(), 1e-20)
        different[t] = np.abs(w.paint[t, :3] - around).max() > 0.12
    # Joined across edges, and only where the colour goes on: a mouth line touches the pink inside of the mouth.
    piece = np.arange(len(w.tri))

    def root(t):
        while piece[t] != t:
            piece[t] = piece[piece[t]]
            t = piece[t]
        return t

    edges = {}
    for t in np.flatnonzero(different).tolist():
        p = w.tri[t].tolist()
        for i in range(3):
            edges.setdefault((min(p[i], p[i - 1]), max(p[i], p[i - 1])), []).append(t)
    for sharing in edges.values():
        for other in sharing[1:]:
            if np.abs(w.paint[sharing[0], :3] - w.paint[other, :3]).max() < 0.1:
                piece[root(other)] = root(sharing[0])
    groups = {}
    for t in np.flatnonzero(different).tolist():
        groups.setdefault(root(t), []).append(t)
    found = []
    for tris in groups.values():
        points = np.unique(w.tri[tris])
        length = float(np.linalg.norm(np.ptp(w.world[points], axis=0)))
        if length > FINE * height / 2 and area[tris].sum() / length < FINE * height:
            found.append((float(area[tris].sum()) / length, length, tris))
    return found


def straighten(tris, poses, limit, faces, around, fixed):
    """Takes points out of one thin piece, along its own outline, as long as neither the outline nor any mouth shape
    moves by more than the limit. Left to Blender it would lose its thickness instead: that moves the surface less."""
    tris = [t for t in tris if t in faces]           # a neighbouring piece may have used some up
    sides = {}
    for t in tris:
        p = faces[t][0]
        for i in range(3):
            sides.setdefault(frozenset((p[i], p[i - 1])), []).append(t)
    gone = {e: [] for e, t in sides.items() if len(t) == 1}       # the outline, and the points already taken out of it
    points = {p for t in tris for p in faces[t][0]}

    def off_line(hidden, a, b):
        d = poses[:, b] - poses[:, a]
        q = poses[:, hidden] - poses[:, a][:, None]
        t = np.clip(np.einsum("sij,sj->si", q, d) / np.maximum(np.einsum("sj,sj->s", d, d), 1e-20)[:, None], 0, 1)
        return float(np.linalg.norm(q - t[..., None] * d[:, None], axis=2).max())

    def fits(v, u):
        """What the triangles around v become when v moves onto u, or None when that would fold or tear something."""
        ring = [t for t in around[v] if t in faces]
        shared = [t for t in ring if u in faces[t][0]]
        linked = lambda x: {p for t in around[x] if t in faces for p in faces[t][0]} - {x}
        if len(shared) != 2 or len(linked(u) & linked(v)) != 2:
            return None
        # Along a texture seam each side has its own Unity vertices; the triangles on either side say which goes where.
        to = {}
        for t in shared:
            p, c = faces[t]
            if to.setdefault(c[p.index(v)], c[p.index(u)]) != c[p.index(u)]:
                return None
        if any(faces[t][1][faces[t][0].index(v)] not in to for t in ring):
            return None                              # a seam crosses the way
        new = {}
        for t in ring:
            if t in shared:
                continue
            p, c = faces[t]
            k = p.index(v)
            q = p[:k] + (u,) + p[k + 1:]
            for pose in poses[:: max(1, len(poses) // 4)]:
                before = np.cross(pose[p[1]] - pose[p[0]], pose[p[2]] - pose[p[0]])
                after = np.cross(pose[q[1]] - pose[q[0]], pose[q[2]] - pose[q[0]])
                if before @ after <= 0.5 * np.linalg.norm(before) * np.linalg.norm(after):
                    return None
            new[t] = (q, c[:k] + (to[c[k]],) + c[k + 1:])
        return shared, new

    while True:
        beside = {}
        for e in gone:
            for p in e:
                beside.setdefault(p, []).append(next(iter(e - {p})))
        options = []
        for v in points - fixed:
            ends = beside.get(v)
            if ends is None:                         # not on the outline: onto its nearest neighbour
                near = {p for t in around[v] if t in faces for p in faces[t][0]} - {v}
                if near:
                    u = min(near, key=lambda p: float(np.linalg.norm(poses[0, p] - poses[0, v])))
                    options.append((0.5 * float(np.linalg.norm(poses[:, u] - poses[:, v], axis=1).max()), v, u, None))
            elif len(ends) == 2 and ends[0] != ends[1]:
                hidden = [v] + gone[frozenset((v, ends[0]))] + gone[frozenset((v, ends[1]))]
                error = off_line(hidden, *ends)
                for u in ends:
                    options.append((error, v, u, (ends, hidden)))
        touched = set()
        for error, v, u, line in sorted(options, key=lambda o: o[:3]):
            if error > limit:
                break
            if v in touched or u in touched or line and (line[0][0] in touched or line[0][1] in touched):
                continue
            if line and frozenset(line[0]) in gone:
                continue                             # the last triangle of a tip
            change = fits(v, u)
            if change is None:
                continue
            touched |= {v, u} | {p for t in around[v] if t in faces for p in faces[t][0]}
            for t in change[0]:
                del faces[t]
            faces.update(change[1])
            around[u] = [t for t in set(around[u]) | set(change[1]) if t in faces]
            around[v] = []
            points.discard(v)
            if line:
                (a, b), hidden = line
                del gone[frozenset((v, a))], gone[frozenset((v, b))]
                gone[frozenset((a, b))] = hidden
        if not touched:
            return points


def keep_lines(w, height):
    """Straightens the thin lines of a face and marks their points to stay. Returns the mesh to go on with."""
    w.lines = np.zeros(0, "i8")
    # Only the mesh that talks or blinks: hair hangs on the head too, but its colours are no marks.
    face = any(VISEME.search(f.get("shape", "")) or BLINK.search(f.get("shape", "")) for f in w.info.get("shapeFrames", []))
    if w.paint is None or not face or len(w.tri) == 0:
        return w
    s = w.source
    pieces = thin_pieces(w, height)
    if not pieces:
        return w
    poses, moves = [w.pos.astype("f8")], np.zeros(len(w.pos), bool)
    for i in talking(w)[:16]:
        index, dpos, _ = s.shapes[i]
        d = np.zeros((len(s.pos), 3))
        d[index] = dpos
        poses.append(w.pos + d[w.vertex])
        moves |= np.linalg.norm(d[w.vertex], axis=1) > 1e-3 * float(np.ptp(w.pos, axis=0).max())
    poses = np.stack(poses)

    mouth = [moves[np.unique(w.tri[tris])].mean() > 0.5 for _, _, tris in pieces]
    line = max((len(p[2]) for p, m in zip(pieces, mouth) if m), default=0)

    centers = [w.world[np.unique(w.tri[tris])] for _, _, tris in pieces]
    lips = [c for c, m, p in zip(centers, mouth, pieces) if m and len(p[2]) >= line * 0.2]
    lips = segments_tree(np.concatenate(lips).tolist()) if lips else None

    def order(k):
        """The mouth line first, then small marks (the nose), then the rest: bits inside the mouth, eyes and brows."""
        thickness, length, tris = pieces[k]
        if mouth[k]:
            return 0 if len(tris) >= line * 0.2 else 2, -len(tris)
        if length < 5 * FINE * height:               # the nose before the many slivers around the eyes
            return 1, lips.find(centers[k].mean(axis=0).tolist())[2] if lips else thickness
        return 2, thickness

    faces = {t: (tuple(p), tuple(c)) for t, (p, c) in enumerate(zip(w.tri.tolist(), w.corner.tolist()))}
    around = [[] for _ in range(len(w.pos))]
    for t, (p, _) in faces.items():
        for x in p:
            around[x].append(t)
    kept, held = set(), [0, 0, 0]
    spots = segments_tree(w.pos.tolist())
    for k in sorted(range(len(pieces)), key=order):
        kind = order(k)[0]
        points = straighten(pieces[k][2], poses, LINE_ERROR * height / w.scale, faces, around, kept)
        if kind == 0:
            # The skin right beside the line too: it would cut across the corners of the open mouth.
            points = points | {p for v in points for t in around[v] if t in faces for p in faces[t][0]}
        if kind == 1:
            # A mark can lie on the skin as a piece of its own. The skin right around it stays too, or it would cover it.
            near = {i for p in points for _, i, _ in spots.find_range(w.pos[p].tolist(), SPECK * height / w.scale)}
            points = points | {i for i in near if any(t in faces for t in around[i])}
        if len(kept | points) <= FINE_POINTS:
            held[kind] += len(points - kept)
            kept |= points
    log(f"{w.info['name']}: thin lines on the face kept with {held[0]} points at the mouth, {held[1]} for small marks, {held[2]} elsewhere")
    if not kept:
        return w
    # Back to Unity's own vertices, and through the normal preparation once more.
    left = sorted(faces)
    unity = {c for t in left for p, c in zip(*faces[t]) if p in kept}
    slim = copy.copy(s)
    whole = np.flatnonzero(w.good)[left]
    slim.tris = np.array([faces[t][1] for t in left], s.tris.dtype)
    slim.material, slim.paint = s.material[whole], s.paint[whole]
    n = prepare(w.info, slim)
    n.triangles = w.triangles
    flag = np.zeros(len(s.pos), bool)
    flag[list(unity)] = True
    n.lines = np.unique(n.tri[flag[n.corner]])
    return n


def importance_of(w, detail_bones, height):
    """1 where cuts show most: hands, and skin that moves with blend shapes (mouth, eyes)."""
    s, n = w.source, len(w.source.pos)
    value = np.zeros(n, "f4")
    w.peaks = np.zeros(0, "i8")
    if s.bone_index is not None and len(detail_bones):
        value = np.maximum(value, (np.isin(s.bone_index, detail_bones) * s.bone_weight).sum(axis=1))
        w.skin = bool((value > 0.5).any())           # the mesh with the hands is the body (or gloves, which are as close)
    if len(s.shapes) >= 8:
        # Only on the head: many bodies have dozens of shapes that thin them under clothes, which nobody looks at.
        face = 1.0
        if s.bone_index is not None and w.info.get("faceBones") is not None:
            face = (np.isin(s.bone_index, w.info["faceBones"]) * s.bone_weight).sum(axis=1)
        # How many blend shapes move a vertex: the mouth and eyelids are in dozens, a body slider moves in one or two.
        moved = np.zeros(n, "f4")
        limit = float(np.ptp(s.pos, axis=0).max()) * 1e-3
        for index, dpos, _ in s.shapes:
            moved[index[np.linalg.norm(dpos, axis=1) > limit]] += 1
        value = np.maximum(value, np.clip(moved / 6.0, 0, 1) * face)
        face = np.broadcast_to(face, n)
        w.peaks = np.unique(np.r_[peaks_of(w, limit, face), lids_of(w, face, height), w.lines])
    value = value[w.vertex]
    w.bonus = 1.0 + 1.5 * float(value[w.tri].mean())       # a face or a hand gets a bigger share of the limit than a sleeve
    value[w.seams] = 1.0     # edges of trims, eyes and other textures: they show when they move
    return value


def lids_of(w, face, height):
    """Points along the two edges that meet when the eyes close: the lowest of what comes down (lashes, often a piece of
    their own in front of the skin) and the highest of the skin below. Without them the white of the eye shows."""
    s, shapes = w.source, []
    unit = w.scale / height
    on_face = face[w.vertex] > 0.5
    for i, frame in enumerate(w.info.get("shapeFrames", [])):
        index, dpos, _ = s.shapes[i]
        if len(index) and BLINK.search(frame.get("shape", "")):
            d = np.zeros((len(s.pos), 3), "f8")
            d[index] = dpos
            d = d[w.vertex] * on_face[:, None]
            far = np.linalg.norm(d, axis=1) * unit
            if far.max() > 0.002:
                shapes.append((d, far, far > 0.3 * far.max()))
    held, seen = [], np.zeros(len(w.pos), bool)
    normal = s.normal[w.vertex] if s.normal is not None else None
    for d, far, moves in sorted(shapes, key=lambda x: -int(x[2].sum())):
        if normal is None or seen[moves].mean() > 0.5:
            continue                                 # the same eyes again, such as a wink after a blink
        seen |= moves
        down = d[moves].sum(axis=0)
        down /= max(np.linalg.norm(down), 1e-12)
        front = normal[moves].sum(axis=0)
        front -= down * (front @ down)
        front /= max(np.linalg.norm(front), 1e-12)
        side = np.cross(down, front)
        closed = (w.pos + d) * unit
        column, low, near = np.floor(closed @ side / LID_STEP), closed @ down, closed @ front
        still = on_face & (far < 0.1 * far.max())
        for c in np.unique(column[moves]).tolist():
            here = np.abs(column - c) < 0.5
            lid = np.flatnonzero(here & moves)
            edge = int(lid[(low + 0.5 * near)[lid].argmax()])            # low, and in front where it rolls inward
            held.append(edge)
            skin = np.flatnonzero(here & still & (low > low[edge] - 0.002) & (low < low[edge] + 0.004) & (np.abs(near - near[edge]) < 0.01))
            if len(skin):
                skin = skin[near[skin] > near[skin].max() - 0.0012]          # not the eye behind it
                held.append(int(skin[(low - 0.5 * near)[skin].argmin()]))
    held = np.unique(np.array(held, "i8"))
    if len(held):
        log(f"{w.info['name']}: {len(held)} points held where the eyelids meet")
    return held


def peaks_of(w, limit, face):
    """The points each blend shape of the face moves furthest (lip middle, mouth corners, eyelid). They decide how far
    a mouth opens, and there are only a few, so they are cheap to keep."""
    s, found = w.source, []
    apart = 0.02 * float(np.ptp(w.pos, axis=0).max())
    for turn in range(3):                    # first the furthest point of every shape, then the second, and so on
        for index, dpos, _ in s.shapes:
            far = np.zeros(len(s.pos), "f4")
            far[index] = np.linalg.norm(dpos, axis=1)
            far = (far * (face > 0.5))[w.vertex]
            top = float(far.max())
            if top <= limit:
                continue
            for _ in range(turn):
                far[np.linalg.norm(w.pos - w.pos[int(far.argmax())], axis=1) < apart] = 0
            best = int(far.argmax())
            if far[best] < 0.9 * top or (found and np.linalg.norm(w.pos[found] - w.pos[best], axis=1).min() < apart * 0.25):
                continue
            found.append(best)
            if len(found) >= PEAKS:
                return np.array(found)
    return np.array(found, "i8")


def build(w, importance):
    s = w.source
    me = bpy.data.meshes.new("work")
    me.from_pydata(w.pos.tolist(), [], w.tri.tolist())
    me.polygons.foreach_set("material_index", w.material.astype("i4"))
    me.attributes.new("chart", "INT", "FACE").data.foreach_set("value", w.chart.astype("i4"))
    corner = w.corner.ravel()
    for i in range(int(w.material.max()) + 1):
        me.materials.append(None)
    for i, uv in enumerate(s.uvs):
        # Real UV maps, so Blender keeps seams in place while it collapses edges.
        layer = me.attributes.new(f"uv{i}", "FLOAT2", "CORNER")
        layer.data.foreach_set("vector", uv[corner, :2].ravel())
        if w.info["uvChannels"][i]["size"] > 2:
            layer = me.attributes.new(f"uvx{i}", "FLOAT2", "CORNER")
            layer.data.foreach_set("vector", uv[corner, 2:].ravel())
    if s.color is not None:
        me.attributes.new("tint", "FLOAT_COLOR", "CORNER").data.foreach_set("color", s.color[corner].ravel())
    if s.normal is not None:
        n4 = np.c_[s.normal[corner], np.ones(len(corner))].astype("f4")
        me.attributes.new("facing", "FLOAT_COLOR", "CORNER").data.foreach_set("color", n4.ravel())
    ob = bpy.data.objects.new("work", me)
    bpy.context.scene.collection.objects.link(ob)

    w.bones = np.unique(s.bone_index[w.vertex][s.bone_weight[w.vertex] > 0]) if s.bone_index is not None else np.zeros(0, "i4")
    for b in w.bones:
        ob.vertex_groups.new(name=str(int(b)))
    ob.vertex_groups.new(name=IMPORTANCE)
    ob.vertex_groups.new(name=IMPORTANCE + "_seams")
    slot = {int(b): i for i, b in enumerate(w.bones)}
    bm = bmesh.new()
    bm.from_mesh(me)
    deform = bm.verts.layers.deform.verify()
    bi = s.bone_index[w.vertex].tolist() if s.bone_index is not None else None
    bw = s.bone_weight[w.vertex].tolist() if s.bone_index is not None else None
    seam = np.zeros(len(w.pos), bool)
    seam[w.seams] = True
    w.seam_share = float(seam.mean())
    peak = np.zeros(len(w.pos), bool)
    peak[w.peaks] = True
    for i, v in enumerate(bm.verts):
        d = v[deform]
        if bi is not None:
            for b, x in zip(bi[i], bw[i]):
                if x > 0:
                    d[slot[b]] = d.get(slot[b], 0.0) + x
        # Never a full 1: Blender takes that as "don't touch", however low the factor is.
        d[len(w.bones)] = d[len(w.bones) + 1] = 0.95 * float(importance[i])
        if seam[i]:
            d[len(w.bones) + 1] = 1.0       # the second group does hold the texture edges fast
        if peak[i]:
            d[len(w.bones)] = d[len(w.bones) + 1] = 1.0
    bm.to_mesh(me)
    bm.free()

    w.keys = [i for i, shape in enumerate(s.shapes) if len(shape[0])]
    if w.keys:
        ob.shape_key_add(name="Basis", from_mix=False)
        for i in w.keys:
            index, dpos, _ = s.shapes[i]
            d = np.zeros_like(s.pos)
            d[index] = dpos
            ob.shape_key_add(name=str(i), from_mix=False).data.foreach_set("co", (w.pos + d[w.vertex]).ravel())
        ob.active_shape_key_index = 0
    w.object = ob
    w.detail = importance > 0.5
    w.importance = importance
    return w


def get(data, prop, count, width, dtype="f4"):
    a = np.empty(count * width, dtype)
    data.foreach_get(prop, a)
    return a.reshape(-1, width) if width > 1 else a


def collapse(w, ratio, factor, hold_seams=False):
    """A reduced copy of the prepared mesh."""
    # Blender takes the ratio over the selected part only; ask for more there so the whole mesh ends at the ratio.
    ratio = min(1.0, max(0.01, 1 - (1 - ratio) / max(w.free_share, 1e-6)))
    ob = w.object.copy()
    ob.data = w.object.data.copy()
    bpy.context.scene.collection.objects.link(ob)
    bpy.context.view_layer.objects.active = ob
    ob.vertex_groups.active_index = len(w.bones) + (1 if hold_seams else 0)
    for other in bpy.context.selected_objects:
        other.select_set(False)
    ob.select_set(True)
    bpy.context.tool_settings.mesh_select_mode = (True, False, False)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.decimate(ratio=ratio, use_vertex_group=factor > 0, vertex_group_factor=factor, invert_vertex_group=True)
    bpy.ops.object.mode_set(mode="OBJECT")
    ob.data.calc_loop_triangles()
    return ob


def discard(ob):
    me = ob.data
    bpy.data.objects.remove(ob)
    bpy.data.meshes.remove(me)


def select_free(w):
    """Leaves everything within one edge of a locked or frozen point out of the reduction: such a point can't move."""
    keep = (w.locked | w.frozen | w.small)[w.tri].any(axis=1)
    fixed = np.zeros(len(w.pos), bool)
    fixed[w.tri[keep].ravel()] = True
    me = w.object.data
    edges = get(me.edges, "vertices", len(me.edges), 2, "i4")
    me.vertices.foreach_set("select", ~fixed)
    me.edges.foreach_set("select", ~fixed[edges].any(axis=1))
    free = ~fixed[w.tri].any(axis=1)
    me.polygons.foreach_set("select", free)
    w.free_share = float(free.mean())


def triangles(ob):
    return len(ob.data.loop_triangles)


def detail_share(w, ob):
    group = len(w.bones)
    left = sum(1 for v in ob.data.vertices for g in v.groups if g.group == group and g.weight > 0.5)
    return left / max(1, int(w.detail.sum()))


def reduce_to(w, ratio):
    """Reduces to a share of the triangles; faces and hands keep a bigger share than the rest."""
    # Holding every texture edge fast gives the cleanest trims, when there is room for it.
    if 0 < w.seam_share < ratio * 0.7:
        ob = search(w, ratio, True)
        if triangles(ob) <= ratio * 1.03 * len(w.tri):
            return ob
        discard(ob)
    return search(w, ratio, False)


def search(w, ratio, hold_seams):
    part = float(w.detail.mean())
    if not 0.002 < part < 0.9:
        return collapse(w, ratio, 1e-7 if len(w.peaks) else 0.0)      # next to nothing, but the peaks stay put
    # The rest still keeps at least half its share, so the more of a mesh is detail, the less extra it can have.
    want = min(1.0, ratio * min(DETAIL_KEEP, (1 - 0.5 * (1 - part)) / part))
    low, high, best, best_miss = -7.0, 1.0, None, None
    for _ in range(6):
        middle = (low + high) / 2
        ob = collapse(w, ratio, 10.0 ** middle, hold_seams)
        share = detail_share(w, ob)
        # Too much protection can stop Blender before it gets to the ratio; the ratio matters more than the detail.
        over = max(0.0, triangles(ob) / len(w.tri) - ratio * 1.03)
        miss = abs(share - want) + 10 * over
        if best is None or miss < best_miss:
            if best is not None:
                discard(best)
            best, best_miss = ob, miss
        else:
            discard(ob)
        if miss < 0.04:
            break
        if share < want and not over:
            low = middle
        else:
            high = middle
    return best


# ---------------------------------------------------------------- checks

def reduced_arrays(ob):
    me = ob.data
    pos = get(me.vertices, "co", len(me.vertices), 3)
    tri = get(me.loop_triangles, "vertices", len(me.loop_triangles), 3, "i4")
    return pos, tri


def segments_tree(points):
    from mathutils.kdtree import KDTree
    k = KDTree(len(points))
    for i, p in enumerate(points):
        k.insert(p, i)
    k.balance()
    return k


def island_tree(w, island):
    """The original surface of one UV island, and which triangles it has. Made once per mesh."""
    if not w.trees:
        order = np.argsort(w.island, kind="stable")
        w.trees = {i: [faces, None] for i, faces in
                   enumerate(np.split(order, np.searchsorted(w.island[order], np.arange(1, w.island.max() + 1))))}
    entry = w.trees[island]
    if entry[1] is None:
        entry[1] = tree_of(w.pos, w.tri[entry[0]])
    return entry


def tree_of(pos, tri):
    points, local = np.unique(tri, return_inverse=True)
    return BVHTree.FromPolygons(pos[points].tolist(), local.reshape(-1, 3).tolist())


def distances(tree, points):
    return np.array([tree.find_nearest(Vector(p))[3] or 0.0 for p in points.tolist()])


def check_mouth(w, ob, tri, island, unit, slack, bad):
    """The same comparison with the mouth open: skin may not reach across a corner of it, and lips may not lag behind."""
    limit = 1e-3 * float(np.ptp(w.pos, axis=0).max())
    rest = get(ob.data.vertices, "co", len(ob.data.vertices), 3)
    wrong = False
    for i in talking(w)[:5]:
        if i not in w.posed:
            index, dpos, _ = w.source.shapes[i]
            d = np.zeros((len(w.source.pos), 3), "f4")
            d[index] = dpos
            w.posed[i] = (w.pos + d[w.vertex], np.linalg.norm(d[w.vertex], axis=1) > limit, {})
        old, moves, trees = w.posed[i]
        now = get(ob.data.shape_keys.key_blocks[str(i)].data, "co", len(rest), 3)
        moving = (np.linalg.norm(now - rest, axis=1) > limit)[tri].any(axis=1)
        for k in np.unique(np.r_[island[moving], w.island[moves[w.tri].any(axis=1)]]).tolist():
            old_faces = island_tree(w, k)[0]
            mine = np.flatnonzero(island == k)
            if len(mine) == 0:
                continue                             # a speck that was allowed to go
            if k not in trees:
                trees[k] = tree_of(old, w.tri[old_faces])
            t = mine[moving[mine]]
            if len(t):
                spots = np.concatenate([now[tri[t]].mean(axis=1), now[tri[t][:, :2]].mean(axis=1), now[tri[t][:, 1:]].mean(axis=1), now[tri[t][:, ::2]].mean(axis=1)])
                for p in spots.tolist():
                    _, _, face, gap = trees[k].find_nearest(Vector(p))
                    if gap * unit > MOUTH_GAP * slack:
                        bad[w.tri[old_faces[face]]] = wrong = True
            points = np.unique(w.tri[old_faces])
            points = points[moves[points]]
            if len(points):
                far = distances(tree_of(now, tri[mine]), old[points]) * unit > MOUTH_GAP * slack
                bad[points[far]] = True
                wrong |= bool(far.any())
    return wrong


def check_shading(w, ob, pos, tri, island, unit, bad):
    """A flat strand can become one large triangle whose corners all face sideways: the surface hardly moves, but it turns
    into a dark streak. Small triangles are left alone; nobody sees which way they face."""
    me = ob.data
    if w.source.normal is None or "facing" not in me.attributes:
        return False
    a, b, c = (pos[tri[:, k]] for k in range(3))
    big = np.flatnonzero(np.linalg.norm(np.cross(b - a, c - a), axis=1) / 2 * unit * unit > SHADE_AREA)
    if len(big) == 0:
        return False
    loops = get(me.loop_triangles, "loops", len(tri), 3, "i4")
    facing = get(me.attributes["facing"].data, "color", len(me.loops), 4)[:, :3]
    spots = np.array([[4, 1, 1], [1, 4, 1], [1, 1, 4], [2, 2, 2], [3, 3, 0.5], [0.5, 3, 3], [3, 0.5, 3]])
    spots /= spots.sum(axis=1, keepdims=True)
    limit, wrong = np.cos(np.radians(SHADE_TURN)), False
    for t in big.tolist():
        old_faces, old_tree = island_tree(w, int(island[t]))
        now = spots @ facing[loops[t]]
        flat = np.cross(b[t] - a[t], c[t] - a[t])
        faces, same = [], []
        for p, n in zip((spots @ pos[tri[t]]).tolist(), now):
            # A strand has a back too, a few millimetres away: the side that looks the same way is the one to compare with.
            near = [hit[2] for hit in old_tree.find_nearest_range(Vector(p), 2 * WORST_GAP / unit)] or [old_tree.find_nearest(Vector(p))[2]]
            corners = w.tri[old_faces[near]]
            sides = np.cross(w.pos[corners[:, 1]] - w.pos[corners[:, 0]], w.pos[corners[:, 2]] - w.pos[corners[:, 0]]) @ flat > 0
            far = np.linalg.norm(w.pos[corners].mean(axis=1) - p, axis=1) + np.where(sides, 0, 1e6)
            faces.append(old_faces[near[int(far.argmin())]])
            was = w.source.normal[w.corner[faces[-1]]].mean(axis=0)
            same.append(n @ was / max(np.linalg.norm(n) * np.linalg.norm(was), 1e-12))
        off = np.array(same) < limit
        if off.mean() > 0.4:
            bad[w.tri[np.array(faces)[off]].ravel()] = wrong = True
    return wrong


def check(w, ob, height, slack):
    """Compares a reduced mesh with its original. Returns the original points where it went wrong, the largest gap
    (a share of the avatar's height) and what the trouble was."""
    pos, tri = reduced_arrays(ob)
    unit = w.scale / height
    bad = np.zeros(len(w.pos), bool)
    why = {}
    if len(tri) == 0:
        bad[:] = True
        return bad, 1.0, "nothing left"
    me = ob.data
    faces = get(me.loop_triangles, "polygon_index", len(tri), 1, "i4")
    island = w.island_of_chart[get(me.attributes["chart"].data, "value", len(me.polygons), 1, "i4")[faces]]
    order = np.argsort(island, kind="stable")
    starts = np.searchsorted(island[order], np.arange(w.island.max() + 2))
    middle = pos[tri].mean(axis=1)
    old_middle = w.pos[w.tri].mean(axis=1)
    whole = w.trees[-1][1] if w.trees else None
    worst = 0.0
    if whole is None:
        island_tree(w, 0)
        whole = tree_of(w.pos, w.tri)
        w.trees[-1] = [None, whole]
    for i in range(int(w.island.max()) + 1):
        old_faces, old_tree = island_tree(w, i)
        points = np.unique(w.tri[old_faces])
        size = float(np.linalg.norm(np.ptp(w.pos[points], axis=0))) * unit
        new_faces = order[starts[i]:starts[i + 1]]
        if len(new_faces) == 0:
            if size > SPECK:
                bad[points] = True
                why["a piece vanished"] = why.get("a piece vanished", 0) + 1
            continue
        # Small pieces (buttons, bows) are held to their own size.
        allowed = min(WORST_GAP * slack, max(SPECK, size * 0.12 * min(slack, 1.2)))
        new_tree = tree_of(pos, tri[new_faces])
        gap = distances(new_tree, w.pos[points]) * unit
        gap_middle = distances(new_tree, old_middle[old_faces]) * unit
        worst = max(worst, float(gap.max()), float(gap_middle.max()))
        far, far_middle = gap > allowed, gap_middle > allowed
        if far.any() or far_middle.any():
            bad[points[far]] = True
            bad[w.tri[old_faces[far_middle]].ravel()] = True
            why["part of the surface moved"] = why.get("part of the surface moved", 0) + 1
        # The other way round: new surface where this piece of texture never was.
        # Sideways only: a flatter curve is not a slide, so what the point is away from the whole surface is taken off.
        away = distances(old_tree, middle[new_faces]) * unit
        slid = np.where(away > WORST_SLIDE * slack)[0]
        slid = slid[away[slid] - distances(whole, middle[new_faces[slid]]) * unit > WORST_SLIDE * slack]
        if len(slid):
            for p in middle[new_faces[slid]].tolist():
                bad[w.tri[old_faces[old_tree.find_nearest(Vector(p))[2]]]] = True
            why["a texture edge slid"] = why.get("a texture edge slid", 0) + 1

    if w.hair and check_shading(w, ob, pos, tri, island, unit, bad):
        why["the light changed"] = 1
    if me.shape_keys and talking(w) and check_mouth(w, ob, tri, island, unit, slack, bad):
        why["the open mouth changed"] = 1

    # An open edge away from every original open edge is a hole. No slack here.
    edges = boundary_points(tri)
    if len(edges):
        spots = pos[edges].mean(axis=1)
        length = np.linalg.norm(pos[edges[:, 0]] - pos[edges[:, 1]], axis=1) * unit
        if len(w.open_edges):
            a, b = w.pos[w.open_edges[:, 0]], w.pos[w.open_edges[:, 1]]
            old = segments_tree(np.concatenate([a, (a + b) / 2, b]).tolist())
            holes = np.array([old.find(p)[2] for p in spots.tolist()]) * unit > WORST_GAP + length / 2
        else:
            holes = np.ones(len(edges), bool)
        if holes.any():
            points = segments_tree(w.pos.tolist())
            for p in spots[holes].tolist():
                bad[points.find(p)[1]] = True
            why["a new open edge"] = int(holes.sum())
    return bad, worst, ", ".join(why)


# ---------------------------------------------------------------- back to Unity's layout

def extract(w, ob):
    s, me = w.source, ob.data
    pos, tri = reduced_arrays(ob)
    loops = get(me.loop_triangles, "loops", len(tri), 3, "i4").ravel()
    vertex = tri.ravel()
    faces = get(me.loop_triangles, "polygon_index", len(tri), 1, "i4")
    material = get(me.polygons, "material_index", len(me.polygons), 1, "i4")[faces]
    chart = np.repeat(get(me.attributes["chart"].data, "value", len(me.polygons), 1, "i4")[faces], 3)
    count = len(me.loops)

    parts, uvs = [np.c_[vertex, chart].astype("i8")], []
    for i in range(len(s.uvs)):
        uv = get(me.attributes[f"uv{i}"].data, "vector", count, 2)
        rest = get(me.attributes[f"uvx{i}"].data, "vector", count, 2) if f"uvx{i}" in me.attributes else np.zeros_like(uv)
        uv = np.c_[uv, rest][loops]
        uvs.append(uv)
        parts.append(np.round(uv * 16384).astype("i8"))
    color = normal = None
    if s.color is not None:
        color = get(me.attributes["tint"].data, "color", count, 4)[loops]
        parts.append(np.round(color * 128).astype("i8"))
    if s.normal is not None:
        normal = get(me.attributes["facing"].data, "color", count, 4)[loops][:, :3]
        length = np.linalg.norm(normal, axis=1, keepdims=True)
        face = np.cross(pos[tri[:, 1]] - pos[tri[:, 0]], pos[tri[:, 2]] - pos[tri[:, 0]])
        face = np.repeat(face / np.maximum(np.linalg.norm(face, axis=1, keepdims=True), 1e-20), 3, axis=0)
        normal = np.where(length > 0.1, normal / np.maximum(length, 1e-9), face)
        parts.append(np.round(normal * 24).astype("i8"))
    key = rows(np.concatenate(parts, axis=1))
    _, first = np.unique(key, return_index=True)

    out = Surface()
    point = vertex[first]
    out.pos = pos[point]
    out.tris = key.reshape(-1, 3)
    out.chart = chart[first]
    out.material = material
    out.uvs = [uv[first] for uv in uvs]
    out.color = color[first] if color is not None else None
    out.normal = normal[first] if normal is not None else None
    out.bone_index = out.bone_weight = None
    if s.bone_index is not None:
        bone, weight = np.zeros((len(pos), 4), "i4"), np.zeros((len(pos), 4), "f4")
        groups = len(w.bones)
        for v in me.vertices:
            top = sorted(((g.weight, g.group) for g in v.groups if g.group < groups and g.weight > 1e-4), reverse=True)[:4]
            total = sum(x for x, _ in top)
            for i, (x, g) in enumerate(top):
                bone[v.index, i] = w.bones[g]
                weight[v.index, i] = x / total
        out.bone_index, out.bone_weight = bone[point], weight[point]

    # Blender blends UVs, normals and colours along the edge it collapses, but the new point need not lie on that
    # edge, so textures would slide on thin pieces (hair). Read them off the original surface at the new place.
    corners, bary, trusted = locate(w, out)
    blend = lambda values: np.einsum("ij,ijk->ik", bary, values[corners]).astype("f4")
    out.uvs = [np.where(trusted[:, None], blend(uv), old) for uv, old in zip(s.uvs, out.uvs)]
    if out.color is not None:
        out.color = np.where(trusted[:, None], blend(s.color), out.color)
    if out.normal is not None:
        n = blend(s.normal)
        length = np.linalg.norm(n, axis=1, keepdims=True)
        out.normal = np.where(trusted[:, None] & (length > 0.1), n / np.maximum(length, 1e-9), out.normal)
    needs_normals = [bool(len(dn)) and bool(np.abs(dn).max() > 1e-5) for _, _, dn in s.shapes]
    basis = pos
    out.shapes = []
    limit = float(np.ptp(w.pos, axis=0).max()) * 1e-6
    for i, (index, _, dn) in enumerate(s.shapes):
        if not len(index):
            out.shapes.append((np.zeros(0, "i4"), np.zeros((0, 3), "f4"), np.zeros((0, 3), "f4")))
            continue
        moved = get(me.shape_keys.key_blocks[str(i)].data, "co", len(pos), 3)
        d = (moved - basis)[point]
        turned = np.zeros_like(d)
        if needs_normals[i]:
            full = np.zeros_like(s.pos)
            full[index] = dn
            turned = blend(full)
        some = np.where((np.abs(d).max(axis=1) > limit) | (np.abs(turned).max(axis=1) > 1e-4))[0]
        out.shapes.append((some.astype("i4"), d[some], turned[some]))
    return out


def locate(w, out):
    """For each new vertex: the original triangle under it, where in that triangle it lies, and whether that is sure."""
    order = np.argsort(w.chart, kind="stable")
    starts = np.searchsorted(w.chart[order], np.arange(w.chart.max() + 2))
    size = float(np.ptp(w.pos, axis=0).max())
    uv = w.source.uvs[0][:, :2] if w.source.uvs else None
    normal = w.source.normal
    found = np.zeros(len(out.pos), "i8")
    for c in np.unique(out.chart):
        faces = order[starts[c]:starts[c + 1]]
        points, local = np.unique(w.tri[faces], return_inverse=True)
        tree = BVHTree.FromPolygons(w.pos[points].tolist(), local.reshape(-1, 3).tolist())
        for i in np.where(out.chart == c)[0]:
            p = Vector(out.pos[i].tolist())
            _, _, near, distance = tree.find_nearest(p)
            hits = [near]
            # Closed lips, a UV seam or a fold: several places are as near. Take the one Blender's own blend points to.
            if uv is not None or normal is not None:
                hits = [h[2] for h in tree.find_nearest_range(p, distance + size * 2e-5)] or hits
            if len(hits) > 1:
                hits = np.array(hits)
                k = w.corner[faces[hits]]
                miss = np.zeros(len(hits))
                if uv is not None:
                    miss += np.abs(uv[k].mean(axis=1) - out.uvs[0][i, :2]).max(axis=1)
                if normal is not None:
                    miss += normal[k].mean(axis=1) @ out.normal[i] < 0
                near = hits[int(miss.argmin())]
            found[i] = faces[near]
    a, b, c = (w.pos[w.tri[found, k]].astype("f8") for k in range(3))
    v0, v1, v2 = b - a, c - a, out.pos - a
    d00, d01, d11 = (np.einsum("ij,ij->i", x, y) for x, y in ((v0, v0), (v0, v1), (v1, v1)))
    d20, d21 = np.einsum("ij,ij->i", v2, v0), np.einsum("ij,ij->i", v2, v1)
    den = np.maximum(d00 * d11 - d01 * d01, 1e-30)
    v = (d11 * d20 - d01 * d21) / den
    u = (d00 * d21 - d01 * d20) / den
    bary = np.clip(np.c_[1 - v - u, v, u], 0, 1)
    bary /= np.maximum(bary.sum(axis=1, keepdims=True), 1e-12)
    corners = w.corner[found]
    trusted = np.ones(len(found), bool)
    if uv is not None:
        # A very different UV means the wrong side of a seam: keep what Blender had there.
        spread = max(float(np.ptp(uv, axis=0).max()), 1e-6)
        trusted = np.abs(np.einsum("ij,ijk->ik", bary, uv[corners]) - out.uvs[0][:, :2]).max(axis=1) < 0.25 * spread
    return corners, bary, trusted


# ---------------------------------------------------------------- the whole avatar

def lock_shared_edges(works, height):
    """Open edges of the avatar and clothes that touch another mesh's open edge must not move."""
    rims = []
    for i, w in enumerate(works):
        ids = np.unique(w.open_edges) if len(w.open_edges) else np.zeros(0, "i8")
        rims.append(ids)
    from mathutils.kdtree import KDTree
    total = sum(len(r) for r in rims)
    tree = KDTree(max(total, 1))
    owner = []
    for i, (w, ids) in enumerate(zip(works, rims)):
        for p in w.world[ids].tolist():
            tree.insert(p, len(owner))
            owner.append(i)
    tree.balance()
    for i, (w, ids) in enumerate(zip(works, rims)):
        if w.info["prop"]:
            continue
        for v, p in zip(ids.tolist(), w.world[ids].tolist()):
            if any(owner[j] != i for _, j, _ in tree.find_range(p, height * 4e-4)):
                w.locked[v] = True


def fair_share(w, works, target):
    main = [x for x in works if not x.info["prop"]]
    room = target - sum(x.triangles * PROP_FLOOR for x in works if x.info["prop"])
    return min(1.0, max(0.0, room) / max(1, sum(x.triangles * x.bonus for x in main)) * w.bonus)


def shares(works, target, floor_of):
    """The share of its triangles each mesh keeps: props are cut first, then avatar and clothes evenly."""
    share = {}
    for prop in (False, True):
        group = [w for w in works if w.info["prop"] == prop]
        other = sum(w.triangles * share.get(id(w), PROP_FLOOR) for w in works if w.info["prop"] != prop)
        room = target - other
        # A mesh's share is the common level times its bonus, never more than all of it.
        rate = (lambda w: 1.0) if prop else (lambda w: w.bonus)
        least = PROP_FLOOR if prop else 0.02          # also when there is no room left at all
        free, fixed = list(group), 0.0
        level = 1.0
        while free:
            level = (room - fixed) / max(1, sum(w.triangles * rate(w) for w in free))
            stuck = [w for w in free if floor_of(w) > level * rate(w)] or [w for w in free if level * rate(w) > 1.0]
            if not stuck:
                break
            for w in stuck:
                share[id(w)] = min(1.0, max(level * rate(w), floor_of(w), least))
                fixed += w.triangles * share[id(w)]
                free.remove(w)
        for w in free:
            share[id(w)] = min(1.0, max(level * rate(w), least))
    return share


def main(job_path):
    began = time.time()
    folder = os.path.dirname(os.path.abspath(job_path))
    with open(job_path, encoding="utf-8-sig") as f:
        job = json.load(f)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    height = max(float(job["height"]), 1e-3)
    target = int(job["targetTriangles"])
    log(f"Blender {bpy.app.version_string}: {len(job['meshes'])} mesh(es), at most {target:,} triangles")

    works = []
    for info in job["meshes"]:
        w = keep_lines(prepare(info, read_surface(info, folder)), height)
        works.append(w)
    lock_shared_edges(works, height)
    # On a pleated skirt or a tail this costs thousands of triangles for a difference nobody sees.
    for w in is_hair(works):
        w.hair = True
    lowest = {}
    for w in works:
        w.bonus, w.slack = 1.0, 1.0
        small = len(w.tri) <= MIN_TRIANGLES
        lowest[id(w)] = 1.0 if small else 0.0
        if not small:
            build(w, importance_of(w, w.info["detailBones"], height))

    # Held points take triangles from the rest of the face. Give them back, the more the tighter the limit is.
    for w in works:
        share = fair_share(w, works, target)
        if len(w.peaks) and share < 1:
            w.extra = HELD_COST * len(w.peaks) * (1 - share) / w.triangles / share
    for w in works:
        w.bonus *= 1 + w.extra
    results = {}
    for number, (slack, over, floor) in enumerate(ROUNDS):
        if number:
            log(f"{total:,} triangles is over the limit; allowing {slack:g}x the drift for {f'meshes that kept over {over:g}x their share' if over else 'every mesh'}"
                f", and no less than {floor:.0%} of a mesh's fair share")
        for w in works:
            level = PROP_FLOOR if w.info["prop"] else fair_share(w, works, target)
            if w.slack >= slack or not (over == 0 or results[id(w)]["ratio"] > level * over):
                continue                             # not the one that is in the way: it keeps the stricter checks
            w.slack = slack
            lowest[id(w)] = 1.0 if len(w.tri) <= MIN_TRIANGLES else 0.0
            old = results[id(w)]
            old["retry"] = old["ratio"] > old["asked"] * 1.05 + 0.002      # it had to keep more than its share
        # A face with held points keeps more of its share: below that the irises are the next to go.
        fair = {id(w): 0.0 if w.info["prop"] else (max(floor, FACE_FAIR) if w.extra and floor else floor) * fair_share(w, works, target) for w in works}
        total = share_out(works, target, lowest, fair, results, height)
        if total <= target:
            break
    tuck(works, results, height)

    report = {"blender": bpy.app.version_string, "triangles": 0, "meshes": []}
    for i, w in enumerate(works):
        r = results[id(w)]
        entry = {"id": w.info["id"], "changed": r["object"] is not None, "before": w.triangles, "after": r["triangles"],
                 "worstGap": round(r["gap"], 5), "note": r["note"], "output": "", "vertexCount": 0, "subMeshIndexCounts": []}
        if r["object"] is not None:
            out = extract(w, r["object"])
            entry["output"] = f"out_{i}.bin"
            entry["vertexCount"] = len(out.pos)
            entry["subMeshIndexCounts"] = write_surface(out, len(w.info["subMeshIndexCounts"]), os.path.join(folder, entry["output"]))
        report["triangles"] += r["triangles"]
        report["meshes"].append(entry)
        log(f"{w.info['name']}: {w.triangles:,} -> {r['triangles']:,} triangles, surface within {r['gap']:.2%} of avatar height"
            + (f" ({r['note']})" if r["note"] else ""))
    report["seconds"] = round(time.time() - began, 1)
    # Written last and moved into place: if it exists, the run finished.
    done = os.path.join(folder, "result.json")
    with open(done + ".part", "w", encoding="utf-8") as f:
        json.dump(report, f)
    os.replace(done + ".part", done)
    log(f"Done in {report['seconds']} s: {report['triangles']:,} triangles")


class Layer:
    """One mesh around one foot, before and after reducing."""

    def __init__(self, w, ob, bones, height):
        s = w.source
        self.w, self.ob, self.ok = w, ob, False
        on = (np.isin(s.bone_index, bones) * s.bone_weight).sum(axis=1)[w.vertex] > 0.5
        near = on[w.tri].any(axis=1)
        if on.sum() < 20 or not near.any():
            return
        # The mesh's own space -> the assembled avatar, for directions. Points go by their place on the surface instead:
        # body shapes that clothes set (a smaller foot in shoes) move each one differently.
        a = np.c_[w.pos[on], np.ones(on.sum())].astype("f8")
        self.fit = np.linalg.lstsq(a, w.world[on].astype("f8"), rcond=None)[0]
        size = np.linalg.svd(self.fit[:3], compute_uv=False) / w.scale
        if np.linalg.matrix_rank(a, tol=1e-6) < 4 or size.min() < 0.3 or size.max() > 3:
            log(f"{w.info['name']}: left out of the shoe check, its foot is bent too much")
            return
        tri = w.tri[near]
        n = np.cross(w.world[tri[:, 1]] - w.world[tri[:, 0]], w.world[tri[:, 2]] - w.world[tri[:, 0]])
        own = s.normal[w.corner[near]].mean(axis=1) @ np.linalg.inv(self.fit[:3]).T
        self.flip = -1.0 if np.einsum("ij,ij->i", n, own).sum() < 0 else 1.0
        self.before = BVHTree.FromPolygons(w.world.tolist(), tri.tolist())
        self.points = w.world[on]
        if ob is None:
            self.world, self.on, self.tri = w.world, np.flatnonzero(on), tri
        else:
            pos, tri = reduced_arrays(ob)
            groups = set(np.flatnonzero(np.isin(w.bones, bones)).tolist())
            weight = np.array([sum(g.weight for g in v.groups if g.group in groups) for v in ob.data.vertices])
            self.world, self.on = self.placed(pos, tri_near=near), np.flatnonzero(weight > 0.5)
            mask = weight > 0.5
            self.tri = tri[mask[tri].any(axis=1)]
        self.ok = len(self.tri) > 0
        self.renew()

    def placed(self, pos, tri_near):
        """Where reduced points are on the assembled avatar: carried along by the original surface they lie on."""
        w, tri = self.w, self.w.tri[tri_near]
        tree = BVHTree.FromPolygons(w.pos.tolist(), tri.tolist())
        world = pos @ self.fit[:3] + self.fit[3]
        reach = 2 * WORST_GAP / w.scale * float(np.ptp(w.world, axis=0).max())
        for i, p in enumerate(pos.tolist()):
            at, _, face, _ = tree.find_nearest(Vector(p), reach)
            if at is None:
                continue                             # not at this foot
            a, b, c = w.pos[tri[face]].astype("f8")
            e, f, g = b - a, c - a, np.array(at) - a
            ee, ef, ff, ge, gf = e @ e, e @ f, f @ f, g @ e, g @ f
            det = max(ee * ff - ef * ef, 1e-30)
            u, v = (ff * ge - ef * gf) / det, (ee * gf - ef * ge) / det
            here = w.world[tri[face]]
            world[i] = here[0] + u * (here[1] - here[0]) + v * (here[2] - here[0]) + (np.array(p) - np.array(at)) @ self.fit[:3]
        return world

    def renew(self):
        if self.ok:
            self.after = BVHTree.FromPolygons(self.world.tolist(), self.tri.tolist())

    def facing(self, p):
        return self.before.find_nearest(p)[1] * self.flip

    def depth(self, tree, p, facing, reach):
        """How far p is outside the nearest part of this mesh that faces the same way (a shoe's lining doesn't count)."""
        best = None
        for at, n, _, distance in tree.find_nearest_range(p, reach):
            n = n * self.flip
            if n.dot(facing) > 0.2 and (best is None or distance < best[2]):
                best = ((p - at).dot(n), n, distance)
        # Beside the edge of a shoe is not under it.
        return best if best and (best[2] < reach * 0.05 or abs(best[0]) > 0.7 * best[2]) else None


def tuck(works, results, height):
    """Feet in stockings in shoes: they are reduced separately, so a flatter shoe can end up behind the stocking. What
    was just under it is moved back under it, by a few millimetres at most. Only around the feet: elsewhere (collars,
    bows, hair) layers of one mesh lie so close together that moving some of them makes them cross."""
    reach, clear = UNDER * height, CLEAR * height
    for side in ("leftFoot", "rightFoot"):
        layers = []
        for w in works:
            bones = w.info.get(side)
            if bones and len(w.tri) and w.source.normal is not None and w.source.bone_index is not None:
                layer = Layer(w, results[id(w)]["object"], bones, height)
                if layer.ok:
                    layers.append(layer)

        def covered(inner, outer):
            points = inner.points[:: max(1, len(inner.points) // 400)].tolist()
            hits = [outer.depth(outer.before, p, inner.facing(p), reach) for p in map(Vector, points)]
            return sum(1 for h in hits if h and h[0] < 0) / len(points)

        share = {(id(a), id(b)): covered(a, b) for a in layers for b in layers if a is not b}
        # One way only: the shoe is over the stocking, never also the other way round.
        over = {id(a): [b for b in layers if b is not a and share[id(a), id(b)] > max(0.05, share[id(b), id(a)])] for a in layers}
        for inner in sorted(layers, key=lambda a: len(over[id(a)])):       # the shoe first, the skin last
            if inner.ob is None or not over[id(inner)]:
                continue
            w, ob, shift = inner.w, inner.ob, np.zeros_like(inner.world)
            held = {tuple(p) for p in np.round(w.pos[w.locked], 6).tolist()}
            for i in inner.on.tolist():
                if held and tuple(np.round(ob.data.vertices[i].co, 6).tolist()) in held:
                    continue
                p = Vector(inner.world[i])
                facing = inner.facing(p)
                for outer in over[id(inner)]:
                    was = outer.depth(outer.before, p, facing, reach)
                    if was is None or was[0] > clear * 0.35:
                        continue
                    now = outer.depth(outer.after, p, facing, reach * 1.5)
                    if now and clear + now[0] > np.linalg.norm(shift[i]):
                        shift[i] = now[1] * -min(clear + now[0], reach)
            moved = np.linalg.norm(shift, axis=1) > 0
            if not moved.any():
                continue
            inner.world = inner.world + shift
            inner.renew()
            local = (shift @ np.linalg.inv(inner.fit[:3])).astype("f4")
            me = ob.data
            for data in [me.vertices] + ([k.data for k in me.shape_keys.key_blocks] if me.shape_keys else []):
                co = get(data, "co", len(moved), 3)
                data.foreach_set("co", (co + local).ravel())
            me.update()
            log(f"{w.info['name']}: {int(moved.sum()):,} points kept under {', '.join(b.w.info['name'] for b in over[id(inner)])} ({side})")


def share_out(works, target, lowest, fair, results, height):
    """Reduces every mesh to its share of the limit, moving triangles between meshes until the total fits."""
    goal = target * 0.995
    for _ in range(8):
        share = shares(works, goal, lambda w: max(lowest[id(w)], fair[id(w)]))
        changed = limited = False
        for w in works:
            ratio = share[id(w)]
            old = results.get(id(w))
            if old and not old["retry"] and min(abs(old["ratio"] - ratio), abs(old["asked"] - ratio)) < 0.001:
                continue
            new = settle(w, ratio, height, w.slack)
            if old and ratio <= old["ratio"] <= new["ratio"]:
                old, new = new, old                  # trying again only made it bigger
            else:
                changed = True
            if old and old["object"] is not None:
                discard(old["object"])
            results[id(w)] = new
            new["asked"], new["retry"] = ratio, False
            if results[id(w)]["ratio"] > ratio * 1.05 + 0.002:
                lowest[id(w)] = results[id(w)]["ratio"]      # its checks don't allow less
                limited = True
        total = sum(r["triangles"] for r in results.values())
        if total <= target or not changed:
            break
        # A mesh that found its lower limit is dealt with by the next round's shares. Only when nothing was limited is
        # the rest a matter of meshes ending a little over their share: then ask for a little less.
        if not limited:
            goal -= total - target * 0.99
    return total


def hold_small(w):
    """Leaves the smallest pieces (ribbing, buttons, stitches) as they are, unless too little of the mesh would be left
    to reduce. They look cheap to Blender, so it would take them first, for next to no gain, and the checks would
    then turn the whole mesh down."""
    counts = np.bincount(w.island)
    if len(counts) < 20:
        return
    frozen = w.frozen.copy()
    w.frozen[:] = False
    for most in (12, 6, 2):
        w.small[:] = False
        w.small[w.tri[counts[w.island] <= most].ravel()] = True
        select_free(w)
        if 1 - w.free_share <= 0.5:
            break
        w.small[:] = False
    w.frozen = frozen


def attempt(w, ratio, height, slack, tries):
    """Reduces to a share, keeping the spots that go wrong and trying again. None (and why) when it can't pass."""
    w.frozen[:] = False
    hold_small(w)
    why = "too much of it has to stay in place"
    for _ in range(tries):
        select_free(w)
        # Kept spots eat into the share; leave the rest of the mesh at least something to be made of.
        ratio = max(ratio, 1 - w.free_share * 0.97)
        if ratio >= 0.97:
            break
        ob = reduce_to(w, ratio)
        bad, gap, trouble = check(w, ob, height, slack)
        if not bad.any():
            return {"object": ob, "ratio": triangles(ob) / w.triangles, "triangles": triangles(ob), "gap": gap}, ""
        discard(ob)
        why = trouble
        before = w.frozen.copy()
        w.frozen[w.tri[bad[w.tri].any(axis=1)].ravel()] = True
        if (w.frozen == before).all() or w.frozen.mean() > MOST_KEPT:
            break                                    # trouble all over: this mesh can't go this low
    return None, why


def settle(w, ratio, height, slack):
    """The wanted share if it passes every check, or about the smallest one found above it that does."""
    if ratio >= 0.97 or len(w.tri) <= MIN_TRIANGLES:
        return {"object": None, "ratio": 1.0, "triangles": w.triangles, "gap": 0.0, "note": ""}
    if w.skin:
        slack = min(slack, SKIN_SLACK)
    wanted, why_not, found = ratio, "", None
    while found is None and ratio < 0.97:
        found, why = attempt(w, ratio, height, slack, REPAIRS)
        if found is None:
            why_not, ratio = why, min(1.0, ratio * 1.15 + 0.005)
    if found is None:
        return {"object": None, "ratio": 1.0, "triangles": w.triangles, "gap": 0.0, "note": f"left as it was ({why_not})"}
    # What passes depends a little on luck, so go on downwards from there for as long as that works.
    step = 0.88
    for _ in range(4):
        if found["ratio"] <= wanted * 1.1:
            break
        less, _ = attempt(w, max(wanted, found["ratio"] * step), height, slack, 4)
        if less is not None and less["triangles"] < found["triangles"]:
            discard(found["object"])
            found = less
        else:
            if less is not None:
                discard(less["object"])
            step = (step + 1) / 2
    kept = found["ratio"]                            # what it really came to, which can be more than asked for
    found["note"] = f"kept {kept:.0%} instead of its {wanted:.0%} share ({why_not or 'its held points'})" if kept > wanted * 1.05 + 0.002 else ""
    return found


if __name__ == "__main__":
    main(sys.argv[sys.argv.index("--") + 1])
