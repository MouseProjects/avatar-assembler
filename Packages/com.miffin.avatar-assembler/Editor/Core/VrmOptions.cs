using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Miffin.AvatarAssembler
{
    /// <summary>
    /// The apps a VRM is exported for. Each one picks the VRM version and extras that app reads.
    /// </summary>
    public static class VrmApps
    {
        /// <summary>VSeeFace: VRM 0.x only, perfect sync (ARKit) expressions when the face has them.</summary>
        public const string VSeeFace = "vseeface";
        /// <summary>The AI companion app: VRM 1.0 by default (three-vrm, Unity and Godot all read it).</summary>
        public const string Companion = "companion";
        /// <summary>Any other app that wants a plain VRM 0.x or VRM 1.0 file.</summary>
        public const string Vrm0 = "vrm0";
        public const string Vrm1 = "vrm1";

        public static string Label(string app)
        {
            switch ((app ?? "").ToLowerInvariant())
            {
                case VSeeFace: return "VSeeFace";
                case Companion: return "AI companion";
                case Vrm0: return "VRM 0.x";
                case Vrm1: return "VRM 1.0";
                default: return app;
            }
        }

        /// <summary>True when the app reads VRM 1.0 files; false for VRM 0.x.</summary>
        public static bool WantsVrm1(string app, string companionVersion)
        {
            switch ((app ?? "").ToLowerInvariant())
            {
                case VSeeFace:
                case Vrm0: return false;
                case Companion: return !string.Equals(companionVersion, "0", StringComparison.OrdinalIgnoreCase) &&
                                       !string.Equals(companionVersion, "0.x", StringComparison.OrdinalIgnoreCase);
                default: return true;
            }
        }
    }

    /// <summary>What the VRM target exports, set by the launcher's build (or left at the defaults in the window).</summary>
    public static class VrmOptions
    {
        public static List<string> Apps = new List<string> { VrmApps.VSeeFace, VrmApps.Companion };
        /// <summary>"1.0" (default) or "0.x" for the AI companion app.</summary>
        public static string CompanionVersion = "1.0";
        /// <summary>Put in the VRM's author field. VRM 1.0 requires one.</summary>
        public static string Author = "";
        /// <summary>The look being exported (outfit name or "Default clothes"), used in the file name.</summary>
        public static string LookName;

        /// <summary>
        /// Finished .vrm files go outside Assets (so Unity does not import them back) in
        /// &lt;project&gt;/VRM Exports/&lt;avatar&gt;/.
        /// </summary>
        public static string ExportFolder(string avatarName)
        {
            var project = Directory.GetParent(Application.dataPath).FullName;
            return Path.Combine(project, "VRM Exports", TargetSceneUtility.SafeName(avatarName));
        }
    }
}
