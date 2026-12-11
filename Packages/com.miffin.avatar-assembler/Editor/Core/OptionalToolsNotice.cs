using System;
using System.Linq;

namespace Miffin.AvatarAssembler
{
    /// <summary>
    /// The optimiser and outfit-menu steps live in assemblies that only compile when their package is in
    /// the project. This says which package to add in ALCOM when one is missing.
    /// </summary>
    public class OptionalToolsNotice : IAvatarPostProcessor
    {
        public int Order => -100;

        public void Process(AssembleContext ctx)
        {
            var s = AssemblerSettings.instance;
            if (s.autoOptimize && !Has("Miffin.AvatarAssembler.AvatarOptimizer.AaoOptimizer"))
                ctx.result.Add(CheckSeverity.Warning,
                    "AAO Avatar Optimizer is not in this project, so the avatar is not optimised. Add \"AAO: Avatar Optimizer\" in ALCOM.");
            if (s.outfitMenu && ctx.parts.Any(p => p.part.kind == AssetKind.Outfit) &&
                !Has("Miffin.AvatarAssembler.VRChatModularAvatar.OutfitMenuBuilder"))
                ctx.result.Add(CheckSeverity.Warning,
                    "No outfit menu was made: it needs Modular Avatar and the VRChat Avatars SDK in this project.");
            if (s.pcTriangleTarget > 0 && ctx.target?.Target == AvatarTargets.PcVrchat &&
                !Has("Miffin.AvatarAssembler.Meshia.MeshiaReducer"))
                ctx.result.Add(CheckSeverity.Info,
                    "Polygon reduction is off: add \"Meshia Mesh Simplification\" in ALCOM to reduce triangles at upload.");
        }

        private static bool Has(string typeName) =>
            TargetRegistry.PostProcessors.Any(p => p.GetType().FullName == typeName);
    }
}
