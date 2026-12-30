using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Dynamics.PhysBone.Components;

namespace Miffin.AvatarAssembler.VRChat
{
    /// <summary>
    /// Trims PhysBones and their colliders to the limits of the rank being generated. The bones that show
    /// the most (hair, tail, ears, skirt, chest) are kept first; the rest become still. Runs before AAO,
    /// so AAO can still merge what is left.
    /// </summary>
    public class PhysBoneBudget : IAvatarPostProcessor
    {
        public int Order => 150;

        private static readonly string[] Important =
        {
            "hair", "kami", "é«ª", "ahoge", "ã‚¢ãƒ›æ¯›", "tail", "shippo", "å°»å°¾", "ã—ã£ã½", "ear", "mimi", "è€³",
            "skirt", "ã‚¹ã‚«ãƒ¼ãƒˆ", "breast", "bust", "chest", "oppai", "èƒ¸", "twin", "pony", "side", "back",
        };

        public void Process(AssembleContext ctx)
        {
            var budget = RankContext.Current;
            if (budget == null || budget.Unlimited || ctx.target == null || ctx.target.Target != AvatarTargets.PcVrchat)
                return;

            var maxPhysBones = budget.physBones - ctx.reservedPhysBones;
            var maxTransforms = budget.physBoneTransforms - ctx.reservedPhysBoneTransforms;
            var maxColliders = budget.colliders - ctx.reservedColliders;
            var maxChecks = budget.collisionChecks - ctx.reservedCollisionChecks;
            var all = ctx.root.GetComponentsInChildren<VRCPhysBone>(true).Where(pb => !ctx.keep.Contains(pb)).ToArray();
            var scored = all.Select(pb => new { pb, transforms = AffectedTransforms(pb), weight = Weight(pb) })
                .OrderByDescending(x => x.weight)
                .ThenBy(x => x.transforms)
                .ToList();

            var kept = new List<VRCPhysBone>();
            var transformsUsed = 0;
            foreach (var x in scored)
            {
                if (kept.Count >= maxPhysBones) break;
                if (transformsUsed + x.transforms > maxTransforms) continue;
                kept.Add(x.pb);
                transformsUsed += x.transforms;
            }

            var removed = 0;
            foreach (var pb in all)
            {
                if (kept.Contains(pb)) continue;
                Remove(pb);
                removed++;
            }

            // Colliders: keep the ones the kept bones use most, up to the limit.
            var uses = new Dictionary<VRCPhysBoneColliderBase, int>();
            foreach (var pb in kept)
                foreach (var c in pb.colliders.Where(c => c != null))
                    uses[c] = uses.TryGetValue(c, out var n) ? n + 1 : 1;
            var keptColliders = new HashSet<VRCPhysBoneColliderBase>(
                uses.OrderByDescending(kv => kv.Value).Take(maxColliders).Select(kv => kv.Key));
            foreach (var pb in kept)
            {
                pb.colliders.RemoveAll(c => c == null || !keptColliders.Contains(c));
                EditorUtility.SetDirty(pb);
            }

            // Collision checks: drop colliders from the bones that cost the most until it fits.
            int Checks() => kept.Sum(pb => AffectedTransforms(pb) * pb.colliders.Count);
            foreach (var pb in kept.OrderByDescending(pb => AffectedTransforms(pb) * pb.colliders.Count).ToList())
            {
                if (Checks() <= maxChecks) break;
                pb.colliders.Clear();
                EditorUtility.SetDirty(pb);
            }

            var stillUsed = new HashSet<VRCPhysBoneColliderBase>(kept.SelectMany(pb => pb.colliders).Where(c => c != null));
            var removedColliders = 0;
            foreach (var c in ctx.root.GetComponentsInChildren<VRCPhysBoneCollider>(true))
            {
                if (stillUsed.Contains(c) || ctx.keep.Contains(c)) continue;
                Remove(c);
                removedColliders++;
            }

            ctx.result.Add(CheckSeverity.Ok,
                $"{budget.name} PhysBone budget: kept {kept.Count} of {all.Length} PhysBones ({transformsUsed} bones moving, limit {maxTransforms}) " +
                $"and {stillUsed.Count} colliders; {removed} PhysBones and {removedColliders} colliders removed in this scene only." +
                (ctx.reservedPhysBones > 0 ? $" Room for {ctx.reservedPhysBones} chest PhysBones was set aside." : ""));
        }

        internal static void Remove(Component c)
        {
            if (c == null) return;
            try
            {
                UnityEngine.Object.DestroyImmediate(c);
            }
            catch (Exception)
            {
                // Unity refuses to remove some components from inside a prefab instance; unpack it and retry.
                var outer = PrefabUtility.GetOutermostPrefabInstanceRoot(c.gameObject);
                if (outer != null) PrefabUtility.UnpackPrefabInstance(outer, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                UnityEngine.Object.DestroyImmediate(c);
            }
        }

        private static Transform RootOf(VRCPhysBone pb) => pb.rootTransform != null ? pb.rootTransform : pb.transform;

        private static int Weight(VRCPhysBone pb)
        {
            var t = RootOf(pb);
            var name = ((t != null ? t.name : "") + "/" + pb.gameObject.name).ToLowerInvariant();
            return Important.Any(k => name.Contains(k)) ? 2 : 1;
        }

        /// <summary>Transforms the PhysBone moves: its root and everything under it, minus ignored branches.</summary>
        public static int AffectedTransforms(VRCPhysBone pb)
        {
            var root = RootOf(pb);
            if (root == null) return 0;
            var ignored = new HashSet<Transform>(pb.ignoreTransforms.Where(t => t != null));
            var count = 0;
            var stack = new Stack<Transform>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var t = stack.Pop();
                if (ignored.Contains(t)) continue;
                count++;
                foreach (Transform child in t) stack.Push(child);
            }
            return count;
        }
    }
}
