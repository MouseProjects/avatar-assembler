using Anatawa12.AvatarOptimizer;
using UnityEditor;

namespace Miffin.AvatarAssembler.AvatarOptimizer
{
    /// <summary>
    /// Adds AAO Trace And Optimize to the avatar root. At upload it removes unused bones, blend shapes,
    /// components and animator layers, merges meshes and materials where it safely can, and merges PhysBones.
    /// </summary>
    public class AaoOptimizer : IAvatarPostProcessor
    {
        public int Order => 100;

        public void Process(AssembleContext ctx)
        {
            if (!AssemblerSettings.instance.autoOptimize) return;
            if (ctx.root.GetComponent<TraceAndOptimize>() == null)
                Undo.AddComponent<TraceAndOptimize>(ctx.root);
            ctx.result.Add(CheckSeverity.Ok,
                "AAO Trace And Optimize added: unused bones, blend shapes and layers are removed, and meshes, materials and PhysBones merged at upload.");
        }
    }
}
