// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using ClassicUO.Game.UI.Gumps;
using ClassicUO.Utility.Logging;

namespace ClassicUO.Game.Managers
{
    /// <summary>
    /// Where the towns are, for the loose-item highlight: the guard zones the world map
    /// already draws (Data/Client, named by the palette's loose.zones). The polygons
    /// trace tile corners around the union of RunUO's end-exclusive rects, so a tile is
    /// in when its centre is. The file is read as the world map reads it
    /// (<see cref="WorldMapGump.ZonesFile"/>) and re-read when it changes. A file that
    /// fails to parse is not retried until it changes again.
    /// </summary>
    internal static class TownZones
    {
        private sealed class Zone
        {
            public int MinX, MinY, MaxX, MaxY;
            public int[] Xs, Ys;
        }

        /// <summary>How often the file's mtime is looked at.</summary>
        private const uint CHECK_MS = 2000;
        /// <summary>Tiles remembered; a full cache is dropped and refilled, not trimmed.</summary>
        private const int CACHE_MAX = 16384;

        private static Zone[] _zones = Array.Empty<Zone>();
        private static int _map = -1;
        private static string _path;
        private static DateTime _mtime;
        private static uint _nextCheck;

        /// <summary>How many times a file has been parsed; a test's way to see that a bad file is left alone.</summary>
        internal static int Parses { get; private set; }

        internal static int ZoneCount => _zones.Length;
        private static readonly Dictionary<long, bool> _cache = new();

        /// <summary>True when the tile lies in a guard zone of this map.</summary>
        public static bool Contains(int map, int x, int y)
        {
            MaybeReload();
            if (map != _map || _zones.Length == 0)
                return false;

            long key = ((long)x << 32) | (uint)y;
            if (_cache.TryGetValue(key, out bool hit))
                return hit;

            hit = false;
            foreach (Zone z in _zones)
            {
                if (x < z.MinX || x >= z.MaxX || y < z.MinY || y >= z.MaxY)
                    continue;
                if (Inside(z.Xs, z.Ys, x + 0.5, y + 0.5))
                {
                    hit = true;
                    break;
                }
            }

            if (_cache.Count >= CACHE_MAX)
                _cache.Clear();
            _cache[key] = hit;
            return hit;
        }

        /// <summary>Even-odd ray cast.</summary>
        internal static bool Inside(int[] xs, int[] ys, double px, double py)
        {
            bool inside = false;
            for (int i = 0, j = xs.Length - 1; i < xs.Length; j = i++)
            {
                if ((ys[i] > py) != (ys[j] > py)
                    && px < (double)(xs[j] - xs[i]) * (py - ys[i]) / (ys[j] - ys[i]) + xs[i])
                    inside = !inside;
            }
            return inside;
        }

        private static void MaybeReload()
        {
            if (Time.Ticks < _nextCheck)
                return;
            _nextCheck = Time.Ticks + CHECK_MS;

            Refresh(Path.Combine(CUOEnviroment.ExecutablePath, "Data", "Client", AppraisalPalette.LooseZones));
        }

        /// <summary>Reads <paramref name="path"/> when it is new or has changed since the last look.</summary>
        internal static void Refresh(string path)
        {
            try
            {
                if (!File.Exists(path))
                {
                    Forget(path, default);
                    return;
                }

                DateTime mtime = File.GetLastWriteTimeUtc(path);
                if (path == _path && mtime == _mtime)
                    return;

                // Recorded before the parse, so a file that fails is looked at again only once it changes.
                _path = path;
                _mtime = mtime;

                try
                {
                    Parses++;
                    Load(path);
                }
                catch (Exception e)
                {
                    Log.Warn($"town zones: {path}: {e.Message}");
                    Forget(path, mtime);
                }
            }
            catch (Exception e)
            {
                Log.Warn($"town zones: {path}: {e.Message}");
                Forget(path, default);
            }
        }

        /// <summary>No zones; <paramref name="mtime"/> is the file's, so an unchanged bad file is not read again.</summary>
        private static void Forget(string path, DateTime mtime)
        {
            _zones = Array.Empty<Zone>();
            _map = -1;
            _path = path;
            _mtime = mtime;
            _cache.Clear();
        }

        private static void Load(string path)
        {
            WorldMapGump.ZonesFile file = JsonSerializer.Deserialize(File.ReadAllText(path), ZonesJsonContext.Default.ZonesFile);

            var zones = new List<Zone>();
            foreach (WorldMapGump.ZonesFileZoneData data in file?.Zones ?? new List<WorldMapGump.ZonesFileZoneData>())
            {
                Zone zone = Parse(data.Polygon);
                if (zone != null)
                    zones.Add(zone);
            }

            _zones = zones.ToArray();
            _map = file?.MapIndex ?? 0;
            _cache.Clear();
        }

        /// <summary>A zone from a world map polygon, or null when it has fewer than three corners.</summary>
        private static Zone Parse(List<List<int>> polygon)
        {
            var xs = new List<int>();
            var ys = new List<int>();

            foreach (List<int> point in polygon ?? new List<List<int>>())
            {
                if (point == null || point.Count < 2)
                    continue;
                xs.Add(point[0]);
                ys.Add(point[1]);
            }

            if (xs.Count < 3)
                return null;

            var zone = new Zone { Xs = xs.ToArray(), Ys = ys.ToArray(), MinX = int.MaxValue, MinY = int.MaxValue, MaxX = int.MinValue, MaxY = int.MinValue };
            for (int i = 0; i < zone.Xs.Length; i++)
            {
                zone.MinX = Math.Min(zone.MinX, zone.Xs[i]);
                zone.MaxX = Math.Max(zone.MaxX, zone.Xs[i]);
                zone.MinY = Math.Min(zone.MinY, zone.Ys[i]);
                zone.MaxY = Math.Max(zone.MaxY, zone.Ys[i]);
            }
            return zone;
        }
    }
}
