using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Miffin.AvatarAssembler
{
    /// <summary>
    /// Caps texture sizes for VRChat: main (colour) textures at 1024 and everything else a material uses
    /// (normal maps, masks, alpha maps, emission and matcap masks...) at 256. Textures are only ever made
    /// smaller. Works through each texture's import settings, so the image files are not changed.
    /// </summary>
    public static class TextureLimits
    {
        public const int MainSize = 1024;
        public const int DetailSize = 256;

        private static readonly string[] MainProperties = { "_MainTex", "_BaseMap", "_BaseColorMap", "_MainTexture", "_Main2ndTex", "_Main3rdTex" };

        // Texture sheets made for a ranked scene hold many textures and have their own size. They are left alone, because
        // a build of other ranks doesn't make them again.
        private static readonly Regex Generated = new Regex("/(Atlas|Baked)_[^/]+/", RegexOptions.IgnoreCase);

        private static bool IsGenerated(string path) =>
            path.StartsWith(AssemblerSettings.instance.outputFolder.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase) && Generated.IsMatch(path);

        public static string Apply()
        {
            // The biggest role a texture plays anywhere: main beats detail.
            var limit = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets" }))
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                if (m == null || m.shader == null) continue;
                foreach (var prop in m.GetTexturePropertyNames())
                {
                    Texture tex;
                    try { tex = m.GetTexture(prop); } catch (Exception) { continue; }
                    if (!(tex is Texture2D)) continue;
                    var path = AssetDatabase.GetAssetPath(tex);
                    if (string.IsNullOrEmpty(path) || !path.StartsWith("Assets/") || IsGenerated(path)) continue;
                    var size = MainProperties.Contains(prop) ? MainSize : DetailSize;
                    limit[path] = limit.TryGetValue(path, out var old) ? Math.Max(old, size) : size;
                }
            }

            var changed = 0;
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var kv in limit)
                {
                    if (!(AssetImporter.GetAtPath(kv.Key) is TextureImporter imp)) continue;
                    var dirty = false;
                    if (imp.maxTextureSize > kv.Value) { imp.maxTextureSize = kv.Value; dirty = true; }
                    foreach (var platform in new[] { "Standalone", "Android" })
                    {
                        var s = imp.GetPlatformTextureSettings(platform);
                        if (s.overridden && s.maxTextureSize > kv.Value)
                        {
                            s.maxTextureSize = kv.Value;
                            imp.SetPlatformTextureSettings(s);
                            dirty = true;
                        }
                    }
                    if (!dirty) continue;
                    EditorUtility.SetDirty(imp);
                    imp.SaveAndReimport();
                    changed++;
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
            return $"Texture sizes: {changed} of {limit.Count} texture(s) made smaller (main textures {MainSize}, normal maps, masks and others {DetailSize}).";
        }
    }
}
