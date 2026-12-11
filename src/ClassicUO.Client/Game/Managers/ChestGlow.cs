// SPDX-License-Identifier: BSD-2-Clause

using System;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Managers
{
    /// <summary>What a ground container's outline says.</summary>
    internal enum ChestGlowKind : byte
    {
        None,
        /// <summary>A lock nobody has picked, or that shows no contents yet.</summary>
        Unpicked,
        /// <summary>A lock the shard says cannot be picked by normal means.</summary>
        Puzzle,
        /// <summary>A chest this player picked and emptied.</summary>
        Looted,
        /// <summary>Contents shown: item count as the fill level, weight as the colour.</summary>
        Capacity,
    }

    /// <summary>A container's outline: <see cref="Top"/> to <see cref="Bottom"/> down the sprite, or flat when Bottom is null.</summary>
    internal readonly struct ChestGlow
    {
        public static readonly ChestGlow None = default;

        public readonly ChestGlowKind Kind;
        public readonly Color? Top;
        public readonly Color? Bottom;

        public ChestGlow(ChestGlowKind kind, Color? top, Color? bottom = null)
        {
            // A glow with no colour is no glow, whatever it was meant to be.
            Kind = top.HasValue ? kind : ChestGlowKind.None;
            Top = top;
            Bottom = bottom;
        }
    }

    /// <summary>
    /// What a container's OPL text says about its chest glow, read once per OPL revision:
    /// the contents line, the name lists and whether the text itself says locked down.
    /// </summary>
    internal readonly struct ChestFacts
    {
        public readonly uint Revision;
        /// <summary>Items in "(N items, M stones)", null when the tooltip has no such line.</summary>
        public readonly int? Count;
        public readonly int Weight;
        /// <summary>Not storage at all: decorative, a book, a game board.</summary>
        public readonly bool NeverContainer;
        /// <summary>Real storage that is never a lockpicking target: a barrel, a dresser.</summary>
        public readonly bool NotLockpickable;
        public readonly bool SaysLockedDown;

        public ChestFacts(uint revision, string name, string data)
        {
            Revision = revision;
            string text = (name ?? string.Empty) + "\n" + (data ?? string.Empty);
            PickedChestRegistry.TryTooltipContents(text, out int count, out int weight);
            Count = count >= 0 ? count : null;
            Weight = Math.Max(weight, 0);
            NeverContainer = PickedChestRegistry.IsNeverContainer(text);
            NotLockpickable = PickedChestRegistry.IsNotLockpickable(text);
            SaysLockedDown = LockedDownLabels.Says(name) || LockedDownLabels.Says(data);
        }

        /// <summary>Anything but "(0 items, 0 stones)": the server saying what is IN it.</summary>
        public bool HasContents => (Count ?? 0) > 0 || Weight > 0;
    }

    /// <summary>The outcome of <see cref="ChestGlowRules.Decide"/>.</summary>
    internal readonly struct ChestDecision
    {
        public readonly ChestGlow Glow;
        /// <summary>False while the tooltip still lacks what decides: the last definitive glow outranks it.</summary>
        public readonly bool Definitive;

        public ChestDecision(ChestGlow glow, bool definitive)
        {
            Glow = glow;
            Definitive = definitive;
        }
    }

    /// <summary>
    /// Which outline a ground container wears. Pure: <see cref="GameObjects.Item"/> holds
    /// the state (the last definitive glow, the facts, the asking) and feeds this the inputs.
    /// </summary>
    internal static class ChestGlowRules
    {
        /// <summary>Electric teal: a lockpickable container not yet picked, or with nothing shown yet.</summary>
        public static readonly Color UnpickedColor = new Color(0x00, 0xFF, 0xC4);
        /// <summary>Faded teal: picked and emptied, kept visible but quiet.</summary>
        public static readonly Color LootedColor = new Color(0x2D, 0x75, 0x60);
        /// <summary>Electric magenta: puzzle locks stand out from ordinary pickable chests.</summary>
        public static readonly Color PuzzleColor = new Color(0xFF, 0x00, 0xCC);

        private const float MAX_STONES = 100000f;   // effective ceiling for home storage
        private const int FULL_ITEMS = 125;         // classic container item limit

        /// <summary>
        /// The outline for a container whose tooltip is <paramref name="facts"/>.
        /// </summary>
        /// <param name="facts">What the OPL text says.</param>
        /// <param name="isChestArt">The graphic is not one of <see cref="PickedChestRegistry.NonChestGraphics"/>.</param>
        /// <param name="puzzle">Its tile is in the puzzle-chest file.</param>
        /// <param name="lockedDown">It is locked down (<see cref="LockedDownLabels.IsLockedDown(uint, bool)"/>).</param>
        /// <param name="picked">Its tile is in the picked-chest file.</param>
        public static ChestDecision Decide(in ChestFacts facts, bool isChestArt, bool puzzle, bool lockedDown, bool picked)
        {
            // Anything reporting contents other than "(0 items, 0 stones)" gets a border,
            // whatever its name says: the name lists guess at what a container is FOR, a
            // contents line is the server saying what is IN it. A bookcase that holds books
            // falls through to the capacity outline.
            if (facts.NeverContainer && !facts.HasContents)
                return new ChestDecision(ChestGlow.None, true);

            // Coordinates, so stable across tooltip flicker.
            if (puzzle)
                return new ChestDecision(new ChestGlow(ChestGlowKind.Puzzle, PuzzleColor), true);

            // A backpack, pouch or barrel holds things but is never a pick target; those
            // still earn the capacity outline.
            bool lockCandidate = isChestArt && !facts.NotLockpickable;

            // A locked-down container is house furniture, never a lockpicking target. One
            // that reports its contents at all has a lock that isn't stopping us: you
            // cannot see inside a locked chest. So the only state that earns the
            // pickable-lock teal is "no contents line, and not locked down".
            if (lockedDown || facts.Count.HasValue)
            {
                ChestGlow glow = lockCandidate && !lockedDown && !facts.HasContents && picked
                    ? new ChestGlow(ChestGlowKind.Looted, LootedColor)
                    : Capacity(facts);
                return new ChestDecision(glow, true);
            }

            // No contents line yet: still locked, or the tooltip hasn't filled in.
            return new ChestDecision(lockCandidate ? new ChestGlow(ChestGlowKind.Unpicked, UnpickedColor) : ChestGlow.None, false);
        }

        /// <summary>
        /// How far through walls the glow shows: an unpicked lock strongly, a looted one
        /// faintly, a capacity outline not at all (every shelf in a house has one).
        /// </summary>
        public static float Xray(ChestGlowKind kind) => kind switch
        {
            ChestGlowKind.Unpicked or ChestGlowKind.Puzzle => AppraisalPalette.XrayChest,
            ChestGlowKind.Looted => AppraisalPalette.XrayLooted,
            _ => AppraisalPalette.XrayCapacity,
        };

        /// <summary>
        /// The capacity outline, encoding both quantities the shard reports in one
        /// vertical gradient, because a sprite outline carries colour and opacity and
        /// nothing else.
        ///
        ///   item count  -> the fill level: how far up the sprite the filled colour reaches
        ///   weight      -> the colour of that filled part, on a log scale
        ///
        /// Weight is logarithmic because home containers are effectively unbounded (the
        /// heaviest seen is ~16000 stones against a 100000 cap); a linear ramp would crush
        /// everything under a few thousand into one shade. Bottom is the filled colour, top
        /// blends toward the empty tint as the level drops, so a nearly empty container
        /// shows colour only along its base, like a level in a vessel. An empty container
        /// (both numbers zero) draws nothing: its absence is the signal.
        /// </summary>
        public static ChestGlow Capacity(in ChestFacts facts)
        {
            int count = facts.Count ?? 0;
            int weight = facts.Weight;
            if (count <= 0 && weight <= 0)
                return ChestGlow.None;

            Color empty = AppraisalPalette.ContainerOutline;
            float w = (float)(Math.Log(1 + Math.Min(weight, MAX_STONES)) / Math.Log(1 + MAX_STONES));
            Color heavy = AppraisalPalette.CapacityRamp(w);

            // Fuller containers also render more opaque, so the two cues reinforce.
            float level = Math.Min(1f, count / (float)FULL_ITEMS);
            var alpha = (byte)(255 * (0.32f + 0.42f * level));

            var bottom = new Color(heavy.R, heavy.G, heavy.B, alpha);
            var top = new Color(
                (byte)(empty.R + (heavy.R - empty.R) * level),
                (byte)(empty.G + (heavy.G - empty.G) * level),
                (byte)(empty.B + (heavy.B - empty.B) * level),
                alpha);
            return new ChestGlow(ChestGlowKind.Capacity, top, bottom);
        }
    }
}
