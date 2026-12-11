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
    /// The leaves furthest from the root go first (hair and skirt tips, end bones, twist and helper bones).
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

            var protectedSet = new HashSet<Transform>(joined) { root, armature };
            foreach (HumanBodyBones hb in Enum.GetValues(typeof(HumanBodyBones)))
            {
                if (hb == HumanBodyBones.LastBone) continue;
                var t = animator.GetBoneTransform(hb);
                if (t != null) protectedSet.Add(t);
            }
            foreach (var pb in ctx.root.GetComponentsInChildren<VRCPhysBone>(true))
            {
                var start = pb.rootTransform != null ? pb.rootTransform : pb.transform;
                foreach (var t in start.GetComponentsInChildren<Transform>(true)) protectedSet.Add(t);
            }

            var animatedNames = new HashSet<string>();
            var controllers = new HashSet<RuntimeAnimatorController>();
            foreach (var c in ctx.root.GetComponentsInChildren<Component>(true))
            {
                if (c == null) continue;
                if (c is Transform) continue;
                if (!(c is SkinnedMeshRenderer) && !(c is Animator && c.gameObject == ctx.root))
                    protectedSet.Add(c.transform);
                if (c is SkinnedMeshRenderer) continue;
                var so = new SerializedObject(c);
                var it = so.GetIterator();
                while (it.Next(true))
                {
                    if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                    var o = it.objectReferenceValue;
                    if (o is Transform rt) protectedSet.Add(rt);
                    else if (o is GameObject go) protectedSet.Add(go.transform);
                    else if (o is RuntimeAnimatorController rac) controllers.Add(rac);
                }
            }
            foreach (var rac in controllers)
                foreach (var clip in rac.animationClips)
                {
                    if (clip == null) continue;
                    foreach (var binding in AnimationUtility.GetCurveBindings(clip).Concat(AnimationUtility.GetObjectReferenceCurveBindings(clip)))
                        if (!string.IsNullOrEmpty(binding.path)) animatedNames.Add(binding.path.Split('/').Last());
                }

            // A bone can go only if nothing under it (or itself) is protected.
            var blocked = new HashSet<Transform>();
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (!protectedSet.Contains(t) && !animatedNames.Contains(t.name)) continue;
                for (var p = t; p != null; p = p.parent) if (!blocked.Add(p)) break;
            }

            var picked = used.Where(t => t != null && !blocked.Contains(t) && t.IsChildOf(root))
                .OrderByDescending(Depth).ThenBy(t => t.name)
                .Take(need).ToList();
            foreach (var t in picked)
            {
                var comp = t.gameObject.AddComponent(mergeType);
                var so = new SerializedObject(comp);
                var avoid = so.FindProperty("avoidNameConflict");
                if (avoid != null) { avoid.boolValue = true; so.ApplyModifiedPropertiesWithoutUndo(); }
            }

            var after = used.Count - picked.Count;
            ctx.result.Add(after <= b.bones ? CheckSeverity.Ok : CheckSeverity.Warning,
                $"{b.name} bone budget: {picked.Count} bone(s) merged into their parents at upload, weights moved with them " +
                $"({used.Count} -> about {after}, limit {b.bones}). Humanoid and tracking bones kept." +
                (after > b.bones ? " The rest are humanoid, animated or PhysBone bones, which are kept so tracking and animations still work." : ""));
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
