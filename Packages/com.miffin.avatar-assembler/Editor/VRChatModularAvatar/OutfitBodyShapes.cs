using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEngine;

namespace Miffin.AvatarAssembler.VRChatModularAvatar
{
    /// <summary>
    /// Bases often ship with body blendshapes turned on for their own clothes: shrinking or hiding the arms,
    /// chest or feet under the default top, socks and shoes (Karin's "kisekae_*" shapes, for example). With
    /// another outfit on, those parts would stay shrunk or missing. This adds a Modular Avatar Shape Changer to
    /// each outfit, so while that outfit is worn the body uses the shapes the outfit expects:
    /// - when the outfit ships a ready-assembled copy of the avatar (common on Booth, e.g. "..._Assemble_..."),
    ///   the body shapes are copied from that copy, which is what the outfit's author set up;
    /// - otherwise the base's clothing shapes (shrink, hide, kisekae, ...) are set back to 0.
    /// The base's own clothes keep the original shapes when they are switched back on in the menu.
    /// </summary>
    public class OutfitBodyShapes : IAvatarPostProcessor
    {
        public int Order => 5;

        [InitializeOnLoadMethod]
        private static void ShareWithBlender() => BlenderOptimizer.WornShapes = Worn;

        /// <summary>What the switched-on Shape Changers of the scene will set when the avatar is built. "Delete" sets nothing: that skin goes.</summary>
        private static IEnumerable<(SkinnedMeshRenderer renderer, string shape, float value)> Worn(GameObject root) =>
            Changes(root).Where(c => c.change.ChangeType == ShapeChangeType.Set).Select(c => (c.renderer, c.change.ShapeName, c.change.Value));

        /// <summary>The entries of the switched-on Shape Changers, ours and the outfit author's, with the mesh each one is for.</summary>
        internal static IEnumerable<(ModularAvatarShapeChanger changer, SkinnedMeshRenderer renderer, ChangedShape change)> Changes(GameObject root)
        {
            foreach (var changer in root.GetComponentsInChildren<ModularAvatarShapeChanger>())
            {
                // "Inverted" ones act while their object is off.
                var inverted = new SerializedObject(changer).FindProperty("m_inverted");
                if (!changer.enabled || inverted != null && inverted.boolValue) continue;
                foreach (var s in changer.Shapes ?? new List<ChangedShape>())
                {
                    var target = s.Object?.Get(changer);
                    var renderer = target != null ? target.GetComponent<SkinnedMeshRenderer>() : null;
                    if (renderer != null && renderer.sharedMesh != null) yield return (changer, renderer, s);
                }
            }
        }

        // Blendshape names that adjust the body for clothes rather than for looks or expressions.
        private static readonly Regex ClothingShape = new Regex(
            @"kisekae|shrink|hide|delete|cut|[×✕]|_x$|socks?|shoes?|縮|消|隠|着せ替え|きせかえ",
            RegexOptions.IgnoreCase);

        public void Process(AssembleContext ctx)
        {
            var outfits = ctx.parts.Where(p => p.part.kind == AssetKind.Outfit && p.instance != null).ToList();
            if (outfits.Count == 0) return;

            var placed = new HashSet<GameObject>(ctx.parts.Select(p => p.instance).Where(i => i != null));
            var baseClothes = new HashSet<GameObject>(OutfitMenuBuilder.BaseClothes(ctx.root, placed));
            var body = ctx.root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Where(r => r.sharedMesh != null && r.sharedMesh.blendShapeCount > 0
                            && !UnderAny(r.transform, placed) && !UnderAny(r.transform, baseClothes))
                .ToList();
            if (body.Count == 0) return;

            foreach (var o in outfits)
            {
                var reference = FindAssembledCopy(o.instance, body);
                var changes = new List<(SkinnedMeshRenderer renderer, string shape, float value)>();
                foreach (var r in body)
                {
                    var mesh = r.sharedMesh;
                    // The face mesh carries expressions, not clothing fixes; leave it alone.
                    if (Enumerable.Range(0, mesh.blendShapeCount).Any(i => mesh.GetBlendShapeName(i).ToLowerInvariant().Contains("v_aa")))
                        continue;
                    var refRenderer = reference?.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                        .FirstOrDefault(x => x.name == r.name && x.sharedMesh != null);
                    for (var i = 0; i < mesh.blendShapeCount; i++)
                    {
                        var name = mesh.GetBlendShapeName(i);
                        if (ctx.keepShapes.Contains(name)) continue;
                        var current = r.GetBlendShapeWeight(i);
                        float wanted;
                        if (refRenderer != null)
                        {
                            var j = refRenderer.sharedMesh.GetBlendShapeIndex(name);
                            if (j < 0) continue;
                            wanted = refRenderer.GetBlendShapeWeight(j);
                        }
                        else
                        {
                            if (current == 0 || !ClothingShape.IsMatch(name)) continue;
                            wanted = 0;
                        }
                        if (!Mathf.Approximately(current, wanted)) changes.Add((r, name, wanted));
                    }
                }
                if (changes.Count == 0) continue;

                var changer = o.instance.GetComponent<ModularAvatarShapeChanger>() ?? Undo.AddComponent<ModularAvatarShapeChanger>(o.instance);
                var shapes = changer.Shapes ?? new List<ChangedShape>();
                foreach (var (r, shape, value) in changes)
                {
                    var target = new AvatarObjectReference();
                    target.Set(r.gameObject);
                    shapes.Add(new ChangedShape { Object = target, ShapeName = shape, ChangeType = ShapeChangeType.Set, Value = value });
                }
                changer.Shapes = shapes;
                EditorUtility.SetDirty(changer);

                var source = reference != null ? $"from the outfit's own assembled avatar ({reference.name})" : "clothing shapes set back to 0";
                ctx.result.Add(CheckSeverity.Ok,
                    $"{o.instance.name}: body shapes while worn, {source}: " +
                    string.Join(", ", changes.Take(8).Select(c => $"{c.shape}={c.value:0}")) + (changes.Count > 8 ? $" and {changes.Count - 8} more" : "") + ".");
            }
        }

        /// <summary>
        /// A prefab next to the outfit that is a whole dressed avatar: it has renderers named like the base's body
        /// meshes (with the same blendshapes). Its body shapes are the ones the outfit was made for.
        /// </summary>
        private static GameObject FindAssembledCopy(GameObject outfit, List<SkinnedMeshRenderer> body)
        {
            var path = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(outfit);
            if (string.IsNullOrEmpty(path)) return null;
            var folder = Path.GetDirectoryName(path)?.Replace('\\', '/');
            if (string.IsNullOrEmpty(folder)) return null;
            if (Regex.IsMatch(Path.GetFileName(folder), "^prefabs?$", RegexOptions.IgnoreCase))
                folder = Path.GetDirectoryName(folder)?.Replace('\\', '/');

            var bodyNames = new HashSet<string>(body.Select(r => r.name));
            GameObject best = null;
            var bestScore = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { folder }))
            {
                var p = AssetDatabase.GUIDToAssetPath(guid);
                if (p == path) continue;
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                if (go == null) continue;
                var score = go.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Count(r => r.sharedMesh != null && bodyNames.Contains(r.name) && r.sharedMesh.blendShapeCount > 0);
                if (score > bestScore) { best = go; bestScore = score; }
            }
            // Needs most of the body meshes, so a single shared mesh name (e.g. "Body" on a shirt) does not count.
            return bestScore >= Mathf.Max(1, (bodyNames.Count + 1) / 2) ? best : null;
        }

        private static bool UnderAny(Transform t, HashSet<GameObject> roots)
        {
            for (; t != null; t = t.parent)
                if (roots.Contains(t.gameObject)) return true;
            return false;
        }
    }
}
