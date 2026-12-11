// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;

namespace ClassicUO.Game.Managers
{
    /// <summary>Why a destination would be missed.</summary>
    internal enum TeleportSecret : byte
    {
        None,
        /// <summary>A few tiles nobody can walk to: a ledge, a roof corner, a gap in a wall.</summary>
        Ledge,
        /// <summary>Behind something drawn over it, and a long way round or no way at all on foot.</summary>
        Hidden,
        /// <summary>A few tiles seen through a gap, the long way round on foot.</summary>
        Gap,
        /// <summary>Up on a building: a roof, a wall, an upper floor.</summary>
        Building,
    }

    /// <summary>
    /// In Mani Ylem mod: which of the Teleport cursor's destinations are not obvious. Pure, so it
    /// is unit-tested; what is hidden on screen is the scene's to say.
    /// </summary>
    internal static class TeleportSecrets
    {
        /// <summary>A patch that no walk reaches is a find up to this size; past it, it is a field behind a fence.</summary>
        public const int LEDGE_TILES = 6;
        /// <summary>This far round (<see cref="TeleportTargets.Destination.Detour"/>), a tile is no longer on the way anywhere.</summary>
        public const float FAR_ROUND = 0.5f;
        /// <summary>Two standing heights nearer than this are one level: a stair and its foot.</summary>
        public const int LEVEL = 6;

        internal readonly record struct Spot(int X, int Y, int Z, int Walk, float Detour, bool Hidden, bool Building = false);

        public static TeleportSecret[] Classify(IReadOnlyList<Spot> spots)
        {
            var secrets = new TeleportSecret[spots.Count];

            for (int i = 0; i < spots.Count; i++)
            {
                if (spots[i].Building)
                    secrets[i] = TeleportSecret.Building;
            }

            foreach (List<int> patch in Patches(spots, i => spots[i].Walk < 0 && !spots[i].Building))
            {
                foreach (int i in patch)
                    secrets[i] = patch.Count <= LEDGE_TILES ? TeleportSecret.Ledge : TeleportSecret.None;
            }

            foreach (List<int> patch in Patches(spots, i => Far(spots[i]) && !spots[i].Building))
            {
                bool gap = patch.Count <= LEDGE_TILES && !Beside(spots, patch);

                foreach (int i in patch)
                {
                    if (secrets[i] != TeleportSecret.None)
                        continue;
                    if (spots[i].Hidden)
                        secrets[i] = TeleportSecret.Hidden;
                    else if (gap)
                        secrets[i] = TeleportSecret.Gap;
                }
            }

            return secrets;
        }

        private static bool Far(in Spot s) => s.Walk < 0 || s.Detour >= FAR_ROUND;

        /// <summary>The patch touches ground that is plainly reached: the end of a strip, not a place of its own.</summary>
        private static bool Beside(IReadOnlyList<Spot> spots, List<int> patch)
        {
            foreach (Spot other in spots)
            {
                if (Far(other))
                    continue;

                foreach (int i in patch)
                {
                    if (Math.Abs(other.X - spots[i].X) <= 1 && Math.Abs(other.Y - spots[i].Y) <= 1 && Math.Abs(other.Z - spots[i].Z) <= LEVEL)
                        return true;
                }
            }

            return false;
        }

        /// <summary>The spots that touch, on one level, corners included.</summary>
        public static List<List<int>> Patches(IReadOnlyList<Spot> spots, Func<int, bool> wanted)
        {
            var at = new Dictionary<(int, int), List<int>>();
            var patches = new List<List<int>>();
            var seen = new HashSet<int>();

            for (int i = 0; i < spots.Count; i++)
            {
                if (!wanted(i))
                    continue;
                if (!at.TryGetValue((spots[i].X, spots[i].Y), out List<int> here))
                    at[(spots[i].X, spots[i].Y)] = here = new List<int>(1);
                here.Add(i);
            }

            for (int i = 0; i < spots.Count; i++)
            {
                if (!wanted(i) || !seen.Add(i))
                    continue;

                var patch = new List<int> { i };

                for (int n = 0; n < patch.Count; n++)
                {
                    Spot s = spots[patch[n]];

                    for (int dx = -1; dx <= 1; dx++)
                    {
                        for (int dy = -1; dy <= 1; dy++)
                        {
                            if (!at.TryGetValue((s.X + dx, s.Y + dy), out List<int> near))
                                continue;

                            foreach (int other in near)
                            {
                                if (Math.Abs(spots[other].Z - s.Z) <= LEVEL && seen.Add(other))
                                    patch.Add(other);
                            }
                        }
                    }
                }

                patches.Add(patch);
            }

            return patches;
        }

        /// <summary>The spot of a patch nearest its middle: where its star goes.</summary>
        public static int Middle(IReadOnlyList<Spot> spots, List<int> patch)
        {
            double mx = 0, my = 0;

            foreach (int i in patch)
            {
                mx += spots[i].X;
                my += spots[i].Y;
            }

            mx /= patch.Count;
            my /= patch.Count;
            int best = patch[0];
            double least = double.MaxValue;

            foreach (int i in patch)
            {
                double dx = spots[i].X - mx, dy = spots[i].Y - my, d = dx * dx + dy * dy;

                if (d < least)
                    (best, least) = (i, d);
            }

            return best;
        }
    }
}
