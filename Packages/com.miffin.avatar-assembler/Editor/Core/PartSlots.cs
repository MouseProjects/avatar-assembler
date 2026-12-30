using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

// The Mouseembler window compiles this same file (App/Core.ps1), so names are recognised the same way in both
// places. Windows PowerShell only has a C# 5 compiler: keep this file free of newer syntax and of Unity types.
namespace Miffin.AvatarAssembler
{
    /// <summary>The body parts an add-on can replace. One package can hold several (an ears and tail set).</summary>
    [Flags]
    public enum PartSlot
    {
        None = 0,
        Ears = 1,
        Tail = 2,
        Hair = 4,
        Horns = 8,
        Wings = 16,
    }

    /// <summary>What to do with an add-on part.</summary>
    public enum PartMode
    {
        /// <summary>Not picked in Mouseembler: an accessory on a menu toggle in the Full scene, as before.</summary>
        FullOnly = 0,
        /// <summary>In every scene, next to what the avatar already has, with its own menu toggle.</summary>
        SideBySide = 1,
        /// <summary>In every scene and always worn; the avatar's own part is taken off.</summary>
        Replace = 2,
        /// <summary>Left out of the build.</summary>
        Skip = 3,
    }

    /// <summary>Recognises ears, tails, hair, horns and wings from file, object, bone and blend shape names.</summary>
    public static class PartSlots
    {
        private static readonly PartSlot[] All = { PartSlot.Ears, PartSlot.Tail, PartSlot.Hair, PartSlot.Horns, PartSlot.Wings };

        // CatEars, LEar, ear_L, TAIL01: runs of capitals, capitalised words and small words.
        private static readonly Regex Word = new Regex("[A-Z]+(?![a-z])|[A-Z]?[a-z]+");

        private const string Animal = "(cat|fox|dog|wolf|bunny|rabbit|cow|sheep|bear|tiger|mouse|dragon|demon|devil|elf|animal|kemo|neko|usa|usagi|kitsune|inu|ookami)?";
        private static readonly Regex EarWord = new Regex("^" + Animal + "(ears?|mimi)$");
        private static readonly Regex TailWord = new Regex("^" + Animal + "(tails?|shippo|sippo)$");
        private static readonly Regex HairWord = new Regex("^(front|back|side|base|long|short)?(hairs?|hairstyles?|wigs?|bangs|ahoge|ponytails?|twintails?|twinteal|pigtails?|sidetails?)$");
        private static readonly Regex HornWord = new Regex("^" + Animal + "(horns?|tsuno)$");
        private static readonly Regex WingWord = new Regex("^(angel|demon|devil|dragon|bat|fairy)?wings?$");

        // "Ear ring", "hair pin", "tail coat": things worn on or named after the part, not the part.
        private static readonly Regex NotEar = new Regex("^(rings?|phones?|cuffs?|pierces?|piercings?|muffs?|buds?|plugs?|studs?|accessor(y|ies)|acc)$");
        private static readonly Regex NotTail = new Regex("^(coats?|ribbons?|rings?|accessor(y|ies)|acc)$");
        private static readonly Regex NotHair = new Regex("^(pins?|bands?|clips?|ties?|ribbons?|ornaments?|bows?|accessor(y|ies)|acc|textures?|tex)$");
        private static readonly Regex HairTail = new Regex("^(twin|pony|pig|side)$");

        private static readonly Regex JaEar = new Regex("耳(?!飾|環|輪|栓|当)|(けも|ねこ|うさ|いぬ|きつね)みみ|(ケモ|ネコ|ウサ|イヌ|キツネ)ミミ");
        private static readonly Regex JaTail = new Regex("しっぽ|シッポ|尻尾");
        private static readonly Regex JaHair = new Regex("髪(?!飾|留|型テクスチャ)|ヘアー?(?!ー|ピン|バンド|アクセ|ゴム|クリップ)|ウィッグ|ツインテール|ポニーテール");
        private static readonly Regex JaHorn = new Regex("角(?!度|形)|ツノ");
        private static readonly Regex JaWing = new Regex("翼|羽(?!織)");

        public static PartSlot Match(string name)
        {
            if (string.IsNullOrEmpty(name)) return PartSlot.None;
            PartSlot found = PartSlot.None;
            List<string> words = new List<string>();
            foreach (Match m in Word.Matches(name)) words.Add(m.Value.ToLowerInvariant());
            for (int i = 0; i < words.Count; i++)
            {
                string w = words[i];
                string next = i + 1 < words.Count ? words[i + 1] : "";
                string before = i > 0 ? words[i - 1] : "";
                if (EarWord.IsMatch(w) && !NotEar.IsMatch(next)) found |= PartSlot.Ears;
                else if (TailWord.IsMatch(w) && !NotTail.IsMatch(next)) found |= HairTail.IsMatch(before) ? PartSlot.Hair : PartSlot.Tail;
                else if (HairWord.IsMatch(w) && !NotHair.IsMatch(next)) found |= PartSlot.Hair;
                else if (HornWord.IsMatch(w)) found |= PartSlot.Horns;
                else if (WingWord.IsMatch(w)) found |= PartSlot.Wings;
            }
            if (JaEar.IsMatch(name)) found |= PartSlot.Ears;
            if (JaTail.IsMatch(name)) found |= PartSlot.Tail;
            if (JaHair.IsMatch(name)) found |= PartSlot.Hair;
            if (JaHorn.IsMatch(name)) found |= PartSlot.Horns;
            if (JaWing.IsMatch(name)) found |= PartSlot.Wings;
            return found;
        }

        /// <summary>True when the name is about at least one of the wanted slots and no other slot.</summary>
        public static bool Only(PartSlot slots, PartSlot wanted)
        {
            return slots != PartSlot.None && (slots & ~wanted) == PartSlot.None;
        }

        public static IEnumerable<PartSlot> Each(PartSlot slots)
        {
            foreach (PartSlot s in All)
                if ((slots & s) != 0) yield return s;
        }

        /// <summary>"ears,tail" as the window writes it. Unknown words are ignored.</summary>
        public static PartSlot Parse(string text)
        {
            PartSlot result = PartSlot.None;
            foreach (string t in (text ?? "").Split(',', '+', ' '))
                foreach (PartSlot s in All)
                    if (string.Equals(t.Trim(), s.ToString(), StringComparison.OrdinalIgnoreCase)) result |= s;
            return result;
        }

        public static string Label(PartSlot slots)
        {
            List<string> names = new List<string>();
            foreach (PartSlot s in Each(slots)) names.Add(s.ToString().ToLowerInvariant());
            return names.Count == 0 ? "accessory" : string.Join(" and ", names.ToArray());
        }
    }
}
