// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Game.GameObjects;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Managers
{
    /// <summary>What hurts a player who walks somewhere.</summary>
    internal enum TrapKind
    {
        None,
        Spikes,
        Saw,
        Gas,
        /// <summary>RunUO's FireColumnTrap: a hole in the floor, 0x1B71.</summary>
        Fire,
        /// <summary>RunUO's FlameSpurtTrap: hidden, but its flame (a fire column item) shows within 3 tiles.</summary>
        FlameSpurt,
        Mushroom,
        StoneFace,
        /// <summary>RunUO's GiantSpikeTrap: no art at all (graphic 1, "nodraw").</summary>
        HiddenSpikes,
        FireField,
        PoisonField,
        ParalyzeField,
    }

    /// <summary>
    /// A kind's reach, by RunUO 2's Scripts/Items/Traps (BaseTrap.OnMovement): stepping onto
    /// the trap's own tile springs every trap; a passive one also springs when someone steps
    /// into <see cref="Spring"/> tiles of it (a square, Utility.InRange). <see cref="Hurt"/>
    /// is where the damage lands: on the tile alone for most, though the warning goes off
    /// further out. Both are entered, not stood in: a step inside the square that was
    /// already inside it springs nothing.
    /// </summary>
    internal readonly struct TrapArt
    {
        public TrapArt(TrapKind kind, int hurt, int spring, string label, bool field = false)
        {
            Kind = kind;
            Hurt = hurt;
            Spring = spring;
            Label = label;
            Field = field;
        }

        public readonly TrapKind Kind;
        /// <summary>Tiles round it where the damage lands; 0 the trap's tile alone.</summary>
        public readonly int Hurt;
        /// <summary>Tiles round it that set it off when stepped into; 0 only its own tile.</summary>
        public readonly int Spring;
        public readonly string Label;
        /// <summary>A spell's field: passing, so not on the world map and not announced.</summary>
        public readonly bool Field;

        public bool IsTrap => Kind != TrapKind.None;
    }

    /// <summary>
    /// In Mani Ylem mod: the dungeon traps and harmful fields on the ground, so the tiles they
    /// hurt are never stepped on unawares (the shard raised trap damage: "they can be
    /// potentially fatal, especially if you are wounded", server page of 2007). Told by art,
    /// as RunUO builds them; a trap is a fixed server item, so a static of the same art (set
    /// dressing in the map files) is never one. Drawn by <see cref="Scenes.GameScene"/>:
    /// the tiles it hurts filled, the ground that springs it ringed, a label over it. Each
    /// real trap goes on the world map once (<see cref="FILE"/>) with a journal line.
    /// </summary>
    internal static class DungeonTraps
    {
        public const string FILE = "in_mani_ylem_traps.csv";
        /// <summary>Red, as every danger on the map is.</summary>
        public const string MAP_COLOR = "#FF3B30";
        /// <summary>Journal hue: the house style's BAD.</summary>
        private const ushort HUE = 33;
        /// <summary>Looked for this often; traps don't move, fields come and go with a spell.</summary>
        private const uint SCAN_MS = 250;
        /// <summary>The sound a new trap makes (the shared gap in <see cref="MapMarks"/> keeps a corridor of spikes to one).</summary>
        private const int SOUND = 0x055;
        /// <summary>A trap this far off is not worth a draw.</summary>
        public const int RANGE = 24;

        private static readonly (ushort First, ushort Last, TrapArt Art)[] Arts =
        {
            // Spikes: base, sprung, extended, and back; walls then floors.
            (0x1108, 0x110E, new TrapArt(TrapKind.Spikes, 0, 0, "Spike trap")),
            (0x111B, 0x1121, new TrapArt(TrapKind.Spikes, 0, 0, "Spike trap")),
            (0x119A, 0x11A5, new TrapArt(TrapKind.Spikes, 0, 0, "Spike trap")),
            (0x1D99, 0x1D9E, new TrapArt(TrapKind.Spikes, 0, 0, "Spike trap")),
            // Saws: the north and west wall blades, then the floor saws.
            (0x1103, 0x1107, new TrapArt(TrapKind.Saw, 0, 0, "Saw trap")),
            (0x1116, 0x111A, new TrapArt(TrapKind.Saw, 0, 0, "Saw trap")),
            (0x11AC, 0x11B5, new TrapArt(TrapKind.Saw, 0, 0, "Saw trap")),
            // Gas: north wall, west wall, floor (lesser poison).
            (0x113A, 0x113E, new TrapArt(TrapKind.Gas, 0, 0, "Gas trap · poison")),
            (0x1145, 0x114A, new TrapArt(TrapKind.Gas, 0, 0, "Gas trap · poison")),
            (0x11A6, 0x11AB, new TrapArt(TrapKind.Gas, 0, 0, "Gas trap · poison")),
            // A hole in the floor: flames warn from 3 tiles, the 10-40 lands on the hole.
            (0x1B71, 0x1B71, new TrapArt(TrapKind.Fire, 0, 3, "Fire trap")),
            // A hidden FlameSpurtTrap shows its flame within 3 tiles; it burns a step in 1.
            (0x3709, 0x3727, new TrapArt(TrapKind.FlameSpurt, 1, 1, "Flame spurt")),
            // Bites whoever comes within 2, then grows back (in a dungeon).
            (0x1125, 0x1126, new TrapArt(TrapKind.Mushroom, 2, 2, "Mushroom trap")),
            // Stone faces: north-west, north and west walls; breathe on everything within 1.
            (0x10F5, 0x10FB, new TrapArt(TrapKind.StoneFace, 1, 2, "Stone face")),
            (0x10FC, 0x1102, new TrapArt(TrapKind.StoneFace, 1, 2, "Stone face")),
            (0x110F, 0x1115, new TrapArt(TrapKind.StoneFace, 1, 2, "Stone face")),
            // No art: RunUO's GiantSpikeTrap is built on graphic 1. 10d7 on the tile.
            (0x0001, 0x0001, new TrapArt(TrapKind.HiddenSpikes, 0, 3, "Hidden spikes?")),
            // Spell fields, the ones that hurt or hold whoever walks in. Energy only blocks.
            (0x398C, 0x399F, new TrapArt(TrapKind.FireField, 0, 0, "Fire field", field: true)),
            (0x3E27, 0x3E3A, new TrapArt(TrapKind.FireField, 0, 0, "Fire field", field: true)),
            (0x3914, 0x3929, new TrapArt(TrapKind.PoisonField, 0, 0, "Poison field", field: true)),
            (0x3E02, 0x3E0B, new TrapArt(TrapKind.PoisonField, 0, 0, "Poison field", field: true)),
            (0x3967, 0x398A, new TrapArt(TrapKind.ParalyzeField, 0, 0, "Paralyze field", field: true)),
        };

        /// <summary>A trap in view this scan.</summary>
        internal readonly struct Trap
        {
            public Trap(uint serial, int x, int y, int z, TrapArt art)
            {
                Serial = serial;
                X = x;
                Y = y;
                Z = z;
                Art = art;
            }

            public readonly uint Serial;
            public readonly int X, Y, Z;
            public readonly TrapArt Art;
        }

        private static readonly List<Trap> _traps = new();
        /// <summary>The tiles that hold a spell field, as of the last scan: a field's border is drawn only where its neighbour is not one.</summary>
        private static readonly HashSet<long> _fieldTiles = new();
        private static readonly HashSet<uint> _noted = new();
        private static uint _scannedAt;
        private static int _map = -1;

        /// <summary>The traps near the player at the last scan.</summary>
        public static IReadOnlyList<Trap> Near => _traps;

        /// <summary>Whether a spell field lay on the tile at the last scan.</summary>
        public static bool IsFieldAt(int x, int y) => _fieldTiles.Contains(Key(x, y));

        private static long Key(int x, int y) => ((long)x << 32) | (uint)y;

        /// <summary>What its art alone says; <see cref="TrapArt.IsTrap"/> is false for anything else.</summary>
        public static TrapArt ArtOf(ushort graphic)
        {
            for (int i = 0; i < Arts.Length; i++)
            {
                ref readonly (ushort First, ushort Last, TrapArt Art) entry = ref Arts[i];
                if (graphic >= entry.First && graphic <= entry.Last)
                    return entry.Art;
            }
            return default;
        }

        public static bool Within(int x, int y, int range, int px, int py) =>
            Math.Max(Math.Abs(px - x), Math.Abs(py - y)) <= range;

        /// <summary>BaseTrap.CheckRange's height test: a mobile at z is in reach of a trap at trapZ.</summary>
        public static bool Level(int trapZ, int z) => trapZ + 8 >= z && z + 16 > trapZ;

        /// <summary>
        /// The traps round the player, every <see cref="SCAN_MS"/>; noted on the map the first
        /// time each is seen. Off when the profile says so.
        /// </summary>
        public static void Update(World world, bool enabled)
        {
            if (!enabled || world?.Player == null || world.Map == null)
            {
                Forget();
                return;
            }
            if (world.MapIndex != _map)
            {
                _map = world.MapIndex;
                Forget();
            }
            if (Time.Ticks - _scannedAt < SCAN_MS)
                return;
            _scannedAt = Time.Ticks;
            Forget();

            int px = world.Player.X, py = world.Player.Y;
            foreach (Item it in world.Items.Values)
            {
                if (it.IsDestroyed || !it.OnGround || it.IsMulti || it.IsCorpse || it.IsMovable)
                    continue;
                if (!Within(px, py, RANGE, it.X, it.Y))
                    continue;
                TrapArt art = ArtOf(it.Graphic);
                if (!art.IsTrap)
                    continue;
                _traps.Add(new Trap(it.Serial, it.X, it.Y, it.Z, art));
                if (art.Field)
                    _fieldTiles.Add(Key(it.X, it.Y));
                else
                    Note(world, it, art);
            }
        }

        private static void Note(World world, Item item, TrapArt art)
        {
            if (_noted.Add(item.Serial))
                MapMarks.Announce(world, FILE, item.X, item.Y, art.Label, MAP_COLOR, new MarkVoice(HUE, SOUND));
        }

        private static void Forget()
        {
            _traps.Clear();
            _fieldTiles.Clear();
        }

        /// <summary>A new session: nothing seen, nothing noted.</summary>
        public static void Clear()
        {
            Forget();
            _noted.Clear();
            _map = -1;
            _scannedAt = 0;
        }
    }
}
