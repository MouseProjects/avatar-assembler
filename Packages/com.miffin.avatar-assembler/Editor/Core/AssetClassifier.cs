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
        private static readonly string[] ShaderWords = { "liltoon", "poiyomi", "shader", "シェーダー", "シェーダ" };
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

        public static Guess Classify(string relativePath, IList<KnownBase> knownBases)
        {
            var path = (relativePath ?? "").Replace('\\', '/');
            var lower = path.ToLowerInvariant();
            var fileName = lower.Substring(lower.LastIndexOf('/') + 1);

            var bases = MatchBases(lower, knownBases);
            var fileBases = MatchBases(fileName, knownBases);

            AssetKind kind;
            if (ContainsAny(lower, ShaderWords)) kind = AssetKind.Shader;
            else if (ContainsAny(fileName, OutfitWords)) kind = AssetKind.Outfit;
            else if (ContainsAny(fileName, HairWords)) kind = AssetKind.Hair;
            else if (ContainsAny(fileName, AccessoryWords)) kind = AssetKind.Accessory;
            else if (ContainsAny(fileName, TextureWords)) kind = AssetKind.Texture;
            else if (ContainsAny(fileName, ToolWords)) kind = AssetKind.Tool;
            // A file named after exactly one base body, with no outfit words, is most likely the base itself.
            else if (fileBases.Count == 1) kind = AssetKind.Base;
            // Fall back to folder names.
            else if (ContainsAny(lower, OutfitWords)) kind = AssetKind.Outfit;
            else if (ContainsAny(lower, HairWords)) kind = AssetKind.Hair;
            else if (ContainsAny(lower, AccessoryWords)) kind = AssetKind.Accessory;
            else if (ContainsAny(lower, TextureWords)) kind = AssetKind.Texture;
            else if (ContainsAny(lower, ToolWords)) kind = AssetKind.Tool;
            else kind = AssetKind.Unknown;

            if (kind == AssetKind.Base && fileBases.Count > 0) bases = fileBases;
            return new Guess { kind = kind, bases = bases };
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
