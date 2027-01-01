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

        public void Process(AssembleContext ctx)
        {
            var k = PartPlacement.Avatar != null ? PartPlacement.Avatar.k : 1f;
            var outfits = ctx.parts.Where(p => p.instance != null && p.part.kind == AssetKind.Outfit).ToList();
            foreach (var p in ctx.parts)
            {
                if (p.instance == null || outfits.Contains(p) || p.part.madeForAvatar || PropRules.IsEditorOnly(p.instance.transform)) continue;
                var all = PartPlacement.Points(p.instance).ToList();
                if (all.Count == 0) continue;
                var step = Mathf.Max(1, all.Count / 400);
                var points = all.Where((_, i) => i % step == 0).ToList();
                foreach (var outfit in outfits)
                {
                    var through = new List<string>();
                    var longest = 0f;
                    foreach (var smr in outfit.instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        if (smr.sharedMesh == null || PropRules.IsEditorOnly(smr.transform)) continue;
                        var verts = HiddenSurfaceRemover.Baked(smr).verts;
                        if (verts.Length == 0) continue;
                        var triangles = Enumerable.Range(0, smr.sharedMesh.subMeshCount).Where(s => smr.sharedMesh.GetTopology(s) == MeshTopology.Triangles)
                            .SelectMany(s => smr.sharedMesh.GetTriangles(s)).ToArray();
                        var inside = PartFit.Inside(points, verts, triangles);
                        var hit = points.Where((_, i) => inside[i]).ToList();
                        if (hit.Count == 0) continue;
                        var box = new Bounds(hit[0], Vector3.zero);
                        foreach (var h in hit) box.Encapsulate(h);
                        if (box.size.magnitude < 0.05f * k) continue;
                        through.Add(smr.name);
                        longest = Mathf.Max(longest, box.size.magnitude);
                    }
                    if (through.Count > 0)
                        ctx.result.Add(CheckSeverity.Warning, $"Extra part {p.instance.name}: runs through {string.Join(", ", through)} of the outfit {outfit.instance.name} for about {longest * 100f:0} cm. Move it in the Full scene, or leave one of them off.");
                }
            }
        }
    }
}
