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
            if (BlenderOptimizer.Reduced == ctx.root) return;
            var target = rank != null ? rank.triangles : AssemblerSettings.instance.pcTriangleTarget;
            if (target <= 0) return;

            var total = ctx.root.GetComponentsInChildren<Renderer>(true)
                .Where(r => !IsEditorOnly(r.transform)).Sum(r => (long)Triangles(r));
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
            // The avatar and its clothes keep the best quality: props take the cut first (down to a fifth of
            // their triangles; bigger props were already left out by PropBudget), and only what is still over
            // comes off the avatar and clothes, evenly.
            var props = renderers.Where(r => PropRules.IsProp(r, ctx)).ToList();
            var main = renderers.Except(props).ToList();
            var core = main.Where(IsCore).ToList();
            long mainTotal = main.Sum(r => (long)Triangles(r)), propTotal = props.Sum(r => (long)Triangles(r));
            var propQuality = propTotal == 0 ? 1f : Mathf.Clamp((float)(target - mainTotal) / propTotal, PropBudget.PropMinQuality, 1f);
            var mainQuality = mainTotal == 0 ? 1f : Mathf.Clamp((target - propTotal * (propTotal == 0 ? 0 : propQuality)) / mainTotal, 0.05f, 1f);

            simplifier.Entries.Clear();
            foreach (var renderer in renderers)
            {
                var original = Triangles(renderer);
                var q = props.Contains(renderer) ? propQuality : mainQuality;
                var entry = new MeshiaCascadingAvatarMeshSimplifierRendererEntry(renderer);
                // A little under the exact share, since some meshes cannot be reduced as far as asked.
                // Meshes that keep their edges can't always go as low as asked, so ask a little lower.
                entry.TargetTriangleCount = Math.Max(1, (int)(original * q * 0.92f));
                // No holes: open edges (cuffs, hems, UV seams) stay where they are, the shape's curves are kept,
                // and collapses that would flip a face are refused.
                // Hair cards and props are open pieces by design, so only the closed surfaces keep their edges.
                var options = entry.Options;
                if (core.Contains(renderer)) options.PreserveBorderEdges = true;
                // The avatar and its clothes keep their shape (tails, hair and sleeves stay round).
                if (!props.Contains(renderer)) options.PreserveSurfaceCurvature = true;
                options.MinNormalDot = 0.5f;
                entry.Options = options;
                simplifier.Entries.Add(entry);
            }
            EditorUtility.SetDirty(simplifier);

            ctx.result.Add(CheckSeverity.Ok,
                $"Meshia polygon reduction added: about {total:N0} → {target:N0} triangles at upload (avatar and clothes keep {mainQuality:P0}, props {propQuality:P0}; body and tight clothes keep their open edges so no holes). " +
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
