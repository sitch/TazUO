// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Game.Scenes
{
    public partial class GameScene
    {
        /// <summary>A block's countdown text, rebuilt only when its m:ss or hue changes.</summary>
        private readonly Dictionary<(int map, int bx, int by), (string text, ushort hue, RenderedText rt)> _blockLabels = new();
        private readonly List<(int map, int bx, int by)> _blockScratch = new();

        // Land Z at the corners within the grids' reach of the player, read once per player tile:
        // the lines pass each corner twice a frame a layer, and Z is fixed for a map.
        private sbyte[] _cornerZ;
        private int _cornerZMap = -1;
        private int _cornerZX;
        private int _cornerZY;
        private int _cornerZOriginX;
        private int _cornerZOriginY;
        private int _cornerZSide;

        /// <summary>
        /// In Mani Ylem mod: the bank grid and its countdowns (<see cref="BlockGridManager"/>).
        ///
        /// Drawn in the overlay pass, under the camera transform, after the lights: a line darkened
        /// with the night would be lost against rock. A boundary runs along tile corners, and each
        /// corner sits at the height the land is drawn at there (the stretched-land rule: a corner
        /// is the Z of the land cell it tops), so on a mountainside the line follows the slope.
        /// Where the land is not drawn at all (above the player's ceiling: the rock over a cave)
        /// the corner drops to the player's Z, which in a cave is the floor.
        /// </summary>
        private void DrawBlockGrid(UltimaBatcher2D batcher)
        {
            BlockGridManager grid = BlockGridManager.Instance;

            if (!grid.AnyShown && grid.Timers.Count == 0)
            {
                // Nothing to draw: the labels of timers that were cleared go with them.
                ClearBlockLabels();

                return;
            }

            if (_world.Player == null || _world.Map == null)
            {
                return;
            }

            int px = _world.Player.X;
            int py = _world.Player.Y;

            if (grid.AnyShown)
            {
                CacheCornerZ(px, py, grid.Reach);
            }
            else
            {
                _cornerZ = null;
            }

            for (int i = BlockGridManager.LAYERS - 1; i >= 0; i--)
            {
                BlockGridManager.Layer layer = grid.Layers[i];

                if (layer.Show)
                {
                    DrawGridLines(batcher, layer, px, py);
                }
            }

            int x0 = px - grid.Radius;
            int x1 = px + grid.Radius;
            int y0 = py - grid.Radius;
            int y1 = py + grid.Radius;

            DrawBlockTimers(batcher, grid, x0, x1, y0, y1);
        }

        /// <summary>
        /// One layer's lines within its radius of the player. Lines of constant x (between tiles
        /// x-1 and x) are a run of corner-to-corner segments down the y axis; then the same across.
        /// A dashed layer skips every other run of <see cref="BlockGridManager.Layer.Dash"/>
        /// segments, counted from the world's origin so the dashes stay put as the player walks.
        /// </summary>
        private void DrawGridLines(UltimaBatcher2D batcher, BlockGridManager.Layer layer, int px, int py)
        {
            int size = layer.Size;
            int sizeY = layer.SizeY;
            int dash = layer.Dash;
            int x0 = px - layer.Radius;
            int x1 = px + layer.Radius;
            int y0 = py - layer.Radius;
            int y1 = py + layer.Radius;
            Texture2D white = SolidColorTextureCache.GetTexture(Color.White);
            Vector3 hue = ShaderHueTranslator.GetHueVector(layer.Hue, false, 0.85f);
            float stroke = layer.Thickness;

            for (int x = FirstLine(x0, size); x <= x1 + 1; x += size)
            {
                Vector2 a = CornerToScreen(x, y0);

                for (int y = y0 + 1; y <= y1 + 1; y++)
                {
                    Vector2 b = CornerToScreen(x, y);

                    if (dash == 0 || ((y - 1) / dash & 1) == 0)
                    {
                        batcher.DrawLine(white, a, b, hue, stroke, 0f);
                    }

                    a = b;
                }
            }

            for (int y = FirstLine(y0, sizeY); y <= y1 + 1; y += sizeY)
            {
                Vector2 a = CornerToScreen(x0, y);

                for (int x = x0 + 1; x <= x1 + 1; x++)
                {
                    Vector2 b = CornerToScreen(x, y);

                    if (dash == 0 || ((x - 1) / dash & 1) == 0)
                    {
                        batcher.DrawLine(white, a, b, hue, stroke, 0f);
                    }

                    a = b;
                }
            }
        }

        /// <summary>
        /// Called when the scene unloads: the countdown labels' textures are destroyed and the
        /// manager, which outlives the scene, starts clean, so a character that logs in next
        /// does not see the last one's grid and timers.
        /// </summary>
        private void UnloadBlockGrid()
        {
            ClearBlockLabels();
            _cornerZ = null;
            _cornerZMap = -1;
            BlockGridManager.Instance.Reset();
        }

        private void ClearBlockLabels()
        {
            if (_blockLabels.Count == 0)
            {
                return;
            }

            foreach (var label in _blockLabels.Values)
            {
                label.rt?.Destroy();
            }

            _blockLabels.Clear();
        }

        /// <summary>
        /// Fills the corner Z window for the corners a grid within <paramref name="radius"/> of
        /// (px, py) draws: x and y in [p - radius, p + radius + 1].
        /// </summary>
        private void CacheCornerZ(int px, int py, int radius)
        {
            int side = 2 * radius + 2;
            int map = _world.Map.Index;

            if (_cornerZ != null && map == _cornerZMap && px == _cornerZX && py == _cornerZY && side == _cornerZSide)
            {
                return;
            }

            if (_cornerZ == null || _cornerZ.Length != side * side)
            {
                _cornerZ = new sbyte[side * side];
            }

            for (int j = 0; j < side; j++)
            {
                for (int i = 0; i < side; i++)
                {
                    _cornerZ[j * side + i] = _world.Map.GetTileZ(px - radius + i, py - radius + j);
                }
            }

            _cornerZMap = map;
            _cornerZX = px;
            _cornerZY = py;
            _cornerZOriginX = px - radius;
            _cornerZOriginY = py - radius;
            _cornerZSide = side;
        }

        private sbyte CornerZ(int cx, int cy)
        {
            if (_cornerZ != null)
            {
                int i = cx - _cornerZOriginX;
                int j = cy - _cornerZOriginY;

                if ((uint)i < (uint)_cornerZSide && (uint)j < (uint)_cornerZSide)
                {
                    return _cornerZ[j * _cornerZSide + i];
                }
            }

            return _world.Map.GetTileZ(cx, cy);
        }

        private void DrawBlockTimers(UltimaBatcher2D batcher, BlockGridManager grid, int x0, int x1, int y0, int y1)
        {
            int map = _world.Map.Index;
            int size = grid.Size;
            int sizeY = grid.SizeY;

            _blockScratch.Clear();

            foreach (KeyValuePair<(int map, int bx, int by), BlockGridManager.Timer> kv in grid.Timers)
            {
                int left = BlockGridManager.Left(kv.Value);

                if (left <= 0)
                {
                    _blockScratch.Add(kv.Key);
                    continue;
                }

                (int m, int bx, int by) = kv.Key;
                int cx = bx * size + size / 2;
                int cy = by * sizeY + sizeY / 2;

                if (m != map || cx < x0 || cx > x1 || cy < y0 || cy > y1)
                {
                    continue;
                }

                string text = Countdown(left);
                ushort hue = kv.Value.Hue != 0 ? kv.Value.Hue : grid.Hue;

                if (!_blockLabels.TryGetValue(kv.Key, out var label) || label.text != text || label.hue != hue)
                {
                    label.rt?.Destroy();
                    label = (text, hue, RenderedText.Create(text, hue, 0xFF, true, FontStyle.BlackBorder));
                    _blockLabels[kv.Key] = label;
                }

                Vector2 p = CornerToScreen(cx, cy);
                label.rt.Draw(batcher, (int)p.X - (label.rt.Width >> 1), (int)p.Y + 22 - (label.rt.Height >> 1));
            }

            // A bank that is back stops counting; its label goes with it.
            foreach ((int map, int bx, int by) key in _blockScratch)
            {
                grid.Timers.Remove(key);
            }

            if (_blockLabels.Count > grid.Timers.Count)
            {
                _blockScratch.Clear();

                foreach ((int map, int bx, int by) key in _blockLabels.Keys)
                {
                    if (!grid.Timers.ContainsKey(key))
                    {
                        _blockScratch.Add(key);
                    }
                }

                foreach ((int map, int bx, int by) key in _blockScratch)
                {
                    _blockLabels[key].rt?.Destroy();
                    _blockLabels.Remove(key);
                }
            }
        }

        private static int FirstLine(int from, int size)
        {
            int r = from % size;

            return r == 0 ? from : from + (size - (r < 0 ? r + size : r));
        }

        /// <summary>Rounded up, so a countdown never reads 0:00 while the bank is still out.</summary>
        private static string Countdown(int ms)
        {
            int s = (ms + 999) / 1000;

            return s >= 3600
                ? $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}"
                : $"{s / 60}:{s % 60:00}";
        }

        /// <summary>
        /// The top vertex of tile (cx, cy) in the space objects' RealScreenPosition is in (see
        /// GameObject.UpdateRealScreenPosition and Batcher2D.DrawStretchedLand).
        /// </summary>
        private Vector2 CornerToScreen(int cx, int cy)
        {
            sbyte z = CornerZ(cx, cy);

            if (z == -125 || z > _maxGroundZ)
            {
                z = _world.Player.Z;
            }

            return new Vector2(
                (cx - cy) * 22 - _offset.X,
                (cx + cy) * 22 - (z << 2) - _offset.Y - 22
            );
        }
    }
}
