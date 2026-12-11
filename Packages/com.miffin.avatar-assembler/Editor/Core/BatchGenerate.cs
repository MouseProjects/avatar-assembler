using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Miffin.AvatarAssembler
{
    /// <summary>
    /// Generate from the command line, without opening the window:
    /// Unity.exe -batchmode -quit -projectPath P -executeMethod Miffin.AvatarAssembler.BatchGenerate.Run
    ///   -aaRecipe Assets/Avatars/MyAvatar.asset [-aaTargets PcVrchat,QuestVrchat]
    /// Every check is written to the log; the exit code is 1 if any target reports an error.
    /// </summary>
    public static class BatchGenerate
    {
        public static void Run()
        {
            var args = Environment.GetCommandLineArgs();
            var recipePath = Arg(args, "-aaRecipe");
            var recipe = string.IsNullOrEmpty(recipePath) ? null : AssetDatabase.LoadAssetAtPath<AvatarRecipe>(recipePath);
            if (recipe == null)
            {
                Debug.LogError("[Avatar Assembler] -aaRecipe must name a recipe asset, e.g. Assets/Avatars/MyAvatar.asset");
                EditorApplication.Exit(1);
                return;
            }

            var wanted = recipe.data.targets;
            var targetsArg = Arg(args, "-aaTargets");
            if (!string.IsNullOrEmpty(targetsArg))
            {
                wanted = 0;
                foreach (var t in targetsArg.Split(','))
                    wanted |= (AvatarTargets)Enum.Parse(typeof(AvatarTargets), t.Trim(), true);
            }

            var failed = false;
            foreach (var target in TargetRegistry.Targets.Where(t => (wanted & t.Target) != 0))
            {
                if (!target.IsAvailable(out var reason))
                {
                    Debug.LogWarning($"[Avatar Assembler] {target.DisplayName}: not available ({reason})");
                    continue;
                }
                var result = target.Generate(recipe);
                foreach (var c in result.checks)
                    Debug.Log($"[Avatar Assembler] {target.DisplayName} {c.severity}: {c.message}");
                failed |= result.checks.Any(c => c.severity == CheckSeverity.Error);
            }
            AssetDatabase.SaveAssets();
            if (failed) EditorApplication.Exit(1);
        }

        private static string Arg(string[] args, string name)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
    }
}
