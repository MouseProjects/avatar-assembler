using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Dynamics.PhysBone.Components;

namespace Miffin.AvatarAssembler.VRChat
{
    /// <summary>PC VRChat: the assembled avatar as is, plus a pre-upload checklist.</summary>
    public class PcVrchatTarget : IAvatarTarget
    {
        public AvatarTargets Target => AvatarTargets.PcVrchat;
        public string DisplayName => "PC VRChat";
        public string SceneSuffix => "PC_VRC";

        public bool IsAvailable(out string reason)
        {
            reason = null;
            return true;
        }

        public GenerateResult Generate(AvatarRecipe recipe)
        {
            var result = new GenerateResult();
            var root = TargetSceneUtility.CreateTargetScene(recipe, this, result);
            if (root == null) return result;

            ShaderFallback.Apply(root, TargetSceneUtility.RecipeFolder(recipe), AssemblerSettings.instance.pcShaderMode, result);
            ShaderPresets.Apply(root, RankContext.OutputFolder ?? TargetSceneUtility.RecipeFolder(recipe), AssemblerSettings.instance.shaderPreset, result);
            Check(root, result);
            TargetSceneUtility.SaveActiveScene(result);
            result.success = !result.checks.Any(c => c.severity == CheckSeverity.Error);
            return result;
        }

        private static void Check(GameObject root, GenerateResult result)
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
                result.Add(CheckSeverity.Warning,
                    "Build target is not Windows. Switch to PC in the VRChat SDK panel before uploading this scene.");

            var descriptor = root.GetComponent<VRCAvatarDescriptor>();
            if (descriptor == null)
            {
                result.Add(CheckSeverity.Error,
                    "The base prefab has no VRC Avatar Descriptor. Use the base's VRChat prefab, not the raw FBX.");
            }
            else
            {
                result.Add(CheckSeverity.Ok, "VRC Avatar Descriptor found.");
                if (descriptor.ViewPosition == Vector3.zero)
                    result.Add(CheckSeverity.Warning, "View position is at 0,0,0. Set it at the eyes in the Avatar Descriptor.");
                if (descriptor.lipSync == VRC.SDKBase.VRC_AvatarDescriptor.LipSyncStyle.Default)
                    result.Add(CheckSeverity.Info, "Lip sync is set to Default. Most Booth bases use Viseme Blend Shape.");
                if (!descriptor.customExpressions || descriptor.expressionsMenu == null)
                    result.Add(CheckSeverity.Info,
                        "No custom expression menu on the base. That is fine; menus added with Modular Avatar are still merged at upload.");
            }

            var animator = root.GetComponent<Animator>();
            if (animator == null || animator.avatar == null || !animator.avatar.isHuman)
                result.Add(CheckSeverity.Error, "The avatar needs a humanoid Animator on its root.");

            // Rough stats before Modular Avatar merges anything at build time. The SDK's build panel shows
            // the final performance rank.
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            var skinned = renderers.OfType<SkinnedMeshRenderer>().ToArray();
            long triangles = 0;
            foreach (var smr in skinned)
                if (smr.sharedMesh != null && !PropRules.IsEditorOnly(smr.transform)) triangles += CountTriangles(smr.sharedMesh);
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
                if (mf.sharedMesh != null && !PropRules.IsEditorOnly(mf.transform)) triangles += CountTriangles(mf.sharedMesh);
            var materialSlots = renderers.Sum(r => r.sharedMaterials.Length);

            // Booth packages ship materials for lilToon or Poiyomi but not the shader itself. Without it
            // Unity shows them pink and the upload looks broken.
            var brokenShaders = renderers.SelectMany(r => r.sharedMaterials)
                .Where(m => m != null && (m.shader == null || m.shader.name == "Hidden/InternalErrorShader" || !m.shader.isSupported))
                .Distinct().ToArray();
            if (brokenShaders.Length > 0)
            {
                var names = string.Join(", ", brokenShaders.Take(5).Select(m => m.name));
                result.Add(CheckSeverity.Warning,
                    $"{brokenShaders.Length} material(s) have a missing shader and show pink ({names}{(brokenShaders.Length > 5 ? ", …" : "")}). " +
                    "Add the shader the package needs (usually lilToon or Poiyomi) to this project in ALCOM, then generate again.");
            }
            var physBones = root.GetComponentsInChildren<VRCPhysBone>(true).Length;

            result.Add(CheckSeverity.Info,
                $"Before build: {triangles:N0} triangles, {skinned.Length} skinned meshes, {materialSlots} material slots, {physBones} PhysBones.");

            // PC "Poor" limits; above them the avatar ranks Very Poor.
            var reducer = root.GetComponentsInChildren<MonoBehaviour>(true)
                .FirstOrDefault(m => m != null && m.GetType().Name == "MeshiaCascadingAvatarMeshSimplifier");
            if (triangles > 70000 && reducer == null)
                result.Add(CheckSeverity.Warning, "Over 70,000 triangles: Very Poor on PC.");
            else if (triangles > 70000)
                result.Add(CheckSeverity.Info, "Over 70,000 triangles in the scene; Meshia reduces them at upload.");
            var merged = root.GetComponentsInChildren<MonoBehaviour>(true).Any(m => m != null && m.GetType().Name == "MergeSkinnedMesh");
            if (merged)
                result.Add(CheckSeverity.Info, "AAO Merge Skinned Mesh joins the visible meshes into one at upload.");
            else if (skinned.Length > 16)
                result.Add(CheckSeverity.Warning, "Over 16 skinned meshes: Very Poor on PC. AAO Avatar Optimizer can merge them.");
            if (materialSlots > 32 && !merged)
                result.Add(CheckSeverity.Warning, "Over 32 material slots: Very Poor on PC.");
            if (physBones > 32)
                result.Add(CheckSeverity.Warning,
                    "Over 32 PhysBone components before upload: Very Poor on PC unless AAO can merge enough of them. Check the rank in the SDK Builder.");

            result.Add(CheckSeverity.Info,
                "Next: open VRChat SDK > Show Control Panel > Builder, check the performance rank, then Build and Test or upload.");
        }

        private static long CountTriangles(Mesh mesh)
        {
            long count = 0;
            for (var i = 0; i < mesh.subMeshCount; i++) count += mesh.GetIndexCount(i) / 3;
            return count;
        }
    }
}
