using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Miffin.AvatarAssembler
{
    public static class LoosePieces
    {
        /// <summary>Loose pieces up to this size (bows, buttons) move as one, so they keep their shape.</summary>
        public static void KeepSmallWhole(Vector3[] verts, int[] triangles, Vector3[] move, float size)
        {
            var parent = Enumerable.Range(0, verts.Length).ToArray();
            int Find(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
            // Points at the same place belong together: a seam splits them in the mesh.
            var at = new Dictionary<Vector3, int>();
            for (var i = 0; i < verts.Length; i++)
                if (at.TryGetValue(verts[i], out var same)) parent[Find(i)] = Find(same);
                else at[verts[i]] = i;
            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                parent[Find(triangles[t])] = Find(triangles[t + 1]);
                parent[Find(triangles[t + 1])] = Find(triangles[t + 2]);
            }
            foreach (var piece in Enumerable.Range(0, verts.Length).GroupBy(Find).Select(g => g.ToArray()))
            {
                var low = verts[piece[0]];
                var high = low;
                var sum = Vector3.zero;
                var moving = 0;
                foreach (var i in piece)
                {
                    low = Vector3.Min(low, verts[i]);
                    high = Vector3.Max(high, verts[i]);
                    if (move[i] == Vector3.zero) continue;
                    sum += move[i];
                    moving++;
                }
                if ((high - low).magnitude > size) continue;
                // Mostly under something else, or wrapped around so far that it has no one way to go: it stays.
                var whole = moving * 2 >= piece.Length && sum.magnitude > 0.3f * moving ? sum.normalized : Vector3.zero;
                foreach (var i in piece) move[i] = whole;
            }
        }
    }
}
