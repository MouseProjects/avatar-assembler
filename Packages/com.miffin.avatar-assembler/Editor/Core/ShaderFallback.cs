using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Miffin.AvatarAssembler
{
    public enum PcShaderMode
    {
        [InspectorName("Keep the package's shaders")] KeepOriginal,
        [InspectorName("Poiyomi for missing shaders")] PoiyomiForMissing,
        [InspectorName("Poiyomi for every material")] PoiyomiForAll,
    }

    /// <summary>
    /// Booth packages ship materials for a shader that is often not in the project (lilToon, an older
    /// Poiyomi). This makes Poiyomi copies of those materials next to the recipe and puts them on the
    /// generated avatar. The package's own materials are never changed.
    /// </summary>
    public static class ShaderFallback
    {
        private static readonly string[] PoiyomiShaderNames =
        {
            ".poiyomi/Poiyomi Pro",
            ".poiyomi/Poiyomi Toon",
            ".poiyomi/Poiyomi 9.0/Poiyomi Pro",
            ".poiyomi/Poiyomi 9.0/Poiyomi Toon",
            ".poiyomi/Poiyomi 8.1/Poiyomi Pro",
            ".poiyomi/Poiyomi 8.1/Poiyomi Toon",
        };

        public static bool IsMissing(Material m)
        {
            return m != null && (m.shader == null || m.shader.name == "Hidden/InternalErrorShader" || !m.shader.isSupported);
        }

        public static bool IsPoiyomi(Shader s) => s != null && s.name.IndexOf("poiyomi", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>The main Poiyomi shader in this project (Pro first), or null.</summary>
        public static Shader FindPoiyomi()
        {
            foreach (var name in PoiyomiShaderNames)
            {
                var s = Shader.Find(name);
                if (s != null && s.isSupported) return s;
            }
            // Other versions put the version in the menu path; take any main Pro/Toon shader.
            return AssetDatabase.FindAssets("t:Shader")
                .Select(g => AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(s => s != null && s.isSupported && IsPoiyomi(s) &&
                            (s.name.EndsWith("Poiyomi Pro") || s.name.EndsWith("Poiyomi Toon")))
                .OrderByDescending(s => s.name.EndsWith("Poiyomi Pro"))
                .FirstOrDefault();
        }

        public static void Apply(GameObject root, string outputFolder, PcShaderMode mode, GenerateResult result)
        {
            if (mode == PcShaderMode.KeepOriginal) return;

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            var todo = renderers.SelectMany(r => r.sharedMaterials)
                .Where(m => m != null && (mode == PcShaderMode.PoiyomiForAll ? !ProjectShader.IsTarget(m.shader) : IsMissing(m)))
                .Distinct().ToList();
            if (todo.Count == 0) return;

            var poi = ProjectShader.Target;
            if (poi == null)
            {
                result.Add(CheckSeverity.Warning,
                    $"{todo.Count} material(s) need the project's shader ({(ProjectShader.Family == "" ? "Poiyomi" : ProjectShader.Family)}), but it is not in this project. " +
                    "Search the library for \"Poi\", press Import into project, then generate again.");
                return;
            }

            var folder = outputFolder.TrimEnd('/') + "/Materials_PC";
            TargetSceneUtility.EnsureFolder(folder);

            var map = new Dictionary<Material, Material>();
            var withTexture = 0;
            var cutout = 0;
            foreach (var source in todo)
            {
                var originalShader = IsMissing(source) ? null : source.shader.name;
                var copy = new Material(source) { name = source.name };
                copy.shader = poi;
                var wantsCutout = WantsCutout(source, originalShader);
                ProjectShader.SetMode(copy, wantsCutout, source);
                if (wantsCutout) cutout++;
                if (copy.HasProperty("_MainTex") && copy.GetTexture("_MainTex") != null) withTexture++;

                var path = $"{folder}/{TargetSceneUtility.SafeName(source.name)}.mat";
                var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (existing != null)
                {
                    existing.shader = copy.shader;
                    existing.CopyPropertiesFromMaterial(copy);
                    existing.shaderKeywords = copy.shaderKeywords;
                    existing.renderQueue = copy.renderQueue;
                    EditorUtility.SetDirty(existing);
                    UnityEngine.Object.DestroyImmediate(copy);
                    map[source] = existing;
                }
                else
                {
                    AssetDatabase.CreateAsset(copy, path);
                    map[source] = copy;
                }
            }
            AssetDatabase.SaveAssets();

            foreach (var r in renderers)
            {
                var mats = r.sharedMaterials;
                var changed = false;
                for (var i = 0; i < mats.Length; i++)
                {
                    if (mats[i] != null && map.TryGetValue(mats[i], out var replacement))
                    {
                        mats[i] = replacement;
                        changed = true;
                    }
                }
                if (changed)
                {
                    Undo.RecordObject(r, "Use Poiyomi materials");
                    r.sharedMaterials = mats;
                }
            }

            result.Add(CheckSeverity.Ok,
                $"Made {map.Count} Poiyomi material(s) ({poi.name}) in {folder}; {withTexture} kept their main texture, " +
                $"{cutout} set to Cutout for alpha. Check them in the Inspector; the package's own materials are unchanged.");
            if (withTexture < map.Count)
                result.Add(CheckSeverity.Warning,
                    $"{map.Count - withTexture} Poiyomi material(s) have no main texture. Set it by hand in {folder}.");
        }

        internal static bool WantsCutout(Material source, string originalShader)
        {
            var n = source.name.ToLowerInvariant();
            if (n.Contains("alpha") || n.Contains("transparent") || n.Contains("cutout") || n.Contains("lash")) return true;
            if (originalShader != null &&
                (originalShader.IndexOf("cutout", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 originalShader.IndexOf("transparent", StringComparison.OrdinalIgnoreCase) >= 0))
                return true;
            return source.renderQueue >= 2450;
        }

        // The same values Poiyomi's own "Rendering Preset" dropdown sets (Opaque = 0, Cutout = 1).
        internal static void SetOpaque(Material m)
        {
            Set(m, "_Mode", 0);
            Set(m, "_AlphaForceOpaque", 1);
            Set(m, "_Cutoff", 0);
            SetCommonBlend(m);
            m.SetOverrideTag("RenderType", "Opaque");
            m.renderQueue = 2000;
        }

        internal static void SetCutout(Material m, Material source)
        {
            Set(m, "_Mode", 1);
            Set(m, "_AlphaForceOpaque", 0);
            var cutoff = source.HasProperty("_Cutoff") ? source.GetFloat("_Cutoff") : 0f;
            Set(m, "_Cutoff", cutoff > 0.01f ? cutoff : 0.5f);
            SetCommonBlend(m);
            m.SetOverrideTag("RenderType", "TransparentCutout");
            m.renderQueue = 2450;
        }

        private static void SetCommonBlend(Material m)
        {
            Set(m, "_BlendOp", 0);
            Set(m, "_BlendOpAlpha", 4);
            Set(m, "_SrcBlend", 1);
            Set(m, "_DstBlend", 0);
            Set(m, "_SrcBlendAlpha", 1);
            Set(m, "_DstBlendAlpha", 1);
            Set(m, "_AlphaToCoverage", 0);
            Set(m, "_ZWrite", 1);
            Set(m, "_ZTest", 4);
            Set(m, "_AlphaPremultiply", 0);
        }

        private static void Set(Material m, string prop, float value)
        {
            if (m.HasProperty(prop)) m.SetFloat(prop, value);
        }
    }
}
