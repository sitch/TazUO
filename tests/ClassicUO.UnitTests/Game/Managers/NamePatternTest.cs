using ClassicUO.Game.Managers;
using Xunit;

namespace ClassicUO.UnitTests.Game.Managers
{
    public class NamePatternTest
    {
        [Theory]
        [InlineData(null, "anything", true)]
        [InlineData("", null, true)]
        [InlineData("hat", "a Magic HAT of power", true)]
        [InlineData("hat", "a boot", false)]
        [InlineData("hat", null, false)]
        [InlineData("hat", "", false)]
        public void A_plain_pattern_is_a_case_blind_substring(string rule, string name, bool expected) =>
            Assert.Equal(expected, new NamePattern(rule).Matches(name));

        [Theory]
        [InlineData("^magic ", "magic hat", true)]
        [InlineData("^magic ", "Magic Hat", true)]
        [InlineData("^magic ", "  magic hat", true)]
        [InlineData("^magic ", "a magic hat", false)]
        [InlineData("^magic ", "locked down\nmagic hat", true)]
        [InlineData("^magic ", "locked down\n\tmagic hat\nweight 5", true)]
        [InlineData("^magic ", "magic arrow\r\nfoo", true)]
        [InlineData("^magic ", "locked down\na magic hat", false)]
        [InlineData("^magic ", "magic", false)]
        [InlineData("^magic ", "magic\nhat", false)]
        [InlineData("^magic ", "", false)]
        [InlineData("^magic ", null, false)]
        public void A_caret_pattern_matches_the_start_of_any_line(string rule, string name, bool expected) =>
            Assert.Equal(expected, new NamePattern(rule).Matches(name));

        [Fact]
        public void A_bare_caret_matches_any_name_with_text()
        {
            Assert.True(new NamePattern("^").Matches("x"));
            Assert.False(new NamePattern("^").Matches(""));
        }

        [Fact]
        public void A_rule_uses_its_pattern()
        {
            var rule = new RareRule("^magic ", null, null, HighlightGrade.Prized, null);

            Assert.True(rule.Matches("magic surcoat", 1, true));
            Assert.False(rule.Matches("an antique magic surcoat", 1, true));
        }
    }
}
