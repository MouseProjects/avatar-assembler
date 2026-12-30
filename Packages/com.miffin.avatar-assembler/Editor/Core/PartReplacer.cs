using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Miffin.AvatarAssembler
{
    /// <summary>
    /// "Replace the avatar's own": takes the base's ears, tail, hair, horns or wings off in this scene when an add-on
    /// takes their place. In order: separate objects are left out (EditorOnly); pieces modelled into another mesh are
    /// taken out of a copy of that mesh, whole pieces only; a "hide" blend shape is turned on. When the part is joined
    /// to the body none of that is safe, so it stays and the report says so. The imported avatar is never changed.
    /// </summary>
    public class PartReplacer : IAvatarPostProcessor
    {
        // Before the outfit menu, which skips objects that are switched off already.
        public int Order => -10;

        private static readonly Regex HideShape = new Regex(@"(?<![a-z])(off|hide|hidden|none|remove|delete)(?![a-z])|消|非表示|隠|無し|なし", RegexOptions.IgnoreCase);

        public void Process(AssembleContext ctx)
        {
            var wanted = PartSlot.None;
            foreach (var p in ctx.parts)
                if (p.instance != null && p.part.Replaces && HasMesh(p.instance)) wanted |= p.part.slots;
            if (wanted == PartSlot.None) return;

            var root = ctx.root.transform;
            var placed = new HashSet<Transform>(ctx.parts.Where(p => p.instance != null).Select(p => p.instance.transform));
            var own = ctx.root.GetComponentsInChildren<Transform>(true).Where(t => t != root && !Under(t, placed)).ToList();
            var slotOf = SlotsOfBones(root, own);

            var found = PartSlot.None;
            var joined = PartSlot.None;
            var takenOff = new List<string>();

            // 1. Separate objects, and things fixed onto the part (a ribbon on the tail).
            var renderers = own.Select(t => t.GetComponent<Renderer>())
                .Where(r => r != null && !PropRules.IsEditorOnly(r.transform)).ToList();
            foreach (var r in renderers.ToList())
            {
                var slots = PartSlots.Match(r.name);
                if (slots == PartSlot.None && r.transform.parent != null) slotOf.TryGetValue(r.transform.parent, out slots);
                if (!PartSlots.Only(slots, wanted)) continue;
                Undo.RecordObject(r.gameObject, "Replace part");
                takenOff.Add(r.name);
                renderers.Remove(r);
                // Children (another mesh, a bone) may have to stay, so only a leaf object is switched off whole.
                if (r.transform.childCount == 0)
                {
                    r.gameObject.SetActive(false);
                    r.gameObject.tag = "EditorOnly";
                }
                else Undo.DestroyObjectImmediate(r);
                found |= slots;
            }

            // 2. Pieces inside meshes that stay.
            var folder = $"{RankContext.OutputFolder ?? TargetSceneUtility.RecipeFolder(ctx.recipe)}/Parts_{RankContext.Current?.name ?? ctx.target.SceneSuffix}";
            var index = 0;
            foreach (var smr in renderers.OfType<SkinnedMeshRenderer>())
            {
                var picked = Pieces(smr, slotOf, wanted);
                if (picked == null) continue;
                joined |= picked.joinedSlots;
                if (picked.removedTriangles == 0) continue;
                var source = smr.sharedMesh;
                var mesh = UnityEngine.Object.Instantiate(source);
                mesh.name = source.name + "_parts";
                for (var s = 0; s < mesh.subMeshCount; s++)
                    if (mesh.GetTopology(s) == MeshTopology.Triangles)
                        mesh.SetTriangles(MeshIslands.Without(mesh.GetTriangles(s), picked.remove), s, false);
                TargetSceneUtility.EnsureFolder(folder);
                var path = $"{folder}/{index++:D2}_{TargetSceneUtility.SafeName(smr.name)}.asset";
                AssetDatabase.DeleteAsset(path);
                AssetDatabase.CreateAsset(mesh, path);
                Undo.RecordObject(smr, "Replace part");
                smr.sharedMesh = mesh;
                EditorUtility.SetDirty(smr);
                found |= picked.removedSlots;
                takenOff.Add($"{picked.removedTriangles:N0} triangles of {smr.name}");
            }

            // 3. A shape made for hiding the part.
            foreach (var smr in renderers.OfType<SkinnedMeshRenderer>().Where(r => r.sharedMesh != null))
            {
                for (var i = 0; i < smr.sharedMesh.blendShapeCount; i++)
                {
                    var name = smr.sharedMesh.GetBlendShapeName(i);
                    if (!HideShape.IsMatch(name) || !PartSlots.Only(PartSlots.Match(name), wanted & ~found)) continue;
                    smr.SetBlendShapeWeight(i, 100f);
                    ctx.keepShapes.Add(name);
                    found |= PartSlots.Match(name);
                    takenOff.Add($"{smr.name} shape {name}");
                }
            }

            var stopped = RemovePhysics(own, renderers, slotOf, found);

            if (found != PartSlot.None)
                ctx.result.Add(CheckSeverity.Ok, $"Replaced the avatar's own {PartSlots.Label(found)}. Taken off: {string.Join(", ", takenOff)}" +
                                                 (stopped > 0 ? $"; {stopped} PhysBone(s) of it removed." : "."));
            foreach (var slot in PartSlots.Each(wanted & ~found))
                ctx.result.Add(CheckSeverity.Warning, (joined & slot) != 0
                    ? $"Could not take off the avatar's own {PartSlots.Label(slot)}: they are joined to another mesh, and cutting them off would leave a hole. The new part was added next to them."
                    : $"The avatar has no {PartSlots.Label(slot)} of its own that could be found, so the new part was only added.");
        }

        private static bool HasMesh(GameObject go) => go.GetComponentsInChildren<Renderer>(true).Length > 0;

        private static bool Under(Transform t, HashSet<Transform> roots)
        {
            for (; t != null; t = t.parent)
                if (roots.Contains(t)) return true;
            return false;
        }

        /// <summary>Slots for each bone or group: its own name's, or else those of the nearest parent that has any.</summary>
        private static Dictionary<Transform, PartSlot> SlotsOfBones(Transform root, List<Transform> own)
        {
            var human = new HashSet<Transform>();
            var animator = root.GetComponent<Animator>();
            if (animator != null && animator.isHuman)
                for (var b = HumanBodyBones.Hips; b < HumanBodyBones.LastBone; b++)
                {
                    var t = animator.GetBoneTransform(b);
                    if (t != null) human.Add(t);
                }
            var result = new Dictionary<Transform, PartSlot>();
            // Parents come before their children in GetComponentsInChildren.
            foreach (var t in own)
            {
                if (human.Contains(t)) continue;
                var slots = PartSlots.Match(t.name);
                if (slots == PartSlot.None && t.parent != null) result.TryGetValue(t.parent, out slots);
                if (slots != PartSlot.None) result[t] = slots;
            }
            return result;
        }

        private static MeshIslands.Selection Pieces(SkinnedMeshRenderer smr, Dictionary<Transform, PartSlot> slotOf, PartSlot wanted)
        {
            var mesh = smr.sharedMesh;
            if (mesh == null) return null;
            var bones = smr.bones.Select(b => b != null && slotOf.TryGetValue(b, out var s) && PartSlots.Only(s, wanted) ? s : PartSlot.None).ToArray();
            if (bones.All(s => s == PartSlot.None)) return null;

            var boneWeights = mesh.boneWeights;
            if (boneWeights.Length != mesh.vertexCount) return null;
            var weights = new float[boneWeights.Length];
            var slots = new PartSlot[boneWeights.Length];
            for (var i = 0; i < boneWeights.Length; i++)
            {
                var w = boneWeights[i];
                Add(i, w.boneIndex0, w.weight0);
                Add(i, w.boneIndex1, w.weight1);
                Add(i, w.boneIndex2, w.weight2);
                Add(i, w.boneIndex3, w.weight3);
            }
            void Add(int vertex, int bone, float weight)
            {
                if (weight <= 0 || bone < 0 || bone >= bones.Length || bones[bone] == PartSlot.None) return;
                weights[vertex] += weight;
                slots[vertex] |= bones[bone];
            }

            var submeshes = Enumerable.Range(0, mesh.subMeshCount)
                .Where(s => mesh.GetTopology(s) == MeshTopology.Triangles).Select(s => mesh.GetTriangles(s)).ToList();
            return MeshIslands.Select(mesh.vertices, submeshes, weights, slots);
        }

        /// <summary>
        /// PhysBones that only moved the part that is gone. They would still count for the rank, and would fight the
        /// new part's own PhysBones when both use bones with the same names.
        /// </summary>
        private static int RemovePhysics(List<Transform> own, List<Renderer> kept, Dictionary<Transform, PartSlot> slotOf, PartSlot gone)
        {
            if (gone == PartSlot.None) return 0;
            var used = new HashSet<Transform>(kept.Where(r => !(r is SkinnedMeshRenderer)).Select(r => r.transform));
            foreach (var smr in kept.OfType<SkinnedMeshRenderer>()) UsedBones(smr, used);

            var removed = 0;
            foreach (var c in own.Where(t => t != null).SelectMany(t => t.GetComponents<Component>()).ToList())
            {
                // By name: this assembly also compiles without the VRChat SDK.
                if (c == null || c.GetType().Name != "VRCPhysBone") continue;
                var root = new SerializedObject(c).FindProperty("rootTransform")?.objectReferenceValue as Transform;
                if (root == null) root = c.transform;
                if (!slotOf.TryGetValue(root, out var slots) || !PartSlots.Only(slots, gone)) continue;
                if (used.Any(b => b != null && b.IsChildOf(root))) continue;
                Undo.DestroyObjectImmediate(c);
                removed++;
            }
            return removed;
        }

        private static void UsedBones(SkinnedMeshRenderer smr, HashSet<Transform> used)
        {
            var mesh = smr.sharedMesh;
            if (mesh == null) return;
            var bones = smr.bones;
            var weights = mesh.boneWeights;
            if (weights.Length == 0) return;
            var drawn = new bool[bones.Length];
            void Mark(int bone, float weight) { if (weight > 0 && bone >= 0 && bone < drawn.Length) drawn[bone] = true; }
            for (var s = 0; s < mesh.subMeshCount; s++)
                foreach (var v in mesh.GetIndices(s).Distinct())
                {
                    var w = weights[v];
                    Mark(w.boneIndex0, w.weight0);
                    Mark(w.boneIndex1, w.weight1);
                    Mark(w.boneIndex2, w.weight2);
                    Mark(w.boneIndex3, w.weight3);
                }
            for (var i = 0; i < bones.Length; i++)
                if (drawn[i] && bones[i] != null) used.Add(bones[i]);
        }
    }

    /// <summary>Which bone an add-on part belongs on, and where, when it has no armature of its own to match.</summary>
    public static class PartPlacement
    {
        public static HumanBodyBones BoneFor(PartSlot slots)
        {
            // A set in one prefab without an armature can only follow one bone; its ears are what people look at.
            if ((slots & (PartSlot.Ears | PartSlot.Horns | PartSlot.Hair)) != 0) return HumanBodyBones.Head;
            if ((slots & PartSlot.Wings) != 0) return HumanBodyBones.Chest;
            return HumanBodyBones.Hips;
        }

        /// <summary>
        /// Moves a part that was not made for this avatar (it sits far from its bone) to about the right place.
        /// Returns true when it moved; the person has to fine-tune it then.
        /// </summary>
        public static bool MoveNear(GameObject avatarRoot, GameObject part, PartSlot slots, Transform bone)
        {
            var renderers = part.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return false;
            var bounds = renderers[0].bounds;
            foreach (var r in renderers.Skip(1)) bounds.Encapsulate(r.bounds);

            var animator = avatarRoot.GetComponent<Animator>();
            var head = animator != null && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Head) : null;
            var height = head != null ? Mathf.Max(0.3f, (head.position.y - avatarRoot.transform.position.y) * 1.15f) : 1.4f;
            if (Vector3.Distance(bounds.ClosestPoint(bone.position), bone.position) < 0.25f * height) return false;

            var up = avatarRoot.transform.up;
            var back = -avatarRoot.transform.forward;
            Vector3 target;
            if ((slots & (PartSlot.Ears | PartSlot.Horns)) != 0) target = bone.position + up * (0.13f * height);
            else if ((slots & PartSlot.Hair) != 0) target = bone.position + up * (0.06f * height);
            else target = bone.position + back * (0.07f * height + bounds.extents.z);
            part.transform.position += target - bounds.center;
            return true;
        }
    }
}
