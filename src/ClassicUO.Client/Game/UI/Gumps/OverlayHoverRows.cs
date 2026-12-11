// SPDX-License-Identifier: BSD-2-Clause

using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.UI.Gumps;

/// <summary>
/// The lines of the world map's overlay hover box, and its measured size. Built when something
/// under the cursor changes and kept until it does again, so the frames between draw it as it is;
/// a reused instance keeps its lists.
/// </summary>
public sealed class OverlayHoverRows
{
    /// <summary>Overlays listed at most under the cursor: past this the box hides the map it explains.</summary>
    public const int MAX_ENTRIES = 6;

    private readonly HashSet<(string Label, string Detail)> _seen = new();
    private int _entries;

    /// <summary>A line: the swatch of its overlay, the text, and whether it is the overlay's title line.</summary>
    public List<(Color Swatch, string Text, bool Title)> Rows { get; } = new();

    /// <summary>Widest line, swatch and gap included, in pixels; set by whoever measures the font.</summary>
    public float Width { get; set; }

    /// <summary>Height of one line, in pixels.</summary>
    public float LineHeight { get; set; }

    public void Clear()
    {
        Rows.Clear();
        _seen.Clear();
        _entries = 0;
        Width = 0f;
    }

    /// <summary>
    /// Lists one overlay: its <paramref name="label"/> (a dash when it has none), each line of
    /// <paramref name="detail"/> (split on newlines) and <paramref name="due"/>. Nothing with neither
    /// label nor detail, nothing once <see cref="MAX_ENTRIES"/> are listed, and an overlay of the same
    /// label and detail as one already listed is that one: a field of glows under one label (a spawn
    /// site's) is a single entry.
    /// </summary>
    public void Add(Color swatch, string label, string detail, string due)
    {
        if (_entries >= MAX_ENTRIES || (string.IsNullOrEmpty(label) && string.IsNullOrEmpty(detail)))
            return;

        if (!_seen.Add((label ?? "", detail ?? "")))
            return;

        _entries++;
        Rows.Add((swatch, string.IsNullOrEmpty(label) ? "-" : label, true));

        if (!string.IsNullOrEmpty(detail))
        {
            foreach (string line in detail.Split('\n'))
                Rows.Add((swatch, line, false));
        }

        if (due != null)
            Rows.Add((swatch, due, false));
    }
}
