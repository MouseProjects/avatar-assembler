using System.Linq;
using nadena.dev.modular_avatar.core;
using nadena.dev.modular_avatar.core.editor;
using UnityEngine;

namespace Miffin.AvatarAssembler.ModularAvatar
{
    /// <summary>
    /// Uses Modular Avatar's own "Setup Outfit" on each outfit, the same thing as right-click >
    /// Modular Avatar > Setup Outfit. Prefabs that already carry Modular Avatar components (most
    /// MA-ready Booth outfits and accessories) are left as they are.
    /// </summary>
    public class ModularAvatarAttacher : IPartAttacher
    {
        public bool Attach(GameObject avatarRoot, GameObject partInstance, RecipePart part, GenerateResult result)
        {
            if (partInstance.GetComponentInChildren<AvatarTagComponent>(true) != null)
            {
                result.Add(CheckSeverity.Ok, $"{partInstance.name}: already set up for Modular Avatar.");
                return true;
            }

            // Accessories with their own armature (for example a body part shipped as an FBX) are merged like outfits.
            var hasArmature = part.kind == AssetKind.Accessory && partInstance.GetComponentsInChildren<Transform>(true)
                .Any(t => t.name.IndexOf("armature", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                          t.name.IndexOf("hips", System.StringComparison.OrdinalIgnoreCase) >= 0);
            if (part.kind == AssetKind.Outfit || part.kind == AssetKind.Hair || hasArmature)
            {
                SetupOutfit.SetupOutfitUI(partInstance);
                if (partInstance.GetComponentInChildren<ModularAvatarMergeArmature>(true) != null)
                {
                    result.Add(CheckSeverity.Ok, $"{partInstance.name}: merged with Modular Avatar Setup Outfit.");
                }
                else
                {
                    result.Add(CheckSeverity.Warning,
                        $"{partInstance.name}: Modular Avatar could not find its armature. Check the error window, or set it up by hand.");
                }
                return true;
            }

            result.Add(CheckSeverity.Info,
                $"{partInstance.name}: placed under the avatar root but not attached to a bone. " +
                "Move it under the right bone, or add a Modular Avatar Bone Proxy.");
            return true;
        }
    }
}
