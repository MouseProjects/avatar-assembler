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
            var quality = (float)target / total;
            simplifier.Entries.Clear();
            foreach (var renderer in ctx.root.GetComponentsInChildren<Renderer>(true))
            {
                if (!(renderer is SkinnedMeshRenderer || renderer is MeshRenderer)) continue;
                var original = Triangles(renderer);
                if (original == 0 || IsEditorOnly(renderer.transform)) continue;
                var entry = new MeshiaCascadingAvatarMeshSimplifierRendererEntry(renderer);
                // A little under the exact share, since some meshes cannot be reduced as far as asked.
                entry.TargetTriangleCount = Math.Max(1, (int)(original * quality * 0.97f));
                simplifier.Entries.Add(entry);
            }
            EditorUtility.SetDirty(simplifier);

            ctx.result.Add(CheckSeverity.Ok,
                $"Meshia polygon reduction added: about {total:N0} → {target:N0} triangles at upload ({quality:P0} of each mesh, hands kept sharp). " +
                "Change the target in Preferences > Avatar Assembler, or per mesh on the \"Polygon Reduction\" object.");
        }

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
