using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Dynamics.PhysBone.Components;

namespace Miffin.AvatarAssembler.VRChat
{
    /// <summary>
    /// Chest physics with Marshmallow PB (ましゅまろPB, by wataameya), from the person's own copy of it. Adds its
    /// setup object to the scene's avatar and fills it in the way its inspector would: the avatar's own preset when
    /// there is one, otherwise a fit measured from the chest mesh. Marshmallow PB does the rest when the avatar is
    /// built. Everything goes through reflection: it is a paid asset, so none of it is in Mouseembler, and projects
    /// without it still compile.
    /// It costs 18 PhysBones, which only the Poor and Full scenes have room for. The better ranks keep the avatar's
    /// own chest PhysBones.
    /// </summary>
    public class MarshmallowSetup : IAvatarPostProcessor
    {
        // After the outfit menu and effects budget, before the PhysBone (150) and bone (170) budgets.
        public int Order => 140;

        private const string ComponentType = "wataameya.marshmallow_PB.ndmf.marshmallow_PB_MA";
        private const string SetupPrefabGuid = "de8d01d793cb1ec4facf5b6c151ae0d3";
        private const string SetupPrefabPath = "Assets/marshmallow_PB/marshmallow_PB_Setup.prefab";
        private const string SetupVersion = "2.0";
        /// <summary>"Bouncy (Normal)", the feel a new setup gets in its inspector.</summary>
        private const int DefaultFeel = 7;

        /// <summary>Where the chest wall lies among the breast's edge skin, from the back (0) to the front (1).</summary>
        private const float EdgeDepth = .15f;

        // What a finished setup uses on the avatar (version 2.0.6).
        private const int PhysBones = 18, Transforms = 32, Colliders = 21, CollisionChecks = 48;

        private static readonly Regex BreastName = new Regex(@"breast|bust|boob|oppai|(?<![a-z])mune(?![a-z])|胸|乳", RegexOptions.IgnoreCase);
        private static readonly Regex BodyName = new Regex(@"body|素体|体", RegexOptions.IgnoreCase);
        private static readonly Regex BigShape = new Regex(@"(breast|bust|boob|oppai|胸|乳).*(big|large|大)|(big|large|大).*(breast|bust|boob|oppai|胸|乳)", RegexOptions.IgnoreCase);

        public void Process(AssembleContext ctx)
        {
            if (!AssemblerSettings.instance.marshmallow || ctx.target == null || ctx.target.Target != AvatarTargets.PcVrchat) return;
            var rank = RankContext.Current;
            if (rank != null && !rank.Unlimited && (rank.physBones < PhysBones || rank.colliders < Colliders))
            {
                ctx.result.Add(CheckSeverity.Info,
                    $"Marshmallow chest physics left out: it needs {PhysBones} PhysBones and {rank.name} allows {rank.physBones}. " +
                    "The avatar's own chest PhysBones are used here; the Poor and Full scenes have Marshmallow.");
                return;
            }
            Apply(ctx);
        }

        /// <summary>
        /// Sets it up on an avatar Mouseembler did not build, such as a hand-made one already in a scene. Changes that
        /// avatar, so pass a copy. Returns what was done or why not.
        /// </summary>
        public static GenerateResult AddTo(GameObject avatar)
        {
            var recipe = ScriptableObject.CreateInstance<AvatarRecipe>();
            try
            {
                var ctx = new AssembleContext { root = avatar, recipe = recipe, result = new GenerateResult() };
                Apply(ctx);
                ctx.result.success = ctx.result.checks.Any(c => c.severity == CheckSeverity.Ok);
                return ctx.result;
            }
            finally { UnityEngine.Object.DestroyImmediate(recipe); }
        }

        private static void Apply(AssembleContext ctx)
        {
            var type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(ComponentType, false)).FirstOrDefault(t => t != null);
            var prefabPath = AssetDatabase.GUIDToAssetPath(SetupPrefabGuid);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(string.IsNullOrEmpty(prefabPath) ? SetupPrefabPath : prefabPath);
            if (type == null || prefab == null)
            {
                Skip(ctx, "it is not in this project, or its scripts did not compile (it needs version 2.0 or newer)");
                return;
            }
            if (ctx.root.GetComponentInChildren(type, true) != null || ctx.root.transform.Find("marshmallow_PB") != null)
            {
                ctx.result.Add(CheckSeverity.Info, "Marshmallow chest physics: the avatar already has it, so it was left as it is.");
                return;
            }
            var animator = ctx.root.GetComponent<Animator>();
            if (animator == null) { Skip(ctx, "the avatar has no Animator"); return; }

            // Everything is worked out before the avatar is touched, so a chest it can't handle keeps its own PhysBones.
            var parts = new HashSet<Transform>(ctx.parts.Where(p => p.instance != null).Select(p => p.instance.transform));
            var setup = (GameObject)PrefabUtility.InstantiatePrefab(prefab, ctx.root.transform);
            var done = false;
            try
            {
                var component = setup.GetComponentInChildren(type, true);
                if (component == null) { Skip(ctx, "its setup prefab has changed in this version"); return; }
                Set(component, "_avatar", ctx.root);
                Set(component, "_version", SetupVersion);
                Set(component, "_lang", 1);
                CopyFeel(component);

                string how;
                Transform left, right;
                if (!ApplyPreset(ctx, component, animator, parts, out left, out right, out how) &&
                    !ApplyFit(ctx, component, setup.transform, animator, parts, out left, out right, out how))
                {
                    if (left == null || right == null)
                        ctx.result.Add(CheckSeverity.Warning, "Marshmallow chest physics skipped: this avatar has no left and right " +
                            "breast bones, so there is nothing for it to move.");
                    else Skip(ctx, how);
                    return;
                }

                var removed = RemoveChestPhysBones(ctx, left, right, parts, setup.transform);
                foreach (var c in setup.GetComponentsInChildren<Component>(true)) EditorUtility.SetDirty(c);
                PrefabUtility.RecordPrefabInstancePropertyModifications(component);

                ctx.reservedPhysBones += PhysBones;
                ctx.reservedPhysBoneTransforms += Transforms;
                ctx.reservedColliders += Colliders;
                ctx.reservedCollisionChecks += CollisionChecks;
                foreach (var c in setup.GetComponentsInChildren<Component>(true)) ctx.keep.Add(c);
                if (Get(component, "_PhysBone_collider") is Array colliders)
                    foreach (var c in colliders.OfType<Component>()) ctx.keep.Add(c);

                done = true;
                ctx.result.Add(CheckSeverity.Ok,
                    $"Marshmallow chest physics: {how}. {removed} other chest PhysBone(s) replaced in this scene only.");
            }
            finally
            {
                if (!done) UnityEngine.Object.DestroyImmediate(setup);
            }
        }

        private static void Skip(AssembleContext ctx, string why) =>
            ctx.result.Add(CheckSeverity.Warning, $"Marshmallow chest physics skipped: {why}. The avatar keeps its own chest PhysBones.");

        // ---------------------------------------------------------------- the avatar's own preset

        private static bool ApplyPreset(AssembleContext ctx, Component component, Animator animator, HashSet<Transform> parts,
            out Transform left, out Transform right, out string how)
        {
            left = right = null;
            how = "";
            // Presets are placed relative to the humanoid Chest bone.
            if (!animator.isHuman || animator.GetBoneTransform(HumanBodyBones.Chest) == null) return false;
            var slots = Get(component, "_presets") as Array;
            var presetType = slots?.GetType().GetElementType();
            if (presetType == null) return false;

            var names = BaseNames(ctx);
            var candidates = new List<(ScriptableObject preset, int slot, string label, string shape, float weight, Transform l, Transform r)>();
            foreach (var guid in AssetDatabase.FindAssets("t:" + presetType.Name))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                // The file name is the slot number its setup uses for the preset. 000 is "no preset".
                if (!int.TryParse(System.IO.Path.GetFileNameWithoutExtension(path), out var slot) || slot <= 0) continue;
                var preset = AssetDatabase.LoadAssetAtPath(path, presetType) as ScriptableObject;
                if (preset == null) continue;
                var label = Get(preset, "avatar_name") as string ?? "";
                if (AssetClassifier.MatchBases(label.ToLowerInvariant(), names).Count == 0) continue;
                var l = Find(ctx.root.transform, Get(preset, "path_breast_L") as string);
                var r = Find(ctx.root.transform, Get(preset, "path_breast_R") as string);
                if (l == null || r == null) continue;

                // "Name (Breasts_Big_x)" is a variant for that chest size shape; it fits only a mesh that has the shape.
                var tags = Regex.Matches(label, @"[(（]([^)）]+)[)）]").Cast<Match>().Select(m => m.Groups[1].Value.Trim()).ToList();
                string shape = null;
                var weight = 0f;
                foreach (var tag in tags)
                    if (ShapeWeight(ctx.root, parts, n => string.Equals(n, tag, StringComparison.OrdinalIgnoreCase), out var w, out var found)) { shape = found; weight = w; }
                if (tags.Any(t => BreastName.IsMatch(t)) && shape == null) continue;
                candidates.Add((preset, slot, label, shape, weight, l, r));
            }
            if (candidates.Count == 0) return false;

            // The variant whose size shape is in use, else the plain preset, else any variant at its smallest.
            var pick = candidates.OrderByDescending(c => c.weight).ThenBy(c => c.shape == null ? 0 : 1).ThenBy(c => c.slot).First();
            var size = pick.weight;
            if (pick.shape == null && ShapeWeight(ctx.root, parts, n => BigShape.IsMatch(n), out var big, out _)) size = big;
            size = Mathf.Clamp(size, 0, 100);

            if (slots.Length <= pick.slot)
            {
                var longer = Array.CreateInstance(presetType, pick.slot + 1);
                Array.Copy(slots, longer, slots.Length);
                slots = longer;
            }
            slots.SetValue(pick.preset, pick.slot);
            Set(component, "_presets", slots);
            Set(component, "_index", pick.slot);
            Set(component, "_previndex", pick.slot);
            Set(component, "_Breast_L", pick.l.gameObject);
            Set(component, "_Breast_R", pick.r.gameObject);

            // The rest is what its inspector fills in when a preset is picked.
            var t01 = size / 100f;
            float Mix(string field) => Mathf.Lerp(ToFloat(Get(pick.preset, field + "_0")), ToFloat(Get(pick.preset, field + "_100")), t01);
            var radius = Mix("physbone_collision_radius");
            if (radius > 1) radius *= .01f;
            Set(component, "_breast_blendshape", size);
            Set(component, "_prevbreast_blendshape", size);
            Set(component, "_PhysBone_Limit_Angle", Mix("limit_angle"));
            Set(component, "_PhysBone_Collision_Radius", radius);
            Set(component, "_breast_collider_radius", Mix("breast_collider_radius"));
            Set(component, "_buffer_limit_colider_position", Mix("buffer_collider_position"));
            if (Get(component, "_PhysBone_collider") is Array colliders && Get(pick.preset, "path_collider") is string[] paths)
            {
                for (var i = 0; i < colliders.Length; i++)
                    colliders.SetValue(i < paths.Length ? Find(ctx.root.transform, paths[i])?.GetComponent<VRCPhysBoneColliderBase>() : null, i);
                Set(component, "_PhysBone_collider", colliders);
            }

            // Presets only know the shape that makes the chest bigger. A chest made smaller (or bigger) with another
            // shape is measured, so hands meet it where the skin is.
            var fitted = "";
            var expected = Get(pick.preset, "mpb_breast_scale_0") is Vector3 s0 && Get(pick.preset, "mpb_breast_scale_100") is Vector3 s100
                ? Mathf.Lerp(s0.x, s100.x, t01) : 0;
            if (expected > 0 && Measure(ctx.root, pick.l, parts, ctx.root.transform.rotation * Quaternion.Euler(3, -5, 0) * Vector3.forward, out _, out var reach))
            {
                var factor = Mathf.Clamp(reach / .15f / expected, .5f, 1.3f);
                if (Mathf.Abs(factor - 1) > .1f)
                {
                    Set(component, "_breast_scale", factor);
                    fitted = $", scaled to {factor * 100:0}% to match this chest";
                }
            }

            left = pick.l;
            right = pick.r;
            how = $"its own preset \"{pick.label}\", chest size {size:0}%{fitted}";
            return true;
        }

        // ---------------------------------------------------------------- no preset: measure the chest

        private static bool ApplyFit(AssembleContext ctx, Component component, Transform setup, Animator animator, HashSet<Transform> parts,
            out Transform left, out Transform right, out string how)
        {
            FindBreastBones(ctx.root.transform, animator, parts, out left, out right);
            if (left == null || right == null) { how = "no breast bones"; return false; }
            // The prefab also holds a dummy of the same name, for counting PhysBones. Marshmallow PB reads only this one.
            var place = setup.GetComponentsInChildren<Transform>(true)
                .FirstOrDefault(t => t.name == "marshmallow_PB_L" && t.parent != null && t.parent.name == "For Unsupported Avatar");
            if (place == null) { how = "its setup prefab has changed in this version"; return false; }

            // It sits along the breast: origin at the chest side, forward out through the tip. The right side is
            // mirrored across the avatar's centre by Marshmallow PB itself.
            var rotation = ctx.root.transform.rotation * Quaternion.Euler(3, -5, 0);
            if (!Measure(ctx.root, left, parts, rotation * Vector3.forward, out var pivot, out var length))
            {
                how = "the chest mesh could not be measured (no part of the body mesh follows the breast bones)";
                return false;
            }
            // Its tip lands at 0.15 x scale from the origin. Presets run from about 0.3 to 0.6.
            var scale = Mathf.Clamp(length / .15f, .2f, 1.2f);

            place.gameObject.SetActive(true);
            place.SetPositionAndRotation(pivot, rotation);
            place.localScale = Vector3.one * (scale / Mathf.Max(.0001f, place.parent.lossyScale.x)); // all three axes must be equal
            EditorUtility.SetDirty(place);
            EditorUtility.SetDirty(place.gameObject);

            var big = Mathf.InverseLerp(.34f, .6f, scale);
            Set(component, "_index", 0);
            Set(component, "_previndex", 0);
            Set(component, "_prevbreast_blendshape", ToFloat(Get(component, "_breast_blendshape")));
            Set(component, "_Breast_L", left.gameObject);
            Set(component, "_Breast_R", right.gameObject);
            Set(component, "_PhysBone_Limit_Angle", Mathf.Lerp(30, 35, big));
            Set(component, "_PhysBone_Collision_Radius", Mathf.Lerp(.04f, .06f, big));
            Set(component, "_breast_collider_radius", .05f);
            Set(component, "_buffer_limit_colider_position", Mathf.Lerp(.75f, .5f, big));
            how = $"no preset for this avatar, so it was fitted to {left.name} and {right.name} (size {scale:0.00}). Try it in Play mode; " +
                  "to adjust it, move or scale marshmallow_PB_L under marshmallow_PB_Setup in the Full scene";
            return true;
        }

        /// <summary>
        /// The topmost bone named for a breast on each side. The avatar's own skeleton comes first. A replaced body
        /// often keeps its own skeleton beside it and is only joined when the avatar is built (VRCFury Armature Link,
        /// Modular Avatar Merge Armature), so otherwise the bones that the body mesh follows are used.
        /// </summary>
        public static void FindBreastBones(Transform root, Animator animator, HashSet<Transform> parts, out Transform left, out Transform right)
        {
            var hips = animator != null && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Hips) : null;
            var own = NamedBreasts(root, hips != null ? hips : root, parts, null);
            left = own.FirstOrDefault(t => Side(root, t) < 0);
            right = own.FirstOrDefault(t => Side(root, t) > 0);
            if ((left != null && right != null) || hips == null) return;

            // Clothes can bring breast bones too. Moving those alone would be wrong, so only a body mesh counts.
            var followed = new Dictionary<Transform, int>();
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.sharedMesh == null || Under(smr.transform, parts) || !BodyName.IsMatch(smr.name)) continue;
                var shown = true;
                for (var t = smr.transform; t != null && t != root; t = t.parent) shown &= t.gameObject.activeSelf;
                foreach (var bone in smr.bones)
                    if (bone != null) followed[bone] = Mathf.Max(shown ? 2 : 1, followed.TryGetValue(bone, out var f) ? f : 0);
            }
            var pair = NamedBreasts(root, root, parts, hips)
                .Where(followed.ContainsKey)
                .GroupBy(t => t.parent)
                .Select(g => (l: g.FirstOrDefault(t => Side(root, t) < 0), r: g.FirstOrDefault(t => Side(root, t) > 0)))
                .Where(p => p.l != null && p.r != null)
                .OrderByDescending(p => followed[p.l])
                .FirstOrDefault();
            if (pair.l == null) return;
            left = pair.l;
            right = pair.r;
        }

        private static float Side(Transform root, Transform t) => root.InverseTransformPoint(t.position).x;

        private static List<Transform> NamedBreasts(Transform root, Transform from, HashSet<Transform> parts, Transform except)
        {
            var found = new List<Transform>();
            var queue = new Queue<Transform>();
            queue.Enqueue(from);
            while (queue.Count > 0)
            {
                var t = queue.Dequeue();
                if (t == except || parts.Contains(t)) continue;
                // A bone in the middle ("Breast_root") only holds the two sides.
                if (BreastName.IsMatch(t.name) && Mathf.Abs(Side(root, t)) > .005f) { found.Add(t); continue; }
                foreach (Transform child in t) queue.Enqueue(child);
            }
            return found;
        }

        /// <summary>
        /// Where one breast meets the chest, and how far it stands out from there, in world space. Measured on the
        /// mesh as it is posed and shaped in the scene: the skin that only partly follows the bone is the edge.
        /// </summary>
        public static bool Measure(GameObject root, Transform bone, HashSet<Transform> parts, Vector3 forward, out Vector3 pivot, out float length)
        {
            pivot = Vector3.zero;
            length = 0;
            var best = 0;
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.sharedMesh == null || Under(smr.transform, parts)) continue;
                var bones = smr.bones;
                var mine = new bool[bones.Length];
                for (var i = 0; i < bones.Length; i++) mine[i] = bones[i] != null && bones[i].IsChildOf(bone);
                if (!mine.Any(m => m)) continue;

                var baked = new Mesh();
                try
                {
                    smr.BakeMesh(baked, true);
                    var vertices = baked.vertices;
                    var counts = smr.sharedMesh.GetBonesPerVertex();
                    var weights = smr.sharedMesh.GetAllBoneWeights();
                    var matrix = smr.transform.localToWorldMatrix;
                    var full = new List<Vector3>();
                    var edge = new List<Vector3>();
                    var k = 0;
                    for (var v = 0; v < counts.Length && v < vertices.Length; v++)
                    {
                        var sum = 0f;
                        for (var j = 0; j < counts[v]; j++, k++)
                            if (weights[k].boneIndex < mine.Length && mine[weights[k].boneIndex]) sum += weights[k].weight;
                        if (sum >= .5f) full.Add(matrix.MultiplyPoint3x4(vertices[v]));
                        else if (sum > .02f && sum < .3f) edge.Add(matrix.MultiplyPoint3x4(vertices[v]));
                    }
                    // The body itself, rather than clothes worn over it.
                    var isBody = BodyName.IsMatch(smr.name);
                    var score = full.Count + (isBody ? 1000000 : 0);
                    if (full.Count < 12 || score <= best) continue;

                    var centre = full.Aggregate(Vector3.zero, (a, b) => a + b) / full.Count;
                    var tip = full.Max(p => Vector3.Dot(p, forward));
                    // Much of the edge skin already rises onto the breast, so the chest wall is near the back of it.
                    // On Kaguya, whose right answer is known from her presets, that is 15% of the way in.
                    var from = full.Min(p => Vector3.Dot(p, forward));
                    if (edge.Count >= 6)
                    {
                        var depths = edge.Select(p => Vector3.Dot(p, forward)).OrderBy(d => d).ToList();
                        from = depths[(int)((depths.Count - 1) * EdgeDepth)];
                    }
                    if (tip - from < .01f) continue;
                    best = score;
                    length = tip - from;
                    pivot = centre + forward * (from - Vector3.Dot(centre, forward));
                }
                catch (Exception e) { Debug.LogWarning($"[Avatar Assembler] {smr.name}: chest not measured: {e.Message}"); }
                finally { UnityEngine.Object.DestroyImmediate(baked); }
            }
            return best > 0;
        }

        // ---------------------------------------------------------------- the PhysBones it replaces

        /// <summary>
        /// Removes the chest PhysBones Marshmallow PB takes over from, on the scene's copy only: the avatar's own, and
        /// those of outfits whose breast bones are joined onto the avatar's (they would move the clothes on their own).
        /// </summary>
        private static int RemoveChestPhysBones(AssembleContext ctx, Transform left, Transform right, HashSet<Transform> parts, Transform setup)
        {
            var removed = 0;
            foreach (var pb in ctx.root.GetComponentsInChildren<VRCPhysBone>(true))
            {
                if (pb == null || pb.transform.IsChildOf(setup)) continue;
                var start = pb.rootTransform != null ? pb.rootTransform : pb.transform;
                var own = left.IsChildOf(start) || right.IsChildOf(start);
                var worn = Under(start, parts) && (start.name.Contains(left.name) || start.name.Contains(right.name));
                if (!own && !worn) continue;
                if (own && !BreastName.IsMatch(start.name))
                {
                    // A longer chain that happens to include the chest: only the chest is taken out of it.
                    foreach (var side in new[] { left, right })
                        if (side.IsChildOf(start) && !pb.ignoreTransforms.Contains(side)) pb.ignoreTransforms.Add(side);
                    EditorUtility.SetDirty(pb);
                    continue;
                }
                PhysBoneBudget.Remove(pb);
                removed++;
            }
            return removed;
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>Copies the default feel onto the setup, matching fields by name.</summary>
        private static void CopyFeel(Component component)
        {
            var feel = (Get(component, "_pbpresets") as Array)?.Cast<object>().ElementAtOrDefault(DefaultFeel);
            if (feel == null || (feel is UnityEngine.Object o && o == null)) return;
            foreach (var f in feel.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                var target = component.GetType().GetField(f.Name) ?? component.GetType().GetField("_parallelBone" + f.Name);
                if (target != null && target.FieldType == f.FieldType && f.FieldType.IsValueType) target.SetValue(component, f.GetValue(feel));
            }
            Set(component, "_PhysBone_index", DefaultFeel);
            Set(component, "_prevPhysBone_index", DefaultFeel);
        }

        private static List<KnownBase> BaseNames(AssembleContext ctx)
        {
            var ids = ctx.recipe.BaseIds().Concat(new[] { ctx.recipe.AvatarName }).Where(i => !string.IsNullOrWhiteSpace(i))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return ids.Select(id => AssemblerSettings.instance.knownBases
                .FirstOrDefault(k => string.Equals(k.id, id, StringComparison.OrdinalIgnoreCase)) ?? new KnownBase(id, "")).ToList();
        }

        /// <summary>The highest value of a matching blend shape on the avatar's own meshes; false when none has it.</summary>
        private static bool ShapeWeight(GameObject root, HashSet<Transform> parts, Func<string, bool> match, out float weight, out string shape)
        {
            weight = 0;
            shape = null;
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.sharedMesh == null || Under(smr.transform, parts)) continue;
                for (var i = 0; i < smr.sharedMesh.blendShapeCount; i++)
                {
                    var name = smr.sharedMesh.GetBlendShapeName(i);
                    if (!match(name)) continue;
                    var w = smr.GetBlendShapeWeight(i);
                    if (shape == null || w > weight) { shape = name; weight = w; }
                }
            }
            return shape != null;
        }

        private static bool Under(Transform t, HashSet<Transform> roots)
        {
            for (; t != null; t = t.parent) if (roots.Contains(t)) return true;
            return false;
        }

        private static Transform Find(Transform root, string path) => string.IsNullOrEmpty(path) ? null : root.Find(path);
        private static float ToFloat(object value) => value == null ? 0 : Convert.ToSingle(value);

        private static object Get(object target, string field) => target.GetType().GetField(field)?.GetValue(target);

        private static void Set(object target, string field, object value)
        {
            var f = target.GetType().GetField(field);
            if (f == null) throw new MissingFieldException($"Marshmallow PB has no setting \"{field}\" in this version");
            f.SetValue(target, value);
        }
    }
}
