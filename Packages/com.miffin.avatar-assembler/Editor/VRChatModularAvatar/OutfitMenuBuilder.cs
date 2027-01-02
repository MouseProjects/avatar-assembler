using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace Miffin.AvatarAssembler.VRChatModularAvatar
{
    /// <summary>
    /// Builds an "Outfits" menu with Modular Avatar: the base's own clothes and every outfit in the recipe
    /// share one saved int parameter, so exactly one is worn at a time. Accessories get their own on/off
    /// toggle. Everything is non-destructive: Modular Avatar turns it into animator layers at upload.
    /// </summary>
    public class OutfitMenuBuilder : IAvatarPostProcessor
    {
        public const string OutfitParameter = "AA_Outfit";

        // Objects of a base that are part of the body, not clothes the outfit menu should hide.
        private static readonly Regex BodyPart = new Regex(
            @"(?<![a-z])(body|face|head|hair|ears?|tails?|eyes?|teeth|tooth|tongue|lash(es)?|brows?|nails?|horns?|wings?|halo|tattoos?)(?![a-z])" +
            @"|mimi|kemo|shippo|underwear|inner|armature|anchor|素体|体|髪|顔|耳|尻尾|しっぽ",
            RegexOptions.IgnoreCase);
        private static readonly Regex NotClothes = new Regex("marshmallow", RegexOptions.IgnoreCase);

        public int Order => 0;

        public void Process(AssembleContext ctx)
        {
            var outfits = ctx.parts.Where(p => p.part.kind == AssetKind.Outfit && p.instance != null).ToList();

            // Excellent / Good: the chosen outfit is worn all the time and the base's own clothes are left out
            // of the upload (EditorOnly), so everything left can be merged into one mesh.
            if (RankContext.Current != null && RankContext.Current.singleOutfit)
            {
                var placed = new HashSet<GameObject>(ctx.parts.Select(p => p.instance));
                var removed = BaseClothes(ctx.root, placed);
                if (outfits.Count > 0)
                {
                    removed.AddRange(UnderwearReplacedBy(outfits[0].instance, ctx.root, placed));
                    foreach (var go in removed)
                    {
                        go.SetActive(false);
                        go.tag = "EditorOnly";
                    }
                }
                ctx.result.Add(CheckSeverity.Ok, outfits.Count > 0
                    ? $"{RankContext.Current.name}: wearing {Clean(outfits[0].instance.name)} only, no outfit menu. Left out of the upload: " +
                      (removed.Count == 0 ? "nothing" : string.Join(", ", removed.Select(g => g.name))) + "."
                    : $"{RankContext.Current.name}: no outfit; the base's own clothes are kept.");
                return;
            }

            if (!AssemblerSettings.instance.outfitMenu) return;

            var accessories = ctx.parts.Where(p => p.part.kind == AssetKind.Accessory && p.instance != null && !p.part.Replaces).ToList();
            var placedRoots = new HashSet<GameObject>(ctx.parts.Select(p => p.instance));

            if (outfits.Count > 0)
            {
                var baseClothes = BaseClothes(ctx.root, placedRoots);
                var menu = CreateSubmenu(ctx.root.transform, "Outfits");

                // 0 = the base's own clothes, 1..n = recipe outfits. The first recipe outfit is worn by default.
                var baseName = string.IsNullOrEmpty(ctx.recipe.data.basePart?.Label) ? "Base" : ctx.recipe.AvatarName;
                var baseItem = CreateToggle(menu, $"{baseName} default clothes", OutfitParameter, 0, isDefault: false);
                AddObjectToggle(baseItem, baseClothes);
                foreach (var go in baseClothes) go.SetActive(false);

                var underwear = outfits.Select(o => UnderwearReplacedBy(o.instance, ctx.root, placedRoots)).ToList();
                for (var i = 0; i < outfits.Count; i++)
                {
                    var o = outfits[i];
                    var item = CreateToggle(menu, Clean(o.instance.name), OutfitParameter, i + 1, isDefault: i == 0);
                    AddObjectToggle(item, new[] { o.instance });
                    if (underwear[i].Count > 0)
                    {
                        AddObjectToggle(item, underwear[i], active: false);
                        ctx.result.Add(CheckSeverity.Ok, $"{Clean(o.instance.name)} brings its own underwear; switched off with it: {string.Join(", ", underwear[i].Select(g => g.name))}.");
                    }
                    o.instance.SetActive(false);
                }

                ctx.result.Add(CheckSeverity.Ok,
                    $"Outfits menu: {outfits.Count + 1} choices, one at a time (saved parameter {OutfitParameter}). " +
                    $"Default: {Clean(outfits[0].instance.name)}. Base clothes switched with it: " +
                    (baseClothes.Count == 0 ? "none found" : string.Join(", ", baseClothes.Select(g => g.name))) + ".");
            }

            if (accessories.Count > 0)
            {
                var menu = CreateSubmenu(ctx.root.transform, "Accessories");
                foreach (var a in accessories)
                {
                    // Empty parameter: Modular Avatar makes a saved bool for each toggle.
                    // Adult add-ons (R18 / NSFW parts) start switched off; everything else starts on.
                    var adult = System.Text.RegularExpressions.Regex.IsMatch((a.part.libraryPath ?? "") + " " + a.instance.name, @"r-?18|nsfw|nude|naked|18\+|uncensor", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    var item = CreateToggle(menu, Clean(a.instance.name), "", 1, isDefault: !adult);
                    AddObjectToggle(item, new[] { a.instance });
                    a.instance.SetActive(false);
                }
                ctx.result.Add(CheckSeverity.Ok, $"Accessories menu: {accessories.Count} on/off toggle(s), on by default (adult add-ons off).");
            }
        }

        /// <summary>
        /// The base's own clothes: meshes directly under the avatar, and groups of meshes ("kaguya_cloth"). A group that
        /// also holds body parts is not taken whole; only the clothes inside it are.
        /// </summary>
        public static List<GameObject> BaseClothes(GameObject root, HashSet<GameObject> placed)
        {
            var animator = root.GetComponent<Animator>();
            var hips = animator != null && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Hips) : null;
            var result = new List<GameObject>();
            foreach (Transform child in root.transform)
                if (UnderwearOf(child) == Underwear.None) CollectClothes(child, placed, hips, result);
            return result;
        }

        /// <summary>Adds the clothes in t to result. Returns true when all the visible meshes in t are clothes.</summary>
        private static bool CollectClothes(Transform t, HashSet<GameObject> placed, Transform hips, List<GameObject> result)
        {
            var go = t.gameObject;
            if (!go.activeSelf) return true;
            if (placed.Contains(go) || (hips != null && hips.IsChildOf(t))) return false;
            if (BodyPart.IsMatch(go.name) || NotClothes.IsMatch(go.name) || PartSlots.Match(go.name) != PartSlot.None) return false;
            if (IsMesh(go))
            {
                result.Add(go);
                return true;
            }

            var inside = new List<GameObject>();
            var all = true;
            foreach (Transform child in t) all &= UnderwearOf(child) == Underwear.None && CollectClothes(child, placed, hips, inside);
            // No meshes at all (menus, colliders, contacts): not clothes, and nothing that keeps a group from being clothes.
            if (inside.Count == 0) return all;
            if (all) result.Add(go);
            else result.AddRange(inside);
            return all;
        }

        /// <summary>The kind of underwear a base's object is, or None. See UnderwearNames.</summary>
        private static Underwear UnderwearOf(Transform t)
        {
            var besideBra = false;
            if (t.parent != null)
                foreach (Transform other in t.parent)
                    if ((UnderwearNames.Match(other.name, false) & Underwear.Top) != 0) besideBra = true;
            return UnderwearNames.Match(t.name, besideBra);
        }

        /// <summary>The base's own underwear that has to come off under an outfit, because the outfit brings its own.</summary>
        private static List<GameObject> UnderwearReplacedBy(GameObject outfit, GameObject root, HashSet<GameObject> placed)
        {
            var result = new List<GameObject>();
            var brought = UnderwearNames.BroughtBy(outfit.GetComponentsInChildren<Renderer>(true)
                .Where(r => ShownIn(r.transform, outfit.transform) && IsMesh(r.gameObject)).Select(r => r.name));
            if (brought == Underwear.None) return result;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                var t = r.transform;
                if (!IsMesh(r.gameObject) || !ShownIn(t, root.transform)) continue;
                if (placed.Any(p => p != null && t.IsChildOf(p.transform))) continue;
                var kind = UnderwearOf(t);
                // A one-piece set only comes off when the outfit has both halves.
                if (kind != Underwear.None && (kind & ~brought) == Underwear.None) result.Add(r.gameObject);
            }
            return result;
        }

        /// <summary>Switched on, apart from top itself, which the menu may have switched off.</summary>
        private static bool ShownIn(Transform t, Transform top)
        {
            for (; t != null && t != top; t = t.parent)
                if (!t.gameObject.activeSelf || t.CompareTag("EditorOnly")) return false;
            return true;
        }

        private static bool IsMesh(GameObject go) => go.GetComponent<SkinnedMeshRenderer>() != null || go.GetComponent<MeshRenderer>() != null;

        private static GameObject CreateSubmenu(Transform root, string name)
        {
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Create menu");
            go.transform.SetParent(root, false);
            go.AddComponent<ModularAvatarMenuInstaller>();
            var item = go.AddComponent<ModularAvatarMenuItem>();
            item.Control = new VRCExpressionsMenu.Control
            {
                type = VRCExpressionsMenu.Control.ControlType.SubMenu,
                parameter = new VRCExpressionsMenu.Control.Parameter { name = "" },
            };
            item.MenuSource = SubmenuSource.Children;
            return go;
        }

        private static GameObject CreateToggle(GameObject menu, string label, string parameter, float value, bool isDefault)
        {
            var go = new GameObject(label);
            go.transform.SetParent(menu.transform, false);
            var item = go.AddComponent<ModularAvatarMenuItem>();
            item.Control = new VRCExpressionsMenu.Control
            {
                type = VRCExpressionsMenu.Control.ControlType.Toggle,
                parameter = new VRCExpressionsMenu.Control.Parameter { name = parameter },
                value = value,
            };
            item.label = label;
            item.isSaved = true;
            item.isSynced = true;
            item.isDefault = isDefault;
            item.automaticValue = false;
            return go;
        }

        private static void AddObjectToggle(GameObject menuItem, IEnumerable<GameObject> targets, bool active = true)
        {
            var toggle = menuItem.GetComponent<ModularAvatarObjectToggle>();
            if (toggle == null) toggle = menuItem.AddComponent<ModularAvatarObjectToggle>();
            foreach (var t in targets)
            {
                var reference = new AvatarObjectReference();
                reference.Set(t);
                toggle.Objects.Add(new ToggledObject { Object = reference, Active = active });
            }
        }

        private static string Clean(string name) => Regex.Replace(name, @"\s*\(\d+\)$", "").Replace('_', ' ').Trim();
    }
}
