using System;
using System.Collections.Generic;
using System.Reflection;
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
    /// Which object text a single-click's answer window takes as a label, and which text may
    /// become an entity's name.
    /// </summary>
    [Collection(CurrentProfileCollection.Name)]
    public class ForcedTooltipManagerTest : IDisposable
    {
        private const uint SERIAL = 0x40000020;

        private static readonly FieldInfo Requested = typeof(ForcedTooltipManager).GetField(
            "_requestedSingleClick", BindingFlags.Static | BindingFlags.NonPublic);

        private readonly OplTestScope _scope = new();

        public void Dispose() => _scope.Dispose();

        [Fact]
        public void SpeechThatIsNeverALabelDoesNotAnswerASingleClick()
        {
            Item item = _scope.World.GetOrCreateItem(SERIAL);
            ((Dictionary<uint, long>)Requested.GetValue(null))[SERIAL] = Time.Ticks + 500;

            ForcedTooltipManager.IsObjectTextRequested(_scope.World, item, "Hello there", 0, MessageType.Emote).Should().BeFalse();
            _scope.World.OPL.Contains(SERIAL).Should().BeFalse();   // asks the server, which a test has no socket for

            ForcedTooltipManager.IsObjectTextRequested(_scope.World, item, "a wooden chest", 0, MessageType.Label).Should().BeTrue();
            _scope.World.OPL.TryGetNameAndData(SERIAL, out string name, out _).Should().BeTrue();
            name.Should().Be("a wooden chest");
        }

        [Fact]
        public void APropertyLineNeverBecomesAName()
        {
            var entity = new Item(_scope.World);
            ForcedTooltipManager.AdoptName(entity, "(15 items, 51 stones)");
            entity.Name.Should().BeNull();

            ForcedTooltipManager.AdoptName(entity, "a wooden chest");
            entity.Name.Should().Be("a wooden chest");

            ForcedTooltipManager.AdoptName(entity, "a barrel");
            entity.Name.Should().Be("a wooden chest", "the first name stands");
        }
    }
}
