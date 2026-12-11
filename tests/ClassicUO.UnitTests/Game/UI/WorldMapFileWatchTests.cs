using System.Collections.Generic;
using ClassicUO.Game.UI.Gumps;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.UI;

public class WorldMapFileWatchTests
{
    private readonly Dictionary<string, long> _disk = new();
    private readonly List<(string Path, long Stamp)> _changed = new();

    private FileStamps Watch() => new(path => _disk.TryGetValue(path, out long stamp) ? stamp : -1);

    private List<string> Listing() => new(_disk.Keys);

    [Fact]
    public void PollTimer_is_due_first_then_once_a_period()
    {
        var timer = new PollTimer();

        timer.Due(1000, 500).Should().BeTrue();
        timer.Due(1200, 500).Should().BeFalse();
        timer.Due(1499, 500).Should().BeFalse();
        timer.Due(1500, 500).Should().BeTrue();
        timer.Due(1600, 500).Should().BeFalse();
    }

    [Fact]
    public void PollTimer_keeps_polling_across_the_tick_counter_wrapping()
    {
        var timer = new PollTimer();
        uint justBeforeWrap = uint.MaxValue - 200;

        timer.Due(justBeforeWrap, 1000).Should().BeTrue();
        timer.Due(uint.MaxValue, 1000).Should().BeFalse();
        timer.Due(500, 1000).Should().BeFalse();
        timer.Due(800, 1000).Should().BeTrue();
        timer.Due(900, 1000).Should().BeFalse();
    }

    [Fact]
    public void Scan_reports_a_moved_stamp_and_not_an_unmoved_one()
    {
        _disk["a"] = 10;
        _disk["b"] = 20;
        FileStamps watch = Watch();
        watch.Snapshot(Listing());

        watch.Scan(Listing(), _changed).Should().BeFalse();
        _changed.Should().BeEmpty();

        _disk["b"] = 21;
        watch.Scan(Listing(), _changed).Should().BeFalse();
        _changed.Should().Equal(("b", 21L));
    }

    [Fact]
    public void Scan_reports_a_file_appearing_or_going()
    {
        _disk["a"] = 10;
        FileStamps watch = Watch();
        watch.Snapshot(Listing());

        _disk["b"] = 5;
        watch.Scan(Listing(), _changed).Should().BeTrue();
        _changed.Should().Equal(("b", 5L));
        watch.Scan(Listing(), _changed).Should().BeFalse("the new listing was taken as scanned");

        _disk.Remove("a");
        watch.Scan(Listing(), _changed).Should().BeTrue();
    }

    [Fact]
    public void A_file_that_came_back_under_a_name_is_new()
    {
        _disk["a"] = 10;
        FileStamps watch = Watch();
        watch.Snapshot(Listing());

        _disk.Remove("a");
        watch.Scan(Listing(), _changed);
        _disk["a"] = 10;
        watch.Scan(Listing(), _changed).Should().BeTrue();
        _changed.Should().Equal(("a", 10L));
    }

    [Fact]
    public void A_file_that_failed_is_tried_again_until_given_up()
    {
        _disk["a"] = 10;
        FileStamps watch = Watch();
        watch.Reset(Listing());

        for (int attempt = 1; attempt < FileStamps.MAX_ATTEMPTS; attempt++)
        {
            watch.Scan(Listing(), _changed);
            _changed.Should().Equal(("a", 10L));
            watch.Reject("a", 10).Should().BeFalse();
        }

        watch.Scan(Listing(), _changed);
        _changed.Should().HaveCount(1);
        watch.Reject("a", 10).Should().BeTrue();

        watch.Scan(Listing(), _changed);
        _changed.Should().BeEmpty("given up until the file is written again");

        _disk["a"] = 11;
        watch.Scan(Listing(), _changed);
        _changed.Should().Equal(("a", 11L));
    }

    [Fact]
    public void Failures_are_counted_per_stamp()
    {
        _disk["a"] = 10;
        FileStamps watch = Watch();
        watch.Reset(Listing());

        watch.Reject("a", 10);
        watch.Reject("a", 10);
        watch.Reject("a", 11).Should().BeFalse("a new write starts the count again");
    }

    [Fact]
    public void A_stamp_read_before_the_parse_leaves_a_write_during_it_changed()
    {
        _disk["a"] = 10;
        FileStamps watch = Watch();
        watch.Reset(Listing());

        long before = watch.Read("a");
        _disk["a"] = 12;
        watch.Accept("a", before);

        watch.Scan(Listing(), _changed);
        _changed.Should().Equal(("a", 12L));
    }
}
