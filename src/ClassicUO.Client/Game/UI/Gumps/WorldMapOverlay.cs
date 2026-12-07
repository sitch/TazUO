using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.UI.Gumps;

/// <summary>
/// The arithmetic behind the world map's script-written overlays (zones, grids and glows in
/// a <c>*.zones.json</c>): time, colour, geometry and the map's own projection. Kept apart
/// from the gump, with no device or world, so the tests reach it.
///
/// One meaning to a channel, so overlays stack: hue says what, fill opacity what it is
/// worth, saturation (<c>Sure</c>) how sure, dash never seen, a fade and a ring how long
/// until it is ready, a soft glow a danger that thins with distance.
/// </summary>
public static class WorldMapOverlay
{
    private const float SQRT_HALF = 0.70710678f;

    /// <summary>Unix seconds now, the clock the files' <c>Since</c> and <c>Due</c> are on.</summary>
    public static double Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;

    /// <summary>
    /// How far <paramref name="now"/> is along [since, due], 0..1; -1 when the two are not a
    /// span (either missing, or due not after since), so the overlay keeps its still style.
    /// </summary>
    public static float Progress(double? since, double? due, double now)
    {
        if (!since.HasValue || !due.HasValue || due.Value <= since.Value)
            return -1f;

        return (float)Math.Clamp((now - since.Value) / (due.Value - since.Value), 0.0, 1.0);
    }

    /// <summary>The opacity at <paramref name="progress"/>: <paramref name="alpha"/> at Since running to
    /// <paramref name="alphaTo"/> at Due. Without a span or an AlphaTo it holds.</summary>
    public static float AlphaAt(float alpha, float? alphaTo, float progress) =>
        progress < 0f || !alphaTo.HasValue ? alpha : alpha + (alphaTo.Value - alpha) * progress;

    /// <summary>
    /// <paramref name="c"/> washed toward the grey of its own lightness as
    /// <paramref name="sure"/> falls from 1 (kept) to 0 (grey): a guess reads paler than a
    /// measurement of the same thing, and never as a different thing.
    /// </summary>
    public static Color Desaturate(Color c, float? sure)
    {
        if (!sure.HasValue)
            return c;

        float s = Math.Clamp(sure.Value, 0f, 1f);
        if (s >= 1f)
            return c;

        float l = 0.299f * c.R + 0.587f * c.G + 0.114f * c.B;
        return new Color
        (
            (byte)Math.Round(l + (c.R - l) * s),
            (byte)Math.Round(l + (c.G - l) * s),
            (byte)Math.Round(l + (c.B - l) * s),
            c.A
        );
    }

    /// <summary>
    /// <paramref name="c"/> at opacity <paramref name="a"/>, premultiplied, as the shader
    /// takes a texel (it multiplies the whole colour by alpha) and as bilinear sampling
    /// blends correctly into a transparent neighbour.
    /// </summary>
    public static Color Premultiply(Color c, float a)
    {
        a = Math.Clamp(a, 0f, 1f);
        return new Color((byte)Math.Round(c.R * a), (byte)Math.Round(c.G * a), (byte)Math.Round(c.B * a), (byte)Math.Round(255 * a));
    }

    /// <summary>A glow's opacity at <paramref name="d"/> radii from its centre: (1 - d²)², full
    /// at the centre, flat there and at the rim, so overlapping glows merge without seams.</summary>
    public static float GlowFalloff(float d)
    {
        if (d >= 1f)
            return 0f;

        float k = 1f - d * d;
        return k * k;
    }

    /// <summary>Whether the map's zoom is within an overlay's [min, max]; either end open.</summary>
    public static bool InZoom(float zoom, float? min, float? max) =>
        (!min.HasValue || zoom >= min.Value) && (!max.HasValue || zoom <= max.Value);

    /// <summary>Even-odd: whether world point (x, y) lies inside polygon <paramref name="v"/>,
    /// whose vertices are tile corners.</summary>
    public static bool Contains(IReadOnlyList<Point> v, float x, float y)
    {
        bool inside = false;

        for (int i = 0, j = v.Count - 1; i < v.Count; j = i++)
        {
            Point a = v[i], b = v[j];

            if ((a.Y > y) != (b.Y > y) && x < a.X + (y - a.Y) * (b.X - a.X) / (float)(b.Y - a.Y))
                inside = !inside;
        }

        return inside;
    }

    /// <summary>
    /// World point to gump point, as the map draws: offset from <paramref name="center"/>,
    /// scaled by zoom, turned 45° clockwise when the map is flipped, placed at
    /// <paramref name="origin"/> (the view's middle). In floats, so a texture's corners
    /// land where its tiles are at every zoom.
    /// </summary>
    public static Vector2 WorldToGump(float wx, float wy, Point center, float zoom, bool flip, Vector2 origin)
    {
        float x = (wx - center.X) * zoom;
        float y = (wy - center.Y) * zoom;

        if (flip)
        {
            float rx = SQRT_HALF * (x - y);
            float ry = SQRT_HALF * (x + y);
            x = rx;
            y = ry;
        }

        return new Vector2(origin.X + x, origin.Y + y);
    }

    /// <summary>The inverse of <see cref="WorldToGump"/>: the world point under a gump point.</summary>
    public static Vector2 GumpToWorld(Vector2 p, Point center, float zoom, bool flip, Vector2 origin)
    {
        float x = p.X - origin.X;
        float y = p.Y - origin.Y;

        if (flip)
        {
            float rx = SQRT_HALF * (x + y);
            float ry = SQRT_HALF * (y - x);
            x = rx;
            y = ry;
        }

        return new Vector2(center.X + x / zoom, center.Y + y / zoom);
    }

    /// <summary>A span of time as a reader takes it: "45 s", "12:05", "3:02:01", "2 d 4 h".</summary>
    public static string Span(double seconds)
    {
        long s = (long)Math.Ceiling(Math.Max(0.0, seconds));

        if (s < 60)
            return $"{s} s";

        if (s >= 2 * 86400)
            return $"{s / 86400} d {s % 86400 / 3600} h";

        if (s < 3600)
            return $"{s / 60}:{s % 60:00}";

        return $"{s / 3600}:{s % 3600 / 60:00}:{s % 60:00}";
    }

    /// <summary>The hover line for a timed overlay: "back in 12:05", or "back 3:10 ago" once
    /// due; null with no Due. <paramref name="label"/> defaults to "due".</summary>
    public static string DueText(string label, double? due, double now)
    {
        if (!due.HasValue)
            return null;

        string word = string.IsNullOrWhiteSpace(label) ? "due" : label.Trim();
        double left = due.Value - now;

        return left > 0 ? $"{word} in {Span(left)}" : $"{word} {Span(-left)} ago";
    }

    /// <summary>Floor division, so negative cell indices fall in the chunk to their left.</summary>
    public static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);
}
