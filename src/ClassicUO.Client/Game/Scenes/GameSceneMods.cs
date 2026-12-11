// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Configuration;
using ClassicUO.Game.Managers;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Scenes
{
    /// <summary>
    /// In Mani Ylem mod: where the fork's subsystems meet GameScene. GameScene.cs holds one call per
    /// site into these hooks, so a merge from upstream touches a line, not a mod.
    /// </summary>
    public partial class GameScene
    {
        /// <summary>Scene load: what listens for messages.</summary>
        private void ModSceneLoad()
        {
            EventSink.MessageReceived += TeleportTargets.Instance.OnMessage;
            EventSink.RawMessageReceived += TeleportTargets.Instance.OnRawMessage;
        }

        /// <summary>Scene unload: stop listening, and forget the session's world.</summary>
        private void ModSceneUnload()
        {
            EventSink.MessageReceived -= TeleportTargets.Instance.OnMessage;
            EventSink.RawMessageReceived -= TeleportTargets.Instance.OnRawMessage;

            ItemAppraisal.ClearCache();
            SecretPassages.Clear();
            DungeonTraps.Clear();
            HouseSigns.Clear();
            TreasureMaps.Clear();
            TeleportTargets.Instance.Reset();
            _teleportTargets = false;
            // Block grid reset goes here (integrator).
        }

        /// <summary>Once a frame, in <see cref="Update"/>.</summary>
        private void ModUpdate()
        {
            // In Mani Ylem mod: here, not while drawing, which a hidden window does not do.
            _teleportTargets = TeleportTargets.Instance.Update(_world);
            DungeonTraps.Update(_world, ProfileManager.CurrentProfile?.ShowDungeonTraps == true);
        }

        /// <summary>Start of the world pass.</summary>
        private void ModBeginWorldDraw() => BeginHighlightFrame();

        /// <summary>In the world pass after the render lists, under the depth buffer.</summary>
        private void ModDrawWorld(UltimaBatcher2D batcher)
        {
            // In Mani Ylem mod: highlighted items through walls, then through ceilings.
            DrawHighlightXray(batcher);
            DrawCulledHighlights(batcher);

            // In Mani Ylem mod: what a dungeon trap hurts, then where the Teleport cursor may land.
            DrawTrapTiles(batcher);
            DrawTeleportTargets(batcher);
        }

        /// <summary>After the world and its lights, over everything in the viewport.</summary>
        private void ModDrawOverlay(UltimaBatcher2D batcher)
        {
            // In Mani Ylem mod: the bank grid and its countdowns, after the lights so night
            // doesn't swallow them.
            batcher.Begin(null, Camera.ViewTransformMatrix);
            DrawBlockGrid(batcher);
            DrawHighlightLabels(batcher);
            DrawTrapLabels(batcher);
            DrawTeleportHover(batcher);
            batcher.End();
        }
    }
}
