using System;
using System.Collections.Generic;
using UnityEngine;

namespace Miffin.AvatarAssembler
{
    /// <summary>
    /// Tells whether one piece of clothing really hides a point of the skin. Being close to cloth isn't enough: beside
    /// and at the edge of a small bow the skin can be seen, and cutting it there leaves a hole. So every line of sight
    /// from the point, up to 75 degrees off straight out, has to end at the cloth.
    /// </summary>
    public class SkinCover
    {
        private readonly Vector3[] _corners;                 // three per triangle, in world space
        private readonly float[] _ball;                      // around each triangle: middle x, y, z and radius
        private readonly float _range, _cell, _inset;
        private readonly Dictionary<Vector3Int, List<int>> _near = new Dictionary<Vector3Int, List<int>>();

        /// <param name="corners">The clothing's triangles, three points each.</param>
        /// <param name="reach">How far under the cloth skin may be to count as covered.</param>
        public SkinCover(Vector3[] corners, float reach)
        {
            _corners = corners;
            _ball = new float[corners.Length / 3 * 4];
            for (var t = 0; t * 3 + 2 < corners.Length; t++)
            {
                var m = (corners[t * 3] + corners[t * 3 + 1] + corners[t * 3 + 2]) / 3;
                _ball[t * 4] = m.x;
                _ball[t * 4 + 1] = m.y;
                _ball[t * 4 + 2] = m.z;
                _ball[t * 4 + 3] = 1.01f * Math.Max((corners[t * 3] - m).magnitude, Math.Max((corners[t * 3 + 1] - m).magnitude, (corners[t * 3 + 2] - m).magnitude));
            }
            _inset = reach * 0.35f;
            _range = reach * 6.5f;
            _cell = _range / 2;
            var margin = Vector3.one * _range;
            for (var t = 0; t + 2 < corners.Length; t += 3)
            {
                var low = Cell(Vector3.Min(corners[t], Vector3.Min(corners[t + 1], corners[t + 2])) - margin);
                var high = Cell(Vector3.Max(corners[t], Vector3.Max(corners[t + 1], corners[t + 2])) + margin);
                for (var x = low.x; x <= high.x; x++)
                for (var y = low.y; y <= high.y; y++)
                for (var z = low.z; z <= high.z; z++)
                {
                    var key = new Vector3Int(x, y, z);
                    if (!_near.TryGetValue(key, out var list)) _near[key] = list = new List<int>();
                    list.Add(t);
                }
            }
        }

        public bool Hides(Vector3 point, Vector3 normal)
        {
            if (normal.sqrMagnitude < 0.25f) return false;
            normal = normal.normalized;
            // A little under the skin, because skin may already stick out through the cloth by a hair.
            var from = point - normal * _inset;
            if (!_near.TryGetValue(Cell(from), out var around)) return false;
            var list = new List<int>(around.Count);
            foreach (var t in around)
            {
                float x = _ball[t / 3 * 4] - from.x, y = _ball[t / 3 * 4 + 1] - from.y, z = _ball[t / 3 * 4 + 2] - from.z, far = _range + _ball[t / 3 * 4 + 3];
                if (x * x + y * y + z * z <= far * far) list.Add(t);
            }
            var side = Vector3.Cross(normal, Math.Abs(normal.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            var up = Vector3.Cross(normal, side);
            // The flattest directions first: they find an edge soonest.
            foreach (var (angle, count) in Rings)
            {
                var out_ = (float)Math.Cos(angle * Math.PI / 180);
                var along = (float)Math.Sin(angle * Math.PI / 180);
                for (var i = 0; i < count; i++)
                {
                    var turn = 2 * Math.PI * i / count;
                    if (!Hit(from, normal * out_ + (side * (float)Math.Cos(turn) + up * (float)Math.Sin(turn)) * along, list)) return false;
                }
            }
            return true;
        }

        private static readonly (int angle, int count)[] Rings = { (75, 12), (55, 10), (30, 6), (0, 1) };

        private bool Hit(Vector3 from, Vector3 d, List<int> list)
        {
            const float slip = 1e-3f;                        // so no ray gets out between two joined triangles
            float dx = d.x, dy = d.y, dz = d.z, fx = from.x, fy = from.y, fz = from.z;
            for (var k = 0; k < list.Count; k++)
            {
                var t = list[k];
                // Most triangles are nowhere near the ray: skip those without the full sum.
                var o = t / 3 * 4;
                float x = _ball[o] - fx, y = _ball[o + 1] - fy, z = _ball[o + 2] - fz, size = _ball[o + 3];
                var ahead = x * dx + y * dy + z * dz;
                if (ahead < -size || x * x + y * y + z * z - ahead * ahead > size * size) continue;
                var a = _corners[t];
                var e1 = _corners[t + 1] - a;
                var e2 = _corners[t + 2] - a;
                var p = Vector3.Cross(d, e2);
                var det = Vector3.Dot(e1, p);
                if (Math.Abs(det) < 1e-14f) continue;
                var s = from - a;
                var u = Vector3.Dot(s, p) / det;
                if (u < -slip || u > 1 + slip) continue;
                var q = Vector3.Cross(s, e1);
                var v = Vector3.Dot(d, q) / det;
                if (v < -slip || u + v > 1 + slip) continue;
                var at = Vector3.Dot(e2, q) / det;
                if (at >= 0 && at <= _range) return true;
            }
            return false;
        }

        private Vector3Int Cell(Vector3 p) =>
            new Vector3Int((int)Math.Floor(p.x / _cell), (int)Math.Floor(p.y / _cell), (int)Math.Floor(p.z / _cell));
    }
}
