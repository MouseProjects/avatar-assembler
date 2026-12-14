using System;
using System.Linq;
using Meshia.MeshSimplification.Ndmf;
using UnityEditor;
using UnityEngine;

namespace Miffin.AvatarAssembler.Meshia
{
    /// <summary>
    /// Adds a Meshia Cascading Avatar Mesh Simplifier when the avatar has more triangles than the target,
    /// and spreads the target over every mesh in proportion to its size. The simplification runs at upload
    /// (NDMF), so the scene keeps the full-detail meshes. Hands keep their edges.
    /// </summary>
    public class MeshiaReducer : IAvatarPostProcessor
    {
        public int Order => 200;

        public void Process(AssembleContext ctx)
        {
            if (ctx.target == null || ctx.target.Target != AvatarTargets.PcVrchat) return;
            var rank = RankContext.Current;
            if (rank != null && rank.Unlimited) return;
            var target = rank != null ? rank.triangles : AssemblerSettings.instance.pcTriangleTarget;
            if (target <= 0) return;

            var total = ctx.root.GetComponentsInChildren<Renderer>(true).Sum(r => (long)Triangles(r));
            if (total <= target)
            {
                ctx.result.Add(CheckSeverity.Ok, $"{total:N0} triangles is within the PC target of {target:N0}; no polygon reduction needed.");
                return;
            }

            var holder = new GameObject("Polygon Reduction");
            Undo.RegisterCreatedObjectUndo(holder, "Add polygon reduction");
            holder.transform.SetParent(ctx.root.transform, false);
            var simplifier = holder.AddComponent<MeshiaCascadingAvatarMeshSimplifier>();
            simplifier.TargetTriangleCount = target;

            // RefreshEntries skips inactive objects, and the outfit menu leaves outfits inactive until
            // they are picked, so add every mesh ourselves. VRChat counts inactive meshes too.
            var renderers = ctx.root.GetComponentsInChildren<Renderer>(true)
                .Where(r => (r is SkinnedMeshRenderer || r is MeshRenderer) && Triangles(r) > 0 && !IsEditorOnly(r.transform))
                .ToList();
            // The body, face and skin-tight clothes (tights, socks, leggings) sit on top of each other: reduced
            // unevenly, one pokes through the other. They keep at least half their triangles; hair, tails,
            // props and loose clothes take the rest of the cut.
            var core = renderers.Where(IsCore).ToList();
            var others = renderers.Except(core).ToList();
            long coreTotal = core.Sum(r => (long)Triangles(r)), othersTotal = others.Sum(r => (long)Triangles(r));
            const float othersMin = 0.08f;
            var quality = (float)target / total;
            var coreQuality = othersTotal == 0 ? quality
                : Mathf.Clamp(Mathf.Max(Mathf.Min(0.5f, (target - othersTotal * othersMin) / Mathf.Max(1f, coreTotal)), quality), 0f, 1f);
            var othersQuality = othersTotal == 0 ? 1f : Mathf.Clamp((target - coreTotal * coreQuality) / othersTotal, othersMin, 1f);

            simplifier.Entries.Clear();
            foreach (var renderer in renderers)
            {
                var original = Triangles(renderer);
                var q = core.Contains(renderer) ? coreQuality : othersQuality;
                var entry = new MeshiaCascadingAvatarMeshSimplifierRendererEntry(renderer);
                // A little under the exact share, since some meshes cannot be reduced as far as asked.
                entry.TargetTriangleCount = Math.Max(1, (int)(original * q * 0.97f));
                // No holes: open edges (cuffs, hems, UV seams) stay where they are, the shape's curves are kept,
                // and collapses that would flip a face are refused.
                // Hair cards and props are open pieces by design, so only the closed surfaces keep their edges.
                var options = entry.Options;
                if (core.Contains(renderer))
                {
                    options.PreserveBorderEdges = true;
                    options.PreserveSurfaceCurvature = true;
                }
                options.MinNormalDot = 0.5f;
                entry.Options = options;
                simplifier.Entries.Add(entry);
            }
            EditorUtility.SetDirty(simplifier);

            ctx.result.Add(CheckSeverity.Ok,
                $"Meshia polygon reduction added: about {total:N0} → {target:N0} triangles at upload (body, face and tight clothes keep {coreQuality:P0}, other meshes {othersQuality:P0}; open edges kept so no holes; kept meshes: {string.Join(", ", core.Select(r => r.name))}). " +
                "Change the target in Preferences > Avatar Assembler, or per mesh on the \"Polygon Reduction\" object.");
        }

        private static readonly System.Text.RegularExpressions.Regex CoreName = new System.Text.RegularExpressions.Regex(
            @"body|face|head|skin|tights?|stocking|pantyhose|legging|socks?|knee|thigh|素体|体|顔|タイツ|ストッキング|ニーソ|靴下",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        private static bool IsCore(Renderer r) => CoreName.IsMatch(r.name) || (r is SkinnedMeshRenderer s && s.sharedMesh != null && CoreName.IsMatch(s.sharedMesh.name));

        private static bool IsEditorOnly(Transform t)
        {
            for (; t != null; t = t.parent)
                if (t.CompareTag("EditorOnly")) return true;
            return false;
        }

        private static int Triangles(Renderer r)
        {
            Mesh mesh = null;
            if (r is SkinnedMeshRenderer smr) mesh = smr.sharedMesh;
            else if (r is MeshRenderer) mesh = r.GetComponent<MeshFilter>()?.sharedMesh;
            if (mesh == null) return 0;
            var count = 0;
            for (var i = 0; i < mesh.subMeshCount; i++) count += (int)(mesh.GetIndexCount(i) / 3);
            return count;
        }
    }
}
