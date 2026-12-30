using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using UnityEditor;

namespace Miffin.AvatarAssembler
{
    /// <summary>
    /// Creators often ship an outfit's materials and textures as a package of their own, and without it the outfit is
    /// magenta. This finds the packages in the avatar folder that hold what an outfit or accessory points to but does
    /// not contain itself: by asset GUID, not by name, nearest folder first.
    /// </summary>
    public class MaterialPackages
    {
        private class Candidate
        {
            public LibraryItem item;
            /// <summary>The package inside a zip, or null for a loose .unitypackage.</summary>
            public string inner;
            public string Path => inner == null ? item.relativePath : item.relativePath + "/" + inner.Replace('\\', '/');
        }

        private readonly List<Candidate> _candidates = new List<Candidate>();
        private readonly Dictionary<string, MaterialLinks> _read = new Dictionary<string, MaterialLinks>();
        private readonly List<MaterialLinks> _base;
        private readonly string _otherShader;
        private readonly Action<string> _log;

        /// <param name="noPrefab">Packages taken for outfits by name that hold no prefab; often the materials of one.</param>
        public MaterialPackages(string baseId, List<LibraryItem> items, List<LibraryItem> noPrefab, List<string> basePackages, string shaderFamily, Action<string> log)
        {
            _log = log;
            _otherShader = string.IsNullOrEmpty(shaderFamily) ? null : shaderFamily.StartsWith("poi", StringComparison.OrdinalIgnoreCase) ? "liltoon" : "poi";
            _base = basePackages.Select(ReadFile).ToList();
            foreach (var i in items)
            {
                if (i.partMode == PartMode.Skip) continue;
                if (i.bases.Count > 0 && !i.bases.Contains(baseId, StringComparer.OrdinalIgnoreCase)) continue;
                if (i.kind != AssetKind.Texture && i.kind != AssetKind.Unknown && !noPrefab.Contains(i))
                {
                    // An outfit's zip can hold its materials next to the package for each avatar.
                    if (!i.IsZip || i.innerPackages.Count < 2 || (i.kind != AssetKind.Outfit && i.kind != AssetKind.Accessory)) continue;
                }
                if (!i.IsZip) _candidates.Add(new Candidate { item = i });
                else foreach (var inner in i.innerPackages) _candidates.Add(new Candidate { item = i, inner = inner });
            }
            _candidates.RemoveAll(c => MaterialLinks.IsPsdOnly(Path.GetFileName(c.Path)));
        }

        /// <summary>Local copies of the packages to import with this part. Empty when nothing is missing.</summary>
        public List<string> For(LibraryItem part, List<string> partPackages)
        {
            var result = new List<string>();
            var own = new MaterialLinks();
            foreach (var l in partPackages.Select(ReadFile))
            {
                own.provides.UnionWith(l.provides);
                foreach (var u in l.uses) own.uses[u.Key] = u.Value;
            }
            var added = new List<MaterialLinks>(_base);
            var missing = MaterialLinks.Missing(own, added, InProject);
            if (missing.Count == 0) return result;

            foreach (var near in _candidates
                         .GroupBy(c => c.item == part ? int.MaxValue : MaterialLinks.SharedFolders(part.relativePath, c.item.relativePath))
                         .OrderByDescending(g => g.Key))
            {
                var left = near.ToList();
                while (missing.Count > 0 && left.Count > 0)
                {
                    // The package with most of what is missing. Same amount: not the other shader's version, then the newest.
                    var best = left.Select(c => (c, links: ReadCandidate(c)))
                        .Select(x => (x.c, x.links, count: missing.Count(x.links.provides.Contains)))
                        .OrderByDescending(x => x.count)
                        .ThenBy(x => _otherShader != null && x.c.Path.IndexOf(_otherShader, StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : 0)
                        .ThenByDescending(x => x.c.item.lastWriteUtcTicks)
                        .First();
                    if (best.count == 0) break;
                    left.Remove(best.c);
                    var local = LocalCopy(best.c);
                    if (local == null) continue;
                    _log($"    materials: {best.c.Path} has {best.count} of {missing.Count} missing materials and textures");
                    result.Add(local);
                    added.Add(best.links);
                    missing = MaterialLinks.Missing(own, added, InProject);
                }
                if (missing.Count == 0) break;
            }
            if (missing.Count > 0)
                _log($"    {missing.Count} material(s) or texture(s) that {part.fileName} points to are in no package of the avatar folder.");
            return result;
        }

        private static bool InProject(string guid)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            return !string.IsNullOrEmpty(path) && (path.StartsWith("Resources/") || path.StartsWith("Library/") || File.Exists(path));
        }

        private string LocalCopy(Candidate c)
        {
            // Prepare records the prefabs of what it reads on the item; a zip that is also the outfit must keep its own.
            var prefabs = c.item.prefabs;
            PackageImporter.Prepare(c.item, c.inner, out var packages);
            c.item.prefabs = prefabs;
            LibraryIndex.Instance.Save();
            return packages.FirstOrDefault();
        }

        private MaterialLinks ReadFile(string path) => Cached(path, () => File.OpenRead(path), null);

        /// <summary>Reads the package where it is, so ones that are not needed are not copied from the library.</summary>
        private MaterialLinks ReadCandidate(Candidate c) => Cached(c.Path, () => File.OpenRead(LibraryScanner.ToAbsolute(c.item)), c.inner);

        private MaterialLinks Cached(string key, Func<Stream> open, string inner)
        {
            if (_read.TryGetValue(key, out var links)) return links;
            try
            {
                using (var file = open())
                {
                    if (inner == null) links = MaterialLinks.Read(file);
                    else
                        using (var zip = new ZipArchive(file, ZipArchiveMode.Read))
                        using (var entry = zip.GetEntry(inner).Open())
                            links = MaterialLinks.Read(entry);
                }
            }
            catch (Exception e)
            {
                _log($"    could not read {key}: {e.Message}");
                links = new MaterialLinks();
            }
            return _read[key] = links;
        }
    }
}
