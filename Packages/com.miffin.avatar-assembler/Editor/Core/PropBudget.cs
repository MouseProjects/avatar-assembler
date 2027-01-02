using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Miffin.AvatarAssembler
{
    /// <summary>
    /// Tells props (bags, letters, stickers, pets, hand-held items, accessory packages) apart from the avatar
    /// itself and its clothes. The avatar and its clothes always keep the best quality; triangles to reach a
    /// rank come from props first.
    /// </summary>
    public static class PropRules
    {
        private static readonly Regex PropName = new Regex(
            @"\b(bag|pouch|letter|phone|sticker|badge|pin|book|cup|mug|bottle|weapon|sword|gun|knife|umbrella|plush|doll|pet|fan|flower|bouquet|" +
            @"candy|food|card|camera|headphones?|microphone|mic|lantern|wand|staff|shield|balloon|toy|prop|item|cigarette|lollipop|paper)\b|" +
            @"love ?letter|mochimaru|鞄|バッグ|手紙|ステッカー|小物|ぬいぐるみ|ペット",
            RegexOptions.IgnoreCase);

        public static bool IsProp(Renderer r, AssembleContext ctx)
        {
            // Ears or a tail worn instead of the avatar's own are part of the avatar: they are never left out.
            foreach (var p in ctx.parts)
                if (p.instance != null && p.part != null && p.part.Replaces && r.transform.IsChildOf(p.instance.transform)) return false;
            if (PropName.IsMatch(r.name) || PropName.IsMatch(r.gameObject.name)) return true;
            foreach (var p in ctx.parts)
                if (p.instance != null && p.part != null && p.part.kind == AssetKind.Accessory && r.transform.IsChildOf(p.instance.transform))
                    return true;
            return false;
        }

        public static int Triangles(Renderer r)
        {
            Mesh mesh = null;
            if (r is SkinnedMeshRenderer smr) mesh = smr.sharedMesh;
            else if (r is MeshRenderer) mesh = r.GetComponent<MeshFilter>()?.sharedMesh;
            if (mesh == null) return 0;
            var count = 0;
            for (var i = 0; i < mesh.subMeshCount; i++) count += (int)(mesh.GetIndexCount(i) / 3);
            return count;
        }

        public static bool IsEditorOnly(Transform t)
        {
            for (; t != null; t = t.parent)
                if (t.CompareTag("EditorOnly")) return true;
            return false;
        }

        public static List<Renderer> Meshes(GameObject root) =>
            root.GetComponentsInChildren<Renderer>(true)
                .Where(r => (r is SkinnedMeshRenderer || r is MeshRenderer) && Triangles(r) > 0 && !IsEditorOnly(r.transform))
                .ToList();
    }

    /// <summary>
    /// Before meshes are merged and reduced: when the avatar, its clothes and its props together are over the
    /// rank's triangle limit and props would have to be cut below a fifth of their triangles, the biggest props
    /// are left out of this scene (largest first) until the rest fit. Ranked scenes only.
    /// </summary>
    public class PropBudget : IAvatarPostProcessor
    {
        public int Order => 95;
        public const float PropMinQuality = 0.2f;

        public void Process(AssembleContext ctx)
        {
            var rank = RankContext.Current;
            if (rank == null || rank.Unlimited || rank.triangles <= 0) return;
            var meshes = PropRules.Meshes(ctx.root);
            var props = meshes.Where(r => PropRules.IsProp(r, ctx)).OrderByDescending(PropRules.Triangles).ToList();
            if (props.Count == 0) return;
            long main = meshes.Except(props).Sum(r => (long)PropRules.Triangles(r));
            long propTris = props.Sum(r => (long)PropRules.Triangles(r));
            if (main + propTris <= rank.triangles) return;

            var removed = new List<string>();
            foreach (var p in props)
            {
                var room = rank.triangles - main;
                if (room > 0 && propTris * PropMinQuality <= room) break;
                propTris -= PropRules.Triangles(p);
                removed.Add(p.name);
                // Tagged EditorOnly: left out of this scene's upload; toggles that pointed at it do nothing here.
                p.gameObject.tag = "EditorOnly";
            }
            if (removed.Count > 0)
                ctx.result.Add(CheckSeverity.Ok, $"{rank.name}: props left out of this scene so the avatar and clothes keep their quality: {string.Join(", ", removed)}.");
        }
    }
}
