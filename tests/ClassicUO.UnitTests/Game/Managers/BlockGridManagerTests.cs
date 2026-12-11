using ClassicUO.Game.Managers;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.Managers;

public class BlockGridManagerTests
{
    private static BlockGridManager Fresh()
    {
        BlockGridManager grid = BlockGridManager.Instance;
        grid.Reset();
        Time.Ticks = 1_000;
        return grid;
    }

    [Fact]
    public void A_radius_past_the_limit_is_cut_and_a_missing_one_defaults()
    {
        BlockGridManager grid = Fresh();

        grid.SetGrid(true, 1153, 8, 100_000, 1);
        grid.Radius.Should().Be(BlockGridManager.MAX_RADIUS);

        grid.SetGrid(true, 1153, 8, 0, 1);
        grid.Radius.Should().Be(24);
    }

    [Fact]
    public void Reach_follows_the_second_layer_only_while_it_is_shown()
    {
        BlockGridManager grid = Fresh();

        grid.SetGrid(true, 1153, 8, 24, 1);
        grid.SetGrid(false, 88, 5, 40, 1, layer: 1);
        grid.Reach.Should().Be(24);

        grid.SetGrid(true, 88, 5, 40, 1, layer: 1);
        grid.Reach.Should().Be(40);
    }

    [Fact]
    public void A_very_long_timer_is_not_taken_for_ready()
    {
        BlockGridManager grid = Fresh();

        grid.SetTimer(0, 1, 1, 60 * 86400, 1153);

        BlockGridManager.Left(grid.Timers[(0, 1, 1)]).Should().BeGreaterThan(0);
    }

    [Fact]
    public void A_timer_counts_down_across_the_tick_wrap()
    {
        BlockGridManager grid = Fresh();
        Time.Ticks = uint.MaxValue - 4_000;

        grid.SetTimer(0, 1, 1, 10, 1153);

        BlockGridManager.Left(grid.Timers[(0, 1, 1)]).Should().BeInRange(9_999, 10_000);
        Time.Ticks = 5_000;
        BlockGridManager.Left(grid.Timers[(0, 1, 1)]).Should().BeInRange(998, 1_000);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-5.0)]
    [InlineData(double.NaN)]
    public void No_seconds_removes_the_timer(double seconds)
    {
        BlockGridManager grid = Fresh();
        grid.SetTimer(0, 1, 1, 60, 1153);

        grid.SetTimer(0, 1, 1, seconds, 1153);

        grid.Timers.Should().BeEmpty();
    }

    [Fact]
    public void Reset_clears_layers_and_timers()
    {
        BlockGridManager grid = Fresh();
        grid.SetGrid(true, 88, 5, 40, 2, layer: 1);
        grid.SetTimer(0, 1, 1, 60, 1153);

        grid.Reset();

        grid.AnyShown.Should().BeFalse();
        grid.Timers.Should().BeEmpty();
        grid.Layers[1].Size.Should().Be(8);
    }
}
