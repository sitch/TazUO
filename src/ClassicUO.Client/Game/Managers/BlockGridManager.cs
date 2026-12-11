// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;

namespace ClassicUO.Game.Managers
{
    /// <summary>
    /// In Mani Ylem mod: a world overlay of the server's resource banks (8x8 ore and fish, 4x3 wood),
    /// drawn by <see cref="Scenes.GameScene"/> as fine lines on the block boundaries, plus a
    /// countdown at a block's centre until its bank is back. Scripts drive it
    /// (LegionAPI.ShowBlockGrid / SetBlockTimer); nothing is saved, so a client restart starts
    /// clean and the script that knows the clocks sets them again.
    /// </summary>
    internal sealed class BlockGridManager
    {
        public static BlockGridManager Instance { get; } = new BlockGridManager();

        internal readonly struct Timer
        {
            public readonly uint ReadyAt;
            public readonly ushort Hue;

            public Timer(uint readyAt, ushort hue)
            {
                ReadyAt = readyAt;
                Hue = hue;
            }
        }

        /// <summary>One set of lines: the bank grid, or a second one beside it (a skill's 5x5 squares
        /// against the 8x8 blocks), dashed so the two read apart where they cross.</summary>
        internal sealed class Layer
        {
            public bool Show;
            public ushort Hue = 1153;
            public int Size = 8;
            public int SizeY = 8;
            public int Radius = 24;
            public int Thickness = 1;
            /// <summary>Tiles a dash runs and then a gap, along the line; 0 is a solid line.</summary>
            public int Dash;
        }

        public const int LAYERS = 2;

        /// <summary>
        /// The farthest a layer reaches from the player, in tiles. The client only holds objects
        /// within ~24 tiles of the player and a zoomed-out view shows little past 50, while the
        /// lines cost (radius² / block size) segments a frame.
        /// </summary>
        public const int MAX_RADIUS = 64;

        /// <summary>
        /// The longest timer, in seconds: <see cref="Left"/> reads the span as a signed 32-bit
        /// millisecond count, which a longer one would wrap into "ready".
        /// </summary>
        public const double MAX_TIMER_SECONDS = int.MaxValue / 1000 - 1;

        /// <summary>Layer 0 is the bank grid, which the countdowns' blocks are counted on.</summary>
        public readonly Layer[] Layers = { new Layer(), new Layer() };

        public bool Show => Layers[0].Show;
        public bool AnyShown => Layers[0].Show || Layers[1].Show;
        public ushort Hue => Layers[0].Hue;
        public int Size => Layers[0].Size;
        /// <summary>Block height in tiles; <see cref="Size"/> is its width (RunUO's lumber banks are 4x3).</summary>
        public int SizeY => Layers[0].SizeY;
        public int Radius => Layers[0].Radius;

        /// <summary>The farthest from the player that anything is drawn: the countdowns' radius (layer 0's) or a shown layer's.</summary>
        public int Reach => Layers[1].Show ? Math.Max(Layers[0].Radius, Layers[1].Radius) : Layers[0].Radius;
        public int Thickness => Layers[0].Thickness;

        /// <summary>(map, block x, block y) → when the bank is back, in <see cref="Time.Ticks"/>.</summary>
        public readonly Dictionary<(int map, int bx, int by), Timer> Timers = new();

        private BlockGridManager() { }

        public void SetGrid(bool show, ushort hue, int size, int radius, int thickness, int sizeY = 0, int layer = 0, int dash = 0)
        {
            Layer l = Layers[layer < 0 || layer >= LAYERS ? 0 : layer];
            l.Show = show;
            l.Hue = hue;
            l.Size = size < 1 ? 8 : size;
            l.SizeY = sizeY < 1 ? l.Size : sizeY;
            l.Radius = radius < 1 ? 24 : Math.Min(radius, MAX_RADIUS);
            l.Thickness = thickness < 1 ? 1 : thickness;
            l.Dash = dash < 0 ? 0 : dash;
        }

        public void SetTimer(int map, int bx, int by, double seconds, ushort hue)
        {
            if (!(seconds > 0))
            {
                Timers.Remove((map, bx, by));
                return;
            }

            Timers[(map, bx, by)] = new Timer(unchecked(Time.Ticks + (uint)(Math.Min(seconds, MAX_TIMER_SECONDS) * 1000)), hue);
        }

        public void ClearTimers() => Timers.Clear();

        /// <summary>Back to the state of a fresh client: no layer shown, no timer. For the scene unloading.</summary>
        public void Reset()
        {
            for (int i = 0; i < LAYERS; i++)
                Layers[i] = new Layer();

            Timers.Clear();
        }

        /// <summary>Milliseconds left on a timer; zero or less once the bank is back.</summary>
        public static int Left(in Timer t) => unchecked((int)(t.ReadyAt - Time.Ticks));
    }
}
