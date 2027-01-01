using System.Linq;
using nadena.dev.modular_avatar.core;
using UnityEngine;

namespace Miffin.AvatarAssembler.VRChatModularAvatar
{
    /// <summary>
    /// When every mesh of an accessory was left out of a ranked scene as a prop, its menu toggle would switch nothing.
    /// Takes the accessory and that toggle out of the scene, and the Accessories menu too when it ends up empty.
    /// </summary>
    public class EmptyToggleRemover : IAvatarPostProcessor
    {
        // Right after PropBudget.
        public int Order => 96;

        public void Process(AssembleContext ctx)
        {
            if (RankContext.Current == null || RankContext.Current.Unlimited) return;
            var removed = 0;
            foreach (var p in ctx.parts)
            {
                if (p.instance == null || p.part.kind != AssetKind.Accessory) continue;
                var meshes = p.instance.GetComponentsInChildren<Renderer>(true).Where(r => PropRules.Triangles(r) > 0).ToList();
                if (meshes.Count == 0 || meshes.Any(r => !PropRules.IsEditorOnly(r.transform))) continue;
                p.instance.tag = "EditorOnly";
                foreach (var toggle in ctx.root.GetComponentsInChildren<ModularAvatarObjectToggle>(true))
                {
                    if (toggle.Objects == null || toggle.Objects.Count == 0 || toggle.Objects.Any(o => o.Object?.Get(toggle) != p.instance)) continue;
                    if (toggle.GetComponent<ModularAvatarMenuItem>() == null || toggle.transform.IsChildOf(p.instance.transform)) continue;
                    var menu = toggle.transform.parent;
                    Object.DestroyImmediate(toggle.gameObject);
                    removed++;
                    if (menu != null && menu != ctx.root.transform && menu.childCount == 0 && menu.GetComponent<ModularAvatarMenuItem>() != null)
                        Object.DestroyImmediate(menu.gameObject);
                }
            }
            if (removed > 0)
                ctx.result.Add(CheckSeverity.Ok, $"Accessories menu: {removed} toggle(s) taken out again, because their accessories were left out of this scene.");
        }
    }
}
