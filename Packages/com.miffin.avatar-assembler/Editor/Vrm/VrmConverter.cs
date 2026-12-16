using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Dynamics.PhysBone.Components;
using VRM;
using Object = UnityEngine.Object;

namespace Miffin.AvatarAssembler.Vrm
{
    /// <summary>
    /// Turns a baked VRChat avatar (Modular Avatar already applied) into a VRM 0.x avatar in the scene:
    /// MToon copies of its materials, expressions and visemes from its face blend shapes, spring bones from
    /// its PhysBones, eye look and first person settings, and the licence info. The VRChat components are
    /// removed afterwards. Everything new is saved next to the scene; the imported asset files are not changed.
    /// </summary>
    public static class VrmConverter
    {
        public class Summary
        {
            public int materials;
            public List<string> expressions = new List<string>();
            public int perfectSync;
            public int springs;
            public int colliders;
            public bool lookAt;
        }

        private const string MToonShader = "VRM/MToon";

        public static Summary Convert(GameObject root, string assetFolder, string title, GenerateResult result)
        {
            var summary = new Summary();
            TargetSceneUtility.EnsureFolder(assetFolder);
            var animator = root.GetComponent<Animator>();
            if (animator == null || animator.avatar == null || !animator.avatar.isHuman)
                throw new Exception("The avatar has no humanoid Animator; VRM needs one.");

            var descriptor = root.GetComponent<VRCAvatarDescriptor>();
            RemoveHidden(root);
            MakeNamesUnique(root, animator);
            ConvertMaterials(root, assetFolder, summary);
            SetupBlendShapes(root, descriptor, assetFolder, summary);
            SetupSprings(root, summary);
            SetupFirstPersonAndLookAt(root, animator, descriptor, summary);
            SetupMeta(root, assetFolder, title);
            StripVrchat(root);
            animator.runtimeAnimatorController = null;
            AssetDatabase.SaveAssets();
            return summary;
        }

        // ------------------------------------------------------------------ hidden parts

        /// <summary>
        /// VRM has no toggles, so what is hidden in this look (the base's own clothes under an outfit, adult
        /// add-ons, editor-only helpers) is taken out of the VRM copy instead of being exported invisible.
        /// Objects that hold bones another mesh still uses only lose their renderer.
        /// </summary>
        private static void RemoveHidden(GameObject root)
        {
            var used = new HashSet<Transform>();
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!IsShown(smr, root.transform)) continue;
                foreach (var b in smr.bones) if (b != null) used.Add(b);
                if (smr.rootBone != null) used.Add(smr.rootBone);
            }
            var animator = root.GetComponent<Animator>();
            if (animator != null && animator.isHuman)
                foreach (HumanBodyBones hb in Enum.GetValues(typeof(HumanBodyBones)))
                {
                    if (hb == HumanBodyBones.LastBone) continue;
                    var t = animator.GetBoneTransform(hb);
                    if (t != null) used.Add(t);
                }

            foreach (var r in root.GetComponentsInChildren<Renderer>(true).ToList())
            {
                if (r == null || IsShown(r, root.transform)) continue;
                var go = r.gameObject;
                var holdsBones = go.GetComponentsInChildren<Transform>(true).Any(used.Contains);
                if (holdsBones || go == root) Object.DestroyImmediate(r);
                else Object.DestroyImmediate(go);
            }
            foreach (var t in root.GetComponentsInChildren<Transform>(true).Where(t => t != null && t != root.transform && t.CompareTag("EditorOnly")).ToList())
            {
                if (t == null) continue;
                if (!t.GetComponentsInChildren<Transform>(true).Any(used.Contains)) Object.DestroyImmediate(t.gameObject);
            }
        }

        /// <summary>
        /// UniVRM renames objects that share a name when it exports, which would break the expression paths
        /// worked out below (an outfit often has its own "Body" mesh, for example). Renaming them first, the
        /// same way, keeps the paths right. Humanoid bones keep their names.
        /// </summary>
        private static void MakeNamesUnique(GameObject root, Animator animator)
        {
            var human = new HashSet<Transform>();
            foreach (HumanBodyBones hb in Enum.GetValues(typeof(HumanBodyBones)))
            {
                if (hb == HumanBodyBones.LastBone) continue;
                var t = animator.GetBoneTransform(hb);
                if (t != null) human.Add(t);
            }
            var all = root.GetComponentsInChildren<Transform>(true);
            var taken = new HashSet<string>(all.Select(t => t.name));
            var seen = new HashSet<string>(human.Select(t => t.name));
            foreach (var t in all.Where(t => t != root.transform && !human.Contains(t)))
            {
                if (seen.Add(t.name)) continue;
                var n = 2;
                while (taken.Contains($"{t.name}_{n}")) n++;
                t.name = $"{t.name}_{n}";
                taken.Add(t.name);
                seen.Add(t.name);
            }
        }

        private static bool IsShown(Renderer r, Transform root)
        {
            if (!r.enabled || !r.gameObject.activeInHierarchy) return false;
            for (var t = r.transform; t != null && t != root; t = t.parent)
                if (t.CompareTag("EditorOnly")) return false;
            return true;
        }

        // ------------------------------------------------------------------ materials

        /// <summary>
        /// Each material gets an MToon copy (VRM's toon shader, which every VRM app can draw) carrying its main
        /// texture and colour, shadow tint, normal map, emission, transparency and culling. The Poiyomi or
        /// lilToon originals stay as they are.
        /// </summary>
        private static void ConvertMaterials(GameObject root, string assetFolder, Summary summary)
        {
            var shader = Shader.Find(MToonShader);
            if (shader == null) throw new Exception("The MToon shader (VRM/MToon) is missing; UniVRM is not fully imported.");
            var folder = assetFolder + "/Materials";
            TargetSceneUtility.EnsureFolder(folder);
            var map = new Dictionary<Material, Material>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                for (var i = 0; i < mats.Length; i++)
                {
                    var src = mats[i];
                    if (src == null) continue;
                    if (!map.TryGetValue(src, out var dst))
                    {
                        dst = ToMToon(src, shader);
                        var name = TargetSceneUtility.SafeName(src.name);
                        var unique = name;
                        for (var n = 2; !names.Add(unique); n++) unique = $"{name}_{n}";
                        dst.name = unique;
                        var path = $"{folder}/{unique}.mat";
                        AssetDatabase.DeleteAsset(path);
                        AssetDatabase.CreateAsset(dst, path);
                        map[src] = dst;
                    }
                    mats[i] = dst;
                }
                r.sharedMaterials = mats;
            }
            summary.materials = map.Count;
        }

        private static Material ToMToon(Material src, Shader shader)
        {
            var m = new Material(shader);
            var mainName = FirstProperty(src, "_MainTex", "_BaseMap", "_BaseColorMap");
            var main = mainName != null ? src.GetTexture(mainName) : null;
            var color = ColorOf(src, Color.white, "_Color", "_BaseColor");

            m.SetTexture(MToon.Utils.PropMainTex, main);
            if (mainName != null)
            {
                m.SetTextureScale(MToon.Utils.PropMainTex, src.GetTextureScale(mainName));
                m.SetTextureOffset(MToon.Utils.PropMainTex, src.GetTextureOffset(mainName));
            }
            m.SetColor(MToon.Utils.PropColor, color);

            // Shadow tint: lilToon's first shadow colour (its alpha is the strength), else a soft cool shade.
            var shade = new Color(color.r * 0.82f, color.g * 0.78f, color.b * 0.86f, 1f);
            if (src.HasProperty("_ShadowColor"))
            {
                var s = src.GetColor("_ShadowColor");
                var k = Mathf.Clamp01(s.a <= 0f ? 1f : s.a);
                shade = Color.Lerp(color, new Color(color.r * s.r, color.g * s.g, color.b * s.b), k);
                shade.a = 1f;
            }
            m.SetColor(MToon.Utils.PropShadeColor, shade);
            m.SetTexture(MToon.Utils.PropShadeTexture, main);
            m.SetFloat(MToon.Utils.PropShadeToony, 0.9f);
            m.SetFloat(MToon.Utils.PropShadeShift, 0f);
            m.SetFloat(MToon.Utils.PropLightColorAttenuation, 0f);
            m.SetFloat(MToon.Utils.PropIndirectLightIntensity, 0.1f);

            var bump = FirstTexture(src, "_BumpMap", "_NormalMap");
            if (bump != null)
            {
                m.SetTexture(MToon.Utils.PropBumpMap, bump);
                m.SetFloat(MToon.Utils.PropBumpScale, src.HasProperty("_BumpScale") ? src.GetFloat("_BumpScale") : 1f);
            }

            if (EmissionOn(src))
            {
                var emission = FirstTexture(src, "_EmissionMap");
                m.SetTexture(MToon.Utils.PropEmissionMap, emission);
                var e = ColorOf(src, Color.black, "_EmissionColor");
                if (e.maxColorComponent <= 0f && emission != null) e = Color.white;
                m.SetColor(MToon.Utils.PropEmissionColor, e);
            }

            var mode = MToon.RenderMode.Opaque;
            if (src.renderQueue >= 2900 || src.IsKeywordEnabled("_ALPHABLEND_ON") || src.IsKeywordEnabled("_ALPHAPREMULTIPLY_ON"))
                mode = MToon.RenderMode.Transparent;
            else if (src.renderQueue >= 2450 || src.IsKeywordEnabled("_ALPHATEST_ON") ||
                     ShaderFallback.WantsCutout(src, ShaderFallback.IsMissing(src) ? null : src.shader.name))
                mode = MToon.RenderMode.Cutout;
            m.SetFloat(MToon.Utils.PropBlendMode, (float)mode);
            m.SetFloat(MToon.Utils.PropCutoff, src.HasProperty("_Cutoff") ? Mathf.Clamp(src.GetFloat("_Cutoff"), 0.01f, 0.99f) : 0.5f);

            // Poiyomi and lilToon both use Unity's CullMode numbers (0 off, 1 front, 2 back), as does MToon.
            var cull = src.HasProperty("_Cull") ? Mathf.RoundToInt(src.GetFloat("_Cull")) : 2;
            m.SetFloat(MToon.Utils.PropCullMode, Mathf.Clamp(cull, 0, 2));
            m.SetFloat(MToon.Utils.PropOutlineWidthMode, (float)MToon.OutlineWidthMode.None);
            MToon.Utils.ValidateProperties(m, true);
            return m;
        }

        private static bool EmissionOn(Material src)
        {
            if (src.IsKeywordEnabled("_EMISSION")) return true;
            foreach (var p in new[] { "_UseEmission", "_EnableEmission", "_EmissionEnabled" })
                if (src.HasProperty(p) && src.GetFloat(p) > 0.5f) return true;
            return false;
        }

        private static string FirstProperty(Material m, params string[] names) => names.FirstOrDefault(m.HasProperty);

        private static Texture FirstTexture(Material m, params string[] names)
        {
            foreach (var n in names)
                if (m.HasProperty(n) && m.GetTexture(n) != null) return m.GetTexture(n);
            return null;
        }

        private static Color ColorOf(Material m, Color fallback, params string[] names)
        {
            foreach (var n in names)
                if (m.HasProperty(n)) return m.GetColor(n);
            return fallback;
        }

        // ------------------------------------------------------------------ expressions

        private static readonly string[] VisemeOrder = { "sil", "PP", "FF", "TH", "DD", "kk", "CH", "SS", "nn", "RR", "aa", "E", "ih", "oh", "ou" };

        // Common Booth / VRChat face blend shape names (English and Japanese) for each VRM emotion.
        private static readonly (BlendShapePreset preset, Regex pattern)[] EmotionNames =
        {
            (BlendShapePreset.Joy, new Regex(EmotionPrefix + @"(joy|smile|happy|笑顔|笑い|にこ|ニコ|喜び?)", RegexOptions.IgnoreCase)),
            (BlendShapePreset.Angry, new Regex(EmotionPrefix + @"(angry|anger|怒り?)", RegexOptions.IgnoreCase)),
            (BlendShapePreset.Sorrow, new Regex(EmotionPrefix + @"(sorrow|sad|悲しみ|悲|困る?|泣き)", RegexOptions.IgnoreCase)),
            // VRM 1.0 calls this one "relaxed" (the AI companion app uses it for calm moods).
            (BlendShapePreset.Fun, new Regex(EmotionPrefix + @"(fun|relax|calm|grin|楽しい?|にやり|ニヤリ|ワクワク|穏やか|なごみ)", RegexOptions.IgnoreCase)),
        };

        // Shape names often carry a group prefix, e.g. "face_smile" or "Emo.Angry".
        private const string EmotionPrefix = @"^(?:(?:face|emo|emotion|expression|表情)[_.\- ]?)?";

        /// <summary>
        /// VRM 0.x has no "surprised" preset, but a custom clip with this exact name becomes VRM 1.0's
        /// surprised expression when migrated (UniVRM does that), which the AI companion app plays when the
        /// character is picked up or falls. VSeeFace shows it as a custom expression.
        /// </summary>
        private const string SurprisedClip = "Surprised";
        private static readonly Regex SurprisedName = new Regex(EmotionPrefix + @"(surprise|shock|驚き?|びっくり)", RegexOptions.IgnoreCase);

        private static readonly Regex BlinkName = new Regex(@"^(blink|eye_?close|eyes_?closed?|まばたき|目閉じ|瞬き)$", RegexOptions.IgnoreCase);
        private static readonly Regex BlinkLeftName = new Regex(@"^(blink_?l(eft)?|wink_?l(eft)?|eye_?blink_?left|ウィンク左?|左目閉じ)$", RegexOptions.IgnoreCase);
        private static readonly Regex BlinkRightName = new Regex(@"^(blink_?r(ight)?|wink_?r(ight)?|eye_?blink_?right|ウィンク右|右目閉じ)$", RegexOptions.IgnoreCase);

        /// <summary>The 52 ARKit face shapes. VSeeFace's perfect sync reads clips with exactly these names.</summary>
        private static readonly string[] ArKit =
        {
            "BrowDownLeft", "BrowDownRight", "BrowInnerUp", "BrowOuterUpLeft", "BrowOuterUpRight", "CheekPuff",
            "CheekSquintLeft", "CheekSquintRight", "EyeBlinkLeft", "EyeBlinkRight", "EyeLookDownLeft", "EyeLookDownRight",
            "EyeLookInLeft", "EyeLookInRight", "EyeLookOutLeft", "EyeLookOutRight", "EyeLookUpLeft", "EyeLookUpRight",
            "EyeSquintLeft", "EyeSquintRight", "EyeWideLeft", "EyeWideRight", "JawForward", "JawLeft", "JawOpen",
            "JawRight", "MouthClose", "MouthDimpleLeft", "MouthDimpleRight", "MouthFrownLeft", "MouthFrownRight",
            "MouthFunnel", "MouthLeft", "MouthLowerDownLeft", "MouthLowerDownRight", "MouthPressLeft", "MouthPressRight",
            "MouthPucker", "MouthRight", "MouthRollLower", "MouthRollUpper", "MouthShrugLower", "MouthShrugUpper",
            "MouthSmileLeft", "MouthSmileRight", "MouthStretchLeft", "MouthStretchRight", "MouthUpperUpLeft",
            "MouthUpperUpRight", "NoseSneerLeft", "NoseSneerRight", "TongueOut",
        };

        private class Shape
        {
            public SkinnedMeshRenderer smr;
            public int index;
            public string name;
            public string path;
        }

        private static void SetupBlendShapes(GameObject root, VRCAvatarDescriptor descriptor, string assetFolder, Summary summary)
        {
            var shapes = new List<Shape>();
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = smr.sharedMesh;
                if (mesh == null) continue;
                var path = AnimationUtility.CalculateTransformPath(smr.transform, root.transform);
                for (var i = 0; i < mesh.blendShapeCount; i++)
                    shapes.Add(new Shape { smr = smr, index = i, name = mesh.GetBlendShapeName(i), path = path });
            }
            // The face mesh (the one the descriptor uses for visemes, else the one with most shapes) is searched first.
            var face = descriptor != null && descriptor.VisemeSkinnedMesh != null ? descriptor.VisemeSkinnedMesh
                : shapes.GroupBy(s => s.smr).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
            shapes = shapes.OrderByDescending(s => s.smr == face).ToList();

            Shape ByName(string name) => string.IsNullOrEmpty(name) ? null
                : shapes.FirstOrDefault(s => s.smr == face && s.name == name) ?? shapes.FirstOrDefault(s => s.name == name);
            Shape Match(Regex r) => shapes.FirstOrDefault(s => r.IsMatch(s.name.Trim()));

            var clipsFolder = assetFolder + "/Expressions";
            AssetDatabase.DeleteAsset(clipsFolder);
            TargetSceneUtility.EnsureFolder(clipsFolder);
            var avatar = ScriptableObject.CreateInstance<BlendShapeAvatar>();
            avatar.Clips = new List<BlendShapeClip>();

            BlendShapeClip Add(BlendShapePreset preset, string name, IEnumerable<Shape> bind, bool binary = false)
            {
                var clip = ScriptableObject.CreateInstance<BlendShapeClip>();
                clip.Preset = preset;
                clip.BlendShapeName = preset == BlendShapePreset.Unknown ? name : preset.ToString();
                clip.name = clip.BlendShapeName;
                clip.IsBinary = binary;
                clip.Values = bind.Where(s => s != null).Distinct()
                    .Select(s => new BlendShapeBinding { RelativePath = s.path, Index = s.index, Weight = 100f }).ToArray();
                AssetDatabase.CreateAsset(clip, $"{clipsFolder}/{TargetSceneUtility.SafeName(clip.BlendShapeName)}.asset");
                avatar.Clips.Add(clip);
                if (clip.Values.Length > 0 && (preset != BlendShapePreset.Unknown || name == SurprisedClip)) summary.expressions.Add(clip.BlendShapeName);
                return clip;
            }

            Add(BlendShapePreset.Neutral, null, Enumerable.Empty<Shape>());

            // Visemes: the descriptor's lip sync shapes when set, else the usual vrc.v_* names.
            Shape Viseme(string v)
            {
                if (descriptor != null && descriptor.VisemeBlendShapes != null)
                {
                    var i = Array.IndexOf(VisemeOrder, v);
                    if (i >= 0 && i < descriptor.VisemeBlendShapes.Length)
                    {
                        var s = ByName(descriptor.VisemeBlendShapes[i]);
                        if (s != null) return s;
                    }
                }
                return ByName("vrc.v_" + v) ?? ByName("vrc.v_" + v.ToLowerInvariant());
            }
            Add(BlendShapePreset.A, null, new[] { Viseme("aa") });
            Add(BlendShapePreset.I, null, new[] { Viseme("ih") });
            Add(BlendShapePreset.U, null, new[] { Viseme("ou") });
            Add(BlendShapePreset.E, null, new[] { Viseme("E") });
            Add(BlendShapePreset.O, null, new[] { Viseme("oh") });

            // Blink: the descriptor's eyelid blend shape, else a shape named like a blink.
            Shape blink = null;
            if (descriptor != null && descriptor.customEyeLookSettings.eyelidType == VRCAvatarDescriptor.EyelidType.Blendshapes &&
                descriptor.customEyeLookSettings.eyelidsSkinnedMesh != null && descriptor.customEyeLookSettings.eyelidsBlendshapes != null &&
                descriptor.customEyeLookSettings.eyelidsBlendshapes.Length > 0)
            {
                var smr = descriptor.customEyeLookSettings.eyelidsSkinnedMesh;
                var index = descriptor.customEyeLookSettings.eyelidsBlendshapes[0];
                blink = shapes.FirstOrDefault(s => s.smr == smr && s.index == index);
            }
            blink = blink ?? ByName("vrc.blink") ?? Match(BlinkName);
            var blinkLeft = ByName("vrc.blink_left") ?? Match(BlinkLeftName);
            var blinkRight = ByName("vrc.blink_right") ?? Match(BlinkRightName);
            Add(BlendShapePreset.Blink, null, blink != null ? new[] { blink } : new[] { blinkLeft, blinkRight });
            Add(BlendShapePreset.Blink_L, null, new[] { blinkLeft });
            Add(BlendShapePreset.Blink_R, null, new[] { blinkRight });

            foreach (var (preset, pattern) in EmotionNames)
                Add(preset, null, new[] { Match(pattern) });
            var surprised = Match(SurprisedName);
            if (surprised != null) Add(BlendShapePreset.Unknown, SurprisedClip, new[] { surprised });

            // Eyes turn with bones, so the look direction clips stay empty (VRM still wants them present).
            Add(BlendShapePreset.LookUp, null, Enumerable.Empty<Shape>());
            Add(BlendShapePreset.LookDown, null, Enumerable.Empty<Shape>());
            Add(BlendShapePreset.LookLeft, null, Enumerable.Empty<Shape>());
            Add(BlendShapePreset.LookRight, null, Enumerable.Empty<Shape>());

            // Perfect sync: when the face has the ARKit shapes, one clip per shape, named the way VSeeFace expects.
            string Norm(string s) => Regex.Replace(s ?? "", "[^A-Za-z0-9]", "").ToLowerInvariant();
            var byNorm = new Dictionary<string, Shape>();
            foreach (var s in shapes)
            {
                var key = Norm(s.name);
                if (!byNorm.ContainsKey(key)) byNorm[key] = s;
            }
            var arkit = ArKit.Select(n => (n, byNorm.TryGetValue(Norm(n), out var s) ? s : null)).Where(x => x.Item2 != null).ToList();
            if (arkit.Count >= 40)
            {
                foreach (var (n, s) in arkit) Add(BlendShapePreset.Unknown, n, new[] { s });
                summary.perfectSync = arkit.Count;
            }

            var avatarPath = $"{clipsFolder}/BlendShapeAvatar.asset";
            AssetDatabase.CreateAsset(avatar, avatarPath);
            var proxy = root.GetComponent<VRMBlendShapeProxy>() ?? root.AddComponent<VRMBlendShapeProxy>();
            proxy.BlendShapeAvatar = avatar;
            EditorUtility.SetDirty(avatar);
        }

        // ------------------------------------------------------------------ spring bones

        /// <summary>
        /// Each PhysBone becomes a VRM spring bone group with similar feel; its colliders become VRM sphere
        /// colliders (a capsule is two spheres, one at each end; planes have no VRM equivalent and are skipped).
        /// </summary>
        private static void SetupSprings(GameObject root, Summary summary)
        {
            var physBones = root.GetComponentsInChildren<VRCPhysBone>(true).Where(p => p != null && p.enabled).ToList();
            if (physBones.Count == 0) return;

            var groups = new Dictionary<VRCPhysBoneColliderBase, VRMSpringBoneColliderGroup>();
            VRMSpringBoneColliderGroup GroupFor(VRCPhysBoneColliderBase c)
            {
                if (c == null) return null;
                if (groups.TryGetValue(c, out var g)) return g;
                g = null;
                var t = c.rootTransform != null ? c.rootTransform : c.transform;
                var spheres = new List<VRMSpringBoneColliderGroup.SphereCollider>();
                switch (c.shapeType)
                {
                    case VRCPhysBoneColliderBase.ShapeType.Sphere:
                        spheres.Add(new VRMSpringBoneColliderGroup.SphereCollider { Offset = c.position, Radius = c.radius });
                        break;
                    case VRCPhysBoneColliderBase.ShapeType.Capsule:
                        var half = Mathf.Max(0f, c.height * 0.5f - c.radius);
                        var axis = c.rotation * Vector3.up * half;
                        spheres.Add(new VRMSpringBoneColliderGroup.SphereCollider { Offset = c.position + axis, Radius = c.radius });
                        spheres.Add(new VRMSpringBoneColliderGroup.SphereCollider { Offset = c.position - axis, Radius = c.radius });
                        break;
                }
                if (spheres.Count > 0 && !c.insideBounds)
                {
                    g = t.gameObject.AddComponent<VRMSpringBoneColliderGroup>();
                    g.Colliders = spheres.ToArray();
                    summary.colliders++;
                }
                groups[c] = g;
                return g;
            }

            var holder = root.transform.Find("secondary");
            if (holder == null)
            {
                holder = new GameObject("secondary").transform;
                holder.SetParent(root.transform, false);
            }

            foreach (var pb in physBones)
            {
                var start = pb.rootTransform != null ? pb.rootTransform : pb.transform;
                var ignored = new HashSet<Transform>((pb.ignoreTransforms ?? new List<Transform>()).Where(t => t != null));
                if (ignored.Contains(start)) continue;
                // VRM chains take every child of a root bone; ignored children are left out by starting one level down.
                var roots = new List<Transform>();
                if (ignored.Count > 0 && start.Cast<Transform>().Any(ignored.Contains))
                    roots.AddRange(start.Cast<Transform>().Where(t => !ignored.Contains(t)));
                else
                    roots.Add(start);
                if (roots.Count == 0) continue;

                var spring = holder.gameObject.AddComponent<VRMSpringBone>();
                spring.m_comment = start.name;
                spring.RootBones = roots;
                spring.m_stiffnessForce = Mathf.Clamp(0.5f + pb.pull * 3f + pb.stiffness * 1.5f, 0.2f, 4f);
                spring.m_dragForce = Mathf.Clamp(0.25f + (1f - pb.spring) * 0.35f, 0.1f, 0.9f);
                spring.m_gravityPower = Mathf.Max(0f, pb.gravity);
                spring.m_gravityDir = Vector3.down;
                var scale = start.lossyScale;
                spring.m_hitRadius = Mathf.Max(0.005f, pb.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
                spring.ColliderGroups = (pb.colliders ?? new List<VRCPhysBoneColliderBase>()).Select(GroupFor).Where(g => g != null).Distinct().ToArray();
                summary.springs++;
            }
        }

        // ------------------------------------------------------------------ first person and eyes

        private static void SetupFirstPersonAndLookAt(GameObject root, Animator animator, VRCAvatarDescriptor descriptor, Summary summary)
        {
            var head = animator.GetBoneTransform(HumanBodyBones.Head);
            var firstPerson = root.GetComponent<VRMFirstPerson>() ?? root.AddComponent<VRMFirstPerson>();
            firstPerson.FirstPersonBone = head;
            firstPerson.FirstPersonOffset = descriptor != null && head != null && descriptor.ViewPosition != Vector3.zero
                ? root.transform.TransformPoint(descriptor.ViewPosition) - head.position
                : new Vector3(0f, 0.06f, 0f);
            firstPerson.TraverseRenderers();

            var leftEye = animator.GetBoneTransform(HumanBodyBones.LeftEye);
            var rightEye = animator.GetBoneTransform(HumanBodyBones.RightEye);
            if (head == null || leftEye == null || rightEye == null) return;
            var lookHead = root.GetComponent<VRMLookAtHead>() ?? root.AddComponent<VRMLookAtHead>();
            lookHead.Head = head;
            var applyer = root.GetComponent<VRMLookAtBoneApplyer>() ?? root.AddComponent<VRMLookAtBoneApplyer>();
            applyer.LeftEye = OffsetOnTransform.Create(leftEye);
            applyer.RightEye = OffsetOnTransform.Create(rightEye);
            // Booth eyes are rigged for VRChat's small eye turn; keep VRM's turn modest so the irises stay in.
            applyer.HorizontalOuter = new CurveMapper(90f, 12f);
            applyer.HorizontalInner = new CurveMapper(90f, 10f);
            applyer.VerticalDown = new CurveMapper(90f, 8f);
            applyer.VerticalUp = new CurveMapper(90f, 8f);
            summary.lookAt = true;
        }

        // ------------------------------------------------------------------ meta

        /// <summary>
        /// Booth avatars and outfits are for the buyer's own use, so the VRM says so: only the author may
        /// use it, no redistribution, no commercial use. The user can change it in the scene's VRM Meta.
        /// </summary>
        private static void SetupMeta(GameObject root, string assetFolder, string title)
        {
            var meta = ScriptableObject.CreateInstance<VRMMetaObject>();
            meta.Title = title;
            meta.Version = "1.0";
            meta.Author = AuthorName();
            meta.Reference = "Made with Miffin's Avatar Mouseembler from Booth assets. Follow each asset's own licence.";
            meta.AllowedUser = AllowedUser.OnlyAuthor;
            meta.ViolentUssage = UssageLicense.Disallow;
            meta.SexualUssage = UssageLicense.Disallow;
            meta.CommercialUssage = UssageLicense.Disallow;
            meta.LicenseType = LicenseType.Redistribution_Prohibited;
            var path = $"{assetFolder}/VRM Meta.asset";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(meta, path);
            var behaviour = root.GetComponent<VRMMeta>() ?? root.AddComponent<VRMMeta>();
            behaviour.Meta = meta;
        }

        public static string AuthorName() => string.IsNullOrWhiteSpace(VrmOptions.Author) ? "Avatar owner" : VrmOptions.Author.Trim();

        // ------------------------------------------------------------------ cleanup

        /// <summary>
        /// VRChat, Modular Avatar and optimiser components mean nothing in a VRM, and leaving the descriptor
        /// would make the VRChat SDK list this avatar for upload.
        /// </summary>
        private static void StripVrchat(GameObject root)
        {
            bool Foreign(Component c)
            {
                if (c == null || c is Transform || c is Renderer || c is Animator || c is MeshFilter) return false;
                var ns = c.GetType().Namespace ?? "";
                return ns.StartsWith("VRC", StringComparison.Ordinal) || ns.StartsWith("nadena", StringComparison.Ordinal) ||
                       ns.StartsWith("Anatawa12", StringComparison.Ordinal) || ns.StartsWith("Meshia", StringComparison.OrdinalIgnoreCase);
            }
            // Some components require others; a few passes remove them in a working order.
            for (var pass = 0; pass < 4; pass++)
            {
                var left = root.GetComponentsInChildren<Component>(true).Where(Foreign).ToList();
                if (left.Count == 0) break;
                foreach (var c in left)
                {
                    try { Object.DestroyImmediate(c); }
                    catch (Exception) { /* required by another one; next pass */ }
                }
            }
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                GameObjectUtility.RemoveMonoBehavioursWithMissingScript(t.gameObject);
        }
    }
}
