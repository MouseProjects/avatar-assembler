using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Miffin.AvatarAssembler
{
    /// <summary>Places the base and every part of a recipe into the active scene.</summary>
    public static class RecipeAssembler
    {
        public static GameObject Assemble(AvatarRecipe recipe, GenerateResult result) => Assemble(recipe, result, null);

        public static GameObject Assemble(AvatarRecipe recipe, GenerateResult result, List<PlacedPart> placed)
        {
            var basePrefab = recipe.data.basePart?.ResolvePrefab();
            if (basePrefab == null)
            {
                result.Add(CheckSeverity.Error,
                    "The base prefab is missing. Import the base package and pick its prefab in the recipe.");
                return null;
            }

            var root = (GameObject)PrefabUtility.InstantiatePrefab(basePrefab);
            root.name = recipe.AvatarName;
            root.transform.position = Vector3.zero;
            Undo.RegisterCreatedObjectUndo(root, "Assemble avatar");
            result.Add(CheckSeverity.Ok, "Placed base: " + basePrefab.name);

            var animator = root.GetComponent<Animator>();
            if (animator == null || !animator.isHuman)
                result.Add(CheckSeverity.Warning, "The base has no humanoid Animator. Outfit merging needs a humanoid base.");

            var baseIds = recipe.BaseIds();
            // Before any part is on it: parts are fitted to the avatar itself, not to each other.
            PartPlacement.Avatar = recipe.data.parts.Any(p => p != null && p.enabled && p.kind != AssetKind.Outfit) ? AvatarShape.Measure(root) : null;
            foreach (var part in recipe.data.parts)
            {
                if (part == null || !part.enabled) continue;
                var prefab = part.ResolvePrefab();
                if (prefab == null)
                {
                    result.Add(CheckSeverity.Error, $"{part.Label}: prefab missing. Import it first.");
                    continue;
                }

                var partBases = part.LibraryItem?.bases;
                if (baseIds.Count > 0 && partBases != null && partBases.Count > 0 &&
                    !partBases.Intersect(baseIds, StringComparer.OrdinalIgnoreCase).Any())
                {
                    result.Add(CheckSeverity.Warning,
                        $"{part.Label} looks made for {string.Join(", ", partBases)}, not {string.Join(", ", baseIds)}. It may not fit.");
                }

                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, root.transform);
                instance.transform.localPosition = Vector3.zero;
                instance.transform.localRotation = Quaternion.identity;
                result.Add(CheckSeverity.Ok, $"Placed {part.kind}: {prefab.name}");
                placed?.Add(new PlacedPart { part = part, instance = instance });

                part.madeForAvatar = partBases != null && partBases.Intersect(baseIds, StringComparer.OrdinalIgnoreCase).Any();
                part.fromAvatarFolder = partBases != null && partBases.Count == 0 && string.IsNullOrEmpty(part.LibraryItem.absolutePath);
                try { PartStripper.TakeOutUnpicked(instance, part, recipe, result); }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    result.Add(CheckSeverity.Warning, $"Extra part {prefab.name}: could not check it for pieces that were not picked ({e.Message}).");
                }

                var handled = false;
                foreach (var attacher in TargetRegistry.Attachers)
                {
                    try
                    {
                        if (attacher.Attach(root, instance, part, result)) { handled = true; break; }
                    }
                    catch (Exception e)
                    {
                        Debug.LogException(e);
                        result.Add(CheckSeverity.Error, $"{prefab.name}: attaching failed ({e.Message}).");
                    }
                }
                if (!handled && part.kind == AssetKind.Outfit && TargetRegistry.Attachers.Count == 0)
                {
                    result.Add(CheckSeverity.Warning,
                        $"{prefab.name}: Modular Avatar is not installed, so the outfit was placed but not merged.");
                }
            }

            return root;
        }
    }

    public static class TargetSceneUtility
    {
        public static string RecipeFolder(AvatarRecipe recipe)
        {
            var recipePath = AssetDatabase.GetAssetPath(recipe);
            if (!string.IsNullOrEmpty(recipePath)) return Path.GetDirectoryName(recipePath).Replace('\\', '/');
            return AssemblerSettings.instance.outputFolder.TrimEnd('/') + "/" + SafeName(recipe.AvatarName);
        }

        /// <summary>
        /// Creates (or replaces) the scene for one target and assembles the recipe into it.
        /// Returns the avatar root, or null on failure (details in result).
        /// </summary>
        public static GameObject CreateTargetScene(AvatarRecipe recipe, IAvatarTarget target, GenerateResult result)
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                result.Add(CheckSeverity.Info, "Cancelled.");
                return null;
            }

            var folder = RankContext.OutputFolder ?? RecipeFolder(recipe);
            EnsureFolder(folder);
            var rankSuffix = RankContext.Current != null && RankContext.Current.name != target.SceneSuffix ? "_" + RankContext.Current.name : "";
            var tag = string.IsNullOrEmpty(RankContext.SceneTag) ? "" : "_" + SafeName(RankContext.SceneTag);
            var scenePath = $"{folder}/{SafeName(recipe.AvatarName)}{tag}_{target.SceneSuffix}{rankSuffix}.unity";

            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            var placed = new List<PlacedPart>();
            var root = RecipeAssembler.Assemble(recipe, result, placed);
            if (root == null) return null;

            var context = new AssembleContext { root = root, recipe = recipe, target = target, parts = placed, result = result };
            foreach (var processor in TargetRegistry.PostProcessors)
            {
                try
                {
                    processor.Process(context);
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    result.Add(CheckSeverity.Error, $"{processor.GetType().Name} failed: {e.Message}");
                }
            }

            Selection.activeGameObject = root;
            SceneView.lastActiveSceneView?.FrameSelected();

            if (EditorSceneManager.SaveScene(scene, scenePath))
            {
                result.scenePath = scenePath;
                result.Add(CheckSeverity.Ok, "Saved scene " + scenePath);
            }
            else
            {
                result.Add(CheckSeverity.Error, "Could not save scene " + scenePath);
            }
            return root;
        }

        public static void SaveActiveScene(GenerateResult result)
        {
            var scene = SceneManager.GetActiveScene();
            if (!string.IsNullOrEmpty(scene.path)) EditorSceneManager.SaveScene(scene);
        }

        public static void EnsureFolder(string assetFolder)
        {
            assetFolder = assetFolder.Replace('\\', '/').TrimEnd('/');
            if (AssetDatabase.IsValidFolder(assetFolder)) return;
            var parent = Path.GetDirectoryName(assetFolder)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(assetFolder));
        }

        public static string SafeName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Avatar";
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name.Trim();
        }
    }
}
