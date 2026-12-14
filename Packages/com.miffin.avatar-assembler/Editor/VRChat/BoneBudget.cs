using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Dynamics.PhysBone.Components;

namespace Miffin.AvatarAssembler.VRChat
{
    /// <summary>
    /// Brings the bone count under the rank's limit with AAO Merge Bone: a merged bone's weights move to its
    /// parent at upload (AAO rewrites the weights and bind poses, so the mesh deforms the same way, just
    /// without that bone). Only for the ranked scenes; the Full scene keeps every bone.
    /// Never merged: humanoid bones (VRChat's full body, finger and eye tracking use them) and their parents,
    /// bones that still have PhysBones moving them, bones any component points at (constraints, contacts,
    /// Modular Avatar, eye look), bones that animations move, and bones with components on them.
    /// Bones nothing moves go first (lossless); if that is not enough, bones that animations only pose go too,
    /// furthest from the root first, and those poses are dropped in that scene. Scale and on/off toggles are kept.
    /// </summary>
    public class BoneBudget : IAvatarPostProcessor
    {
        public int Order => 170;
        private const int Margin = 5;

        public void Process(AssembleContext ctx)
        {
            var b = RankContext.Current;
            if (b == null || b.Unlimited || b.bones <= 0 || ctx.target == null || ctx.target.Target != AvatarTargets.PcVrchat)
                return;
            if (!AssemblerSettings.instance.autoOptimize) return;
            var mergeType = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("Anatawa12.AvatarOptimizer.MergeBone", false)).FirstOrDefault(t => t != null);
            if (mergeType == null) return;

            var root = ctx.root.transform;
            var animator = ctx.root.GetComponent<Animator>();
            if (animator == null || !animator.isHuman)
            {
                ctx.result.Add(CheckSeverity.Warning, $"{b.name} bone budget skipped: the avatar has no humanoid rig, so bones that tracking needs can't be told apart.");
                return;
            }

            // Bones that move a visible vertex: what is left after AAO removes the unused ones.
            var used = new HashSet<Transform>();
            foreach (var r in ctx.root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (r.sharedMesh == null || !r.enabled || !r.gameObject.activeInHierarchy || IsEditorOnly(r.transform)) continue;
                var bones = r.bones;
                var weighted = new bool[bones.Length];
                try
                {
                    foreach (var w in r.sharedMesh.GetAllBoneWeights())
                        if (w.weight > 0 && w.boneIndex < weighted.Length) weighted[w.boneIndex] = true;
                }
                catch (Exception) { for (var i = 0; i < weighted.Length; i++) weighted[i] = true; }
                for (var i = 0; i < bones.Length; i++)
                    if (bones[i] != null && weighted[i]) used.Add(bones[i]);
            }
            // Outfit bones with the same name as a body bone are joined onto it by Modular Avatar at upload,
            // so they are not bones of their own, and must not be merged (that would merge the body bone).
            var hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            var armature = hips != null && hips.parent != null ? hips.parent : root;
            var bodyNames = new HashSet<string>(armature.GetComponentsInChildren<Transform>(true).Select(x => x.name));
            var joined = new HashSet<Transform>(root.GetComponentsInChildren<Transform>(true)
                .Where(x => !x.IsChildOf(armature) && bodyNames.Contains(x.name)));
            used.ExceptWith(joined);
            var need = used.Count - b.bones;
            if (need <= 0) return;
            need += Margin;

            // hard: never merged (tracking, Modular Avatar joins, components that must stay).
            // soft: kept unless the rank can't be reached otherwise (PhysBones and constraints are then removed
            // in this scene only).
            var hard = new HashSet<Transform>(joined) { root, armature };
            foreach (HumanBodyBones hb in Enum.GetValues(typeof(HumanBodyBones)))
            {
                if (hb == HumanBodyBones.LastBone) continue;
                var t = animator.GetBoneTransform(hb);
                if (t != null) hard.Add(t);
            }
            var soft = new HashSet<Transform>();
            var droppers = new Dictionary<Transform, HashSet<Component>>();
            void Drop(Transform t, Component c)
            {
                soft.Add(t);
                if (!droppers.TryGetValue(t, out var set)) droppers[t] = set = new HashSet<Component>();
                set.Add(c);
            }
            foreach (var pb in ctx.root.GetComponentsInChildren<VRCPhysBone>(true))
            {
                var start = pb.rootTransform != null ? pb.rootTransform : pb.transform;
                foreach (var t in start.GetComponentsInChildren<Transform>(true)) Drop(t, pb);
            }

            var animatedNames = new HashSet<string>();
            var controllers = new HashSet<RuntimeAnimatorController>();
            foreach (var c in ctx.root.GetComponentsInChildren<Component>(true))
            {
                if (c == null) continue;
                if (c is Transform) continue;
                // PhysBones and colliders can always go; a constraint can go unless it drives a bone that must stay.
                var droppable = IsPhysBone(c) || (IsConstraint(c) && !hard.Contains(c.transform));
                if (c is SkinnedMeshRenderer || (c is Animator && c.gameObject == ctx.root)) { }
                else if (droppable) Drop(c.transform, c);
                else hard.Add(c.transform);
                if (c is SkinnedMeshRenderer) continue;
                var so = new SerializedObject(c);
                var it = so.GetIterator();
                while (it.Next(true))
                {
                    if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                    var o = it.objectReferenceValue;
                    var rt = o is Transform tr ? tr : o is GameObject go ? go.transform : null;
                    if (rt != null)
                    {
                        if (droppable) Drop(rt, c);
                        else hard.Add(rt);
                    }
                    else if (o is RuntimeAnimatorController rac) controllers.Add(rac);
                }
            }
            // Bones that animations only pose (rotate or move): merging them drops that pose in this scene.
            // Bones whose scale or on/off state is animated (toggles that hide things) are never merged.
            var posedNames = new HashSet<string>();
            foreach (var rac in controllers)
                foreach (var clip in rac.animationClips)
                {
                    if (clip == null) continue;
                    foreach (var binding in AnimationUtility.GetCurveBindings(clip).Concat(AnimationUtility.GetObjectReferenceCurveBindings(clip)))
                    {
                        if (string.IsNullOrEmpty(binding.path)) continue;
                        var name = binding.path.Split('/').Last();
                        if (binding.type == typeof(Transform) && IsPose(binding.propertyName)) posedNames.Add(name);
                        else animatedNames.Add(name);
                    }
                }

            bool Hard(Transform t) => hard.Contains(t) || animatedNames.Contains(t.name);

            // Pass 1: bones nothing moves on their own (no PhysBone, no animation, no constraint). They never move
            // relative to their parent, so merging them changes nothing you can see. All of them go.
            var blocked = Blocked(root, t => Hard(t) || soft.Contains(t) || posedNames.Contains(t.name));
            var picked = used.Where(t => t != null && !blocked.Contains(t) && t.IsChildOf(root)).ToList();
            var remaining = used.Count - picked.Count;

            // Pass 2: still over the limit, so drop animation poses on bones (tail and ear poses in expressions,
            // for example), furthest from the root first.
            var posed = 0;
            if (remaining > b.bones)
            {
                var blocked2 = Blocked(root, t => Hard(t) || soft.Contains(t));
                var extra = used.Where(t => t != null && !blocked2.Contains(t) && t.IsChildOf(root) && !picked.Contains(t))
                    .OrderByDescending(Depth).ThenBy(t => t.name)
                    .Take(remaining - b.bones + Margin).ToList();
                posed = extra.Count;
                picked.AddRange(extra);
                remaining -= extra.Count;
            }

            // Pass 3: still over, so bones moved by PhysBones or constraints go too, tips first. The PhysBones and
            // constraints on them are removed in this scene only; those parts stop swaying or following.
            var dropped = new HashSet<Component>();
            var moved = 0;
            if (remaining > b.bones)
            {
                var blocked3 = Blocked(root, Hard);
                var extra = used.Where(t => t != null && !blocked3.Contains(t) && t.IsChildOf(root) && !picked.Contains(t))
                    .OrderByDescending(Depth).ThenBy(t => t.name)
                    .Take(remaining - b.bones + Margin).ToList();
                foreach (var t in extra)
                    if (droppers.TryGetValue(t, out var set)) dropped.UnionWith(set);
                moved = extra.Count;
                picked.AddRange(extra);
                remaining -= extra.Count;
            }
            var physBones = dropped.Count(IsPhysBone);
            foreach (var c in dropped) RemoveComponent(c);

            foreach (var t in picked)
            {
                var comp = t.gameObject.AddComponent(mergeType);
                var so = new SerializedObject(comp);
                var avoid = so.FindProperty("avoidNameConflict");
                if (avoid != null) { avoid.boolValue = true; so.ApplyModifiedPropertiesWithoutUndo(); }
            }

            ctx.result.Add(remaining <= b.bones ? CheckSeverity.Ok : CheckSeverity.Warning,
                $"{b.name} bone budget: {picked.Count} bone(s) merged into their parents at upload, weights moved with them " +
                $"({used.Count} -> about {remaining}, limit {b.bones}). Humanoid and tracking bones kept." +
                (posed > 0 ? $" {posed} of them were posed by animations (for example tails in expressions); those poses are dropped in this scene only." : "") +
                (moved > 0 ? $" {moved} were moved by PhysBones or constraints; {physBones} PhysBone part(s) and {dropped.Count - physBones} constraint(s) removed in this scene only." : "") +
                (remaining > b.bones ? " The rest are humanoid bones, bones Modular Avatar joins, or bones toggles hide and show, which are kept so tracking and toggles still work." : ""));
        }

        private static bool IsPhysBone(Component c) => c.GetType().Name.Contains("PhysBone");
        private static bool IsConstraint(Component c) => c.GetType().Name.Contains("Constraint");

        private static void RemoveComponent(Component c)
        {
            if (c == null) return;
            try { UnityEngine.Object.DestroyImmediate(c); }
            catch (Exception)
            {
                // Unity refuses to remove some components inside a prefab instance; unpack the scene copy and retry.
                var outer = PrefabUtility.GetOutermostPrefabInstanceRoot(c.gameObject);
                if (outer != null) PrefabUtility.UnpackPrefabInstance(outer, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                UnityEngine.Object.DestroyImmediate(c);
            }
        }

        private static bool IsPose(string property) =>
            property.StartsWith("m_LocalRotation") || property.StartsWith("localEulerAngles") || property.StartsWith("m_LocalPosition");

        /// <summary>Every bone that is, or has under it, a bone that must stay.</summary>
        private static HashSet<Transform> Blocked(Transform root, Func<Transform, bool> keep)
        {
            var blocked = new HashSet<Transform>();
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (!keep(t)) continue;
                for (var p = t; p != null; p = p.parent) if (!blocked.Add(p)) break;
            }
            return blocked;
        }
        private static bool IsEditorOnly(Transform t)
        {
            for (; t != null; t = t.parent)
                if (t.CompareTag("EditorOnly")) return true;
            return false;
        }

        private static int Depth(Transform t)
        {
            var d = 0;
            for (; t.parent != null; t = t.parent) d++;
            return d;
        }
    }
}
