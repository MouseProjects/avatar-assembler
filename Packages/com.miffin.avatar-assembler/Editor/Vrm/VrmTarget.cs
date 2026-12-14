using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRM;
using Object = UnityEngine.Object;

namespace Miffin.AvatarAssembler.Vrm
{
    /// <summary>
    /// VRM: one look of the avatar (the base with one outfit, worn all the time) built like the Full scene,
    /// baked with Modular Avatar, converted to VRM in its own scene and exported as a .vrm file for each
    /// chosen app (VSeeFace: VRM 0.x; AI companion: VRM 1.0 unless set to 0.x).
    /// </summary>
    public class VrmTarget : IAvatarTarget
    {
        public AvatarTargets Target => AvatarTargets.Vrm;
        public string DisplayName => "VRM";
        public string SceneSuffix => "VRM";

        public bool IsAvailable(out string reason)
        {
            if (Shader.Find("VRM/MToon") == null)
            {
                reason = "UniVRM's MToon shader is missing. Add UniVRM (com.vrmc.gltf, com.vrmc.univrm, com.vrmc.vrm).";
                return false;
            }
            if (TargetRegistry.Measurer == null)
            {
                reason = "Needs Modular Avatar and the VRChat Avatars SDK to bake the outfit onto the avatar first.";
                return false;
            }
            reason = null;
            return true;
        }

        public GenerateResult Generate(AvatarRecipe recipe)
        {
            var result = new GenerateResult();
            if (!IsAvailable(out var reason))
            {
                result.Add(CheckSeverity.Error, reason);
                return result;
            }
            var ownRank = RankContext.Current == null;
            if (ownRank) RankContext.Current = RankBudget.Vrm;
            try
            {
                var root = TargetSceneUtility.CreateTargetScene(recipe, this, result);
                if (root == null || string.IsNullOrEmpty(result.scenePath)) return result;

                var dir = Path.GetDirectoryName(result.scenePath).Replace('\\', '/');
                var stem = Path.GetFileNameWithoutExtension(result.scenePath);
                var bakedFolder = $"{dir}/Baked_{stem}";
                AssetDatabase.DeleteAsset(bakedFolder);
                var baked = TargetRegistry.Measurer.Bake(root, bakedFolder);
                Object.DestroyImmediate(root);

                var look = string.IsNullOrEmpty(VrmOptions.LookName) ? "Full" : VrmOptions.LookName;
                var title = $"{recipe.AvatarName} ({look})";
                var summary = VrmConverter.Convert(baked, $"{dir}/VRM_{stem}", title, result);
                Report(summary, result);

                var scene = baked.scene;
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                Selection.activeGameObject = baked;

                Export(baked, recipe.AvatarName, look, result);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                result.Add(CheckSeverity.Error, "VRM conversion failed: " + e.Message);
            }
            finally
            {
                if (ownRank) RankContext.Current = null;
            }
            result.success = !result.checks.Any(c => c.severity == CheckSeverity.Error);
            return result;
        }

        private static void Report(VrmConverter.Summary s, GenerateResult result)
        {
            result.Add(CheckSeverity.Ok, $"VRM: {s.materials} material(s) converted to MToon copies (the originals are unchanged).");
            var wanted = new[] { "A", "I", "U", "E", "O", "Blink", "Joy", "Angry", "Sorrow", "Fun" };
            var missing = wanted.Where(w => !s.expressions.Contains(w)).ToList();
            result.Add(missing.Count == 0 ? CheckSeverity.Ok : CheckSeverity.Info,
                "VRM expressions found: " + (s.expressions.Count == 0 ? "none" : string.Join(", ", s.expressions)) +
                (missing.Count == 0 ? "." : $". Not found by name (empty, set them in the scene's BlendShapeAvatar if you want them): {string.Join(", ", missing)}."));
            if (s.perfectSync > 0)
                result.Add(CheckSeverity.Ok, $"Perfect sync: {s.perfectSync} of 52 ARKit face shapes found and added for VSeeFace.");
            result.Add(CheckSeverity.Ok, $"Spring bones: {s.springs} group(s) from PhysBones, {s.colliders} collider(s).");
            result.Add(s.lookAt ? CheckSeverity.Ok : CheckSeverity.Info,
                s.lookAt ? "Eye look: eye bones." : "Eye look: no eye bones in the humanoid rig, so the eyes won't follow the camera.");
        }

        private static void Export(GameObject root, string avatarName, string look, GenerateResult result)
        {
            var apps = (VrmOptions.Apps ?? new List<string>()).Where(a => !string.IsNullOrWhiteSpace(a))
                .Select(a => a.Trim().ToLowerInvariant()).Distinct().ToList();
            if (apps.Count == 0) apps.Add(VrmApps.Vrm0);

            var meta = root.GetComponent<VRMMeta>()?.Meta;
            var settings = ScriptableObject.CreateInstance<VRMExportSettings>();
            settings.PoseFreeze = true;
            settings.ForceTPose = true;
            settings.ReduceBlendshape = false;
            settings.ReduceBlendshapeClip = false;
            byte[] vrm0;
            try { vrm0 = VRMEditorExporter.Export(root, meta, settings); }
            finally { Object.DestroyImmediate(settings); }

            var folder = VrmOptions.ExportFolder(avatarName);
            Directory.CreateDirectory(folder);
            byte[] vrm1 = null;
            foreach (var app in apps)
            {
                var wantsVrm1 = VrmApps.WantsVrm1(app, VrmOptions.CompanionVersion);
                byte[] bytes;
                if (!wantsVrm1) bytes = vrm0;
                else
                {
#if AA_VRM10
                    vrm1 = vrm1 ?? UniVRM10.Migrator.Migrate(vrm0, Vrm10Meta(meta));
                    bytes = vrm1;
#else
                    result.Add(CheckSeverity.Warning, $"{VrmApps.Label(app)}: VRM 1.0 needs UniVRM's com.vrmc.vrm package; skipped.");
                    continue;
#endif
                }
                var path = Path.Combine(folder, $"{TargetSceneUtility.SafeName(look)} - {VrmApps.Label(app)}.vrm");
                File.WriteAllBytes(path, bytes);
                result.Add(CheckSeverity.Ok, $"Exported for {VrmApps.Label(app)} ({(wantsVrm1 ? "VRM 1.0" : "VRM 0.x")}, {bytes.Length / (1024f * 1024f):F1} MB): {path}");
            }
        }

#if AA_VRM10
        private static UniVRM10.VRM10ObjectMeta Vrm10Meta(VRMMetaObject meta)
        {
            return new UniVRM10.VRM10ObjectMeta
            {
                Name = meta != null && !string.IsNullOrEmpty(meta.Title) ? meta.Title : "Avatar",
                Version = meta?.Version ?? "1.0",
                Authors = new List<string> { VrmConverter.AuthorName() },
                References = new List<string> { meta?.Reference ?? "" },
                AvatarPermission = UniGLTF.Extensions.VRMC_vrm.AvatarPermissionType.onlyAuthor,
                ViolentUsage = false,
                SexualUsage = false,
                CommercialUsage = UniGLTF.Extensions.VRMC_vrm.CommercialUsageType.personalNonProfit,
                PoliticalOrReligiousUsage = false,
                AntisocialOrHateUsage = false,
                CreditNotation = UniGLTF.Extensions.VRMC_vrm.CreditNotationType.required,
                Redistribution = false,
                Modification = UniGLTF.Extensions.VRMC_vrm.ModificationType.prohibited,
            };
        }
#endif
    }
}
