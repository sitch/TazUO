// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Game.Managers;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Scenes
{
    public partial class GameScene
    {
        /// <summary>The dark plate under every fork label.</summary>
        private static readonly Color LabelPlate = new(0x0d, 0x10, 0x17);

        /// <summary>
        /// A label on a dark plate with a coloured rule along its foot, over everything. The plate is
        /// <paramref name="rt"/>'s size plus 6 across and <paramref name="pad"/> down (a rule of its own height
        /// is included in the pad). <paramref name="progress"/> draws the rule as a track with that
        /// share of it filled.
        /// </summary>
        /// <param name="rt">The label.</param>
        /// <param name="centerX">The plate's middle.</param>
        /// <param name="bottom">The plate's lower edge.</param>
        /// <param name="rule">The rule's colour.</param>
        /// <param name="ruleHeight">The rule's height in pixels.</param>
        /// <param name="pad">Plate height beyond the text.</param>
        /// <param name="plateAlpha">How solid the plate is.</param>
        /// <param name="progress">Null for a solid rule, else the filled share of a track (0 to 1).</param>
        private static void DrawPlateLabel(
            UltimaBatcher2D batcher, RenderedText rt, int centerX, int bottom, Color rule, int ruleHeight, int pad, float plateAlpha, float? progress = null)
        {
            int w = rt.Width + 6, h = rt.Height + pad;
            int x = centerX - (w >> 1), y = bottom - h;

            batcher.Draw(SolidColorTextureCache.GetTexture(LabelPlate), new Rectangle(x, y, w, h), new Vector3(0, 0, plateAlpha));

            if (progress is { } share)
            {
                batcher.Draw(SolidColorTextureCache.GetTexture(rule), new Rectangle(x, y + h - ruleHeight, w, ruleHeight), new Vector3(0, 0, 0.3f));
                batcher.Draw(SolidColorTextureCache.GetTexture(rule), new Rectangle(x, y + h - ruleHeight, System.Math.Max(2, (int)(w * share)), ruleHeight), new Vector3(0, 0, 1f));
            }
            else
            {
                batcher.Draw(SolidColorTextureCache.GetTexture(rule), new Rectangle(x, y + h - ruleHeight, w, ruleHeight), new Vector3(0, 0, 1f));
            }

            rt.Draw(batcher, x + 3, y, 1f);
        }

        /// <summary>Plate height for <see cref="DrawPlateLabel"/>, for a caller that stacks labels.</summary>
        private static int PlateHeight(RenderedText rt, int pad) => rt.Height + pad;
    }
}
