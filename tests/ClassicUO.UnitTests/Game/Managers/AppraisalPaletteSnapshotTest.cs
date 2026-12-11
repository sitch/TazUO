using System;
using System.Text.Json;
using ClassicUO.Game.Managers;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Managers
{
    // The palette file is parsed into one snapshot that replaces the live one whole, so
    // these tests parse into snapshots and never touch the live palette.
    public class AppraisalPaletteSnapshotTest
    {
        private static AppraisalPalette.Snapshot Parse(string json) => AppraisalPalette.Snapshot.Parse(json);

        [Fact]
        public void An_empty_file_gives_the_compiled_defaults()
        {
            AppraisalPalette.Snapshot s = Parse("{}");

            Assert.Equal(5, s.Tiers.Length);
            Assert.Equal(new Color(0xC3, 0xBC, 0xB4), s.Tiers[0]);
            Assert.Equal(1, s.TopTierBorderBonus);
            Assert.Equal(1f, s.Grades[HighlightGrade.Rare].Alpha);
            Assert.NotEmpty(s.RareRules);
            Assert.True(s.HasLandmarks);
            Assert.Single(s.RareContainers);
        }

        [Fact]
        public void Keys_in_the_file_override_and_the_rest_keep_their_defaults()
        {
            AppraisalPalette.Snapshot s = Parse(
                "{\"exceptional\":\"#112233\",\"topTierBorderBonus\":3,\"grades\":{\"Rare\":{\"alpha\":0.5}}}");

            Assert.Equal(new Color(0x11, 0x22, 0x33), s.Exceptional);
            Assert.Equal(3, s.TopTierBorderBonus);
            Assert.Equal(0.5f, s.Grades[HighlightGrade.Rare].Alpha);
            Assert.Equal(1, s.Grades[HighlightGrade.Rare].Weight);
            Assert.Equal(new Color(0x90, 0x90, 0x90), s.Unidentified);
        }

        [Fact]
        public void A_non_numeric_value_dims_its_own_entry_and_does_not_reject_the_file()
        {
            AppraisalPalette.Snapshot s = Parse(
                "{\"topTierBorderBonus\":\"two\",\"bonusHues\":{\"str\":\"x\",\"dex\":70},"
                + "\"rareContainers\":[{\"serial\":\"abc\"},{\"serial\":9,\"grade\":\"Prized\"}],"
                + "\"exceptional\":\"#112233\"}");

            Assert.Equal(1, s.TopTierBorderBonus);
            Assert.Equal(33, s.BonusHues["str"]);
            Assert.Equal(70, s.BonusHues["dex"]);
            Assert.Single(s.RareContainers);
            Assert.Equal(HighlightGrade.Prized, s.RareContainers[9]);
            Assert.Equal(new Color(0x11, 0x22, 0x33), s.Exceptional);
        }

        [Theory]
        [InlineData("{\"tiers\": [")]
        [InlineData("not json")]
        [InlineData("[]")]
        public void A_file_that_cannot_be_read_throws_so_the_live_palette_is_never_half_replaced(string json)
        {
            Assert.ThrowsAny<Exception>(() => Parse(json));
        }

        [Fact]
        public void Wand_keys_come_longest_first()
        {
            AppraisalPalette.Snapshot s = Parse("{}");

            Assert.True(Array.IndexOf(s.WandKeysByLength, "greater healing") < Array.IndexOf(s.WandKeysByLength, "healing"));
        }

        [Fact]
        public void Rule_lists_replace_the_defaults_and_landmarks_are_found_in_them()
        {
            AppraisalPalette.Snapshot plain = Parse("{\"rareRules\":[{\"name\":\"hat\",\"grade\":\"Rare\"}]}");
            AppraisalPalette.Snapshot landmark = Parse("{\"rareRules\":[{\"name\":\"tree\",\"grade\":\"Callout\",\"landmark\":true}]}");

            Assert.Single(plain.RareRules);
            Assert.False(plain.HasLandmarks);
            Assert.True(landmark.HasLandmarks);
        }

        [Fact]
        public void Json_parse_failure_is_a_json_exception()
        {
            Assert.ThrowsAny<JsonException>(() => Parse("{\"tiers\": ["));
        }
    }
}
