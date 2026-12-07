#nullable enable

using System.Collections.Generic;
using System.Text.Json;
using ClassicUO.Game.UI.Gumps;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.UI;

/// <summary>
/// The world map overlays' arithmetic (time, colour, geometry, projection) and the zones
/// file's new layers, which the scripts write (master_lumberjack's wood map, _mapviz.py).
/// </summary>
public class WorldMapOverlayTests
{
    [Fact]
    public void Progress_runs_from_since_to_due_and_clamps()
    {
        WorldMapOverlay.Progress(100, 200, 150).Should().BeApproximately(0.5f, 1e-6f);
        WorldMapOverlay.Progress(100, 200, 50).Should().Be(0f);
        WorldMapOverlay.Progress(100, 200, 500).Should().Be(1f);
    }

    [Fact]
    public void Progress_without_a_span_is_minus_one_and_alpha_holds()
    {
        WorldMapOverlay.Progress(null, 200, 150).Should().Be(-1f);
        WorldMapOverlay.Progress(200, 200, 150).Should().Be(-1f);
        WorldMapOverlay.AlphaAt(0.6f, 0.1f, -1f).Should().Be(0.6f);
        WorldMapOverlay.AlphaAt(0.6f, null, 0.5f).Should().Be(0.6f);
        WorldMapOverlay.AlphaAt(0.6f, 0.2f, 0.5f).Should().BeApproximately(0.4f, 1e-6f);
    }

    [Fact]
    public void Desaturate_keeps_a_sure_colour_and_greys_a_guess()
    {
        var red = new Color(200, 40, 40);
        WorldMapOverlay.Desaturate(red, null).Should().Be(red);
        WorldMapOverlay.Desaturate(red, 1f).Should().Be(red);

        Color grey = WorldMapOverlay.Desaturate(red, 0f);
        grey.R.Should().Be(grey.G).And.Be(grey.B);

        Color half = WorldMapOverlay.Desaturate(red, 0.5f);
        half.R.Should().BeLessThan(red.R).And.BeGreaterThan(grey.R);
    }

    [Fact]
    public void Premultiply_scales_every_channel()
    {
        WorldMapOverlay.Premultiply(new Color(200, 100, 50), 0.5f).Should().Be(new Color(100, 50, 25, 128));
        WorldMapOverlay.Premultiply(Color.White, 0f).Should().Be(new Color(0, 0, 0, 0));
    }

    [Fact]
    public void Glow_is_full_at_the_centre_and_gone_at_the_rim()
    {
        WorldMapOverlay.GlowFalloff(0f).Should().Be(1f);
        WorldMapOverlay.GlowFalloff(1f).Should().Be(0f);
        WorldMapOverlay.GlowFalloff(0.5f).Should().BeInRange(0.5f, 0.6f);
    }

    [Fact]
    public void Contains_is_even_odd_on_tile_corners()
    {
        var square = new List<Point> { new(0, 0), new(4, 0), new(4, 3), new(0, 3) };
        WorldMapOverlay.Contains(square, 2f, 1.5f).Should().BeTrue();
        WorldMapOverlay.Contains(square, 4.5f, 1.5f).Should().BeFalse();

        var ell = new List<Point> { new(0, 0), new(2, 0), new(2, 2), new(4, 2), new(4, 4), new(0, 4) };
        WorldMapOverlay.Contains(ell, 3f, 1f).Should().BeFalse();
        WorldMapOverlay.Contains(ell, 3f, 3f).Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Projection_round_trips(bool flip)
    {
        var center = new Point(1000, 2000);
        var origin = new Vector2(300, 200);
        Vector2 g = WorldMapOverlay.WorldToGump(1012.5f, 1993f, center, 4f, flip, origin);
        Vector2 back = WorldMapOverlay.GumpToWorld(g, center, 4f, flip, origin);
        back.X.Should().BeApproximately(1012.5f, 1e-3f);
        back.Y.Should().BeApproximately(1993f, 1e-3f);
    }

    [Fact]
    public void Flipped_map_turns_east_toward_screen_south_east()
    {
        // The gump's RotatePoint turns world east 45° clockwise: down and right on screen.
        Vector2 g = WorldMapOverlay.WorldToGump(10, 0, Point.Zero, 1f, true, Vector2.Zero);
        g.X.Should().BeApproximately(7.071f, 1e-3f);
        g.Y.Should().BeApproximately(7.071f, 1e-3f);
    }

    [Fact]
    public void Due_text_counts_down_then_up()
    {
        WorldMapOverlay.DueText("back", 1000 + 725, 1000).Should().Be("back in 12:05");
        WorldMapOverlay.DueText(null, 1000 - 30, 1000).Should().Be("due 30 s ago");
        WorldMapOverlay.DueText("back", null, 1000).Should().BeNull();
        WorldMapOverlay.Span(3 * 3600 + 61).Should().Be("3:01:01");
        WorldMapOverlay.Span(3 * 86400 + 7200).Should().Be("3 d 2 h");
    }

    [Fact]
    public void Floor_division_puts_negatives_left()
    {
        WorldMapOverlay.FloorDiv(63, 64).Should().Be(0);
        WorldMapOverlay.FloorDiv(64, 64).Should().Be(1);
        WorldMapOverlay.FloorDiv(-1, 64).Should().Be(-1);
        WorldMapOverlay.FloorDiv(-64, 64).Should().Be(-1);
        WorldMapOverlay.FloorDiv(-65, 64).Should().Be(-2);
    }

    [Fact]
    public void Zones_file_reads_grids_glows_and_timed_zones()
    {
        const string json = """
        {
          "MapIndex": 0,
          "Zones": [{"Label": "Regrowing 27,33", "Color": "#a0522d", "Fill": "#a0522d", "Alpha": 0.55,
                     "AlphaTo": 0.1, "Since": 100.0, "Due": 3700.0, "ReadyColor": "#3cd070",
                     "DueLabel": "back", "Ring": true, "Sure": 0.5, "Detail": "a\nb",
                     "MinZoom": 2, "Polygon": [[108, 99], [112, 99], [112, 102], [108, 102]]}],
          "Grids": [{"Label": "Worked", "Origin": [0, 0], "Cell": [4, 3], "Smooth": false,
                     "Palette": ["#c8a060"], "Cells": [[27, 33, 0, 0.3], [28, 33, 0]],
                     "Text": {"27,33": "x2"}}],
          "Glows": [{"Label": "Risky", "X": 300, "Y": 310, "R": 12, "Color": "#e03030",
                     "Alpha": 0.5, "AlphaTo": 0, "Since": 0, "Due": 1209600}]
        }
        """;

        WorldMapGump.ZonesFile? zf = JsonSerializer.Deserialize(json, ZonesJsonContext.Default.ZonesFile);

        zf.Should().NotBeNull();
        WorldMapGump.ZonesFileZoneData z = zf!.Zones[0];
        z.Since.Should().Be(100.0);
        z.Due.Should().Be(3700.0);
        z.AlphaTo.Should().Be(0.1f);
        z.ReadyColor.Should().Be("#3cd070");
        z.Ring.Should().BeTrue();
        z.Sure.Should().Be(0.5f);
        z.MinZoom.Should().Be(2f);

        WorldMapGump.ZonesFileGridData g = zf.Grids[0];
        g.Cell.Should().Equal(4, 3);
        g.Cells.Should().HaveCount(2);
        g.Cells[0].Should().Equal(27f, 33f, 0f, 0.3f);
        g.Text["27,33"].Should().Be("x2");

        WorldMapGump.ZonesFileGlowData glow = zf.Glows[0];
        glow.R.Should().Be(12f);
        glow.Due.Should().Be(1209600.0);
    }

    [Fact]
    public void An_old_zones_file_still_reads()
    {
        const string json = """{"MapIndex": 0, "Zones": [{"Label": "Britain", "Color": "green", "Polygon": [[0,0],[1,0],[1,1]]}]}""";
        WorldMapGump.ZonesFile? zf = JsonSerializer.Deserialize(json, ZonesJsonContext.Default.ZonesFile);
        zf!.Zones.Should().HaveCount(1);
        zf.Grids.Should().BeNull();
        zf.Glows.Should().BeNull();
    }
}
