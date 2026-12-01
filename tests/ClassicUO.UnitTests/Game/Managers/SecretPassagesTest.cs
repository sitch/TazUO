using ClassicUO.Game.Data;
using ClassicUO.Game.Managers;
using Xunit;

namespace ClassicUO.UnitTests.Game.Managers
{
    public class SecretPassagesTest
    {
        // The edges of every family, closed and open, and what lies just past them.
        [Theory]
        [InlineData(0x00E7, 0)]
        [InlineData(0x00E8, 1)]
        [InlineData(0x00F7, 1)]
        [InlineData(0x00F8, 0)]
        [InlineData(0x0313, 0)]
        [InlineData(0x0314, 1)]
        [InlineData(0x0324, 1)]
        [InlineData(0x0334, 1)]
        [InlineData(0x0344, 1)]
        [InlineData(0x0363, 1)]
        [InlineData(0x0364, 0)]
        [InlineData(0x35E7, 1)]
        [InlineData(0x108B, 0)]
        [InlineData(0x108C, 2)]
        [InlineData(0x108F, 2)]
        [InlineData(0x1095, 2)]
        [InlineData(0x1096, 0)]
        [InlineData(0x2F5D, 0)]
        [InlineData(0x2F61, 2)]
        public void Art_says_the_kind(int graphic, int kind) =>
            Assert.Equal((SecretKind)kind, SecretPassages.KindOf((ushort)graphic));

        [Theory]
        [InlineData(0x0675)] // metal door
        [InlineData(0x06A5)] // dark wood door
        [InlineData(0x0824)] // iron gate
        [InlineData(0x2A05)] // sliding door, shut
        [InlineData(0x2A06)] // sliding door, open: tiledata calls it a secret door
        public void A_door_that_looks_like_one_is_no_secret(int graphic) =>
            Assert.Equal(SecretKind.None, SecretPassages.KindOf((ushort)graphic));

        [Fact]
        public void Only_a_shut_door_goes_on_the_map()
        {
            Assert.False(DoorData.IsOpenDoor(0x00E8));
            Assert.True(DoorData.IsOpenDoor(0x00E9));
        }

        [Fact]
        public void A_false_wall_is_solid_plain_wall()
        {
            Assert.True(SecretPassages.IsWallArt(true, true, false, false, "stone wall"));
            Assert.False(SecretPassages.IsWallArt(true, true, true, false, "stone wall"));
            Assert.False(SecretPassages.IsWallArt(true, true, false, true, "stone wall"));
            Assert.False(SecretPassages.IsWallArt(true, false, false, false, "stone wall"));
            Assert.False(SecretPassages.IsWallArt(true, true, false, false, "stone pillar"));
            Assert.False(SecretPassages.IsWallArt(true, true, false, false, null));
        }
    }
}
