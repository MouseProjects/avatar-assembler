using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Miffin.AvatarAssembler
{
    /// <summary>
    /// For the Excellent and Good scenes: packs every material's main texture (with its colour tint baked in)
    /// into one atlas for opaque materials and one for cutout ones, rewrites each mesh's UVs to match, and
    /// gives every renderer the same one or two Poiyomi materials. AAO can then merge all the meshes into one.
    /// Effects that need their own textures (normal maps, emission, matcaps) are given up for the rank.
    /// New meshes, atlases and materials go in &lt;recipe folder&gt;/Atlas_&lt;rank&gt;; the package's assets are untouched.
    /// </summary>
    public class TextureAtlaser : IAvatarPostProcessor
    {
        public int Order => 120;

        private const int MaxSourceSize = 1024;
        /// <summary>Plain colours and other tiny textures are enlarged to this, or they are gone in the smaller mipmaps.</summary>
        private const int MinSourceSize = 64;
        /// <summary>Each texture's own edge pixels repeated around it, so its neighbours don't blend in from a distance.</summary>
        private const int Border = 16;

        private class Source
        {
            public Material material;
            public bool cutout;
            public Texture2D pixels;
            public Rect rect;
        }

        public void Process(AssembleContext ctx)
        {
            var rank = RankContext.Current;
            if (rank == null || !rank.atlas) return;
            var poi = ProjectShader.Target;
            if (poi == null)
            {
                ctx.result.Add(CheckSeverity.Warning, "Texture atlas skipped: the shader is not in the project, so materials can't be merged.");
                return;
            }

            var renderers = ctx.root.GetComponentsInChildren<Renderer>(true)
                .Where(r => (r is SkinnedMeshRenderer || r is MeshRenderer) && (r.gameObject.activeInHierarchy || !rank.singleOutfit) && !IsEditorOnly(r.transform) && MeshOf(r) != null)
                .ToList();
            var sources = new Dictionary<Material, Source>();
            foreach (var m in renderers.SelectMany(r => r.sharedMaterials).Where(m => m != null).Distinct())
                sources[m] = new Source { material = m, cutout = ShaderFallback.WantsCutout(m, ShaderFallback.IsMissing(m) ? null : m.shader.name) };
            if (sources.Count == 0) return;

            var folder = $"{RankContext.OutputFolder ?? TargetSceneUtility.RecipeFolder(ctx.recipe)}/Atlas_{rank.name}";
            TargetSceneUtility.EnsureFolder(folder);

            var maxAtlas = rank.materialSlots <= 4 ? 2048 : 4096;
            var groupMaterials = new Dictionary<bool, Material>();
            foreach (var group in sources.Values.GroupBy(s => s.cutout))
            {
                var list = group.ToList();
                var inner = new List<Rect>();
                foreach (var s in list)
                {
                    s.pixels = WithBorder(ReadMainTexture(s.material), out var r);
                    inner.Add(r);
                }
                var atlas = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                var rects = atlas.PackTextures(list.Select(s => s.pixels).ToArray(), 0, maxAtlas, false);
                for (var i = 0; i < list.Count; i++)
                    list[i].rect = new Rect(rects[i].x + inner[i].x * rects[i].width, rects[i].y + inner[i].y * rects[i].height,
                        inner[i].width * rects[i].width, inner[i].height * rects[i].height);
                FillEmpty(atlas, rects);

                var name = group.Key ? "atlas_cutout" : "atlas_opaque";
                var texPath = $"{folder}/{name}.png";
                File.WriteAllBytes(Path.Combine(Directory.GetParent(Application.dataPath).FullName, texPath), atlas.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(atlas);
                foreach (var s in list) UnityEngine.Object.DestroyImmediate(s.pixels);
                AssetDatabase.ImportAsset(texPath, ImportAssetOptions.ForceSynchronousImport);
                if (AssetImporter.GetAtPath(texPath) is TextureImporter ti)
                {
                    ti.sRGBTexture = true;
                    ti.alphaSource = group.Key ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
                    ti.alphaIsTransparency = group.Key;
                    ti.maxTextureSize = maxAtlas;
                    ti.textureCompression = TextureImporterCompression.CompressedHQ;
                    ti.streamingMipmaps = true;
                    // Cutout parts (lace, hair ends) keep their size in the smaller mipmaps instead of thinning out.
                    ti.mipMapsPreserveCoverage = group.Key;
                    ti.alphaTestReferenceValue = 0.5f;
                    ti.SaveAndReimport();
                }

                var mat = new Material(poi) { name = $"{ctx.recipe.AvatarName}_{rank.name}_{(group.Key ? "Cutout" : "Opaque")}" };
                mat.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(texPath));
                if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);
                ProjectShader.SetMode(mat, group.Key, mat);
                var matPath = $"{folder}/{name}.mat";
                AssetDatabase.DeleteAsset(matPath);
                AssetDatabase.CreateAsset(mat, matPath);
                groupMaterials[group.Key] = mat;
            }

            var meshCount = 0;
            foreach (var r in renderers)
            {
                var original = MeshOf(r);
                var mesh = UnityEngine.Object.Instantiate(original);
                mesh.name = original.name + "_" + rank.name;
                var uvs = new List<Vector2>();
                mesh.GetUVs(0, uvs);
                if (uvs.Count != mesh.vertexCount) uvs = Enumerable.Repeat(Vector2.zero, mesh.vertexCount).ToList();

                var mats = r.sharedMaterials;
                var byGroup = new Dictionary<bool, List<int>>();
                var done = new bool[mesh.vertexCount];
                for (var sub = 0; sub < mesh.subMeshCount; sub++)
                {
                    var m = mats.Length == 0 ? null : mats[Math.Min(sub, mats.Length - 1)];
                    if (m == null || !sources.TryGetValue(m, out var s)) continue;
                    var indices = mesh.GetIndices(sub);
                    foreach (var v in indices.Distinct())
                    {
                        if (done[v]) continue;
                        done[v] = true;
                        var uv = uvs[v];
                        uvs[v] = new Vector2(s.rect.x + Mathf.Repeat(uv.x, 1f) * s.rect.width, s.rect.y + Mathf.Repeat(uv.y, 1f) * s.rect.height);
                    }
                    if (!byGroup.TryGetValue(s.cutout, out var list)) byGroup[s.cutout] = list = new List<int>();
                    list.AddRange(indices);
                }

                var groups = byGroup.Keys.OrderBy(k => k).ToList();
                mesh.SetUVs(0, uvs);
                mesh.subMeshCount = groups.Count;
                for (var i = 0; i < groups.Count; i++) mesh.SetIndices(byGroup[groups[i]], MeshTopology.Triangles, i);
                mesh.RecalculateBounds();

                var meshPath = $"{folder}/{TargetSceneUtility.SafeName(r.name)}_{meshCount++}.asset";
                AssetDatabase.DeleteAsset(meshPath);
                AssetDatabase.CreateAsset(mesh, meshPath);

                if (r is SkinnedMeshRenderer smr) smr.sharedMesh = mesh;
                else r.GetComponent<MeshFilter>().sharedMesh = mesh;
                r.sharedMaterials = groups.Select(g => groupMaterials[g]).ToArray();
                EditorUtility.SetDirty(r);
            }
            AssetDatabase.SaveAssets();

            ctx.result.Add(CheckSeverity.Ok,
                $"{rank.name}: {sources.Count} materials packed into {groupMaterials.Count} atlased {poi.name} material(s) " +
                $"({maxAtlas}px) on {meshCount} mesh(es), in {folder}. Normal maps and other effect textures are dropped for this rank.");
        }

        /// <summary>The texture, enlarged when tiny, with its edge pixels repeated around it. inner: where it sits in the result (0 to 1).</summary>
        private static Texture2D WithBorder(Texture2D source, out Rect inner)
        {
            // Whole steps and no smoothing, so the squares of a small palette stay clean.
            var step = Math.Max(1, Mathf.CeilToInt((float)MinSourceSize / Math.Min(source.width, source.height)));
            if (Math.Max(source.width, source.height) * step > MaxSourceSize) step = Math.Max(1, MaxSourceSize / Math.Max(source.width, source.height));
            int w = source.width * step, h = source.height * step, fullW = w + 2 * Border, fullH = h + 2 * Border;
            var from = source.GetPixels32();
            var to = new Color32[fullW * fullH];
            for (var y = 0; y < fullH; y++)
            {
                var row = Mathf.Clamp(y - Border, 0, h - 1) / step * source.width;
                for (var x = 0; x < fullW; x++) to[y * fullW + x] = from[row + Mathf.Clamp(x - Border, 0, w - 1) / step];
            }
            UnityEngine.Object.DestroyImmediate(source);
            var result = new Texture2D(fullW, fullH, TextureFormat.RGBA32, false);
            result.SetPixels32(to);
            result.Apply();
            inner = new Rect((float)Border / fullW, (float)Border / fullH, (float)w / fullW, (float)h / fullH);
            return result;
        }

        /// <summary>
        /// Space no texture uses gets the atlas' average colour, fully opaque. Left empty it is transparent, and in
        /// small mipmaps that would cut holes in the parts packed next to it.
        /// </summary>
        private static void FillEmpty(Texture2D atlas, Rect[] rects)
        {
            int w = atlas.width, h = atlas.height;
            var used = new bool[w * h];
            foreach (var r in rects)
            {
                int x0 = Mathf.RoundToInt(r.xMin * w), x1 = Mathf.RoundToInt(r.xMax * w), y0 = Mathf.RoundToInt(r.yMin * h), y1 = Mathf.RoundToInt(r.yMax * h);
                for (var y = Math.Max(0, y0); y < Math.Min(h, y1); y++)
                for (var x = Math.Max(0, x0); x < Math.Min(w, x1); x++) used[y * w + x] = true;
            }
            var px = atlas.GetPixels32();
            long red = 0, green = 0, blue = 0, count = 0;
            for (var i = 0; i < px.Length; i++)
                if (used[i] && px[i].a > 127) { red += px[i].r; green += px[i].g; blue += px[i].b; count++; }
            if (count == 0) return;
            var fill = new Color32((byte)(red / count), (byte)(green / count), (byte)(blue / count), 255);
            for (var i = 0; i < px.Length; i++) if (!used[i]) px[i] = fill;
            atlas.SetPixels32(px);
            atlas.Apply();
        }

        private static Mesh MeshOf(Renderer r) =>
            r is SkinnedMeshRenderer smr ? smr.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;

        private static bool IsEditorOnly(Transform t)
        {
            for (; t != null; t = t.parent)
                if (t.CompareTag("EditorOnly")) return true;
            return false;
        }

        /// <summary>
        /// The material's main texture times its colour, as a readable copy no bigger than MaxSourceSize.
        /// Reads the saved properties directly, so it also works when the material's shader is missing.
        /// </summary>
        internal static Texture2D ReadMainTexture(Material m)
        {
            Texture tex = null;
            var color = Color.white;
            var so = new SerializedObject(m);
            var texEnvs = so.FindProperty("m_SavedProperties.m_TexEnvs");
            for (var i = 0; texEnvs != null && i < texEnvs.arraySize; i++)
            {
                var e = texEnvs.GetArrayElementAtIndex(i);
                if (e.FindPropertyRelative("first").stringValue == "_MainTex")
                    tex = e.FindPropertyRelative("second.m_Texture").objectReferenceValue as Texture;
            }
            var colors = so.FindProperty("m_SavedProperties.m_Colors");
            for (var i = 0; colors != null && i < colors.arraySize; i++)
            {
                var e = colors.GetArrayElementAtIndex(i);
                if (e.FindPropertyRelative("first").stringValue == "_Color") color = e.FindPropertyRelative("second").colorValue;
            }

            if (tex == null)
            {
                var solid = new Texture2D(8, 8, TextureFormat.RGBA32, false);
                solid.SetPixels(Enumerable.Repeat(color, 64).ToArray());
                solid.Apply();
                return solid;
            }

            var scale = Mathf.Min(1f, (float)MaxSourceSize / Mathf.Max(tex.width, tex.height));
            var w = Mathf.Max(4, Mathf.RoundToInt(tex.width * scale));
            var h = Mathf.Max(4, Mathf.RoundToInt(tex.height * scale));
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var previous = RenderTexture.active;
            Graphics.Blit(tex, rt);
            RenderTexture.active = rt;
            var copy = new Texture2D(w, h, TextureFormat.RGBA32, false);
            copy.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);

            if (color != Color.white)
            {
                var px = copy.GetPixels();
                for (var i = 0; i < px.Length; i++) px[i] *= color;
                copy.SetPixels(px);
            }
            copy.Apply();
            return copy;
        }
    }
}
