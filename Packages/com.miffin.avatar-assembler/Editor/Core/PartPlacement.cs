using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Miffin.AvatarAssembler
{
    /// <summary>The avatar's head, face, back, ears and tail as points, measured before any part is put on it.</summary>
    public class AvatarShape
    {
        public Transform root, headBone;
        /// <summary>1 for an avatar of 1.4 m.</summary>
        public float k = 1f;
        public Vector3 head, eyes;
        /// <summary>Skin and hair of the head, without hats; its skin only; skin of the body.</summary>
        public readonly List<Vector3> onHead = new List<Vector3>(), face = new List<Vector3>(), body = new List<Vector3>();
        /// <summary>Where its own tail begins, and how high and how far forward its own ears are fixed.</summary>
        public Vector3? tailStart, earRoot;

        private static readonly Regex FaceShape = new Regex(@"blink|vrc\.v_|mouth|まばたき|口", RegexOptions.IgnoreCase);
        private static readonly Regex FaceName = new Regex(@"face|head|body|顔|素体", RegexOptions.IgnoreCase);
        private static readonly Regex EyeName = new Regex(@"(?<![a-z])(eyes?|iris|pupils?|hitomi)(?![a-z])|瞳|目", RegexOptions.IgnoreCase);

        /// <summary>World to avatar space (without the avatar's scale) and back.</summary>
        public Vector3 In(Vector3 world) => Quaternion.Inverse(root.rotation) * (world - root.position);
        public Vector3 Out(Vector3 p) => root.position + root.rotation * p;

        /// <summary>Null when the avatar has no humanoid head to go by.</summary>
        public static AvatarShape Measure(GameObject avatar)
        {
            var animator = avatar.GetComponent<Animator>();
            var headBone = animator != null && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Head) : null;
            if (headBone == null) return null;
            var shape = new AvatarShape { root = avatar.transform, headBone = headBone };
            shape.head = shape.In(headBone.position);
            shape.k = Mathf.Max(0.3f, shape.head.y * 1.15f) / 1.4f;
            var hips = animator.GetBoneTransform(HumanBodyBones.Hips);

            var all = avatar.GetComponentsInChildren<Transform>(true).Where(t => t != avatar.transform).ToList();
            var slotOf = PartReplacer.SlotsOfBones(avatar.transform, all);
            var iris = new List<Vector3>();
            foreach (var smr in avatar.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                var mesh = smr.sharedMesh;
                if (mesh == null || PropRules.IsEditorOnly(smr.transform)) continue;
                var (verts, _) = HiddenSurfaceRemover.Baked(smr);
                var weights = mesh.boneWeights;
                if (weights.Length != verts.Length) continue;
                var bones = smr.bones;
                var named = PartSlots.Match(smr.name);
                var isFace = named == PartSlot.None && (FaceName.IsMatch(smr.name) || Enumerable.Range(0, mesh.blendShapeCount).Any(i => FaceShape.IsMatch(mesh.GetBlendShapeName(i))));
                var isBody = named == PartSlot.None && HiddenSurfaceRemover.IsBodyMesh(smr.name);
                var onHeadBone = bones.Select(b => b != null && b.IsChildOf(headBone)).ToArray();
                var slotOfBone = bones.Select(b => b != null && slotOf.TryGetValue(b, out var s) ? s : PartSlot.None).ToArray();
                for (var i = 0; i < verts.Length; i++)
                {
                    var bone = weights[i].boneIndex0;
                    if (bone < 0 || bone >= bones.Length) continue;
                    var p = shape.In(verts[i]);
                    var slots = slotOfBone[bone] != PartSlot.None ? slotOfBone[bone] : named;
                    if (onHeadBone[bone] && (slots & (PartSlot.Ears | PartSlot.Horns)) == 0)
                    {
                        if (isFace || slots == PartSlot.Hair) shape.onHead.Add(p);
                        if (isFace && slots == PartSlot.None) shape.face.Add(p);
                    }
                    else if (isBody && slots == PartSlot.None) shape.body.Add(p);
                }
                if (isFace || EyeName.IsMatch(smr.name))
                    for (var s = 0; s < mesh.subMeshCount && s < smr.sharedMaterials.Length; s++)
                        if (smr.sharedMaterials[s] != null && EyeName.IsMatch(smr.sharedMaterials[s].name))
                            iris.AddRange(mesh.GetIndices(s).Distinct().Select(v => shape.In(verts[v])));
                foreach (var b in bones)
                {
                    // The bone at each side nearest the middle; a shared root sits in the middle itself.
                    if (b != null && slotOf.TryGetValue(b, out var ear) && (ear & (PartSlot.Ears | PartSlot.Horns)) != 0)
                    {
                        var at = shape.In(b.position);
                        var out1 = Mathf.Abs(at.x - shape.head.x);
                        if (out1 > 0.01f * shape.k && (shape.earRoot == null || out1 < Mathf.Abs(shape.earRoot.Value.x - shape.head.x))) shape.earRoot = at;
                    }
                    if (hips != null && b != null && slotOf.TryGetValue(b, out var tail) && tail == PartSlot.Tail)
                    {
                        var at = shape.In(b.position);
                        var middle = shape.In(hips.position);
                        if (shape.tailStart == null || (at - middle).sqrMagnitude < (shape.tailStart.Value - middle).sqrMagnitude) shape.tailStart = at;
                    }
                }
            }

            var left = animator.GetBoneTransform(HumanBodyBones.LeftEye);
            var right = animator.GetBoneTransform(HumanBodyBones.RightEye);
            if (left != null && right != null) shape.eyes = shape.In((left.position + right.position) / 2f);
            else if (iris.Count > 0) shape.eyes = new Vector3(shape.head.x, (iris.Min(p => p.y) + iris.Max(p => p.y)) / 2f, iris.Average(p => p.z));
            else shape.eyes = shape.head + new Vector3(0, 0.06f, 0.05f) * shape.k;
            // Human ears, at the sides of the head, say nothing about where animal ears go.
            if (shape.earRoot != null && shape.earRoot.Value.y < shape.eyes.y + 0.02f * shape.k) shape.earRoot = null;
            return shape;
        }
    }

    /// <summary>Which bone an add-on part follows, and where it goes, when it has no armature to match with the avatar's.</summary>
    public static class PartPlacement
    {
        /// <summary>The avatar that parts are being put on.</summary>
        public static AvatarShape Avatar;

        private static readonly Regex Glasses = new Regex(@"(sun|eye)?glasses|eyewear|goggles?|rimless|megane|眼鏡|メガネ|めがね|サングラス|ゴーグル", RegexOptions.IgnoreCase);

        private static readonly (HumanBodyBones bone, Regex name)[] BoneNames =
        {
            (HumanBodyBones.Head, BoneName("head")),
            (HumanBodyBones.Neck, BoneName("neck")),
            (HumanBodyBones.Chest, BoneName("(upper[_ .]?)?chest")),
            (HumanBodyBones.Spine, BoneName("spine")),
            (HumanBodyBones.LeftHand, BoneName(@"(left[_ .]?(hand|wrist)|(hand|wrist)[_ .]?(l|left)|l[_ .](hand|wrist))")),
            (HumanBodyBones.RightHand, BoneName(@"(right[_ .]?(hand|wrist)|(hand|wrist)[_ .]?(r|right)|r[_ .](hand|wrist))")),
        };

        private static Regex BoneName(string name) => new Regex(@"^(.*[_ .:|])?" + name + @"([_ .]?(root|bone|joint|\d+))?$", RegexOptions.IgnoreCase);

        public static bool IsGlasses(GameObject part, RecipePart recipe) =>
            recipe.slots == PartSlot.None && (Glasses.IsMatch(part.name) || Glasses.IsMatch(System.IO.Path.GetFileName(recipe.libraryPath ?? "")) ||
                                              part.GetComponentsInChildren<Renderer>(true).Any(r => Glasses.IsMatch(r.name)));

        /// <summary>The topmost of the part's own bones that is named like one of the avatar's.</summary>
        public static Transform OwnBone(GameObject part, out HumanBodyBones human)
        {
            human = HumanBodyBones.LastBone;
            var bones = new HashSet<Transform>();
            foreach (var smr in part.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                foreach (var b in smr.bones)
                    for (var t = b; t != null && t != part.transform; t = t.parent) bones.Add(t);
            foreach (var t in part.GetComponentsInChildren<Transform>(true))
            {
                if (!bones.Contains(t)) continue;
                foreach (var (bone, name) in BoneNames)
                    if (name.IsMatch(t.name)) { human = bone; return t; }
            }
            return null;
        }

        /// <summary>The bone to follow, or null when nothing says where the part belongs.</summary>
        public static HumanBodyBones? BoneFor(GameObject part, RecipePart recipe)
        {
            // A set in one prefab without an armature can only follow one bone; its ears are what people look at.
            if ((recipe.slots & (PartSlot.Ears | PartSlot.Horns | PartSlot.Hair)) != 0) return HumanBodyBones.Head;
            if ((recipe.slots & PartSlot.Wings) != 0) return HumanBodyBones.Chest;
            if ((recipe.slots & PartSlot.Tail) != 0) return HumanBodyBones.Hips;
            if (IsGlasses(part, recipe)) return HumanBodyBones.Head;
            return OwnBone(part, out var human) != null ? human : (HumanBodyBones?)null;
        }

        /// <summary>
        /// Fits a part that was not made for this avatar: puts it where it belongs and scales it when needed. Returns
        /// what was done, or null when it was left as its maker placed it.
        /// </summary>
        public static string Place(GameObject avatarRoot, GameObject part, RecipePart recipe, Transform bone)
        {
            if (recipe.madeForAvatar) return null;
            var shape = Avatar != null && Avatar.root == avatarRoot.transform ? Avatar : AvatarShape.Measure(avatarRoot);
            if (shape == null) return null;
            var points = Points(part).Select(shape.In).ToList();
            if (points.Count == 0) return null;

            var slots = recipe.slots;
            PartFit.Fit? fit = null;
            var firstBone = part.GetComponentsInChildren<SkinnedMeshRenderer>(true).SelectMany(r => r.bones).Where(x => x != null)
                .OrderByDescending(x => shape.In(x.position).z).FirstOrDefault();
            var root = firstBone != null ? shape.In(firstBone.position) : (Vector3?)null;
            if (IsGlasses(part, recipe)) fit = PartFit.Glasses(points, shape.face, shape.eyes, shape.head, shape.k);
            else if (PartSlots.Only(slots, PartSlot.Ears | PartSlot.Horns))
            {
                // Chains and studs hang lower than the ears, so only the biggest mesh is measured.
                var biggest = part.GetComponentsInChildren<Renderer>(true).Where(r => !PropRules.IsEditorOnly(r.transform)).OrderByDescending(PropRules.Triangles).First();
                var itsHead = OwnBone(part, out var which);
                var height = itsHead != null && which == HumanBodyBones.Head ? shape.In(itsHead.position).y : 0f;
                var scale = height > 0.5f && height < 2f ? Mathf.Clamp(shape.head.y / height, 0.6f, 1.6f) : 1f;
                fit = PartFit.OnHead(Points(biggest).Select(shape.In).ToList(), scale, height > 0f ? shape.In(itsHead.position) : (Vector3?)null, shape.earRoot, shape.onHead, shape.head, shape.k);
            }
            else if (slots == PartSlot.Tail) fit = PartFit.OnBack(points, root, shape.tailStart ?? shape.In(bone.position) + Vector3.up * (0.02f * shape.k), shape.body, shape.k);
            else if (slots == PartSlot.Wings) fit = PartFit.OnBack(points, null, shape.In(bone.position), shape.body, shape.k);

            if (fit == null)
            {
                // Nothing to measure by: its own head (or other) bone goes onto the avatar's.
                var own = OwnBone(part, out var human);
                var animator = avatarRoot.GetComponent<Animator>();
                if (own != null && animator != null && animator.GetBoneTransform(human) == bone)
                    fit = new PartFit.Fit { scale = 1f, from = shape.In(own.position), to = shape.In(bone.position) };
                else fit = Near(points, slots, shape, shape.In(bone.position));
            }
            if (fit == null || fit.Value.Small(recipe.fromAvatarFolder ? 3f * shape.k : shape.k)) return null;

            var f = fit.Value;
            var moved = (f.Apply(PartFit.Mean(points)) - PartFit.Mean(points)).magnitude;
            var t = part.transform;
            t.position = shape.Out(f.Apply(shape.In(t.position)));
            t.localScale *= f.scale;
            EditorUtility.SetDirty(t);
            return $"moved {moved * 100f:0} cm" + (Mathf.Abs(f.scale - 1f) > 0.01f ? $" and scaled to {f.scale * 100f:0}%" : "");
        }

        /// <summary>Only when the part sits far from its bone: about the right place.</summary>
        private static PartFit.Fit? Near(List<Vector3> points, PartSlot slots, AvatarShape shape, Vector3 bone)
        {
            var bounds = new Bounds(points[0], Vector3.zero);
            foreach (var p in points) bounds.Encapsulate(p);
            if (Vector3.Distance(bounds.ClosestPoint(bone), bone) < 0.35f * shape.k) return null;
            Vector3 to;
            if ((slots & (PartSlot.Ears | PartSlot.Horns)) != 0) to = bone + Vector3.up * (0.18f * shape.k);
            else if ((slots & PartSlot.Hair) != 0) to = bone + Vector3.up * (0.08f * shape.k);
            else to = bone + Vector3.back * (0.1f * shape.k + bounds.extents.z);
            return new PartFit.Fit { scale = 1f, from = bounds.center, to = to };
        }

        /// <summary>Every drawn point of the part, in world space.</summary>
        internal static IEnumerable<Vector3> Points(GameObject part) =>
            part.GetComponentsInChildren<Renderer>(true).Where(r => !PropRules.IsEditorOnly(r.transform)).SelectMany(Points);

        private static IEnumerable<Vector3> Points(Renderer r)
        {
            var smr = r as SkinnedMeshRenderer;
            var mesh = smr != null ? smr.sharedMesh : r is MeshRenderer ? r.GetComponent<MeshFilter>()?.sharedMesh : null;
            if (mesh == null) return Enumerable.Empty<Vector3>();
            var verts = smr != null ? HiddenSurfaceRemover.Baked(smr).verts : mesh.vertices.Select(r.transform.TransformPoint).ToArray();
            // Points left over after a piece was taken out don't count.
            return Enumerable.Range(0, mesh.subMeshCount).SelectMany(s => mesh.GetIndices(s)).Distinct().Select(v => verts[v]).ToList();
        }
    }

    /// <summary>
    /// Many packages are a set ("mouse set": ears, tail and a bow). When only some of it was picked, the rest is taken
    /// out of the placed copy: separate objects by name, and whole pieces out of a copy of a shared mesh.
    /// </summary>
    public static class PartStripper
    {
        // A "tail ribbon" isn't a tail, but it goes with one.
        private static readonly Regex Trimmings = new Regex(@"ribbons?|bows?|rings?|accessor(y|ies)|acc(?![a-z])", RegexOptions.IgnoreCase);

        public static void TakeOutUnpicked(GameObject part, RecipePart recipe, AvatarRecipe owner, GenerateResult result)
        {
            var wanted = recipe.slots;
            if (wanted == PartSlot.None || recipe.kind == AssetKind.Outfit) return;
            var unwanted = PartSlot.None;
            foreach (PartSlot s in Enum.GetValues(typeof(PartSlot))) unwanted |= s;
            unwanted &= ~wanted;

            var own = part.GetComponentsInChildren<Transform>(true).Where(t => t != part.transform).ToList();
            var slotOf = PartReplacer.SlotsOfBones(part.transform, own);
            var renderers = part.GetComponentsInChildren<Renderer>(true).Where(r => r is SkinnedMeshRenderer || r is MeshRenderer).ToList();
            var gone = new List<string>();

            var byName = renderers.Where(r => PartSlots.Only(PartSlots.Match(Trimmings.Replace(r.name, " ")), unwanted)).ToList();
            if (byName.Count == renderers.Count) return; // The picked type was set by hand, and the names say otherwise: trust the person.

            var head = PartPlacement.OwnBone(part, out var human);
            var headHeight = head != null && human == HumanBodyBones.Head ? head.position.y - part.transform.position.y : 0f;
            var cuts = new List<(Renderer r, Mesh source, bool[] remove, int count)>();
            var joined = false;
            foreach (var r in renderers.Except(byName))
            {
                var smr = r as SkinnedMeshRenderer;
                var mesh = smr != null ? smr.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh == null) continue;
                var remove = new bool[mesh.vertexCount];
                if (smr != null)
                {
                    var byBone = PartReplacer.Pieces(smr, slotOf, unwanted);
                    if (byBone != null)
                    {
                        joined |= byBone.joinedSlots != PartSlot.None;
                        for (var i = 0; i < remove.Length; i++) remove[i] = byBone.remove[i];
                    }
                }
                var submeshes = Enumerable.Range(0, mesh.subMeshCount).Where(s => mesh.GetTopology(s) == MeshTopology.Triangles).Select(s => mesh.GetTriangles(s)).ToList();
                if (headHeight > 0.2f)
                {
                    var verts = (smr != null ? HiddenSurfaceRemover.Baked(smr).verts : mesh.vertices.Select(r.transform.TransformPoint))
                        .Select(v => v - part.transform.position).ToArray();
                    var far = PartFit.OtherEnd(verts, submeshes, wanted, headHeight, out var bothEnds);
                    joined |= bothEnds;
                    for (var i = 0; i < remove.Length; i++) remove[i] |= far[i];
                }
                var count = submeshes.Sum(t => (t.Length - MeshIslands.Without(t, remove).Length) / 3);
                if (count > 0) cuts.Add((r, mesh, remove, count));
            }
            // Never take everything: then the guess is wrong, not the pick.
            var total = renderers.Except(byName).Sum(PropRules.Triangles);
            if (cuts.Sum(c => c.count) >= total) cuts.Clear();

            foreach (var r in byName)
            {
                gone.Add(r.name);
                if (r.transform.childCount == 0)
                {
                    r.gameObject.SetActive(false);
                    r.gameObject.tag = "EditorOnly";
                }
                else UnityEngine.Object.DestroyImmediate(r);
            }
            var folder = $"{RankContext.OutputFolder ?? TargetSceneUtility.RecipeFolder(owner)}/Parts_{RankContext.Current?.name ?? "All"}";
            foreach (var (r, source, remove, count) in cuts)
            {
                var mesh = UnityEngine.Object.Instantiate(source);
                mesh.name = source.name + "_picked";
                for (var s = 0; s < mesh.subMeshCount; s++)
                    if (mesh.GetTopology(s) == MeshTopology.Triangles) mesh.SetTriangles(MeshIslands.Without(mesh.GetTriangles(s), remove), s, false);
                TargetSceneUtility.EnsureFolder(folder);
                var path = $"{folder}/{TargetSceneUtility.SafeName(part.name + "_" + r.name)}.asset";
                AssetDatabase.DeleteAsset(path);
                AssetDatabase.CreateAsset(mesh, path);
                if (r is SkinnedMeshRenderer smr) smr.sharedMesh = mesh;
                else r.GetComponent<MeshFilter>().sharedMesh = mesh;
                EditorUtility.SetDirty(r);
                gone.Add($"{count:N0} triangles of {r.name}");
            }
            if (gone.Count > 0)
            {
                PartReplacer.RemovePhysics(own, renderers.Except(byName).ToList(), slotOf, unwanted);
                result.Add(CheckSeverity.Ok, $"Extra part {part.name}: only the {PartSlots.Label(wanted)} were picked, so the rest of the set was left out ({string.Join(", ", gone)}).");
            }
            if (joined)
                result.Add(CheckSeverity.Warning, $"Extra part {part.name}: only the {PartSlots.Label(wanted)} were picked, but another part is joined to them in one piece and could not be left out without a hole.");
        }
    }
}
