using System.Linq;
using UnityEngine;

namespace Miffin.AvatarAssembler
{
    /// <summary>
    /// Warns about meshes with an empty material slot, usually because the creator ships the materials in a package that
    /// was not found. Runs before the atlas, which can only leave such a slot empty. Changes nothing.
    /// </summary>
    public class MissingMaterialCheck : IAvatarPostProcessor
    {
        public int Order => 110;

        public void Process(AssembleContext ctx)
        {
            var names = ctx.root.GetComponentsInChildren<Renderer>(true)
                .Where(r => !PropRules.IsEditorOnly(r.transform) && HasEmptySlot(r))
                .Select(r => r.name).Distinct().ToList();
            if (names.Count == 0) return;
            ctx.result.Add(CheckSeverity.Warning,
                $"No material on {names.Count} mesh(es), which will show magenta or not at all: {string.Join(", ", names.Take(8))}{(names.Count > 8 ? ", …" : "")}. " +
                "Their creator may ship the materials as a separate package. Put it in the same folder as the outfit or part and build again.");
        }

        private static bool HasEmptySlot(Renderer r)
        {
            var mesh = r is SkinnedMeshRenderer smr ? smr.sharedMesh : r is MeshRenderer ? r.GetComponent<MeshFilter>()?.sharedMesh : null;
            if (mesh == null) return false;
            // Scaled to nothing: a helper such as a height marker, never seen. Skinned meshes follow their bones instead.
            if (r is MeshRenderer && r.transform.lossyScale == Vector3.zero) return false;
            var materials = r.sharedMaterials;
            for (var i = 0; i < mesh.subMeshCount; i++)
                if (mesh.GetIndexCount(i) > 0 && (i >= materials.Length || materials[i] == null)) return true;
            return false;
        }
    }
}
