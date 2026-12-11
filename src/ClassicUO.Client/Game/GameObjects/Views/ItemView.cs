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
    public partial class Item
    {
        private static EquipConvData? _equipConvData;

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

        public override bool Draw(UltimaBatcher2D batcher, int posX, int posY, float depth)
        {
            if (IsDestroyed)
            {
                return false;
            }

            if (
                _isLight
                || DisplayedGraphic >= 0x3E02 && DisplayedGraphic <= 0x3E0B
                || DisplayedGraphic >= 0x3914 && DisplayedGraphic <= 0x3929
            )
            {
                Client.Game.GetScene<GameScene>().AddLight(this, this, posX + 22, posY + 22);
            }

            if (!AllowedToDraw)
            {
                return false;
            }

            //Engine.DebugInfo.ItemsRendered++;
            Vector3 hueVec;

            posX += (int)Offset.X;
            posY += (int)(Offset.Y + Offset.Z);

            float alpha = AlphaHue / 255f;

            if (IsCorpse)
            {
                hueVec = ShaderHueTranslator.GetHueVector(0, false, alpha);
                return DrawCorpse(batcher, posX, posY - 3, hueVec, depth);
            }

            bool isSelected = ReferenceEquals(SelectedObject.Object, this);
            ushort hue = Hue;
            ushort graphic = DisplayedGraphic;
            bool partial = ItemData.IsPartialHue;
            if (ProfileManager.CurrentProfile.AutoAvoidObstacules) {
                if  (StaticFilters.isHumanAndMonster(graphic))
                {
                    if (StaticFilters.IsOutStamina(World))
                    {
                        Client.Game.UO.FileManager.TileData.StaticData[Graphic].SetImpassable(true);
                    }
                    else
                    {
                        Client.Game.UO.FileManager.TileData.StaticData[Graphic].SetImpassable(false);
                    }

                }
            }

            if (OnGround)
            {
                if (ItemData.IsAnimated)
                {
                    if (ProfileManager.CurrentProfile.FieldsType == 2)
                    {
                        if (StaticFilters.IsFireField(Graphic))
                        {
                            graphic = Constants.FIELD_REPLACE_GRAPHIC;
                            hue = 0x0020;
                        }
                        else if (StaticFilters.IsParalyzeField(Graphic))
                        {
                            graphic = Constants.FIELD_REPLACE_GRAPHIC;
                            hue = 0x0058;
                        }
                        else if (StaticFilters.IsEnergyField(Graphic))
                        {
                            graphic = Constants.FIELD_REPLACE_GRAPHIC;
                            hue = 0x0070;
                        }
                        else if (StaticFilters.IsPoisonField(Graphic))
                        {
                            graphic = Constants.FIELD_REPLACE_GRAPHIC;
                            hue = 0x0044;
                        }
                        else if (StaticFilters.IsWallOfStone(Graphic))
                        {
                            graphic = Constants.FIELD_REPLACE_GRAPHIC;
                            hue = 0x038A;
                        }
                    }
                }

                if (ItemData.IsContainer && SelectedObject.SelectedContainer == this)
                {
                    hue = 0x0035;
                    partial = false;
                }
            }

            if (
                ProfileManager.CurrentProfile.HighlightGameObjects
                && isSelected
            )
            {
                hue = Constants.HIGHLIGHT_CURRENT_OBJECT_HUE;
                partial = false;
            }
            else if (
                ProfileManager.CurrentProfile.NoColorObjectsOutOfRange
                && Distance > World.ClientViewRange
            )
            {
                hue = Constants.OUT_RANGE_COLOR;
            }
            else if (World.Player.IsDead && ProfileManager.CurrentProfile.EnableBlackWhiteEffect)
            {
                hue = Constants.DEAD_RANGE_COLOR;
            }
            else
            {
                if (!IsLocked && !IsMulti && isSelected)
                {
                    // TODO: check why i put this.
                    //isPartial = ItemData.Weight == 0xFF;
                    hue = 0x0035;
                }
                else if (IsHidden)
                {
                    hue = 0x038E;
                }
            }

            hueVec = ShaderHueTranslator.GetHueVector(hue, partial, alpha);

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
            float xray = 0f;
            int weight = 1;
            HighlightLook look = default;
            bool hasLook = false;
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

            if (!IsMulti && !IsCoin && Amount > 1 && ItemData.IsStackable)
            {
                DrawStaticAnimated(batcher, graphic, posX - 5, posY - 5, hueVec, false, depth, outlineColor: OutlineColor, outlineColorEnd: OutlineColorEnd, outlineWeight: weight);
            }

            if (
                !SerialHelper.IsValid(Serial)
                && IsMulti
                && World.TargetManager.TargetingState == CursorTarget.MultiPlacement
            )
            {
                hueVec.Z = 0.5f;
            }

            DrawStaticAnimated(batcher, graphic, posX, posY, hueVec, false, depth, outlineColor: OutlineColor, outlineColorEnd: OutlineColorEnd, outlineWeight: weight);

            if (OutlineColor.HasValue && _outlineOwned && (xray > 0f || hasLook))
            {
                GameScene.Instance?.RegisterHighlight(this, graphic, posX, posY, depth,
                    OutlineColor.Value, OutlineColorEnd, xray * hueVec.Z, look, hasLook);
            }

            return true;
        }



        private bool DrawCorpse(
            UltimaBatcher2D batcher,
            int posX,
            int posY,
            Vector3 hueVec,
            float depth
        )
        {
            if (IsDestroyed || World.CorpseManager.Exists(Serial, 0))
            {
                return false;
            }

            posX += 22;
            posY += 22;

            byte direction = (byte)((byte)Layer & 0x7F & 7);
            Client.Game.UO.Animations.GetAnimDirection(ref direction, ref IsFlipped);

            byte animIndex = (byte)AnimIndex;
            ushort graphic = GetGraphicForAnimation();

            Client.Game.UO.Animations.ConvertBodyIfNeeded(ref graphic, isCorpse: IsCorpse);
            AnimationGroupsType animGroup = Client.Game.UO.Animations.GetAnimType(graphic);
            AnimationFlags animFlags = Client.Game.UO.Animations.GetAnimFlags(graphic);
            byte group = GetCorpseDeathAction(graphic, animFlags, animGroup);

            bool ishuman = IsHumanCorpse;

            DrawLayer(
                batcher,
                posX,
                posY,
                this,
                Layer.Invalid,
                animIndex,
                ishuman,
                Hue,
                IsFlipped,
                hueVec.Z,
                group,
                direction,
                hueVec,
                depth
            );

            for (int i = 0; i < Constants.USED_LAYER_COUNT; i++)
            {
                Layer layer = LayerOrder.UsedLayers[direction, i];

                DrawLayer(
                    batcher,
                    posX,
                    posY,
                    this,
                    layer,
                    animIndex,
                    ishuman,
                    0,
                    IsFlipped,
                    hueVec.Z,
                    group,
                    direction,
                    hueVec,
                    depth
                );
            }

            return true;
        }

        private void DrawLayer(
            UltimaBatcher2D batcher,
            int posX,
            int posY,
            Item owner,
            Layer layer,
            byte animIndex,
            bool ishuman,
            ushort color,
            bool flipped,
            float alpha,
            byte animGroup,
            byte dir,
            Vector3 hueVec,
            float depth
        )
        {
            _equipConvData = null;
            bool ispartialhue = false;

            ushort graphic;

            if (layer == Layer.Invalid)
            {
                graphic = owner.GetGraphicForAnimation();
            }
            else if (ishuman)
            {
                Item itemEquip = owner.FindItemByLayer(layer);

                if (itemEquip == null)
                {
                    return;
                }

                graphic = itemEquip.ItemData.AnimID;
                ispartialhue = itemEquip.ItemData.IsPartialHue;

                if (
                    Client.Game.UO.FileManager.Animations.EquipConversions.TryGetValue(
                        graphic,
                        out Dictionary<ushort, EquipConvData> map
                    )
                )
                {
                    if (map.TryGetValue(graphic, out EquipConvData data))
                    {
                        _equipConvData = data;
                        graphic = data.Graphic;
                    }
                }

                color = itemEquip.Hue;
            }
            else
            {
                return;
            }

            Span<SpriteInfo> frames = Client.Game.UO.Animations.GetAnimationFrames(
                graphic,
                animGroup,
                dir,
                out ushort newHue,
                out _,
                isEquip: layer != Layer.Invalid,
                isCorpse: layer == Layer.Invalid
            );

            if (color == 0)
            {
                color = newHue;
            }

            if (frames.Length == 0)
            {
                return;
            }

            int fc = frames.Length;

            if (fc > 0 && animIndex >= fc)
            {
                animIndex = (byte)(fc - 1);
            }

            if (animIndex < frames.Length)
            {
                ref SpriteInfo spriteInfo = ref frames[animIndex];

                if (spriteInfo.Texture == null)
                {
                    return;
                }

                if (flipped)
                {
                    posX -= spriteInfo.UV.Width - spriteInfo.Center.X;
                }
                else
                {
                    posX -= spriteInfo.Center.X;
                }

                posY -= spriteInfo.UV.Height + spriteInfo.Center.Y;

                if (color == 0)
                {
                    if ((color & 0x8000) != 0)
                    {
                        ispartialhue = true;
                        color &= 0x7FFF;
                    }

                    if (color == 0 && _equipConvData.HasValue)
                    {
                        color = _equipConvData.Value.Color;
                        ispartialhue = false;
                    }
                }

                if (
                    ProfileManager.CurrentProfile.NoColorObjectsOutOfRange
                    && owner.Distance > World.ClientViewRange
                )
                {
                    hueVec = ShaderHueTranslator.GetHueVector(
                        Constants.OUT_RANGE_COLOR + 1,
                        false,
                        1
                    );
                }
                else if (
                    World.Player.IsDead && ProfileManager.CurrentProfile.EnableBlackWhiteEffect
                )
                {
                    hueVec = ShaderHueTranslator.GetHueVector(
                        Constants.DEAD_RANGE_COLOR + 1,
                        false,
                        1
                    );
                }
                else
                {
                    if (ProfileManager.CurrentProfile.CorpseContainerStyle != CorpseContainerStyle.Original && SelectedObject.CorpseObject == owner)
                    {
                        color = 0x0034;
                    }
                    else if (
                        ProfileManager.CurrentProfile.HighlightGameObjects
                        && ReferenceEquals(SelectedObject.Object, owner)
                    )
                    {
                        color = Constants.HIGHLIGHT_CURRENT_OBJECT_HUE;
                    }

                    hueVec = ShaderHueTranslator.GetHueVector(color, ispartialhue, alpha);
                }

                var pos = new Vector2(posX, posY);
                Rectangle rect = spriteInfo.UV;

                int diffY = (spriteInfo.UV.Height + spriteInfo.Center.Y);
                int value = /*!isMounted && diffX <= 44 ? spriteInfo.UV.Height * 2 :*/
                Math.Max(1, diffY);
                int count = Math.Max((spriteInfo.UV.Height / value) + 1, 2);

                rect.Height = Math.Min(value, rect.Height);
                int remains = spriteInfo.UV.Height - rect.Height;

                int tiles = (byte)owner.Direction % 2 == 0 ? 2 : 2;

                for (int i = 0; i < count; ++i)
                {
                    //hueVec.Y = 1;
                    //hueVec.X = 0x44 + (i * 20);

                    batcher.Draw(
                        spriteInfo.Texture,
                        pos,
                        rect,
                        hueVec,
                        0f,
                        Vector2.Zero,
                        1f,
                        flipped ? SpriteEffects.FlipHorizontally : SpriteEffects.None,
                        depth + 1f + (i * tiles)
                    //depth + (i * tiles) + (owner.PriorityZ * 0.001f)
                    );

                    pos.Y += rect.Height;
                    rect.Y += rect.Height;
                    rect.Height = remains; // Math.Min(value, remains);
                    remains -= rect.Height;
                }
            }
        }

        public override bool CheckMouseSelection()
        {
            if (!IsCorpse)
            {
                if (
                    ReferenceEquals(SelectedObject.Object, this)
                    || World.TargetManager.TargetingState == CursorTarget.MultiPlacement
                )
                {
                    return false;
                }

                ushort graphic = DisplayedGraphic;

                if (OnGround && ItemData.IsAnimated)
                {
                    if (
                        ProfileManager.CurrentProfile.FieldsType == 2
                        && (
                            StaticFilters.IsFireField(Graphic)
                            || StaticFilters.IsParalyzeField(Graphic)
                            || StaticFilters.IsEnergyField(Graphic)
                            || StaticFilters.IsPoisonField(Graphic)
                            || StaticFilters.IsWallOfStone(Graphic)
                        )
                    )
                    {
                        graphic = Constants.FIELD_REPLACE_GRAPHIC;
                    }
                    else
                    {
                        ref UOFileIndex index = ref Client.Game.UO.FileManager.Arts.File.GetValidRefEntry(
                            graphic + 0x4000
                        );

                        graphic += (ushort)index.AnimOffset;
                    }
                }

                if (Client.Game.UO.Arts.GetArt(graphic).Texture != null)
                {
                    ref UOFileIndex index = ref Client.Game.UO.FileManager.Arts.File.GetValidRefEntry(graphic + 0x4000);

                    Point position = RealScreenPosition;
                    position.X += (int)Offset.X;
                    position.Y += (int)(Offset.Y + Offset.Z);
                    position.X -= index.Width;
                    position.Y -= index.Height;

                    if (
                        Client.Game.UO.Arts.PixelCheck(
                            graphic,
                            SelectedObject.TranslatedMousePositionByViewport.X - position.X,
                            SelectedObject.TranslatedMousePositionByViewport.Y - position.Y
                        )
                    )
                    {
                        return true;
                    }
                    else if (!IsMulti && !IsCoin && Amount > 1 && ItemData.IsStackable)
                    {
                        if (
                            Client.Game.UO.Arts.PixelCheck(
                                graphic,
                                SelectedObject.TranslatedMousePositionByViewport.X - position.X + 5,
                                SelectedObject.TranslatedMousePositionByViewport.Y - position.Y + 5
                            )
                        )
                        {
                            return true;
                        }
                    }
                }
            }
            else
            {
                if (!SerialHelper.IsValid(Serial))
                {
                    return false;
                }

                if (ReferenceEquals(SelectedObject.Object, this))
                {
                    return true;
                }

                Renderer.Animations.Animations animations = Client.Game.UO.Animations;

                Point position = RealScreenPosition;
                position.X += 22;
                position.Y += 22;

                byte direction = (byte)((byte)Layer & 0x7F & 7);
                animations.GetAnimDirection(ref direction, ref IsFlipped);
                byte animIndex = AnimIndex;
                bool ishuman =
                    MathHelper.InRange(Amount, 0x0190, 0x0193)
                    || MathHelper.InRange(Amount, 0x00B7, 0x00BA)
                    || MathHelper.InRange(Amount, 0x025D, 0x0260)
                    || MathHelper.InRange(Amount, 0x029A, 0x029B)
                    || MathHelper.InRange(Amount, 0x02B6, 0x02B7)
                    || Amount == 0x03DB
                    || Amount == 0x03DF
                    || Amount == 0x03E2
                    || Amount == 0x02E8
                    || Amount == 0x02E9;

                for (int i = -1; i < Constants.USED_LAYER_COUNT; i++)
                {
                    // yes im lazy
                    Layer layer = i == -1 ? Layer.Invalid : LayerOrder.UsedLayers[direction, i];

                    ushort graphic;

                    if (layer == Layer.Invalid)
                    {
                        graphic = GetGraphicForAnimation();
                    }
                    else if (ishuman)
                    {
                        Item itemEquip = FindItemByLayer(layer);

                        if (itemEquip == null)
                        {
                            continue;
                        }

                        graphic = itemEquip.ItemData.AnimID;

                        if (
                            Client.Game.UO.FileManager.Animations.EquipConversions.TryGetValue(
                                graphic,
                                out Dictionary<ushort, EquipConvData> map
                            )
                        )
                        {
                            if (map.TryGetValue(graphic, out EquipConvData data))
                            {
                                _equipConvData = data;
                                graphic = data.Graphic;
                            }
                        }
                    }
                    else
                    {
                        continue;
                    }

                    animations.ConvertBodyIfNeeded(ref graphic, isCorpse: IsCorpse);
                    AnimationGroupsType animGroup = animations.GetAnimType(graphic);
                    AnimationFlags animFlags = animations.GetAnimFlags(graphic);
                    byte group = GetCorpseDeathAction(graphic, animFlags, animGroup);
                    Span<SpriteInfo> frames = animations.GetAnimationFrames(
                        graphic,
                        group,
                        direction,
                        out _,
                        out bool isUOP,
                        false,
                        IsCorpse
                    );

                    //IsEmpty should already check length == 0, however we were somehow getting zero length frames still, adding a .Length == 0 fixed it.
                    if (frames.IsEmpty || frames.Length == 0)
                    {
                        continue;
                    }

                    if (animIndex < 0)
                    {
                        animIndex = 0;
                    }

                    if (animIndex >= 0)
                    {
                        animIndex = (byte)(animIndex % frames.Length);
                    }

                    ref SpriteInfo spriteInfo = ref frames[animIndex];

                    if (spriteInfo.Texture != null)
                    {
                        int x =
                            position.X
                            - (
                                IsFlipped
                                    ? spriteInfo.UV.Width - spriteInfo.Center.X
                                    : spriteInfo.Center.X
                            );
                        int y = position.Y - (spriteInfo.UV.Height + spriteInfo.Center.Y);

                        if (
                            animations.PixelCheck(
                                graphic,
                                group,
                                direction,
                                isUOP,
                                animIndex,
                                IsFlipped
                                    ? x
                                        + spriteInfo.UV.Width
                                        - SelectedObject.TranslatedMousePositionByViewport.X
                                    : SelectedObject.TranslatedMousePositionByViewport.X - x,
                                SelectedObject.TranslatedMousePositionByViewport.Y - y
                            )
                        )
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }
    }
}
