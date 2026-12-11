// SPDX-License-Identifier: BSD-2-Clause


using System;
using System.Collections.Generic;
using ClassicUO.Configuration;
using ClassicUO.Game.Data;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Scenes;
using ClassicUO.Game.UI.Gumps;
using ClassicUO.IO;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MathHelper = ClassicUO.Utility.MathHelper;
using ClassicUO.Assets;

namespace ClassicUO.Game.GameObjects
{
    // The fork's outline for an item in the world: the chest glow of a ground container
    // and the appraisal look of anything else, resolved once per Draw.
    public partial class Item
    {
        // The chest glow below keeps, per Item, the last glow the tooltip decided on and
        // whether there is one yet. The shard sends unsolicited MegaCliloc rebroadcasts
        // every 1-2 s and single-click bursts rebuild LabelData, so the tooltip can
        // momentarily lack its "(N items, M stones)" line; reading that as "count
        // unknown, unpicked" would flash bright teal for a frame, then back.
        private ChestGlow _chestGlow;
        private bool _chestGlowResolved;
        private ChestFacts _chestFacts;
        private bool _hasChestFacts;
        private (uint Revision, int Palette, ushort Graphic, int State) _chestDecisionKey;
        private ChestDecision _chestDecision;
        private bool _hasChestDecision;
        private uint _chestAskedAt;
        // True while OutlineColor holds a value this Draw() assigned, so we only ever
        // clear our own outline and never one set by another feature.
        private bool _outlineOwned;

        // A glow that is decided is asked for again this seldom: its count line only
        // comes by single-click, so a chest filled or emptied after the decision needs
        // an occasional ask. Undecided ones are asked every 500 ms (the single-click
        // throttle) until the tooltip answers.
        private const uint CHEST_REFRESH_MS = 10_000;

        /// <summary>
        /// The outline a ground container wears. Asks the shard for the label while the
        /// glow is undecided, then rarely; reads the tooltip once per OPL revision and
        /// otherwise only checks the three things that change without one (the puzzle
        /// and picked files, the locked-down answer).
        /// </summary>
        private ChestGlow ChestGlowNow()
        {
            bool ask = !_chestGlowResolved || Time.Ticks - _chestAskedAt >= CHEST_REFRESH_MS;
            if (ask)
            {
                _chestAskedAt = Time.Ticks;
                World.OPL.Contains(Serial);
            }

            // No tooltip at the moment: keep what was decided rather than drop the outline for a frame.
            if (!World.OPL.TryGetRevision(Serial, out uint revision))
                return _chestGlowResolved ? _chestGlow : ChestGlow.None;

            if (!_hasChestFacts || _chestFacts.Revision != revision)
            {
                World.OPL.TryGetNameAndData(Serial, out string name, out string data);
                _chestFacts = new ChestFacts(revision, name, data);
                _hasChestFacts = true;
            }

            bool puzzle = PickedChestRegistry.IsPuzzle(X, Y, World.MapIndex);
            bool lockedDown = LockedDownLabels.IsLockedDown(Serial, _chestFacts.SaysLockedDown);
            bool picked = PickedChestRegistry.IsPicked(X, Y, World.MapIndex);

            var key = (revision, AppraisalPalette.Generation, Graphic, (puzzle ? 1 : 0) | (lockedDown ? 2 : 0) | (picked ? 4 : 0));
            if (!_hasChestDecision || _chestDecisionKey != key)
            {
                _chestDecision = ChestGlowRules.Decide(
                    _chestFacts,
                    !PickedChestRegistry.NonChestGraphics.Contains(Graphic),
                    puzzle,
                    lockedDown,
                    picked
                );
                _chestDecisionKey = key;
                _hasChestDecision = true;
            }

            if (_chestDecision.Definitive)
            {
                _chestGlow = _chestDecision.Glow;
                _chestGlowResolved = true;
                return _chestGlow;
            }

            return _chestGlowResolved ? _chestGlow : _chestDecision.Glow;
        }

        /// <summary>
        /// Sets OutlineColor/OutlineColorEnd for this frame from the chest glow or the
        /// appraisal look, clearing only an outline this method set, and says how it draws.
        /// </summary>
        private void ResolveOutline(out int weight, out float xray, out HighlightLook look, out bool hasLook)
        {
            // Any ground container qualifies for the chest glow: a capacity outline for
            // bags, backpacks, pouches and barrels too. The NonChestGraphics blacklist is
            // about LOCKPICKING, so it only decides the teal.
            ChestGlow chestGlow = ChestGlow.None;
            if (ProfileManager.CurrentProfile != null
                && ProfileManager.CurrentProfile.HighlightUnpickedChests
                && OnGround
                && ItemData.IsContainer)
            {
                chestGlow = ChestGlowNow();
            }
            Color? glowColor = chestGlow.Top;
            Color? glowColorEnd = chestGlow.Bottom;

            // Ground loot: appraise dropped weapons/armor/wands so a Vanquishing blade in
            // a pile of junk is visible without hovering every item. Chest glow wins when
            // both apply — a container's pickable state is the more actionable signal, and
            // containers never appraise as weapons anyway.
            //
            // A chest shows through walls by state: an unpicked lock strongly, a looted
            // one faintly, a capacity outline not at all (every shelf in a house has one).
            xray = 0f;
            weight = 1;
            look = default;
            hasLook = false;
            if (glowColor.HasValue)
            {
                xray = ChestGlowRules.Xray(chestGlow.Kind);

                // A container someone could carry out of a house, contents and all,
                // takes the house's loose warning over its chest glow; a stealable one
                // its stealable look.
                LoosePlace place = ItemAppraisal.Enabled ? AppraisalHighlights.Loose(World, this) : LoosePlace.None;
                if (AppraisalHighlights.Wins(place) && AppraisalHighlights.TryLook(World, this, place, out look))
                {
                    hasLook = true;
                    glowColor = look.Top;
                    glowColorEnd = look.Bottom;
                    weight = look.Weight;
                    xray = look.Xray;
                }
            }
            else if (OnGround && AppraisalHighlights.TryLook(World, this, out look))
            {
                hasLook = true;
                glowColor = look.Top;
                glowColorEnd = look.Bottom;
                weight = look.Weight;
                xray = look.Xray;
            }

            // Clear only what this method set. The old version compared OutlineColor
            // against the three chest colors by value, which silently stopped working
            // the moment a fourth source (appraisal) could set it — a stale outline
            // would then persist forever. Tracking ownership scales to any number of
            // sources and doesn't care what color they chose.
            if (glowColor.HasValue)
            {
                OutlineColor = glowColor.Value;
                OutlineColorEnd = glowColorEnd;
                _outlineOwned = true;
            }
            else if (_outlineOwned)
            {
                OutlineColor = null;
                OutlineColorEnd = null;
                _outlineOwned = false;
            }
        }
    }
}
