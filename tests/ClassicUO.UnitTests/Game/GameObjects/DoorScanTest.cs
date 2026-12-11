using System;
using ClassicUO.Game.GameObjects;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.GameObjects
{
    /// <summary>
    /// Which tiles the auto-open looks at, and in which order: the order is what lets a
    /// restricted scan (mounted, walking) pick exactly what the full one (a denied step) would.
    /// </summary>
    public class DoorScanTest
    {
        private static (int Dx, int Dy)[] Offsets(int facing, bool aheadOnly)
        {
            Span<(int Dx, int Dy)> buffer = stackalloc (int, int)[DoorScan.MAX_OFFSETS];
            int count = DoorScan.ForwardOffsets(facing, aheadOnly, buffer);

            return buffer[..count].ToArray();
        }

        [Theory]
        [InlineData(0, 0, -1)]   // north
        [InlineData(1, 1, -1)]   // north-east
        [InlineData(2, 1, 0)]    // east
        [InlineData(3, 1, 1)]
        [InlineData(4, 0, 1)]
        [InlineData(5, -1, 1)]
        [InlineData(6, -1, 0)]
        [InlineData(7, -1, -1)]
        public void TheTileStraightAheadComesFirst(int facing, int dx, int dy)
        {
            Offsets(facing, aheadOnly: false)[0].Should().Be((dx, dy));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(6)]
        [InlineData(7)]
        public void TheHalfPlaneIsThreeDistinctTilesAheadOfThePlayer(int facing)
        {
            (int Dx, int Dy)[] all = Offsets(facing, aheadOnly: false);
            (int Dx, int Dy) ahead = Offsets(facing, aheadOnly: true).Should().ContainSingle().Subject;

            all.Should().HaveCount(3).And.OnlyHaveUniqueItems();
            all[0].Should().Be(ahead, "a restricted scan is the full one cut to its first tile");
            all.Should().NotContain((0, 0));
            all.Should().OnlyContain(o => o.Dx * ahead.Dx + o.Dy * ahead.Dy > 0);
        }
    }
}
