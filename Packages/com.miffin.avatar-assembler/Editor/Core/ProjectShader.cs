using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Miffin.AvatarAssembler
{
    /// <summary>
    /// The one toon shader a project uses (Poiyomi or lilToon). Every avatar, outfit and accessory material is
    /// converted to it, and a shader the project no longer uses can be removed.
    /// </summary>
    public static class ProjectShader
    {
        public const string Poiyomi = "poiyomi";
        public const string LilToon = "liltoon";

        // Toon shaders Booth packages ship materials for; these get converted to the project's shader.
        private static readonly Regex ToonShaders = new Regex(@"poiyomi|liltoon|lilxyzw|unlitwf|unitychantoon|toon|sunao|arktoon|mtoon",
            RegexOptions.IgnoreCase);

        /// <summary>The project's shader family, from the build settings ("" = not chosen, Poiyomi is used).</summary>
        public static string Family => AssemblerSettings.instance.projectShader ?? "";

        public static string FamilyOf(string shaderOrFileName)
        {
            var n = (shaderOrFileName ?? "").ToLowerInvariant();
            if (n.Contains("poiyomi") || n.Contains("poi pro") || n.Contains("poi toon") || n.StartsWith("poi_")) return Poiyomi;
            if (n.Contains("liltoon") || n.Contains("lilxyzw") || n.StartsWith("_lil/") || n.StartsWith("hidden/lil")) return LilToon;
            return null;
        }

        public static Shader Find(string family)
        {
            if (family == LilToon) return Supported(Shader.Find("lilToon"));
            if (family == Poiyomi) return ShaderFallback.FindPoiyomi();
            return null;
        }

        /// <summary>The shader to convert to: the project's choice, or Poiyomi when none was chosen.</summary>
        public static Shader Target => Find(Family) ?? (string.IsNullOrEmpty(Family) ? ShaderFallback.FindPoiyomi() : null);

        public static bool IsTarget(Shader s) => s != null && FamilyOf(s.name) == (string.IsNullOrEmpty(Family) ? Poiyomi : Family);

        /// <summary>Opaque or Cutout, the way each shader's own render mode setting does it.</summary>
        public static void SetMode(Material m, bool cutout, Material source)
        {
            if (FamilyOf(m.shader.name) == LilToon)
            {
                var s = Supported(Shader.Find(cutout ? "Hidden/lilToonCutout" : "lilToon"));
                if (s != null) m.shader = s;
                if (m.HasProperty("_TransparentMode")) m.SetFloat("_TransparentMode", cutout ? 1 : 0);
                if (cutout && m.HasProperty("_Cutoff"))
                {
                    var c = source != null && source.HasProperty("_Cutoff") ? source.GetFloat("_Cutoff") : 0f;
                    m.SetFloat("_Cutoff", c > 0.01f ? c : 0.5f);
                }
                m.SetOverrideTag("RenderType", cutout ? "TransparentCutout" : "Opaque");
                m.renderQueue = cutout ? 2450 : 2000;
                return;
            }
            if (cutout) ShaderFallback.SetCutout(m, source ?? m);
            else ShaderFallback.SetOpaque(m);
        }

        /// <summary>
        /// Converts every material under Assets to the project's shader: materials whose shader is missing, and
        /// materials for another toon shader. Shader packages' own sample materials are left alone.
        /// </summary>
        public static int ConvertAll(out string message)
        {
            var target = Target;
            if (target == null)
            {
                message = $"The project's shader ({Family}) is not in the project, so materials were not converted.";
                return 0;
            }
            var shaderFolders = ShaderFolders(FamilyOf(target.name)).ToList();
            var count = 0;
            var cutouts = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets" }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (shaderFolders.Any(f => path.StartsWith(f + "/", StringComparison.OrdinalIgnoreCase))) continue;
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (m == null) continue;
                var missing = ShaderFallback.IsMissing(m);
                if (!missing && (IsTarget(m.shader) || !ToonShaders.IsMatch(m.shader.name))) continue;

                var original = missing ? null : m.shader.name;
                var cutout = ShaderFallback.WantsCutout(m, original) ||
                             (m.HasProperty("_TransparentMode") && m.GetFloat("_TransparentMode") >= 1f);
                var before = new Material(m);
                m.shader = target;
                SetMode(m, cutout, before);
                UnityEngine.Object.DestroyImmediate(before);
                EditorUtility.SetDirty(m);
                count++;
                if (cutout) cutouts++;
            }
            AssetDatabase.SaveAssets();
            message = count == 0
                ? $"All materials already use {target.name}."
                : $"Converted {count} material(s) to {target.name} ({cutouts} as Cutout for alpha).";
            return count;
        }

        /// <summary>
        /// Deletes the folders under Assets that hold a shader family (for example Assets/_PoiyomiShaders), so a
        /// project only has one toon shader. Only folders named after the shader are removed.
        /// </summary>
        public static List<string> RemoveFamily(string family)
        {
            var removed = new List<string>();
            foreach (var folder in ShaderFolders(family).ToList())
            {
                if (AssetDatabase.DeleteAsset(folder)) removed.Add(folder);
            }
            AssetDatabase.Refresh();
            return removed;
        }

        /// <summary>The top folders under Assets, named after the shader, that hold a family's .shader files.</summary>
        private static IEnumerable<string> ShaderFolders(string family)
        {
            if (string.IsNullOrEmpty(family)) return Enumerable.Empty<string>();
            var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var guid in AssetDatabase.FindAssets("t:Shader", new[] { "Assets" }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
                if (shader == null || FamilyOf(shader.name) != family) continue;
                // The highest folder whose name says it is this shader.
                var parts = path.Split('/');
                string best = null;
                for (var i = 1; i < parts.Length - 1; i++)
                {
                    if (parts[i].IndexOf(family, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        best = string.Join("/", parts.Take(i + 1));
                        break;
                    }
                }
                if (best != null) folders.Add(best);
            }
            return folders;
        }

        private static Shader Supported(Shader s) => s != null && s.isSupported ? s : null;
    }
}
