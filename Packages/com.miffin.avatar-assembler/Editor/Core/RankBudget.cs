using System.Collections.Generic;
using UnityEngine;

namespace Miffin.AvatarAssembler
{
    /// <summary>
    /// The limits of one VRChat performance rank. Generate aims for them: PhysBones and colliders are
    /// trimmed to fit, triangles are reduced, and AAO merges what it can. Material slots and meshes are
    /// only merged, never cut, so a scene can still end up a rank lower; the build report says which.
    /// </summary>
    public class RankBudget
    {
        public string name;
        /// <summary>0 = no limit (the full quality scene).</summary>
        public int triangles;
        public int physBones;
        public int physBoneTransforms;
        public int colliders;
        public int collisionChecks;
        public int materialSlots;
        public int skinnedMeshes;
        public int meshes;
        public int bones;
        /// <summary>One outfit worn all the time (no outfit menu), base clothes removed, textures atlased.</summary>
        public bool singleOutfit;
        /// <summary>Textures packed into atlases and visible meshes merged (on for Excellent and Good).</summary>
        public bool atlas;

        public bool Unlimited => triangles == 0;

        // VRChat PC limits, from https://creators.vrchat.com/avatars/avatar-performance-ranking-system/
        public static readonly RankBudget PcExcellent = new RankBudget
        {
            name = "Excellent", triangles = 32000, physBones = 4, physBoneTransforms = 16, colliders = 4,
            collisionChecks = 32, materialSlots = 4, skinnedMeshes = 1, meshes = 4, bones = 75, singleOutfit = true, atlas = true,
        };

        public static readonly RankBudget PcGood = new RankBudget
        {
            name = "Good", triangles = 70000, physBones = 8, physBoneTransforms = 64, colliders = 8,
            collisionChecks = 64, materialSlots = 8, skinnedMeshes = 2, meshes = 8, bones = 150, singleOutfit = true, atlas = true,
        };

        public static readonly RankBudget PcMedium = new RankBudget
        {
            name = "Medium", triangles = 70000, physBones = 16, physBoneTransforms = 128, colliders = 16,
            collisionChecks = 128, materialSlots = 16, skinnedMeshes = 8, meshes = 16, bones = 256,
        };

        public static readonly RankBudget PcPoor = new RankBudget
        {
            name = "Poor", triangles = 70000, physBones = 32, physBoneTransforms = 256, colliders = 32,
            collisionChecks = 256, materialSlots = 32, skinnedMeshes = 16, meshes = 24, bones = 400,
        };

        /// <summary>Everything kept; only lossless AAO optimisation.</summary>
        public static readonly RankBudget PcFull = new RankBudget { name = "Full" };

        public static IReadOnlyList<RankBudget> PcRanks { get; } = new[] { PcExcellent, PcGood, PcMedium, PcPoor, PcFull };

        /// <summary>
        /// The same limits for an avatar that carries several outfits on toggles (the combined-outfit scene):
        /// no single-outfit mode, but still atlased and merged when the rank is tight.
        /// </summary>
        public RankBudget ForCombined()
        {
            var r = (RankBudget)MemberwiseClone();
            r.singleOutfit = false;
            r.atlas = !Unlimited && materialSlots <= 16;
            return r;
        }

        public static RankBudget PcByName(string n)
        {
            foreach (var r in PcRanks)
                if (string.Equals(r.name, n, System.StringComparison.OrdinalIgnoreCase)) return r;
            return null;
        }
    }

    /// <summary>The rank the scene being generated aims for. Null outside automatic builds.</summary>
    public static class RankContext
    {
        public static RankBudget Current;

        /// <summary>
        /// When set (the "all outfits" build), scenes and per-rank assets go in this folder instead of the
        /// recipe folder, and <see cref="SceneTag"/> is added to the scene name.
        /// </summary>
        public static string OutputFolder;
        public static string SceneTag;
    }

    /// <summary>What a generated avatar measures after a full NDMF build, as VRChat would rate it.</summary>
    public class RankMeasurement
    {
        public string overall;
        public List<string> lines = new List<string>();
    }

    /// <summary>Bakes a copy of the avatar the way an upload would and rates it. Lives in the VRChat assembly.</summary>
    public interface IRankMeasurer
    {
        RankMeasurement Measure(GameObject avatarRoot, bool mobile);
    }
}
