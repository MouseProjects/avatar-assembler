using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Miffin.AvatarAssembler
{
    /// <summary>
    /// Copies a package from the library (often a slow network share) into a local cache inside the
    /// project's Library folder, then imports it. Nothing is imported until a recipe needs it.
    /// </summary>
    public static class PackageImporter
    {
        public static string CacheFolder
        {
            get
            {
                var projectRoot = Directory.GetParent(Application.dataPath).FullName;
                var dir = Path.Combine(projectRoot, "Library", "AvatarAssembler", "Cache");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        /// <summary>
        /// Imports the item. For a zip, imports every .unitypackage inside it, or only innerPackage when given.
        /// Records the prefabs the package contains on the library item and returns them.
        /// </summary>
        public static List<PackagePrefab> Import(LibraryItem item, string innerPackage = null)
        {
            var prefabs = Prepare(item, innerPackage, out var localPackages);
            foreach (var pkg in localPackages)
            {
                // Non-interactive import. Unity finishes it on the next editor update.
                AssetDatabase.ImportPackage(pkg, false);
            }
            return prefabs;
        }

        /// <summary>
        /// Copies the item to the local cache (extracting zips) and records the prefabs it holds on the item,
        /// but leaves the import itself to the caller.
        /// </summary>
        public static List<PackagePrefab> Prepare(LibraryItem item, string innerPackage, out List<string> localPackages)
        {
            localPackages = new List<string>();
            try
            {
                var local = CopyToCache(item);
                if (local == null) return new List<PackagePrefab>();

                if (item.IsZip) localPackages.AddRange(ExtractPackages(local, innerPackage));
                else localPackages.Add(local);

                if (localPackages.Count == 0)
                {
                    if (Application.isBatchMode) return new List<PackagePrefab>();
                    EditorUtility.DisplayDialog("Avatar Assembler",
                        $"No .unitypackage was found inside {item.fileName}.\nExtract it by hand and drag the prefab into the recipe instead.",
                        "OK");
                    return new List<PackagePrefab>();
                }

                var prefabs = new List<PackagePrefab>();
                foreach (var pkg in localPackages)
                {
                    EditorUtility.DisplayProgressBar("Avatar Assembler", "Reading " + Path.GetFileName(pkg), 0.5f);
                    try
                    {
                        foreach (var e in UnityPackageReader.ReadAssets(pkg))
                        {
                            // Prefabs, and FBX models as a fallback for packages that ship no prefab.
                            if (e.assetPath.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) ||
                                e.assetPath.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase))
                                prefabs.Add(new PackagePrefab { guid = e.guid, assetPath = e.assetPath });
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning($"[Avatar Assembler] Could not read the asset list of {pkg}: {ex.Message}");
                    }
                }

                EditorUtility.ClearProgressBar();
                item.prefabs = prefabs
                    .GroupBy(p => p.guid)
                    .Select(g => g.First())
                    .OrderBy(p => p.assetPath.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                    .ThenBy(p => PrefabRank(item, p))
                    .ThenBy(p => p.assetPath, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                LibraryIndex.Instance.Save();
                return item.prefabs;
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        /// <summary>Best-guess prefab to use for an item: the one ranked first after import.</summary>
        public static PackagePrefab SuggestPrefab(LibraryItem item, string baseId = null)
        {
            if (item?.prefabs == null || item.prefabs.Count == 0) return null;
            if (!string.IsNullOrEmpty(baseId))
            {
                var forBase = item.prefabs.FirstOrDefault(p =>
                    p.assetPath.IndexOf(baseId, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    AssemblerSettings.instance.knownBases
                        .Where(k => string.Equals(k.id, baseId, StringComparison.OrdinalIgnoreCase))
                        .SelectMany(k => k.AllNames())
                        .Any(n => p.assetPath.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0));
                if (forBase != null) return forBase;
            }
            return item.prefabs[0];
        }

        /// <summary>Lower is better. Prefers top level prefabs and avoids sample / variant / physbone-only prefabs.</summary>
        private static int PrefabRank(LibraryItem item, PackagePrefab p)
        {
            var path = p.assetPath.ToLowerInvariant();
            var rank = path.Count(c => c == '/') * 2;
            if (path.Contains("sample") || path.Contains("demo") || path.Contains("/test")) rank += 20;
            if (path.Contains("physbone") || path.Contains("collider") || path.Contains("/parts/")) rank += 10;
            if (path.Contains("variant")) rank += 3;
            if (item.kind == AssetKind.Outfit && (path.Contains("_ma") || path.Contains("modular"))) rank -= 5;
            return rank;
        }

        private static string CopyToCache(LibraryItem item)
        {
            var source = LibraryScanner.ToAbsolute(item.relativePath);
            if (!File.Exists(source))
            {
                EditorUtility.DisplayDialog("Avatar Assembler", "The package is missing from the library:\n" + source, "OK");
                return null;
            }

            var target = Path.Combine(CacheFolder, item.relativePath.Replace('/', Path.DirectorySeparatorChar));
            var info = new FileInfo(source);
            var targetInfo = new FileInfo(target);
            if (targetInfo.Exists && targetInfo.Length == info.Length && targetInfo.LastWriteTimeUtc >= info.LastWriteTimeUtc)
                return target;

            Directory.CreateDirectory(Path.GetDirectoryName(target));
            EditorUtility.DisplayProgressBar("Avatar Assembler", $"Copying {item.fileName} from the library", 0.2f);
            File.Copy(source, target, true);
            return target;
        }

        private static IEnumerable<string> ExtractPackages(string zipPath, string onlyEntry)
        {
            var outDir = zipPath + "_extracted";
            Directory.CreateDirectory(outDir);
            var result = new List<string>();
            using (var stream = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                var i = 0;
                foreach (var entry in zip.Entries)
                {
                    if (!entry.FullName.EndsWith(".unitypackage", StringComparison.OrdinalIgnoreCase)) continue;
                    if (onlyEntry != null && entry.FullName != onlyEntry) continue;

                    // Booth zips often use Shift-JIS names, so never trust the entry name as a path.
                    var safe = $"{i++:D2}_{Sanitize(Path.GetFileName(entry.FullName.Replace('\\', '/')))}";
                    var dest = Path.Combine(outDir, safe);
                    if (!File.Exists(dest) || new FileInfo(dest).Length != entry.Length)
                    {
                        EditorUtility.DisplayProgressBar("Avatar Assembler", "Extracting " + safe, 0.4f);
                        using (var input = entry.Open())
                        using (var output = File.Create(dest))
                            input.CopyTo(output);
                    }
                    result.Add(dest);
                }
            }
            return result;
        }

        private static string Sanitize(string name)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return string.IsNullOrWhiteSpace(name) ? "package.unitypackage" : name;
        }
    }
}
