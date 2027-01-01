using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Miffin.AvatarAssembler
{
    [Flags]
    public enum AvatarTargets
    {
        None = 0,
        PcVrchat = 1 << 0,
        QuestVrchat = 1 << 1,
        ChilloutVR = 1 << 2,
        Vrm = 1 << 3,
    }

    /// <summary>
    /// One piece of an avatar. It points at the library file it came from and at the prefab GUID,
    /// which stays the same in every Unity project the package is imported into. That is what lets
    /// the ChilloutVR project rebuild the same avatar from the same recipe.
    /// </summary>
    [Serializable]
    public class RecipePart
    {
        public bool enabled = true;
        public AssetKind kind = AssetKind.Outfit;
        public string libraryPath;
        public string innerPackage;
        public string prefabGuid;
        public string prefabPath;
        /// <summary>For ears, tails and other body parts: which ones this is, and whether it replaces the base's own.</summary>
        public PartSlot slots;
        public PartMode mode;

        public bool Replaces => mode == PartMode.Replace && slots != PartSlot.None;
        /// <summary>Picked by the person, so it goes in every scene and not only in Full.</summary>
        public bool InEveryScene => mode == PartMode.SideBySide || mode == PartMode.Replace;

        /// <summary>Its package names this recipe's avatar, so its maker has placed it already. Set while a scene is made.</summary>
        [NonSerialized] public bool madeForAvatar;
        /// <summary>It lies in the avatar's own folder without naming an avatar: most likely made for it, so small differences are meant.</summary>
        [NonSerialized] public bool fromAvatarFolder;

        public GameObject ResolvePrefab()
        {
            if (!string.IsNullOrEmpty(prefabGuid))
            {
                var path = AssetDatabase.GUIDToAssetPath(prefabGuid);
                if (!string.IsNullOrEmpty(path))
                {
                    var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (go != null) return go;
                }
            }
            return string.IsNullOrEmpty(prefabPath) ? null : AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        }

        public void SetPrefab(GameObject prefab)
        {
            if (prefab == null)
            {
                prefabGuid = null;
                prefabPath = null;
                return;
            }
            prefabPath = AssetDatabase.GetAssetPath(prefab);
            prefabGuid = AssetDatabase.AssetPathToGUID(prefabPath);
        }

        public LibraryItem LibraryItem => LibraryIndex.Instance.Find(libraryPath);

        public string Label
        {
            get
            {
                var item = LibraryItem;
                if (item != null) return item.DisplayName;
                if (!string.IsNullOrEmpty(prefabPath)) return System.IO.Path.GetFileNameWithoutExtension(prefabPath);
                return string.IsNullOrEmpty(libraryPath) ? "(empty)" : libraryPath;
            }
        }
    }

    /// <summary>Plain data, so a recipe can be exported as JSON and read by another project.</summary>
    [Serializable]
    public class RecipeData
    {
        public int formatVersion = 1;
        public string avatarName = "NewAvatar";
        public RecipePart basePart = new RecipePart { kind = AssetKind.Base };
        public List<RecipePart> parts = new List<RecipePart>();
        public AvatarTargets targets = AvatarTargets.PcVrchat;
    }

    [CreateAssetMenu(menuName = "Avatar Assembler/Avatar Recipe", fileName = "AvatarRecipe")]
    public class AvatarRecipe : ScriptableObject
    {
        public RecipeData data = new RecipeData();

        public string AvatarName => string.IsNullOrWhiteSpace(data.avatarName) ? name : data.avatarName.Trim();

        public string ToJson() => JsonUtility.ToJson(data, true);

        public void LoadJson(string json)
        {
            var loaded = JsonUtility.FromJson<RecipeData>(json);
            if (loaded == null) throw new ArgumentException("Not a recipe file");
            data = loaded;
        }

        /// <summary>Base body ids the recipe's base is for, used to warn about outfits made for another base.</summary>
        public List<string> BaseIds()
        {
            var item = data.basePart?.LibraryItem;
            return item?.bases ?? new List<string>();
        }
    }
}
