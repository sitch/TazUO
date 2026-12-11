using System;

namespace ClassicUO.Game.GameObjects
{
    /// <summary>
    /// Where the player's auto-open looks for a door: the tiles ahead, nearest the facing first.
    /// Pure geometry; <see cref="DoorsOnTile"/> reads the tiles.
    /// </summary>
    internal static class DoorScan
    {
        // Offset vector indexed by (Direction & Direction.Mask). Matches the Pathfinder
        // _offsetX/Y tables.
        private static readonly int[] OffsetX = { 0, 1, 1, 1, 0, -1, -1, -1 };
        private static readonly int[] OffsetY = { -1, -1, 0, 1, 1, 1, 0, -1 };

        /// <summary>The most tiles <see cref="ForwardOffsets"/> returns</summary>
        public const int MAX_OFFSETS = 3;

        /// <summary>
        /// The tiles of the forward half-plane (dx*fdx + dy*fdy > 0: three of the eight around the
        /// player, for a cardinal or a diagonal facing alike), the one straight ahead first.
        /// The order decides which door a scan clicks when more than one is closed, so a restricted
        /// scan (<paramref name="aheadOnly"/>) always picks what the full one would pick first.
        /// </summary>
        /// <param name="facing">The player's direction index, 0 to 7</param>
        /// <param name="aheadOnly">Only the tile straight ahead</param>
        /// <param name="into">Receives the offsets; at least <see cref="MAX_OFFSETS"/> long</param>
        /// <returns>How many offsets were written</returns>
        public static int ForwardOffsets(int facing, bool aheadOnly, Span<(int Dx, int Dy)> into)
        {
            int fdx = OffsetX[facing];
            int fdy = OffsetY[facing];

            into[0] = (fdx, fdy);

            if (aheadOnly)
                return 1;

            int count = 1;

            for (int i = 0; i < OffsetX.Length; i++)
            {
                int dx = OffsetX[i];
                int dy = OffsetY[i];

                if (i != facing && dx * fdx + dy * fdy > 0)
                    into[count++] = (dx, dy);
            }

            return count;
        }
    }
}
