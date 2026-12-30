using System.Collections.Generic;
using System.Linq;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEngine;

namespace Miffin.AvatarAssembler.VRChatModularAvatar
{
    /// <summary>
    /// Many outfits tell Modular Avatar to delete the skin they cover (feet in shoes) with a Shape Changer. It only does
    /// that when the avatar is built, after our reduction, so triangles would be spent on skin nobody gets to see and
    /// the reduced leftovers could stick out. This takes the same skin out first, by Modular Avatar's own rule: a
    /// triangle goes when a corner of it moves further than the changer's threshold in that blend shape.
    /// Bits of skin this cuts off from the rest go too when clothes are all around them (toe tips in a shoe).
    /// Ranked scenes only, on a copy of the mesh. Skin that comes back when a menu takes the clothes off stays.
    /// </summary>
    public class DeletedSkinRemover : IAvatarPostProcessor
    {
        public int Order => 188;

        public void Process(AssembleContext ctx)
        {
            var rank = RankContext.Current;
            if (rank == null || rank.Unlimited) return;
            var changes = OutfitBodyShapes.Changes(ctx.root).ToList();
            if (changes.All(c => c.change.ChangeType != ShapeChangeType.Delete)) return;

            var toggled = HiddenSurfaceRemover.ToggledNames(ctx.root);
            List<Vector3> cloth = null;
            foreach (var group in changes.GroupBy(c => c.renderer))
            {
                var renderer = group.Key;
                var source = renderer.sharedMesh;
                var gone = new bool[source.vertexCount];
                var found = false;
                foreach (var (changer, _, change) in group)
                {
                    if (change.ChangeType != ShapeChangeType.Delete) continue;
                    // Another changer that sets the same shape keeps the skin.
                    if (group.Any(o => o.change.ChangeType == ShapeChangeType.Set && o.change.ShapeName == change.ShapeName)) continue;
                    if (HiddenSurfaceRemover.IsToggled(changer.transform, ctx.root.transform, toggled) ||
                        changer.GetComponentsInParent<ModularAvatarMenuItem>(true).Length > 0) continue;
                    var threshold = new SerializedObject(changer).FindProperty("m_threshold");
                    found |= Mark(source, change.ShapeName, threshold != null ? threshold.floatValue : 0.01f, gone);
                }
                if (!found) continue;

                var mesh = Object.Instantiate(source);
                mesh.name = source.name;
                var parts = Enumerable.Range(0, mesh.subMeshCount).Where(s => mesh.GetTopology(s) == MeshTopology.Triangles)
                    .Select(s => (index: s, tris: mesh.GetTriangles(s))).ToList();
                var all = parts.SelectMany(p => p.tris).ToArray();
                var keep = Enumerable.Range(0, all.Length / 3).Select(t => !gone[all[t * 3]] && !gone[all[t * 3 + 1]] && !gone[all[t * 3 + 2]]).ToArray();
                var removed = keep.Count(k => !k);
                if (removed == 0) { Object.DestroyImmediate(mesh); continue; }
                cloth ??= HiddenSurfaceRemover.OpaqueClothes(ctx.root, toggled);
                var points = HiddenSurfaceRemover.Baked(renderer).verts;
                var height = Mathf.Max(0.5f, points.Max(p => p.y) - ctx.root.transform.position.y);
                var loose = CutOffPieces.Find(points, all, keep, cloth, height * 0.1f);
                var looseCount = loose.Count(l => l);
                var left = 0;
                var number = 0;
                foreach (var (s, tris) in parts)
                {
                    var kept = new List<int>(tris.Length);
                    for (var t = 0; t < tris.Length; t += 3, number++)
                    {
                        if (!keep[number] || loose[number]) continue;
                        kept.Add(tris[t]); kept.Add(tris[t + 1]); kept.Add(tris[t + 2]);
                    }
                    left += kept.Count;
                    mesh.SetTriangles(kept, s, false);
                }
                if (left == 0) { Object.DestroyImmediate(mesh); continue; }

                var folder = $"{RankContext.OutputFolder ?? TargetSceneUtility.RecipeFolder(ctx.recipe)}/Deleted_{rank.name}";
                TargetSceneUtility.EnsureFolder(folder);
                var path = $"{folder}/{TargetSceneUtility.SafeName(renderer.name)}.asset";
                AssetDatabase.DeleteAsset(path);
                AssetDatabase.CreateAsset(mesh, path);
                renderer.sharedMesh = mesh;
                EditorUtility.SetDirty(renderer);
                ctx.result.Add(CheckSeverity.Ok, $"{rank.name}: took {removed:N0} triangles out of a copy of {renderer.name} that the clothes delete anyway" +
                    (looseCount > 0 ? $", and {looseCount:N0} in small pieces that left behind inside the clothes." : "."));
            }
        }

        private static bool Mark(Mesh mesh, string shape, float threshold, bool[] gone)
        {
            var index = mesh.GetBlendShapeIndex(shape);
            if (index < 0) return false;
            var moves = new Vector3[mesh.vertexCount];
            var found = false;
            for (var f = 0; f < mesh.GetBlendShapeFrameCount(index); f++)
            {
                mesh.GetBlendShapeFrameVertices(index, f, moves, null, null);
                for (var i = 0; i < moves.Length; i++)
                    if (moves[i].sqrMagnitude > threshold * threshold) found = gone[i] = true;
            }
            return found;
        }
    }
}
