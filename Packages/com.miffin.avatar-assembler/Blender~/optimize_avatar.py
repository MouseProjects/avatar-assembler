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
  * Every result is compared with the original. New open edges, or surface that went missing, make it try again
    with more triangles, up to leaving that mesh alone. The rest of the avatar then makes up the difference.
"""
import json
import os
import sys
import time

import bmesh
import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

IMPORTANCE = "mouseembler_importance"
PROP_FLOOR = 0.2          # props go down to a fifth before the avatar and clothes lose anything
DETAIL_KEEP = 2.0         # faces and hands keep about this many times the share the rest of the mesh keeps
MIN_TRIANGLES = 60        # tiny pieces are not worth cutting
WORST_GAP = 0.012         # of avatar height: how far any bit of the original may end up from the new surface
GAP_STEPS = 5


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


def prepare(info, s):
    w = Work()
    w.info, w.source = info, s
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
    w.material = s.material[good]
    w.chart = charts(w.corner, len(s.pos))
    w.locked = np.zeros(len(used), bool)
    w.open_edges = boundary_points(w.tri) if len(w.tri) else np.zeros((0, 2), "i8")
    w.vertex = source_of[used]           # one Unity vertex behind each welded point
    w.pos = s.pos[w.vertex]
    w.world = s.world[w.vertex]
    if len(used) == 0:
        return w                         # only zero-size triangles: left as it is
    w.scale = float(np.ptp(w.world, axis=0).max()) / max(float(np.ptp(w.pos, axis=0).max()), 1e-9)
    return w


def importance_of(w, detail_bones):
    """1 where cuts show most: hands, and skin that moves with blend shapes (mouth, eyes)."""
    s, n = w.source, len(w.source.pos)
    value = np.zeros(n, "f4")
    if s.bone_index is not None and len(detail_bones):
        value = np.maximum(value, (np.isin(s.bone_index, detail_bones) * s.bone_weight).sum(axis=1))
    if len(s.shapes) >= 8:
        # How many blend shapes move a vertex: the mouth and eyelids are in dozens, a body slider moves in one or two.
        moved = np.zeros(n, "f4")
        limit = float(np.ptp(s.pos, axis=0).max()) * 1e-3
        for index, dpos, _ in s.shapes:
            moved[index[np.linalg.norm(dpos, axis=1) > limit]] += 1
        value = np.maximum(value, np.clip(moved / 6.0, 0, 1))
    return value[w.vertex]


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
    ob.vertex_groups.active_index = len(w.bones)
    slot = {int(b): i for i, b in enumerate(w.bones)}
    bm = bmesh.new()
    bm.from_mesh(me)
    deform = bm.verts.layers.deform.verify()
    bi = s.bone_index[w.vertex].tolist() if s.bone_index is not None else None
    bw = s.bone_weight[w.vertex].tolist() if s.bone_index is not None else None
    for i, v in enumerate(bm.verts):
        d = v[deform]
        if bi is not None:
            for b, x in zip(bi[i], bw[i]):
                if x > 0:
                    d[slot[b]] = d.get(slot[b], 0.0) + x
        d[len(w.bones)] = float(importance[i])
    # Everything within one edge of a locked point stays as it is; the locked point itself then can't move.
    keep = w.locked[w.tri].any(axis=1)
    near = np.zeros(len(w.pos), bool)
    near[w.tri[keep].ravel()] = True
    for v in bm.verts:
        v.select = not near[v.index]
    bm.select_mode = {"VERT"}
    bm.select_flush_mode()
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


def collapse(w, ratio, factor):
    """A reduced copy of the prepared mesh."""
    ob = w.object.copy()
    ob.data = w.object.data.copy()
    bpy.context.scene.collection.objects.link(ob)
    bpy.context.view_layer.objects.active = ob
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


def triangles(ob):
    return len(ob.data.loop_triangles)


def detail_share(w, ob):
    group = len(w.bones)
    left = sum(1 for v in ob.data.vertices for g in v.groups if g.group == group and g.weight > 0.5)
    return left / max(1, int(w.detail.sum()))


def reduce_to(w, ratio):
    """Reduces to a share of the triangles; faces and hands keep a bigger share than the rest."""
    if not 0.02 < w.detail.mean() < 0.9:
        return collapse(w, ratio, 0.0)
    want = min(1.0, ratio * DETAIL_KEEP)
    low, high, best, best_miss = -7.0, 1.0, None, None
    for _ in range(6):
        middle = (low + high) / 2
        ob = collapse(w, ratio, 10.0 ** middle)
        share = detail_share(w, ob)
        miss = abs(share - want)
        if best is None or miss < best_miss:
            if best is not None:
                discard(best)
            best, best_miss = ob, miss
        else:
            discard(ob)
        if miss < 0.04:
            break
        if share < want:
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


def check(w, ob, height):
    """What went wrong with a reduced mesh, or None. Distances are shares of the avatar's height."""
    pos, tri = reduced_arrays(ob)
    if len(tri) == 0:
        return "nothing left", 1.0
    unit = w.scale / height
    tree = BVHTree.FromPolygons(pos.tolist(), tri.tolist())
    centres = w.pos[w.tri].mean(axis=1)
    step = max(1, len(centres) // 20000)
    samples = np.concatenate([w.pos[:: max(1, len(w.pos) // 20000)], centres[::step]])
    gaps = np.array([(tree.find_nearest(Vector(p))[3] or 0.0) for p in samples.tolist()]) * unit
    worst = float(gaps.max())
    if worst > WORST_GAP:
        return f"part of the surface moved {worst:.1%} of the avatar's height", worst

    # An open edge away from every original open edge is a hole.
    edges = boundary_points(tri)
    if len(edges):
        middle = pos[edges].mean(axis=1)
        if len(w.open_edges) == 0:
            return f"{len(edges)} open edges on a closed mesh", worst
        a, b = w.pos[w.open_edges[:, 0]], w.pos[w.open_edges[:, 1]]
        old = segments_tree(np.concatenate([a, (a + b) / 2, b]).tolist())
        far = np.array([old.find(p)[2] for p in middle.tolist()]) * unit
        length = np.linalg.norm(pos[edges[:, 0]] - pos[edges[:, 1]], axis=1) * unit
        holes = int((far > WORST_GAP + length / 2).sum())
        if holes:
            return f"{holes} new open edges", worst
    return None, worst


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


def shares(works, target, floor_of):
    """The share of its triangles each mesh keeps: props are cut first, then avatar and clothes evenly."""
    share = {}
    for prop in (False, True):
        group = [w for w in works if w.info["prop"] == prop]
        other = sum(w.triangles * share.get(id(w), PROP_FLOOR) for w in works if w.info["prop"] != prop)
        room = target - other
        free, fixed = list(group), 0.0
        level = 1.0
        while free:
            level = (room - fixed) / max(1, sum(w.triangles for w in free))
            stuck = [w for w in free if floor_of(w) > level]
            if not stuck:
                break
            for w in stuck:
                share[id(w)] = floor_of(w)
                fixed += w.triangles * floor_of(w)
                free.remove(w)
        for w in free:
            share[id(w)] = min(1.0, max(level, PROP_FLOOR if prop else 0.02))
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
        w = prepare(info, read_surface(info, folder))
        works.append(w)
    lock_shared_edges(works, height)
    lowest = {}
    for w in works:
        small = len(w.tri) <= MIN_TRIANGLES
        lowest[id(w)] = 1.0 if small else 0.0
        if not small:
            build(w, importance_of(w, w.info["detailBones"]))

    results = {}
    goal = target * 0.995
    for _ in range(6):
        share = shares(works, goal, lambda w: lowest[id(w)])
        changed = False
        for w in works:
            ratio = share[id(w)]
            old = results.get(id(w))
            if old and abs(old["ratio"] - ratio) < 0.001:
                continue
            changed = True
            if old and old["object"] is not None:
                discard(old["object"])
            results[id(w)] = settle(w, ratio, height)
            if results[id(w)]["ratio"] > ratio + 0.003:
                lowest[id(w)] = results[id(w)]["ratio"]      # its checks don't allow less
        total = sum(r["triangles"] for r in results.values())
        if total <= target or not changed:
            break
        goal -= total - target * 0.99       # some meshes can't go quite as low as asked: ask a little lower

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


def settle(w, ratio, height):
    """The most reduced version at or above the wanted share that passes every check."""
    note = ""
    wanted = ratio
    for _ in range(GAP_STEPS):
        if ratio >= 0.97:
            break
        ob = reduce_to(w, ratio)
        problem, gap = check(w, ob, height)
        if problem is None:
            return {"object": ob, "ratio": ratio, "triangles": triangles(ob), "gap": gap, "note": note}
        discard(ob)
        note = f"kept more than its share: at {ratio:.0%}, {problem}"
        ratio += (1 - ratio) * 0.35
    if wanted >= 0.97:
        note = ""
    return {"object": None, "ratio": 1.0, "triangles": w.triangles, "gap": 0.0, "note": note}


if __name__ == "__main__":
    main(sys.argv[sys.argv.index("--") + 1])
