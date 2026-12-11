using System;
using System.Reflection;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.Managers;
using ClassicUO.UnitTests.Fixtures;
using Xunit;

namespace ClassicUO.UnitTests.Game.Managers
{
    /// <summary>
    /// Appraise runs for every ground item, grid cell and container slot each frame, so
    /// it keeps its last answer on the cache entry: the same strings come back until what
    /// the answer is made from changes.
    /// </summary>
    [Collection(CurrentProfileCollection.Name)]
    public class ItemAppraisalMemoTest : IDisposable
    {
        private const uint SEED = AppraisalTestKit.FirstSerial + 0x100000; // clear of LockedDownLabelsTest's 8192
        private readonly Profile _previousProfile = ProfileManager.CurrentProfile;

        public ItemAppraisalMemoTest()
        {
            Client.UnitTestingActive = true;
            SetCurrentProfile(new Profile { HighlightAppraisedItems = true });
            ItemAppraisal.ClearCache();
        }

        public void Dispose()
        {
            ItemAppraisal.ClearCache();
            SetCurrentProfile(_previousProfile);
            GC.SuppressFinalize(this);
        }

        [Fact]
        public void The_same_text_gives_the_same_label_without_building_it_again()
        {
            var world = new World();
            world.OPL.Add(SEED, 1, "a bright red fern seed", string.Empty, 0);

            ItemAppraisal.Result first = ItemAppraisal.Appraise(world, SEED);
            ItemAppraisal.Result second = ItemAppraisal.Appraise(world, SEED);

            Assert.True(first.Rare);
            Assert.NotNull(first.Label);
            Assert.Same(first.Label, second.Label);
            Assert.Equal(first.Grade, second.Grade);
            world.Clear();
        }

        [Fact]
        public void New_text_gives_a_new_answer()
        {
            var world = new World();
            world.OPL.Add(SEED, 1, "a bright red fern seed", string.Empty, 0);
            ItemAppraisal.Result before = ItemAppraisal.Appraise(world, SEED);

            world.OPL.Add(SEED, 2, "a bright red poppies seed", string.Empty, 0);
            ItemAppraisal.Result after = ItemAppraisal.Appraise(world, SEED);

            Assert.NotEqual(before.Label, after.Label);
            Assert.Equal(2, after.PlantType);
            world.Clear();
        }

        [Fact]
        public void A_serial_with_no_text_is_not_remembered()
        {
            var world = new World();

            ItemAppraisal.Result bare = ItemAppraisal.Appraise(world, SEED);
            world.OPL.Add(SEED, 1, "a bright red fern seed", string.Empty, 0);
            ItemAppraisal.Result named = ItemAppraisal.Appraise(world, SEED);

            Assert.False(bare.Rare);
            Assert.True(named.Rare);
            world.Clear();
        }

        private static void SetCurrentProfile(Profile profile) =>
            typeof(ProfileManager).GetProperty(nameof(ProfileManager.CurrentProfile), BindingFlags.Public | BindingFlags.Static)
                .SetValue(null, profile);
    }
}
