// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Game.GameObjects;

namespace ClassicUO.Game.Managers
{
    /// <summary>Walks the objects stacked on a map tile.</summary>
    internal static class TileObjects
    {
        /// <summary>
        /// The lowest object on the tile (the one every <see cref="GameObject.TNext"/> chain starts from),
        /// or null; the map hands out the head of the list, which is the topmost.
        /// </summary>
        public static GameObject First(World world, int x, int y)
        {
            GameObject obj = world.Map.GetTile(x, y, false);

            while (obj?.TPrevious != null)
                obj = obj.TPrevious;

            return obj;
        }
    }
}
