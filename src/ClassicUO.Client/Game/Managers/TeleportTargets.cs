// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Diagnostics;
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
        /// <summary>The search for a way up a building waits for the player to stand, then takes this much of a frame.</summary>
        private const uint CLIMB_WAIT_MS = 150;
        private const double CLIMB_MS = 1.5;
        /// <summary>A place to climb from is worth showing this many steps off.</summary>
        private const int CLIMB_STEPS = 24;
        private const int OUTCOME_MS = 3000;
        /// <summary>A walk reaches a destination if it stands this near its height: slopes and stairs stand a little off the average.</summary>
        private const int WALK_Z_TOLERANCE = 5;
        /// <summary>A walk this many steps longer than the straight one is as good as none for the shading.</summary>
        private const float DETOUR_STEPS = 24f;
        /// <summary>The cast is 1.1 s; past this with no cursor it has failed unseen.</summary>
        private const uint CAST_MS = 1100, PREVIEW_MS = 1800;
        /// <summary>A 3rd circle cursor opens a second after the words; the rest is for a bad connection.</summary>
        private const uint CURSOR_AFTER_WORDS_MS = 4000;
        /// <summary>Spell.CastTimer: Target.BeginTimeout( 30 s ).</summary>
        internal const float CURSOR_SEC = 30f;
        /// <summary>Hints wait for the player to stand this long, so a walk costs nothing.</summary>
        private const uint HINT_WAIT_MS = 600;
        /// <summary>With no cursor the verdicts only drift with doors and people: judged no oftener than this when something moved.</summary>
        private const uint HINT_REFRESH_MS = 1500;
        /// <summary>How often the surroundings are looked over for a change while hinting.</summary>
        private const uint HINT_SCAN_MS = 250;
        /// <summary>Magery below this can't cast the 3rd circle often enough to want the hints.</summary>
        private const float HINT_MAGERY = 30f;
        private const int MAGERY = 25;

        public static TeleportTargets Instance { get; } = new();

        internal readonly struct Destination
        {
            public Destination(GameObject obj, int z, int walk, float detour, bool building)
            {
                Object = obj;
                Z = z;
                Walk = walk;
                Detour = detour;
                Building = building;
            }

            /// <summary>The object a click would target.</summary>
            public readonly GameObject Object;
            public readonly int Z;
            /// <summary>Steps on foot, or -1 where only the teleport gets there.</summary>
            public readonly int Walk;
            /// <summary>How far round the walk goes: 0 straight there, 1 a long way about, or not on foot at all.</summary>
            public readonly float Detour;
            /// <summary>Up on a building, a roof or a wall or an upper floor, where no walk goes.</summary>
            public readonly bool Building;
        }

        private sealed class Cell
        {
            public readonly List<TeleportPiece> Pieces = new();
            public ushort LandId;
            public bool LandImpassable;
            /// <summary>Whether the tile is in a house; asked of every house, so only when a verdict needs it.</summary>
            public bool? House;

            public void Reset()
            {
                Pieces.Clear();
                LandId = 0;
                LandImpassable = false;
                House = null;
            }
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
        /// <summary>Cells of earlier verdicts, kept for the next: a judge reads some hundreds, a search for climbs some thousands.</summary>
        private readonly Stack<Cell> _spareCells = new();
        private readonly Dictionary<(int x, int y), List<(int z, int steps)>> _walk = new();
        private readonly Queue<(int x, int y, sbyte z, int steps)> _queue = new();
        private readonly HashSet<(int, int, int)> _seen = new();
        private readonly List<Destination> _destinations = new();
        /// <summary>Index into _destinations of each standing spot.</summary>
        private readonly Dictionary<(int x, int y, int z), int> _spots = new();
        /// <summary>The levels of a cell that can be teleported to; mostly one.</summary>
        private readonly Dictionary<(int x, int y), List<(int z, bool only)>> _levels = new();
        private (int x, int y, int z, int map) _at;
        private uint _judgedAt, _floodedAt;
        /// <summary>Redoes the hints when what stands about the player (<see cref="Surroundings"/>) has changed.</summary>
        private TeleportChangeGate _hintGate = new(HINT_SCAN_MS, HINT_REFRESH_MS);
        private bool _valid;

        private List<TeleportClimbs.Climb> _climbs = new();
        private IEnumerator<bool> _climbSearch;
        private uint _climbSearchAt;
        private List<TeleportClimbs.Climb> _climbsFound;

        private uint _cursorCount, _openedAt, _wordsAt;
        private int _wordsSpell;
        private bool _cursorTeleports;

        private bool _wasActive;
        private (uint serial, int x, int y, int z, ushort graphic) _targetBefore;
        private Attempt _attempt;

        private readonly Func<ulong> _readSurroundings;

        private TeleportTargets() => _readSurroundings = () => Surroundings(_world);

        public IReadOnlyList<Destination> Destinations => _destinations;

        /// <summary>When the destinations, and the walk to them, were last worked out.</summary>
        public uint JudgedAt => _judgedAt;
        public uint FloodedAt => _floodedAt;

        /// <summary>Buildings out of reach from here, and where to stand to get onto each.</summary>
        public IReadOnlyList<TeleportClimbs.Climb> Climbs => _climbs;

        /// <summary>The Teleport cursor is up and the overlay is on.</summary>
        public bool Active => _wasActive;

        /// <summary>The words are said and the cursor is on its way: the overlay may be read already.</summary>
        public bool Casting { get; private set; }

        /// <summary>The overlay is drawn, so the flat range tint stands aside.</summary>
        public bool Shown => Active || Casting;

        /// <summary>
        /// No cursor and no cast, but a mage stands still: the finds are worked out as for the
        /// cursor and shown quietly (<see cref="Configuration.Profile.ShowTeleportHints"/>).
        /// </summary>
        public bool Hinting { get; private set; }

        private (int x, int y, int z, int map) _standing;
        private uint _standingSince;

        /// <summary>How far the cast is along, 0 to 1.</summary>
        public float CastProgress => Math.Clamp((Time.Ticks - _wordsAt) / (float)CAST_MS, 0f, 1f);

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
        /// every 5 (RunUO's FiveSeconds priority), so it goes somewhere in 30 to 35: measured 30.7
        /// to 34.4 on 2026-11-30. 0 is "it may go any moment", not "gone".
        /// </summary>
        public float Remaining => RemainingAt(Age);

        internal static float RemainingAt(float age) => Math.Clamp(1f - age / CURSOR_SEC, 0f, 1f);

        /// <summary>Once a frame, before anything is drawn. True while there is something to draw.</summary>
        public bool Update(World world)
        {
            // The cursor is followed even with the overlay off, or a stale one could be taken for Teleport's.
            bool active = world?.Player != null && world.Map != null && CursorIsTeleports(world)
                && ProfileManager.CurrentProfile?.ShowTeleportTargets == true;
            _world = world;

            if (world?.Player == null || world.Map == null)
            {
                _wasActive = Casting = false;
                Hinting = false;
                _attempt.Set = false;
                Clear();
                return false;
            }

            if (active && !_wasActive)
                _targetBefore = LastTarget();
            else if (!active && _wasActive)
                NoteAttempt();
            _wasActive = active;
            Casting = !active && _wordsSpell == SPELL_ID && Time.Ticks - _wordsAt < PREVIEW_MS
                && SpellVisualRangeManager.Instance.LastCastFailedTick < _wordsAt
                && ProfileManager.CurrentProfile?.ShowTeleportTargets == true;

            WatchOutcome();
            Hinting = !active && !Casting && Hints(world);

            if (!active && !Casting && !Hinting)
            {
                Clear();
                return false;
            }

            var at = (world.Player.X, world.Player.Y, world.Player.Z, world.Map.Index);
            bool moved = !_valid || at != _at;

            if (moved)
            {
                _at = at;
                Refresh(world);
            }
            else if (Hinting)
            {
                RefreshHints(world);
            }
            else if (Time.Ticks - _floodedAt > FLOOD_MS)
            {
                Refresh(world);
            }
            else if (Time.Ticks - _judgedAt > REFRESH_MS)
            {
                Judge();
            }

            if (moved)
                _climbSearch = null;
            SearchClimbs(moved);

            return true;
        }

        private void Refresh(World world)
        {
            Flood();
            Judge();
            if (Hinting)
                _hintGate.Accept(Surroundings(world));
        }

        /// <summary>
        /// With no cursor the verdicts change only when something near moves, opens or appears, so the
        /// surroundings are looked over (cheaply, <see cref="HINT_SCAN_MS"/>) and the verdicts redone,
        /// no oftener than <see cref="HINT_REFRESH_MS"/>, only when they differ (<see cref="TeleportChangeGate"/>).
        /// </summary>
        private void RefreshHints(World world)
        {
            if (_hintGate.Due(Time.Ticks, _judgedAt, _readSurroundings))
                Refresh(world);
        }

        /// <summary>
        /// The things the verdicts and the walk depend on, as one number: every item on the ground and every
        /// creature within the flood's reach, by serial, tile and look (a door opening changes its graphic).
        /// A sum of per-thing hashes, so it does not depend on the order the world holds them in.
        /// </summary>
        private static ulong Surroundings(World world)
        {
            int px = world.Player.X, py = world.Player.Y;
            ulong sum = 0;

            foreach (Item item in world.Items.Values)
            {
                if (item.OnGround && !item.IsDestroyed && Math.Abs(item.X - px) <= FLOOD_RADIUS && Math.Abs(item.Y - py) <= FLOOD_RADIUS)
                    sum += Hash(item.Serial, item.X, item.Y, item.Z, item.Graphic);
            }

            foreach (Mobile mobile in world.Mobiles.Values)
            {
                if (!mobile.IsDestroyed && Math.Abs(mobile.X - px) <= FLOOD_RADIUS && Math.Abs(mobile.Y - py) <= FLOOD_RADIUS)
                    sum += Hash(mobile.Serial, mobile.X, mobile.Y, mobile.Z, 0);
            }

            return sum;
        }

        internal static ulong Hash(uint serial, int x, int y, int z, int look)
        {
            ulong h = serial;
            h = h * 0x100000001B3UL + (uint)x;
            h = h * 0x100000001B3UL + (uint)y;
            h = h * 0x100000001B3UL + (uint)(z + 128);
            h = h * 0x100000001B3UL + (uint)look;
            h *= 0x9E3779B97F4A7C15UL;
            return h ^ (h >> 31);
        }

        /// <summary>
        /// Whether to hint: the option is on, the player could cast it (alive, Magery enough)
        /// and has stood still a moment. A step clears them, so walking costs no flood.
        /// </summary>
        private bool Hints(World world)
        {
            PlayerMobile p = world.Player;
            var at = (p.X, p.Y, p.Z, world.Map.Index);
            if (at != _standing)
            {
                _standing = at;
                _standingSince = Time.Ticks;
            }

            if (ProfileManager.CurrentProfile?.ShowTeleportHints != true || p.IsDead)
                return false;
            if (p.Skills == null || p.Skills.Length <= MAGERY || p.Skills[MAGERY].Value < HINT_MAGERY)
                return false;
            return Time.Ticks - _standingSince >= HINT_WAIT_MS;
        }

        /// <summary>
        /// A new session (logout, another character): nothing of the old world is kept, the world itself
        /// included.
        /// </summary>
        public void Reset()
        {
            _wasActive = Casting = Hinting = false;
            _attempt = default;
            _cursorCount = 0;
            _wordsSpell = 0;
            _cursorTeleports = false;
            _standing = default;
            _standingSince = 0;
            _climbSearchAt = 0;
            _climbsFound = null;
            _hintGate = new TeleportChangeGate(HINT_SCAN_MS, HINT_REFRESH_MS);
            Clear();
            _world = null;
        }

        private void Clear()
        {
            // A script asking for a verdict with the overlay off fills cells too.
            if (!_valid && _cells.Count == 0)
                return;
            _valid = false;
            ReleaseCells();
            _walk.Clear();
            _destinations.Clear();
            _spots.Clear();
            _levels.Clear();
            _climbs.Clear();
            _climbSearch = null;
        }

        /// <summary>
        /// Whether x,y has a destination about level with z and of the same kind (on foot too, or
        /// by teleport only): no border is drawn between the two.
        /// </summary>
        public bool HasNear(int x, int y, int z, bool only)
        {
            if (_levels.TryGetValue((x, y), out List<(int z, bool only)> levels))
            {
                foreach ((int other, bool otherOnly) in levels)
                {
                    if (otherOnly == only && Math.Abs(other - z) <= TeleportSecrets.LEVEL)
                        return true;
                }
            }

            return false;
        }

        // ── Verdicts ────────────────────────────────────────────────────

        private void Judge()
        {
            _judgedAt = Time.Ticks;
            _valid = true;
            ReleaseCells();
            _destinations.Clear();
            _spots.Clear();
            _levels.Clear();

            int px = _world.Player.X, py = _world.Player.Y;

            for (int x = px - TeleportRules.RANGE; x <= px + TeleportRules.RANGE; x++)
            {
                for (int y = py - TeleportRules.RANGE; y <= py + TeleportRules.RANGE; y++)
                {
                    for (GameObject obj = First(x, y); obj != null; obj = obj.TNext)
                    {
                        // A creature on a tile only blocks it; it is never a destination, so it is not looked at.
                        if (obj is Mobile || !Destined(obj, out int z, out int aim) || VerdictAt(obj, z, aim) != TeleportVerdict.Ok)
                            continue;

                        int walk = WalkSteps(x, y, z);
                        int straight = Math.Abs(x - px) + Math.Abs(y - py);
                        float detour = walk < 0 ? 1f : Math.Clamp((walk - straight) / DETOUR_STEPS, 0f, 1f);
                        var spot = new Destination(obj, z, walk, detour, walk < 0 && OnBuilding(obj, z));

                        // A floor, its carpet and the land may all stand at one height: the
                        // topmost is the one seen, and the others would only tint it again.
                        if (_spots.TryGetValue((x, y, z), out int index))
                        {
                            _destinations[index] = spot;
                            continue;
                        }

                        _spots[(x, y, z)] = _destinations.Count;
                        _destinations.Add(spot);

                        if (!_levels.TryGetValue((x, y), out List<(int z, bool only)> levels))
                            _levels[(x, y)] = levels = new List<(int z, bool only)>(1);
                        levels.Add((z, walk < 0));
                    }
                }
            }
        }

        /// <summary>What the server would say to this object being targeted now.</summary>
        public TeleportVerdict Verdict(GameObject obj) =>
            Destined(obj, out int z, out int aim) ? VerdictAt(obj, z, aim) : TeleportVerdict.Blocked;

        private TeleportVerdict VerdictAt(GameObject obj, int z, int aim)
        {
            PlayerMobile p = _world.Player;
            TeleportVerdict verdict = TeleportRules.Judge(this, p.X, p.Y, p.Z, obj.X, obj.Y, z, aim);

            // A creature stands where it would put the caster, even when it has walked since its tile was read.
            return obj is Mobile && verdict == TeleportVerdict.Ok ? TeleportVerdict.Blocked : verdict;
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
            return true;
        }

        // ── Buildings ───────────────────────────────────────────────────

        /// <summary>
        /// Standing at z on the object is standing up on a building: on its stone, not on the
        /// ground, and a storey or so over it. Over a cave's or the void's land there is no telling.
        /// </summary>
        public bool OnBuilding(GameObject obj, int z) => obj is Static or Multi && High(obj.X, obj.Y, z);

        private bool High(int x, int y, int z)
        {
            TeleportRules.AverageZ(this, x, y, out _, out int avg, out _);
            return z >= avg + TeleportClimbs.STOREY && !TeleportRules.IsIgnoredLand(LandId(x, y));
        }

        /// <summary>Something of the building is overhead there: an upper floor, not a roof.</summary>
        public bool UnderCover(int x, int y, int z)
        {
            foreach (TeleportPiece p in Pieces(x, y))
            {
                if (p.Kind == TeleportPieceKind.Static && p.Z >= z + TeleportRules.BODY && (p.Surface || p.StopsSight))
                    return true;
            }

            return false;
        }

        /// <summary>The search for a way up, a slice a frame: it looks from some hundreds of tiles at some hundreds.</summary>
        private void SearchClimbs(bool moved)
        {
            if (moved)
                _climbSearchAt = Time.Ticks + CLIMB_WAIT_MS;

            if (_climbSearch == null)
            {
                if (_climbSearchAt == 0 || Time.Ticks < _climbSearchAt)
                    return;
                _climbSearchAt = 0;
                _climbsFound = new List<TeleportClimbs.Climb>();
                _climbSearch = FindClimbs(_climbsFound).GetEnumerator();
            }

            long end = Stopwatch.GetTimestamp() + (long)(CLIMB_MS * Stopwatch.Frequency / 1000);

            do
            {
                if (_climbSearch.MoveNext())
                    continue;
                _climbs = _climbsFound;
                _climbSearch = null;
                return;
            } while (Stopwatch.GetTimestamp() < end);
        }

        private IEnumerable<bool> FindClimbs(List<TeleportClimbs.Climb> found)
        {
            int px = _at.x, py = _at.y;
            var spots = new List<TeleportSecrets.Spot>();
            var stands = new List<TeleportClimbs.Stand>();

            foreach (((int x, int y), List<(int z, int steps)> levels) in _walk)
            {
                foreach ((int z, int steps) in levels)
                {
                    if (steps > 0 && steps <= CLIMB_STEPS)
                        stands.Add(new TeleportClimbs.Stand(x, y, z, steps));
                }
            }

            stands.Sort((a, b) => a.Steps.CompareTo(b.Steps));
            yield return true;

            var aims = new List<int>();
            var here = new HashSet<(int, int, int)>();

            for (int x = px - FLOOD_RADIUS; x <= px + FLOOD_RADIUS; x++)
            {
                for (int y = py - FLOOD_RADIUS; y <= py + FLOOD_RADIUS; y++)
                {
                    for (GameObject obj = First(x, y); obj != null; obj = obj.TNext)
                    {
                        if (obj is not (Static or Multi) || !Destined(obj, out int z, out int aim) || !OnBuilding(obj, z)
                            || !here.Add((x, y, z)) || WalkSteps(x, y, z) >= 0 || House(x, y) || !TeleportRules.CanFit(this, x, y, z))
                            continue;

                        // Already to be had from here: the patch it belongs to needs no hint.
                        spots.Add(new TeleportSecrets.Spot(x, y, z, -1, _spots.ContainsKey((x, y, z)) ? 0f : 1f, false));
                        aims.Add(aim);
                    }
                }

                yield return true;
            }

            foreach (bool step in TeleportClimbs.Search(this, spots, aims, stands, found))
                yield return step;
        }

        // ── The world, as the rules read it ─────────────────────────────

        public int LandZ(int x, int y) => _world.Map.GetTileZ(x, y);

        public ushort LandId(int x, int y) => At(x, y).LandId;

        public bool LandImpassable(int x, int y) => At(x, y).LandImpassable;

        public IReadOnlyList<TeleportPiece> Pieces(int x, int y) => At(x, y).Pieces;

        public bool House(int x, int y)
        {
            Cell cell = At(x, y);
            return cell.House ??= InHouse(x, y);
        }

        private Cell At(int x, int y)
        {
            if (_cells.TryGetValue((x, y), out Cell cell))
                return cell;

            cell = _spareCells.Count > 0 ? _spareCells.Pop() : new Cell();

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

            _cells[(x, y)] = cell;

            return cell;
        }

        private void ReleaseCells()
        {
            foreach (Cell cell in _cells.Values)
            {
                cell.Reset();
                _spareCells.Push(cell);
            }

            _cells.Clear();
        }

        private GameObject First(int x, int y) => TileObjects.First(_world, x, y);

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

        /// <summary>Steps on foot to the tile at about z, or -1.</summary>
        public int WalkSteps(int x, int y, int z)
        {
            int best = -1;

            if (_walk.TryGetValue((x, y), out List<(int z, int steps)> stands))
            {
                foreach ((int sz, int steps) in stands)
                {
                    if (Math.Abs(sz - z) <= WALK_Z_TOLERANCE && (best < 0 || steps < best))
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

            ReleaseCells();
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
            if (string.IsNullOrEmpty(e.Text))
                return;

            if (EndsCast(e.Text))
                _wordsSpell = 0;

            if (!_attempt.Set)
                return;

            string outcome = OutcomeOf(e.Text);
            if (outcome != null)
                Record(outcome, null);
        }

        /// <summary>The shard says these in plain text as well as by cliloc, and only clilocs reach the cast tracking.</summary>
        internal static bool EndsCast(string text) =>
            text.StartsWith("The spell fizzles", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("Your concentration is disturbed", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("More reagents are needed", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("Insufficient mana", StringComparison.OrdinalIgnoreCase);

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
