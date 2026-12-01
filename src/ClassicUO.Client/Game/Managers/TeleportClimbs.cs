// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;

namespace ClassicUO.Game.Managers
{
    /// <summary>
    /// In Mani Ylem mod: for the buildings the Teleport cursor can't reach from where the player
    /// stands, the nearest tile it could. Pure, so it is unit-tested; a lazy sequence, so the
    /// caller decides how much of a frame it gets.
    /// </summary>
    internal static class TeleportClimbs
    {
        /// <summary>This far over the ground it is a building that is stood on, not a step or a crate.</summary>
        public const int STOREY = 10;
        /// <summary>The nearest patches only, and so many tiles of each: the rest are more of the same.</summary>
        private const int MAX_PATCHES = 8, MAX_AIMS = 24;
        /// <summary>Lines of sight to a slice.</summary>
        private const int SLICE = 12;

        internal readonly record struct Stand(int X, int Y, int Z, int Steps);

        /// <summary>Walk to From; To can be teleported to from there.</summary>
        internal readonly record struct Climb(Stand From, int X, int Y, int Z);

        /// <summary>
        /// The spots that touch are one building; one with a spot of no detour is in reach already.
        /// Stands come nearest first, so the first that sees any tile of it is the answer.
        /// </summary>
        public static IEnumerable<bool> Search(ITeleportWorld w, IReadOnlyList<TeleportSecrets.Spot> spots, IReadOnlyList<int> aims,
            IReadOnlyList<Stand> stands, List<Climb> found)
        {
            if (stands.Count == 0)
                yield break;

            List<List<int>> patches = TeleportSecrets.Patches(spots, _ => true);
            patches.RemoveAll(p => p.Exists(i => spots[i].Detour <= 0f));
            patches.Sort((a, b) => Nearest(spots, a, stands[0]).CompareTo(Nearest(spots, b, stands[0])));
            int lines = 0;

            for (int n = 0; n < patches.Count && n < MAX_PATCHES; n++)
            {
                List<int> rim = Rim(spots, patches[n]);
                Climb? climb = null;

                foreach (Stand s in stands)
                {
                    for (int k = 0; k < rim.Count && climb == null; k++)
                    {
                        TeleportSecrets.Spot t = spots[rim[k]];

                        if (Math.Max(Math.Abs(t.X - s.X), Math.Abs(t.Y - s.Y)) > TeleportRules.RANGE)
                            continue;
                        if (TeleportRules.LineOfSight(w, s.X, s.Y, s.Z + TeleportRules.EYE, t.X, t.Y, aims[rim[k]]))
                            climb = new Climb(s, t.X, t.Y, t.Z);
                        if (++lines % SLICE == 0)
                            yield return true;
                    }

                    if (climb != null)
                        break;
                }

                if (climb != null)
                    found.Add(climb.Value);
            }
        }

        private static int Nearest(IReadOnlyList<TeleportSecrets.Spot> spots, List<int> patch, Stand s)
        {
            int best = int.MaxValue;

            foreach (int i in patch)
                best = Math.Min(best, Math.Max(Math.Abs(spots[i].X - s.X), Math.Abs(spots[i].Y - s.Y)));

            return best;
        }

        /// <summary>The patch's outer tiles, thinned evenly: from below, the middle of a roof is behind its edge.</summary>
        private static List<int> Rim(IReadOnlyList<TeleportSecrets.Spot> spots, List<int> patch)
        {
            var at = new HashSet<(int, int)>();

            foreach (int i in patch)
                at.Add((spots[i].X, spots[i].Y));

            List<int> rim = patch.FindAll(i =>
                !at.Contains((spots[i].X - 1, spots[i].Y)) || !at.Contains((spots[i].X + 1, spots[i].Y))
                || !at.Contains((spots[i].X, spots[i].Y - 1)) || !at.Contains((spots[i].X, spots[i].Y + 1)));

            if (rim.Count <= MAX_AIMS)
                return rim;

            var thin = new List<int>(MAX_AIMS);

            for (int k = 0; k < MAX_AIMS; k++)
                thin.Add(rim[k * rim.Count / MAX_AIMS]);

            return thin;
        }
    }
}
