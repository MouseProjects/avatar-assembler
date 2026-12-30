using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Miffin.AvatarAssembler
{
    [Flags]
    public enum Underwear { None = 0, Top = 1, Bottom = 2, Both = 3 }

    /// <summary>
    /// Recognises underwear by mesh name. An avatar's own underwear counts as its body and stays on, except under an
    /// outfit that brings its own: two different ones show past each other. No Unity types: tests/parts compiles this.
    /// </summary>
    public static class UnderwearNames
    {
        // NeolBra, bra_01, BRA: runs of capitals, capitalised words and small words.
        private static readonly Regex Word = new Regex("[A-Z]+(?![a-z])|[A-Z]?[a-z]+");
        private static readonly Regex TopWord = new Regex("^(bras?|bralettes?|brassieres?)$");
        private static readonly Regex BottomWord = new Regex("^(pant(y|ies|ie)|thongs?)$");
        private static readonly Regex PantsWord = new Regex("^pants?$");
        private static readonly Regex BothWord = new Regex("^(underwear|lingerie)$");
        private static readonly Regex SwimWord = new Regex("^(bikinis?|swimsuits?|swimwear|leotards?|bodysuits?)$");
        private static readonly Regex JaTop = new Regex("ブラ(?!ウス|ック|ウン|シ)");
        private static readonly Regex JaBottom = new Regex("パンティ(?!ー?ストッキング)|ショーツ");

        /// <param name="besideBra">A bra sits next to it: then "Pants" is panties, otherwise it is trousers.</param>
        public static Underwear Match(string name, bool besideBra)
        {
            var found = Underwear.None;
            foreach (var w in Words(name))
            {
                if (TopWord.IsMatch(w)) found |= Underwear.Top;
                else if (BottomWord.IsMatch(w) || (besideBra && PantsWord.IsMatch(w))) found |= Underwear.Bottom;
                else if (BothWord.IsMatch(w)) found |= Underwear.Both;
            }
            if (JaTop.IsMatch(name ?? "")) found |= Underwear.Top;
            if (JaBottom.IsMatch(name ?? "") || (besideBra && (name ?? "").Contains("パンツ"))) found |= Underwear.Bottom;
            if ((name ?? "").Contains("下着")) found |= Underwear.Both;
            return found;
        }

        /// <summary>What an outfit with these meshes brings itself. Swimwear and bodysuits stand in for underwear too.</summary>
        public static Underwear BroughtBy(IEnumerable<string> meshNames)
        {
            var names = meshNames.ToList();
            var bra = names.Any(n => (Match(n, false) & Underwear.Top) != 0);
            var found = Underwear.None;
            foreach (var n in names)
            {
                found |= Match(n, bra);
                var words = Words(n).ToList();
                if (!words.Any(SwimWord.IsMatch) && !n.Contains("水着") && !n.Contains("ビキニ")) continue;
                if (words.Contains("top")) found |= Underwear.Top;
                else if (words.Contains("bottom") || words.Contains("bottoms")) found |= Underwear.Bottom;
                else found |= Underwear.Both;
            }
            return found;
        }

        private static IEnumerable<string> Words(string name) => Word.Matches(name ?? "").Cast<Match>().Select(m => m.Value.ToLowerInvariant());
    }
}
