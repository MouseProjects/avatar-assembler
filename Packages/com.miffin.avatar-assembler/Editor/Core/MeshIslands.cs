using System;
using System.Collections.Generic;
using UnityEngine;

namespace Miffin.AvatarAssembler
{
    /// <summary>
    /// Finds the separate pieces of a mesh that belong to some bones (cat ears modelled into the hair mesh, say).
    /// Only whole pieces are ever picked, so taking them out can't leave a hole in what stays.
    /// </summary>
    public static class MeshIslands
    {
        public class Selection
        {
            /// <summary>Per vertex: true when its piece goes.</summary>
            public bool[] remove;
            public int removedTriangles;
            /// <summary>Slots the removed pieces hang on.</summary>
            public PartSlot removedSlots;
            /// <summary>Slots with bones moving a piece that has to stay, because it is joined to the rest of the mesh.</summary>
            public PartSlot joinedSlots;
        }

        /// <param name="weights">Per vertex, 0 to 1: how much of it follows the wanted parts' bones.</param>
        /// <param name="slots">Per vertex: the slots of those bones.</param>
        public static Selection Select(Vector3[] vertices, IList<int[]> submeshes, float[] weights, PartSlot[] slots)
        {
            var count = vertices.Length;
            var (used, Find) = Connect(vertices, submeshes);

            var sum = new float[count];
            var size = new int[count];
            var foreign = new int[count];
            var strong = new PartSlot[count];
            for (var i = 0; i < count; i++)
            {
                if (!used[i]) continue;
                var r = Find(i);
                sum[r] += weights[i];
                size[r]++;
                if (weights[i] < 0.05f) foreign[r]++;
                if (weights[i] >= 0.5f) strong[r] |= slots[i];
            }

            var result = new Selection { remove = new bool[count] };
            for (var i = 0; i < count; i++)
            {
                if (!used[i]) continue;
                var r = Find(i);
                // Half of the piece on average: an ear's rim is often weighted to the head as well. But when more than
                // 3 in 10 points don't follow the part at all, something else is joined to it and would go too.
                result.remove[i] = strong[r] != PartSlot.None && sum[r] >= size[r] * 0.5f && foreign[r] <= size[r] * 0.3f;
                if (i == r)
                {
                    if (result.remove[i]) result.removedSlots |= strong[r];
                    else result.joinedSlots |= strong[r];
                }
            }
            foreach (var tris in submeshes)
                for (var t = 0; t + 2 < tris.Length; t += 3)
                    if (result.remove[tris[t]]) result.removedTriangles++;
            return result;
        }

        /// <summary>The separate pieces of a mesh, each as its vertex numbers.</summary>
        public static List<List<int>> Pieces(Vector3[] vertices, IList<int[]> submeshes)
        {
            var (used, find) = Connect(vertices, submeshes);
            var pieces = new Dictionary<int, List<int>>();
            for (var i = 0; i < vertices.Length; i++)
            {
                if (!used[i]) continue;
                var r = find(i);
                if (!pieces.TryGetValue(r, out var list)) pieces[r] = list = new List<int>();
                list.Add(i);
            }
            return new List<List<int>>(pieces.Values);
        }

        /// <summary>used: vertices that are in a triangle. find: the same number for every vertex of one piece.</summary>
        private static (bool[] used, Func<int, int> find) Connect(Vector3[] vertices, IList<int[]> submeshes)
        {
            var count = vertices.Length;
            var parent = new int[count];
            for (var i = 0; i < count; i++) parent[i] = i;

            int Find(int i)
            {
                while (parent[i] != i) i = parent[i] = parent[parent[i]];
                return i;
            }
            void Join(int a, int b)
            {
                a = Find(a); b = Find(b);
                if (a != b) parent[b] = a;
            }

            // Vertices are split at UV and normal seams; the same position means the same point of the surface.
            var used = new bool[count];
            foreach (var tris in submeshes)
                foreach (var v in tris) used[v] = true;
            var at = new Dictionary<Vector3, int>();
            for (var i = 0; i < count; i++)
            {
                if (!used[i]) continue;
                if (at.TryGetValue(vertices[i], out var same)) Join(same, i);
                else at[vertices[i]] = i;
            }
            foreach (var tris in submeshes)
                for (var t = 0; t + 2 < tris.Length; t += 3) { Join(tris[t], tris[t + 1]); Join(tris[t], tris[t + 2]); }
            return (used, Find);
        }

        public static int[] Without(int[] triangles, bool[] remove)
        {
            var kept = new List<int>(triangles.Length);
            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                if (remove[triangles[t]]) continue;
                kept.Add(triangles[t]); kept.Add(triangles[t + 1]); kept.Add(triangles[t + 2]);
            }
            return kept.ToArray();
        }
    }
}
