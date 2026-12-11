#nullable enable

using System.Collections.Generic;
using System.Linq;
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

    private static readonly Dictionary<string, Color> Names = new() { ["red"] = Color.Red, ["none"] = Color.Transparent };

    private static bool Hues(ushort hue, out Color color)
    {
        color = new Color(hue, 0, 0);
        return hue != 99;
    }

    [Theory]
    [InlineData("red", 255, 0, 0)]
    [InlineData("  RED ", 255, 0, 0)]
    [InlineData("#3cd070", 0x3c, 0xd0, 0x70)]
    [InlineData("hue:7", 7, 0, 0)]
    [InlineData("HUE:7", 7, 0, 0)]
    public void Colours_parse_by_name_hex_and_hue(string text, int r, int g, int b)
    {
        WorldMapOverlay.TryParseColor(text, Names, Hues, out Color color).Should().BeTrue();
        color.Should().Be(new Color(r, g, b));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("mauve")]
    [InlineData("#12345")]
    [InlineData("#12 456")]
    [InlineData("#+12456")]
    [InlineData("hue:0")]
    [InlineData("hue:99")]
    [InlineData("hue:x")]
    [InlineData("hue:70000")]
    public void Text_that_is_no_colour_is_not_one(string? text)
    {
        WorldMapOverlay.TryParseColor(text!, Names, Hues, out _).Should().BeFalse();
    }

    [Fact]
    public void A_hue_with_no_lookup_is_not_a_colour()
    {
        WorldMapOverlay.TryParseColor("hue:7", Names, null!, out _).Should().BeFalse();
    }

    [Fact]
    public void ParseColor_falls_back_and_washes_by_sure()
    {
        WorldMapOverlay.ParseColor("nope", Color.Blue, null, Names, Hues).Should().Be(Color.Blue);

        Color washed = WorldMapOverlay.ParseColor("red", Color.Blue, 0f, Names, Hues);
        washed.R.Should().Be(washed.G).And.Be(washed.B);
    }

    [Fact]
    public void Fill_bands_cut_a_rectilinear_polygon_even_odd()
    {
        var ell = new List<Point> { new(0, 0), new(2, 0), new(2, 2), new(4, 2), new(4, 4), new(0, 4) };

        List<Rectangle> rects = WorldMapOverlay.FillRectangles(ell);

        rects.Should().Equal(new Rectangle(0, 0, 2, 2), new Rectangle(0, 2, 4, 2));
        WorldMapOverlay.FillRectangles(new List<Point> { new(0, 0), new(1, 1) }).Should().BeEmpty();
    }

    [Fact]
    public void Fill_bands_leave_a_hole_out()
    {
        var ring = new List<Point>
        {
            new(0, 0), new(6, 0), new(6, 6), new(0, 6), new(0, 0),
            new(2, 2), new(2, 4), new(4, 4), new(4, 2), new(2, 2)
        };

        List<Rectangle> rects = WorldMapOverlay.FillRectangles(ring);

        rects.Should().Contain(new Rectangle(0, 2, 2, 2)).And.Contain(new Rectangle(4, 2, 2, 2));
        rects.Should().NotContain(r => r.Contains(3, 3));
    }

    [Fact]
    public void Visibility_fades_counts_down_and_limits_zoom_by_one_rule()
    {
        var v = new OverlayVisibility(100.0, 200.0, 0f, "back", 2f, 8f);

        v.InZoom(1f).Should().BeFalse();
        v.InZoom(4f).Should().BeTrue();
        v.InZoom(9f).Should().BeFalse();
        v.AlphaAt(0.6f, 150.0).Should().BeApproximately(0.3f, 1e-6f);
        v.AlphaAt(0.6f, 250.0).Should().Be(0f);
        v.IsDue(199.0).Should().BeFalse();
        v.IsDue(200.0).Should().BeTrue();
        v.DueText(125.0).Should().Be("back in 1:15");

        var plain = new OverlayVisibility(null, null, null, null, null, null);
        plain.InZoom(0.125f).Should().BeTrue();
        plain.AlphaAt(0.4f, 1e9).Should().Be(0.4f);
        plain.IsDue(1e9).Should().BeFalse();
        plain.DueText(0.0).Should().BeNull();
    }

    [Fact]
    public void A_glow_answers_hover_within_the_radius_it_is_drawn_at()
    {
        // A 4-tile glow zoomed out to 0.25 is 1 px wide, drawn at the 3 px minimum: 12 tiles.
        WorldMapOverlay.GlowRadiusPx(4f, 0.25f).Should().Be(WorldMapOverlay.GLOW_MIN_PX);
        WorldMapOverlay.GlowCovers(100.5f, 100.5f, 4f, 0.25f, 110f, 100.5f).Should().BeTrue();
        WorldMapOverlay.GlowCovers(100.5f, 100.5f, 4f, 0.25f, 113f, 100.5f).Should().BeFalse();

        // Zoomed in the radius in tiles is the glow's own.
        WorldMapOverlay.GlowRadiusPx(4f, 8f).Should().Be(32f);
        WorldMapOverlay.GlowCovers(100.5f, 100.5f, 4f, 8f, 104f, 100.5f).Should().BeTrue();
        WorldMapOverlay.GlowCovers(100.5f, 100.5f, 4f, 8f, 105f, 100.5f).Should().BeFalse();
    }

    [Fact]
    public void A_segment_is_cut_to_the_rectangle()
    {
        var clip = new Rectangle(0, 0, 100, 50);

        WorldMapOverlay.ClipSegment(new Vector2(-100, 25), new Vector2(300, 25), clip, out float t0, out float t1).Should().BeTrue();
        t0.Should().BeApproximately(0.25f, 1e-6f);
        t1.Should().BeApproximately(0.5f, 1e-6f);

        WorldMapOverlay.ClipSegment(new Vector2(10, 10), new Vector2(20, 20), clip, out t0, out t1).Should().BeTrue();
        (t0, t1).Should().Be((0f, 1f));

        WorldMapOverlay.ClipSegment(new Vector2(-50, -10), new Vector2(-50, 90), clip, out _, out _).Should().BeFalse();
        WorldMapOverlay.ClipSegment(new Vector2(-10, 80), new Vector2(120, 80), clip, out _, out _).Should().BeFalse();
        WorldMapOverlay.ClipSegment(new Vector2(-10, 60), new Vector2(60, -10), clip, out t0, out t1).Should().BeTrue();
    }

    [Fact]
    public void Dashes_of_a_clipped_edge_are_the_dashes_of_the_whole_edge_that_fall_inside()
    {
        // 10 on, 10 off from the edge's start; the view shows 35..62 of a 1000 px edge.
        WorldMapOverlay.DashRange(35f, 62f, 10f, 512, out int first, out int last).Should().BeTrue();
        (first, last).Should().Be((1, 3));

        var spans = new List<(float, float)>();
        for (int k = first; k <= last; k++)
        {
            if (WorldMapOverlay.DashSpan(k, 10f, 35f, 62f, out float s, out float e))
                spans.Add((s, e));
        }

        // Dashes at 20-30 (outside), 40-50, 60-70 cut at 62.
        spans.Should().Equal((40f, 50f), (60f, 62f));
    }

    [Fact]
    public void A_dash_too_fine_for_the_edge_is_refused_so_it_can_be_drawn_solid()
    {
        WorldMapOverlay.DashRange(0f, 4000f, 1f, 512, out _, out _).Should().BeFalse();
        WorldMapOverlay.DashRange(0f, 4000f, 4f, 512, out _, out _).Should().BeTrue();
    }

    [Fact]
    public void Hover_rows_list_an_overlay_once_with_its_lines()
    {
        var hover = new OverlayHoverRows();

        hover.Add(Color.Red, "Spawn 12", "heavy\nmonsters", "back in 5 s");
        hover.Add(Color.Green, "Spawn 12", "heavy\nmonsters", null);
        hover.Add(Color.Blue, "", "", null);
        hover.Add(Color.Blue, null, "only detail", null);

        hover.Rows.Should().Equal(
            (Color.Red, "Spawn 12", true),
            (Color.Red, "heavy", false),
            (Color.Red, "monsters", false),
            (Color.Red, "back in 5 s", false),
            (Color.Blue, "-", true),
            (Color.Blue, "only detail", false));
    }

    [Fact]
    public void Hover_rows_stop_at_the_limit_and_clear()
    {
        var hover = new OverlayHoverRows();

        for (int i = 0; i < OverlayHoverRows.MAX_ENTRIES + 3; i++)
            hover.Add(Color.Red, "overlay " + i, null, null);

        hover.Rows.Count(r => r.Title).Should().Be(OverlayHoverRows.MAX_ENTRIES);

        hover.Clear();
        hover.Rows.Should().BeEmpty();

        hover.Add(Color.Red, "overlay 0", null, null);
        hover.Rows.Should().HaveCount(1);
    }
}
