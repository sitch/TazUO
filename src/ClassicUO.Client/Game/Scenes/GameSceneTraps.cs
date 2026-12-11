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
        /// <summary>Where it hurts: red, the one danger colour on the map and in the world.</summary>
        private static readonly Color TrapHurt = new(0xff, 0x3b, 0x30);
        /// <summary>Where a step sets it off but the damage lands elsewhere: amber, a warning.</summary>
        private static readonly Color TrapSpring = new(0xff, 0xb0, 0x20);

        private const float TRAP_FILL = 0.5f;
        private const float TRAP_FILL_AROUND = 0.22f;
        private const float TRAP_FIELD_FILL = 0.3f;
        /// <summary>The trap's own tile seen through a wall or a ceiling's edge: plain, not loud.</summary>
        private const float TRAP_XRAY = 0.45f;
        private const ushort TRAP_HUE_TEXT = 33;

        /// <summary>
        /// In Mani Ylem mod: the tiles each trap hurts filled red and the ground that springs it
        /// ringed amber (<see cref="DungeonTraps"/>), in the world pass under the depth buffer
        /// like the Teleport overlay, so a wall in front still covers them. Breathes faster while
        /// the player stands where the next step could spring it.
        /// </summary>
        private void DrawTrapTiles(UltimaBatcher2D batcher)
        {
            if (DungeonTraps.Near.Count == 0 || _world.Player == null)
                return;

            batcher.SetStencil(DepthStencilState.DepthRead);
            int px = _world.Player.X, py = _world.Player.Y, pz = _world.Player.Z;

            IReadOnlyList<DungeonTraps.Trap> traps = DungeonTraps.Near;

            for (int n = 0; n < traps.Count; n++)
            {
                DungeonTraps.Trap t = traps[n];

                if (t.Z > _maxGroundZ)
                    continue;

                TrapArt art = t.Art;
                int reach = Math.Max(art.Hurt, art.Spring) + 1;
                bool near = DungeonTraps.Level(t.Z, pz) && DungeonTraps.Within(t.X, t.Y, reach, px, py);
                float pulse = near ? 0.65f + 0.35f * MathF.Sin(Time.Ticks / 140f) : 0.85f + 0.15f * MathF.Sin(Time.Ticks / 400f);

                for (int dx = -art.Spring; dx <= art.Spring; dx++)
                {
                    for (int dy = -art.Spring; dy <= art.Spring; dy++)
                    {
                        int x = t.X + dx, y = t.Y + dy;
                        int ring = Math.Max(Math.Abs(dx), Math.Abs(dy));
                        bool hurts = ring <= art.Hurt;
                        float depth = TrapDepth(x, y, t.Z);
                        TrapDiamond(x, y, t.Z, out Vector2 pos, out UltimaBatcher2D.YOffsets off);

                        if (ring == 0)
                        {
                            float fill = art.Field ? TRAP_FIELD_FILL : TRAP_FILL;
                            FillTeleportDiamond(batcher, pos, ref off, TrapHurt, fill * pulse, depth);
                            EdgeTeleportDiamond(batcher, pos, off, TrapHurt, pulse, art.Field ? 1f : 2f, depth,
                                !art.Field || !DungeonTraps.IsFieldAt(x, y - 1), !art.Field || !DungeonTraps.IsFieldAt(x + 1, y),
                                !art.Field || !DungeonTraps.IsFieldAt(x, y + 1), !art.Field || !DungeonTraps.IsFieldAt(x - 1, y));
                            continue;
                        }

                        if (hurts)
                        {
                            FillTeleportDiamond(batcher, pos, ref off, TrapHurt, TRAP_FILL_AROUND * pulse, depth);
                            // The square's own border, not a grid over it.
                            EdgeTeleportDiamond(batcher, pos, off, TrapHurt, 0.8f * pulse, 2f, depth,
                                dy == -art.Hurt, dx == art.Hurt, dy == art.Hurt, dx == -art.Hurt);
                            continue;
                        }

                        // Ground that springs it: only the outer border, so a room of traps stays readable.
                        EdgeTeleportDiamond(batcher, pos, off, TrapSpring, 0.7f * pulse, near ? 2f : 1.5f, depth,
                            dy == -art.Spring, dx == art.Spring, dy == art.Spring, dx == -art.Spring);
                    }
                }
            }

            batcher.SetStencil(null);
        }

        /// <summary>
        /// Over everything, after the world: each trap's tile again, faint, where a wall hides it,
        /// and its name over it. A field is many tiles of one thing, so it goes unlabelled.
        /// </summary>
        private void DrawTrapLabels(UltimaBatcher2D batcher)
        {
            if (DungeonTraps.Near.Count == 0 || _world.Player == null)
                return;

            Texture2D plate = SolidColorTextureCache.GetTexture(new Color(0x0d, 0x10, 0x17));
            Texture2D rule = SolidColorTextureCache.GetTexture(TrapHurt);

            IReadOnlyList<DungeonTraps.Trap> traps = DungeonTraps.Near;

            for (int n = 0; n < traps.Count; n++)
            {
                DungeonTraps.Trap t = traps[n];

                if (t.Z > _maxGroundZ)
                    continue;

                TrapDiamond(t.X, t.Y, t.Z, out Vector2 pos, out UltimaBatcher2D.YOffsets off);
                if (!t.Art.Field)
                    EdgeTeleportDiamond(batcher, pos, off, TrapHurt, TRAP_XRAY, 1f, 0f, true, true, true, true);

                if (t.Art.Field)
                    continue;

                var key = (t.X, t.Y);
                _labelStack.TryGetValue(key, out int stacked);
                _labelStack[key] = stacked + 1;

                RenderedText rt = HighlightLabel(t.Art.Label, TRAP_HUE_TEXT);
                int w = rt.Width + 6;
                int h = rt.Height + 1;
                int lx = (int)pos.X + 22 - (w >> 1);
                int ly = (int)pos.Y - off.Top - h - 6 - stacked * (h + 2);
                batcher.Draw(plate, new Rectangle(lx, ly, w, h), new Vector3(0, 0, 0.78f));
                batcher.Draw(rule, new Rectangle(lx, ly + h - 1, w, 1), new Vector3(0, 0, 1f));
                rt.Draw(batcher, lx + 3, ly, 1f);
            }
        }

        /// <summary>A level diamond at z: dungeon floors are flat, and a trap's reach is a square at its height.</summary>
        private void TrapDiamond(int x, int y, int z, out Vector2 pos, out UltimaBatcher2D.YOffsets off)
        {
            pos = new Vector2((x - y) * 22 - _offset.X - 22, (x + y) * 22 - _offset.Y - 22);
            int level = z << 2;
            off = new UltimaBatcher2D.YOffsets { Top = level, Right = level, Left = level, Bottom = level };
        }

        /// <summary>As View.CalculateDepthZ gives a floor at x,y,z, a hair over it like the Teleport tiles.</summary>
        private static float TrapDepth(int x, int y, int z) => (x + y) + (127 + z) * 0.01f + TELEPORT_DEPTH_SURFACE;
    }
}
