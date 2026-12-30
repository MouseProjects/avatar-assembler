using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Miffin.AvatarAssembler
{
    /// <summary>
    /// Finds small bits of skin that were left behind on their own when the skin around them was deleted (toe tips and
    /// nails inside a shoe). They go only when clothes are around them on nearly every side: toes in an open shoe stay.
    /// </summary>
    public static class CutOffPieces
    {
        private const float PieceSize = 0.05f;    // of the mesh: anything bigger matters and stays
        private const int Samples = 40;           // points looked at per piece
        private const float PieceOpen = 0.08f;    // of all rays of a piece that may get out
        private const float PointOpen = 0.3f;     // of one point's rays: more, and that point can be seen

        /// <summary>
        /// Which of the kept triangles to drop as well. <paramref name="keep"/> has one entry per triangle of
        /// <paramref name="tris"/>. Points are in world space; <paramref name="cloth"/> is a list of triangle corners.
        /// </summary>
        public static bool[] Find(Vector3[] points, int[] tris, bool[] keep, List<Vector3> cloth, float reach)
        {
            var count = tris.Length / 3;
            var drop = new bool[count];
            // Unity stores a point several times at a texture seam: the same place counts as joined.
            var ids = new Dictionary<Vector3, int>();
            var spot = points.Select(p => ids.TryGetValue(p, out var id) ? id : ids[p] = ids.Count).ToArray();
            var after = Pieces(tris, spot, ids.Count, t => keep[t]);
            var gone = Enumerable.Range(0, count).Where(t => !keep[t]).SelectMany(t => new[] { tris[t * 3], tris[t * 3 + 1], tris[t * 3 + 2] })
                .Select(i => points[i]).Distinct().ToList();
            if (gone.Count == 0) return drop;

            foreach (var piece in Enumerable.Range(0, count).Where(t => keep[t]).GroupBy(t => after[spot[tris[t * 3]]]))
            {
                var part = piece.ToList();
                // Nails and the like were never joined to the skin around them, so being near what went is enough.
                if (part.Count < count * PieceSize && Near(points, tris, part, gone, reach / 2) && Enclosed(points, tris, part, cloth, reach))
                    foreach (var t in part) drop[t] = true;
            }
            return drop;
        }

        private static bool Near(Vector3[] points, int[] tris, List<int> part, List<Vector3> gone, float reach)
        {
            foreach (var t in part)
                foreach (var g in gone)
                    if ((points[tris[t * 3]] - g).sqrMagnitude <= reach * reach) return true;
            return false;
        }

        private static int[] Pieces(int[] tris, int[] spot, int spots, Func<int, bool> use)
        {
            var up = Enumerable.Range(0, spots).ToArray();
            int Top(int i) { while (up[i] != i) i = up[i] = up[up[i]]; return i; }
            for (var t = 0; t * 3 < tris.Length; t++)
            {
                if (!use(t)) continue;
                up[Top(spot[tris[t * 3 + 1]])] = Top(spot[tris[t * 3]]);
                up[Top(spot[tris[t * 3 + 2]])] = Top(spot[tris[t * 3]]);
            }
            return Enumerable.Range(0, spots).Select(Top).ToArray();
        }

        private static bool Enclosed(Vector3[] points, int[] tris, List<int> part, List<Vector3> cloth, float reach)
        {
            var all = part.SelectMany(t => new[] { tris[t * 3], tris[t * 3 + 1], tris[t * 3 + 2] }).Distinct().ToList();
            var box = new Bounds(points[all[0]], Vector3.zero);
            foreach (var i in all) box.Encapsulate(points[i]);
            box.Expand(reach * 2);
            var near = new List<Vector3>();
            for (var i = 0; i + 2 < cloth.Count; i += 3)
            {
                var low = Vector3.Min(cloth[i], Vector3.Min(cloth[i + 1], cloth[i + 2]));
                var high = Vector3.Max(cloth[i], Vector3.Max(cloth[i + 1], cloth[i + 2]));
                if (low.x > box.max.x || low.y > box.max.y || low.z > box.max.z || high.x < box.min.x || high.y < box.min.y || high.z < box.min.z) continue;
                near.Add(cloth[i]); near.Add(cloth[i + 1] - cloth[i]); near.Add(cloth[i + 2] - cloth[i]);
            }
            if (near.Count == 0) return false;

            var step = Math.Max(1, all.Count / Samples);
            int rays = 0, escaped = 0;
            for (var k = 0; k < all.Count; k += step)
            {
                var open = 0;
                foreach (var d in Directions)
                    if (!Hits(points[all[k]], d, near, reach)) open++;
                if (open > Directions.Length * PointOpen) return false;
                rays += Directions.Length;
                escaped += open;
            }
            return escaped <= rays * PieceOpen;
        }

        // Spread evenly over a ball.
        private static readonly Vector3[] Directions = Enumerable.Range(0, 48).Select(i =>
        {
            var y = 1 - 2 * (i + 0.5) / 48;
            var r = Math.Sqrt(1 - y * y);
            var turn = i * Math.PI * (3 - Math.Sqrt(5));
            return new Vector3((float)(r * Math.Cos(turn)), (float)y, (float)(r * Math.Sin(turn)));
        }).ToArray();

        /// <summary>Whether a ray meets one of the triangles (corner, edge, edge), from either side, within reach.</summary>
        private static bool Hits(Vector3 from, Vector3 d, List<Vector3> near, float reach)
        {
            for (var i = 0; i < near.Count; i += 3)
            {
                var e1 = near[i + 1];
                var e2 = near[i + 2];
                var p = Vector3.Cross(d, e2);
                var det = Vector3.Dot(e1, p);
                if (Math.Abs(det) < 1e-14f) continue;
                var s = from - near[i];
                var u = Vector3.Dot(s, p) / det;
                if (u < 0 || u > 1) continue;
                var q = Vector3.Cross(s, e1);
                var v = Vector3.Dot(d, q) / det;
                if (v < 0 || u + v > 1) continue;
                var at = Vector3.Dot(e2, q) / det;
                if (at >= 0 && at <= reach) return true;
            }
            return false;
        }
    }
}
