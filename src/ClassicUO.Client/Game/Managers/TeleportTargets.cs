// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers.SpellVisualRange;
using ClassicUO.Utility.Logging;

namespace ClassicUO.Game.Managers
{
    /// <summary>
    /// In Mani Ylem mod: while the Teleport spell's cursor is up, which tiles the server would
    /// take (<see cref="TeleportRules"/> over the client's own map), and which of those the
    /// player could have walked to (a flood of <see cref="Pathfinder.CanWalk"/> steps), so the
    /// ones only a teleport reaches stand out. Drawn by <see cref="Scenes.GameScene"/>.
    ///
    /// Every teleport the server answers is written to Data/Client/in_mani_ylem_teleports.jsonl
    /// with what was predicted, so a rule this shard changed shows up as a mismatch.
    /// </summary>
    internal sealed class TeleportTargets : ITeleportWorld
    {
        public const int SPELL_ID = 22;
        public const string LOG_FILE = "in_mani_ylem_teleports.jsonl";

        /// <summary>Doors open, people move: how long a set of verdicts stands while the player does not.</summary>
        private const uint REFRESH_MS = 250;
        /// <summary>The walk flood, dearer than the verdicts, is redone this often (and on every step).</summary>
        private const uint FLOOD_MS = 2000;
        /// <summary>Reaches past the spell's range, so a short detour round a wall counts as a walk.</summary>
        private const int FLOOD_RADIUS = TeleportRules.RANGE + 8;
        private const int OUTCOME_MS = 3000;
        /// <summary>A 3rd circle cursor opens a second after the words; the rest is for a bad connection.</summary>
        private const uint CURSOR_AFTER_WORDS_MS = 4000;
        /// <summary>Spell.CastTimer: Target.BeginTimeout( 30 s ).</summary>
        internal const float CURSOR_SEC = 30f;

        public static TeleportTargets Instance { get; } = new();

        internal readonly struct Destination
        {
            public Destination(GameObject obj, int z, int walk)
            {
                Object = obj;
                Z = z;
                Walk = walk;
            }

            /// <summary>The object a click would target.</summary>
            public readonly GameObject Object;
            public readonly int Z;
            /// <summary>Steps on foot, or -1 where only the teleport gets there.</summary>
            public readonly int Walk;
        }

        private sealed class Cell
        {
            public readonly List<TeleportPiece> Pieces = new();
            public ushort LandId;
            public bool LandImpassable;
            public bool House;
        }

        private struct Attempt
        {
            public bool Set;
            public uint At;
            public int FromX, FromY, FromZ, X, Y, Z;
            public TeleportVerdict Said;
            public string Aim;
        }

        private World _world;
        private readonly Dictionary<(int, int), Cell> _cells = new();
        private readonly Dictionary<(int x, int y), List<(int z, int steps)>> _walk = new();
        private readonly Queue<(int x, int y, sbyte z, int steps)> _queue = new();
        private readonly HashSet<(int, int, int)> _seen = new();
        private readonly List<Destination> _destinations = new();
        private readonly Dictionary<(int x, int y), int> _okZ = new();
        private (int x, int y, int z, int map) _at;
        private uint _judgedAt, _floodedAt;
        private bool _valid;

        private uint _cursorCount, _openedAt, _wordsAt;
        private int _wordsSpell;
        private bool _cursorTeleports;

        private bool _wasActive;
        private (uint serial, int x, int y, int z, ushort graphic) _targetBefore;
        private Attempt _attempt;

        private TeleportTargets() { }

        public IReadOnlyList<Destination> Destinations => _destinations;

        /// <summary>The Teleport cursor is up and the overlay is on, so the flat range tint stands aside.</summary>
        public bool Active => _wasActive;

        /// <summary>Seconds the server has had the cursor open, as seen here.</summary>
        public float Age => (Time.Ticks - _openedAt) / 1000f;

        /// <summary>
        /// Whether the cursor now up is Teleport's. The client's own cast tracking can't say: it
        /// gives every spell 10 s from its power words, and drops a cast at any change of hit
        /// points, while the server holds the cursor for 30 s or more whatever happens to them.
        /// So the words name the spell, the next cursor is its, and it stays so until that cursor
        /// goes or another opens.
        /// </summary>
        private bool CursorIsTeleports(World world)
        {
            TargetManager targets = world.TargetManager;
            uint count = targets.ServerCursorCount;

            if (count != _cursorCount)
            {
                _cursorCount = count;
                _openedAt = Time.Ticks;
                _cursorTeleports = _wordsSpell == SPELL_ID
                    && Time.Ticks - _wordsAt < CURSOR_AFTER_WORDS_MS
                    && SpellVisualRangeManager.Instance.LastCastFailedTick < _wordsAt;
                // One cursor to a cast.
                _wordsSpell = 0;
            }

            if (!targets.IsTargeting)
                _cursorTeleports = false;

            return _cursorTeleports && targets.TargetingState == CursorTarget.Position;
        }

        /// <summary>
        /// The player's power words, whichever spell's: a second cast ends the first on the server.
        /// Read here, not from SpellCastBegin, which a recast of the same spell does not raise.
        /// </summary>
        public void OnRawMessage(object sender, MessageEventArgs e)
        {
            if (_world?.Player == null || !ReferenceEquals(e.Parent, _world.Player) || string.IsNullOrEmpty(e.Text))
                return;

            int spell = SpellVisualRangeManager.Instance.SpellOfWords(e.Text);

            if (spell != 0)
            {
                _wordsSpell = spell;
                _wordsAt = Time.Ticks;
            }
        }

        /// <summary>
        /// How much of the cursor's life is left, 1 to 0. The server's timer is 30 s, looked at
        /// every 5 (RunUO's FiveSeconds priority), so it goes somewhere in 30 to 35: measured 31.2
        /// and 32.2 on 2026-11-30. 0 is "it may go any moment", not "gone".
        /// </summary>
        public float Remaining => RemainingAt(Age);

        internal static float RemainingAt(float age) => Math.Clamp(1f - age / CURSOR_SEC, 0f, 1f);

        /// <summary>Once a frame, before the tiles are drawn. True while there is something to draw.</summary>
        public bool Update(World world)
        {
            // The cursor is followed even with the overlay off, or a stale one could be taken for Teleport's.
            bool active = world?.Player != null && world.Map != null && CursorIsTeleports(world)
                && ProfileManager.CurrentProfile?.ShowTeleportTargets == true;
            _world = world;

            if (world?.Player == null || world.Map == null)
            {
                _wasActive = false;
                _attempt.Set = false;
                Clear();
                return false;
            }

            if (active && !_wasActive)
                _targetBefore = LastTarget();
            else if (!active && _wasActive)
                NoteAttempt();
            _wasActive = active;

            WatchOutcome();

            if (!active)
            {
                Clear();
                return false;
            }

            var at = (world.Player.X, world.Player.Y, world.Player.Z, world.Map.Index);

            if (!_valid || at != _at)
            {
                _at = at;
                Flood();
                Judge();
            }
            else if (Time.Ticks - _floodedAt > FLOOD_MS)
            {
                Flood();
                Judge();
            }
            else if (Time.Ticks - _judgedAt > REFRESH_MS)
            {
                Judge();
            }

            return true;
        }

        private void Clear()
        {
            if (!_valid)
                return;
            _valid = false;
            _cells.Clear();
            _walk.Clear();
            _destinations.Clear();
            _okZ.Clear();
        }

        /// <summary>Whether x,y has a destination about level with z: no border is drawn between the two.</summary>
        public bool HasNear(int x, int y, int z) => _okZ.TryGetValue((x, y), out int other) && Math.Abs(other - z) <= 6;

        // ── Verdicts ────────────────────────────────────────────────────

        private void Judge()
        {
            _judgedAt = Time.Ticks;
            _valid = true;
            _cells.Clear();
            _destinations.Clear();
            _okZ.Clear();

            int px = _world.Player.X, py = _world.Player.Y;

            for (int x = px - TeleportRules.RANGE; x <= px + TeleportRules.RANGE; x++)
            {
                for (int y = py - TeleportRules.RANGE; y <= py + TeleportRules.RANGE; y++)
                {
                    for (GameObject obj = First(x, y); obj != null; obj = obj.TNext)
                    {
                        if (!Destined(obj, out int z, out _) || Verdict(obj) != TeleportVerdict.Ok)
                            continue;

                        _destinations.Add(new Destination(obj, z, WalkSteps(x, y, z)));
                        _okZ[(x, y)] = z;
                    }
                }
            }
        }

        /// <summary>What the server would say to this object being targeted now.</summary>
        public TeleportVerdict Verdict(GameObject obj)
        {
            if (!Destined(obj, out int z, out int aim))
                return TeleportVerdict.Blocked;

            PlayerMobile p = _world.Player;
            return TeleportRules.Judge(this, p.X, p.Y, p.Z, obj.X, obj.Y, z, aim);
        }

        /// <summary>Where a click on the object would put the caster, and the height sight is drawn to.</summary>
        public bool Destined(GameObject obj, out int z, out int aim)
        {
            z = aim = 0;

            if (obj is Land)
            {
                TeleportRules.AverageZ(this, obj.X, obj.Y, out _, out z, out int top);
                aim = top + 1;
                return true;
            }

            if (!TryPiece(obj, out TeleportPiece piece))
                return false;

            z = piece.DestinationZ;
            aim = piece.AimZ;
            return piece.Kind != TeleportPieceKind.Mobile;
        }

        // ── The world, as the rules read it ─────────────────────────────

        public int LandZ(int x, int y) => _world.Map.GetTileZ(x, y);

        public ushort LandId(int x, int y) => At(x, y).LandId;

        public bool LandImpassable(int x, int y) => At(x, y).LandImpassable;

        public IReadOnlyList<TeleportPiece> Pieces(int x, int y) => At(x, y).Pieces;

        public bool House(int x, int y) => At(x, y).House;

        private Cell At(int x, int y)
        {
            if (_cells.TryGetValue((x, y), out Cell cell))
                return cell;

            cell = new Cell();

            for (GameObject obj = First(x, y); obj != null; obj = obj.TNext)
            {
                if (obj is Land land)
                {
                    cell.LandId = land.OriginalGraphic;
                    cell.LandImpassable = Client.Game.UO.FileManager.TileData.LandData[land.OriginalGraphic].IsImpassable;
                }
                else if (TryPiece(obj, out TeleportPiece piece))
                {
                    cell.Pieces.Add(piece);
                }
            }

            cell.House = InHouse(x, y);
            _cells[(x, y)] = cell;

            return cell;
        }

        private GameObject First(int x, int y)
        {
            GameObject obj = _world.Map.GetTile(x, y, false);

            while (obj?.TPrevious != null)
                obj = obj.TPrevious;

            return obj;
        }

        private static bool TryPiece(GameObject obj, out TeleportPiece piece)
        {
            piece = default;

            if (obj == null || obj.IsDestroyed)
                return false;

            switch (obj)
            {
                case Mobile mobile:
                    piece = new TeleportPiece(TeleportPieceKind.Mobile, mobile.Z, TeleportRules.BODY, false, false, false, false, false);
                    return true;

                case Item item:
                    // A multi's item is the server's BaseMulti: its tiles count, it doesn't.
                    if (item.IsMulti || item.OnGround == false)
                        return false;
                    piece = Piece(TeleportPieceKind.Item, item.Z, ref item.ItemData, item.IsMovable);
                    return true;

                case Multi multi:
                    if (multi.IsHousePreview || (multi.State & CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_IGNORE_IN_RENDER) != 0)
                        return false;
                    piece = Piece(TeleportPieceKind.Static, multi.Z, ref multi.ItemData, false);
                    return true;

                case Static st:
                    // By the map's graphic: seasons and stumps are only drawn.
                    piece = Piece(TeleportPieceKind.Static, st.Z, ref Client.Game.UO.FileManager.TileData.GetStaticTile(st.OriginalGraphic), false);
                    return true;

                default:
                    return false;
            }
        }

        private static TeleportPiece Piece(TeleportPieceKind kind, int z, ref StaticTiles data, bool movable) =>
            new(kind, z, data.Height, data.IsSurface, data.IsImpassable, data.IsBridge,
                (data.Flags & (TileFlag.Window | TileFlag.NoShoot)) != 0, movable);

        /// <summary>
        /// BaseHouse.IsInside, HouseRegion and BaseMulti.Contains in one: a classic house's
        /// cells (all but roof eaves and the sign), a foundation's whole plot, a boat's or
        /// camp's tiles. The region holds at any height.
        /// </summary>
        private bool InHouse(int x, int y)
        {
            foreach (House house in _world.HouseManager.Houses)
            {
                Item item = _world.Items.Get(house.Serial);

                if (item == null || item.IsDestroyed)
                    continue;

                if (house.IsCustom || (item.Graphic >= 0x13EC && item.Graphic <= 0x147B))
                {
                    if (item.MultiInfo is { } b && x >= item.X + b.X && x <= item.X + b.Width && y >= item.Y + b.Y && y <= item.Y + b.Height)
                        return true;
                    continue;
                }

                foreach (Multi m in house.GetMultiAt(x, y))
                {
                    if (!m.IsDestroyed && !m.IsHousePreview && !m.ItemData.IsRoof && !IsSign(m.Graphic))
                        return true;
                }
            }

            return false;
        }

        private static bool IsSign(ushort graphic) =>
            (graphic >= 0xB95 && graphic <= 0xC0E) || graphic == 0xC43 || graphic == 0xC44;

        // ── The walk ────────────────────────────────────────────────────

        /// <summary>
        /// Breadth first over the pathfinder's own step test. Cardinal steps only: a diagonal
        /// needs both its cardinals open, so they reach the same tiles and can't slide.
        /// </summary>
        private void Flood()
        {
            _floodedAt = Time.Ticks;
            _walk.Clear();
            _seen.Clear();
            _queue.Clear();

            PlayerMobile p = _world.Player;
            Enqueue(p.X, p.Y, p.Z, 0);

            while (_queue.Count > 0)
            {
                (int x, int y, sbyte z, int steps) = _queue.Dequeue();

                for (int d = 0; d < 8; d += 2)
                {
                    var direction = (Direction)d;
                    int nx = x, ny = y;
                    sbyte nz = z;

                    if (p.Pathfinder.CanWalk(ref direction, ref nx, ref ny, ref nz)
                        && Math.Max(Math.Abs(nx - p.X), Math.Abs(ny - p.Y)) <= FLOOD_RADIUS)
                    {
                        Enqueue(nx, ny, nz, steps + 1);
                    }
                }
            }
        }

        private void Enqueue(int x, int y, sbyte z, int steps)
        {
            if (!_seen.Add((x, y, z)))
                return;
            if (!_walk.TryGetValue((x, y), out List<(int, int)> stands))
                _walk[(x, y)] = stands = new List<(int, int)>(1);
            stands.Add((z, steps));
            _queue.Enqueue((x, y, z, steps));
        }

        /// <summary>Steps on foot to the tile at about z, or -1. Slopes and stairs stand a little off the average.</summary>
        public int WalkSteps(int x, int y, int z)
        {
            int best = -1;

            if (_walk.TryGetValue((x, y), out List<(int z, int steps)> stands))
            {
                foreach ((int sz, int steps) in stands)
                {
                    if (Math.Abs(sz - z) <= 5 && (best < 0 || steps < best))
                        best = steps;
                }
            }

            return best;
        }

        // ── Prediction against outcome ──────────────────────────────────

        private (uint, int, int, int, ushort) LastTarget()
        {
            LastTargetInfo t = _world.TargetManager.LastTargetInfo;
            return (t.Serial, t.X, t.Y, t.Z, t.Graphic);
        }

        /// <summary>The cursor is gone: if it was spent on a spot, what was foretold for it.</summary>
        private void NoteAttempt()
        {
            LastTargetInfo t = _world.TargetManager.LastTargetInfo;

            // The same spot twice running reads as a cancel; its answer is simply not logged.
            if (!t.IsSet || LastTarget() == _targetBefore)
                return;

            GameObject obj = null;

            if (t.IsEntity)
            {
                obj = _world.Get(t.Serial);
            }
            else
            {
                for (GameObject o = First(t.X, t.Y); o != null; o = o.TNext)
                {
                    if (t.IsLand ? o is Land : o is not Entity && o is not Land && o.Graphic == t.Graphic && o.Z == t.Z)
                    {
                        obj = o;
                        break;
                    }
                }
            }

            if (obj == null)
                return;

            _cells.Clear();
            Destined(obj, out int z, out _);

            PlayerMobile p = _world.Player;
            _attempt = new Attempt
            {
                Set = true,
                At = Time.Ticks,
                FromX = p.X,
                FromY = p.Y,
                FromZ = p.Z,
                X = obj.X,
                Y = obj.Y,
                Z = z,
                Said = Verdict(obj),
                Aim = $"{obj.GetType().Name}:{obj.Graphic:X4}",
            };
        }

        private void WatchOutcome()
        {
            if (!_attempt.Set)
                return;

            PlayerMobile p = _world.Player;

            // The destination itself, or a jump no step explains.
            if (p.X == _attempt.X && p.Y == _attempt.Y && (_attempt.X != _attempt.FromX || _attempt.Y != _attempt.FromY))
                Record("ok", p.Z);
            else if (Time.Ticks - _attempt.At > OUTCOME_MS)
                _attempt.Set = false;
        }

        public void OnMessage(object sender, MessageEventArgs e)
        {
            if (!_attempt.Set || string.IsNullOrEmpty(e.Text))
                return;

            string outcome = OutcomeOf(e.Text);
            if (outcome != null)
                Record(outcome, null);
        }

        internal static string OutcomeOf(string text)
        {
            if (text.Contains("Target cannot be seen", StringComparison.OrdinalIgnoreCase) || text.Contains("Target can not be seen", StringComparison.OrdinalIgnoreCase))
                return "nosight";
            if (text.Contains("That location is blocked", StringComparison.OrdinalIgnoreCase))
                return "blocked";
            if (text.Contains("Cannot teleport to that spot", StringComparison.OrdinalIgnoreCase))
                return "house";
            if (text.Contains("That is too far away", StringComparison.OrdinalIgnoreCase))
                return "toofar";
            return null;
        }

        private void Record(string outcome, int? landedZ)
        {
            Attempt a = _attempt;
            _attempt.Set = false;

            string said = a.Said.ToString().ToLowerInvariant();
            string line = $"{{\"t\":\"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}\",\"map\":{_world.MapIndex},\"from\":[{a.FromX},{a.FromY},{a.FromZ}],"
                + $"\"to\":[{a.X},{a.Y},{a.Z}],\"aim\":\"{a.Aim}\",\"range\":{Math.Max(Math.Abs(a.X - a.FromX), Math.Abs(a.Y - a.FromY))},"
                + $"\"said\":\"{said}\",\"got\":\"{outcome}\",\"landed_z\":{(landedZ.HasValue ? landedZ.Value.ToString() : "null")}}}\n";

            try
            {
                File.AppendAllText(Path.Combine(CUOEnviroment.ExecutablePath, "Data", "Client", LOG_FILE), line);
            }
            catch (Exception ex)
            {
                Log.Warn($"TeleportTargets: can't append to {LOG_FILE}: {ex.Message}");
            }

            if (said != outcome)
                Log.Warn($"TeleportTargets: foretold {said}, got {outcome}: {line.TrimEnd()}");
        }
    }
}
