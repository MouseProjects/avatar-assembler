using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace Miffin.AvatarAssembler
{
    /// <summary>
    /// Ranked scenes: reduces the avatar to the rank's triangle limit with Blender, running without a window.
    /// Each mesh is handed over as plain numbers (Blender~/optimize_avatar.py explains the reduction and its
    /// checks) and comes back as a new mesh asset in the rank's folder; bones, bind poses, materials and the
    /// imported files are not touched. Runs after hidden skin is removed and before Meshia, which then finds
    /// nothing left to do. If Blender is missing or fails, the scene keeps its meshes and Meshia reduces them.
    /// </summary>
    public class BlenderOptimizer : IAvatarPostProcessor
    {
        public int Order => 195;

        /// <summary>blender.exe, set by the automatic build. Empty: this step is off.</summary>
        public static string BlenderPath = "";

        /// <summary>The avatar this step reduced last. Meshia leaves it alone: a second pass would undo the hole checks.</summary>
        public static GameObject Reduced { get; private set; }

        private const int TimeoutMinutes = 30;
        private const string Script = "Packages/com.miffin.avatar-assembler/Blender~/optimize_avatar.py";

        // ------------------------------------------------------------ job.json and result.json (field names are shared with the script)

        [Serializable] private class UvChannel { public int size; }
        [Serializable] private class ShapeFrame { public string shape; public float weight; }

        [Serializable]
        private class JobMesh
        {
            public int id;
            public string name, input;
            public bool prop, hasNormals, hasColors, hasWeights, hasPaint;
            public int vertexCount;
            public List<UvChannel> uvChannels = new List<UvChannel>();
            public List<int> subMeshIndexCounts = new List<int>();
            /// <summary>Bones of the hands, and of the head (where blend shapes mean mouth and eyes).</summary>
            public List<int> detailBones = new List<int>(), faceBones = new List<int>(), leftFoot = new List<int>(), rightFoot = new List<int>();
            public List<ShapeFrame> shapeFrames = new List<ShapeFrame>();
        }

        [Serializable]
        private class Job
        {
            public float height;
            public int targetTriangles;
            public List<JobMesh> meshes = new List<JobMesh>();
        }

        [Serializable]
        private class ResultMesh
        {
            public int id, before, after, vertexCount;
            public bool changed;
            public string note, output;
            public List<int> subMeshIndexCounts = new List<int>();
        }

        [Serializable]
        private class Result
        {
            public string blender;
            public int triangles;
            public float seconds;
            public List<ResultMesh> meshes = new List<ResultMesh>();
        }

        /// <summary>
        /// Body shapes that clothes set only when the avatar is built (Modular Avatar), such as smaller feet in shoes.
        /// Filled in by the Modular Avatar part of this package, which this assembly can't see.
        /// </summary>
        public static Func<GameObject, IEnumerable<(SkinnedMeshRenderer renderer, string shape, float value)>> WornShapes;

        // ------------------------------------------------------------ the step

        public void Process(AssembleContext ctx)
        {
            Reduced = null;
            var rank = RankContext.Current;
            if (rank == null || rank.Unlimited || string.IsNullOrEmpty(BlenderPath)) return;
            var renderers = PropRules.Meshes(ctx.root);
            var total = renderers.Sum(r => (long)PropRules.Triangles(r));
            if (total <= rank.triangles) return;

            var usable = renderers.Where(CanReduce).ToList();
            var fixedTriangles = total - usable.Sum(r => (long)PropRules.Triangles(r));
            var target = rank.triangles - fixedTriangles;
            if (usable.Count == 0 || target <= 0) return;

            var temp = Path.Combine(Path.GetTempPath(), "Mouseembler", Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(temp);
                var job = new Job { targetTriangles = (int)target, height = Height(ctx.root, renderers) };
                var handNames = HandBones(ctx.root);
                var headName = BoneName(ctx.root, HumanBodyBones.Head);
                var leftFoot = BoneName(ctx.root, HumanBodyBones.LeftFoot);
                var rightFoot = BoneName(ctx.root, HumanBodyBones.RightFoot);
                var worn = WornShapes?.Invoke(ctx.root).ToList() ?? new List<(SkinnedMeshRenderer renderer, string shape, float value)>();
                if (worn.Count > 0)
                    Debug.Log("[Mouseembler] Blender step: body shapes set by clothes: " + string.Join(", ", worn.Select(x => $"{x.renderer.name}/{x.shape}={x.value:0}")));
                for (var i = 0; i < usable.Count; i++)
                    job.meshes.Add(Write(usable[i], i, PropRules.IsProp(usable[i], ctx), handNames, headName, leftFoot, rightFoot, worn, temp));
                File.WriteAllText(Path.Combine(temp, "job.json"), JsonUtility.ToJson(job), new UTF8Encoding(false));
                // The project can be on a network drive; Blender reads its script from the local copy.
                File.Copy(Path.GetFullPath(Script), Path.Combine(temp, "optimize_avatar.py"));

                RunBlender(temp);
                var result = JsonUtility.FromJson<Result>(File.ReadAllText(Path.Combine(temp, "result.json")));
                if (result.meshes.Count != usable.Count) throw new Exception($"{result.meshes.Count} meshes came back instead of {usable.Count}");

                // Every mesh is read before any is used, so a damaged file can't leave the avatar half done.
                var made = result.meshes.Where(m => m.changed)
                    .Select(m => (renderer: usable[m.id], mesh: Read(MeshOf(usable[m.id]), job.meshes[m.id], m, temp, rank.name))).ToList();
                var folder = $"{RankContext.OutputFolder ?? TargetSceneUtility.RecipeFolder(ctx.recipe)}/Blender_{rank.name}";
                TargetSceneUtility.EnsureFolder(folder);
                for (var i = 0; i < made.Count; i++)
                {
                    var (renderer, mesh) = made[i];
                    var path = $"{folder}/{TargetSceneUtility.SafeName(renderer.name)}_{i}.asset";
                    AssetDatabase.DeleteAsset(path);
                    AssetDatabase.CreateAsset(mesh, path);
                    if (renderer is SkinnedMeshRenderer smr) smr.sharedMesh = mesh;
                    else renderer.GetComponent<MeshFilter>().sharedMesh = mesh;
                    EditorUtility.SetDirty(renderer);
                }
                AssetDatabase.SaveAssets();
                Reduced = ctx.root;

                var after = result.triangles + fixedTriangles;
                ctx.result.Add(CheckSeverity.Ok,
                    $"Blender {result.blender} reduced copies of {made.Count} mesh(es): {total:N0} → {after:N0} triangles (limit {rank.triangles:N0}) in {result.seconds:F0} s; checked for holes.");
                foreach (var m in result.meshes.Where(m => !string.IsNullOrEmpty(m.note)))
                    ctx.result.Add(CheckSeverity.Info, $"Blender, {usable[m.id].name}: {m.note}.");
                if (after > rank.triangles)
                    ctx.result.Add(CheckSeverity.Warning, $"Blender stopped at {after:N0} triangles, over the limit of {rank.triangles:N0}: going lower would make holes. The scene may land a rank lower.");
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                ctx.result.Add(CheckSeverity.Warning, $"Blender could not reduce this scene ({e.Message}); Meshia does it instead.");
            }
            finally
            {
                // Set MOUSEEMBLER_KEEP_BLENDER=1 to keep the files and run the script on them by hand.
                if (Environment.GetEnvironmentVariable("MOUSEEMBLER_KEEP_BLENDER") == "1") Debug.Log("[Avatar Assembler] Blender: files kept in " + temp);
                else try { Directory.Delete(temp, true); } catch (Exception) { /* left for Windows to clean up */ }
            }
        }

        private static Mesh MeshOf(Renderer r) => r is SkinnedMeshRenderer smr ? smr.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;

        private static bool CanReduce(Renderer r)
        {
            // Cloth stores its settings per vertex, so its mesh has to stay the same.
            if (r.GetComponent<Cloth>() != null) return false;
            var mesh = MeshOf(r);
            for (var i = 0; i < mesh.subMeshCount; i++)
                if (mesh.GetTopology(i) != MeshTopology.Triangles) return false;
            return true;
        }

        private static float Height(GameObject root, List<Renderer> renderers)
        {
            var top = renderers.Where(r => r.gameObject.activeInHierarchy).Select(r => r.bounds.max.y).DefaultIfEmpty(1.4f).Max();
            return Mathf.Clamp(top - root.transform.position.y, 0.3f, 10f);
        }

        internal static string BoneName(GameObject root, HumanBodyBones wanted)
        {
            var animator = root.GetComponent<Animator>();
            var bone = animator != null && animator.avatar != null && animator.avatar.isHuman ? animator.GetBoneTransform(wanted) : null;
            return bone != null ? bone.name : null;
        }

        internal static bool IsUnder(Transform t, string name)
        {
            for (; t != null; t = t.parent)
                if (t.name == name) return true;
            return false;
        }

        /// <summary>Names of the hand and finger bones. Outfits have their own copies with the same names.</summary>
        private static HashSet<string> HandBones(GameObject root)
        {
            var names = new HashSet<string>();
            var animator = root.GetComponent<Animator>();
            if (animator == null || animator.avatar == null || !animator.avatar.isHuman) return names;
            foreach (HumanBodyBones b in Enum.GetValues(typeof(HumanBodyBones)))
            {
                var hand = b == HumanBodyBones.LeftHand || b == HumanBodyBones.RightHand ||
                           b >= HumanBodyBones.LeftThumbProximal && b <= HumanBodyBones.RightLittleDistal;
                var t = hand ? animator.GetBoneTransform(b) : null;
                if (t != null) names.Add(t.name);
            }
            return names;
        }

        // ------------------------------------------------------------ mesh files (same order as read_surface / write_surface in the script)

        private static JobMesh Write(Renderer r, int id, bool prop, HashSet<string> handNames, string headName, string leftFoot, string rightFoot,
            List<(SkinnedMeshRenderer renderer, string shape, float value)> worn, string folder)
        {
            var mesh = MeshOf(r);
            var n = mesh.vertexCount;
            var info = new JobMesh { id = id, name = r.name, input = $"in_{id}.bin", prop = prop, vertexCount = n };
            using (var w = new BinaryWriter(File.Create(Path.Combine(folder, info.input))))
            {
                Put(w, mesh.vertices);
                Put(w, WorldPositions(r, mesh, worn));
                var normals = mesh.normals;
                info.hasNormals = normals.Length == n;
                if (info.hasNormals) Put(w, normals);
                for (var c = 0; c < 8; c++)
                {
                    // Channels before the last used one are kept in place, even when empty.
                    if (!Enumerable.Range(c, 8 - c).Any(k => mesh.HasVertexAttribute(VertexAttribute.TexCoord0 + k))) break;
                    var uv = new List<Vector4>();
                    mesh.GetUVs(c, uv);
                    if (uv.Count != n) uv = Enumerable.Repeat(Vector4.zero, n).ToList();
                    info.uvChannels.Add(new UvChannel { size = Math.Max(2, mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord0 + c)) });
                    foreach (var v in uv) { w.Write(v.x); w.Write(v.y); w.Write(v.z); w.Write(v.w); }
                }
                var colors = mesh.colors;
                info.hasColors = colors.Length == n;
                if (info.hasColors) foreach (var c in colors) { w.Write(c.r); w.Write(c.g); w.Write(c.b); w.Write(c.a); }
                var weights = mesh.boneWeights;
                info.hasWeights = weights.Length == n;
                if (info.hasWeights)
                {
                    foreach (var b in weights) { w.Write(b.boneIndex0); w.Write(b.boneIndex1); w.Write(b.boneIndex2); w.Write(b.boneIndex3); }
                    foreach (var b in weights) { w.Write(b.weight0); w.Write(b.weight1); w.Write(b.weight2); w.Write(b.weight3); }
                    if (r is SkinnedMeshRenderer smr)
                    {
                        var bones = smr.bones;
                        for (var i = 0; i < bones.Length; i++)
                        {
                            if (bones[i] == null) continue;
                            if (handNames.Contains(bones[i].name)) info.detailBones.Add(i);
                            // Without a known head, blend shapes count everywhere.
                            if (headName == null || IsUnder(bones[i], headName)) info.faceBones.Add(i);
                            if (leftFoot != null && IsUnder(bones[i], leftFoot)) info.leftFoot.Add(i);
                            if (rightFoot != null && IsUnder(bones[i], rightFoot)) info.rightFoot.Add(i);
                        }
                    }
                }
                for (var s = 0; s < mesh.subMeshCount; s++)
                {
                    var tris = mesh.GetIndices(s);
                    info.subMeshIndexCounts.Add(tris.Length);
                    foreach (var i in tris) w.Write(i);
                }
                var dv = new Vector3[n];
                var dn = new Vector3[n];
                for (var s = 0; s < mesh.blendShapeCount; s++)
                for (var f = 0; f < mesh.GetBlendShapeFrameCount(s); f++)
                {
                    mesh.GetBlendShapeFrameVertices(s, f, dv, dn, null);
                    info.shapeFrames.Add(new ShapeFrame { shape = mesh.GetBlendShapeName(s), weight = mesh.GetBlendShapeFrameWeight(s, f) });
                    var moved = Enumerable.Range(0, n).Where(i => dv[i] != Vector3.zero || dn[i] != Vector3.zero).ToArray();
                    w.Write(moved.Length);
                    foreach (var i in moved) w.Write(i);
                    Put(w, moved.Select(i => dv[i]));
                    Put(w, moved.Select(i => dn[i]));
                }
                // The colour of every triangle of the face, so a mouth drawn as a thin dark strip can be told from skin.
                info.hasPaint = info.faceBones.Count > 0 && mesh.blendShapeCount >= 8;
                if (info.hasPaint) WritePaint(w, r, mesh);
            }
            return info;
        }

        private static void WritePaint(BinaryWriter w, Renderer r, Mesh mesh)
        {
            var uv = mesh.uv;
            var materials = r.sharedMaterials;
            for (var s = 0; s < mesh.subMeshCount; s++)
            {
                var tris = mesh.GetIndices(s);
                var material = materials.Length > 0 ? materials[Math.Min(s, materials.Length - 1)] : null;
                var texture = material != null && uv.Length == mesh.vertexCount ? TextureAtlaser.ReadMainTexture(material) : null;
                var px = texture != null ? texture.GetPixels32() : null;
                for (var i = 0; i + 2 < tris.Length; i += 3)
                {
                    var c = new Color32(255, 255, 255, 255);
                    if (px != null)
                    {
                        var p = (uv[tris[i]] + uv[tris[i + 1]] + uv[tris[i + 2]]) / 3f;
                        var x = Mathf.Min(texture.width - 1, (int)(Mathf.Repeat(p.x, 1f) * texture.width));
                        var y = Mathf.Min(texture.height - 1, (int)(Mathf.Repeat(p.y, 1f) * texture.height));
                        c = px[y * texture.width + x];
                    }
                    w.Write(c.r); w.Write(c.g); w.Write(c.b); w.Write(c.a);
                }
                if (texture != null) UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        private static Mesh Read(Mesh source, JobMesh info, ResultMesh result, string folder, string rankName)
        {
            var n = result.vertexCount;
            var mesh = new Mesh
            {
                name = source.name + "_" + rankName,
                indexFormat = n > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16,
            };
            using (var r = new BinaryReader(File.OpenRead(Path.Combine(folder, result.output))))
            {
                mesh.vertices = GetVectors(r, n);
                if (info.hasNormals) mesh.normals = GetVectors(r, n);
                for (var c = 0; c < info.uvChannels.Count; c++)
                {
                    var uv = new Vector4[n];
                    for (var i = 0; i < n; i++) uv[i] = new Vector4(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    if (!source.HasVertexAttribute(VertexAttribute.TexCoord0 + c)) continue;
                    if (info.uvChannels[c].size <= 2) mesh.SetUVs(c, uv.Select(v => new Vector2(v.x, v.y)).ToList());
                    else if (info.uvChannels[c].size == 3) mesh.SetUVs(c, uv.Select(v => new Vector3(v.x, v.y, v.z)).ToList());
                    else mesh.SetUVs(c, uv.ToList());
                }
                if (info.hasColors)
                {
                    var colors = new Color[n];
                    for (var i = 0; i < n; i++) colors[i] = new Color(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    mesh.colors = colors;
                }
                if (info.hasWeights)
                {
                    var weights = new BoneWeight[n];
                    for (var i = 0; i < n; i++)
                    {
                        weights[i].boneIndex0 = r.ReadInt32(); weights[i].boneIndex1 = r.ReadInt32();
                        weights[i].boneIndex2 = r.ReadInt32(); weights[i].boneIndex3 = r.ReadInt32();
                    }
                    for (var i = 0; i < n; i++)
                    {
                        weights[i].weight0 = r.ReadSingle(); weights[i].weight1 = r.ReadSingle();
                        weights[i].weight2 = r.ReadSingle(); weights[i].weight3 = r.ReadSingle();
                    }
                    mesh.boneWeights = weights;
                }
                mesh.bindposes = source.bindposes;
                mesh.subMeshCount = result.subMeshIndexCounts.Count;
                for (var s = 0; s < result.subMeshIndexCounts.Count; s++)
                {
                    var tris = new int[result.subMeshIndexCounts[s]];
                    for (var i = 0; i < tris.Length; i++) tris[i] = r.ReadInt32();
                    mesh.SetIndices(tris, MeshTopology.Triangles, s, false);
                }
                foreach (var frame in info.shapeFrames)
                {
                    var index = new int[r.ReadInt32()];
                    for (var i = 0; i < index.Length; i++) index[i] = r.ReadInt32();
                    var dv = new Vector3[n];
                    var dn = new Vector3[n];
                    foreach (var i in index) dv[i] = GetVector(r);
                    foreach (var i in index) dn[i] = GetVector(r);
                    mesh.AddBlendShapeFrame(frame.shape, frame.weight, dv, dn, null);
                }
                if (r.BaseStream.Position != r.BaseStream.Length) throw new Exception($"the file for {info.name} is not the expected size");
            }
            if (source.HasVertexAttribute(VertexAttribute.Tangent) && info.hasNormals && info.uvChannels.Count > 0) mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Where each vertex is on the assembled avatar: tells which meshes touch, for example at the neck.</summary>
        private static Vector3[] WorldPositions(Renderer r, Mesh mesh, List<(SkinnedMeshRenderer renderer, string shape, float value)> worn)
        {
            if (r is SkinnedMeshRenderer smr && mesh.boneWeights.Length > 0)
            {
                var before = new List<(int shape, float value)>();
                foreach (var (_, shape, value) in worn.Where(x => x.renderer == smr))
                {
                    var i = mesh.GetBlendShapeIndex(shape);
                    if (i < 0) continue;
                    before.Add((i, smr.GetBlendShapeWeight(i)));
                    smr.SetBlendShapeWeight(i, value);
                }
                var baked = new Mesh();
                smr.BakeMesh(baked, true);
                before.Reverse();
                foreach (var (shape, value) in before) smr.SetBlendShapeWeight(shape, value);
                var v = baked.vertices;
                UnityEngine.Object.DestroyImmediate(baked);
                // Baked with scale: the points are in the object's own space. Some parts come at scale 100.
                var place = r.transform.localToWorldMatrix;
                if (v.Length == mesh.vertexCount) return v.Select(p => place.MultiplyPoint3x4(p)).ToArray();
            }
            var m = r.transform.localToWorldMatrix;
            return mesh.vertices.Select(p => m.MultiplyPoint3x4(p)).ToArray();
        }

        private static void Put(BinaryWriter w, IEnumerable<Vector3> values)
        {
            foreach (var v in values) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }
        }

        private static Vector3 GetVector(BinaryReader r) => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

        private static Vector3[] GetVectors(BinaryReader r, int n)
        {
            var a = new Vector3[n];
            for (var i = 0; i < n; i++) a[i] = GetVector(r);
            return a;
        }

        // ------------------------------------------------------------ Blender

        private static void RunBlender(string folder)
        {
            if (!File.Exists(BlenderPath)) throw new FileNotFoundException("Blender is not at " + BlenderPath);
            var output = new List<string>();
            var info = new ProcessStartInfo
            {
                FileName = BlenderPath,
                // --factory-startup: the person's own Blender settings and add-ons are neither used nor changed.
                Arguments = $"--background --factory-startup --python-exit-code 1 --python \"{Path.Combine(folder, "optimize_avatar.py")}\" -- \"{Path.Combine(folder, "job.json")}\"",
                WorkingDirectory = folder,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using (var p = new Process { StartInfo = info })
            {
                DataReceivedEventHandler read = (_, e) => { if (e.Data != null) lock (output) output.Add(e.Data); };
                p.OutputDataReceived += read;
                p.ErrorDataReceived += read;
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                if (!p.WaitForExit(TimeoutMinutes * 60 * 1000))
                {
                    try { p.Kill(); } catch (Exception) { /* it just ended */ }
                    throw new TimeoutException($"it took longer than {TimeoutMinutes} minutes");
                }
                p.WaitForExit(); // the last output lines
                lock (output)
                {
                    foreach (var line in output.Where(l => l.StartsWith("[Blender] ", StringComparison.Ordinal)))
                        Debug.Log("[Avatar Assembler] " + Regex.Replace(line, @"^\[Blender\] ", "Blender: "));
                    if (p.ExitCode == 0 && File.Exists(Path.Combine(folder, "result.json"))) return;
                    var why = output.LastOrDefault(l => l.Contains("Error")) ?? output.LastOrDefault(l => l.Trim().Length > 0) ?? "no output";
                    Debug.LogWarning("Blender's output:\n" + string.Join("\n", output.Skip(Math.Max(0, output.Count - 40))));
                    throw new Exception($"exit code {p.ExitCode}: {why.Trim()}");
                }
            }
        }
    }
}
