#if AA_VRC_FACETRACKING
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDKBase;

namespace Miffin.AvatarAssembler.VRChat
{
    /// <summary>
    /// Sets up the VRChat SDK's built-in face and eye tracking (Avatar Descriptor > Face Tracking, SDK 3.10.6+):
    /// enables it, picks the face mesh, and fills each tracking key from the mesh's blendshapes the same way the
    /// SDK's own "Auto-Fill Blendshapes" button does. "Use All Tracking Keys" (hardware face tracking) is turned on
    /// only when the face has a real face tracking blendshape set (Unified Expressions or ARKit); otherwise only
    /// the basic keys (eye look, blink) are filled. Runs after AAO, so a merged mesh is used as the face mesh.
    /// </summary>
    public class FaceTrackingSetup : IAvatarPostProcessor
    {
        public int Order => 160;

        // How many of the advanced (non-basic) keys must match before the avatar counts as made for face tracking.
        private const int FullTrackingMinimum = 20;

        public void Process(AssembleContext ctx)
        {
            if (!AssemblerSettings.instance.faceTracking) return;
            if (ctx.target == null || ctx.target.Target != AvatarTargets.PcVrchat) return;
            var descriptor = ctx.root.GetComponent<VRCAvatarDescriptor>();
            if (descriptor == null) return;

            var keyCount = (int)VRCAvatarDescriptor.FaceTrackingKey.Max;
            var finder = AutoFillFinder();

            // Pick the visible mesh that matches the most tracking keys.
            var candidates = ctx.root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Where(r => r.sharedMesh != null && r.sharedMesh.blendShapeCount > 0 && r.gameObject.activeInHierarchy && !IsEditorOnly(r.transform))
                .ToList();
            SkinnedMeshRenderer face = null;
            string[] faceNames = null;
            int[] faceMatches = null;
            var best = 0;
            foreach (var r in candidates)
            {
                var names = Enumerable.Range(0, r.sharedMesh.blendShapeCount).Select(r.sharedMesh.GetBlendShapeName).ToArray();
                var matches = new int[keyCount];
                var count = 0;
                for (var k = 0; k < keyCount; k++)
                {
                    matches[k] = finder(names, (VRCAvatarDescriptor.FaceTrackingKey)k);
                    if (matches[k] >= 0) count++;
                }
                if (count > best) { best = count; face = r; faceNames = names; faceMatches = matches; }
            }
            if (face == null)
            {
                ctx.result.Add(CheckSeverity.Warning, "Face tracking: no mesh has eye or face tracking blendshapes, so it was not set up. Eye look by bones still works from the descriptor's Eye Look settings.");
                return;
            }

            var advanced = 0;
            for (var k = 0; k < keyCount; k++)
                if (faceMatches[k] >= 0 && !VRCAvatarDescriptor.IsBasicFaceTrackingKey(k)) advanced++;
            var useAll = advanced >= FullTrackingMinimum;

            // AAO Merge Skinned Mesh joins the face into one mesh at upload; point the descriptor at the merged mesh.
            var meshRenderer = face;
            var merge = ctx.root.GetComponentsInChildren<MonoBehaviour>(true)
                .FirstOrDefault(m => m != null && m.GetType().Name == "MergeSkinnedMesh" && MergeSources(m).Contains(face));
            if (merge != null) meshRenderer = merge.GetComponent<SkinnedMeshRenderer>();

            var so = new SerializedObject(descriptor);
            so.FindProperty("enableFaceTracking").boolValue = true;
            so.FindProperty("useAllTrackingKeys").boolValue = useAll;
            var meshes = so.FindProperty("faceTrackingMeshes");
            meshes.arraySize = 1;
            meshes.GetArrayElementAtIndex(0).objectReferenceValue = meshRenderer;

            var sets = so.FindProperty("faceTrackingBlendshapesSetList");
            sets.arraySize = 1;
            var set = sets.GetArrayElementAtIndex(0);
            set.FindPropertyRelative("setName").stringValue = "Main";
            set.FindPropertyRelative("setWeight").floatValue = 1f;
            var keyNames = set.FindPropertyRelative("faceTrackingBlendshapeNames");
            var keyMults = set.FindPropertyRelative("faceTrackingBlendshapeMultipliers");
            keyNames.arraySize = keyCount;
            keyMults.arraySize = keyCount;
            var filled = 0;
            for (var k = 0; k < keyCount; k++)
            {
                var use = faceMatches[k] >= 0 && (useAll || VRCAvatarDescriptor.IsBasicFaceTrackingKey(k));
                keyNames.GetArrayElementAtIndex(k).stringValue = use ? faceNames[faceMatches[k]] : "";
                keyMults.GetArrayElementAtIndex(k).floatValue = 1f;
                if (use) filled++;
            }
            var visemeCount = (int)VRC_AvatarDescriptor.Viseme.Count;
            var visNames = set.FindPropertyRelative("visemeBlendshapeNames");
            var visMults = set.FindPropertyRelative("visemeBlendshapeMultipliers");
            if (visNames != null && visMults != null)
            {
                visNames.arraySize = visemeCount;
                visMults.arraySize = visemeCount;
                for (var v = 0; v < visemeCount; v++)
                {
                    visNames.GetArrayElementAtIndex(v).stringValue = "";
                    visMults.GetArrayElementAtIndex(v).floatValue = 1f;
                }
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(descriptor);

            var eyeBones = descriptor.enableEyeLook ? " Eye look by bones is also on in the descriptor." : "";
            ctx.result.Add(CheckSeverity.Ok, useAll
                ? $"Face tracking set up on {face.name}: {filled} tracking keys filled, Use All Tracking Keys on (works with webcam, headset and OSC face tracking).{eyeBones}"
                : $"Face tracking set up on {face.name} with the basic keys only ({filled} filled: eye look and blink). The face has no full face tracking blendshapes (Unified Expressions or ARKit), so mouth and cheek tracking are off.{eyeBones}");
        }

        /// <summary>The SDK's own matcher (internal), so names are picked exactly as its Auto-Fill button would.</summary>
        private static Func<string[], VRCAvatarDescriptor.FaceTrackingKey, int> AutoFillFinder()
        {
            var type = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("VRC.SDK3A.Editor.FaceTrackingAutoFill", false))
                .FirstOrDefault(t => t != null);
            var method = type?.GetMethod("FindFaceTrackingBlendshape", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (method != null)
                return (names, key) => (int)method.Invoke(null, new object[] { names, key, "" });
            // Fallback: exact Unified Expressions name, then case-insensitive.
            return (names, key) =>
            {
                var k = key.ToString();
                var i = Array.IndexOf(names, k);
                return i >= 0 ? i : Array.FindIndex(names, n => string.Equals(n, k, StringComparison.OrdinalIgnoreCase));
            };
        }

        private static IEnumerable<SkinnedMeshRenderer> MergeSources(MonoBehaviour merge)
        {
            var so = new SerializedObject(merge);
            var list = new List<SkinnedMeshRenderer>();
            var it = so.GetIterator();
            while (it.Next(true))
                if (it.propertyType == SerializedPropertyType.ObjectReference && it.objectReferenceValue is SkinnedMeshRenderer r)
                    list.Add(r);
            return list;
        }

        private static bool IsEditorOnly(Transform t)
        {
            for (; t != null; t = t.parent)
                if (t.CompareTag("EditorOnly")) return true;
            return false;
        }
    }
}
#endif
