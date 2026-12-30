using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Miffin.AvatarAssembler
{
    /// <summary>Walks the library root (local folder or network share) and indexes packages.</summary>
    public static class LibraryScanner
    {
        private static readonly string[] Extensions = { ".unitypackage", ".zip" };

        /// <summary>Scans the configured library root. Returns null if cancelled or the root is unreachable.</summary>
        public static LibraryIndex Scan() => Scan(LibraryRoot);

        /// <summary>The root the current index was scanned from, or the one in Preferences.</summary>
        public static string LibraryRoot
        {
            get
            {
                var indexed = LibraryIndex.Instance.libraryRoot;
                return File.Exists(LibraryIndex.ProjectLocalPath) && !string.IsNullOrEmpty(indexed)
                    ? indexed
                    : AssemblerSettings.instance.libraryRoot;
            }
        }

        public static LibraryIndex Scan(string root)
        {
            var settings = AssemblerSettings.instance;
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                if (Application.isBatchMode) Debug.LogError("[Avatar Assembler] Folder can't be reached: " + root);
                else EditorUtility.DisplayDialog("Avatar Assembler",
                    "The library root can't be reached:\n" + root +
                    "\n\nCheck the path in Preferences > Avatar Assembler and that the network share is online.", "OK");
                return null;
            }

            var previous = LibraryIndex.Instance;
            var index = new LibraryIndex { libraryRoot = root, scannedAtUtcTicks = DateTime.UtcNow.Ticks };
            var files = new List<string>();

            try
            {
                if (!CollectFiles(root, files)) return null;
                for (var i = 0; i < files.Count; i++)
                {
                    var full = files[i];
                    var rel = ToRelative(root, full);
                    if (EditorUtility.DisplayCancelableProgressBar("Scanning asset library",
                            rel, files.Count == 0 ? 1f : (float)i / files.Count))
                    {
                        return null;
                    }

                    var item = BuildItem(root, full, rel, previous.Find(rel), settings);
                    if (item != null) index.items.Add(item);
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            // Parts picked from other folders are not under this root; a rescan keeps the ones that still exist.
            index.items.AddRange(previous.items.Where(i => !string.IsNullOrEmpty(i.absolutePath) && File.Exists(i.absolutePath)));

            index.items = index.items.OrderBy(i => i.relativePath, StringComparer.OrdinalIgnoreCase).ToList();
            LibraryIndex.Replace(index);
            Debug.Log($"[Avatar Assembler] Scanned {index.items.Count} packages in {root}");
            return index;
        }

        // Folders that never hold library packages but can hold tens of thousands of files
        // (Unity's Library cache, build output, version control).
        private static readonly HashSet<string> SkippedFolderNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Library", "Temp", "Logs", "obj", "Build", "Builds", "UserSettings", "PackageCache",
            "node_modules", "__MACOSX", "Cache-WindowsPlayer",
        };

        /// <summary>True for a Unity project folder (has Assets and ProjectSettings). Those are skipped whole.</summary>
        private static bool IsUnityProject(string dir)
        {
            return Directory.Exists(Path.Combine(dir, "ProjectSettings")) && Directory.Exists(Path.Combine(dir, "Assets"));
        }

        /// <summary>Returns false if the user cancelled.</summary>
        private static bool CollectFiles(string root, List<string> output)
        {
            var pending = new Stack<string>();
            pending.Push(root);
            var visited = 0;
            while (pending.Count > 0)
            {
                var dir = pending.Pop();
                visited++;
                if (EditorUtility.DisplayCancelableProgressBar("Scanning asset library",
                        $"Listing folders ({visited} done, {output.Count} packages found): {ToRelative(root, dir)}", 0f))
                    return false;
                try
                {
                    foreach (var sub in Directory.GetDirectories(dir))
                    {
                        var name = Path.GetFileName(sub);
                        if (name.StartsWith(".") || name.StartsWith("$")) continue;
                        if (SkippedFolderNames.Contains(name)) continue;
                        if (IsUnityProject(sub)) continue;
                        pending.Push(sub);
                    }
                    foreach (var file in Directory.GetFiles(dir))
                    {
                        var ext = Path.GetExtension(file);
                        if (Extensions.Any(e => string.Equals(e, ext, StringComparison.OrdinalIgnoreCase)))
                            output.Add(file);
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[Avatar Assembler] Skipped folder {dir}: {e.Message}");
                }
            }
            return true;
        }

        private static LibraryItem BuildItem(string root, string full, string rel, LibraryItem old, AssemblerSettings settings)
        {
            FileInfo info;
            try { info = new FileInfo(full); }
            catch (Exception) { return null; }

            var item = new LibraryItem
            {
                relativePath = rel,
                fileName = info.Name,
                extension = info.Extension.ToLowerInvariant(),
                sizeBytes = info.Length,
                lastWriteUtcTicks = info.LastWriteTimeUtc.Ticks,
            };

            var guess = AssetClassifier.Classify(rel, settings.knownBases);
            item.kind = guess.kind;
            item.bases = guess.bases;

            var unchanged = old != null && old.sizeBytes == item.sizeBytes && old.lastWriteUtcTicks == item.lastWriteUtcTicks;
            if (old != null)
            {
                if (old.kindSetByUser) { item.kind = old.kind; item.kindSetByUser = true; }
                if (old.basesSetByUser) { item.bases = new List<string>(old.bases); item.basesSetByUser = true; }
                item.note = old.note;
                item.partSlots = old.partSlots;
                item.partMode = old.partMode;
                if (unchanged)
                {
                    item.prefabs = old.prefabs ?? new List<PackagePrefab>();
                    item.innerPackages = old.innerPackages ?? new List<string>();
                }
            }

            if (item.IsZip && settings.scanInsideZips && !(unchanged && item.innerPackages.Count > 0))
                item.innerPackages = ListZipPackages(full);

            return item;
        }

        /// <summary>Reads only the zip's central directory, so this is cheap even over the network.</summary>
        public static List<string> ListZipPackages(string zipPath)
        {
            var result = new List<string>();
            try
            {
                using (var stream = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    foreach (var entry in zip.Entries)
                    {
                        if (entry.FullName.EndsWith(".unitypackage", StringComparison.OrdinalIgnoreCase))
                            result.Add(entry.FullName);
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Avatar Assembler] Could not read zip {zipPath}: {e.Message}");
            }
            return result;
        }

        public static string ToRelative(string root, string full)
        {
            var r = Path.GetFullPath(root).TrimEnd('\\', '/');
            var f = Path.GetFullPath(full);
            var rel = f.StartsWith(r, StringComparison.OrdinalIgnoreCase) ? f.Substring(r.Length) : f;
            return rel.Replace('\\', '/').TrimStart('/');
        }

        public static string ToAbsolute(LibraryItem item) =>
            string.IsNullOrEmpty(item.absolutePath) ? ToAbsolute(item.relativePath) : item.absolutePath;

        /// <summary>
        /// Adds a package from anywhere on the PC or network to the index, or returns the item that already stands
        /// for it (a package inside the library root keeps its own entry). Returns null when the file is missing.
        /// </summary>
        public static LibraryItem AddExternal(LibraryIndex index, string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            var full = Path.GetFullPath(path);
            foreach (var i in index.items)
            {
                var known = string.IsNullOrEmpty(i.absolutePath)
                    ? Path.Combine(index.libraryRoot ?? "", i.relativePath.Replace('/', Path.DirectorySeparatorChar))
                    : i.absolutePath;
                if (string.Equals(Path.GetFullPath(known), full, StringComparison.OrdinalIgnoreCase)) return i;
            }

            // Two folders can hold files with the same name; the hash of the folder keeps their ids and caches apart.
            var hash = Hash128.Compute(Path.GetDirectoryName(full).ToLowerInvariant()).ToString().Substring(0, 8);
            var item = BuildItem(null, full, $"Extra parts/{hash}/{Path.GetFileName(full)}", null, AssemblerSettings.instance);
            if (item == null) return null;
            item.absolutePath = full;
            index.items.Add(item);
            return item;
        }

        public static string ToAbsolute(string relativePath)
        {
            var root = LibraryRoot;
            return Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        }
    }
}
