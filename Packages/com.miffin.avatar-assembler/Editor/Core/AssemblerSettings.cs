using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace Miffin.AvatarAssembler
{
    [Serializable]
    public class KnownBase
    {
        public string id;
        [Tooltip("Comma separated names used to recognise this base in file and folder names.")]
        public string aliases;

        public KnownBase() { }

        public KnownBase(string id, string aliases)
        {
            this.id = id;
            this.aliases = aliases;
        }

        public IEnumerable<string> AllNames()
        {
            if (!string.IsNullOrWhiteSpace(id)) yield return id.Trim();
            if (string.IsNullOrWhiteSpace(aliases)) yield break;
            foreach (var a in aliases.Split(new[] { ',', '、' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var t = a.Trim();
                if (t.Length > 0) yield return t;
            }
        }
    }

    /// <summary>
    /// Per-user settings, stored in the Unity preferences folder so every Unity project on this
    /// machine (the VRChat one and the ChilloutVR one) shares the same library location.
    /// </summary>
    [FilePath("AvatarAssembler/Settings.asset", FilePathAttribute.Location.PreferencesFolder)]
    public class AssemblerSettings : ScriptableSingleton<AssemblerSettings>
    {
        public const string DefaultLibraryRoot = @"\\192.168.50.240\vrchat";

        [Tooltip("Folder or network share that holds your downloaded Booth packages.")]
        public string libraryRoot = DefaultLibraryRoot;

        [Tooltip("Project folder where recipes and generated scenes are written.")]
        public string outputFolder = "Assets/Avatars";

        [Tooltip("Also look inside .zip files for .unitypackage files while scanning.")]
        public bool scanInsideZips = true;

        public List<KnownBase> knownBases = DefaultBases();

        [Tooltip("What the PC VRChat target does with materials whose shader is missing, or with all materials.")]
        public PcShaderMode pcShaderMode = PcShaderMode.PoiyomiForMissing;

        [Tooltip("Build an Outfits menu: the base's own clothes and each outfit, one at a time, switched in game.")]
        public bool outfitMenu = true;

        [Tooltip("Add AAO Trace And Optimize to the avatar (needs AAO Avatar Optimizer in the project).")]
        public bool autoOptimize = true;

        [Tooltip("Set up the VRChat SDK's built-in face and eye tracking on the avatar descriptor: picks the face mesh and fills the tracking keys from its blendshapes.")]
        public bool faceTracking;

        [Tooltip("Set up Marshmallow PB chest physics in PC VRChat scenes (needs your own copy of Marshmallow PB imported in the project).")]
        public bool marshmallow;

        [Tooltip("The project's one toon shader (poiyomi or liltoon), set by Mouseembler. Empty: Poiyomi for missing shaders.")]
        public string projectShader = "";

        [Tooltip("The look put on each scene's material copies, set by Mouseembler (see ShaderPresets). Empty or original: as the creators made them.")]
        public string shaderPreset = "";

        [Tooltip("Reduce polygons at upload with Meshia to this many triangles on PC (0 = off). 70,000 is the PC Good limit.")]
        public int pcTriangleTarget = 70000;

        public static string DataFolder
        {
            get
            {
                var dir = Path.Combine(InternalEditorUtility.unityPreferencesFolder, "AvatarAssembler");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public void SaveSettings()
        {
            Save(true);
        }

        public static List<KnownBase> DefaultBases()
        {
            return new List<KnownBase>
            {
                new KnownBase("Manuka", "マヌカ"),
                new KnownBase("Kikyo", "桔梗"),
                new KnownBase("Karin", "カリン"),
                new KnownBase("Rusk", "ラスク"),
                new KnownBase("Moe", "萌"),
                new KnownBase("Shinano", "しなの"),
                new KnownBase("Selestia", "セレスティア"),
                new KnownBase("Mizuki", "瑞希"),
                new KnownBase("Lime", "ライム"),
                new KnownBase("Sio", "しお"),
                new KnownBase("Chiffon", "シフォン"),
                new KnownBase("Lasyusha", "ラシューシャ"),
                new KnownBase("Grus", "グルス"),
                new KnownBase("Kipfel", "キプフェル"),
                new KnownBase("Mamehinata", "まめひなた"),
                new KnownBase("Rurune", "ルルネ"),
                new KnownBase("Hakka", "薄荷"),
                new KnownBase("Maya", "舞夜"),
                new KnownBase("Airi", "愛莉"),
                new KnownBase("Milltina", "ミルティナ"),
                new KnownBase("Sophina", "ソフィナ"),
                new KnownBase("Kaguya", "かぐや"),
                new KnownBase("Chocolat", "ショコラ"),
            };
        }
    }

    internal static class AssemblerSettingsProvider
    {
        [SettingsProvider]
        public static SettingsProvider Create()
        {
            return new SettingsProvider("Preferences/Avatar Assembler", SettingsScope.User)
            {
                label = "Avatar Assembler",
                guiHandler = _ => DrawGui(),
                keywords = new HashSet<string> { "avatar", "booth", "library", "vrchat", "chilloutvr" },
            };
        }

        private static SerializedObject _so;

        internal static void DrawGui()
        {
            var settings = AssemblerSettings.instance;
            if (_so == null || _so.targetObject != settings) _so = new SerializedObject(settings);
            _so.Update();

            EditorGUILayout.LabelField("Asset library", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PropertyField(_so.FindProperty("libraryRoot"), new GUIContent("Library root"));
                if (GUILayout.Button("Browse", GUILayout.Width(70)))
                {
                    var picked = EditorUtility.OpenFolderPanel("Asset library root", settings.libraryRoot, "");
                    if (!string.IsNullOrEmpty(picked)) _so.FindProperty("libraryRoot").stringValue = picked;
                }
            }
            if (GUILayout.Button("Reset to " + AssemblerSettings.DefaultLibraryRoot, GUILayout.ExpandWidth(false)))
                _so.FindProperty("libraryRoot").stringValue = AssemblerSettings.DefaultLibraryRoot;
            EditorGUILayout.PropertyField(_so.FindProperty("scanInsideZips"));

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Output", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(_so.FindProperty("outputFolder"));
            EditorGUILayout.PropertyField(_so.FindProperty("pcShaderMode"), new GUIContent("PC shaders"));
            EditorGUILayout.PropertyField(_so.FindProperty("outfitMenu"), new GUIContent("Outfit menu"));
            EditorGUILayout.PropertyField(_so.FindProperty("autoOptimize"), new GUIContent("Optimise with AAO"));
            EditorGUILayout.PropertyField(_so.FindProperty("faceTracking"), new GUIContent("Face and eye tracking"));
            EditorGUILayout.PropertyField(_so.FindProperty("marshmallow"), new GUIContent("Marshmallow chest physics"));
            EditorGUILayout.PropertyField(_so.FindProperty("pcTriangleTarget"), new GUIContent("PC triangle target"));

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Base bodies used for type guessing", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(_so.FindProperty("knownBases"), true);
            if (GUILayout.Button("Restore default base list", GUILayout.ExpandWidth(false)))
            {
                Undo.RecordObject(settings, "Restore bases");
                settings.knownBases = AssemblerSettings.DefaultBases();
                _so.Update();
            }

            if (_so.ApplyModifiedProperties()) settings.SaveSettings();

            EditorGUILayout.Space();
            EditorGUILayout.HelpBox("Settings are stored per user in " + AssemblerSettings.DataFolder +
                                    ", so all your Unity projects share the same library.", MessageType.None);
        }
    }
}
