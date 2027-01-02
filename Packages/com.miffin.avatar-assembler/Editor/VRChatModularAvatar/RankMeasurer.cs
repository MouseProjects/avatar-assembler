using System;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEngine;
using VRC.SDKBase.Validation.Performance;
using VRC.SDKBase.Validation.Performance.Stats;
using Object = UnityEngine.Object;

namespace Miffin.AvatarAssembler.VRChatModularAvatar
{
    /// <summary>
    /// Builds a throwaway copy of the avatar with NDMF (Modular Avatar, AAO, Meshia: what an upload runs)
    /// and rates it with the VRChat SDK's own performance calculation.
    /// </summary>
    public class RankMeasurer : IRankMeasurer
    {
        private static readonly AvatarPerformanceCategory[] Shown =
        {
            AvatarPerformanceCategory.PolyCount,
            AvatarPerformanceCategory.SkinnedMeshCount,
            AvatarPerformanceCategory.MeshCount,
            AvatarPerformanceCategory.MaterialCount,
            AvatarPerformanceCategory.PhysBoneComponentCount,
            AvatarPerformanceCategory.PhysBoneTransformCount,
            AvatarPerformanceCategory.PhysBoneColliderCount,
            AvatarPerformanceCategory.PhysBoneCollisionCheckCount,
            AvatarPerformanceCategory.BoneCount,
            AvatarPerformanceCategory.TextureMegabytes,
        };

        public RankMeasurement Measure(GameObject avatarRoot, bool mobile)
        {
            var result = new RankMeasurement();
            var clone = Object.Instantiate(avatarRoot);
            clone.name = avatarRoot.name;
            try
            {
                AvatarProcessor.ProcessAvatar(clone);
                StripEditorOnly(clone);
                var stats = new AvatarPerformanceStats(mobile);
                AvatarPerformance.CalculatePerformanceStats(clone.name, clone, stats, mobile);
                result.overall = stats.GetPerformanceRatingForCategory(AvatarPerformanceCategory.Overall).ToString();
                foreach (var category in Shown)
                {
                    PerformanceRating rating;
                    try { rating = stats.GetPerformanceRatingForCategory(category); }
                    catch (Exception) { continue; }
                    result.lines.Add($"{Label(category)}: {Value(stats, category)} ({rating})");
                }
                // Anything else VRChat rates (particles, lights, audio, colliders...) is listed when it is worse than Good.
                foreach (AvatarPerformanceCategory category in Enum.GetValues(typeof(AvatarPerformanceCategory)))
                {
                    if (Array.IndexOf(Shown, category) >= 0 || category == AvatarPerformanceCategory.Overall) continue;
                    PerformanceRating rating;
                    try { rating = stats.GetPerformanceRatingForCategory(category); }
                    catch (Exception) { continue; }
                    if (rating == PerformanceRating.Medium || rating == PerformanceRating.Poor || rating == PerformanceRating.VeryPoor)
                        result.lines.Add($"{category}: ({rating})");
                }
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                result.overall = "Unknown";
                result.lines.Add("Could not build a test copy: " + e.Message);
            }
            finally
            {
                Object.DestroyImmediate(clone);
                try { AvatarProcessor.CleanTemporaryAssets(); } catch (Exception) { /* nothing to clean */ }
            }
            return result;
        }

        public GameObject Bake(GameObject avatarRoot, string assetFolder)
        {
            // NDMF saves a manual bake under Assets/ZZZ_GeneratedAssets/<name>(Clone). A unique name keeps each
            // scene's bake apart; the folder is then moved next to the scene (GUIDs stay, so the scene's links hold).
            var originalName = avatarRoot.name;
            var tag = "__mouseembler_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            avatarRoot.name = originalName + tag;
            GameObject baked;
            try { baked = AvatarProcessor.ManualProcessAvatar(avatarRoot); }
            finally { avatarRoot.name = originalName; }
            baked.name = originalName;
            StripEditorOnly(baked);
            baked.transform.SetPositionAndRotation(avatarRoot.transform.position, avatarRoot.transform.rotation);

            AssetDatabase.SaveAssets();
            var generated = $"Assets/ZZZ_GeneratedAssets/{originalName}{tag}(Clone)";
            if (AssetDatabase.IsValidFolder(generated))
            {
                var parent = System.IO.Path.GetDirectoryName(assetFolder).Replace('\\', '/');
                if (!AssetDatabase.IsValidFolder(parent)) throw new Exception("Folder missing: " + parent);
                var error = AssetDatabase.MoveAsset(generated, assetFolder);
                if (!string.IsNullOrEmpty(error)) throw new Exception(error);
                if (AssetDatabase.FindAssets("", new[] { "Assets/ZZZ_GeneratedAssets" }).Length == 0)
                    AssetDatabase.DeleteAsset("Assets/ZZZ_GeneratedAssets");
            }
            return baked;
        }

        /// <summary>
        /// The upload leaves out objects tagged EditorOnly. Tools can add some while the avatar is built (Marshmallow
        /// PB's placement dummies carry 12 colliders), and VRChat's rating would count them here.
        /// </summary>
        private static void StripEditorOnly(GameObject avatar)
        {
            foreach (var t in avatar.GetComponentsInChildren<Transform>(true))
                if (t != null && t.gameObject != avatar && t.CompareTag("EditorOnly")) Object.DestroyImmediate(t.gameObject);
        }

        private static string Label(AvatarPerformanceCategory c)
        {
            switch (c)
            {
                case AvatarPerformanceCategory.PolyCount: return "Triangles";
                case AvatarPerformanceCategory.SkinnedMeshCount: return "Skinned meshes";
                case AvatarPerformanceCategory.MeshCount: return "Meshes";
                case AvatarPerformanceCategory.MaterialCount: return "Material slots";
                case AvatarPerformanceCategory.PhysBoneComponentCount: return "PhysBones";
                case AvatarPerformanceCategory.PhysBoneTransformCount: return "PhysBone transforms";
                case AvatarPerformanceCategory.PhysBoneColliderCount: return "PhysBone colliders";
                case AvatarPerformanceCategory.PhysBoneCollisionCheckCount: return "Collision checks";
                case AvatarPerformanceCategory.BoneCount: return "Bones";
                case AvatarPerformanceCategory.TextureMegabytes: return "Texture memory (MB)";
                default: return c.ToString();
            }
        }

        private static string Value(AvatarPerformanceStats s, AvatarPerformanceCategory c)
        {
            try
            {
                switch (c)
                {
                    case AvatarPerformanceCategory.PolyCount: return s.polyCount?.ToString("N0");
                    case AvatarPerformanceCategory.SkinnedMeshCount: return s.skinnedMeshCount?.ToString();
                    case AvatarPerformanceCategory.MeshCount: return s.meshCount?.ToString();
                    case AvatarPerformanceCategory.MaterialCount: return s.materialCount?.ToString();
                    case AvatarPerformanceCategory.PhysBoneComponentCount: return (s.physBone?.componentCount ?? 0).ToString();
                    case AvatarPerformanceCategory.PhysBoneTransformCount: return (s.physBone?.transformCount ?? 0).ToString();
                    case AvatarPerformanceCategory.PhysBoneColliderCount: return (s.physBone?.colliderCount ?? 0).ToString();
                    case AvatarPerformanceCategory.PhysBoneCollisionCheckCount: return (s.physBone?.collisionCheckCount ?? 0).ToString();
                    case AvatarPerformanceCategory.BoneCount: return s.boneCount?.ToString();
                    case AvatarPerformanceCategory.TextureMegabytes: return s.textureMegabytes?.ToString("F1");
                }
            }
            catch (Exception) { }
            return "?";
        }
    }
}
