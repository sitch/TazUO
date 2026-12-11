// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;

namespace ClassicUO.Game.Managers
{
    /// <summary>How a mark's arrival is told: the journal line's hue, the sound, and what the line says.</summary>
    /// <param name="Hue">Journal hue.</param>
    /// <param name="Sound">Sound id; 0 for silence.</param>
    /// <param name="NewFormat">The line for a new mark; {0} is the mark's name.</param>
    /// <param name="RenamedFormat">The line for a rename ({0} the old name, {1} the new), or null to say nothing.</param>
    internal readonly record struct MarkVoice(ushort Hue, int Sound, string NewFormat = MarkVoice.NOW_ON_YOUR_MAP, string RenamedFormat = null)
    {
        public const string NOW_ON_YOUR_MAP = "{0} · now on your map";
    }

    /// <summary>
    /// World map markers the client writes itself, one CSV file per kind (houses, landmarks, traps)
    /// beside the other marker files in Data/Client: one line a place, <c>x,y,map,name,dot,colour,3</c>,
    /// the shape the world map reads (<see cref="MarkFile"/> says how the file is kept). A new place is
    /// appended, a renamed one rewritten in place, so a symlinked file stays a link; the world map open
    /// picks the change up by its own poll of the marker files.
    /// </summary>
    internal static class MapMarks
    {
        internal enum Outcome { Known, New, Renamed }

        /// <summary>One sound at most this often, so a corridor of traps or a street of houses gives one.</summary>
        private const uint SOUND_GAP_MS = 4000;

        private static readonly Dictionary<string, MarkFile> _files = new(StringComparer.OrdinalIgnoreCase);
        private static uint _lastSound;
        private static bool _sounded;

        private static string PathOf(string file) => Path.Combine(CUOEnviroment.ExecutablePath, "Data", "Client", file);

        private static MarkFile Of(string file)
        {
            if (!_files.TryGetValue(file, out MarkFile marks))
                _files[file] = marks = new MarkFile(PathOf(file));
            return marks;
        }

        /// <summary>
        /// Put <paramref name="name"/> at x,y on <paramref name="map"/> in <paramref name="file"/>.
        /// <paramref name="oldName"/> is the name it had when renamed. A <paramref name="tag"/> makes the mark
        /// the one whose name holds it, for things that can share a tile (two treasure maps' chests).
        /// </summary>
        public static Outcome Note(string file, int x, int y, int map, string name, string color, out string oldName, string tag = null) =>
            Of(file).Note(x, y, map, name, color, tag, out oldName);

        /// <summary>
        /// <see cref="Note"/>, and told in the journal when the mark is new (or renamed), with the shared
        /// sound gap. The marks file decides what is new, so a relog says nothing of what is on the map already.
        /// </summary>
        public static Outcome Announce(World world, string file, int x, int y, string name, string color, in MarkVoice voice, string tag = null)
        {
            Outcome outcome = Note(file, x, y, world.MapIndex, name, color, out string oldName, tag);

            if (outcome == Outcome.New)
                Say(world, string.Format(voice.NewFormat, name), voice.Hue, voice.Sound);
            else if (outcome == Outcome.Renamed && voice.RenamedFormat != null)
                Say(world, string.Format(voice.RenamedFormat, oldName, name), voice.Hue, 0);

            return outcome;
        }

        /// <summary>A journal line with the mark ※, and a sound unless one played within the gap.</summary>
        public static void Say(World world, string text, ushort hue, int sound)
        {
            if (sound != 0 && (!_sounded || Time.Ticks - _lastSound >= SOUND_GAP_MS))
            {
                _sounded = true;
                _lastSound = Time.Ticks;
                Client.Game.Audio?.PlaySound(sound);
            }

            GameActions.Print(world, "※ " + text, hue);
        }

        /// <summary>
        /// Whether the file holds a mark named <paramref name="name"/> within
        /// <paramref name="range"/> tiles of x,y on the map: a creature wanders round
        /// its spawner, so one mark stands for the spot.
        /// </summary>
        public static bool HasNear(string file, string name, int x, int y, int map, int range) =>
            Of(file).HasNear(name, x, y, map, range);

        /// <summary>
        /// The first mark whose name holds <paramref name="tag"/> (a map's serial,
        /// "#4001ABCD"), for a mark that must be found again by what it stands for.
        /// </summary>
        public static bool FindTagged(string file, string tag, out int x, out int y, out int map, out string name) =>
            Of(file).FindTagged(tag, out x, out y, out map, out name);

        /// <summary>Whether the file already holds a mark at x,y on the map.</summary>
        public static bool Has(string file, int x, int y, int map) => Of(file).Has(x, y, map);

        /// <summary>Changes whenever the file's marks do; a cache of what it holds is good while this is the same.</summary>
        public static int Version(string file)
        {
            MarkFile marks = Of(file);
            marks.Refresh(false);
            return marks.Version;
        }
    }
}
