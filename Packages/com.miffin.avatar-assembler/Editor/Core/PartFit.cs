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

        /// <summary>Ears and horns: they stand on the head a little way in, as deep as such parts are usually sunk.</summary>
        /// <param name="scale">Size of this avatar compared with the one the part was made for; 1 when unknown.</param>
        /// <param name="ownRoot">Where the avatar's own ears are fixed to its head, when it has any.</param>
        /// <param name="head">Hair and skin of the head.</param>
        /// <param name="k">Size of the avatar: 1 for one of 1.4 m.</param>
        public static Fit? OnHead(IReadOnlyList<Vector3> part, float scale, Vector3? ownRoot, IReadOnlyList<Vector3> head, Vector3 headBone, float k)
        {
            var foot = Base(part);
            if (foot == null) return null;
            var (from, spread, bottom) = foot.Value;
            var to = new Vector3(headBone.x, 0, ownRoot?.z ?? headBone.z);
            var tops = new List<float>();
            foreach (var side in new[] { -1f, 1f })
            {
                var at = new Vector2(to.x + side * spread * scale, to.z);
                var near = head.Where(p => p.y > headBone.y && (new Vector2(p.x, p.z) - at).sqrMagnitude < 0.02f * 0.02f * k * k).Select(p => p.y).OrderBy(y => y).ToList();
                // Not the very highest: a single strand can stick out.
                if (near.Count > 0) tops.Add(near[(int)(0.95f * (near.Count - 1))]);
            }
            if (tops.Count > 0)
            {
                var sunk = Mathf.Min(0.2f * scale * (part.Max(p => p.y) - bottom), 0.03f * k);
                to.y = tops.Average() - sunk + scale * (from.y - bottom);
            }
            else if (ownRoot != null) to.y = ownRoot.Value.y;
            else return null;
            return new Fit { scale = scale, from = from, to = to };
        }

        /// <summary>The foot of a pair: middle and lowest point of its lower fifth, and how far each side is from the middle.</summary>
        private static (Vector3 centre, float spread, float bottom)? Base(IReadOnlyList<Vector3> points)
        {
            if (points.Count == 0) return null;
            var middle = (points.Min(p => p.x) + points.Max(p => p.x)) / 2f;
            var sides = new[] { points.Where(p => p.x < middle).ToList(), points.Where(p => p.x >= middle).ToList() }
                .Where(s => s.Count > 0)
                .Select(s =>
                {
                    var low = s.Min(p => p.y);
                    var cut = low + 0.2f * (s.Max(p => p.y) - low);
                    return (foot: Mean(s.Where(p => p.y <= cut)), low);
                }).ToList();
            var centre = Mean(sides.Select(s => s.foot));
            var spread = sides.Count == 2 ? Mathf.Abs(sides[1].foot.x - sides[0].foot.x) / 2f : 0f;
            return (centre, spread, sides.Min(s => s.low));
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
