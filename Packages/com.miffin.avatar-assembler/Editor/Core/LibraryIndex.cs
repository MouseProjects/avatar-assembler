using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Miffin.AvatarAssembler
{
    /// <summary>Cached result of the last library scan, plus the user's corrections.</summary>
    [Serializable]
    public class LibraryIndex
    {
        public string libraryRoot;
        public long scannedAtUtcTicks;
        public List<LibraryItem> items = new List<LibraryItem>();

        [NonSerialized] private Dictionary<string, LibraryItem> _lookup;

        private static LibraryIndex _instance;

        public static string FilePath => Path.Combine(AssemblerSettings.DataFolder, "library.json");

        public static LibraryIndex Instance
        {
            get
            {
                if (_instance == null) _instance = Load();
                return _instance;
            }
        }

        public static LibraryIndex Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var loaded = JsonUtility.FromJson<LibraryIndex>(File.ReadAllText(FilePath));
                    if (loaded != null) return loaded;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Avatar Assembler] Could not read library index, starting empty: " + e.Message);
            }
            return new LibraryIndex();
        }

        public void Save()
        {
            _lookup = null;
            File.WriteAllText(FilePath, JsonUtility.ToJson(this, true));
        }

        public static void Replace(LibraryIndex index)
        {
            _instance = index;
            index.Save();
        }

        public LibraryItem Find(string relativePath)
        {
            if (string.IsNullOrEmpty(relativePath)) return null;
            if (_lookup == null)
            {
                _lookup = new Dictionary<string, LibraryItem>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in items)
                    if (item != null && item.relativePath != null) _lookup[item.relativePath] = item;
            }
            _lookup.TryGetValue(relativePath, out var found);
            return found;
        }

        public DateTime ScannedAt => scannedAtUtcTicks == 0
            ? DateTime.MinValue
            : new DateTime(scannedAtUtcTicks, DateTimeKind.Utc).ToLocalTime();
    }
}
