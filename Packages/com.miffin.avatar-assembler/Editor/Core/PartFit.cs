using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Miffin.AvatarAssembler
{
    /// <summary>
    /// Where a part that was made for another avatar has to go: a scale and a move worked out from points on the part
    /// and on the avatar. All points are in avatar space (x right, y up, z forward, metres). Only vectors here, no
    /// scene: tests/parts runs it.
    /// </summary>
    public static class PartFit
    {
        /// <summary>Scale around "from", then move "from" to "to".</summary>
        public struct Fit
        {
            public float scale;
            public Vector3 from, to;
            public Vector3 Apply(Vector3 p) => to + scale * (p - from);
            /// <summary>True when the part is so close already that it is better left as its maker placed it.</summary>
            public bool Small(float k) => (to - from).magnitude < 0.012f * k && Mathf.Abs(scale - 1f) < 0.1f;
        }

        /// <summary>
        /// Ears and horns. A standing pair goes on top of the head at its own distance from the middle, a little way in.
        /// A hanging pair goes where the avatar's own pair is fixed, or by its inner ends on top of the head.
        /// </summary>
        /// <param name="scale">Size of this avatar compared with the one the part was made for; 1 when unknown.</param>
        /// <param name="itsHead">The head bone the part was made for, when it has one.</param>
        /// <param name="ownRoot">Where the avatar's own ears are fixed to its head, when it has any.</param>
        /// <param name="head">Hair and skin of the head.</param>
        /// <param name="k">Size of the avatar: 1 for one of 1.4 m.</param>
        public static Fit? OnHead(IReadOnlyList<Vector3> part, float scale, Vector3? itsHead, Vector3? ownRoot, IReadOnlyList<Vector3> head, Vector3 headBone, float k)
        {
            if (part.Count == 0) return null;
            var hangs = Hangs(part);
            var (from, spread, bottom) = Base(part, hangs);
            var to = new Vector3(headBone.x, 0, itsHead != null ? headBone.z + scale * (from.z - itsHead.Value.z) : headBone.z);
            if (hangs && ownRoot != null)
            {
                to.y = ownRoot.Value.y;
                to.z = ownRoot.Value.z;
                return new Fit { scale = scale, from = from, to = to };
            }
            var tops = new[] { -1f, 1f }.Select(side => Top(head, to.x + side * spread * scale, to.z, headBone.y, k)).Where(y => y != null).Select(y => y.Value).ToList();
            if (tops.Count > 0)
            {
                var sunk = hangs ? 0.01f * k : Mathf.Min(0.2f * scale * (part.Max(p => p.y) - bottom), 0.03f * k);
                to.y = tops.Average() - sunk + (hangs ? 0f : scale * (from.y - bottom));
            }
            else if (ownRoot != null) to.y = ownRoot.Value.y;
            else return null;
            return new Fit { scale = scale, from = from, to = to };
        }

        /// <summary>
        /// Height of the head's surface at a spot. Looks at the highest point in each quarter around it and takes the
        /// second of those: one strand that sticks up doesn't count, nor does all the face and hair further down.
        /// </summary>
        private static float? Top(IReadOnlyList<Vector3> head, float x, float z, float above, float k)
        {
            foreach (var reach in new[] { 0.015f, 0.025f, 0.04f })
            {
                var quarter = new float?[4];
                foreach (var p in head)
                {
                    float dx = p.x - x, dz = p.z - z;
                    if (p.y < above || dx * dx + dz * dz > reach * reach * k * k) continue;
                    var q = (dx < 0 ? 0 : 1) + (dz < 0 ? 0 : 2);
                    if (quarter[q] == null || p.y > quarter[q].Value) quarter[q] = p.y;
                }
                var found = quarter.Where(y => y != null).Select(y => y.Value).OrderByDescending(y => y).ToList();
                if (found.Count >= 3) return found[1];
            }
            return null;
        }

        private static List<Vector3>[] Sides(IReadOnlyList<Vector3> points, out float middle)
        {
            var m = middle = (points.Min(p => p.x) + points.Max(p => p.x)) / 2f;
            return new[] { points.Where(p => p.x < m).ToList(), points.Where(p => p.x >= m).ToList() }.Where(s => s.Count > 0).ToArray();
        }

        /// <summary>The fifth of one side that is nearest the middle, or furthest from it.</summary>
        private static IEnumerable<Vector3> Fifth(List<Vector3> side, float middle, bool inner)
        {
            float near = side.Min(p => Mathf.Abs(p.x - middle)), far = side.Max(p => Mathf.Abs(p.x - middle));
            return side.Where(p => inner ? Mathf.Abs(p.x - middle) <= near + 0.2f * (far - near) : Mathf.Abs(p.x - middle) >= far - 0.2f * (far - near));
        }

        /// <summary>True for lop ears: their outer ends are clearly lower than the ends at the head.</summary>
        private static bool Hangs(IReadOnlyList<Vector3> points)
        {
            var height = points.Max(p => p.y) - points.Min(p => p.y);
            return Sides(points, out var middle).All(s => Mean(Fifth(s, middle, false)).y < Mean(Fifth(s, middle, true)).y - 0.2f * height);
        }

        /// <summary>
        /// The foot of a pair: middle of its lower fifth (of its inner ends when it hangs), how far each side is from the
        /// middle, and the lowest point.
        /// </summary>
        private static (Vector3 centre, float spread, float bottom) Base(IReadOnlyList<Vector3> points, bool hangs)
        {
            var sides = Sides(points, out var middle);
            var feet = sides.Select(s =>
            {
                var low = s.Min(p => p.y);
                var cut = low + 0.2f * (s.Max(p => p.y) - low);
                return Mean(hangs ? Fifth(s, middle, true) : s.Where(p => p.y <= cut));
            }).ToList();
            return (Mean(feet), feet.Count == 2 ? Mathf.Abs(feet[1].x - feet[0].x) / 2f : 0f, points.Min(p => p.y));
        }

        /// <summary>
        /// Which points are inside something: it is around them on all six sides, as with a stuffed toy or a bag. Clothes
        /// worn around the body are around what lies under them too.
        /// </summary>
        public static bool[] Inside(IReadOnlyList<Vector3> points, Vector3[] vertices, IList<int> triangles)
        {
            var hit = new int[points.Count];
            // The points in order along each axis, so that a triangle only looks at the few in its own strip.
            var order = new int[3][];
            var along = new float[3][];
            for (var axis = 0; axis < 3; axis++)
            {
                var a = axis;
                order[a] = Enumerable.Range(0, points.Count).OrderBy(i => points[i][a]).ToArray();
                along[a] = order[a].Select(i => points[i][a]).ToArray();
            }
            for (var t = 0; t + 2 < triangles.Count; t += 3)
            {
                Vector3 a = vertices[triangles[t]], b = vertices[triangles[t + 1]], c = vertices[triangles[t + 2]];
                Vector3 min = Vector3.Min(a, Vector3.Min(b, c)), max = Vector3.Max(a, Vector3.Max(b, c));
                for (var axis = 0; axis < 3; axis++)
                {
                    int u = (axis + 1) % 3, v = (axis + 2) % 3;
                    var area = (b[u] - a[u]) * (c[v] - a[v]) - (c[u] - a[u]) * (b[v] - a[v]);
                    if (area == 0f) continue;
                    var n = Array.BinarySearch(along[u], min[u]);
                    if (n < 0) n = ~n;
                    while (n > 0 && along[u][n - 1] >= min[u]) n--;
                    for (; n < points.Count && along[u][n] <= max[u]; n++)
                    {
                        var i = order[u][n];
                        var p = points[i];
                        if (p[v] < min[v] || p[v] > max[v]) continue;
                        var wb = ((p[u] - a[u]) * (c[v] - a[v]) - (c[u] - a[u]) * (p[v] - a[v])) / area;
                        var wc = ((b[u] - a[u]) * (p[v] - a[v]) - (p[u] - a[u]) * (b[v] - a[v])) / area;
                        if (wb < 0f || wc < 0f || wb + wc > 1f) continue;
                        hit[i] |= 1 << (2 * axis + (a[axis] + wb * (b[axis] - a[axis]) + wc * (c[axis] - a[axis]) > p[axis] ? 1 : 0));
                    }
                }
            }
            return hit.Select(h => h == 63).ToArray();
        }

        /// <param name="face">Skin of the face, without hair and ears.</param>
        public static Fit? Glasses(IReadOnlyList<Vector3> part, IReadOnlyList<Vector3> face, Vector3 eyes, Vector3 headBone, float k)
        {
            if (part.Count == 0) return null;
            var level = face.Where(p => Mathf.Abs(p.y - eyes.y) < 0.015f * k).ToList();
            var bridge = level.Where(p => Mathf.Abs(p.x - eyes.x) < 0.012f * k).ToList();
            if (bridge.Count == 0) return null;
            var front = bridge.Max(p => p.z);
            // At the temples, in front of the ears.
            var temples = level.Where(p => p.z > headBone.z + 0.25f * (front - headBone.z)).ToList();
            var faceWidth = temples.Max(p => p.x) - temples.Min(p => p.x);

            float left = part.Min(p => p.x), right = part.Max(p => p.x), far = part.Max(p => p.z), near = part.Min(p => p.z);
            var width = right - left;
            if (width < 0.01f || faceWidth < 0.02f * k) return null;
            // The lenses and the bridge, without the arms.
            var lens = part.Where(p => p.z > far - Mathf.Max(0.02f, 0.2f * (far - near))).ToList();
            var fit = new Fit
            {
                scale = Mathf.Clamp(faceWidth / width, 0.5f, 1.6f),
                from = new Vector3((left + right) / 2f, (lens.Min(p => p.y) + lens.Max(p => p.y)) / 2f, far),
                to = new Vector3(eyes.x, eyes.y, front + 0.004f * k),
            };
            // Forward until no lens cuts into the face, lashes and nose included. A few stray points don't count.
            var depth = new List<float>();
            foreach (var p in lens.Select(fit.Apply))
            {
                var skin = face.Where(f => Mathf.Abs(f.x - p.x) < 0.006f * k && Mathf.Abs(f.y - p.y) < 0.006f * k).ToList();
                if (skin.Count > 0) depth.Add(skin.Max(f => f.z) + 0.002f * k - p.z);
            }
            if (depth.Count > 0)
            {
                depth.Sort();
                fit.to.z += Mathf.Clamp(depth[(int)(0.97f * (depth.Count - 1))], 0f, 0.04f * k);
            }
            return fit;
        }

        /// <summary>Tails and wings: the end nearest the body goes just into the skin of the back.</summary>
        /// <param name="start">Where the avatar's own tail or wings begin, or the bone they belong on.</param>
        /// <param name="body">Skin of the body.</param>
        /// <param name="root">The part's own first bone, when it has one.</param>
        public static Fit? OnBack(IReadOnlyList<Vector3> part, Vector3? root, Vector3 start, IReadOnlyList<Vector3> body, float k)
        {
            if (part.Count == 0) return null;
            float front = part.Max(p => p.z), back = part.Min(p => p.z);
            var end = part.Where(p => p.z >= front - Mathf.Max(0.004f * k, 0.03f * (front - back))).ToList();
            var from = Mean(end);
            from.z = front;
            // The bone is the better guess for the height, when it is at that end: a plug or a bow can hang down there.
            if (root != null && Mathf.Abs(root.Value.z - front) < Mathf.Max(0.02f * k, 0.05f * (front - back))) from = new Vector3(root.Value.x, root.Value.y, front);
            var skin = body.Where(p => Mathf.Abs(p.y - start.y) < 0.02f * k && Mathf.Abs(p.x - start.x) < 0.02f * k).ToList();
            var to = start;
            if (skin.Count > 0) to.z = skin.Min(p => p.z) + 0.012f * k;
            return new Fit { scale = 1f, from = from, to = to };
        }

        /// <summary>
        /// A set for ears and tail modelled as one mesh, when only one of them is wanted: marks the pieces that are at the
        /// other end of the body. Whole pieces only. joined is set when a piece reaches both ends and can't be split.
        /// </summary>
        /// <param name="headHeight">Height of the head bone the part was made for.</param>
        public static bool[] OtherEnd(Vector3[] vertices, IList<int[]> submeshes, PartSlot wanted, float headHeight, out bool joined)
        {
            joined = false;
            var remove = new bool[vertices.Length];
            const PartSlot top = PartSlot.Ears | PartSlot.Horns;
            var wantTop = PartSlots.Only(wanted, top);
            if (!wantTop && wanted != PartSlot.Tail) return remove;
            var margin = 0.1f * headHeight;
            foreach (var piece in MeshIslands.Pieces(vertices, submeshes))
            {
                float low = piece.Min(v => vertices[v].y), high = piece.Max(v => vertices[v].y);
                var isLow = high < headHeight - margin;
                var isHigh = low > headHeight - 0.3f * margin;
                if (!isLow && !isHigh && low < headHeight - 3f * margin) joined = true;
                if (wantTop ? isLow : isHigh) foreach (var v in piece) remove[v] = true;
            }
            return remove;
        }

        public static Vector3 Mean(IEnumerable<Vector3> points)
        {
            var sum = Vector3.zero;
            var n = 0;
            foreach (var p in points) { sum += p; n++; }
            return n == 0 ? sum : sum / n;
        }
    }
}
