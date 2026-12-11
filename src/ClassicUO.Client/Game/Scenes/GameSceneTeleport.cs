// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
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
        private static readonly Color TeleportRound = new(0xc8, 0xe6, 0x2e);
        private static readonly Color TeleportOnly = new(0xff, 0xc8, 0x1e);
        private static readonly Color TeleportBuilding = new(0x28, 0xd2, 0xff);
        private static readonly Color TeleportRefused = new(0xff, 0x32, 0x32);

        private const float TELEPORT_FILL = 0.34f;
        private const float TELEPORT_EDGE = 0.95f;
        private const float TELEPORT_FILL_FADED = 0.35f;
        private const float TELEPORT_EDGE_FADED = 0.6f;
        /// <summary>The gold is what the spell is for: a fuller fill than the green.</summary>
        private const float TELEPORT_ONLY_FILL = 1.35f;

        // Over a floor or the land and its own clutter's base, under mobiles and anything a row nearer.
        private const float TELEPORT_DEPTH_LAND = RenderDepth.Land + 0.005f;
        private const float TELEPORT_DEPTH_SURFACE = RenderDepth.Surface + 0.005f;

        private const ushort TELEPORT_HUE_TEXT = 1153;

        private bool _teleportTargets;

        /// <summary>
        /// In Mani Ylem mod: the Teleport cursor's destinations (<see cref="TeleportTargets"/>),
        /// in the world pass under the depth buffer, so a wall still hides the tile behind it.
        /// Gold where only the teleport gets there, green where the player could walk.
        /// </summary>
        private void DrawTeleportTargets(UltimaBatcher2D batcher)
        {
            if (!_teleportTargets || TeleportTargets.Instance.Hinting)
                return;

            TeleportStrength(out float fill, out float edge);
            TeleportTargets t = TeleportTargets.Instance;
            batcher.SetStencil(DepthStencilState.DepthRead);

            IReadOnlyList<TeleportTargets.Destination> destinations = t.Destinations;

            for (int i = 0; i < destinations.Count; i++)
            {
                TeleportTargets.Destination d = destinations[i];
                GameObject obj = d.Object;

                if (obj.IsDestroyed || !TeleportTileShown(obj))
                    continue;

                bool only = d.Walk < 0;
                Color color = TeleportShade(d);
                float depth = obj.CalculateDepthZ() + (obj is Land ? TELEPORT_DEPTH_LAND : TELEPORT_DEPTH_SURFACE);

                TeleportDiamond(obj, d.Z, out Vector2 pos, out UltimaBatcher2D.YOffsets off);
                FillTeleportDiamond(batcher, pos, ref off, color, only ? fill * TELEPORT_ONLY_FILL : fill, depth);

                // The border of each patch, not a grid over it.
                EdgeTeleportDiamond(
                    batcher, pos, off, color, edge, 2f, depth,
                    !t.HasNear(obj.X, obj.Y - 1, d.Z, only),
                    !t.HasNear(obj.X + 1, obj.Y, d.Z, only),
                    !t.HasNear(obj.X, obj.Y + 1, d.Z, only),
                    !t.HasNear(obj.X - 1, obj.Y, d.Z, only)
                );
            }

            batcher.SetStencil(null);
        }

        /// <summary>
        /// The overlay's strength. It comes up with the cast, is full when the cursor opens, and
        /// fades evenly over the 30 s the server promises: the fill most, the border never so far
        /// that it can't be read. Past those 30 s the server may take the cursor back any moment,
        /// and it breathes.
        /// </summary>
        private static void TeleportStrength(out float fill, out float edge)
        {
            TeleportTargets t = TeleportTargets.Instance;

            if (!t.Active)
            {
                fill = TELEPORT_FILL * 0.5f * t.CastProgress;
                edge = TELEPORT_EDGE * 0.6f * t.CastProgress;
                return;
            }

            float left = t.Remaining;
            float breath = left > 0f ? 1f : 0.7f + 0.3f * MathF.Sin(Time.Ticks / 200f);

            fill = TELEPORT_FILL * (TELEPORT_FILL_FADED + (1f - TELEPORT_FILL_FADED) * left) * breath;
            edge = TELEPORT_EDGE * (TELEPORT_EDGE_FADED + (1f - TELEPORT_EDGE_FADED) * left) * breath;
        }

        /// <summary>Green where a walk goes straight there, through lime the longer the way round, gold where there is none, cyan up on a building.</summary>
        private static Color TeleportShade(in TeleportTargets.Destination d) =>
            d.Building ? TeleportBuilding : d.Walk < 0 ? TeleportOnly : Color.Lerp(TeleportWalkable, TeleportRound, d.Detour);

        /// <summary>The finds, then the verdict under the mouse, over everything: the tile ringed, and in words what the server would say.</summary>
        private void DrawTeleportHover(UltimaBatcher2D batcher)
        {
            if (!_teleportTargets)
                return;

            if (TeleportTargets.Instance.Hinting)
            {
                DrawTeleportHints(batcher);
                return;
            }

            DrawTeleportSecrets(batcher);

            if (!UIManager.IsMouseOverWorld || TeleportPick(out TeleportSecret secret) is not { IsDestroyed: false } obj)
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
            Color color = !ok ? TeleportRefused : secret != TeleportSecret.None ? TeleportSecretShade(secret) : walk >= 0 ? TeleportWalkable : TeleportOnly;
            string name = SecretName(secret, targets, obj.X, obj.Y, z, walk < 0 ? "★ Teleport" : "Teleport");
            string text = verdict switch
            {
                TeleportVerdict.Ok => walk > 2 * range + 6 ? $"{name} · {range} (walk {walk})" : $"{name} · {range}",
                TeleportVerdict.TooFar => $"Too far · {range}",
                TeleportVerdict.NoSight => "No line of sight",
                TeleportVerdict.House => "House",
                _ => "Blocked",
            };

            TeleportDiamond(obj, z, out Vector2 pos, out UltimaBatcher2D.YOffsets off);
            FillTeleportDiamond(batcher, pos, ref off, color, 0.3f, 0f);
            EdgeTeleportDiamond(batcher, pos, off, color, 1f, 2f, 0f, true, true, true, true);

            // The time left, or the cast's progress, along the foot in the verdict's colour.
            float span = targets.Active ? targets.Remaining : targets.CastProgress;
            DrawPlateLabel(
                batcher, HighlightLabel(text, TELEPORT_HUE_TEXT), (int)pos.X + 22, (int)pos.Y - off.Top - 8,
                color, 2, 3, 0.8f, span
            );
        }

        /// <summary>
        /// What a find is called: "★ Nook", "★ Upstairs" and the like, or <paramref name="plain"/> for an
        /// ordinary tile.
        /// </summary>
        private static string SecretName(TeleportSecret secret, TeleportTargets targets, int x, int y, int z, string plain) =>
            secret switch
            {
                TeleportSecret.Gap => "★ Through a gap",
                TeleportSecret.Ledge => "★ Nook",
                TeleportSecret.Hidden => "★ Out of sight",
                TeleportSecret.Building => targets.UnderCover(x, y, z) ? "★ Upstairs" : "★ On the building",
                _ => plain,
            };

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

        /// <summary>The screen plane's point under the middle of tile x,y at height 0.</summary>
        private Vector2 TileCenter(int x, int y) => new((x - y) * 22 - _offset.X, (x + y) * 22 - _offset.Y);

        /// <summary>The tile's diamond: along the slope for land, level at z for a floor or a table.</summary>
        private void TeleportDiamond(GameObject obj, int z, out Vector2 pos, out UltimaBatcher2D.YOffsets off)
        {
            int x = obj.X, y = obj.Y;

            if (obj is Land { IsStretched: true })
            {
                pos = TileCenter(x, y) - new Vector2(22, 22);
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
                LevelDiamond(x, y, z, out pos, out off);
            }
        }

        /// <summary>A level diamond at z: dungeon floors are flat, and a trap's reach is a square at its height.</summary>
        private void LevelDiamond(int x, int y, int z, out Vector2 pos, out UltimaBatcher2D.YOffsets off)
        {
            pos = TileCenter(x, y) - new Vector2(22, 22);
            int level = z << 2;
            off = new UltimaBatcher2D.YOffsets { Top = level, Right = level, Left = level, Bottom = level };
        }

        private static void FillTeleportDiamond(UltimaBatcher2D batcher, Vector2 pos, ref UltimaBatcher2D.YOffsets off, Color color, float alpha, float depth)
        {
            // Up a hair: the pixels on an upper edge show this tile's art (it is drawn over the one
            // behind), so this tile's fill has to own them, or the depth test leaves a seam.
            pos.Y -= 0.25f;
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
