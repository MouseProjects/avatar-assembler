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

            // Ears, tails and the like with no hips of their own can't be matched bone by bone: they follow one bone.
            if (part.slots != PartSlot.None && !partInstance.GetComponentsInChildren<Transform>(true)
                    .Any(t => t.name.IndexOf("hips", System.StringComparison.OrdinalIgnoreCase) >= 0))
                return FollowBone(avatarRoot, partInstance, part, result);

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

        private static bool FollowBone(GameObject avatarRoot, GameObject partInstance, RecipePart part, GenerateResult result)
        {
            var animator = avatarRoot.GetComponent<Animator>();
            var wanted = PartPlacement.BoneFor(part.slots);
            var bone = animator != null && animator.isHuman ? animator.GetBoneTransform(wanted) : null;
            if (bone == null)
            {
                result.Add(CheckSeverity.Warning, $"{partInstance.name}: the avatar has no {wanted} bone to attach it to. Add a Modular Avatar Bone Proxy by hand.");
                return true;
            }
            var moved = PartPlacement.MoveNear(avatarRoot, partInstance, part.slots, bone);
            var proxy = partInstance.AddComponent<ModularAvatarBoneProxy>();
            proxy.target = bone;
            proxy.attachmentMode = BoneProxyAttachmentMode.AsChildKeepWorldPose;
            result.Add(moved ? CheckSeverity.Warning : CheckSeverity.Ok, moved
                ? $"{partInstance.name}: not made for this avatar's size and position, so it was put near the {wanted} bone. Check its place and scale in the Full scene."
                : $"{partInstance.name}: follows the {wanted} bone (Modular Avatar Bone Proxy).");
            return true;
        }
    }
}
