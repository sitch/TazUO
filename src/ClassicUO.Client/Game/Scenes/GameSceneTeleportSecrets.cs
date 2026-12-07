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
        private static readonly Color TeleportSecretColor = new(0xff, 0x3c, 0xe0);

        /// <summary>How far in front of a tile (in x+y) art can stand and still reach up over it: a wall three storeys up.</summary>
        private const int TELEPORT_COVER_REACH = 24;
        /// <summary>The diamond's middle and a point towards each corner.</summary>
        private static readonly (int x, int y)[] _teleportSamples = { (0, 0), (-10, 0), (10, 0), (0, -5), (0, 5) };

        /// <summary>A piece of art standing before something: its place in the world and on the screen's plane.</summary>
        private readonly record struct TeleportOccluder(ushort Graphic, int Row, int Z, int Left, int Top, int Right, int Bottom);

        private readonly List<TeleportSecrets.Spot> _teleportSpots = new();
        private readonly List<bool> _teleportHidden = new();
        private readonly List<int> _teleportStars = new();
        private readonly Dictionary<(int, int, int), bool> _teleportCovered = new();
        private readonly Dictionary<int, List<TeleportOccluder>> _teleportOccluders = new();
        private TeleportSecret[] _teleportSecrets = Array.Empty<TeleportSecret>();
        private (uint judged, uint flooded, int maxZ, bool roofs) _teleportSecretsAt;

        /// <summary>What of the destinations can't be seen, and which are worth a star. Only when they were judged anew.</summary>
        private void FindTeleportSecrets()
        {
            TeleportTargets t = TeleportTargets.Instance;
            var at = (t.JudgedAt, t.FloodedAt, _maxZ, _noDrawRoofs);

            if (at == _teleportSecretsAt && _teleportSpots.Count == t.Destinations.Count)
                return;

            // What stands in front changes with a step, a door or a roof, not with every verdict.
            if (t.FloodedAt != _teleportSecretsAt.flooded || _maxZ != _teleportSecretsAt.maxZ || _noDrawRoofs != _teleportSecretsAt.roofs)
            {
                _teleportCovered.Clear();
                FindTeleportOccluders();
            }

            _teleportSecretsAt = at;
            _teleportSpots.Clear();
            _teleportHidden.Clear();

            foreach (TeleportTargets.Destination d in t.Destinations)
            {
                GameObject obj = d.Object;
                bool hidden = !TeleportTileShown(obj) || TeleportCovered(obj.X, obj.Y, d.Z);
                _teleportHidden.Add(hidden);
                _teleportSpots.Add(new TeleportSecrets.Spot(obj.X, obj.Y, d.Z, d.Walk, d.Detour, hidden, d.Building));
            }

            _teleportSecrets = TeleportSecrets.Classify(_teleportSpots);
            _teleportStars.Clear();

            foreach (List<int> patch in TeleportSecrets.Patches(_teleportSpots, i => _teleportSecrets[i] is not (TeleportSecret.None or TeleportSecret.Building)))
                _teleportStars.Add(TeleportSecrets.Middle(_teleportSpots, patch));
            foreach (List<int> patch in TeleportSecrets.Patches(_teleportSpots, i => _teleportSecrets[i] == TeleportSecret.Building))
                _teleportStars.Add(TeleportSecrets.Middle(_teleportSpots, patch));
        }

        /// <summary>Everything solid in view of the destinations, by the column of the screen it stands in.</summary>
        private void FindTeleportOccluders()
        {
            _teleportOccluders.Clear();
            int px = _world.Player.X, py = _world.Player.Y;
            const int BACK = TeleportRules.RANGE + 2, FRONT = TeleportRules.RANGE + TELEPORT_COVER_REACH / 2;

            for (int x = px - BACK; x <= px + FRONT; x++)
            {
                for (int y = py - BACK; y <= py + FRONT; y++)
                {
                    GameObject obj = _world.Map.GetTile(x, y, false);

                    while (obj?.TPrevious != null)
                        obj = obj.TPrevious;

                    for (; obj != null; obj = obj.TNext)
                    {
                        if (!TeleportOccludes(obj))
                            continue;
                        if (!_teleportOccluders.TryGetValue(x - y, out List<TeleportOccluder> column))
                            _teleportOccluders[x - y] = column = new List<TeleportOccluder>();

                        ref IO.UOFileIndex art = ref Client.Game.UO.FileManager.Arts.File.GetValidRefEntry(obj.Graphic + 0x4000);
                        int left = (x - y) * 22 - 22 - art.Width, top = (x + y) * 22 - 22 - (obj.Z << 2) - art.Height;
                        ref readonly SpriteInfo sprite = ref Client.Game.UO.Arts.GetArt(obj.Graphic);
                        column.Add(new TeleportOccluder(obj.Graphic, x + y, obj.Z, left, top, left + sprite.UV.Width, top + sprite.UV.Height));
                    }
                }
            }
        }

        private bool TeleportOccludes(GameObject obj)
        {
            if (obj is not (Static or Multi) || obj.AlphaHue < 0x80 || !TeleportTileShown(obj))
                return false;

            ref Assets.StaticTiles data = ref Client.Game.UO.FileManager.TileData.StaticData[obj.Graphic];
            return !data.IsFoliage && !data.IsTranslucent && !data.IsTransparent;
        }

        private bool TeleportCovered(int x, int y, int z)
        {
            if (_teleportCovered.TryGetValue((x, y, z), out bool covered))
                return covered;

            int seen = 0;

            foreach ((int dx, int dy) in _teleportSamples)
            {
                if (!TeleportCoveredAt(x, y, z, (x - y) * 22 + dx, (x + y) * 22 - (z << 2) + dy))
                    seen++;
            }

            // An edge of a tile showing past a wall is easily missed.
            covered = seen <= 1;
            _teleportCovered[(x, y, z)] = covered;
            return covered;
        }

        private bool TeleportCoveredAt(int x, int y, int z, int sx, int sy)
        {
            for (int column = x - y - 2; column <= x - y + 2; column++)
            {
                if (!_teleportOccluders.TryGetValue(column, out List<TeleportOccluder> objects))
                    continue;

                foreach (TeleportOccluder o in objects)
                {
                    if (sx < o.Left || sx >= o.Right || sy < o.Top || sy >= o.Bottom)
                        continue;

                    int ahead = o.Row - x - y;

                    if (ahead < 0 || ahead > TELEPORT_COVER_REACH || (ahead == 0 && o.Z <= z))
                        continue;
                    if (Client.Game.UO.Arts.PixelCheck(o.Graphic, sx - o.Left, sy - o.Top))
                        return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The destinations that can't be seen, over whatever hides them: the plainly walkable ones
        /// as an outline, the finds filled and pulsing.
        /// </summary>
        private void DrawTeleportSecrets(UltimaBatcher2D batcher)
        {
            FindTeleportSecrets();
            TeleportStrength(out float fill, out float edge);
            TeleportTargets t = TeleportTargets.Instance;
            float pulse = 0.75f + 0.25f * MathF.Sin(Time.Ticks / 260f);

            for (int i = 0; i < _teleportSecrets.Length && i < t.Destinations.Count; i++)
            {
                TeleportTargets.Destination d = t.Destinations[i];
                bool secret = _teleportSecrets[i] != TeleportSecret.None;

                if (d.Object.IsDestroyed || !(secret || _teleportHidden[i]))
                    continue;

                TeleportDiamond(d.Object, d.Z, out Vector2 pos, out UltimaBatcher2D.YOffsets off);

                if (secret && !(d.Building && !_teleportHidden[i]))
                {
                    Color color = TeleportSecretShade(_teleportSecrets[i]);
                    FillTeleportDiamond(batcher, pos, ref off, color, (0.2f + fill) * pulse, 0f);
                    EdgeTeleportDiamond(batcher, pos, off, color, edge, 2f, 0f, true, true, true, true);
                }
                else if (secret)
                {
                    // A roof in plain view is filled with the rest; it only pulses.
                    FillTeleportDiamond(batcher, pos, ref off, TeleportBuilding, 0.35f * (pulse - 0.5f), 0f);
                }
                else
                {
                    EdgeTeleportDiamond(batcher, pos, off, TeleportShade(d), edge * 0.4f, 1f, 0f, true, true, true, true);
                }
            }

            foreach (int i in _teleportStars)
            {
                if (i >= t.Destinations.Count || t.Destinations[i].Object.IsDestroyed)
                    continue;

                DrawTeleportBadge(batcher, TeleportStar(i), "★", TeleportSecretShade(_teleportSecrets[i]), edge);
            }

            DrawTeleportClimbs(batcher, edge, pulse);
        }

        /// <summary>Stars with no cursor up: there to be noticed, not to shout.</summary>
        private const float TELEPORT_HINT_ALPHA = 0.4f;

        /// <summary>
        /// In Mani Ylem mod: Teleport's finds with no cursor up (<see cref="TeleportTargets.Hinting"/>):
        /// a faint star on each nook, gap, hidden spot and roof, and a faint arrow where to stand
        /// to climb a building. No tiles are coloured. A star under the mouse comes up full and
        /// says what it is and how far, so the hop can be planned before the spell is cast.
        /// </summary>
        private void DrawTeleportHints(UltimaBatcher2D batcher)
        {
            FindTeleportSecrets();
            TeleportTargets t = TeleportTargets.Instance;
            Point mouse = SelectedObject.TranslatedMousePositionByViewport;
            bool overWorld = UIManager.IsMouseOverWorld;
            int hovered = -1;

            foreach (int i in _teleportStars)
            {
                if (i >= t.Destinations.Count || t.Destinations[i].Object.IsDestroyed)
                    continue;

                Rectangle box = TeleportStar(i);
                bool over = overWorld && hovered < 0 && box.Contains(mouse);
                if (over)
                    hovered = i;
                DrawTeleportBadge(batcher, box, "★", TeleportSecretShade(_teleportSecrets[i]), over ? 1f : TELEPORT_HINT_ALPHA, over ? 1f : TELEPORT_HINT_ALPHA);
            }

            foreach (TeleportClimbs.Climb c in t.Climbs)
            {
                Vector2 from = TeleportPoint(c.From.X, c.From.Y, c.From.Z), to = TeleportPoint(c.X, c.Y, c.Z);
                var box = new Rectangle((int)from.X - 10, (int)from.Y - 9, 20, 18);
                bool over = overWorld && box.Contains(mouse);
                float a = over ? 1f : TELEPORT_HINT_ALPHA;
                if (over)
                {
                    batcher.DrawLine(SolidColorTextureCache.GetTexture(TeleportBuilding), from, to,
                        new Vector3(0, ShaderHueTranslator.SHADER_NONE, 0.8f), 2f, 0f);
                    DrawTeleportBadge(batcher, new Rectangle((int)to.X - 10, (int)to.Y - 9, 20, 18), "★", TeleportBuilding, 1f, 1f);
                    DrawTeleportHintText(batcher, box, $"↑ Stand here ({c.From.Steps} steps), then teleport up", TeleportBuilding);
                }
                DrawTeleportBadge(batcher, box, "↑", TeleportBuilding, a, a);
            }

            if (hovered < 0)
                return;

            TeleportTargets.Destination d = t.Destinations[hovered];
            int range = Math.Max(Math.Abs(d.Object.X - _world.Player.X), Math.Abs(d.Object.Y - _world.Player.Y));
            string name = _teleportSecrets[hovered] switch
            {
                TeleportSecret.Gap => "★ Through a gap",
                TeleportSecret.Ledge => "★ Nook",
                TeleportSecret.Hidden => "★ Out of sight",
                TeleportSecret.Building => t.UnderCover(d.Object.X, d.Object.Y, d.Z) ? "★ Upstairs" : "★ On the building",
                _ => "★ Teleport",
            };
            string text = d.Walk < 0 ? $"{name} · {range} · no walk" : $"{name} · {range} (walk {d.Walk})";
            DrawTeleportHintText(batcher, TeleportStar(hovered), text, TeleportSecretShade(_teleportSecrets[hovered]));
        }

        private void DrawTeleportHintText(UltimaBatcher2D batcher, Rectangle box, string text, Color color)
        {
            RenderedText rt = HighlightLabel(text, TELEPORT_HUE_TEXT);
            int w = rt.Width + 6, h = rt.Height + 3;
            int lx = box.X + box.Width / 2 - (w >> 1), ly = box.Y - h - 4;
            batcher.Draw(SolidColorTextureCache.GetTexture(new Color(0x0d, 0x10, 0x17)), new Rectangle(lx, ly, w, h), new Vector3(0, 0, 0.8f));
            batcher.Draw(SolidColorTextureCache.GetTexture(color), new Rectangle(lx, ly + h - 2, w, 2), new Vector3(0, 0, 1f));
            rt.Draw(batcher, lx + 3, ly, 1f);
        }

        private static Color TeleportSecretShade(TeleportSecret secret) =>
            secret == TeleportSecret.Building ? TeleportBuilding : TeleportSecretColor;

        private void DrawTeleportBadge(UltimaBatcher2D batcher, Rectangle box, string glyph, Color color, float alpha, float whole = 1f)
        {
            batcher.Draw(SolidColorTextureCache.GetTexture(color), box, new Vector3(0, 0, alpha));
            batcher.Draw(SolidColorTextureCache.GetTexture(new Color(0x0d, 0x10, 0x17)), new Rectangle(box.X + 1, box.Y + 1, box.Width - 2, box.Height - 2), new Vector3(0, 0, 0.85f * whole));
            RenderedText rt = HighlightLabel(glyph, TELEPORT_HUE_TEXT);
            rt.Draw(batcher, box.X + (box.Width - rt.Width) / 2, box.Y + (box.Height - rt.Height) / 2, whole);
        }

        /// <summary>The buildings out of reach from here: where to stand, ringed, and a line from there to where it leads.</summary>
        private void DrawTeleportClimbs(UltimaBatcher2D batcher, float edge, float pulse)
        {
            Texture2D line = SolidColorTextureCache.GetTexture(TeleportBuilding);

            foreach (TeleportClimbs.Climb c in TeleportTargets.Instance.Climbs)
            {
                Vector2 from = TeleportPoint(c.From.X, c.From.Y, c.From.Z), to = TeleportPoint(c.X, c.Y, c.Z);
                var level = new UltimaBatcher2D.YOffsets();
                Vector2 tile = new(from.X - 22, from.Y - 22);

                FillTeleportDiamond(batcher, tile, ref level, TeleportBuilding, 0.25f * pulse, 0f);
                EdgeTeleportDiamond(batcher, tile, level, TeleportBuilding, edge, 2f, 0f, true, true, true, true);
                batcher.DrawLine(line, from, to, new Vector3(0, ShaderHueTranslator.SHADER_NONE, edge * pulse), 3f, 0f);
                FillTeleportDiamond(batcher, new Vector2(to.X - 22, to.Y - 22), ref level, TeleportBuilding, 0.4f * pulse, 0f);
                EdgeTeleportDiamond(batcher, new Vector2(to.X - 22, to.Y - 22), level, TeleportBuilding, edge, 2f, 0f, true, true, true, true);
                DrawTeleportBadge(batcher, new Rectangle((int)to.X - 10, (int)to.Y - 9, 20, 18), "★", TeleportBuilding, edge);
                DrawTeleportBadge(batcher, new Rectangle((int)from.X - 10, (int)from.Y - 9, 20, 18), "↑", TeleportBuilding, edge);
            }
        }

        /// <summary>The middle of the tile on the screen's plane.</summary>
        private Vector2 TeleportPoint(int x, int y, int z) => new((x - y) * 22 - _offset.X, (x + y) * 22 - _offset.Y - (z << 2));

        /// <summary>The climbs, "x y z steps to-x to-y to-z" a line, for a script.</summary>
        public string TeleportClimbsFound()
        {
            var found = new List<string>();

            foreach (TeleportClimbs.Climb c in TeleportTargets.Instance.Climbs)
                found.Add($"{c.From.X} {c.From.Y} {c.From.Z} {c.From.Steps} {c.X} {c.Y} {c.Z}");

            return string.Join('\n', found);
        }

        /// <summary>"kind x y z walk hidden" of each find, for a script that puts them to the server (teleport_check).</summary>
        public string TeleportFinds()
        {
            var found = new List<string>();

            for (int i = 0; _teleportTargets && i < _teleportSecrets.Length && i < _teleportSpots.Count; i++)
            {
                TeleportSecrets.Spot s = _teleportSpots[i];

                if (_teleportSecrets[i] != TeleportSecret.None)
                    found.Add($"{_teleportSecrets[i]} {s.X} {s.Y} {s.Z} {s.Walk} {(s.Hidden ? 1 : 0)}");
            }

            return string.Join('\n', found);
        }

        private Rectangle TeleportStar(int i)
        {
            TeleportTargets.Destination d = TeleportTargets.Instance.Destinations[i];
            int cx = (d.Object.X - d.Object.Y) * 22 - _offset.X;
            int cy = (d.Object.X + d.Object.Y) * 22 - _offset.Y - (d.Z << 2);
            return new Rectangle(cx - 10, cy - 9, 20, 18);
        }

        /// <summary>
        /// What a click with the Teleport cursor means. A spot nobody can see can't be clicked
        /// either, so a star, or the outline of a hidden tile, stands for its tile, unless the
        /// thing under the mouse is itself a destination (a star always wins).
        /// </summary>
        private GameObject TeleportPick(out TeleportSecret secret)
        {
            secret = TeleportSecret.None;
            var selected = SelectedObject.Object as GameObject;
            TeleportTargets t = TeleportTargets.Instance;

            if (!_teleportTargets || _teleportSecrets.Length != t.Destinations.Count)
                return selected;

            Point mouse = SelectedObject.TranslatedMousePositionByViewport;

            foreach (int i in _teleportStars)
            {
                if (TeleportStar(i).Contains(mouse) && !t.Destinations[i].Object.IsDestroyed)
                {
                    secret = _teleportSecrets[i];
                    return t.Destinations[i].Object;
                }
            }

            bool taken = selected != null && t.Verdict(selected) == TeleportVerdict.Ok;

            for (int i = 0; i < _teleportSecrets.Length; i++)
            {
                TeleportTargets.Destination d = t.Destinations[i];

                if (ReferenceEquals(d.Object, selected))
                {
                    secret = _teleportSecrets[i];
                    return selected;
                }

                if (taken || d.Object.IsDestroyed || !(_teleportHidden[i] || _teleportSecrets[i] != TeleportSecret.None))
                    continue;

                int dx = Math.Abs(mouse.X - ((d.Object.X - d.Object.Y) * 22 - _offset.X));
                int dy = Math.Abs(mouse.Y - ((d.Object.X + d.Object.Y) * 22 - _offset.Y - (d.Z << 2)));

                if (dx + dy <= 22)
                {
                    secret = _teleportSecrets[i];
                    return d.Object;
                }
            }

            return selected;
        }
    }
}
