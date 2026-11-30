// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using ClassicUO.Input;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Game.Scenes
{
    public partial class GameScene
    {
        private static readonly Color TeleportWalkable = new(0x2e, 0xe6, 0x5c);
        private static readonly Color TeleportOnly = new(0xff, 0xc8, 0x1e);
        private static readonly Color TeleportRefused = new(0xff, 0x32, 0x32);

        private const float TELEPORT_FILL = 0.34f;
        private const float TELEPORT_EDGE = 0.95f;
        private const float TELEPORT_FADED = 0.3f;

        // Over a floor or the land and its own clutter's base, under mobiles and anything a row nearer.
        private const float TELEPORT_DEPTH_LAND = RenderDepth.Land + 0.005f;
        private const float TELEPORT_DEPTH_SURFACE = RenderDepth.Surface + 0.005f;

        private const ushort TELEPORT_HUE_GOOD = 68;
        private const ushort TELEPORT_HUE_ONLY = 53;
        private const ushort TELEPORT_HUE_BAD = 33;

        private bool _teleportTargets;

        /// <summary>
        /// In Mani Ylem mod: the Teleport cursor's destinations (<see cref="TeleportTargets"/>),
        /// in the world pass under the depth buffer, so a wall still hides the tile behind it.
        /// Gold where only the teleport gets there, green where the player could walk.
        /// </summary>
        private void DrawTeleportTargets(UltimaBatcher2D batcher)
        {
            if (!_teleportTargets)
                return;

            float life = TeleportLife();
            batcher.SetStencil(DepthStencilState.DepthRead);

            foreach (TeleportTargets.Destination d in TeleportTargets.Instance.Destinations)
            {
                GameObject obj = d.Object;

                if (obj.IsDestroyed || !TeleportTileShown(obj))
                    continue;

                Color color = d.Walk >= 0 ? TeleportWalkable : TeleportOnly;
                float depth = obj.CalculateDepthZ() + (obj is Land ? TELEPORT_DEPTH_LAND : TELEPORT_DEPTH_SURFACE);

                TeleportDiamond(obj, d.Z, out Vector2 pos, out UltimaBatcher2D.YOffsets off);
                FillTeleportDiamond(batcher, pos, ref off, color, TELEPORT_FILL * life, depth);

                // The border of each patch, not a grid over it.
                TeleportTargets t = TeleportTargets.Instance;
                EdgeTeleportDiamond(
                    batcher, pos, off, color, TELEPORT_EDGE * life, 2f, depth,
                    !t.HasNear(obj.X, obj.Y - 1, d.Z),
                    !t.HasNear(obj.X + 1, obj.Y, d.Z),
                    !t.HasNear(obj.X, obj.Y + 1, d.Z),
                    !t.HasNear(obj.X - 1, obj.Y, d.Z)
                );
            }

            batcher.SetStencil(null);
        }

        /// <summary>
        /// The overlay's strength: full when the cursor opens, falling evenly to TELEPORT_FADED
        /// at 30 s. From there the server takes the cursor back any moment, and it breathes.
        /// </summary>
        private static float TeleportLife()
        {
            float left = TeleportTargets.Instance.Remaining;

            if (left > 0f)
                return TELEPORT_FADED + (1f - TELEPORT_FADED) * left;

            return TELEPORT_FADED * (0.75f + 0.5f * MathF.Abs(MathF.Sin(Time.Ticks / 160f)));
        }

        /// <summary>The verdict under the mouse, over everything: the tile ringed, and in words what the server would say.</summary>
        private void DrawTeleportHover(UltimaBatcher2D batcher)
        {
            if (!_teleportTargets || !UIManager.IsMouseOverWorld || SelectedObject.Object is not GameObject obj || obj.IsDestroyed)
                return;
            if (obj is not (Land or Static or Multi or Entity))
                return;

            TeleportTargets targets = TeleportTargets.Instance;
            TeleportVerdict verdict = targets.Verdict(obj);
            if (!targets.Destined(obj, out int z, out _))
                z = obj.Z;

            int range = Math.Max(Math.Abs(obj.X - _world.Player.X), Math.Abs(obj.Y - _world.Player.Y));
            int walk = targets.WalkSteps(obj.X, obj.Y, z);
            bool ok = verdict == TeleportVerdict.Ok;
            Color color = !ok ? TeleportRefused : walk >= 0 ? TeleportWalkable : TeleportOnly;
            ushort hue = !ok ? TELEPORT_HUE_BAD : walk >= 0 ? TELEPORT_HUE_GOOD : TELEPORT_HUE_ONLY;
            string text = verdict switch
            {
                TeleportVerdict.Ok => walk >= 0 ? $"Teleport · {range}" : $"★ Teleport · {range}",
                TeleportVerdict.TooFar => $"Too far · {range}",
                TeleportVerdict.NoSight => "No line of sight",
                TeleportVerdict.House => "House",
                _ => "Blocked",
            };

            float left = TeleportTargets.CURSOR_SEC - targets.Age;
            text += left > 0 ? $" · {(int)MathF.Ceiling(left)}s" : " · fading";

            TeleportDiamond(obj, z, out Vector2 pos, out UltimaBatcher2D.YOffsets off);
            FillTeleportDiamond(batcher, pos, ref off, color, 0.3f, 0f);
            EdgeTeleportDiamond(batcher, pos, off, color, 1f, 2f, 0f, true, true, true, true);

            RenderedText rt = HighlightLabel(text, hue);
            int w = rt.Width + 6;
            int h = rt.Height + 1;
            int lx = (int)pos.X + 22 - (w >> 1);
            int ly = (int)pos.Y - off.Top - h - 8;

            batcher.Draw(SolidColorTextureCache.GetTexture(new Color(0x0d, 0x10, 0x17)), new Rectangle(lx, ly, w, h), new Vector3(0, 0, 0.8f));
            batcher.Draw(SolidColorTextureCache.GetTexture(color), new Rectangle(lx, ly + h - 1, w, 1), new Vector3(0, 0, 1f));
            rt.Draw(batcher, lx + 3, ly, 1f);
        }

        /// <summary>Only a tile that is drawn: nothing over the player's ceiling, no hidden roof.</summary>
        private bool TeleportTileShown(GameObject obj)
        {
            if (obj.Z > _maxGroundZ)
                return false;
            if (obj is Land)
                return true;
            if (obj.Z >= _maxZ && _maxZ < 127)
                return false;

            return obj switch
            {
                Static s => !(_noDrawRoofs && s.ItemData.IsRoof),
                Multi m => !(_noDrawRoofs && m.ItemData.IsRoof),
                _ => true,
            };
        }

        /// <summary>The tile's diamond: along the slope for land, level at z for a floor or a table.</summary>
        private void TeleportDiamond(GameObject obj, int z, out Vector2 pos, out UltimaBatcher2D.YOffsets off)
        {
            int x = obj.X, y = obj.Y;
            pos = new Vector2((x - y) * 22 - _offset.X - 22, (x + y) * 22 - _offset.Y - 22);

            if (obj is Land { IsStretched: true })
            {
                off = new UltimaBatcher2D.YOffsets
                {
                    Top = _world.Map.GetTileZ(x, y) << 2,
                    Right = _world.Map.GetTileZ(x + 1, y) << 2,
                    Left = _world.Map.GetTileZ(x, y + 1) << 2,
                    Bottom = _world.Map.GetTileZ(x + 1, y + 1) << 2,
                };
            }
            else
            {
                int level = z << 2;
                off = new UltimaBatcher2D.YOffsets { Top = level, Right = level, Left = level, Bottom = level };
            }
        }

        private static void FillTeleportDiamond(UltimaBatcher2D batcher, Vector2 pos, ref UltimaBatcher2D.YOffsets off, Color color, float alpha, float depth)
        {
            Vector3 up = Vector3.UnitZ;
            batcher.DrawStretchedLand(
                SolidColorTextureCache.GetTexture(color), pos, new Rectangle(0, 0, 1, 1),
                ref off, ref up, ref up, ref up, ref up, new Vector3(0, ShaderHueTranslator.SHADER_NONE, alpha), depth
            );
        }

        private static void EdgeTeleportDiamond(
            UltimaBatcher2D batcher, Vector2 pos, UltimaBatcher2D.YOffsets off, Color color, float alpha, float stroke, float depth,
            bool north, bool east, bool south, bool west)
        {
            if (!north && !east && !south && !west)
                return;

            Texture2D line = SolidColorTextureCache.GetTexture(color);
            var hue = new Vector3(0, ShaderHueTranslator.SHADER_NONE, alpha);
            var top = new Vector2(pos.X + 22, pos.Y - off.Top);
            var right = new Vector2(pos.X + 44, pos.Y + 22 - off.Right);
            var left = new Vector2(pos.X, pos.Y + 22 - off.Left);
            var bottom = new Vector2(pos.X + 22, pos.Y + 44 - off.Bottom);

            if (north)
                batcher.DrawLine(line, top, right, hue, stroke, depth);
            if (east)
                batcher.DrawLine(line, right, bottom, hue, stroke, depth);
            if (south)
                batcher.DrawLine(line, bottom, left, hue, stroke, depth);
            if (west)
                batcher.DrawLine(line, left, top, hue, stroke, depth);
        }
    }
}
