using ClassicUO.Game.Managers;
using Xunit;

namespace ClassicUO.UnitTests.Game.Managers
{
    public class ChestGlowRulesTest
    {
        private static ChestDecision Decide(string name, string data = "", bool chestArt = true, bool puzzle = false,
            bool lockedDown = false, bool picked = false)
        {
            var facts = new ChestFacts(1, name, data);
            return ChestGlowRules.Decide(facts, chestArt, puzzle, lockedDown, picked);
        }

        [Fact]
        public void A_lock_with_no_contents_line_is_unpicked_and_not_yet_decided()
        {
            ChestDecision d = Decide("a metal chest");

            Assert.Equal(ChestGlowKind.Unpicked, d.Glow.Kind);
            Assert.Equal(ChestGlowRules.UnpickedColor, d.Glow.Top);
            Assert.False(d.Definitive);
        }

        [Theory]
        [InlineData("a barrel")]
        [InlineData("a chest of drawers")]
        public void Storage_nobody_picks_gets_no_teal_while_the_tooltip_is_bare(string name)
        {
            ChestDecision d = Decide(name);

            Assert.Equal(ChestGlowKind.None, d.Glow.Kind);
            Assert.False(d.Definitive);
        }

        [Fact]
        public void A_bag_art_is_never_a_pick_target()
        {
            Assert.Equal(ChestGlowKind.None, Decide("a bag", chestArt: false).Glow.Kind);
        }

        [Fact]
        public void A_contents_line_decides_and_shows_the_fill()
        {
            ChestDecision d = Decide("a wooden chest", "(60 items, 300 stones)");

            Assert.True(d.Definitive);
            Assert.Equal(ChestGlowKind.Capacity, d.Glow.Kind);
            Assert.NotNull(d.Glow.Bottom);
            Assert.True(d.Glow.Top.Value.A == d.Glow.Bottom.Value.A);
        }

        [Fact]
        public void An_empty_chest_that_was_picked_is_looted_and_one_that_was_not_is_bare()
        {
            ChestDecision looted = Decide("a metal chest", "(0 items, 0 stones)", picked: true);
            ChestDecision never = Decide("a metal chest", "(0 items, 0 stones)");

            Assert.Equal(ChestGlowKind.Looted, looted.Glow.Kind);
            Assert.True(looted.Definitive);
            Assert.Equal(ChestGlowKind.None, never.Glow.Kind);
            Assert.True(never.Definitive);
        }

        [Fact]
        public void A_picked_chest_holding_something_shows_its_fill_not_the_looted_teal()
        {
            Assert.Equal(ChestGlowKind.Capacity, Decide("a metal chest", "(1 items, 2 stones)", picked: true).Glow.Kind);
        }

        [Fact]
        public void A_locked_down_chest_is_furniture_whatever_its_tooltip_lacks()
        {
            ChestDecision d = Decide("a metal chest", lockedDown: true, picked: true);

            Assert.True(d.Definitive);
            Assert.Equal(ChestGlowKind.None, d.Glow.Kind);
        }

        [Fact]
        public void A_puzzle_lock_is_magenta_even_locked_down_or_contentful()
        {
            Assert.Equal(ChestGlowKind.Puzzle, Decide("a chest", puzzle: true).Glow.Kind);
            Assert.Equal(ChestGlowKind.Puzzle, Decide("a chest", "(3 items, 9 stones)", puzzle: true, lockedDown: true).Glow.Kind);
        }

        [Theory]
        [InlineData("a decorative chest", "")]
        [InlineData("a bookcase", "(0 items, 0 stones)")]
        [InlineData("An empty potion keg", "")]
        public void Props_and_books_draw_nothing_and_stay_that_way(string name, string data)
        {
            ChestDecision d = Decide(name, data, puzzle: false);

            Assert.Equal(ChestGlowKind.None, d.Glow.Kind);
            Assert.True(d.Definitive);
        }

        [Fact]
        public void A_bookcase_that_holds_books_falls_through_to_its_capacity()
        {
            Assert.Equal(ChestGlowKind.Capacity, Decide("a bookcase", "(12 items, 20 stones)").Glow.Kind);
        }

        [Fact]
        public void Weight_alone_is_contents()
        {
            var facts = new ChestFacts(1, "a chest", "(0 items, 15 stones)");

            Assert.True(facts.HasContents);
            Assert.Equal(ChestGlowKind.Capacity, ChestGlowRules.Capacity(facts).Kind);
        }

        [Fact]
        public void The_text_saying_locked_down_is_a_fact_of_the_text()
        {
            Assert.True(new ChestFacts(1, "locked down", "a chest").SaysLockedDown);
            Assert.True(new ChestFacts(1, "a chest", "locked down & secure").SaysLockedDown);
            Assert.False(new ChestFacts(1, "a secure chest", "").SaysLockedDown);
        }

        [Fact]
        public void A_glow_without_a_colour_is_no_glow()
        {
            Assert.Equal(ChestGlowKind.None, new ChestGlow(ChestGlowKind.Capacity, null).Kind);
        }

        [Fact]
        public void Xray_follows_the_kind()
        {
            Assert.Equal(AppraisalPalette.XrayChest, ChestGlowRules.Xray(ChestGlowKind.Unpicked));
            Assert.Equal(AppraisalPalette.XrayChest, ChestGlowRules.Xray(ChestGlowKind.Puzzle));
            Assert.Equal(AppraisalPalette.XrayLooted, ChestGlowRules.Xray(ChestGlowKind.Looted));
            Assert.Equal(AppraisalPalette.XrayCapacity, ChestGlowRules.Xray(ChestGlowKind.Capacity));
        }
    }
}
