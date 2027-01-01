using System.Linq;
using System.Text.RegularExpressions;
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

            // Setup Outfit matches bone by bone, starting at the hips. Without hips it only opens an error window, and in
            // a background build that window throws. Ears, tails, glasses and the like follow one bone instead.
            var outfitLike = part.kind == AssetKind.Outfit || part.kind == AssetKind.Hair;
            if (partInstance.GetComponentsInChildren<Transform>(true).Any(t => Hips.IsMatch(t.name)) &&
                (outfitLike || part.kind == AssetKind.Accessory))
            {
                try { SetupOutfit.SetupOutfitUI(partInstance); }
                catch (System.Exception e) { Debug.LogWarning($"[Avatar Assembler] Setup Outfit on {partInstance.name}: {e.Message}"); }
                if (partInstance.GetComponentInChildren<ModularAvatarMergeArmature>(true) != null)
                {
                    result.Add(CheckSeverity.Ok, $"{partInstance.name}: merged with Modular Avatar Setup Outfit.");
                    return true;
                }
            }
            if (part.kind != AssetKind.Outfit && FollowBone(avatarRoot, partInstance, part, result)) return true;
            if (outfitLike)
            {
                result.Add(CheckSeverity.Warning,
                    $"{partInstance.name}: Modular Avatar could not match its armature with the avatar's. Set it up by hand.");
                return true;
            }

            result.Add(CheckSeverity.Info,
                $"{partInstance.name}: placed under the avatar root but not attached to a bone. " +
                "Move it under the right bone, or add a Modular Avatar Bone Proxy.");
            return true;
        }

        private static readonly Regex Hips = new Regex("(^|[^a-z])(hips?|pelvis)$", RegexOptions.IgnoreCase);

        /// <summary>False when nothing says which bone the part belongs on.</summary>
        private static bool FollowBone(GameObject avatarRoot, GameObject partInstance, RecipePart part, GenerateResult result)
        {
            var wanted = part.kind == AssetKind.Hair ? HumanBodyBones.Head : PartPlacement.BoneFor(partInstance, part);
            if (wanted == null) return false;
            var animator = avatarRoot.GetComponent<Animator>();
            var bone = animator != null && animator.isHuman ? animator.GetBoneTransform(wanted.Value) : null;
            if (bone == null)
            {
                result.Add(CheckSeverity.Warning, $"Extra part {partInstance.name}: the avatar has no {wanted} bone to attach it to. Add a Modular Avatar Bone Proxy by hand.");
                return true;
            }
            var placed = PartPlacement.Place(avatarRoot, partInstance, part, bone);
            var proxy = partInstance.AddComponent<ModularAvatarBoneProxy>();
            proxy.target = bone;
            proxy.attachmentMode = BoneProxyAttachmentMode.AsChildKeepWorldPose;
            result.Add(placed != null ? CheckSeverity.Warning : CheckSeverity.Ok, placed != null
                ? $"Extra part {partInstance.name}: not made for this avatar, so it was fitted ({placed}) and follows the {wanted} bone. Check its place in the Full scene."
                : $"Extra part {partInstance.name}: follows the {wanted} bone (Modular Avatar Bone Proxy).");
            return true;
        }
    }
}
