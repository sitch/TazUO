using System;
using ClassicUO.Game;
using ClassicUO.Game.Managers;
using Xunit;

namespace ClassicUO.UnitTests.Game.Managers
{
    [Collection(ClassicUO.UnitTests.Fixtures.CurrentProfileCollection.Name)]
    public class LockedDownLabelsTest : IDisposable
    {
        private const int MAX = 8192;

        public LockedDownLabelsTest()
        {
            Client.UnitTestingActive = true;
            LockedDownLabels.Clear();
        }

        public void Dispose()
        {
            LockedDownLabels.Clear();
            GC.SuppressFinalize(this);
        }

        // An untrusted ask records the item and sends no click.
        private static void Touch(World world, uint serial) =>
            LockedDownLabels.Ask(world, serial, recheck: false, movable: true, trusted: false);

        [Fact]
        public void A_full_cache_drops_the_items_the_world_forgot_and_keeps_the_live_ones()
        {
            var world = new World();
            for (uint i = 0; i < 20; i++)
                world.GetOrCreateItem(AppraisalTestKit.FirstSerial + i);
            for (uint i = 0; i < MAX; i++)
                Touch(world, AppraisalTestKit.FirstSerial + i);
            Assert.Equal(MAX, LockedDownLabels.Count);

            Touch(world, 0x50000000);

            Assert.Equal(20 + 1, LockedDownLabels.Count);
        }

        [Fact]
        public void With_every_entry_live_the_least_recently_asked_quarter_goes()
        {
            var world = new World();
            for (uint i = 0; i < MAX + 1; i++)
                world.GetOrCreateItem(AppraisalTestKit.FirstSerial + i);
            for (uint i = 0; i < MAX; i++)
                Touch(world, AppraisalTestKit.FirstSerial + i);

            Touch(world, AppraisalTestKit.FirstSerial + MAX);

            Assert.InRange(LockedDownLabels.Count, MAX / 2, MAX);
            Assert.True(LockedDownLabels.Count < MAX);
        }

        [Fact]
        public void The_text_stands_in_until_an_answer_comes()
        {
            Assert.True(LockedDownLabels.IsLockedDown(1, true));
            Assert.False(LockedDownLabels.IsLockedDown(1, false));
        }

        [Theory]
        [InlineData("locked down", true)]
        [InlineData("a chest\nlocked down & secure", true)]
        [InlineData("a secure chest", false)]
        public void Only_the_words_locked_down_say_it(string text, bool expected) =>
            Assert.Equal(expected, LockedDownLabels.Says(text));
    }
}
