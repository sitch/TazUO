using ClassicUO.Game.Managers;
using Xunit;

namespace ClassicUO.UnitTests.Game.Managers
{
    public class ItemAppraisalTreasureMapTest
    {
        private static ItemAppraisal.Result Map(string text)
        {
            var r = new ItemAppraisal.Result();
            ItemAppraisal.ParseTreasureMap(text, ref r);
            return r;
        }

        // RunUO's clilocs 1041510-1041521 and 1063452-3.
        [Theory]
        [InlineData("a tattered, youthful treasure map", 0)]
        [InlineData("a tattered, plainly drawn treasure map", 1)]
        [InlineData("an expertly drawn treasure map", 2)]
        [InlineData("an adeptly drawn treasure map", 3)]
        [InlineData("a cleverly drawn treasure map", 4)]
        [InlineData("a tattered, deviously drawn treasure map", 5)]
        [InlineData("an ingeniously drawn treasure map", 6)]
        public void Level_from_the_name(string name, int level)
        {
            var r = Map(name);

            Assert.True(r.TreasureMap);
            Assert.Equal(level, r.MapLevel);
        }

        [Fact]
        public void The_lowest_level_word_wins_when_the_text_names_two()
        {
            Assert.Equal(1, Map("a plainly drawn treasure map\nan ingeniously drawn note").MapLevel);
            Assert.Equal(1, Map("an ingeniously drawn note\na plainly drawn treasure map").MapLevel);
        }

        [Fact]
        public void A_level_word_inside_another_word_is_no_level()
        {
            Assert.Equal(-1, Map("a treasure map of the plainlyish sort").MapLevel);
        }

        [Fact]
        public void Tattered_until_decoded()
        {
            var tattered = Map("a tattered, adeptly drawn treasure map\nfor somewhere in Felucca");
            var decoded = Map("an adeptly drawn treasure map\nfor somewhere in Felucca");

            Assert.True(tattered.MapTattered);
            Assert.Equal(0.34f, tattered.MapProgress);
            Assert.False(decoded.MapTattered);
            Assert.Equal(0.67f, decoded.MapProgress);
            Assert.Equal("felucca", decoded.MapFacet);
        }

        [Fact]
        public void Located_decoded_map_is_full_and_dug_one_too()
        {
            var located = Map("an adeptly drawn treasure map");
            located.MapLocated = true;
            var dug = Map("an adeptly drawn treasure map\nfor somewhere in Trammel\ncompleted by Walter Goonsman");

            Assert.Equal(1f, located.MapProgress);
            Assert.True(dug.MapCompleted);
            Assert.Equal(1f, dug.MapProgress);
        }

        [Fact]
        public void Located_but_still_tattered_is_not_full()
        {
            var r = Map("a tattered, cleverly drawn treasure map");
            r.MapLocated = true;

            Assert.Equal(0.34f, r.MapProgress);
        }

        [Fact]
        public void A_map_with_no_level_word_is_still_a_treasure_map()
        {
            var r = Map("a tattered treasure map for somewhere in Trammel");

            Assert.True(r.TreasureMap);
            Assert.Equal(-1, r.MapLevel);
            Assert.Equal("trammel", r.MapFacet);
        }

        [Theory]
        [InlineData("map")]
        [InlineData("a map of the world")]
        [InlineData("an ancient SOS")]
        public void Other_maps_are_not_treasure_maps(string name)
        {
            Assert.False(Map(name).TreasureMap);
        }

        [Fact]
        public void Border_is_the_level_and_badge_says_it()
        {
            var r = ItemAppraisal.Parse("a cleverly drawn treasure map\nfor somewhere in Felucca");
            r = ItemAppraisal.Recolor(r);

            Assert.Equal(AppraisalPalette.TreasureMap(4, false), r.Outline);
            Assert.Equal("4", r.Badge);
        }

        [Fact]
        public void Dug_map_goes_grey_and_keeps_its_level_badge()
        {
            var r = ItemAppraisal.Parse("a cleverly drawn treasure map\ncompleted by someone");
            r = ItemAppraisal.Recolor(r);

            Assert.Equal(AppraisalPalette.TreasureMap(4, true), r.Outline);
            Assert.NotEqual(AppraisalPalette.TreasureMap(4, false), r.Outline);
            Assert.Equal("4", r.Badge);
        }
    }
}
