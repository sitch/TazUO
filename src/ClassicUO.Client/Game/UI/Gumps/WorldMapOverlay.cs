using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.UI.Gumps;

/// <summary>Looks a UO hue up as the colour hued text takes at its brightest; false for a hue the client has none for.</summary>
public delegate bool HueColorLookup(ushort hue, out Color color);

/// <summary>
/// When an overlay shows: the zoom range it is drawn in and the span of time (Unix seconds)
/// it fades and counts down over. Held by every kind of overlay, so the drawing and the hover
/// ask one thing.
/// </summary>
public readonly struct OverlayVisibility
{
    private readonly double? _since;
    private readonly double? _due;
    private readonly float? _alphaTo;
    private readonly string _dueLabel;
    private readonly float? _minZoom;
    private readonly float? _maxZoom;

    /// <param name="since">Start of the span; with <paramref name="due"/> it makes the opacity run to <paramref name="alphaTo"/>.</param>
    /// <param name="due">End of the span, the time a countdown counts to.</param>
    /// <param name="alphaTo">Opacity at due, clamped to 0..1.</param>
    /// <param name="dueLabel">What due is called in a countdown ("back" for "back in 12:05").</param>
    /// <param name="minZoom">Smallest map zoom it is drawn at; null for no limit.</param>
    /// <param name="maxZoom">Largest map zoom it is drawn at; null for no limit.</param>
    public OverlayVisibility(double? since, double? due, float? alphaTo, string dueLabel, float? minZoom, float? maxZoom)
    {
        _since = since;
        _due = due;
        _alphaTo = alphaTo.HasValue ? Math.Clamp(alphaTo.Value, 0f, 1f) : null;
        _dueLabel = dueLabel;
        _minZoom = minZoom;
        _maxZoom = maxZoom;
    }

    /// <summary>Whether the map's zoom is within the overlay's range.</summary>
    public bool InZoom(float zoom) => WorldMapOverlay.InZoom(zoom, _minZoom, _maxZoom);

    /// <summary>How far along its span the overlay is at <paramref name="now"/>; -1 when it has none.</summary>
    public float Progress(double now) => WorldMapOverlay.Progress(_since, _due, now);

    /// <summary>The opacity at <paramref name="now"/>, <paramref name="alpha"/> at since running to alpha-to at due.</summary>
    public float AlphaAt(float alpha, double now) => WorldMapOverlay.AlphaAt(alpha, _alphaTo, Progress(now));

    /// <summary>Whether due has come.</summary>
    public bool IsDue(double now) => _due.HasValue && now >= _due.Value;

    /// <summary>The hover line for the countdown ("back in 12:05"); null with no due.</summary>
    public string DueText(double now) => WorldMapOverlay.DueText(_dueLabel, _due, now);
}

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

    /// <summary>A glow keeps at least this radius on screen, so a danger never vanishes zoomed out.</summary>
    public const float GLOW_MIN_PX = 3f;

    /// <summary>The radius, in screen pixels, a glow of <paramref name="radius"/> tiles is drawn (and answers hover) at.</summary>
    public static float GlowRadiusPx(float radius, float zoom) => Math.Max(GLOW_MIN_PX, radius * zoom);

    /// <summary>
    /// Whether world point (wx, wy) is within a glow at (cx, cy) of <paramref name="radius"/> tiles as drawn
    /// at <paramref name="zoom"/>: the drawn radius, which holds a minimum on screen
    /// (<see cref="GlowRadiusPx"/>), not the radius in tiles.
    /// </summary>
    public static bool GlowCovers(float cx, float cy, float radius, float zoom, float wx, float wy)
    {
        float dx = wx - cx, dy = wy - cy, r = GlowRadiusPx(radius, zoom) / zoom;
        return dx * dx + dy * dy <= r * r;
    }

    /// <summary>
    /// A zone or marker colour: a name from <paramref name="names"/>, "#rrggbb", or "hue:N", a UO
    /// hue at the brightest shade of its ramp, the shade hued text takes, so a script can colour
    /// the map with the hues it marks tiles and writes journal lines in. Anything else is not a colour.
    /// </summary>
    /// <param name="names">Colour names, lower case.</param>
    /// <param name="hueColor">Resolves a hue; null where the client's hues are not at hand.</param>
    public static bool TryParseColor(string s, IReadOnlyDictionary<string, Color> names, HueColorLookup hueColor, out Color color)
    {
        color = Color.White;

        if (string.IsNullOrWhiteSpace(s))
            return false;

        s = s.Trim();

        if (names.TryGetValue(s.ToLowerInvariant(), out color))
            return true;

        if (s.Length == 7 && s[0] == '#' && uint.TryParse(s.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint rgb))
        {
            color = new Color((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
            return true;
        }

        if (s.StartsWith("hue:", StringComparison.OrdinalIgnoreCase)
            && ushort.TryParse(s.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out ushort hue)
            && hue > 0
            && hueColor != null
            && hueColor(hue, out color))
        {
            return true;
        }

        color = Color.White;
        return false;
    }

    /// <summary>
    /// <see cref="TryParseColor"/> washed by <paramref name="sure"/> (<see cref="Desaturate"/>),
    /// <paramref name="fallback"/> where the text is no colour.
    /// </summary>
    public static Color ParseColor(string s, Color fallback, float? sure, IReadOnlyDictionary<string, Color> names, HueColorLookup hueColor) =>
        Desaturate(TryParseColor(s, names, hueColor, out Color color) ? color : fallback, sure);

    /// <summary>
    /// The polygon as rectangles, one per band between consecutive vertex rows and span inside it
    /// (even-odd at the band's middle). Exact for rectilinear polygons; a slanted edge is taken at
    /// the band's middle.
    /// </summary>
    public static List<Rectangle> FillRectangles(IReadOnlyList<Point> v)
    {
        var rects = new List<Rectangle>();
        if (v.Count < 3)
            return rects;

        var ys = v.Select(p => p.Y).Distinct().OrderBy(y => y).ToList();
        var xs = new List<float>();

        for (int b = 0; b + 1 < ys.Count; b++)
        {
            int y0 = ys[b], y1 = ys[b + 1];
            float mid = (y0 + y1) * 0.5f;
            xs.Clear();

            for (int i = 0, j = v.Count - 1; i < v.Count; j = i++)
            {
                Point a = v[i], c = v[j];
                if ((a.Y > mid) != (c.Y > mid))
                    xs.Add(a.X + (mid - a.Y) * (c.X - a.X) / (float)(c.Y - a.Y));
            }

            xs.Sort();
            for (int k = 0; k + 1 < xs.Count; k += 2)
            {
                int x0 = (int)Math.Round(xs[k]), x1 = (int)Math.Round(xs[k + 1]);
                if (x1 > x0)
                    rects.Add(new Rectangle(x0, y0, x1 - x0, y1 - y0));
            }
        }

        return rects;
    }

    /// <summary>
    /// The stretch of segment a to b inside the rectangle, as fractions of its length
    /// (Liang-Barsky); false when none of it is.
    /// </summary>
    public static bool ClipSegment(Vector2 a, Vector2 b, Rectangle clip, out float t0, out float t1)
    {
        t0 = 0f;
        t1 = 1f;
        float dx = b.X - a.X, dy = b.Y - a.Y;

        return ClipEdge(-dx, a.X - clip.Left, ref t0, ref t1)
            && ClipEdge(dx, clip.Right - a.X, ref t0, ref t1)
            && ClipEdge(-dy, a.Y - clip.Top, ref t0, ref t1)
            && ClipEdge(dy, clip.Bottom - a.Y, ref t0, ref t1);
    }

    private static bool ClipEdge(float p, float q, ref float t0, ref float t1)
    {
        if (p == 0f)
            return q >= 0f;

        float t = q / p;

        if (p < 0f)
        {
            if (t > t1)
                return false;

            t0 = Math.Max(t0, t);
        }
        else
        {
            if (t < t0)
                return false;

            t1 = Math.Min(t1, t);
        }

        return true;
    }

    /// <summary>
    /// Dashes of length <paramref name="dash"/> every 2 x <paramref name="dash"/> along an edge,
    /// the first at its start, so the pattern stays put as the edge is panned across the view.
    /// Dash <paramref name="index"/> within the visible stretch [<paramref name="from"/>,
    /// <paramref name="to"/>], as distances along the edge.
    /// </summary>
    /// <returns>False when the dash lies outside the stretch.</returns>
    public static bool DashSpan(int index, float dash, float from, float to, out float start, out float end)
    {
        start = Math.Max(index * 2f * dash, from);
        end = Math.Min(index * 2f * dash + dash, to);
        return end > start;
    }

    /// <summary>
    /// The first and last dash index of the stretch [<paramref name="from"/>, <paramref name="to"/>].
    /// </summary>
    /// <param name="max">The most dashes worth drawing along one edge.</param>
    /// <returns>False when there are more than <paramref name="max"/>: a dash too fine to read, drawn solid instead.</returns>
    public static bool DashRange(float from, float to, float dash, int max, out int first, out int last)
    {
        float period = 2f * dash;
        first = (int)Math.Floor(from / period);
        last = (int)Math.Floor(to / period);
        return last - first < max;
    }

    /// <summary>Floor division, so negative cell indices fall in the chunk to their left.</summary>
    public static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);
}
