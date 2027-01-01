using System;
using System.Collections.Generic;
using System.Linq;

namespace Miffin.AvatarAssembler
{
    /// <summary>
    /// Decides which of the found avatars a part goes on. An avatar folder often holds a second package that only looks
    /// like an avatar (a body add-on, for example), so as soon as one avatar has a known name, packages without one don't
    /// count. No Unity types: tests/parts compiles this.
    /// </summary>
    public static class PartAssignment
    {
        public static string IdOf(LibraryItem avatar) => avatar.bases.FirstOrDefault() ?? avatar.DisplayName;

        /// <summary>The avatars that parts can go on without naming them.</summary>
        public static List<string> Main(IReadOnlyCollection<LibraryItem> avatars)
        {
            var named = avatars.Where(a => a.bases.Count > 0).ToList();
            return (named.Count > 0 ? named : avatars.ToList()).Select(IdOf).ToList();
        }

        /// <param name="picked">The person chose this part under Extra parts.</param>
        public static bool GoesOn(LibraryItem part, string avatarId, List<string> main, bool picked)
        {
            if (part.bases.Contains(avatarId, StringComparer.OrdinalIgnoreCase)) return true;
            if (!main.Contains(avatarId, StringComparer.OrdinalIgnoreCase)) return false;
            // It names no avatar: clear when there is one. With several, only a part picked by hand goes on them all.
            if (part.bases.Count == 0) return main.Count == 1 || picked;
            // Made for another avatar: still goes on when it was picked by hand and there is only one to put it on.
            return picked && main.Count == 1;
        }
    }
}
