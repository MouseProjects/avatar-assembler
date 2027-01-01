using System;
using System.IO;
using System.Linq;
using Miffin.AvatarAssembler;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

// Throwaway check: pictures of every ranked scene and of the same avatar without triangle reduction.
public static class BlenderCheckSnapshot
{
    static string outDir;

    public static void Run()
    {
        try
        {
            var args = Environment.GetCommandLineArgs();
            outDir = args[Array.IndexOf(args, "-bcOut") + 1];
            Directory.CreateDirectory(outDir);
            var recipe = AssetDatabase.FindAssets("t:AvatarRecipe").Select(AssetDatabase.GUIDToAssetPath)
                .Select(AssetDatabase.LoadAssetAtPath<AvatarRecipe>).First();
            var scenes = AssetDatabase.FindAssets("t:Scene", new[] { "Assets" }).Select(AssetDatabase.GUIDToAssetPath).ToList();
            foreach (var s in scenes) Debug.Log("[BC] scene " + s);
            var ranks = (Environment.GetEnvironmentVariable("BC_RANKS") ?? "Excellent,Good").Split(',');
            foreach (var rank in ranks.Where(r => r != "Full"))
            {
                var path = scenes.First(s => s.StartsWith("Assets/Avatars/") && Path.GetFileNameWithoutExtension(s).Contains(rank));
                var root = EditorSceneManager.OpenScene(path).GetRootGameObjects().First(g => g.name == recipe.AvatarName);
                Shoot(root, rank);
            }
            var full = scenes.FirstOrDefault(s => s.StartsWith("Assets/Avatars/") && Path.GetFileNameWithoutExtension(s).Contains("Full"));
            if (full != null) Full(EditorSceneManager.OpenScene(full).GetRootGameObjects().First(g => g.name == recipe.AvatarName));
            Debug.Log("[BC] DONE");
            EditorApplication.Exit(0);
        }
        catch (Exception e) { Debug.LogException(e); Debug.Log("[BC] FAILED " + e.Message); EditorApplication.Exit(1); }
    }

    // The Full scene as built (nothing saved), as it stands when it is uploaded: baked into a new folder.
    static void Full(GameObject root)
    {
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            Debug.Log($"[BC] full scene {r.name}: shown {r.enabled && r.gameObject.activeInHierarchy}, under {(r.transform.parent ? r.transform.parent.name : "-")}, empty slots {r.sharedMaterials.Count(x => x == null)}");
        var folder = "Assets/BlenderCheck/Full_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
        TargetSceneUtility.EnsureFolder(folder);
        var baked = TargetRegistry.Measurer.Bake(root, folder + "/Baked");
        UnityEngine.Object.DestroyImmediate(root);
        Shoot(baked, "Full");
    }

    static void Shoot(GameObject root, string tag)
    {
        root.SetActive(true);
        long tris = 0;
        foreach (var r in root.GetComponentsInChildren<Renderer>())
        {
            if (r is SkinnedMeshRenderer smr) { smr.updateWhenOffscreen = true; smr.forceMatrixRecalculationPerRender = true; }
            var mesh = r is SkinnedMeshRenderer s2 ? s2.sharedMesh : r.TryGetComponent<MeshFilter>(out var mf) ? mf.sharedMesh : null;
            if (mesh == null) continue;
            long t = 0; for (var i = 0; i < mesh.subMeshCount; i++) t += mesh.GetIndexCount(i) / 3;
            tris += t;
            Debug.Log($"[BC] {tag} mesh {r.name}: {t} tris, {mesh.vertexCount} verts, mats {string.Join("|", r.sharedMaterials.Select(m => m ? m.name + " (" + m.shader.name + ")" : "null"))}");
        }
        Debug.Log($"[BC] {tag} total {tris} tris");
        foreach (var l in UnityEngine.Object.FindObjectsOfType<Light>()) l.enabled = false;
        var lg = new GameObject("BCLight"); var li = lg.AddComponent<Light>(); li.type = LightType.Directional; li.intensity = 0.9f;
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(.45f, .45f, .45f);
        var an = root.GetComponent<Animator>();
        Func<HumanBodyBones, Vector3> B = b => { var t = an.GetBoneTransform(b); if (t == null) throw new Exception("bone gone: " + b); return t.position; };
        var mid = root.transform.position + Vector3.up * .75f;
        var h = 1.7f;
        View(lg, tag, "front", mid, Vector3.forward, h, 1200, 1600);
        View(lg, tag, "back", mid, Vector3.back, h, 1200, 1600);
        View(lg, tag, "side", mid, Vector3.right, h, 1200, 1600);
        var head = B(HumanBodyBones.Head);
        var face = head + Vector3.up * 0.05f;
        View(lg, tag, "face", face, Vector3.forward, 0.32f);
        View(lg, tag, "face34", face, new Vector3(.7f, 0, .7f), 0.32f);
        View(lg, tag, "nose", face + Vector3.down * .02f, Vector3.forward, 0.12f);
        foreach (var (n, x) in new[] { ("L", -1f), ("R", 1f) })
        {
            View(lg, tag, "face-flat" + n, face, new Vector3(x, 0, .3f), 0.32f);
            View(lg, tag, "head-side" + n, head + Vector3.up * .12f, new Vector3(x, .25f, .35f), 0.5f);      // ears
            var arm = Vector3.Lerp(B(n == "L" ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm), B(n == "L" ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand), .3f);
            View(lg, tag, "cuff" + n, arm, new Vector3(0, .1f, 1), .5f);
            var hand = B(n == "L" ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            View(lg, tag, "hand" + n, hand, new Vector3(0, .1f, 1), 0.3f);
            var foot = B(n == "L" ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot); foot.y = root.transform.position.y + .045f; foot.z += .04f;
            View(lg, tag, "shoe" + n + "-out", foot, new Vector3(x, .1f, 0), .2f);
            View(lg, tag, "shoe" + n + "-sole", foot, new Vector3(0, -1, .1f), .24f);
            View(lg, tag, "boot" + n, foot + Vector3.up * .14f, new Vector3(x, .1f, .3f), .46f);
        }
        View(lg, tag, "head-front", head + Vector3.up * .12f, new Vector3(0, .15f, 1), 0.5f);
        View(lg, tag, "head-top", head + Vector3.up * .12f, new Vector3(0, 1, .4f), 0.5f);
        View(lg, tag, "head-back", head + Vector3.up * .12f, new Vector3(0, .3f, -1), 0.5f);
        View(lg, tag, "neck", B(HumanBodyBones.Neck), new Vector3(0, -.15f, 1), 0.22f);
        var hips = B(HumanBodyBones.Hips);
        View(lg, tag, "hips-front", hips, new Vector3(0, .1f, 1), 0.5f);
        View(lg, tag, "tail-back", hips, new Vector3(0, .15f, -1), 0.8f);
        View(lg, tag, "tail-side", hips, new Vector3(1, .1f, -.3f), 0.8f);
        var chest = B(HumanBodyBones.Chest);
        View(lg, tag, "chest", chest, new Vector3(0, 0, 1), 0.4f);
        View(lg, tag, "chest-side", chest, new Vector3(1, .1f, .3f), 0.4f);
        foreach (var d in new[] { 3f, 6f, 12f }) Far(lg, tag, $"far{d:0}", mid, new Vector3(0, .1f, 1), d);
        Far(lg, tag, "far6-back", mid, new Vector3(0, .1f, -1), 6);
        Shapes(lg, root, tag, face);
        Points(root, tag);
        Pose(an);
        View(lg, tag, "pose-front", mid, Vector3.forward, 1.9f, 1200, 1600);
        View(lg, tag, "pose-back", mid, Vector3.back, 1.9f, 1200, 1600);
        View(lg, tag, "pose-side", mid, Vector3.right, 1.9f, 1200, 1600);
        View(lg, tag, "pose-hips", B(HumanBodyBones.Hips), new Vector3(.4f, .1f, 1), .6f);
        UnityEngine.Object.DestroyImmediate(lg);
    }

    // Arms raised, one leg forward with the knee bent. In world space, so it does not depend on how the bones are turned.
    static void Pose(Animator an)
    {
        Action<HumanBodyBones, Vector3, float> turn = (b, axis, deg) => { var t = an.GetBoneTransform(b); if (t) t.rotation = Quaternion.AngleAxis(deg, axis) * t.rotation; };
        turn(HumanBodyBones.LeftUpperArm, Vector3.forward, -60);
        turn(HumanBodyBones.RightUpperArm, Vector3.forward, 60);
        turn(HumanBodyBones.LeftLowerArm, Vector3.right, -50);
        turn(HumanBodyBones.LeftUpperLeg, Vector3.right, -60);
        turn(HumanBodyBones.LeftLowerLeg, Vector3.right, 70);
        turn(HumanBodyBones.Spine, Vector3.up, 20);
        turn(HumanBodyBones.Head, Vector3.up, 25);
    }

    static void Shapes(GameObject lg, GameObject root, string tag, Vector3 face)
    {
        var ad = root.GetComponent<VRCAvatarDescriptor>();
        var smr = ad.VisemeSkinnedMesh;
        Action<string, SkinnedMeshRenderer, int> shot = (name, r, i) =>
        {
            if (r == null || i < 0 || i >= r.sharedMesh.blendShapeCount) { Debug.Log($"[BC] {tag} {name}: shape MISSING ({i})"); return; }
            var was = r.GetBlendShapeWeight(i);
            r.SetBlendShapeWeight(i, 100);
            View(lg, tag, name, face + Vector3.down * .02f, Vector3.forward, 0.2f);
            r.SetBlendShapeWeight(i, was);
        };
        shot("mouth-aa", smr, smr.sharedMesh.GetBlendShapeIndex(ad.VisemeBlendShapes[10]));
        shot("mouth-oh", smr, smr.sharedMesh.GetBlendShapeIndex(ad.VisemeBlendShapes[13]));
        var eye = ad.customEyeLookSettings;
        shot("blink", eye.eyelidsSkinnedMesh, eye.eyelidsBlendshapes != null && eye.eyelidsBlendshapes.Length > 0 ? eye.eyelidsBlendshapes[0] : -1);
    }

    // Every mesh as it stands, for see2.py.
    static void Points(GameObject root, string tag)
    {
        var dir = Environment.GetEnvironmentVariable("BC_POINTS"); if (string.IsNullOrEmpty(dir)) return;
        foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            if (smr.sharedMesh == null) continue;
            var b = new Mesh(); smr.BakeMesh(b, true);
            var v = b.vertices.Select(p => root.transform.InverseTransformPoint(smr.transform.TransformPoint(p))).ToArray(); var t = b.triangles;
            using (var w = new BinaryWriter(File.Create(Path.Combine(dir, $"{tag}_{string.Concat(smr.name.Split(Path.GetInvalidFileNameChars()))}.bin"))))
            { w.Write(v.Length); w.Write(t.Length); foreach (var p in v) { w.Write(p.x); w.Write(p.y); w.Write(p.z); } foreach (var i in t) w.Write(i); }
            UnityEngine.Object.DestroyImmediate(b);
        }
    }

    // height = metres shown from top to bottom of the picture
    static void View(GameObject light, string tag, string name, Vector3 at, Vector3 from, float height, int w = 1200, int hpx = 1200)
    {
        from = from.normalized;
        Picture(light, tag, name, at, at + from * (height / (2f * Mathf.Tan(10f * Mathf.Deg2Rad))), 20, w, hpx, w, 8);
    }

    // What another player sees: 60 degree view, 1920x1080, from d metres.
    static void Far(GameObject light, string tag, string name, Vector3 at, Vector3 from, float d) =>
        Picture(light, tag, name, at, at + from.normalized * d, 60, 1920, 1080, Mathf.Min(1080, Mathf.RoundToInt(1080 * 2.1f / d)) / 2 * 2, 4);

    static void Picture(GameObject light, string tag, string name, Vector3 at, Vector3 eye, float fov, int w, int hpx, int cut, int aa)
    {
        var go = new GameObject("BCCam");
        var cam = go.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.25f, 0.62f, 0.42f);
        cam.fieldOfView = fov; cam.nearClipPlane = 0.02f; cam.farClipPlane = 50; cam.allowHDR = false;
        go.transform.position = eye;
        go.transform.LookAt(at, Mathf.Abs((eye - at).normalized.y) > .9f ? Vector3.forward : Vector3.up);
        light.transform.rotation = go.transform.rotation * Quaternion.Euler(20, 20, 0);
        var rt = new RenderTexture(w, hpx, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = aa };
        cam.targetTexture = rt; cam.Render(); cam.Render();
        RenderTexture.active = rt;
        var tall = cut == w ? hpx : cut;
        var tex = new Texture2D(cut, tall, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect((w - cut) / 2, (hpx - tall) / 2, cut, tall), 0, 0); tex.Apply();
        File.WriteAllBytes(Path.Combine(outDir, $"{name}_{tag}.png"), tex.EncodeToPNG());
        RenderTexture.active = null;
        UnityEngine.Object.DestroyImmediate(tex); UnityEngine.Object.DestroyImmediate(go); rt.Release();
    }
}
