using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Miffin.AvatarAssembler
{
    /// <summary>
    /// Guesses what a Booth package is from its file and folder names. It is only a guess:
    /// the assembler window lets you correct it, and corrections survive rescans.
    /// </summary>
    public static class AssetClassifier
    {
        private static readonly string[] ShaderWords = { "liltoon", "poiyomi", "poi.toon", "poi_pro", "shader", "シェーダー", "シェーダ" };
        private static readonly string[] ToolWords =
            { "modular avatar", "modularavatar", "avatar optimizer", "questtools", "gesture manager", "ツール", "tool", "script", "gimmick", "ギミック" };
        private static readonly string[] TextureWords =
            { "texture", "テクスチャ", "skin", "スキン", "メイク", "makeup", "eye texture", "瞳" };
        private static readonly string[] HairWords = { "hair", "髪", "ヘア", "ウィッグ", "wig" };
        private static readonly string[] AccessoryWords =
        {
            "accessory", "accessories", "アクセサリ", "アクセ", "glasses", "メガネ", "眼鏡", "ears", "けもみみ", "ケモミミ", "耳",
            "tail", "しっぽ", "尻尾", "hat", "帽子", "necklace", "ネックレス", "earring", "ピアス", "イヤリング",
            "ribbon", "リボン", "wings", "翼", "羽", "choker", "チョーカー", "headphone", "ヘッドホン", "ヘッドフォン"
        };
        private static readonly string[] OutfitWords =
        {
            "対応", "衣装", "outfit", "costume", "dress", "ドレス", "服", "wear", "ウェア", "cloth", "onepiece", "ワンピース",
            "parka", "hoodie", "パーカー", "skirt", "スカート", "shirt", "シャツ", "pants", "パンツ", "水着", "swimsuit",
            "uniform", "制服", "jacket", "ジャケット", "coat", "コート", "kimono", "着物", "浴衣", "sweater", "セーター",
            "boots", "ブーツ", "shoes", "靴"
        };

        public struct Guess
        {
            public AssetKind kind;
            public List<string> bases;
        }

        /// <summary>
        /// Folder names people use to sort a library, e.g. "Karin/Outfits/..." or "Kaguya/Model/FaceTracking/...".
        /// The folder nearest the file wins.
        /// </summary>
        private static readonly Dictionary<string, AssetKind> FolderKinds = new Dictionary<string, AssetKind>
        {
            { "outfits", AssetKind.Outfit }, { "outfit", AssetKind.Outfit }, { "oufits", AssetKind.Outfit },
            { "clothes", AssetKind.Outfit }, { "clothing", AssetKind.Outfit }, { "costumes", AssetKind.Outfit }, { "衣装", AssetKind.Outfit },
            { "model", AssetKind.Base }, { "models", AssetKind.Base }, { "base", AssetKind.Base }, { "body", AssetKind.Base }, { "素体", AssetKind.Base },
            { "hair", AssetKind.Hair }, { "hairs", AssetKind.Hair }, { "髪型", AssetKind.Hair },
            { "accessories", AssetKind.Accessory }, { "accessory", AssetKind.Accessory }, { "アクセサリー", AssetKind.Accessory },
            { "textures", AssetKind.Texture }, { "texture", AssetKind.Texture }, { "materials", AssetKind.Texture }, { "psd", AssetKind.Texture },
            { "shaders", AssetKind.Shader }, { "shader", AssetKind.Shader },
            { "tools", AssetKind.Tool }, { "facetracking", AssetKind.Tool }, { "face tracking", AssetKind.Tool }, { "gimmicks", AssetKind.Tool },
        };

        /// <summary>Folders whose parent folder is named after the avatar they belong to ("Karin/Outfits").</summary>
        private static readonly HashSet<string> OwnerMarkerFolders = new HashSet<string>
            { "outfits", "outfit", "oufits", "clothes", "clothing", "costumes", "衣装", "model", "models", "base", "素体" };

        private static readonly string[] MaterialWords = { "material", "materials", "matpack", "materialpack", "materialpackage", "mat&tex", "マテリアル", "psd" };
        private static readonly string[] FileToolWords = { "facetracking", "face tracking", "face_tracking", "mochifitter", "blendshare", "marshmallow", "marshmello", "ましゅまろ", "マシュマロ" };

        public static Guess Classify(string relativePath, IList<KnownBase> knownBases)
        {
            var path = (relativePath ?? "").Replace('\\', '/');
            var lower = path.ToLowerInvariant();
            var segments = lower.Split('/');
            var fileName = segments[segments.Length - 1];
            var folders = segments.Take(segments.Length - 1).ToArray();

            var bases = MatchBases(lower, knownBases);
            var fileBases = MatchBases(fileName, knownBases);
            var owner = OwnerFromFolders(path, knownBases);

            var part = PartSlots.Match(System.IO.Path.GetFileNameWithoutExtension(path));
            AssetKind kind;
            if (ContainsAny(fileName, ShaderWords)) kind = AssetKind.Shader;
            else if (ContainsAny(fileName, FileToolWords)) kind = AssetKind.Tool;
            else if (ContainsAny(fileName, MaterialWords)) kind = AssetKind.Texture;
            // "Fox ears for Karin (対応)": the word for "made for" also marks outfits, so a body part's name goes first.
            else if (part != PartSlot.None && !ContainsAny(fileName, OutfitWords.Where(w => w != "対応")))
                kind = part == PartSlot.Hair ? AssetKind.Hair : AssetKind.Accessory;
            else if (ContainsAny(fileName, OutfitWords)) kind = AssetKind.Outfit;
            else if (ContainsAny(fileName, HairWords)) kind = AssetKind.Hair;
            else if (ContainsAny(fileName, AccessoryWords)) kind = AssetKind.Accessory;
            else if (ContainsAny(fileName, TextureWords)) kind = AssetKind.Texture;
            else if (ContainsAny(fileName, ToolWords)) kind = AssetKind.Tool;
            // How the library is sorted beats a base name in the file name: "Outfits/ChristmasCoat_Karin" is an outfit.
            else if (TryFolderKind(folders, out var folderKind)) kind = folderKind;
            // A file named after exactly one base body, with no other hints, is most likely the base itself.
            else if (fileBases.Count == 1) kind = AssetKind.Base;
            // Fall back to words anywhere in the folder names.
            else if (ContainsAny(lower, ShaderWords)) kind = AssetKind.Shader;
            else if (ContainsAny(lower, OutfitWords)) kind = AssetKind.Outfit;
            else if (ContainsAny(lower, HairWords)) kind = AssetKind.Hair;
            else if (ContainsAny(lower, AccessoryWords)) kind = AssetKind.Accessory;
            else if (ContainsAny(lower, TextureWords)) kind = AssetKind.Texture;
            else if (ContainsAny(lower, ToolWords)) kind = AssetKind.Tool;
            else kind = AssetKind.Unknown;

            if (kind == AssetKind.Base)
            {
                if (fileBases.Count > 0) bases = fileBases;
                else if (owner != null) bases = new List<string> { owner };
            }
            else if (owner != null && !bases.Contains(owner, StringComparer.OrdinalIgnoreCase))
            {
                bases.Add(owner);
            }
            return new Guess { kind = kind, bases = bases };
        }

        private static bool TryFolderKind(string[] lowerFolders, out AssetKind kind)
        {
            for (var i = lowerFolders.Length - 1; i >= 0; i--)
            {
                if (FolderKinds.TryGetValue(lowerFolders[i].Trim(), out kind)) return true;
            }
            kind = AssetKind.Unknown;
            return false;
        }

        /// <summary>
        /// "Avatar Models/Kaguya/Outfits/..." belongs to Kaguya. Returns the known base id when the folder
        /// matches one, otherwise the folder name without a version suffix, or null.
        /// </summary>
        public static string OwnerFromFolders(string path, IList<KnownBase> knownBases)
        {
            var segments = path.Replace('\\', '/').Split('/');
            for (var i = segments.Length - 2; i >= 1; i--)
            {
                if (!OwnerMarkerFolders.Contains(segments[i].Trim().ToLowerInvariant())) continue;
                var folder = segments[i - 1].Trim();
                var known = MatchBases(folder.ToLowerInvariant(), knownBases);
                if (known.Count == 1) return known[0];
                var name = Regex.Replace(folder, @"[\s_\-]*v(er)?\.?\d[\w.]*$", "", RegexOptions.IgnoreCase).Trim();
                return name.Length > 0 ? name : null;
            }
            return null;
        }

        public static List<string> MatchBases(string lowerText, IList<KnownBase> knownBases)
        {
            var result = new List<string>();
            if (knownBases == null) return result;
            foreach (var kb in knownBases)
            {
                if (kb == null || string.IsNullOrWhiteSpace(kb.id)) continue;
                if (kb.AllNames().Any(name => ContainsName(lowerText, name.ToLowerInvariant())))
                    result.Add(kb.id.Trim());
            }
            return result;
        }

        private static bool ContainsAny(string text, IEnumerable<string> words)
        {
            foreach (var w in words)
            {
                if (IsAscii(w))
                {
                    if (ContainsName(text, w)) return true;
                }
                else if (text.IndexOf(w, StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        /// <summary>ASCII names must not be glued to other ASCII letters ("lime" must not match "sublime").</summary>
        private static bool ContainsName(string lowerText, string lowerName)
        {
            if (string.IsNullOrEmpty(lowerName)) return false;
            if (!IsAscii(lowerName)) return lowerText.IndexOf(lowerName, StringComparison.Ordinal) >= 0;
            return Regex.IsMatch(lowerText, "(?<![a-z])" + Regex.Escape(lowerName) + "(?![a-z])");
        }

        private static bool IsAscii(string s)
        {
            foreach (var c in s)
                if (c > 127) return false;
            return true;
        }
    }
}
