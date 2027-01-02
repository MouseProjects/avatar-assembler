using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Miffin.AvatarAssembler
{
    /// <summary>
    /// The automatic pipeline the launcher runs, in two Unity batch runs (scripts in the imported packages
    /// have to compile in between):
    ///   1. ImportStage:   scan the avatar folder, import shaders, the newest base and everything made for it.
    ///   2. GenerateStage: one recipe per base, one scene per performance rank, each measured and reported.
    /// Settings come from &lt;project&gt;/AvatarAssembler/autobuild.json, written by the launcher.
    /// </summary>
    public static class AutoBuild
    {
        [Serializable]
        public class Config
        {
            public string assetsFolder;
            public List<string> shaderPaths = new List<string>();
            public List<string> ranks = new List<string> { "Excellent", "Good", "Medium", "Poor", "Full" };
            public string openRank = "Good";
            /// <summary>Package (path or file name) of the outfit worn in the Excellent and Good scenes.</summary>
            public string rankOutfit;
            /// <summary>Make a full set of rank scenes for every outfit, each outfit in its own folder.</summary>
            public bool allOutfits;
            /// <summary>2 or 3 outfits (paths or file names) put on one avatar together, on menu toggles.</summary>
            public List<string> comboOutfits = new List<string>();
            /// <summary>The rank the combined avatar aims for. It may land lower; the report says what it got.</summary>
            public string comboRank = "Good";
            /// <summary>The project's one toon shader: "poiyomi" or "liltoon" ("" = keep the old behaviour).</summary>
            public string shaderFamily = "";
            /// <summary>The look to put on each scene's material copies (a key of ShaderPresets; "" or "original" = none).</summary>
            public string shaderPreset = "";
            /// <summary>A shader family to delete from the project before importing (when the shader is switched).</summary>
            public string removeShaderFamily = "";
            /// <summary>Main textures at most 1024, normal maps, masks and other textures at most 256.</summary>
            public bool textureLimits = true;
            /// <summary>Set up the SDK's built-in face and eye tracking.</summary>
            public bool faceTracking;
            /// <summary>
            /// VRM exports, one .vrm per look (the base's own clothes and each outfit) for each app listed:
            /// "vseeface" (VRM 0.x), "companion" (the AI companion app), "vrm0", "vrm1". Empty = no VRM.
            /// </summary>
            public List<string> vrmApps = new List<string>();
            /// <summary>VRM version for the AI companion app: "1.0" (default) or "0.x".</summary>
            public string vrmCompanionVersion = "1.0";
            /// <summary>Author name written into the VRM files.</summary>
            public string vrmAuthor = "";
            /// <summary>
            /// The person's own Marshmallow PB packages (chest physics), main package first, then the avatar
            /// preset packs. Empty = the tick box is off, and the avatar keeps its own chest PhysBones.
            /// </summary>
            public List<string> marshmallowPackages = new List<string>();
            /// <summary>blender.exe that reduces the ranked scenes' triangles. Empty = Meshia does it in Unity.</summary>
            public string blenderPath = "";
            /// <summary>Ears, tails and other add-ons picked in Mouseembler, from the avatar folder or any other folder.</summary>
            public List<ExtraPart> extraParts = new List<ExtraPart>();
        }

        [Serializable]
        public class ExtraPart
        {
            /// <summary>Full path of the package. It may be in any folder.</summary>
            public string path;
            /// <summary>"ears", "tail", "ears,tail", "hair", "horns", "wings", or "" for any other accessory.</summary>
            public string slots = "";
            /// <summary>"add" (side by side), "replace", "full" (Full scene toggle) or "skip".</summary>
            public string mode = "add";
        }

        [Serializable]
        public class PlannedAvatar
        {
            public string baseId;
            public string baseItem;
            public List<string> parts = new List<string>();
        }

        [Serializable]
        public class Plan
        {
            public List<PlannedAvatar> avatars = new List<PlannedAvatar>();
            /// <summary>Extra parts that go on no avatar, each with the reason, for the report.</summary>
            public List<string> leftOut = new List<string>();
        }

        private static string Dir => Path.Combine(Directory.GetParent(Application.dataPath).FullName, "AvatarAssembler");
        private static string ConfigPath => Path.Combine(Dir, "autobuild.json");
        private static string PlanPath => Path.Combine(Dir, "plan.json");
        public static string ReportPath => Path.Combine(Dir, "report.txt");

        private static void Log(string message) => Debug.Log("[Avatar Assembler] " + message);

        // ------------------------------------------------------------------ stage 1

        /// <summary>
        /// Run without -quit: the packages are imported one after another as the editor ticks, surviving the
        /// script reloads they cause, and Unity exits by itself when the last one is in.
        /// </summary>
        public static void ImportStage() => ImportStage(false);

        /// <summary>
        /// The import stage for Unity's command line tool, which closes Unity as soon as the called method returns.
        /// Plans, then imports inside the call. A package with scripts ends the run, because scripts load only when
        /// Unity starts again; ImportStageNextRun then carries on. Done when import-queue.json is gone.
        /// </summary>
        public static void ImportStageInRuns() => ImportStage(true);

        public static void ImportStageNextRun()
        {
            try { ImportQueue.ImportInCall(); }
            catch (Exception e) { Debug.LogException(e); Fail(e.Message); }
        }

        private static void ImportStage(bool inRuns)
        {
            try
            {
                var config = LoadConfig();
                LibraryIndex.UseProjectLocalIndex();
                var index = LibraryScanner.Scan(config.assetsFolder);
                if (index == null) { Fail("Could not scan " + config.assetsFolder); return; }
                Log($"Found {index.items.Count} packages in {config.assetsFolder}");

                var queue = new ImportQueue();
                var plan = new Plan();
                var picked = RegisterExtraParts(config, index, plan.leftOut);

                if (!string.IsNullOrEmpty(config.removeShaderFamily))
                {
                    var removed = ProjectShader.RemoveFamily(config.removeShaderFamily);
                    ImportQueue.ForgetImported(n => ProjectShader.FamilyOf(n) == config.removeShaderFamily);
                    Log(removed.Count == 0
                        ? $"Old shader ({config.removeShaderFamily}): no folder of it under Assets to remove."
                        : $"Removed the old shader ({config.removeShaderFamily}): {string.Join(", ", removed)}");
                }

                // Shaders the user pointed at come first, so materials find them when the avatar imports.
                var userShaders = ShaderPackages(config.shaderPaths).ToList();
                foreach (var pkg in userShaders) queue.Add(pkg, "shader " + Path.GetFileName(pkg));
                var families = new HashSet<string>(userShaders.Select(ShaderFamily).Where(f => f != null));

                var items = Deduplicate(index.items);
                var byBase = items.Where(i => i.kind == AssetKind.Base)
                    .GroupBy(b => b.bases.FirstOrDefault() ?? b.DisplayName, StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.OrderByDescending(VersionOf).ThenByDescending(i => i.lastWriteUtcTicks).First())
                    .ToList();
                if (byBase.Count == 0) { Fail("No base avatar package was recognised in " + config.assetsFolder); return; }

                foreach (var shader in items.Where(i => i.kind == AssetKind.Shader))
                {
                    // One shader per project: the one picked in Mouseembler. Materials are converted to it later.
                    if (!string.IsNullOrEmpty(config.shaderFamily))
                    {
                        Log($"Skipping {shader.fileName}: this project uses {config.shaderFamily} only; its materials are converted.");
                        continue;
                    }
                    var family = ShaderFamily(shader.fileName);
                    if (family != null && families.Contains(family))
                    {
                        Log($"Skipping {shader.fileName}: you gave a {family} shader already.");
                        continue;
                    }
                    PackageImporter.Prepare(shader, null, out var pkgs);
                    foreach (var p in pkgs) queue.Add(p, "shader " + shader.fileName);
                    if (family != null) families.Add(family);
                }

                var mainAvatars = PartAssignment.Main(byBase);
                var withoutPrefab = new HashSet<LibraryItem>();
                foreach (var b in byBase)
                {
                    var id = PartAssignment.IdOf(b);
                    var planned = new PlannedAvatar { baseId = id, baseItem = b.relativePath };
                    Log($"Base {id}: {b.relativePath}");
                    PackageImporter.Prepare(b, InnerFor(b, id), out var basePkgs);
                    foreach (var p in basePkgs) queue.Add(p, "base " + b.fileName);

                    var parts = new List<(LibraryItem item, List<string> packages)>();
                    var noPrefab = new List<LibraryItem>();
                    // Hair packages come in only when picked under Extra parts, where they can replace the base's own.
                    foreach (var part in items.Where(i => (i.kind == AssetKind.Outfit || i.kind == AssetKind.Accessory) && i.partMode != PartMode.Skip))
                    {
                        if (!PartAssignment.GoesOn(part, id, mainAvatars, picked.Contains(part))) continue;
                        var prefabs = PackageImporter.Prepare(part, InnerFor(part, id), out var partPkgs);
                        if (prefabs.Count == 0) { Log($"  skipped {part.relativePath}: no prefab inside"); noPrefab.Add(part); withoutPrefab.Add(part); continue; }
                        parts.Add((part, partPkgs));
                        planned.parts.Add(part.relativePath);
                    }

                    var materials = new MaterialPackages(id, items, noPrefab, basePkgs, config.shaderFamily, Log);
                    foreach (var (part, partPkgs) in parts)
                    {
                        Log($"  {part.kind}: {part.relativePath}");
                        // Before the part itself, so its models find their materials when they are imported.
                        foreach (var p in materials.For(part, partPkgs)) queue.Add(p, "materials " + Path.GetFileName(p) + " for " + part.fileName);
                        foreach (var p in partPkgs) queue.Add(p, part.kind.ToString().ToLowerInvariant() + " " + part.fileName);
                    }
                    plan.avatars.Add(planned);
                }

                foreach (var part in picked.Where(p => items.Contains(p) && !plan.avatars.Any(a => a.parts.Contains(p.relativePath))))
                    plan.leftOut.Add($"{part.fileName}: " + (withoutPrefab.Contains(part) ? "no prefab or model found inside"
                        : $"made for {string.Join(", ", part.bases)}, and this build has {string.Join(", ", mainAvatars)}"));
                foreach (var l in plan.leftOut) Log("WARNING: extra part left out: " + l);

                if (config.marshmallowPackages != null && config.marshmallowPackages.Count > 0)
                {
                    PrepareMarshmallow(config.marshmallowPackages);
                    foreach (var pkg in config.marshmallowPackages) queue.Add(pkg, "Marshmallow PB " + Path.GetFileName(pkg));
                }

                File.WriteAllText(PlanPath, JsonUtility.ToJson(plan, true));
                Log($"Planned {plan.avatars.Count} avatar(s), {plan.avatars.Sum(a => a.parts.Count)} part(s); importing {queue.packages.Count} package(s).");
                var skipped = queue.DropAlreadyImported();
                if (skipped > 0) Log($"{skipped} package(s) were already imported into this project earlier; skipping them.");
                queue.inRuns = inRuns;
                queue.Save();
                if (inRuns) ImportQueue.ImportInCall();
                else ImportQueue.Resume();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Fail(e.Message);
            }
        }

        /// <summary>
        /// Puts the picked add-ons in the index with the person's choice on each. The index is saved with the choices, so the generate stage reads them from there.
        /// </summary>
        /// <returns>The picked parts that are to be used (not the skipped ones).</returns>
        private static HashSet<LibraryItem> RegisterExtraParts(Config config, LibraryIndex index, List<string> leftOut)
        {
            var picked = new HashSet<LibraryItem>();
            foreach (var i in index.items) { i.partMode = PartMode.FullOnly; i.partSlots = PartSlot.None; }
            // Parts from other folders that are no longer picked.
            index.items.RemoveAll(i => !string.IsNullOrEmpty(i.absolutePath));
            foreach (var extra in config.extraParts ?? new List<ExtraPart>())
            {
                var item = LibraryScanner.AddExternal(index, extra.path);
                if (item == null) { leftOut.Add(extra.path + ": file not found"); continue; }
                item.partSlots = PartSlots.Parse(extra.slots);
                switch ((extra.mode ?? "").ToLowerInvariant())
                {
                    case "skip": item.partMode = PartMode.Skip; continue;
                    case "replace": item.partMode = item.partSlots == PartSlot.None ? PartMode.SideBySide : PartMode.Replace; break;
                    case "full": item.partMode = PartMode.FullOnly; break;
                    default: item.partMode = PartMode.SideBySide; break;
                }
                item.kind = AssetKind.Accessory;
                picked.Add(item);
                Log($"Extra part: {item.fileName} ({PartSlots.Label(item.partSlots)}, " +
                    (item.partMode == PartMode.Replace ? "replaces the avatar's own)" : item.partMode == PartMode.FullOnly ? "Full scene only)" : "side by side)"));
            }
            RegisterMaterialNeighbours(index);
            LibraryIndex.Replace(index);
            return picked;
        }

        /// <summary>
        /// The other packages in the folder of a part picked from outside the avatar folder may hold its materials. They
        /// are listed as textures, so they are never worn and are imported only when the part points to something in them.
        /// </summary>
        private static void RegisterMaterialNeighbours(LibraryIndex index)
        {
            var picked = index.items.Where(i => !string.IsNullOrEmpty(i.absolutePath) && i.partMode != PartMode.Skip).ToList();
            var folders = picked.Select(i => Path.GetDirectoryName(i.absolutePath)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var folder in folders)
            {
                string[] files;
                try { files = Directory.GetFiles(folder); }
                catch (Exception e) { Log($"Could not look for materials in {folder}: {e.Message}"); continue; }
                foreach (var file in files)
                {
                    var ext = Path.GetExtension(file).ToLowerInvariant();
                    if (ext != ".unitypackage" && ext != ".zip") continue;
                    var item = LibraryScanner.AddExternal(index, file);
                    if (item == null || string.IsNullOrEmpty(item.absolutePath) || picked.Contains(item)) continue;
                    item.kind = AssetKind.Texture;
                    item.partMode = PartMode.FullOnly;
                }
            }
        }

        /// <summary>
        /// Its author asks to remove the old folder before importing another version. The old one is moved out of
        /// Assets rather than deleted, because physics presets saved by hand live inside it.
        /// </summary>
        private static void PrepareMarshmallow(List<string> packages)
        {
            var installed = Directory.Exists(Path.Combine(Application.dataPath, "marshmallow_PB"));
            if (installed && ImportQueue.WasImported(packages[0])) return;
            var names = new HashSet<string>(packages.Select(Path.GetFileName), StringComparer.OrdinalIgnoreCase);
            ImportQueue.ForgetImported(names.Contains);
            if (!installed) return;
            var backup = Path.Combine(Dir, "marshmallow_PB_old_" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(Dir);
            FileUtil.MoveFileOrDirectory("Assets/marshmallow_PB", backup);
            FileUtil.DeleteFileOrDirectory("Assets/marshmallow_PB.meta");
            AssetDatabase.Refresh();
            Log($"Marshmallow PB: another version is being imported; the old folder was moved to {backup}.");
        }

        [Serializable]
        private class ImportQueue
        {
            public List<string> packages = new List<string>();
            public List<string> labels = new List<string>();
            public int next;
            public bool currentDone = true;
            /// <summary>Failed tries of the current package; a network drive sometimes refuses a file copy once.</summary>
            public int retries;
            private const int MaxRetries = 2;
            /// <summary>Imported by ImportInCall, so nothing may carry on by itself after a script reload.</summary>
            public bool inRuns;
            /// <summary>The last package brought scripts that were not loaded yet when its other files came in.</summary>
            public bool scriptsCameIn;

            private static string QueuePath => Path.Combine(Dir, "import-queue.json");
            private static bool _hooked;

            public void Add(string path, string label)
            {
                if (packages.Contains(path)) return;
                packages.Add(path);
                labels.Add(label);
            }

            public void Save() => File.WriteAllText(QueuePath, JsonUtility.ToJson(this, true));

            // Packages already imported into this project (file name and size), so rebuilding an existing project
            // with other options does not import everything again.
            [Serializable] private class ImportedList { public List<string> keys = new List<string>(); }
            private static string ImportedPath => Path.Combine(Dir, "imported.json");
            private static string Key(string path) { try { return Path.GetFileName(path) + "|" + new FileInfo(path).Length; } catch { return path; } }
            private static ImportedList LoadImported() =>
                File.Exists(ImportedPath) ? JsonUtility.FromJson<ImportedList>(File.ReadAllText(ImportedPath)) ?? new ImportedList() : new ImportedList();

            public int DropAlreadyImported()
            {
                var done = new HashSet<string>(LoadImported().keys);
                var dropped = 0;
                for (var i = packages.Count - 1; i >= 0; i--)
                {
                    if (!done.Contains(Key(packages[i]))) continue;
                    packages.RemoveAt(i); labels.RemoveAt(i); dropped++;
                }
                return dropped;
            }

            public static bool WasImported(string path) => LoadImported().keys.Contains(Key(path));

            /// <summary>Forgets imported packages whose file name matches, so they are imported again if picked later.</summary>
            public static void ForgetImported(Func<string, bool> match)
            {
                if (!File.Exists(ImportedPath)) return;
                var list = LoadImported();
                list.keys.RemoveAll(k => match(k.Split('|')[0]));
                File.WriteAllText(ImportedPath, JsonUtility.ToJson(list, true));
            }

            private static void MarkImported(string path)
            {
                var list = LoadImported();
                var key = Key(path);
                if (!list.keys.Contains(key)) list.keys.Add(key);
                File.WriteAllText(ImportedPath, JsonUtility.ToJson(list, true));
            }

            private static ImportQueue Load() =>
                File.Exists(QueuePath) ? JsonUtility.FromJson<ImportQueue>(File.ReadAllText(QueuePath)) : null;

            /// <summary>Called at start and after every script reload while a queue file exists.</summary>
            public static void Resume()
            {
                var q = Load();
                if (q == null) return;
                if (!_hooked)
                {
                    _hooked = true;
                    AssetDatabase.importPackageCompleted += _ => Advance(true);
                    AssetDatabase.importPackageFailed += (name, error) => { Log($"Import failed: {name}: {error}"); Advance(false); };
                    AssetDatabase.importPackageCancelled += _ => Advance(false);
                }
                // A reload can land between an import finishing and its event; importing again is harmless.
                if (!q.currentDone) q.next = Math.Max(0, q.next - 1);
                q.currentDone = true;
                q.Save();
                EditorApplication.delayCall += StartNext;
            }

            private static void Advance(bool ok)
            {
                var q = Load();
                if (q == null) return;
                if (ok && q.next > 0 && q.next <= q.packages.Count) MarkImported(q.packages[q.next - 1]);
                if (ok) q.retries = 0;
                else if (q.next > 0 && q.retries < MaxRetries)
                {
                    // Import the same package again: Unity skips files that are already there and copies the missing ones.
                    q.retries++;
                    q.next--;
                    Log($"Trying {q.labels[q.next]} again ({q.retries} of {MaxRetries}).");
                }
                else q.retries = 0;
                q.currentDone = true;
                q.Save();
                EditorApplication.delayCall += StartNext;
            }

            private static void StartNext()
            {
                var q = Load();
                if (q == null || !q.currentDone) return;
                if (q.next >= q.packages.Count)
                {
                    File.Delete(QueuePath);
                    AssetDatabase.SaveAssets();
                    Log("Import stage done.");
                    if (Application.isBatchMode) EditorApplication.Exit(0);
                    return;
                }
                var i = q.next++;
                q.currentDone = false;
                q.Save();
                Log($"Importing {i + 1}/{q.packages.Count}: {q.labels[i]}");
                AssetDatabase.ImportPackage(q.packages[i], false);
            }

            [InitializeOnLoadMethod]
            private static void AfterReload()
            {
                if (Application.isBatchMode && File.Exists(QueuePath) && Load()?.inRuns != true) EditorApplication.delayCall += Resume;
            }

            /// <summary>Imports packages until the queue is empty or one with scripts came in, all before returning.</summary>
            public static void ImportInCall()
            {
                // AssetDatabase.ImportPackage only queues the package for a later editor update, which never comes here.
                var import = typeof(AssetDatabase).GetMethod("ImportPackageImmediately",
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                if (import == null) { Fail("This Unity version cannot import packages within one call."); return; }
                var q = Load();
                if (q == null) { Log("Import stage done."); return; }
                if (q.scriptsCameIn)
                {
                    ReimportAfterScripts(q.packages[q.next - 1]);
                    q.scriptsCameIn = false;
                    q.Save();
                }
                while (q.next < q.packages.Count)
                {
                    var package = q.packages[q.next];
                    Log($"Importing {q.next + 1}/{q.packages.Count}: {q.labels[q.next]}");
                    bool ok;
                    try { ok = (bool)import.Invoke(null, new object[] { package }); }
                    catch (System.Reflection.TargetInvocationException e) { Debug.LogException(e.InnerException); ok = false; }
                    // Unity also reports success for a package it could not make sense of and took nothing from.
                    var assets = ok ? UnityPackageReader.ReadAssets(package) : new List<UnityPackageReader.Entry>();
                    if (ok && assets.Count > 0 && !assets.Any(a => File.Exists(AssetDatabase.GUIDToAssetPath(a.guid))))
                    {
                        Log($"Nothing from {q.labels[q.next]} arrived in the project.");
                        ok = false;
                    }
                    if (!ok && q.retries < MaxRetries)
                    {
                        q.retries++;
                        Log($"Trying {q.labels[q.next]} again ({q.retries} of {MaxRetries}).");
                        continue;
                    }
                    if (ok) MarkImported(package);
                    else Log($"Import failed: {q.labels[q.next]}");
                    q.retries = 0;
                    q.next++;
                    q.scriptsCameIn = ok && assets.Any(a => IsScript(a.assetPath));
                    q.Save();
                    if (!q.scriptsCameIn) continue;
                    AssetDatabase.SaveAssets();
                    Log("This package has scripts; Unity starts again to load them.");
                    return;
                }
                File.Delete(QueuePath);
                AssetDatabase.SaveAssets();
                Log("Import stage done.");
            }

            private static bool IsScript(string path) =>
                new[] { ".cs", ".dll", ".asmdef", ".asmref" }.Contains(Path.GetExtension(path).ToLowerInvariant());

            /// <summary>Prefabs and assets read before their own scripts were loaded are read again.</summary>
            private static void ReimportAfterScripts(string package)
            {
                var types = new[] { ".prefab", ".asset", ".controller", ".overridecontroller", ".unity", ".mat" };
                AssetDatabase.StartAssetEditing();
                try
                {
                    foreach (var a in UnityPackageReader.ReadAssets(package))
                    {
                        if (!types.Contains(Path.GetExtension(a.assetPath).ToLowerInvariant())) continue;
                        // By GUID: an asset that was already in the project under another path keeps that path.
                        var path = AssetDatabase.GUIDToAssetPath(a.guid);
                        if (!string.IsNullOrEmpty(path) && File.Exists(path)) AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                    }
                }
                finally { AssetDatabase.StopAssetEditing(); }
            }
        }

        // ------------------------------------------------------------------ stage 2

        public static void GenerateStage()
        {
            try
            {
                var config = LoadConfig();
                LibraryIndex.UseProjectLocalIndex();
                AssemblerSettings.instance.faceTracking = config.faceTracking;
                AssemblerSettings.instance.marshmallow = config.marshmallowPackages != null && config.marshmallowPackages.Count > 0;
                AssemblerSettings.instance.projectShader = config.shaderFamily ?? "";
                AssemblerSettings.instance.shaderPreset = config.shaderPreset ?? "";
                BlenderOptimizer.BlenderPath = config.blenderPath ?? "";
                SetupVrchatLayers();
                if (!string.IsNullOrEmpty(config.shaderFamily))
                {
                    ProjectShader.ConvertAll(out var converted);
                    Log(converted);
                }
                if (config.textureLimits) Log(TextureLimits.Apply());
                var plan = JsonUtility.FromJson<Plan>(File.ReadAllText(PlanPath));
                var target = TargetRegistry.Get(AvatarTargets.PcVrchat);
                if (target == null) { Fail("The VRChat Avatars SDK is missing from the project."); return; }

                var report = new StringBuilder();
                var problems = new List<string>();
                string openScene = null;
                var openSceneIsRank = false;
                var scenes = 0;
                foreach (var l in plan.leftOut) report.AppendLine("WARNING: extra part left out: " + l + ".");
                MoveAddOnsToAvatars(plan, report);
                foreach (var planned in plan.avatars)
                {
                    var recipe = CreateRecipe(planned, report);
                    if (recipe == null) continue;
                    report.AppendLine($"== {recipe.AvatarName} (PC VRChat) ==");

                    // A build is a list of (outfit, rank) scenes. Normally: every rank once, in the recipe folder.
                    // "All outfits": a full set of ranks for each outfit, in <avatar>/<outfit>/<platform>/, plus one
                    // Full scene with every outfit on toggles in <avatar>/All Outfits/<platform>/.
                    var outfits = recipe.data.parts.Where(p => p.kind == AssetKind.Outfit).ToList();
                    var variants = new List<(RecipePart outfit, string rankName, string folder, List<RecipePart> combo)>();
                    var avatarFolder = TargetSceneUtility.RecipeFolder(recipe);
                    if (config.allOutfits && outfits.Count > 0)
                    {
                        foreach (var o in outfits)
                            foreach (var r in config.ranks)
                                variants.Add((o, r, $"{avatarFolder}/{TargetSceneUtility.SafeName(o.Label)}/{target.SceneSuffix}", null));
                        if (outfits.Count > 1 && config.ranks.Any(r => string.Equals(r, "Full", StringComparison.OrdinalIgnoreCase)))
                            variants.Add((null, "Full", $"{avatarFolder}/All Outfits/{target.SceneSuffix}", null));
                    }
                    else
                    {
                        foreach (var r in config.ranks) variants.Add((null, r, null, null));
                    }

                    // Combined outfits: 2 or 3 chosen outfits on one avatar (switched in the menu), aimed at the chosen rank.
                    var combo = (config.comboOutfits ?? new List<string>())
                        .Select(c => outfits.FirstOrDefault(p => SamePackage(p.libraryPath, c)))
                        .Where(p => p != null).Distinct().ToList();
                    if (combo.Count >= 2)
                    {
                        // One combined scene for each ticked rank.
                        var comboName = string.Join(" + ", combo.Select(p => p.Label));
                        var comboRanks = (config.ranks ?? new List<string>()).Where(r => RankBudget.PcByName(r) != null).ToList();
                        if (comboRanks.Count == 0) comboRanks.Add(string.IsNullOrEmpty(config.comboRank) ? "Good" : config.comboRank);
                        foreach (var r in comboRanks)
                            variants.Add((null, r, $"{avatarFolder}/Combined/{TargetSceneUtility.SafeName(comboName)}/{target.SceneSuffix}", combo));
                    }
                    else if ((config.comboOutfits?.Count ?? 0) > 0)
                        report.AppendLine($"Combined outfits skipped: only {combo.Count} of the chosen outfits were found in the avatar folder (needs 2 or 3).");

                    Log($"Building {variants.Count} scene(s) for {recipe.AvatarName}.");
                    foreach (var (variantOutfit, rankName, variantFolder, comboParts) in variants)
                    {
                        var rank = RankBudget.PcByName(rankName);
                        if (rank == null) continue;
                        if (comboParts != null) rank = rank.ForCombined();
                        RankContext.Current = rank;
                        RankContext.OutputFolder = variantFolder;
                        RankContext.SceneTag = variantFolder == null ? null
                            : comboParts != null ? "Combined" : variantOutfit?.Label ?? "All Outfits";
                        if (variantFolder != null) TargetSceneUtility.EnsureFolder(variantFolder);
                        if (comboParts != null)
                        {
                            // The first chosen outfit is the default; the others are menu toggles. Accessories only when picked as extra parts.
                            foreach (var p in recipe.data.parts) p.enabled = comboParts.Contains(p) || p.InEveryScene;
                            var ordered = comboParts.Concat(recipe.data.parts.Where(p => !comboParts.Contains(p))).ToList();
                            recipe.data.parts.Clear();
                            recipe.data.parts.AddRange(ordered);
                            Log($"{rank.name}: combined outfits {string.Join(" + ", comboParts.Select(p => p.Label))} (aiming for {rank.name})");
                        }
                        else if (variantOutfit != null)
                        {
                            // One outfit's own scene: only that outfit, plus accessories when the rank is unlimited.
                            foreach (var p in recipe.data.parts)
                                p.enabled = p == variantOutfit || p.InEveryScene || (rank.Unlimited && p.kind != AssetKind.Outfit);
                            Log($"{rank.name}: outfit {variantOutfit.Label}");
                        }
                        else
                        {
                            // VRChat counts hidden outfits too, so a ranked scene carries one outfit (the default,
                            // switchable with the base's own clothes) and only the extra parts that were picked. Full keeps everything.
                            var firstOutfit = outfits.FirstOrDefault();
                            if (rank.singleOutfit && !string.IsNullOrEmpty(config.rankOutfit))
                                firstOutfit = outfits.FirstOrDefault(p => SamePackage(p.libraryPath, config.rankOutfit)) ?? firstOutfit;
                            foreach (var p in recipe.data.parts) p.enabled = rank.Unlimited || p == firstOutfit || p.InEveryScene;
                        }
                        // Medium and Poor merge meshes and atlas textures too, but only when the avatar would
                        // otherwise have more meshes or material slots than the rank allows.
                        if (!rank.atlas && !rank.Unlimited)
                        {
                            var (meshes, slots) = CountRenderers(recipe);
                            if (meshes > rank.skinnedMeshes || slots > rank.materialSlots)
                            {
                                rank = rank.WithAtlas();
                                RankContext.Current = rank;
                                Log($"{rank.name}: {meshes} meshes and {slots} material slots are over the limit ({rank.skinnedMeshes} / {rank.materialSlots}); merging meshes and atlasing textures.");
                            }
                        }
                        try
                        {
                            var result = target.Generate(recipe);
                            foreach (var c in result.checks)
                                Log($"{rank.name} {c.severity}: {c.message}");
                            var errors = result.checks.Where(c => c.severity == CheckSeverity.Error).ToList();

                            // Also when a part failed: an unbaked scene looks nothing like what gets uploaded.
                            var unbaked = !rank.Unlimited && !string.IsNullOrEmpty(result.scenePath) &&
                                          !BakeScene(recipe.AvatarName, result.scenePath, rank.name);
                            var measured = Measure(recipe.AvatarName);
                            var label = RankContext.SceneTag == null ? rank.name : $"{RankContext.SceneTag} / {rank.name}";
                            var line = $"{label,-10} {result.scenePath}  ->  measured {measured?.overall ?? "not measured"}";
                            report.AppendLine(line);
                            Log("RESULT " + line);
                            if (measured != null)
                                foreach (var l in measured.lines) report.AppendLine("             " + l);
                            foreach (var c in result.checks.Where(c => c.message.StartsWith("Blender", StringComparison.Ordinal) ||
                                                                       c.message.StartsWith("Marshmallow", StringComparison.Ordinal) ||
                                                                       c.message.StartsWith("No material on", StringComparison.Ordinal) ||
                                                                       c.message.StartsWith("Replaced the avatar's own", StringComparison.Ordinal) ||
                                                                       c.message.StartsWith("Could not take off", StringComparison.Ordinal) ||
                                                                       c.message.StartsWith("The avatar has no", StringComparison.Ordinal) ||
                                                                       c.message.StartsWith("Extra part", StringComparison.Ordinal) ||
                                                                       c.message.Contains("props left out of this scene")))
                                report.AppendLine("             " + c.message);
                            foreach (var e in errors) report.AppendLine("             ERROR: " + e.message);
                            if (unbaked) report.AppendLine("             WARNING: this scene could not be baked, so it does not show the finished avatar. It is still optimised at upload.");
                            foreach (var problem in errors.Select(e => e.message).Concat(unbaked ? new[] { "not baked" } : new string[0]))
                                problems.Add($"WARNING: {label}: {problem}");

                            if (!string.IsNullOrEmpty(result.scenePath)) scenes++;
                            if ((string.Equals(rank.name, config.openRank, StringComparison.OrdinalIgnoreCase) && !openSceneIsRank) || openScene == null)
                            {
                                openSceneIsRank |= string.Equals(rank.name, config.openRank, StringComparison.OrdinalIgnoreCase);
                                openScene = result.scenePath;
                            }
                        }
                        finally
                        {
                            RankContext.Current = null;
                            RankContext.OutputFolder = null;
                            RankContext.SceneTag = null;
                            foreach (var p in recipe.data.parts) p.enabled = true;
                        }
                    }
                    if (config.vrmApps != null && config.vrmApps.Count > 0)
                        scenes += BuildVrm(config, recipe, outfits, avatarFolder, report);
                    report.AppendLine();
                }

                if (scenes == 0)
                {
                    File.WriteAllText(ReportPath, report.ToString());
                    Fail("No scene could be made. The lines above say why.");
                    return;
                }
                if (problems.Count > 0) report.Insert(0, string.Join(Environment.NewLine, problems) + Environment.NewLine + Environment.NewLine);
                report.AppendLine("Scenes keep every original mesh; PhysBone trimming, polygon reduction and AAO merging");
                report.AppendLine("are applied in each scene's setup and at upload. Open a scene, log in to the VRChat SDK,");
                report.AppendLine("pick the avatar in the Builder and upload.");
                File.WriteAllText(ReportPath, report.ToString());
                Log("Report written to " + ReportPath);

                AssetDatabase.SaveAssets();
                if (!string.IsNullOrEmpty(openScene)) EditorSceneManager.OpenScene(openScene);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Fail(e.Message);
            }
        }

        private static readonly Regex AdultName = new Regex(@"r-?18|nsfw|nude|naked|18\+|uncensor", RegexOptions.IgnoreCase);

        /// <summary>
        /// VRM files: VRM apps have no menus, so each look is its own file. A look is the base in its own clothes,
        /// or the base with one outfit (its own clothes left out). Accessories are worn too, except adult add-ons.
        /// Scenes go in &lt;avatar&gt;/&lt;look&gt;/VRM/, the .vrm files in &lt;project&gt;/VRM Exports/&lt;avatar&gt;/.
        /// </summary>
        private static int BuildVrm(Config config, AvatarRecipe recipe, List<RecipePart> outfits, string avatarFolder, StringBuilder report)
        {
            var target = TargetRegistry.Get(AvatarTargets.Vrm);
            string reason = null;
            if (target == null || !target.IsAvailable(out reason))
            {
                var why = reason ?? TargetRegistry.MissingReason(AvatarTargets.Vrm);
                report.AppendLine("VRM skipped: " + why);
                Log("VRM skipped: " + why);
                return 0;
            }

            VrmOptions.Apps = config.vrmApps.ToList();
            VrmOptions.CompanionVersion = string.IsNullOrEmpty(config.vrmCompanionVersion) ? "1.0" : config.vrmCompanionVersion;
            VrmOptions.Author = config.vrmAuthor ?? "";
            report.AppendLine($"-- VRM for {string.Join(", ", config.vrmApps.Select(VrmApps.Label))} --");

            var looks = new List<RecipePart> { null };
            looks.AddRange(outfits);
            var made = 0;
            foreach (var look in looks)
            {
                var lookName = look == null ? "Default clothes" : look.Label;
                var folder = $"{avatarFolder}/{TargetSceneUtility.SafeName(lookName)}/{target.SceneSuffix}";
                TargetSceneUtility.EnsureFolder(folder);
                RankContext.Current = RankBudget.Vrm;
                RankContext.OutputFolder = folder;
                RankContext.SceneTag = lookName;
                VrmOptions.LookName = lookName;
                foreach (var p in recipe.data.parts)
                    p.enabled = p == look || (p.kind == AssetKind.Accessory && !AdultName.IsMatch((p.libraryPath ?? "") + " " + p.Label));
                Log($"VRM: {lookName}");
                try
                {
                    var result = target.Generate(recipe);
                    foreach (var c in result.checks) Log($"VRM {lookName} {c.severity}: {c.message}");
                    report.AppendLine($"{lookName,-10} {result.scenePath}");
                    foreach (var c in result.checks.Where(c => c.message.StartsWith("Exported", StringComparison.Ordinal) ||
                                                               c.message.StartsWith("VRM expressions", StringComparison.Ordinal) ||
                                                               c.message.StartsWith("Perfect sync", StringComparison.Ordinal) ||
                                                               c.severity == CheckSeverity.Error || c.severity == CheckSeverity.Warning))
                        report.AppendLine((c.severity == CheckSeverity.Error ? "             ERROR: " : "             ") + c.message);
                    if (!string.IsNullOrEmpty(result.scenePath)) made++;
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    report.AppendLine($"{lookName}: VRM failed: {e.Message}");
                }
                finally
                {
                    RankContext.Current = null;
                    RankContext.OutputFolder = null;
                    RankContext.SceneTag = null;
                    VrmOptions.LookName = null;
                    foreach (var p in recipe.data.parts) p.enabled = true;
                }
            }
            report.AppendLine($"VRM files: {VrmOptions.ExportFolder(recipe.AvatarName)}");
            return made;
        }

        /// <summary>
        /// A package that looked like a base but has no avatar in it (for example an add-on body part sold for the
        /// avatar) is put on the real avatar as a toggleable accessory instead, from its prefab or else its FBX model.
        /// With several avatars it goes on the one whose name it mentions.
        /// </summary>
        private static void MoveAddOnsToAvatars(Plan plan, StringBuilder report)
        {
            string Norm(string s) => Regex.Replace((s ?? "").ToLowerInvariant(), @"[^a-z0-9\p{L}]", "");
            var real = plan.avatars.Where(a => PickPrefab(LibraryIndex.Instance.Find(a.baseItem), a.baseId, wantAvatar: true) != null).ToList();
            if (real.Count == 0) return;
            foreach (var addOn in plan.avatars.Except(real).ToList())
            {
                var item = LibraryIndex.Instance.Find(addOn.baseItem);
                if (PickPrefab(item, addOn.baseId, wantAvatar: false) == null) continue;
                var target = real.Count == 1 ? real[0]
                    : real.FirstOrDefault(r => Norm(addOn.baseId).Contains(Norm(r.baseId)) || Norm(addOn.baseItem).Contains(Norm(r.baseId)));
                if (target == null)
                {
                    report.AppendLine($"{addOn.baseId}: no avatar inside, and it does not say which avatar it is for; left out.");
                    plan.avatars.Remove(addOn);
                    continue;
                }
                target.parts.Add(addOn.baseItem);
                plan.avatars.Remove(addOn);
                Log($"{addOn.baseId}: no avatar inside; adding it to {target.baseId} as a toggleable accessory.");
                report.AppendLine($"{addOn.baseId}: no avatar inside, so it was added to {target.baseId} as a menu toggle.");
            }
        }

        /// <summary>
        /// VRChat's layers and collision matrix, which the SDK's builder asks for. A project made without the
        /// VCC template does not have them yet; the SDK's own "Setup Layers" code does it (VRCCore-Editor).
        /// </summary>
        private static void SetupVrchatLayers()
        {
            try
            {
                var type = AppDomain.CurrentDomain.GetAssemblies()
                    .SelectMany(a => { try { return a.GetTypes(); } catch { return Type.EmptyTypes; } })
                    .FirstOrDefault(t => t.Name == "UpdateLayers");
                if (type == null) return;
                foreach (var name in new[] { "SetupEditorLayers", "SetupCollisionLayerMatrix" })
                {
                    var m = type.GetMethod(name, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic,
                        null, Type.EmptyTypes, null);
                    m?.Invoke(null, null);
                }
            }
            catch (Exception e)
            {
                Log("Could not set up VRChat's layers automatically (the SDK will offer a Fix button): " + e.Message);
            }
        }

        /// <summary>True when two package paths name the same package (a zip and the package extracted from it count as one).</summary>
        private static bool SamePackage(string a, string b)
        {
            string Stem(string p) => Regex.Replace(Path.GetFileNameWithoutExtension((p ?? "").Replace('\\', '/').TrimEnd('/')).ToLowerInvariant(), @"^\d+\.\s*", "");
            if (string.Equals(a?.Replace('\\', '/'), b?.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)) return true;
            var sa = Stem(a);
            var sb = Stem(b);
            return sa.Length > 0 && sb.Length > 0 && (sa.Contains(sb) || sb.Contains(sa));
        }

        /// <summary>Skinned meshes and material slots of the base plus the parts switched on, before any merging.</summary>
        private static (int meshes, int slots) CountRenderers(AvatarRecipe recipe)
        {
            var meshes = 0;
            var slots = 0;
            foreach (var part in new[] { recipe.data.basePart }.Concat(recipe.data.parts.Where(p => p.enabled)))
            {
                var prefab = part?.ResolvePrefab();
                if (prefab == null) continue;
                foreach (var r in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (r.sharedMesh == null) continue;
                    meshes++;
                    slots += r.sharedMaterials.Length;
                }
            }
            return (meshes, slots);
        }

        /// <summary>
        /// Ranked scenes hold the finished avatar: the upload build (merged meshes and bones, atlases, reduced
        /// triangles) is run once and its result replaces the scene's avatar, so the VRChat SDK panel shows the
        /// real rank. The generated meshes and animators go in a Baked folder next to the scene. The imported
        /// avatar files are not touched; the Full scene stays editable.
        /// </summary>
        private static bool BakeScene(string avatarName, string scenePath, string rankName)
        {
            var measurer = TargetRegistry.Measurer;
            if (measurer == null) return false;
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var root = scene.GetRootGameObjects().FirstOrDefault(g => g.name == avatarName);
            if (root == null) return false;
            var folder = $"{Path.GetDirectoryName(scenePath).Replace('\\', '/')}/Baked_{Path.GetFileNameWithoutExtension(scenePath)}";
            AssetDatabase.DeleteAsset(folder);
            try
            {
                var baked = measurer.Bake(root, folder);
                UnityEngine.Object.DestroyImmediate(root);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                Log($"{rankName}: baked the finished avatar into the scene (assets in {folder}).");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Log($"{rankName}: could not bake the scene ({e.Message}); it still optimises at upload.");
                return false;
            }
        }

        private static RankMeasurement Measure(string avatarName)
        {
            var measurer = TargetRegistry.Measurer;
            if (measurer == null) return null;
            var root = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects()
                .FirstOrDefault(g => g.name == avatarName);
            return root == null ? null : measurer.Measure(root, false);
        }

        private static AvatarRecipe CreateRecipe(PlannedAvatar planned, StringBuilder report)
        {
            var baseItem = LibraryIndex.Instance.Find(planned.baseItem);
            var basePrefab = PickPrefab(baseItem, planned.baseId, wantAvatar: true);
            if (basePrefab == null)
            {
                report.AppendLine($"{planned.baseId}: no avatar prefab (with a VRC Avatar Descriptor) found in {planned.baseItem}.");
                return null;
            }

            var folder = $"{AssemblerSettings.instance.outputFolder.TrimEnd('/')}/{TargetSceneUtility.SafeName(planned.baseId)}";
            TargetSceneUtility.EnsureFolder(folder);
            var path = $"{folder}/{TargetSceneUtility.SafeName(planned.baseId)}.asset";
            var recipe = AssetDatabase.LoadAssetAtPath<AvatarRecipe>(path);
            if (recipe == null)
            {
                recipe = ScriptableObject.CreateInstance<AvatarRecipe>();
                AssetDatabase.CreateAsset(recipe, path);
            }

            recipe.data = new RecipeData { avatarName = planned.baseId, targets = AvatarTargets.PcVrchat };
            recipe.data.basePart = new RecipePart { kind = AssetKind.Base, libraryPath = baseItem.relativePath };
            recipe.data.basePart.SetPrefab(basePrefab);
            Log($"{planned.baseId}: base prefab {AssetDatabase.GetAssetPath(basePrefab)}");

            foreach (var partPath in planned.parts)
            {
                var item = LibraryIndex.Instance.Find(partPath);
                var picks = PickPartPrefabs(item, planned.baseId);
                if (picks.Count == 0)
                {
                    report.AppendLine($"  skipped {partPath}: no outfit prefab or FBX model found after import.");
                    continue;
                }
                foreach (var (prefab, slots) in picks)
                {
                    if (AssetDatabase.GetAssetPath(prefab).EndsWith(".fbx", StringComparison.OrdinalIgnoreCase))
                        report.AppendLine($"  {Path.GetFileNameWithoutExtension(partPath)}: no prefab in the package, used its FBX model {Path.GetFileName(AssetDatabase.GetAssetPath(prefab))}.");
                    // An add-on sold as its own "base" (no avatar inside) goes on as a toggleable accessory.
                    var kind = item.kind == AssetKind.Base ? AssetKind.Accessory : item.kind;
                    var part = new RecipePart { kind = kind, libraryPath = item.relativePath, slots = slots, mode = item.partMode };
                    part.SetPrefab(prefab);
                    recipe.data.parts.Add(part);
                    Log($"{planned.baseId}: {item.kind} {AssetDatabase.GetAssetPath(prefab)}");
                }
            }

            EditorUtility.SetDirty(recipe);
            AssetDatabase.SaveAssets();
            return recipe;
        }

        /// <summary>
        /// The prefabs to place for a part. An ears and tail set often has a prefab for each: then both are used,
        /// unless one prefab is named for the whole set. When only the ears of a set are wanted, that is the one used.
        /// </summary>
        private static List<(GameObject prefab, PartSlot slots)> PickPartPrefabs(LibraryItem item, string baseId)
        {
            var result = new List<(GameObject prefab, PartSlot slots)>();
            var wanted = item?.partSlots ?? PartSlot.None;
            if (wanted != PartSlot.None)
            {
                var whole = PickPrefab(item, baseId, false, n => PartSlots.Match(n) == wanted);
                if (whole != null) return new List<(GameObject, PartSlot)> { (whole, wanted) };
                foreach (var slot in PartSlots.Each(wanted))
                {
                    var one = PickPrefab(item, baseId, false, n => PartSlots.Match(n) == slot);
                    if (one != null) result.Add((one, slot));
                }
                if (result.Count == PartSlots.Each(wanted).Count()) return result;
                result.Clear();
            }
            var any = PickPrefab(item, baseId, wantAvatar: false);
            if (any != null) result.Add((any, wanted));
            return result;
        }

        /// <summary>
        /// For a base: the first prefab with a VRC Avatar Descriptor and a humanoid Animator.
        /// For a part: a prefab without a descriptor (Booth outfits often also ship a whole avatar wearing
        /// the outfit), preferring one named for the base.
        /// </summary>
        private static GameObject PickPrefab(LibraryItem item, string baseId, bool wantAvatar, Func<string, bool> named = null)
        {
            if (item?.prefabs == null) return null;
            var names = AssemblerSettings.instance.knownBases
                .Where(k => string.Equals(k.id, baseId, StringComparison.OrdinalIgnoreCase))
                .SelectMany(k => k.AllNames()).DefaultIfEmpty(baseId).ToList();

            var candidates = new List<(GameObject go, int score)>();
            for (var i = 0; i < item.prefabs.Count; i++)
            {
                var p = item.prefabs[i];
                var path = AssetDatabase.GUIDToAssetPath(p.guid);
                if (string.IsNullOrEmpty(path)) path = p.assetPath;
                if (named != null && !named(Path.GetFileNameWithoutExtension(path))) continue;
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (go == null) continue;

                var isAvatar = go.GetComponents<Component>().Any(c => c != null && c.GetType().Name == "VRCAvatarDescriptor");
                if (isAvatar != wantAvatar) continue;
                if (wantAvatar)
                {
                    var anim = go.GetComponent<Animator>();
                    if (anim == null || anim.avatar == null || !anim.avatar.isHuman) continue;
                }
                else if (go.GetComponentInChildren<Renderer>(true) == null) continue;

                var lower = path.ToLowerInvariant();
                var score = i; // the importer's own ranking
                if (lower.EndsWith(".fbx")) score += 1000; // a bare model only when the package has no prefab
                if (names.Any(n => path.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0)) score -= 50;
                if (lower.Contains("quest") || lower.Contains("android") || lower.Contains("mobile")) score += 100;
                candidates.Add((go, score));
            }
            return candidates.OrderBy(c => c.score).Select(c => c.go).FirstOrDefault();
        }

        // ------------------------------------------------------------------ helpers

        private static Config LoadConfig()
        {
            if (!File.Exists(ConfigPath)) throw new FileNotFoundException("Missing " + ConfigPath);
            return JsonUtility.FromJson<Config>(File.ReadAllText(ConfigPath));
        }

        private static void Fail(string message)
        {
            Debug.LogError("[Avatar Assembler] FAILED: " + message);
            try { File.AppendAllText(ReportPath, "FAILED: " + message + Environment.NewLine); } catch (Exception) { }
            if (Application.isBatchMode) EditorApplication.Exit(1);
        }

        /// <summary>A file, or the .unitypackage files in a folder (newest one if they sit deeper down).</summary>
        private static IEnumerable<string> ShaderPackages(IEnumerable<string> paths)
        {
            foreach (var raw in paths ?? Enumerable.Empty<string>())
            {
                var path = raw?.Trim().Trim('"');
                if (string.IsNullOrEmpty(path)) continue;
                if (File.Exists(path))
                {
                    if (path.EndsWith(".unitypackage", StringComparison.OrdinalIgnoreCase)) yield return path;
                    continue;
                }
                if (!Directory.Exists(path)) { Log("Shader path not found: " + path); continue; }
                var top = Directory.GetFiles(path, "*.unitypackage");
                if (top.Length > 0)
                {
                    foreach (var f in top) yield return f;
                    continue;
                }
                var newest = Directory.GetFiles(path, "*.unitypackage", SearchOption.AllDirectories)
                    .OrderByDescending(f => File.GetLastWriteTimeUtc(f)).FirstOrDefault();
                if (newest != null) yield return newest;
            }
        }

        private static string ShaderFamily(string fileOrPath)
        {
            var n = Path.GetFileName(fileOrPath ?? "").ToLowerInvariant();
            if (n.Contains("poi")) return "Poiyomi";
            if (n.Contains("liltoon") || n.Contains("lil toon")) return "lilToon";
            return null;
        }

        /// <summary>
        /// Folders often hold both a zip and the package extracted from it, and old versions next to new
        /// ones. A loose .unitypackage wins over a zip that contains a package with the same file name.
        /// </summary>
        private static List<LibraryItem> Deduplicate(List<LibraryItem> items)
        {
            var loose = new HashSet<string>(items.Where(i => !i.IsZip).Select(i => i.fileName), StringComparer.OrdinalIgnoreCase);
            return items.Where(i => i.partMode != PartMode.FullOnly || !(i.IsZip && i.innerPackages.Count > 0 &&
                                      i.innerPackages.All(p => loose.Contains(Path.GetFileName(p.Replace('\\', '/'))))))
                .ToList();
        }

        /// <summary>For a zip with several packages, the one named for the base, if any.</summary>
        private static string InnerFor(LibraryItem item, string baseId)
        {
            if (!item.IsZip || item.innerPackages.Count <= 1) return null;
            var names = AssemblerSettings.instance.knownBases
                .Where(k => string.Equals(k.id, baseId, StringComparison.OrdinalIgnoreCase))
                .SelectMany(k => k.AllNames()).DefaultIfEmpty(baseId).ToList();
            return item.innerPackages.FirstOrDefault(p => names.Any(n => p.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0));
        }

        private static readonly Regex VersionRegex = new Regex(@"v?(\d+(?:\.\d+)+)", RegexOptions.IgnoreCase);

        private static Version VersionOf(LibraryItem item)
        {
            var m = VersionRegex.Match(item.fileName);
            if (m.Success && Version.TryParse(m.Groups[1].Value, out var v)) return v;
            return new Version(0, 0);
        }
    }
}
