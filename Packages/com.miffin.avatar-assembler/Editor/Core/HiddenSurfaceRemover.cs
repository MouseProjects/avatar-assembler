using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace Miffin.AvatarAssembler
{
    /// <summary>
    /// Removes the body's triangles that sit just under opaque clothes worn in the scene (skin under tights,
    /// socks and sleeves). Nobody sees them, and once meshes are reduced they poke through the clothes as
    /// patches of skin. Removing them fixes that and frees triangles for the parts people do see.
    /// Works on a copy of the body mesh saved in the rank's folder; the imported body is not touched.
    /// Ranked scenes only: the Full scene keeps the whole body. Clothes that a menu toggle can hide, and
    /// see-through clothes (cutout or transparent), never hide the body. Skin that can be seen past the edge of the
    /// cloth (around a bow, at the top of a sock) and all skin of the head stays as it is.
    /// </summary>
    public class HiddenSurfaceRemover : IAvatarPostProcessor
    {
        public int Order => 190;

        private static readonly Regex BodyName = new Regex(@"^(body|body_?\w?|素体|skin)$|body", RegexOptions.IgnoreCase);
        private static readonly Regex NotBody = new Regex(@"tights?|stocking|sock|legging|pantyhose|cloth|wear|shirt|pants|skirt", RegexOptions.IgnoreCase);
        // Hair, ears and tails have gaps between strands: skin under them must stay.
        private static readonly Regex NotCover = new Regex(@"hair|kami|髪|ear|mimi|耳|tail|shippo|尻尾|face|head|eye|teeth|tongue", RegexOptions.IgnoreCase);

        public void Process(AssembleContext ctx)
        {
            var rank = RankContext.Current;
            if (rank == null || rank.Unlimited) return;

            var toggled = ToggledNames(ctx.root);
            var smrs = ctx.root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Where(r => r.sharedMesh != null && r.enabled && r.gameObject.activeInHierarchy && !IsEditorOnly(r.transform)).ToList();
            var bodies = smrs.Where(r => BodyName.IsMatch(r.name) && !NotBody.IsMatch(r.name)).ToList();
            var candidates = smrs.Where(r => !bodies.Contains(r) && !NotCover.IsMatch(r.name) && NotTransparent(r)).ToList();
            // Clothes that are always on hide the body for good: those triangles go. Clothes a menu can take off
            // only push the body a little inward under them, so it can't poke through once both are reduced and
            // nothing is missing when they're taken off.
            // Cutout clothes (lace, sheer patterns) show the skin through their gaps, so they only tuck too.
            var covers = candidates.Where(r => Opaque(r) && !IsToggled(r.transform, ctx.root.transform, toggled)).ToList();
            var tucks = candidates.Except(covers).ToList();
            if (bodies.Count == 0) return;

            // Distances scale with the avatar (6 mm on a 1.4 m avatar).
            var height = Math.Max(0.5f, smrs.Select(r => r.bounds.max.y).DefaultIfEmpty(1.4f).Max() - ctx.root.transform.position.y);
            var reach = 0.006f * height / 1.4f;
            LiftTightClothes(ctx, rank, bodies, toggled, height, reach);
            if (candidates.Count == 0) return;

            // One by one: two pieces of clothing can slide apart, so each has to hide the skin on its own.
            var coverLayers = covers.Select(c => (grid: Grid(new[] { c }, reach), cover: new SkinCover(Corners(c), reach))).ToList();
            var tuckLayers = tucks.Select(c => (grid: Grid(new[] { c }, reach), cover: new SkinCover(Corners(c), reach))).ToList();
            var headName = BlenderOptimizer.BoneName(ctx.root, HumanBodyBones.Head);

            var folder = $"{RankContext.OutputFolder ?? TargetSceneUtility.RecipeFolder(ctx.recipe)}/Hidden_{rank.name}";
            var removedTotal = 0;
            var tuckedTotal = 0;
            foreach (var body in bodies)
            {
                var (verts, normals) = Baked(body);
                var covered = new bool[verts.Length];
                var tucked = new bool[verts.Length];
                var head = OnHead(body, headName);
                Parallel.For(0, verts.Length, i =>
                {
                    if (head[i]) return;
                    covered[i] = coverLayers.Any(l => IsCovered(verts[i], l.grid, reach) && l.cover.Hides(verts[i], normals[i]));
                    tucked[i] = !covered[i] && tuckLayers.Any(l => IsCovered(verts[i], l.grid, reach) && l.cover.Hides(verts[i], normals[i]));
                });

                var source = body.sharedMesh;
                var mesh = UnityEngine.Object.Instantiate(source);
                mesh.name = source.name + "_" + rank.name;
                var removed = 0;
                var tuckCount = 0;
                if (tucked.Any(x => x))
                {
                    // Push inward along the vertex normal, in the mesh's own space (bind pose).
                    var mv = mesh.vertices;
                    var mn = mesh.normals;
                    var scale = Mathf.Max(1e-6f, body.transform.lossyScale.x);
                    for (var i = 0; i < mv.Length && i < mn.Length; i++)
                        if (tucked[i]) { mv[i] -= mn[i].normalized * (2f * reach / scale); tuckCount++; }
                    mesh.vertices = mv;
                }
                for (var s = 0; s < mesh.subMeshCount; s++)
                {
                    var tris = mesh.GetTriangles(s);
                    var kept = new List<int>(tris.Length);
                    for (var t = 0; t < tris.Length; t += 3)
                    {
                        int a = tris[t], b = tris[t + 1], c = tris[t + 2];
                        // The middle too: a large triangle can reach across a gap in the cloth.
                        if (covered[a] && covered[b] && covered[c] &&
                            coverLayers.Any(l => l.cover.Hides((verts[a] + verts[b] + verts[c]) / 3, normals[a] + normals[b] + normals[c]))) { removed++; continue; }
                        kept.Add(tris[t]); kept.Add(tris[t + 1]); kept.Add(tris[t + 2]);
                    }
                    mesh.SetTriangles(kept, s, false);
                }
                tuckedTotal += tuckCount;
                if (removed == 0 && tuckCount == 0) { UnityEngine.Object.DestroyImmediate(mesh); continue; }
                mesh.RecalculateBounds();
                TargetSceneUtility.EnsureFolder(folder);
                var path = $"{folder}/{TargetSceneUtility.SafeName(body.name)}.asset";
                AssetDatabase.DeleteAsset(path);
                AssetDatabase.CreateAsset(mesh, path);
                body.sharedMesh = mesh;
                EditorUtility.SetDirty(body);
                removedTotal += removed;
            }
            if (removedTotal > 0 || tuckedTotal > 0)
            {
                AssetDatabase.SaveAssets();
                ctx.result.Add(CheckSeverity.Ok, $"{rank.name}: on a copy of the body, removed {removedTotal:N0} triangles hidden under {string.Join(", ", covers.Select(c => c.name))}" +
                    (tuckedTotal > 0 ? $", and tucked {tuckedTotal:N0} vertices a little inward under {string.Join(", ", tucks.Select(c => c.name))} (they can be taken off in the menu)" : "") +
                    ". Stops skin poking through.");
            }
        }

        /// <summary>
        /// Stockings, underwear and the like that a menu can switch. Skin near their edge can't move in under them, and
        /// under ones that start switched off it would show a dent. They move out a little instead (2.4 mm on a 1.4 m
        /// avatar), which makes up for what flatter triangles lose around a leg. Parts that lie under another piece of the
        /// same outfit stay where they are.
        /// </summary>
        private static void LiftTightClothes(AssembleContext ctx, RankBudget rank, List<SkinnedMeshRenderer> bodies, HashSet<string> toggled, float height, float reach)
        {
            var tight = ctx.root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Where(r => r.sharedMesh != null && !IsEditorOnly(r.transform) &&
                            IsToggled(r.transform, ctx.root.transform, toggled) && !NotCover.IsMatch(r.name) &&
                            !(BodyName.IsMatch(r.name) && !NotBody.IsMatch(r.name))).ToList();
            if (tight.Count == 0) return;
            var skin = Grid(bodies, reach);
            // Each outfit by itself, and the avatar's own clothes: two outfits are never worn together.
            var outfits = ctx.parts.Where(p => p.part.kind == AssetKind.Outfit && p.instance != null).Select(p => p.instance.transform).ToList();
            var worn = tight.ToDictionary(r => r, r => outfits.FirstOrDefault(o => r.transform.IsChildOf(o)));
            var grids = tight.ToDictionary(r => r, r => Grid(new[] { r }, reach));
            var folder = $"{RankContext.OutputFolder ?? TargetSceneUtility.RecipeFolder(ctx.recipe)}/Hidden_{rank.name}";
            var lifted = new List<string>();
            foreach (var r in tight)
            {
                var verts = Baked(r).verts;
                var source = r.sharedMesh;
                if (verts.Length == 0) continue;
                // Where the skin right under each point faces; zero where the cloth isn't close over skin. The cloth's own
                // normals won't do: thin bows have them on all sides and would swell up.
                var move = new Vector3[verts.Length];
                Parallel.For(0, verts.Length, i => move[i] = OverSkin(verts[i], skin, reach));
                // Only what hugs the body as a whole: a collar that touches the neck isn't a stocking.
                if (move.Count(x => x != Vector3.zero) < 0.6f * verts.Length) continue;
                var others = tight.Where(o => o != r && worn[o] == worn[r]).Select(o => grids[o]).ToList();
                Parallel.For(0, verts.Length, i =>
                {
                    if (move[i] != Vector3.zero && others.Any(g => IsCovered(verts[i], g, reach))) move[i] = Vector3.zero;
                });
                LoosePieces.KeepSmallWhole(verts, source.triangles, move, 0.1f * height);
                if (move.All(x => x == Vector3.zero)) continue;
                var mesh = UnityEngine.Object.Instantiate(source);
                mesh.name = source.name + "_" + rank.name;
                var mv = mesh.vertices;
                var toMesh = ToMesh(r, mv.Length);
                for (var i = 0; i < mv.Length; i++) mv[i] += toMesh(i).MultiplyVector(move[i] * (0.4f * reach));
                mesh.vertices = mv;
                mesh.RecalculateBounds();
                TargetSceneUtility.EnsureFolder(folder);
                var path = $"{folder}/Lifted_{lifted.Count}_{TargetSceneUtility.SafeName(r.name)}.asset";
                AssetDatabase.DeleteAsset(path);
                AssetDatabase.CreateAsset(mesh, path);
                r.sharedMesh = mesh;
                EditorUtility.SetDirty(r);
                lifted.Add(r.name);
            }
            if (lifted.Count == 0) return;
            AssetDatabase.SaveAssets();
            ctx.result.Add(CheckSeverity.Ok, $"{rank.name}: on a copy, moved {string.Join(", ", lifted)} out a little from the skin, so it doesn't poke through them.");
        }

        /// <summary>The way the nearest skin faces, or zero when the point isn't close over skin.</summary>
        private static Vector3 OverSkin(Vector3 v, Dictionary<Vector3Int, List<(Vector3 p, Vector3 n)>> skin, float reach)
        {
            var c = Cell(v, reach);
            var best = reach * reach;
            var facing = Vector3.zero;
            for (var x = -1; x <= 1; x++)
            for (var y = -1; y <= 1; y++)
            for (var z = -1; z <= 1; z++)
            {
                if (!skin.TryGetValue(new Vector3Int(c.x + x, c.y + y, c.z + z), out var list)) continue;
                foreach (var (p, sn) in list)
                {
                    var d = v - p;
                    if (d.sqrMagnitude > best || Vector3.Dot(d, sn) < -reach * 0.25f) continue;
                    best = d.sqrMagnitude;
                    facing = sn;
                }
            }
            return facing;
        }

        /// <summary>From the assembled avatar back to the mesh as it is stored, for each point by its strongest bone.</summary>
        private static Func<int, Matrix4x4> ToMesh(SkinnedMeshRenderer r, int count)
        {
            var own = r.transform.worldToLocalMatrix;
            var weights = r.sharedMesh.boneWeights;
            var bind = r.sharedMesh.bindposes;
            var bones = r.bones;
            if (weights.Length != count || bones.Length == 0) return _ => own;
            var back = bones.Select((b, i) => b != null && i < bind.Length ? (b.localToWorldMatrix * bind[i]).inverse : own).ToArray();
            return i => weights[i].boneIndex0 < back.Length ? back[weights[i].boneIndex0] : own;
        }

        /// <summary>The worn clothes that always hide what is under them, as triangle corners in world space.</summary>
        public static List<Vector3> OpaqueClothes(GameObject root, HashSet<string> toggled)
        {
            var corners = new List<Vector3>();
            foreach (var r in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (r.sharedMesh == null || !r.enabled || !r.gameObject.activeInHierarchy || IsEditorOnly(r.transform)) continue;
                if (BodyName.IsMatch(r.name) && !NotBody.IsMatch(r.name) || NotCover.IsMatch(r.name)) continue;
                if (!Opaque(r) || IsToggled(r.transform, root.transform, toggled)) continue;
                corners.AddRange(Corners(r));
            }
            return corners;
        }

        private static Vector3[] Corners(SkinnedMeshRenderer r)
        {
            var points = Baked(r).verts;
            var mesh = r.sharedMesh;
            return Enumerable.Range(0, mesh.subMeshCount).Where(s => mesh.GetTopology(s) == MeshTopology.Triangles)
                .SelectMany(s => mesh.GetTriangles(s)).Select(i => points[i]).ToArray();
        }

        /// <summary>Which points hang mostly on the head: a hole in a face is worse than any skin showing through a mask.</summary>
        private static bool[] OnHead(SkinnedMeshRenderer r, string headName)
        {
            var on = new bool[r.sharedMesh.vertexCount];
            var weights = r.sharedMesh.boneWeights;
            if (headName == null || weights.Length != on.Length) return on;
            var head = r.bones.Select(b => b != null && BlenderOptimizer.IsUnder(b, headName)).ToArray();
            float Of(int bone, float weight) => bone < head.Length && head[bone] ? weight : 0;
            for (var i = 0; i < on.Length; i++)
            {
                var w = weights[i];
                on[i] = Of(w.boneIndex0, w.weight0) + Of(w.boneIndex1, w.weight1) + Of(w.boneIndex2, w.weight2) + Of(w.boneIndex3, w.weight3) > 0.5f;
            }
            return on;
        }

        private static Dictionary<Vector3Int, List<(Vector3 p, Vector3 n)>> Grid(IEnumerable<SkinnedMeshRenderer> renderers, float reach)
        {
            var grid = new Dictionary<Vector3Int, List<(Vector3 p, Vector3 n)>>();
            foreach (var c in renderers)
            {
                var (verts, normals) = Baked(c);
                for (var i = 0; i < verts.Length; i++)
                {
                    var key = Cell(verts[i], reach);
                    if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<(Vector3, Vector3)>();
                    list.Add((verts[i], normals[i]));
                }
            }
            return grid;
        }

        private static bool IsCovered(Vector3 v, Dictionary<Vector3Int, List<(Vector3 p, Vector3 n)>> grid, float reach)
        {
            var c = Cell(v, reach);
            for (var x = -1; x <= 1; x++)
            for (var y = -1; y <= 1; y++)
            for (var z = -1; z <= 1; z++)
            {
                if (!grid.TryGetValue(new Vector3Int(c.x + x, c.y + y, c.z + z), out var list)) continue;
                foreach (var (p, n) in list)
                {
                    var d = v - p;
                    // Close to the cloth, and under it (not sticking out through it).
                    if (d.sqrMagnitude <= reach * reach && Vector3.Dot(d, n) <= reach * 0.25f) return true;
                }
            }
            return false;
        }

        private static Vector3Int Cell(Vector3 p, float size) =>
            new Vector3Int(Mathf.FloorToInt(p.x / size), Mathf.FloorToInt(p.y / size), Mathf.FloorToInt(p.z / size));

        public static (Vector3[] verts, Vector3[] normals) Baked(SkinnedMeshRenderer r)
        {
            var m = new Mesh();
            r.BakeMesh(m, true);
            // useScale: the points are in the renderer's own space, scale included in its matrix.
            var tr = r.transform.localToWorldMatrix;
            var v = m.vertices.Select(x => tr.MultiplyPoint3x4(x)).ToArray();
            var n = m.normals.Length == v.Length ? m.normals.Select(x => tr.MultiplyVector(x).normalized).ToArray() : new Vector3[v.Length];
            UnityEngine.Object.DestroyImmediate(m);
            return (v, n);
        }

        private static bool NotTransparent(Renderer r) =>
            r.sharedMaterials.All(m => m != null && m.renderQueue < 2500);

        private static bool Opaque(Renderer r) =>
            r.sharedMaterials.All(m => m != null && m.renderQueue < 2450 && !(m.HasProperty("_Mode") && m.GetFloat("_Mode") > 0.5f));

        public static bool IsBodyMesh(string name) => BodyName.IsMatch(name) && !NotBody.IsMatch(name);

        /// <summary>Names of objects whose on/off state an animation changes (menu toggles).</summary>
        public static HashSet<string> ToggledNames(GameObject root)
        {
            var names = new HashSet<string>();
            var controllers = new HashSet<RuntimeAnimatorController>();
            foreach (var c in root.GetComponentsInChildren<Component>(true))
            {
                if (c == null || c is Transform || c is Renderer) continue;
                var it = new SerializedObject(c).GetIterator();
                while (it.Next(true))
                    if (it.propertyType == SerializedPropertyType.ObjectReference && it.objectReferenceValue is RuntimeAnimatorController rac)
                        controllers.Add(rac);
                // Modular Avatar Object Toggle and similar components name their targets directly.
                if (c.GetType().Name.Contains("Toggle") || c.GetType().Name.Contains("MenuItem"))
                {
                    var it2 = new SerializedObject(c).GetIterator();
                    while (it2.Next(true))
                        if (it2.propertyType == SerializedPropertyType.ObjectReference && it2.objectReferenceValue is GameObject go) names.Add(go.name);
                        else if (it2.propertyType == SerializedPropertyType.String && it2.name == "referencePath" && !string.IsNullOrEmpty(it2.stringValue)) names.Add(it2.stringValue.Split('/').Last());
                }
            }
            foreach (var rac in controllers)
                foreach (var clip in rac.animationClips)
                {
                    if (clip == null) continue;
                    foreach (var b in AnimationUtility.GetCurveBindings(clip))
                        if (!string.IsNullOrEmpty(b.path) && (b.propertyName == "m_IsActive" || b.propertyName == "m_Enabled"))
                            names.Add(b.path.Split('/').Last());
                }
            return names;
        }

        public static bool IsToggled(Transform t, Transform root, HashSet<string> toggled)
        {
            for (; t != null && t != root; t = t.parent)
                if (toggled.Contains(t.name)) return true;
            return false;
        }

        private static bool IsEditorOnly(Transform t)
        {
            for (; t != null; t = t.parent)
                if (t.CompareTag("EditorOnly")) return true;
            return false;
        }
    }
}
