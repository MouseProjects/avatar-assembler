using System;
using System.Linq;
using Anatawa12.AvatarOptimizer;
using UnityEditor;
using UnityEngine;

namespace Miffin.AvatarAssembler.AvatarOptimizer
{
    /// <summary>
    /// Adds AAO Trace And Optimize to the avatar root. At upload it removes unused bones, blend shapes,
    /// components and animator layers, merges meshes and materials where it safely can, and merges PhysBones.
    /// For the Excellent and Good scenes (one outfit, nothing toggled) it also adds a Merge Skinned Mesh over
    /// every visible mesh, so the avatar uploads as a single mesh.
    /// </summary>
    public class AaoOptimizer : IAvatarPostProcessor
    {
        public int Order => 100;

        public void Process(AssembleContext ctx)
        {
            if (!AssemblerSettings.instance.autoOptimize) return;
            if (RankContext.Current != null && RankContext.Current.keepBlendShapes) return;
            if (ctx.root.GetComponent<TraceAndOptimize>() == null)
                Undo.AddComponent<TraceAndOptimize>(ctx.root);
            ctx.result.Add(CheckSeverity.Ok,
                "AAO Trace And Optimize added: unused bones, blend shapes and layers are removed, and meshes, materials and PhysBones merged at upload.");

            var rank = RankContext.Current;
            if (rank == null || !rank.atlas) return;

            var sources = ctx.root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Where(r => r.sharedMesh != null && r.gameObject.activeInHierarchy && r.enabled && !IsEditorOnly(r.transform))
                .ToList();
            // A single-outfit rank wears one look: skinned meshes that start hidden (props and extras on
            // toggles) can't join the merge, so when they would push the rank over its skinned mesh limit they
            // are left out of this scene (tagged EditorOnly; their toggles do nothing here).
            if (rank.singleOutfit)
            {
                var hidden = ctx.root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Where(r => r.sharedMesh != null && !sources.Contains(r) && !IsEditorOnly(r.transform)).ToList();
                if (hidden.Count > 0 && Math.Min(sources.Count, 1) + hidden.Count > rank.skinnedMeshes)
                {
                    foreach (var r in hidden) r.gameObject.tag = "EditorOnly";
                    ctx.result.Add(CheckSeverity.Ok, $"{rank.name}: {hidden.Count} hidden mesh(es) on toggles left out of this scene to stay within {rank.skinnedMeshes} skinned mesh(es).");
                }
            }
            if (sources.Count < 2) return;

            var holder = new GameObject("Merged Mesh");
            Undo.RegisterCreatedObjectUndo(holder, "Merge meshes");
            holder.transform.SetParent(ctx.root.transform, false);
            holder.AddComponent<SkinnedMeshRenderer>();
            var merge = holder.AddComponent<MergeSkinnedMesh>();
            merge.Initialize(1);
            foreach (var r in sources) merge.SourceSkinnedMeshRenderers.Add(r);
            EditorUtility.SetDirty(merge);
            ctx.result.Add(CheckSeverity.Ok, rank.singleOutfit
                ? $"{rank.name}: AAO Merge Skinned Mesh combines {sources.Count} meshes into one at upload."
                : $"{rank.name}: AAO Merge Skinned Mesh combines the {sources.Count} always-visible meshes at upload; outfits on toggles stay separate meshes so they can still switch.");
        }

        private static bool IsEditorOnly(Transform t)
        {
            for (; t != null; t = t.parent)
                if (t.CompareTag("EditorOnly")) return true;
            return false;
        }
    }
}
