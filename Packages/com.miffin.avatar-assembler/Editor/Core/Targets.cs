using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;

namespace Miffin.AvatarAssembler
{
    public enum CheckSeverity
    {
        Ok,
        Info,
        Warning,
        Error,
    }

    [Serializable]
    public class CheckItem
    {
        public CheckSeverity severity;
        public string message;

        public CheckItem(CheckSeverity severity, string message)
        {
            this.severity = severity;
            this.message = message;
        }
    }

    public class GenerateResult
    {
        public bool success;
        public string scenePath;
        public List<CheckItem> checks = new List<CheckItem>();

        public void Add(CheckSeverity s, string message) => checks.Add(new CheckItem(s, message));
    }

    /// <summary>
    /// A platform output (PC VRChat, Quest VRChat, VRM, ChilloutVR). Implementations live in assemblies
    /// that only compile when that platform's SDK is installed, and are found automatically.
    /// Implementations need a public parameterless constructor.
    /// </summary>
    public interface IAvatarTarget
    {
        AvatarTargets Target { get; }
        string DisplayName { get; }
        /// <summary>Appended to the scene name, e.g. "PC_VRC" gives MyAvatar_PC_VRC.unity.</summary>
        string SceneSuffix { get; }
        bool IsAvailable(out string reason);
        GenerateResult Generate(AvatarRecipe recipe);
    }

    /// <summary>Hooks a placed outfit or accessory onto the base (for example with Modular Avatar).</summary>
    public interface IPartAttacher
    {
        /// <summary>Returns true if it handled the part.</summary>
        bool Attach(UnityEngine.GameObject avatarRoot, UnityEngine.GameObject partInstance, RecipePart part, GenerateResult result);
    }

    public static class TargetRegistry
    {
        private static List<IAvatarTarget> _targets;
        private static List<IPartAttacher> _attachers;

        public static IReadOnlyList<IAvatarTarget> Targets => _targets ?? (_targets = Create<IAvatarTarget>());
        public static IReadOnlyList<IPartAttacher> Attachers => _attachers ?? (_attachers = Create<IPartAttacher>());

        public static IAvatarTarget Get(AvatarTargets target) => Targets.FirstOrDefault(t => t.Target == target);

        /// <summary>Shown for targets that have no implementation in this project yet.</summary>
        public static string MissingReason(AvatarTargets target)
        {
            switch (target)
            {
                case AvatarTargets.PcVrchat: return "Needs the VRChat Avatars SDK (com.vrchat.avatars) in this project.";
                case AvatarTargets.QuestVrchat: return "Coming in milestone 2 (VRCQuestTools + AAO Avatar Optimizer).";
                case AvatarTargets.Vrm: return "Coming in milestone 3 (UniVRM).";
                case AvatarTargets.ChilloutVR: return "Coming in milestone 4. Generated in a separate ChilloutVR project from an exported recipe.";
                default: return "Not available.";
            }
        }

        private static List<T> Create<T>() where T : class
        {
            var list = new List<T>();
            foreach (var type in TypeCache.GetTypesDerivedFrom<T>())
            {
                if (type.IsAbstract || type.IsInterface || type.GetConstructor(Type.EmptyTypes) == null) continue;
                try { list.Add((T)Activator.CreateInstance(type)); }
                catch (Exception e) { UnityEngine.Debug.LogException(e); }
            }
            return list;
        }
    }
}
