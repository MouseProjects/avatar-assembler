using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Miffin.AvatarAssembler
{
    public class AvatarAssemblerWindow : EditorWindow
    {
        private static readonly AvatarTargets[] AllTargets =
            { AvatarTargets.PcVrchat, AvatarTargets.QuestVrchat, AvatarTargets.Vrm, AvatarTargets.ChilloutVR };

        [SerializeField] private AvatarRecipe recipe;
        [SerializeField] private string search = "";
        [SerializeField] private int kindFilter = -1; // -1 = all
        [SerializeField] private bool onlyForBase;
        [SerializeField] private string selectedPath;
        [SerializeField] private float libraryWidth = 420f;

        private Vector2 _libraryScroll, _recipeScroll;
        private GenerateResult _lastResult;
        private string _lastResultTarget;

        private static readonly string[] KindFilterLabels =
            new[] { "All" }.Concat(Enum.GetNames(typeof(AssetKind))).ToArray();

        [MenuItem("Tools/Avatar Assembler/Open Assembler", priority = 0)]
        public static void Open()
        {
            var w = GetWindow<AvatarAssemblerWindow>();
            w.titleContent = new GUIContent("Avatar Assembler");
            w.minSize = new Vector2(820, 480);
            w.Show();
        }

        [MenuItem("Tools/Avatar Assembler/Preferences", priority = 20)]
        public static void OpenPreferences() => SettingsService.OpenUserPreferences("Preferences/Avatar Assembler");

        private void OnEnable()
        {
            AssetDatabase.importPackageCompleted += OnImportDone;
        }

        private void OnDisable()
        {
            AssetDatabase.importPackageCompleted -= OnImportDone;
        }

        private void OnImportDone(string packageName) => Repaint();

        private void OnGUI()
        {
            DrawToolbar();
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(libraryWidth)))
                    DrawLibrary();
                GUILayout.Box(GUIContent.none, GUILayout.Width(1), GUILayout.ExpandHeight(true));
                using (new EditorGUILayout.VerticalScope())
                    DrawRecipe();
            }
        }

        // ---------------------------------------------------------------- toolbar

        private void DrawToolbar()
        {
            var settings = AssemblerSettings.instance;
            var index = LibraryIndex.Instance;
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("Library: " + settings.libraryRoot, EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();
                var scanned = index.scannedAtUtcTicks == 0
                    ? "never scanned"
                    : $"{index.items.Count} packages, scanned {index.ScannedAt:g}";
                GUILayout.Label(scanned, EditorStyles.miniLabel);
                if (GUILayout.Button("Scan library", EditorStyles.toolbarButton, GUILayout.Width(90)))
                {
                    LibraryScanner.Scan();
                    GUIUtility.ExitGUI();
                }
                if (GUILayout.Button("Settings", EditorStyles.toolbarButton, GUILayout.Width(60)))
                    OpenPreferences();
            }
        }

        // ---------------------------------------------------------------- library pane

        private void DrawLibrary()
        {
            var index = LibraryIndex.Instance;
            EditorGUILayout.LabelField("Library", EditorStyles.boldLabel);
            search = EditorGUILayout.TextField(GUIContent.none, search, EditorStyles.toolbarSearchField);
            using (new EditorGUILayout.HorizontalScope())
            {
                kindFilter = EditorGUILayout.Popup(kindFilter + 1, KindFilterLabels, GUILayout.Width(110)) - 1;
                using (new EditorGUI.DisabledScope(recipe == null || recipe.BaseIds().Count == 0))
                    onlyForBase = GUILayout.Toggle(onlyForBase, "Only items for this base", GUILayout.ExpandWidth(false));
            }

            if (index.items.Count == 0)
            {
                EditorGUILayout.HelpBox("No packages indexed yet. Check the library root in Settings, then press Scan library.",
                    MessageType.Info);
                return;
            }

            var baseIds = recipe != null ? recipe.BaseIds() : new List<string>();
            var items = index.items.Where(i => Matches(i, baseIds)).ToList();

            _libraryScroll = EditorGUILayout.BeginScrollView(_libraryScroll, GUILayout.ExpandHeight(true));
            foreach (var item in items) DrawLibraryRow(item);
            if (items.Count == 0) EditorGUILayout.LabelField("Nothing matches the filter.", EditorStyles.centeredGreyMiniLabel);
            EditorGUILayout.EndScrollView();

            var selected = index.Find(selectedPath);
            if (selected != null) DrawSelectedItem(selected);
        }

        private bool Matches(LibraryItem item, List<string> baseIds)
        {
            if (kindFilter >= 0 && (int)item.kind != kindFilter) return false;
            if (!string.IsNullOrEmpty(search) &&
                item.relativePath.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) return false;
            if (onlyForBase && baseIds.Count > 0 && item.kind != AssetKind.Base &&
                item.bases.Count > 0 && !item.bases.Intersect(baseIds, StringComparer.OrdinalIgnoreCase).Any())
                return false;
            return true;
        }

        private void DrawLibraryRow(LibraryItem item)
        {
            var isSelected = item.relativePath == selectedPath;
            var rect = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight + 2);
            if (isSelected) EditorGUI.DrawRect(rect, new Color(0.24f, 0.48f, 0.9f, 0.35f));

            var kindRect = new Rect(rect.x, rect.y, 80, rect.height);
            var nameRect = new Rect(rect.x + 84, rect.y, rect.width - 84, rect.height);

            EditorGUI.BeginChangeCheck();
            var kind = (AssetKind)EditorGUI.EnumPopup(kindRect, item.kind);
            if (EditorGUI.EndChangeCheck())
            {
                item.kind = kind;
                item.kindSetByUser = true;
                LibraryIndex.Instance.Save();
            }

            var label = item.DisplayName;
            if (item.bases.Count > 0) label += "   [" + string.Join(", ", item.bases) + "]";
            if (item.prefabs.Count > 0) label = "✓ " + label;
            if (GUI.Button(nameRect, new GUIContent(label, item.relativePath), EditorStyles.label))
            {
                selectedPath = item.relativePath;
                GUI.FocusControl(null);
            }
        }

        private void DrawSelectedItem(LibraryItem item)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(item.fileName, EditorStyles.boldLabel);
                EditorGUILayout.LabelField(item.relativePath, EditorStyles.miniLabel);
                EditorGUILayout.LabelField($"{item.sizeBytes / (1024f * 1024f):0.0} MB", EditorStyles.miniLabel);

                EditorGUI.BeginChangeCheck();
                var basesText = EditorGUILayout.DelayedTextField("For bases", string.Join(", ", item.bases));
                if (EditorGUI.EndChangeCheck())
                {
                    item.bases = basesText.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                        .Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
                    item.basesSetByUser = true;
                    LibraryIndex.Instance.Save();
                }

                if (item.IsZip)
                {
                    EditorGUILayout.LabelField(item.innerPackages.Count == 0
                        ? "Zip: no .unitypackage found inside (it may need extracting by hand)."
                        : $"Zip with {item.innerPackages.Count} .unitypackage file(s).", EditorStyles.wordWrappedMiniLabel);
                }

                if (item.prefabs.Count > 0)
                    EditorGUILayout.LabelField($"Imported before. {item.prefabs.Count} prefab(s) known.", EditorStyles.miniLabel);

                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("Import into project"))
                    {
                        PackageImporter.Import(item);
                        GUIUtility.ExitGUI();
                    }
                    using (new EditorGUI.DisabledScope(recipe == null))
                    {
                        if (GUILayout.Button(item.kind == AssetKind.Base ? "Use as base" : "Add to recipe"))
                            AddToRecipe(item);
                    }
                }
                if (recipe == null)
                    EditorGUILayout.LabelField("Create or pick a recipe on the right to add items.", EditorStyles.miniLabel);
            }
        }

        private void AddToRecipe(LibraryItem item)
        {
            Undo.RecordObject(recipe, "Add to recipe");
            var baseIds = recipe.BaseIds();
            RecipePart part;
            if (item.kind == AssetKind.Base)
            {
                part = recipe.data.basePart = new RecipePart { kind = AssetKind.Base, libraryPath = item.relativePath };
                if (string.IsNullOrWhiteSpace(recipe.data.avatarName) || recipe.data.avatarName == "NewAvatar")
                    recipe.data.avatarName = item.bases.FirstOrDefault() ?? item.DisplayName;
                baseIds = item.bases;
            }
            else
            {
                part = new RecipePart { kind = item.kind, libraryPath = item.relativePath, slots = item.partSlots, mode = item.partMode };
                if (part.slots == PartSlot.None && item.kind != AssetKind.Outfit) part.slots = PartSlots.Match(item.DisplayName);
                if (part.slots != PartSlot.None) part.kind = AssetKind.Accessory;
                recipe.data.parts.Add(part);
            }

            var suggestion = PackageImporter.SuggestPrefab(item, baseIds.FirstOrDefault());
            if (suggestion != null)
            {
                part.prefabGuid = suggestion.guid;
                part.prefabPath = suggestion.assetPath;
            }
            EditorUtility.SetDirty(recipe);
        }

        // ---------------------------------------------------------------- recipe pane

        private void DrawRecipe()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("Recipe", EditorStyles.boldLabel, GUILayout.Width(60));
                EditorGUI.BeginChangeCheck();
                recipe = (AvatarRecipe)EditorGUILayout.ObjectField(recipe, typeof(AvatarRecipe), false);
                if (EditorGUI.EndChangeCheck()) { _lastResult = null; }
                if (GUILayout.Button("New", GUILayout.Width(50))) CreateRecipe();
            }

            if (recipe == null)
            {
                EditorGUILayout.HelpBox(
                    "A recipe lists a base body plus the outfits and accessories to put on it, and which platforms to build. " +
                    "Press New to make one.", MessageType.Info);
                return;
            }

            _recipeScroll = EditorGUILayout.BeginScrollView(_recipeScroll);

            EditorGUI.BeginChangeCheck();
            var newName = EditorGUILayout.TextField("Avatar name", recipe.data.avatarName);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(recipe, "Rename avatar");
                recipe.data.avatarName = newName;
                EditorUtility.SetDirty(recipe);
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Base", EditorStyles.boldLabel);
            if (recipe.data.basePart == null) recipe.data.basePart = new RecipePart { kind = AssetKind.Base };
            DrawPart(recipe.data.basePart, true);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Outfits and accessories", EditorStyles.boldLabel);
            RecipePart remove = null;
            foreach (var part in recipe.data.parts)
            {
                if (DrawPart(part, false)) remove = part;
            }
            if (remove != null)
            {
                Undo.RecordObject(recipe, "Remove part");
                recipe.data.parts.Remove(remove);
                EditorUtility.SetDirty(recipe);
            }
            DrawDropArea();

            EditorGUILayout.Space();
            DrawTargets();

            if (_lastResult != null) DrawResult();

            EditorGUILayout.Space();
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Export recipe file…", GUILayout.ExpandWidth(false))) ExportRecipe();
                if (GUILayout.Button("Import recipe file…", GUILayout.ExpandWidth(false))) ImportRecipe();
            }

            EditorGUILayout.EndScrollView();
        }

        /// <summary>Returns true when the remove button was pressed.</summary>
        private bool DrawPart(RecipePart part, bool isBase)
        {
            var removed = false;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (!isBase)
                    {
                        EditorGUI.BeginChangeCheck();
                        var enabled = EditorGUILayout.Toggle(part.enabled, GUILayout.Width(16));
                        var kind = (AssetKind)EditorGUILayout.EnumPopup(part.kind, GUILayout.Width(85));
                        if (EditorGUI.EndChangeCheck())
                        {
                            Undo.RecordObject(recipe, "Edit part");
                            part.enabled = enabled;
                            part.kind = kind;
                            EditorUtility.SetDirty(recipe);
                        }
                    }
                    EditorGUILayout.LabelField(new GUIContent(part.Label, part.libraryPath), EditorStyles.boldLabel);
                    if (!isBase && GUILayout.Button("Remove", GUILayout.Width(65))) removed = true;
                }

                var prefab = part.ResolvePrefab();
                EditorGUI.BeginChangeCheck();
                var picked = (GameObject)EditorGUILayout.ObjectField("Prefab", prefab, typeof(GameObject), false);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(recipe, "Pick prefab");
                    part.SetPrefab(picked);
                    EditorUtility.SetDirty(recipe);
                }

                if (!isBase && part.kind != AssetKind.Outfit)
                {
                    EditorGUI.BeginChangeCheck();
                    var slots = (PartSlot)EditorGUILayout.EnumFlagsField(new GUIContent("Body part", "Which part of the avatar this is, if any"), part.slots);
                    var mode = part.mode;
                    if (slots != PartSlot.None)
                        mode = EditorGUILayout.Popup("With the avatar's own", mode == PartMode.Replace ? 1 : 0,
                            new[] { "Side by side", "Replace it" }) == 1 ? PartMode.Replace
                            : mode == PartMode.Replace ? PartMode.SideBySide : mode;
                    if (EditorGUI.EndChangeCheck())
                    {
                        Undo.RecordObject(recipe, "Edit part");
                        part.slots = slots;
                        part.mode = mode;
                        // Placed as an accessory: it is not an outfit choice, and hair needs no separate handling.
                        if (slots != PartSlot.None) part.kind = AssetKind.Accessory;
                        EditorUtility.SetDirty(recipe);
                    }
                }

                var item = part.LibraryItem;
                if (prefab == null)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.LabelField(
                            string.IsNullOrEmpty(part.prefabGuid) ? "No prefab picked." : "Prefab not in this project yet.",
                            EditorStyles.miniLabel);
                        if (item != null && GUILayout.Button("Import", GUILayout.Width(65)))
                        {
                            PackageImporter.Import(item, string.IsNullOrEmpty(part.innerPackage) ? null : part.innerPackage);
                            if (string.IsNullOrEmpty(part.prefabGuid))
                            {
                                var suggestion = PackageImporter.SuggestPrefab(item, recipe.BaseIds().FirstOrDefault());
                                if (suggestion != null)
                                {
                                    Undo.RecordObject(recipe, "Pick prefab");
                                    part.prefabGuid = suggestion.guid;
                                    part.prefabPath = suggestion.assetPath;
                                    EditorUtility.SetDirty(recipe);
                                }
                            }
                            GUIUtility.ExitGUI();
                        }
                    }
                }

                if (item != null && item.prefabs.Count > 1)
                {
                    var labels = item.prefabs.Select(p => p.assetPath.Replace('/', '∕')).ToArray();
                    var current = item.prefabs.FindIndex(p => p.guid == part.prefabGuid);
                    EditorGUI.BeginChangeCheck();
                    var choice = EditorGUILayout.Popup("Prefabs in package", current, labels);
                    if (EditorGUI.EndChangeCheck() && choice >= 0)
                    {
                        Undo.RecordObject(recipe, "Pick prefab");
                        part.prefabGuid = item.prefabs[choice].guid;
                        part.prefabPath = item.prefabs[choice].assetPath;
                        EditorUtility.SetDirty(recipe);
                    }
                }

                if (!isBase && item != null && item.bases.Count > 0)
                {
                    var baseIds = recipe.BaseIds();
                    if (baseIds.Count > 0 && !item.bases.Intersect(baseIds, StringComparer.OrdinalIgnoreCase).Any())
                        EditorGUILayout.HelpBox(
                            $"Made for {string.Join(", ", item.bases)}, your base is {string.Join(", ", baseIds)}.",
                            MessageType.Warning);
                }
            }
            return removed;
        }

        private void DrawDropArea()
        {
            var rect = GUILayoutUtility.GetRect(0, 36, GUILayout.ExpandWidth(true));
            GUI.Box(rect, "Drop prefabs here to add them, or use Add to recipe in the library", EditorStyles.helpBox);
            var evt = Event.current;
            if (!rect.Contains(evt.mousePosition)) return;
            if (evt.type != EventType.DragUpdated && evt.type != EventType.DragPerform) return;

            var prefabs = DragAndDrop.objectReferences.OfType<GameObject>()
                .Where(g => !string.IsNullOrEmpty(AssetDatabase.GetAssetPath(g))).ToList();
            DragAndDrop.visualMode = prefabs.Count > 0 ? DragAndDropVisualMode.Copy : DragAndDropVisualMode.Rejected;
            if (evt.type == EventType.DragPerform && prefabs.Count > 0)
            {
                DragAndDrop.AcceptDrag();
                Undo.RecordObject(recipe, "Add prefabs");
                foreach (var go in prefabs)
                {
                    var part = new RecipePart { kind = AssetKind.Outfit };
                    part.SetPrefab(go);
                    part.libraryPath = FindLibraryItemForPrefab(part.prefabGuid);
                    if (part.LibraryItem != null) part.kind = part.LibraryItem.kind;
                    recipe.data.parts.Add(part);
                }
                EditorUtility.SetDirty(recipe);
            }
            evt.Use();
        }

        private static string FindLibraryItemForPrefab(string guid)
        {
            return LibraryIndex.Instance.items.FirstOrDefault(i => i.prefabs.Any(p => p.guid == guid))?.relativePath;
        }

        private void DrawTargets()
        {
            EditorGUILayout.LabelField("Targets", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Each ticked target gets its own scene. Only ticked targets are generated.",
                EditorStyles.wordWrappedMiniLabel);

            foreach (var t in AllTargets)
            {
                var impl = TargetRegistry.Get(t);
                string reason = null;
                var available = impl != null && impl.IsAvailable(out reason);
                if (impl == null) reason = TargetRegistry.MissingReason(t);

                using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
                {
                    var on = (recipe.data.targets & t) != 0;
                    EditorGUI.BeginChangeCheck();
                    on = EditorGUILayout.ToggleLeft(TargetLabel(t), on, GUILayout.Width(140));
                    if (EditorGUI.EndChangeCheck())
                    {
                        Undo.RecordObject(recipe, "Toggle target");
                        recipe.data.targets = on ? recipe.data.targets | t : recipe.data.targets & ~t;
                        EditorUtility.SetDirty(recipe);
                    }

                    if (available)
                    {
                        GUILayout.FlexibleSpace();
                        using (new EditorGUI.DisabledScope(!on))
                        {
                            if (GUILayout.Button("Generate", GUILayout.Width(90))) Generate(impl);
                        }
                    }
                    else
                    {
                        EditorGUILayout.LabelField(reason, EditorStyles.wordWrappedMiniLabel);
                    }
                }
            }

            var ready = AllTargets.Where(t => (recipe.data.targets & t) != 0)
                .Select(TargetRegistry.Get)
                .Where(i => i != null && i.IsAvailable(out _)).ToList();
            using (new EditorGUI.DisabledScope(ready.Count < 2))
            {
                if (GUILayout.Button("Generate all ticked targets"))
                {
                    foreach (var impl in ready) RunGenerate(impl);
                    Repaint();
                    GUIUtility.ExitGUI();
                }
            }
        }

        private static string TargetLabel(AvatarTargets t)
        {
            switch (t)
            {
                case AvatarTargets.PcVrchat: return "PC VRChat";
                case AvatarTargets.QuestVrchat: return "Quest / Android VRChat";
                case AvatarTargets.Vrm: return "VRM";
                case AvatarTargets.ChilloutVR: return "ChilloutVR";
                default: return t.ToString();
            }
        }

        private void Generate(IAvatarTarget target)
        {
            RunGenerate(target);
            Repaint();
            GUIUtility.ExitGUI();
        }

        private void RunGenerate(IAvatarTarget target)
        {
            AssetDatabase.SaveAssets();
            try
            {
                _lastResult = target.Generate(recipe);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                _lastResult = new GenerateResult();
                _lastResult.Add(CheckSeverity.Error, "Generate failed: " + e.Message);
            }
            _lastResultTarget = target.DisplayName;
        }

        private void DrawResult()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField($"Last result: {_lastResultTarget}", EditorStyles.boldLabel);
            foreach (var c in _lastResult.checks)
            {
                var type = c.severity == CheckSeverity.Error ? MessageType.Error
                    : c.severity == CheckSeverity.Warning ? MessageType.Warning
                    : c.severity == CheckSeverity.Info ? MessageType.Info
                    : MessageType.None;
                if (type == MessageType.None) EditorGUILayout.LabelField("✓ " + c.message, EditorStyles.wordWrappedLabel);
                else EditorGUILayout.HelpBox(c.message, type);
            }
            if (!string.IsNullOrEmpty(_lastResult.scenePath) && GUILayout.Button("Ping scene", GUILayout.ExpandWidth(false)))
                EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<SceneAsset>(_lastResult.scenePath));
        }

        // ---------------------------------------------------------------- recipe files

        private void CreateRecipe()
        {
            var folder = AssemblerSettings.instance.outputFolder.TrimEnd('/');
            TargetSceneUtility.EnsureFolder(folder);
            var path = EditorUtility.SaveFilePanelInProject("New avatar recipe", "NewAvatar", "asset",
                "Pick where to save the recipe. Generated scenes go next to it.", folder);
            if (string.IsNullOrEmpty(path)) return;

            var asset = CreateInstance<AvatarRecipe>();
            asset.data.avatarName = Path.GetFileNameWithoutExtension(path);
            AssetDatabase.CreateAsset(asset, path);
            AssetDatabase.SaveAssets();
            recipe = asset;
            _lastResult = null;
        }

        private void ExportRecipe()
        {
            var path = EditorUtility.SaveFilePanel("Export recipe", "", recipe.AvatarName + ".avatarrecipe.json", "json");
            if (string.IsNullOrEmpty(path)) return;
            File.WriteAllText(path, recipe.ToJson());
            EditorUtility.RevealInFinder(path);
        }

        private void ImportRecipe()
        {
            var path = EditorUtility.OpenFilePanel("Import recipe", "", "json");
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                Undo.RecordObject(recipe, "Import recipe");
                recipe.LoadJson(File.ReadAllText(path));
                EditorUtility.SetDirty(recipe);
                AssetDatabase.SaveAssets();
            }
            catch (Exception e)
            {
                EditorUtility.DisplayDialog("Avatar Assembler", "Could not read the recipe file:\n" + e.Message, "OK");
            }
        }
    }
}
