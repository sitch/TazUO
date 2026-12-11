namespace ClassicUO.Game.GameObjects
{
    /// <summary>
    /// The door items standing on one map tile within reach of a height, in the tile's own
    /// order. Looks the tile up instead of scanning every item in the world; the door scan and
    /// the movement blocks share it, so they cannot disagree on what a door is.
    /// Allocation-free; use as <c>foreach (Item door in new DoorsOnTile(map, x, y, z))</c>.
    /// </summary>
    internal struct DoorsOnTile
    {
        /// <summary>How far a door's Z may lie from the walker's: a step up or down a stair</summary>
        public const int Z_REACH = 15;

        private GameObject _next;
        private readonly int _z;

        public DoorsOnTile(Map.Map map, int x, int y, int z)
        {
            _z = z;
            Current = null;
            _next = map?.GetTile(x, y, false);

            // The lookup may hand back any object of the tile; the list is walked from its head.
            while (_next?.TPrevious != null)
                _next = _next.TPrevious;
        }

        public Item Current { get; private set; }

        public readonly DoorsOnTile GetEnumerator() => this;

        public bool MoveNext()
        {
            for (; _next != null; _next = _next.TNext)
            {
                if (_next is Item door && door.ItemData.IsDoor && door.Z - Z_REACH <= _z && door.Z + Z_REACH >= _z)
                {
                    Current = door;
                    _next = _next.TNext;

                    return true;
                }
            }

            return false;
        }
    }
}
