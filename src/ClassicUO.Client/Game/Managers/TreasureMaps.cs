// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;

namespace ClassicUO.Game.Managers
{
    /// <summary>
    /// Where each treasure map's chest lies, on the world map. A map's spot comes only
    /// from its own pin, when it is opened (<see cref="UI.Gumps.MapGump.AddPin"/>), so
    /// the mark is written then, named for the level and tagged with the map's serial:
    /// <c>Treasure 3 adeptly #4001ABCD</c>. Once the map's tooltip says "completed by"
    /// the mark is renamed <c>Treasure 3 dug 2026-12-07 #4001ABCD</c>, so the world map
    /// keeps where the chests were and tells the open ones from the done. A map whose
    /// spot is known draws its grid border full.
    /// </summary>
    internal static class TreasureMaps
    {
        public const string FILE = "in_mani_ylem_treasure_maps.csv";
        private const string COLOR = "#FFD23F";
        private const string DUG = " dug ";

        /// <summary>RunUO's level 0 to 6, as the map's name says it.</summary>
        internal static readonly string[] LevelWords =
            { "youthful", "plainly", "expertly", "adeptly", "cleverly", "deviously", "ingeniously" };

        // serial → its mark is dug; a serial with no mark is in _unmarked. Asked every
        // frame per map in a grid, so the marks are searched once a serial and the
        // answers kept while the file holds the same marks (MapMarks.Version).
        private static readonly Dictionary<uint, bool> _known = new();
        private static readonly HashSet<uint> _unmarked = new();
        private static int _seenVersion = -1;

        private static string Tag(uint serial) => "#" + serial.ToString("X8");

        public static bool Located(uint serial) => Lookup(serial, out _);

        private static bool Lookup(uint serial, out bool dug)
        {
            SyncWithFile();
            if (_known.TryGetValue(serial, out dug))
                return true;
            if (_unmarked.Contains(serial))
                return false;
            if (!MapMarks.FindTagged(FILE, Tag(serial), out _, out _, out _, out string name))
            {
                _unmarked.Add(serial);
                return false;
            }
            dug = name.IndexOf(DUG, StringComparison.Ordinal) >= 0;
            _known[serial] = dug;
            return true;
        }

        /// <summary>Drops the answers when the file's marks have changed (a sync, a rename, a pin).</summary>
        private static void SyncWithFile()
        {
            int version = MapMarks.Version(FILE);
            if (version == _seenVersion)
                return;
            _seenVersion = version;
            _known.Clear();
            _unmarked.Clear();
        }

        /// <summary>The map's pin read: mark where its chest lies.</summary>
        public static void Pinned(World world, uint serial, int x, int y)
        {
            ItemAppraisal.Result r = ItemAppraisal.Appraise(world, serial);
            if (!r.TreasureMap || x <= 0 || y <= 0)
                return;

            int map = FacetIndex(r.MapFacet) ?? world.MapIndex;
            if (MapMarks.FindTagged(FILE, Tag(serial), out _, out _, out _, out _))
                return;   // the spot is fixed for a map's life: the first pin is it

            string level = r.MapLevel >= 0 ? r.MapLevel + " " + LevelWords[r.MapLevel] : "?";
            string name = r.MapCompleted
                ? $"Treasure {(r.MapLevel >= 0 ? r.MapLevel.ToString() : "?")}{DUG}{DateTime.Now:yyyy-MM-dd} {Tag(serial)}"
                : $"Treasure {level} {Tag(serial)}";
            MapMarks.Note(FILE, x, y, map, name, COLOR, out _, Tag(serial));
        }

        /// <summary>The map says "completed by": rename its mark, once.</summary>
        public static void Dug(uint serial)
        {
            if (!Lookup(serial, out bool dug) || dug)
                return;
            _known[serial] = true;
            if (!MapMarks.FindTagged(FILE, Tag(serial), out int x, out int y, out int map, out string name))
                return;
            // "Treasure 3 adeptly #…" → "Treasure 3 dug 2026-12-07 #…"
            string[] words = name.Split(' ');
            string level = words.Length > 1 ? words[1] : "?";
            MapMarks.Note(FILE, x, y, map, $"Treasure {level}{DUG}{DateTime.Now:yyyy-MM-dd} {Tag(serial)}", COLOR, out _, Tag(serial));
        }

        private static int? FacetIndex(string facet) => facet switch
        {
            "felucca" => 0,
            "trammel" => 1,
            "ilshenar" => 2,
            "malas" => 3,
            "tokuno" => 4,
            _ => null,
        };

        public static void Clear()
        {
            _known.Clear();
            _unmarked.Clear();
            _seenVersion = -1;
        }
    }
}
