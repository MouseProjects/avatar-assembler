using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Miffin.AvatarAssembler
{
    /// <summary>
    /// What a .unitypackage holds, and which materials and textures its prefabs, models and materials point to, read
    /// without importing it. No Unity types here: tests/parts compiles this file too.
    /// </summary>
    public class MaterialLinks
    {
        /// <summary>GUIDs of the assets in the package.</summary>
        public readonly HashSet<string> provides = new HashSet<string>();
        /// <summary>For each prefab, model and material in the package: the materials and textures it uses.</summary>
        public readonly Dictionary<string, HashSet<string>> uses = new Dictionary<string, HashSet<string>>();

        // The file ids of a material asset, a texture, a render texture and a cubemap. Scripts, shaders and meshes have others.
        // Unity wraps long lines, so the GUID can be on the next one.
        private static readonly Regex Reference = new Regex(@"fileID: (?:2100000|2800000|8400000|8900000),\s+guid:\s+([0-9a-f]{32})");
        private static readonly HashSet<string> Users = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".prefab", ".mat", ".fbx", ".obj", ".dae", ".blend" };
        private const int MaxText = 128 * 1024 * 1024;

        public static MaterialLinks Read(Stream package)
        {
            var links = new MaterialLinks();
            var found = new Dictionary<string, HashSet<string>>();
            var paths = new Dictionary<string, string>();
            UnityPackageReader.Walk(package, (name, size, read) =>
            {
                if (name.EndsWith("/pathname", StringComparison.Ordinal) && size < 64 * 1024)
                    paths[UnityPackageReader.GuidOf(name)] = UnityPackageReader.PathnameText(read());
                // A model names its materials in its .meta. The path often comes after the content, so filter by type at the end.
                else if (size < MaxText && (name.EndsWith("/asset", StringComparison.Ordinal) || name.EndsWith("/asset.meta", StringComparison.Ordinal)))
                {
                    var data = read();
                    if (name.EndsWith("/asset", StringComparison.Ordinal) && !IsYaml(data)) return;
                    var guid = UnityPackageReader.GuidOf(name);
                    if (!found.TryGetValue(guid, out var set)) found[guid] = set = new HashSet<string>();
                    foreach (Match m in Reference.Matches(Encoding.UTF8.GetString(data))) set.Add(m.Groups[1].Value);
                }
            });
            foreach (var p in paths)
            {
                links.provides.Add(p.Key);
                if (Users.Contains(Extension(p.Value)) && found.TryGetValue(p.Key, out var set) && set.Count > 0) links.uses[p.Key] = set;
            }
            return links;
        }

        private static bool IsYaml(byte[] d) => d.Length > 5 && d[0] == '%' && d[1] == 'Y' && d[2] == 'A' && d[3] == 'M' && d[4] == 'L';

        private static string Extension(string path)
        {
            var dot = path.LastIndexOf('.');
            return dot < 0 ? "" : path.Substring(dot);
        }

        /// <summary>
        /// The materials and textures the part needs that neither it, the packages added for it, nor the project (exists) has.
        /// Follows materials into the added packages: a material found there can need textures from yet another package.
        /// </summary>
        public static HashSet<string> Missing(MaterialLinks part, IEnumerable<MaterialLinks> added, Func<string, bool> exists)
        {
            var all = new[] { part }.Concat(added).ToList();
            var missing = new HashSet<string>();
            var seen = new HashSet<string>();
            var open = new Stack<string>(part.uses.Values.SelectMany(v => v));
            while (open.Count > 0)
            {
                var guid = open.Pop();
                if (!seen.Add(guid)) continue;
                var owner = all.FirstOrDefault(l => l.provides.Contains(guid));
                if (owner == null) { if (!exists(guid)) missing.Add(guid); }
                else if (owner.uses.TryGetValue(guid, out var next))
                    foreach (var n in next) open.Push(n);
            }
            return missing;
        }

        // Photoshop sources: big, and nothing in the avatar uses them. "Materials + PSD" in one package still counts.
        private static readonly Regex Psd = new Regex(@"(?<![a-z])psds?(?![a-z])", RegexOptions.IgnoreCase);
        private static readonly Regex Material = new Regex(@"(?<![a-z])mat(erial)?s?(?![a-z])|マテリアル", RegexOptions.IgnoreCase);

        public static bool IsPsdOnly(string fileName) => Psd.IsMatch(fileName) && !Material.IsMatch(fileName);

        /// <summary>
        /// Whether to look in a package for the materials of a part. Names mislead ("3_Lady Aurora_Resources" reads as an
        /// outfit), so a package taken for an outfit counts too: anywhere when it is known to hold no prefab, otherwise
        /// only right beside the part, as reading every outfit would be slow. The GUIDs in it decide in the end.
        /// </summary>
        public static bool MayHoldMaterials(LibraryItem package, LibraryItem part, string baseId, bool noPrefab)
        {
            if (package.partMode == PartMode.Skip) return false;
            if (package.bases.Count > 0 && !package.bases.Contains(baseId, StringComparer.OrdinalIgnoreCase)) return false;
            if (package.kind == AssetKind.Texture || package.kind == AssetKind.Unknown || noPrefab) return true;
            if (package.kind != AssetKind.Outfit && package.kind != AssetKind.Accessory && package.kind != AssetKind.Hair) return false;
            // A zip can hold its own materials next to the package for each avatar.
            if (package == part) return package.IsZip && package.innerPackages.Count > 1;
            return SharedFolders(package.relativePath, part.relativePath) == part.relativePath.Split('/').Length - 1;
        }

        /// <summary>How many folders two library paths share. A creator's packages for one outfit sit together.</summary>
        public static int SharedFolders(string a, string b)
        {
            var x = a.Split('/');
            var y = b.Split('/');
            var n = 0;
            while (n < x.Length - 1 && n < y.Length - 1 && string.Equals(x[n], y[n], StringComparison.OrdinalIgnoreCase)) n++;
            return n;
        }
    }
}
