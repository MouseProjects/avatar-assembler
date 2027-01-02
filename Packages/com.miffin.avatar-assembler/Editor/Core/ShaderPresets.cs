using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Miffin.AvatarAssembler
{
    /// <summary>
    /// The look picked next to the shader in Mouseembler. Every look is a preset the shader's own authors ship
    /// inside the shader package (lilToon/Presets, _PoiyomiShaders/Presets), read from the project when a scene
    /// is made, so nothing is bundled and a newer shader brings its newer presets.
    /// A look goes on copies of the scene's materials. Imported materials are never changed, and textures,
    /// tints, normal maps, emission, transparency and culling stay as the avatar's creator set them.
    /// </summary>
    public static class ShaderPresets
    {
        public const string Original = "original";

        private enum Part { Skin, Hair, Cloth, Detail, Mixed }

        // Keep the keys in step with $ShaderPresets in App/Core.ps1.
        // lilToon has a preset per kind of surface: skin, hair, cloth.
        private static readonly Dictionary<string, string[]> LilToonLooks = new Dictionary<string, string[]>
        {
            ["lil-anime"] = new[] { "Skin-Anime", "Hair-Anime", "Cloth-Anime" },
            ["lil-illust"] = new[] { "Skin-Illust", "Hair-Illust", "Cloth-Illust" },
            ["lil-outline"] = new[] { "Skin-OutlineShadow", "Hair-OutlineRimLight", "Cloth-Outline" },
            ["lil-standard"] = new[] { "Skin-Flat", "Hair-Standard", "Cloth-Standard" },
        };

        // Poiyomi has one preset for the whole avatar. Toon and Pro use the same files.
        private static readonly Dictionary<string, string> PoiyomiLooks = new Dictionary<string, string>
        {
            ["poi-lil"] = "MP_LilConversion",
            ["poi-toon"] = "MP_QuickToon",
            ["poi-cel"] = "MP_QuickCel",
            ["poi-flat"] = "MP_QuickFlat",
        };

        // Eyes, brows, lashes and the mouth are drawn flat on purpose; shading or outlines spoil them.
        private static readonly Regex DetailName = new Regex(
            @"eye(?!patch|wear)|iris|pupil|brow(?!n)|(?<![fs])lash|mouth|teeth|tongue|tears|目|瞳|眉|睫|まつげ|口|歯|舌",
            RegexOptions.IgnoreCase);
        private static readonly Regex HairName = new Regex(
            @"hair(?![ _-]?(pin|clip|band|acc|ribbon|tie))|bangs|ahoge|髪|" +
            // Animal ears and tails are fur, which the hair preset suits best.
            @"(?<![a-z])ears?(?![a-z])|(?<!de)tail(?!or)|耳(?!飾)|しっぽ|尻尾", RegexOptions.IgnoreCase);
        private static readonly Regex SkinName = new Regex(
            @"skin|body(?!suit|[ _-]?(suit|harness|chain))|(?<!sur)face|head(?!phone|band|set|dress|gear)|顔|体|肌|素体", RegexOptions.IgnoreCase);

        // The parts of a lilToon preset that make its look. The rest would reset the creator's own work
        // (main colour, normal map, emission, matcap, stencil, blending, culling).
        private static readonly Regex LilToonLookProperty = new Regex(
            @"^_(UseShadow|Shadow(?!.*LOD$).*|UseRim|Rim.*|UseBacklight|Backlight.*|BackfaceForceShadow|" +
            @"Outline(Color|LitColor|LitApplyTex|LitScale|LitOffset|LitShadowReceive|Width|FixWidth|EnableLighting|TexHSVG))$");

        // Parts of the Poiyomi presets left out. They are made for one material at a time; on a whole avatar the test
        // builds showed dark patches on skin and under hair and sleeves, white bands on clothes and pale specks. Screen space AO needs a depth
        // texture that most worlds don't have.
        private static readonly Regex PoiyomiSkipped = new Regex(
            @"^_(SSAO.*|BackFace.*|EnableRim2Lighting|ClearCoatBRDF|StylizedSpecular|Shadow(2nd|3rd)?Receive|LightingCastedShadows)$");

        private static readonly Regex KeywordAttribute = new Regex(@"^(?<type>ThryToggle|Toggle|KeywordEnum)\s*\((?<args>.*)\)$");

        public static bool IsKnown(string key) => key != null && (LilToonLooks.ContainsKey(key) || PoiyomiLooks.ContainsKey(key));

        /// <summary>Puts the chosen look on the scene's avatar, on material copies in &lt;folder&gt;/Materials_Look.</summary>
        public static void Apply(GameObject root, string folder, string key, GenerateResult result)
        {
            if (string.IsNullOrEmpty(key) || key == Original) return;
            var family = LilToonLooks.ContainsKey(key) ? ProjectShader.LilToon : PoiyomiLooks.ContainsKey(key) ? ProjectShader.Poiyomi : null;
            var projectFamily = string.IsNullOrEmpty(ProjectShader.Family) ? ProjectShader.Poiyomi : ProjectShader.Family;
            if (family != projectFamily)
            {
                result.Add(CheckSeverity.Warning, $"Shader look \"{key}\" is not one for this project's shader ({projectFamily}); materials keep their own look.");
                return;
            }

            var lil = new Dictionary<Part, SerializedObject>();
            Material poi = null;
            if (family == ProjectShader.LilToon)
            {
                var names = LilToonLooks[key];
                foreach (var part in new[] { Part.Skin, Part.Hair, Part.Cloth })
                {
                    var asset = FindAsset<ScriptableObject>(names[(int)part], "liltoon");
                    if (asset == null) { MissingPreset(names[(int)part], result); return; }
                    lil[part] = new SerializedObject(asset);
                }
            }
            else
            {
                poi = FindAsset<Material>(PoiyomiLooks[key], "poiyomi");
                if (poi == null) { MissingPreset(PoiyomiLooks[key], result); return; }
            }

            folder = folder.TrimEnd('/') + "/Materials_Look";
            TargetSceneUtility.EnsureFolder(folder);
            var renderers = root.GetComponentsInChildren<Renderer>(true)
                .Where(r => r is SkinnedMeshRenderer || r is MeshRenderer).ToList();
            var map = new Dictionary<Material, Material>();
            var scales = family == ProjectShader.LilToon ? OutlineScales(renderers) : null;
            var details = 0;
            var locked = 0;
            var thinned = 0;
            foreach (var r in renderers)
            {
                foreach (var source in r.sharedMaterials)
                {
                    if (source == null || map.ContainsKey(source)) continue;
                    map[source] = null;
                    if (ShaderFallback.IsMissing(source) || !ProjectShader.IsTarget(source.shader)) continue;
                    // A locked Poiyomi material has its settings baked into its own shader.
                    if (source.shader.name.StartsWith("Hidden/Locked/", StringComparison.OrdinalIgnoreCase)) { locked++; continue; }
                    var part = PartOf(source.name, r.name);
                    if (part == Part.Detail) { details++; continue; }

                    var copy = new Material(source) { name = source.name };
                    if (poi != null) ApplyPoiyomi(copy, poi, key);
                    else if (part == Part.Mixed) ApplyLilToonMixed(copy, lil);
                    else ApplyLilToon(copy, lil[part]);
                    if (scales != null && LimitOutline(copy, scales[source])) thinned++;
                    map[source] = Save(copy, source, folder);
                }
            }
            AssetDatabase.SaveAssets();

            foreach (var r in renderers)
            {
                var mats = r.sharedMaterials;
                var changed = false;
                for (var i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null || !map.TryGetValue(mats[i], out var m) || m == null) continue;
                    mats[i] = m;
                    changed = true;
                }
                if (!changed) continue;
                r.sharedMaterials = mats;
                EditorUtility.SetDirty(r);
            }

            var count = map.Values.Count(m => m != null);
            result.Add(count > 0 ? CheckSeverity.Ok : CheckSeverity.Warning,
                $"Shader look \"{key}\" put on {count} material(s), as copies in {folder}" +
                (details > 0 ? $"; {details} eye, brow or mouth material(s) kept as they are" : "") + ".");
            if (thinned > 0)
                result.Add(CheckSeverity.Ok, $"Outlines made thinner on {thinned} material(s) whose mesh is scaled up in the scene.");
            if (locked > 0)
                result.Add(CheckSeverity.Warning, $"{locked} locked Poiyomi material(s) kept their own look. Unlock them in the Inspector and build again to include them.");
        }

        private static void MissingPreset(string name, GenerateResult result) =>
            result.Add(CheckSeverity.Warning, $"The preset {name} is not in this version of the shader, so materials keep their own look.");

        private static Part PartOf(string materialName, string rendererName)
        {
            // An atlas (TextureAtlaser) holds skin, hair and clothes together.
            if (materialName.StartsWith("atlas_", StringComparison.Ordinal)) return Part.Mixed;
            foreach (var n in new[] { materialName, rendererName })
            {
                if (DetailName.IsMatch(n)) return Part.Detail;
                if (HairName.IsMatch(n)) return Part.Hair;
                if (SkinName.IsMatch(n)) return Part.Skin;
            }
            return Part.Cloth;
        }

        private static T FindAsset<T>(string name, string pathPart) where T : UnityEngine.Object =>
            AssetDatabase.FindAssets(name).Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => Path.GetFileNameWithoutExtension(p) == name && p.IndexOf(pathPart, StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(AssetDatabase.LoadAssetAtPath<T>).FirstOrDefault(a => a != null);

        /// <summary>One file per source material, so a rebuild updates it and two materials with one name don't mix.</summary>
        private static Material Save(Material copy, Material source, string folder)
        {
            var sourcePath = AssetDatabase.GetAssetPath(source) + "/" + source.name;
            var path = $"{folder}/{TargetSceneUtility.SafeName(source.name)}_{Hash128.Compute(sourcePath).ToString().Substring(0, 6)}.mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(copy, path);
                return copy;
            }
            copy.name = existing.name;
            EditorUtility.CopySerialized(copy, existing);
            EditorUtility.SetDirty(existing);
            UnityEngine.Object.DestroyImmediate(copy);
            return existing;
        }

        // ------------------------------------------------------------------ lilToon

        private static void ApplyLilToon(Material m, SerializedObject preset, bool outline = true)
        {
            // Outlines are a separate lilToon shader. Only the plain opaque and cutout ones are switched.
            if (outline && preset.FindProperty("outline")?.intValue == 1)
            {
                var name = m.shader.name == "lilToon" ? "Hidden/lilToonOutline"
                    : m.shader.name == "Hidden/lilToonCutout" ? "Hidden/lilToonCutoutOutline" : null;
                var outlined = name == null ? null : Shader.Find(name);
                if (outlined != null)
                {
                    var queue = m.renderQueue;
                    m.shader = outlined;
                    m.renderQueue = queue;
                }
                // Also for materials that had an outline already: without a texture their line is one flat colour, which
                // glows on dark parts. An outline texture the creator picked stays.
                if (preset.FindProperty("outlineMainTex")?.boolValue == true && m.HasProperty("_OutlineTex") && m.HasProperty("_MainTex") &&
                    m.GetTexture("_OutlineTex") == null)
                {
                    m.SetTexture("_OutlineTex", m.GetTexture("_MainTex"));
                    m.SetTextureScale("_OutlineTex", m.GetTextureScale("_MainTex"));
                    m.SetTextureOffset("_OutlineTex", m.GetTextureOffset("_MainTex"));
                }
            }
            foreach (var (name, value) in Entries(preset, "floats")) m.SetFloat(name, value.floatValue);
            foreach (var (name, value) in Entries(preset, "colors")) m.SetColor(name, value.colorValue);
            foreach (var (name, value) in Entries(preset, "vectors")) m.SetVector(name, value.vector4Value);
            // The outline copies the main texture but not the material's tint, so a material darkened by its tint would
            // get a line lighter than itself.
            if (preset.FindProperty("outlineMainTex")?.boolValue == true && m.HasProperty("_OutlineColor") && m.HasProperty("_Color"))
            {
                var line = m.GetColor("_OutlineColor") * m.GetColor("_Color");
                line.a = m.GetColor("_OutlineColor").a;
                m.SetColor("_OutlineColor", line);
            }
            // The presets add a plain beige rim, which looks washed out on strong colours. This tints it with the
            // material's own colour instead.
            if (m.HasProperty("_RimMainStrength")) m.SetFloat("_RimMainStrength", 1f);

            IEnumerable<(string, SerializedProperty)> Entries(SerializedObject so, string list) =>
                LookEntries(so, list).Where(e => m.HasProperty(e.name));
        }

        /// <summary>
        /// lilToon adds the outline before the mesh is scaled, so on a small model scaled up 100 times a 1 mm line would
        /// be 10 cm thick. Dividing by the scale keeps the preset's thickness. Lines on scaled down meshes stay thin.
        /// Returns true when a visible line was clearly too thick.
        /// </summary>
        private static bool LimitOutline(Material m, float scale)
        {
            if (scale <= 1f || !m.HasProperty("_OutlineWidth")) return false;
            m.SetFloat("_OutlineWidth", m.GetFloat("_OutlineWidth") / scale);
            return scale > 1.5f && m.shader.name.Contains("Outline");
        }

        /// <summary>The largest scale each material is drawn at, as one material can be on several meshes.</summary>
        private static Dictionary<Material, float> OutlineScales(IEnumerable<Renderer> renderers)
        {
            var scales = new Dictionary<Material, float>();
            foreach (var r in renderers)
            {
                var scale = MeshScale(r);
                foreach (var m in r.sharedMaterials)
                    if (m != null) scales[m] = scales.TryGetValue(m, out var s) ? Mathf.Max(s, scale) : scale;
            }
            return scales;
        }

        /// <summary>
        /// How much a mesh grows from its file to the scene. A skinned mesh follows its bones, not its own transform, and
        /// its bind poses can cancel out a bone's scale, so both are needed. Only bones that move a vertex count.
        /// </summary>
        private static float MeshScale(Renderer r)
        {
            var own = LargestScale(r.transform.localToWorldMatrix);
            if (!(r is SkinnedMeshRenderer skin) || skin.sharedMesh == null) return own;
            var bones = skin.bones;
            var poses = skin.sharedMesh.bindposes;
            var used = new HashSet<int>();
            foreach (var w in skin.sharedMesh.boneWeights)
            {
                if (w.weight0 > 0f) used.Add(w.boneIndex0);
                if (w.weight1 > 0f) used.Add(w.boneIndex1);
                if (w.weight2 > 0f) used.Add(w.boneIndex2);
                if (w.weight3 > 0f) used.Add(w.boneIndex3);
            }
            var scales = used.Where(i => i < bones.Length && i < poses.Length && bones[i] != null)
                .Select(i => LargestScale(bones[i].localToWorldMatrix * poses[i])).ToList();
            return scales.Count > 0 ? scales.Max() : own;
        }

        private static float LargestScale(Matrix4x4 m) =>
            Mathf.Max(Length(m.m00, m.m10, m.m20), Mathf.Max(Length(m.m01, m.m11, m.m21), Length(m.m02, m.m12, m.m22)));

        private static float Length(float x, float y, float z) => Mathf.Sqrt(x * x + y * y + z * z);

        /// <summary>
        /// One material for skin, hair and clothes: the skin preset's shapes (the face is what people look at), with
        /// the average of the three presets' colours, so clothes don't turn pink and the face doesn't get blue lines.
        /// No rim or backlight, as those are made for one kind of surface, and no outline: the masks that keep lines off
        /// the eyes and mouth are not in the atlas.
        /// </summary>
        private static void ApplyLilToonMixed(Material m, Dictionary<Part, SerializedObject> presets)
        {
            bool Shaded(SerializedObject so) =>
                LookEntries(so, "floats").Any(e => e.name == "_UseShadow" && e.value.floatValue > 0.5f);
            ApplyLilToon(m, Shaded(presets[Part.Skin]) ? presets[Part.Skin] : presets[Part.Cloth], outline: false);
            var colors = presets.Values.SelectMany(so => LookEntries(so, "colors"))
                .Select(e => (e.name, color: e.value.colorValue)).ToLookup(e => e.name, e => e.color);
            foreach (var group in colors)
            {
                if (!m.HasProperty(group.Key)) continue;
                var sum = Color.clear;
                foreach (var c in group) sum += c;
                m.SetColor(group.Key, sum / group.Count());
            }
            // The skin presets keep shadow almost out of sight from the front; without lines or rim nothing would show.
            if (m.HasProperty("_ShadowBorder")) m.SetFloat("_ShadowBorder", Mathf.Max(m.GetFloat("_ShadowBorder"), 0.45f));
            foreach (var name in new[] { "_UseRim", "_UseBacklight" })
                if (m.HasProperty(name)) m.SetFloat(name, 0f);
        }

        private static IEnumerable<(string name, SerializedProperty value)> LookEntries(SerializedObject so, string list)
        {
            var array = so.FindProperty(list);
            for (var i = 0; array != null && i < array.arraySize; i++)
            {
                var e = array.GetArrayElementAtIndex(i);
                var name = e.FindPropertyRelative("name").stringValue;
                if (LilToonLookProperty.IsMatch(name)) yield return (name, e.FindPropertyRelative("value"));
            }
        }

        // ------------------------------------------------------------------ Poiyomi

        /// <summary>
        /// A Poiyomi preset is a material that tags each property it sets with "&lt;name&gt;_isPreset". Empty texture slots
        /// are not copied, so masks stay.
        /// </summary>
        private static void ApplyPoiyomi(Material m, Material preset, string key)
        {
            // Presets are saved on the Standard shader; a copy on this shader makes their values readable.
            var values = new Material(preset) { shader = m.shader };
            var shader = m.shader;
            for (var i = 0; i < shader.GetPropertyCount(); i++)
            {
                var name = shader.GetPropertyName(i);
                if (preset.GetTag(name + "_isPreset", false, "") != "true") continue;
                if (PoiyomiSkipped.IsMatch(name)) continue;
                switch (shader.GetPropertyType(i))
                {
                    case ShaderPropertyType.Color: m.SetColor(name, values.GetColor(name)); break;
                    case ShaderPropertyType.Vector: m.SetVector(name, values.GetVector(name)); break;
                    case ShaderPropertyType.Texture:
                        if (values.GetTexture(name) != null) m.SetTexture(name, values.GetTexture(name));
                        break;
                    default:
                        var value = values.GetFloat(name);
                        m.SetFloat(name, value);
                        foreach (var (keyword, on) in Keywords(name, shader.GetPropertyAttributes(i), value))
                        {
                            if (on) m.EnableKeyword(keyword);
                            else m.DisableKeyword(keyword);
                        }
                        break;
                }
            }
            // QuickToon's full strength shadows look like soot on pale hair and skin.
            if (key == "poi-toon" && m.HasProperty("_ShadowStrength")) m.SetFloat("_ShadowStrength", 0.6f);
            UnityEngine.Object.DestroyImmediate(values);
        }

        /// <summary>The keywords a property switches, from its shader attributes. Setting a value by script does not switch them.</summary>
        public static IEnumerable<(string keyword, bool on)> Keywords(string property, IEnumerable<string> attributes, float value)
        {
            foreach (var attribute in attributes)
            {
                var match = KeywordAttribute.Match(attribute);
                if (!match.Success) continue;
                var args = match.Groups["args"].Value.Split(',').Select(a => a.Trim()).ToArray();
                if (match.Groups["type"].Value == "KeywordEnum")
                {
                    for (var i = 0; i < args.Length; i++)
                        yield return ((property + "_" + args[i]).Replace(' ', '_').ToUpperInvariant(), i == Mathf.RoundToInt(value));
                }
                else yield return (args[0], value > 0.5f);
            }
        }
    }
}
