using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Miffin.AvatarAssembler
{
    /// <summary>
    /// Says so in the report when an extra part runs through something solid on an outfit, such as a tail through a
    /// stuffed toy worn on the back. Only a message: where the part goes, or whether it stays off, is the person's choice.
    /// </summary>
    public class PartClashCheck : IAvatarPostProcessor
    {
        // After the props that don't fit the rank were left out, before anything is reduced.
        public int Order => 97;

        private const PartSlot SticksOut = PartSlot.Ears | PartSlot.Horns | PartSlot.Tail | PartSlot.Wings;

        public void Process(AssembleContext ctx)
        {
            var k = PartPlacement.Avatar != null ? PartPlacement.Avatar.k : 1f;
            // Glasses in a hood or a body add-on under clothes are meant to be covered, and so are the avatar's own parts.
            var parts = ctx.parts.Where(p => p.instance != null && PartSlots.Only(p.part.slots, SticksOut) && !p.part.madeForAvatar && !p.part.fromAvatarFolder &&
                                             p.part.kind != AssetKind.Outfit && !PropRules.IsEditorOnly(p.instance.transform))
                .Select(p => (p.instance, points: Free(p.instance, p.part.slots, ctx.root.transform, k), found: new List<string>())).Where(p => p.points.Count > 0).ToList();
            if (parts.Count == 0) return;
            foreach (var outfit in ctx.parts.Where(p => p.instance != null && p.part.kind == AssetKind.Outfit))
                foreach (var smr in outfit.instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (smr.sharedMesh == null || PropRules.IsEditorOnly(smr.transform)) continue;
                    var verts = HiddenSurfaceRemover.Baked(smr).verts;
                    if (verts.Length == 0) continue;
                    var around = new Bounds(verts[0], Vector3.zero);
                    foreach (var v in verts) around.Encapsulate(v);
                    int[] triangles = null;
                    foreach (var (_, points, found) in parts)
                    {
                        var near = points.Where(around.Contains).ToList();
                        if (near.Count == 0) continue;
                        triangles ??= Enumerable.Range(0, smr.sharedMesh.subMeshCount).Where(s => smr.sharedMesh.GetTopology(s) == MeshTopology.Triangles)
                            .SelectMany(s => smr.sharedMesh.GetTriangles(s)).ToArray();
                        var inside = PartFit.Inside(near, verts, triangles);
                        var hit = near.Where((_, i) => inside[i]).ToList();
                        if (hit.Count == 0) continue;
                        var box = new Bounds(hit[0], Vector3.zero);
                        foreach (var h in hit) box.Encapsulate(h);
                        if (box.size.magnitude >= 0.05f * k) found.Add($"{smr.name} of {outfit.instance.name} ({box.size.magnitude * 100f:0} cm)");
                    }
                }
            foreach (var (instance, _, found) in parts)
                if (found.Count > 0)
                    ctx.result.Add(CheckSeverity.Warning, $"Extra part {instance.name}: runs through {string.Join(", ", found)}. Move it in the Full scene, or don't wear them together.");
        }

        /// <summary>A few hundred points of the part, without the first 10 cm of a tail or wings: clothes may cover those.</summary>
        private static List<Vector3> Free(GameObject part, PartSlot slots, Transform root, float k)
        {
            var all = PartPlacement.Points(part).ToList();
            if (all.Count == 0) return all;
            if ((slots & (PartSlot.Ears | PartSlot.Horns)) == 0)
            {
                // The start was put at the back, so it is the end furthest forward.
                var front = all.Max(p => Vector3.Dot(p - root.position, root.forward));
                var start = PartFit.Mean(all.Where(p => Vector3.Dot(p - root.position, root.forward) > front - 0.01f * k));
                all = all.Where(p => (p - start).magnitude > 0.1f * k).ToList();
            }
            var step = Mathf.Max(1, all.Count / 400);
            return all.Where((_, i) => i % step == 0).ToList();
        }
    }
}
