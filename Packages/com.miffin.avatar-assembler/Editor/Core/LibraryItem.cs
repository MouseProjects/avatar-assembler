using System;
using System.Collections.Generic;

namespace Miffin.AvatarAssembler
{
    /// <summary>A prefab found inside a .unitypackage. The GUID is stable across Unity projects.</summary>
    [Serializable]
    public class PackagePrefab
    {
        public string guid;
        public string assetPath;
    }

    /// <summary>One downloaded package (.unitypackage or .zip) in the asset library.</summary>
    [Serializable]
    public class LibraryItem
    {
        /// <summary>Path relative to the library root, with forward slashes. Used as the item's id.</summary>
        public string relativePath;
        public string fileName;
        public string extension;
        public long sizeBytes;
        public long lastWriteUtcTicks;

        public AssetKind kind;
        /// <summary>True when the user picked the kind by hand; rescans keep it.</summary>
        public bool kindSetByUser;

        /// <summary>Base body ids this item is for (a base names itself, an outfit names the bases it supports).</summary>
        public List<string> bases = new List<string>();
        public bool basesSetByUser;

        /// <summary>For zips: .unitypackage entries found inside.</summary>
        public List<string> innerPackages = new List<string>();

        /// <summary>Filled after the item has been imported once.</summary>
        public List<PackagePrefab> prefabs = new List<PackagePrefab>();

        public string note;

        /// <summary>
        /// Set for a part picked from another folder than the library root: where the package really is.
        /// Its relativePath is then only an id ("Extra parts/&lt;hash&gt;/&lt;file&gt;").
        /// </summary>
        public string absolutePath;
        /// <summary>The body parts it can stand in for, and what the person chose to do with it.</summary>
        public PartSlot partSlots;
        public PartMode partMode;

        public bool IsZip => string.Equals(extension, ".zip", StringComparison.OrdinalIgnoreCase);

        public string DisplayName
        {
            get
            {
                var dot = fileName.LastIndexOf('.');
                return dot > 0 ? fileName.Substring(0, dot) : fileName;
            }
        }
    }
}
