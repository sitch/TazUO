// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using ClassicUO.Utility.Logging;

namespace ClassicUO.Game.Managers
{
    /// <summary>
    /// One world map marker CSV the client writes into: a line a place, <c>x,y,map,name,icon,colour,zoom</c>.
    /// The file is the truth and other writers touch it (a sync merging another machine's rows, a script,
    /// the world map's editor), so it is re-read whenever its stamp (mtime and length) has changed, at
    /// most every <see cref="CHECK_MS"/> for a read and always before a write. A write touches only its own
    /// line: a new mark is appended, a renamed one has its name replaced in place, and every other line,
    /// whatever it holds, is kept as it was. Not thread safe: main thread only.
    /// </summary>
    internal sealed class MarkFile
    {
        private sealed class Mark
        {
            public int X, Y, Map;
            public string Name;
        }

        /// <summary>How often a read looks at the file's stamp.</summary>
        private const long CHECK_MS = 2000;
        private const string NO_STAMP = "?";

        private readonly string _path;
        private readonly List<Mark> _all = new();
        private readonly Dictionary<(int, int, int), List<Mark>> _at = new();
        /// <summary>The file's stamp when last read; null before the first read.</summary>
        private string _stamp;
        private long _checkedAt;

        public MarkFile(string path) => _path = path;

        /// <summary>Counts every change to what the file holds, ours or another writer's.</summary>
        public int Version { get; private set; }

        /// <summary>The name as it is written: no comma, which the format has no quoting for, and no line break.</summary>
        public static string Clean(string name) =>
            (name ?? string.Empty).Replace(',', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();

        /// <summary>
        /// Puts <paramref name="name"/> at x,y on <paramref name="map"/>. With a <paramref name="tag"/> the mark
        /// is the one whose name holds the tag, so two things at one tile are two marks; without, the one at the tile.
        /// <paramref name="oldName"/> is the name it had when renamed.
        /// </summary>
        public MapMarks.Outcome Note(int x, int y, int map, string name, string color, string tag, out string oldName)
        {
            oldName = null;
            name = Clean(name);
            if (name.Length == 0)
                return MapMarks.Outcome.Known;

            Refresh(false);
            Mark known = Find(x, y, map, tag);
            if (known != null && known.Name == name)
                return MapMarks.Outcome.Known;

            // About to write: be sure of what the file holds now.
            Refresh(true);
            known = Find(x, y, map, tag);
            if (known != null && known.Name == name)
                return MapMarks.Outcome.Known;

            if (known != null)
            {
                oldName = known.Name;
                Rename(known, name);
                return MapMarks.Outcome.Renamed;
            }

            Append(new Mark { X = x, Y = y, Map = map, Name = name }, color);
            return MapMarks.Outcome.New;
        }

        /// <summary>Whether a mark named <paramref name="name"/> (as a prefix) lies within <paramref name="range"/> tiles of x,y.</summary>
        public bool HasNear(string name, int x, int y, int map, int range)
        {
            Refresh(false);
            foreach (Mark mark in _all)
            {
                if (mark.Map == map && Math.Max(Math.Abs(mark.X - x), Math.Abs(mark.Y - y)) <= range
                    && mark.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>The first mark whose name holds <paramref name="tag"/>.</summary>
        public bool FindTagged(string tag, out int x, out int y, out int map, out string name)
        {
            Refresh(false);
            foreach (Mark mark in _all)
            {
                if (mark.Name.IndexOf(tag, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    (x, y, map, name) = (mark.X, mark.Y, mark.Map, mark.Name);
                    return true;
                }
            }

            x = y = map = 0;
            name = null;
            return false;
        }

        public bool Has(int x, int y, int map)
        {
            Refresh(false);
            return _at.ContainsKey((x, y, map));
        }

        /// <summary>Re-reads the file if its stamp has changed; a read that is not forced looks at most every <see cref="CHECK_MS"/>.</summary>
        public void Refresh(bool force)
        {
            long now = Environment.TickCount64;
            if (!force && _stamp != null && now - _checkedAt < CHECK_MS)
                return;
            _checkedAt = now;

            string stamp = StampOf();
            if (stamp == _stamp)
                return;

            _stamp = stamp;
            ReadAll();
        }

        private Mark Find(int x, int y, int map, string tag)
        {
            if (!_at.TryGetValue((x, y, map), out List<Mark> here))
                return null;

            foreach (Mark mark in here)
            {
                if (tag == null || mark.Name.IndexOf(tag, StringComparison.OrdinalIgnoreCase) >= 0)
                    return mark;
            }

            return null;
        }

        private string StampOf()
        {
            try
            {
                var info = new FileInfo(_path);
                return info.Exists ? info.LastWriteTimeUtc.Ticks + "/" + info.Length : "none";
            }
            catch
            {
                return "error";
            }
        }

        private void ReadAll()
        {
            _all.Clear();
            _at.Clear();
            Version++;

            try
            {
                if (!File.Exists(_path))
                    return;

                foreach (string line in File.ReadAllLines(_path))
                {
                    if (TryParse(line, out int x, out int y, out int map, out string name, out _))
                        Add(new Mark { X = x, Y = y, Map = map, Name = name });
                }
            }
            catch (Exception e)
            {
                Log.Warn($"MapMarks: can't read {_path}: {e.Message}");
            }
        }

        private void Add(Mark mark)
        {
            _all.Add(mark);
            if (!_at.TryGetValue((mark.X, mark.Y, mark.Map), out List<Mark> here))
                _at[(mark.X, mark.Y, mark.Map)] = here = new List<Mark>(1);
            here.Add(mark);
        }

        private static bool TryParse(string line, out int x, out int y, out int map, out string name, out string rest)
        {
            x = y = map = 0;
            name = rest = null;
            string[] fields = line.Split(',');
            if (fields.Length < 4 || !int.TryParse(fields[0], out x) || !int.TryParse(fields[1], out y) || !int.TryParse(fields[2], out map))
                return false;

            name = fields[3];
            rest = fields.Length > 4 ? string.Join(',', fields, 4, fields.Length - 4) : null;
            return true;
        }

        private void Append(Mark mark, string color)
        {
            Add(mark);
            Version++;

            try
            {
                // A last line with no newline would take the new mark onto its own end.
                string lead = EndsMidLine() ? "\n" : string.Empty;
                File.AppendAllText(_path, $"{lead}{mark.X},{mark.Y},{mark.Map},{mark.Name},dot,{color},3\n");
                _stamp = NO_STAMP;
            }
            catch (Exception e)
            {
                Log.Warn($"MapMarks: can't append to {_path}: {e.Message}");
            }
        }

        private bool EndsMidLine()
        {
            using var stream = new FileStream(_path, FileMode.OpenOrCreate, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length == 0)
                return false;
            stream.Seek(-1, SeekOrigin.End);
            return stream.ReadByte() != '\n';
        }

        /// <summary>Replaces the name on every line of the file that holds this place (and tag); the rest of each line stays.</summary>
        private void Rename(Mark mark, string name)
        {
            string was = mark.Name;
            mark.Name = name;
            Version++;

            try
            {
                string[] lines = File.ReadAllLines(_path);
                bool changed = false;

                for (int i = 0; i < lines.Length; i++)
                {
                    if (!TryParse(lines[i], out int x, out int y, out int map, out string lineName, out string rest)
                        || x != mark.X || y != mark.Y || map != mark.Map || lineName != was)
                        continue;

                    lines[i] = $"{x},{y},{map},{name}" + (rest != null ? "," + rest : string.Empty);
                    changed = true;
                }

                if (changed)
                    File.WriteAllText(_path, string.Join("\n", lines) + "\n");
                _stamp = NO_STAMP;
            }
            catch (Exception e)
            {
                Log.Warn($"MapMarks: can't write {_path}: {e.Message}");
            }
        }
    }
}
