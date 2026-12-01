// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Managers
{
    /// <summary>What a secret passage is made of.</summary>
    internal enum SecretKind { None, Door, Switch, Wall }

    /// <summary>
    /// In Mani Ylem mod: things on the ground that open a way and are drawn to be missed.
    /// A <b>secret door</b> wears wall art ("stone wall" closed, "secret door" open); a
    /// <b>switch</b> or lever may work a door elsewhere; a <b>false wall</b> is a lone
    /// server item filling a gap in the map's own wall (RunUO's SecretWall, which a
    /// switch takes away). The map files hold every ordinary wall, so a wall that is an
    /// item is one the server can move. All outlined and labelled through walls in their
    /// own colours (<c>secrets</c> in appraisal_palette.json). Doors and switches also go
    /// on the world map, once each, through <see cref="MapMarks"/>; a false wall is a
    /// guess, so it doesn't.
    ///
    /// Told by art and never by name: the tooltip here carries whichever of the door's two
    /// names the shard said last, or none until it is hovered.
    /// </summary>
    internal static class SecretPassages
    {
        public const string FILE = "in_mani_ylem_secrets.csv";
        /// <summary>Journal hue: the labels' lime.</summary>
        private const ushort HUE = 68;
        /// <summary>One sound at most this often, so a dungeon full of levers gives one.</summary>
        private const uint SOUND_GAP_MS = 4000;
        /// <summary>How long a false-wall answer stands; chunks load and walls are taken away.</summary>
        private const uint WALL_RECHECK_MS = 3000;
        /// <summary>More item walls than this round one, itself counted, is a building the staff made.</summary>
        private const int WALL_MAX = 2;
        private const int CACHE_MAX = 2048;

        /// <summary>RunUO's Wall of Stone; it comes and goes with a spell.</summary>
        private const ushort WALL_OF_STONE = 0x0080;

        /// <summary>
        /// Closed and open art of every door drawn as plain wall, first to last graphic
        /// (RunUO's BaseDoor families, each 8 facings of closed then open; the crystal
        /// wall is a pair). Left out: the paper "sliding door" 0x2A05-0x2A1C, whose open
        /// art tiledata also calls "secret door" but which is plainly a door when shut.
        /// </summary>
        private static readonly (ushort First, ushort Last)[] DoorArt =
        {
            (0x00E8, 0x00F7), // SecretStoneDoor1
            (0x0314, 0x0323), // SecretDungeonDoor
            (0x0324, 0x0333), // SecretStoneDoor2
            (0x0334, 0x0343), // SecretWoodenDoor
            (0x0344, 0x0353), // SecretLightWoodDoor
            (0x0354, 0x0363), // SecretStoneDoor3
            (0x35E7, 0x35E8), // crystal wall
        };

        /// <summary>tiledata's levers and switches.</summary>
        private static readonly (ushort First, ushort Last)[] SwitchArt =
        {
            (0x108C, 0x1095), // levers, switches
            (0x2F5C, 0x2F5C), // enchanted switch
            (0x2F5F, 0x2F5F), // switch
            (0x2F61, 0x2F61), // runed switch
        };

        private static readonly Dictionary<uint, (int X, int Y, bool Yes, uint At)> _walls = new();
        private static readonly HashSet<uint> _announced = new();
        private static readonly HashSet<uint> _noted = new();
        private static uint _lastSound;

        /// <summary>The kind its art alone says: a door, a switch, or neither.</summary>
        public static SecretKind KindOf(ushort graphic)
        {
            if (Within(DoorArt, graphic))
                return SecretKind.Door;
            return Within(SwitchArt, graphic) ? SecretKind.Switch : SecretKind.None;
        }

        private static bool Within((ushort First, ushort Last)[] art, ushort graphic)
        {
            foreach ((ushort first, ushort last) in art)
                if (graphic >= first && graphic <= last)
                    return true;
            return false;
        }

        /// <summary>
        /// The look of a secret passage, noting it on the map the first time. A movable
        /// lever is somebody's junk, so only a fixed item counts.
        /// </summary>
        public static bool TryLook(World world, Item item, out HighlightLook look)
        {
            look = default;
            if (!item.OnGround || item.IsMulti || item.IsCorpse || item.IsDestroyed || item.IsMovable)
                return false;

            SecretKind kind = KindOf(item.Graphic);
            if (kind == SecretKind.None)
            {
                if (!IsFalseWall(world, item))
                    return false;
                kind = SecretKind.Wall;
            }

            LooseStyle style = AppraisalPalette.Secret(kind);
            if (style.Alpha <= 0f && style.Xray <= 0f)
                return false;

            Color c = style.Color;
            float alpha = style.Alpha * (style.Pulse ? AppraisalPalette.Pulse(Time.Ticks) : 1f);
            look.Top = new Color(c.R, c.G, c.B, (byte)(255 * alpha));
            look.Weight = style.Weight;
            look.Xray = style.Xray;
            look.Label = style.Label;
            look.LabelHue = style.LabelHue;
            look.LabelRule = c;

            Note(world, item, kind, style);
            return true;
        }

        private static void Note(World world, Item item, SecretKind kind, LooseStyle style)
        {
            // An open door's leaf stands a tile off its frame: noted once it is shut.
            if (kind == SecretKind.Door && DoorData.IsOpenDoor(item.Graphic))
                return;
            string what = style.Label ?? (kind == SecretKind.Door ? "Secret door"
                : kind == SecretKind.Switch ? "Switch" : "False wall?");

            if (kind == SecretKind.Wall)
            {
                if (_announced.Add(item.Serial))
                    Say(world, what, style);
                return;
            }

            if (!_noted.Add(item.Serial))
                return;
            string color = $"#{style.Color.R:X2}{style.Color.G:X2}{style.Color.B:X2}";
            if (MapMarks.Note(FILE, item.X, item.Y, world.MapIndex, what, color, out _) == MapMarks.Outcome.New)
                Say(world, what + " · now on your map", style);
        }

        private static void Say(World world, string text, LooseStyle style)
        {
            if (style.Sound != 0 && (_lastSound == 0 || Time.Ticks - _lastSound >= SOUND_GAP_MS))
            {
                _lastSound = Time.Ticks;
                Client.Game.Audio?.PlaySound(style.Sound);
            }
            GameActions.Print(world, "※ " + text, style.LabelHue != 0 ? style.LabelHue : HUE);
        }

        // ── False walls ─────────────────────────────────────────────────────────────

        private static bool IsFalseWall(World world, Item item)
        {
            if (!IsWallArt(item.ItemData.IsWall, item.ItemData.IsImpassable, item.ItemData.IsDoor,
                    item.ItemData.IsWindow, item.ItemData.Name) || item.Graphic == WALL_OF_STONE)
                return false;

            if (_walls.TryGetValue(item.Serial, out var known) && known.X == item.X && known.Y == item.Y
                && Time.Ticks - known.At < WALL_RECHECK_MS)
                return known.Yes;

            if (_walls.Count >= CACHE_MAX)
                _walls.Clear();
            bool yes = FillsGap(world, item);
            _walls[item.Serial] = (item.X, item.Y, yes, Time.Ticks);
            return yes;
        }

        /// <summary>Solid plain wall by its tile data: no door, window, or field.</summary>
        public static bool IsWallArt(bool wall, bool impassable, bool door, bool window, string name) =>
            wall && impassable && !door && !window && name != null
            && name.IndexOf("wall", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>
        /// Beside a wall of the map's own at its height, with hardly another item wall
        /// about and no house over it (a house's additions are its owner's).
        /// </summary>
        private static bool FillsGap(World world, Item item)
        {
            if (world.Map == null || AppraisalHighlights.HouseAt(world, item.X, item.Y, 0) != 0)
                return false;
            bool beside = false;
            int items = 0;
            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dy = -1; dy <= 1; dy++)
                {
                    for (GameObject o = First(world, item.X + dx, item.Y + dy); o != null; o = o.TNext)
                    {
                        if (o is Static s)
                        {
                            if ((dx == 0) != (dy == 0) && s.ItemData.IsWall && Math.Abs(s.Z - item.Z) < 10)
                                beside = true;
                        }
                        else if (o is Item i && !i.IsMulti && i.ItemData.IsWall && !i.ItemData.IsDoor)
                        {
                            items++;
                        }
                    }
                }
            }
            return beside && items <= WALL_MAX;
        }

        private static GameObject First(World world, int x, int y)
        {
            GameObject o = world.Map.GetTile(x, y, false);
            while (o?.TPrevious != null)
                o = o.TPrevious;
            return o;
        }

        public static void Clear()
        {
            _walls.Clear();
            _announced.Clear();
            _noted.Clear();
        }
    }
}
