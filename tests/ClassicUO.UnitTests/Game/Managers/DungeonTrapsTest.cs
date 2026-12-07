using ClassicUO.Game.Managers;
using Xunit;

namespace ClassicUO.UnitTests.Game.Managers
{
    public class DungeonTrapsTest
    {
        // Every RunUO trap's art, idle and sprung, and what lies just past each family.
        [Theory]
        [InlineData(0x1108, (int)TrapKind.Spikes)]   // west wall
        [InlineData(0x110E, (int)TrapKind.Spikes)]   // west wall, extended
        [InlineData(0x111B, (int)TrapKind.Spikes)]   // north wall
        [InlineData(0x119A, (int)TrapKind.Spikes)]   // west floor
        [InlineData(0x11A5, (int)TrapKind.Spikes)]   // north floor, extended
        [InlineData(0x1103, (int)TrapKind.Saw)]
        [InlineData(0x1116, (int)TrapKind.Saw)]
        [InlineData(0x11AC, (int)TrapKind.Saw)]
        [InlineData(0x11B1, (int)TrapKind.Saw)]
        [InlineData(0x113C, (int)TrapKind.Gas)]
        [InlineData(0x1147, (int)TrapKind.Gas)]
        [InlineData(0x11A8, (int)TrapKind.Gas)]
        [InlineData(0x1B71, (int)TrapKind.Fire)]     // the hole
        [InlineData(0x3709, (int)TrapKind.FlameSpurt)]
        [InlineData(0x1125, (int)TrapKind.Mushroom)]
        [InlineData(0x1126, (int)TrapKind.Mushroom)]
        [InlineData(0x10F5, (int)TrapKind.StoneFace)]
        [InlineData(0x10F7, (int)TrapKind.StoneFace)] // breathing fire
        [InlineData(0x10FC, (int)TrapKind.StoneFace)]
        [InlineData(0x1111, (int)TrapKind.StoneFace)]
        [InlineData(0x0001, (int)TrapKind.HiddenSpikes)]
        [InlineData(0x3996, (int)TrapKind.FireField)]
        [InlineData(0x3915, (int)TrapKind.PoisonField)]
        [InlineData(0x3979, (int)TrapKind.ParalyzeField)]
        public void Art_says_the_trap(int graphic, int kind) =>
            Assert.Equal((TrapKind)kind, DungeonTraps.ArtOf((ushort)graphic).Kind);

        [Theory]
        [InlineData(0x10F4)]
        [InlineData(0x11B6)] // boulder
        [InlineData(0x1B72)] // bronze shield
        [InlineData(0x0D16)] // a mushroom to pick
        [InlineData(0x3946)] // energy field: blocks, never hurts
        [InlineData(0x21A2)] // LOS blocker
        [InlineData(0x108C)] // a lever is a secret, not a trap
        public void Other_art_is_no_trap(int graphic) =>
            Assert.False(DungeonTraps.ArtOf((ushort)graphic).IsTrap);

        [Fact]
        public void Reach_is_RunUOs()
        {
            Assert.Equal((0, 0), Reach(0x119A));
            Assert.Equal((0, 3), Reach(0x1B71));
            Assert.Equal((1, 2), Reach(0x10FC));
            Assert.Equal((2, 2), Reach(0x1125));
            Assert.Equal((0, 3), Reach(0x0001));
            Assert.True(DungeonTraps.ArtOf(0x0001).Guess);
            Assert.True(DungeonTraps.ArtOf(0x3996).Field);
            Assert.False(DungeonTraps.ArtOf(0x119A).Field);
        }

        private static (int, int) Reach(int graphic)
        {
            TrapArt a = DungeonTraps.ArtOf((ushort)graphic);
            return (a.Hurt, a.Spring);
        }

        [Fact]
        public void A_trap_springs_on_entering_its_square_not_inside_it()
        {
            Assert.True(DungeonTraps.Enters(10, 10, 0, 9, 10, 10, 10));
            Assert.False(DungeonTraps.Enters(10, 10, 0, 10, 10, 10, 10));
            Assert.True(DungeonTraps.Enters(10, 10, 3, 14, 14, 13, 13));   // diagonal: a square
            Assert.False(DungeonTraps.Enters(10, 10, 3, 13, 12, 13, 13));  // already inside
            Assert.False(DungeonTraps.Enters(10, 10, 3, 15, 14, 14, 14));
        }

        [Fact]
        public void Height_band_is_BaseTraps()
        {
            Assert.True(DungeonTraps.Level(0, 0));
            Assert.True(DungeonTraps.Level(0, 8));
            Assert.False(DungeonTraps.Level(0, 9));
            Assert.True(DungeonTraps.Level(10, -5));
            Assert.False(DungeonTraps.Level(20, 4));
        }
    }
}
