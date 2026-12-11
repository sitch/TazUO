using System;
using System.Collections.Generic;
using System.Reflection;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using ClassicUO.UnitTests.Fixtures;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.Managers
{
    /// <summary>
    /// The single-click label merger's store: what the tooltip reads, and the revision readers
    /// compare to learn that it changed.
    /// </summary>
    [Collection(CurrentProfileCollection.Name)]
    public class ObjectPropertiesListManagerTest : IDisposable
    {
        private const uint SERIAL = 0x40000010;

        private static readonly FieldInfo Requested = typeof(ForcedTooltipManager).GetField(
            "_requestedSingleClick", BindingFlags.Static | BindingFlags.NonPublic);

        private readonly OplTestScope _scope = new();
        private World _world => _scope.World;
        private List<OPLEventArgs> _events => _scope.Events;

        public void Dispose() => _scope.Dispose();

        private string Data()
        {
            _world.OPL.TryGetNameAndData(SERIAL, out _, out string data).Should().BeTrue();
            return data;
        }

        private uint Revision()
        {
            _world.OPL.TryGetRevision(SERIAL, out uint revision).Should().BeTrue();
            return revision;
        }

        #region Merged text

        [Fact]
        public void ALabelIsMergedBehindTheServersData()
        {
            _world.OPL.Add(SERIAL, 7, "a dagger", "Weight: 1", 0);

            _world.OPL.AddLabel(SERIAL, "[Exceptional]");

            Data().Should().Be("Weight: 1\n[Exceptional]");
        }

        [Fact]
        public void ALabelTheServerAlreadySaysIsNotMerged()
        {
            _world.OPL.Add(SERIAL, 7, "a dagger", "Weight: 1\nExceptional", 0);

            _world.OPL.AddLabel(SERIAL, "[Exceptional]");

            Data().Should().Be("Weight: 1\nExceptional");
        }

        [Fact]
        public void ServerRebroadcastsKeepTheLabels()
        {
            _world.OPL.Add(SERIAL, 7, "a dagger", "Weight: 1", 0);
            _world.OPL.AddLabel(SERIAL, "[Exceptional]");

            _world.OPL.Add(SERIAL, 8, "a dagger", "Weight: 1", 0);

            Data().Should().Be("Weight: 1\n[Exceptional]");
        }

        [Fact]
        public void TheMergedTextIsTheSameStringUntilAnInputChanges()
        {
            _world.OPL.Add(SERIAL, 7, "a dagger", "Weight: 1", 0);
            _world.OPL.AddLabel(SERIAL, "[Exceptional]");

            string first = Data();

            ReferenceEquals(Data(), first).Should().BeTrue("the draw paths read it per item per frame");

            Time.Ticks += 5000;
            _world.OPL.AddLabel(SERIAL, "[Fortified]");

            ReferenceEquals(Data(), first).Should().BeFalse();
            Data().Should().Be("Weight: 1\n[Fortified]");
        }

        #endregion

        #region Revision

        [Fact]
        public void ARepeatedAnswerChangesNothing()
        {
            _world.OPL.Add(SERIAL, 7, "a dagger", "Weight: 1", 0);
            _world.OPL.AddLabel(SERIAL, "[Exceptional]");
            uint revision = Revision();
            _events.Clear();

            Time.Ticks += 500;   // the chest glow asks again
            _world.OPL.AddLabel(SERIAL, "[Exceptional]");

            Revision().Should().Be(revision);
            _events.Should().BeEmpty();
        }

        [Fact]
        public void AnAnswerThatChangesTheTextChangesTheRevisionEvenWithinOneTick()
        {
            _world.OPL.Add(SERIAL, 7, "a dagger", "Weight: 1", 0);
            _world.OPL.AddLabel(SERIAL, "[Exceptional]");
            uint first = Revision();

            _world.OPL.AddLabel(SERIAL, "[Fortified]");   // same burst, same tick

            Revision().Should().NotBe(first);
            Data().Should().Be("Weight: 1\n[Exceptional]\n[Fortified]");
        }

        [Fact]
        public void ALabelRightAfterTheNameThatCreatedTheEntryStillChangesTheRevision()
        {
            // No OPL yet: the first label becomes the name at Time.Ticks + 1500, the next adds a line.
            _world.OPL.Add(SERIAL, Time.Ticks + 1500, "a chest", string.Empty, 0);
            uint named = Revision();

            _world.OPL.AddLabel(SERIAL, "(locked down)");

            Revision().Should().NotBe(named);
        }

        [Fact]
        public void ARepeatedAnswerStillKeepsTheBurstOpenForItsNextLine()
        {
            _world.OPL.Add(SERIAL, 7, "a dagger", "Weight: 1", 0);
            _world.OPL.AddLabel(SERIAL, "[Exceptional]");

            Time.Ticks += 2000;                                  // a new click, a new burst
            _world.OPL.AddLabel(SERIAL, "[Exceptional]");        // answer repeats: no change
            Time.Ticks += 100;
            _world.OPL.AddLabel(SERIAL, "[Fortified]");          // the burst's second line

            Data().Should().Be("Weight: 1\n[Exceptional]\n[Fortified]");
        }

        [Fact]
        public void ANoOpLabelDoesNotTouchTheItemsCopy()
        {
            Item item = _world.GetOrCreateItem(SERIAL);
            _world.OPL.Add(SERIAL, 7, "a dagger", "Weight: 1", 0);
            _world.OPL.AddLabel(SERIAL, "[Exceptional]");
            string copy = item.OPLData;

            Time.Ticks += 500;
            _world.OPL.AddLabel(SERIAL, "[Exceptional]");

            ReferenceEquals(item.OPLData, copy).Should().BeTrue();
        }

        #endregion

        #region The item's copy

        [Fact]
        public void TheItemsCopyReadsWhatTheTooltipShowsAfterEveryWrite()
        {
            Item item = _world.GetOrCreateItem(SERIAL);

            _world.OPL.Add(SERIAL, 7, "a dagger", "Weight: 1", 0);
            _world.OPL.AddLabel(SERIAL, "[Exceptional]");
            item.OPLData.Should().Be("Weight: 1\n[Exceptional]");

            // The server's rebroadcast used to drop the label from the item's copy.
            _world.OPL.Add(SERIAL, 8, "a dagger", "Weight: 1", 0);
            item.OPLData.Should().Be("Weight: 1\n[Exceptional]");
            item.OPLName.Should().Be("a dagger");

            _world.OPL.StripLines(SERIAL, line => line == "Weight: 1");
            item.OPLData.Should().Be("[Exceptional]");
            _world.OPL.TryGetNameAndData(SERIAL, out _, out string tooltip);
            item.OPLData.Should().Be(tooltip);
        }

        [Fact]
        public void AnItemCreatedAfterItsOplReadsTheMergedText()
        {
            _world.OPL.Add(SERIAL, 7, "a dagger", "Weight: 1", 0);
            _world.OPL.AddLabel(SERIAL, "[Exceptional]");

            Item item = Item.Create(_world, SERIAL);

            item.OPLData.Should().Be("Weight: 1\n[Exceptional]");
        }

        #endregion

        #region Single-click window

        [Fact]
        public void RemovingTheEntryForgetsItsSingleClickRequest()
        {
            RequestedDict()[SERIAL] = Time.Ticks + 500;
            RequestedDict()[SERIAL + 1] = Time.Ticks + 500;
            _world.OPL.Add(SERIAL, 7, "a dagger", "", 0);

            _world.OPL.Remove(SERIAL);

            RequestedDict().Should().NotContainKey(SERIAL).And.ContainKey(SERIAL + 1);

            _world.OPL.Clear();

            RequestedDict().Should().NotContainKey(SERIAL + 1);
        }

        private static Dictionary<uint, long> RequestedDict() => (Dictionary<uint, long>)Requested.GetValue(null);

        #endregion
    }
}
