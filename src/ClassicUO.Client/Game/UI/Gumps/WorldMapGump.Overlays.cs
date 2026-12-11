// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using ClassicUO.Game.Managers;
using ClassicUO.Game.UI.Controls;
using ClassicUO.Input;
using ClassicUO.IO;
using ClassicUO.Renderer;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using static ClassicUO.Game.UI.Gumps.WorldMapGump;

namespace ClassicUO.Game.UI.Gumps;

[JsonSourceGenerationOptions(WriteIndented = true, GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(ZonesFile), GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(ZonesFileZoneData), GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(List<ZonesFileZoneData>), GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(List<int>), GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(ZonesFileGridData), GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(ZonesFileGlowData), GenerationMode = JsonSourceGenerationMode.Metadata)]
sealed partial class ZonesJsonContext : JsonSerializerContext { }

/// <summary>
/// The fork's half of the world map: the overlays scripts write beside the markers
/// (<c>*.zones.json</c> zones, grids and glows), their files polled for changes, their hover
/// box, and the marker files polled the same way. Upstream's file keeps its own zone types and
/// calls in here.
/// </summary>
public partial class WorldMapGump
{
    private readonly FileStamps _zoneStamps = new();
    private readonly List<(string Path, long Stamp)> _changedFiles = new();
    private PollTimer _zonePoll;
    private const uint ZONE_FILES_CHECK_MS = 1000;
    private readonly FileStamps _markerStamps = new();
    private readonly FileStamps _markerIconStamps = new();
    private PollTimer _markerPoll;
    private const uint MARKER_FILES_CHECK_MS = 2000;
    private const float ZONE_FILL_ALPHA = 0.35f;

    internal partial class ZonesFileZoneData
    {
        // Optional: the zone is filled in this colour (same forms as Color), at Alpha
        // (0..1, default ZONE_FILL_ALPHA). A script-written overlay such as the mined
        // ore veins reads as tinted ground rather than a tangle of outlines.
        public string Fill { get; set; }

        public float? Alpha { get; set; }

        // Optional outline styling: Width in screen pixels (default 1; it grows to the
        // right of each edge's direction, so a clockwise polygon's border stays inside
        // it), LineAlpha its opacity (0..1, default 1), Dash a dash length in screen
        // pixels (0 or absent: solid). Lets an overlay rank its zones by weight: the
        // valuable ones bold, the dull ones faint, the unknown ones dashed.
        public float? Width { get; set; }

        public float? LineAlpha { get; set; }

        public int? Dash { get; set; }

        // Optional, shown under the Label when the zone is hovered; lines split on \n.
        public string Detail { get; set; }

        // Optional time (Unix seconds): the fill runs from Alpha at Since to AlphaTo at Due,
        // so a script need not rewrite the file as a regrowing bank ages. From Due on, a
        // zone with ReadyColor drops its fill and takes that outline: ready. Ring draws a
        // clock in the zone's middle filling from Since to Due. DueLabel names Due on hover
        // ("back in 12:05"; default "due").
        public double? Since { get; set; }

        public double? Due { get; set; }

        public float? AlphaTo { get; set; }

        public string ReadyColor { get; set; }

        public string DueLabel { get; set; }

        public bool? Ring { get; set; }

        // Optional, 0..1: how sure the zone is. Below 1 its colours wash toward grey, so a
        // guess reads paler than a measurement of the same thing.
        public float? Sure { get; set; }

        // Optional: drawn only while the map's zoom is within [MinZoom, MaxZoom].
        public float? MinZoom { get; set; }

        public float? MaxZoom { get; set; }
    }

    /// <summary>
    /// A dense layer of equal cells, drawn as textures rather than one polygon a cell:
    /// cell (cx, cy) covers world [Origin + c * Cell, + Cell). Cells are [cx, cy, palette
    /// index, alpha (default 1)]. Smooth samples it bilinearly, so the cells read as a
    /// continuous field (a heat map) rather than squares. Text keys "cx,cy" to a cell's
    /// own hover line.
    /// </summary>
    internal class ZonesFileGridData
    {
        public string Label { get; set; }

        public string Detail { get; set; }

        public List<int> Origin { get; set; }

        public List<int> Cell { get; set; }

        public bool? Smooth { get; set; }

        public float? Alpha { get; set; }

        public float? Sure { get; set; }

        public List<string> Palette { get; set; }

        public List<List<float>> Cells { get; set; }

        public Dictionary<string, string> Text { get; set; }

        public float? MinZoom { get; set; }

        public float? MaxZoom { get; set; }
    }

    /// <summary>
    /// A soft round gradient at (X, Y) of radius R tiles, full at the centre and gone at
    /// the rim: a danger, which thins with distance rather than stopping at a line.
    /// Overlapping glows deepen. Since, Due and AlphaTo fade it as zones fade.
    /// </summary>
    internal class ZonesFileGlowData
    {
        public string Label { get; set; }

        public string Detail { get; set; }

        public float X { get; set; }

        public float Y { get; set; }

        public float R { get; set; }

        public string Color { get; set; }

        public float? Alpha { get; set; }

        public float? AlphaTo { get; set; }

        public double? Since { get; set; }

        public double? Due { get; set; }

        public string DueLabel { get; set; }

        public float? Sure { get; set; }

        public float? MinZoom { get; set; }

        public float? MaxZoom { get; set; }
    }

    internal partial class ZonesFile
    {
        public List<ZonesFileGridData> Grids { get; set; }
        public List<ZonesFileGlowData> Glows { get; set; }
    }

    private partial class Zone
    {
        public Color? Fill;
        public float FillAlpha;
        public List<Rectangle> FillRects;
        public float LineWidth = 1f;
        public float LineAlpha = 1f;
        public int Dash;
        public string Detail;
        public Color? ReadyColor;
        public bool Ring;
        public OverlayVisibility Visibility;

        /// <summary>The overlay half of the constructor; the polygon is already read.</summary>
        private void LoadOverlay(ZonesFileZoneData data)
        {
            LineWidth = Math.Clamp(data.Width ?? 1f, 0f, 16f);
            LineAlpha = Math.Clamp(data.LineAlpha ?? 1f, 0f, 1f);
            Dash = Math.Max(0, data.Dash ?? 0);
            Detail = data.Detail;
            Ring = data.Ring ?? false;
            Visibility = new OverlayVisibility(data.Since, data.Due, data.AlphaTo, data.DueLabel, data.MinZoom, data.MaxZoom);

            if (!string.IsNullOrEmpty(data.ReadyColor) && TryParseColor(data.ReadyColor, out Color ready))
                ReadyColor = WorldMapOverlay.Desaturate(ready, data.Sure);

            if (!string.IsNullOrEmpty(data.Fill) && TryParseColor(data.Fill, out Color fill))
            {
                Fill = WorldMapOverlay.Desaturate(fill, data.Sure);
                FillAlpha = Math.Clamp(data.Alpha ?? ZONE_FILL_ALPHA, 0f, 1f);
                FillRects = WorldMapOverlay.FillRectangles(Vertices);
            }
        }

        /// <summary>From Due on, a zone with a ReadyColor drops its fill and takes that outline.</summary>
        public bool IsReady(double now) => ReadyColor.HasValue && Visibility.IsDue(now);

        public float FillAlphaNow(double now) => Visibility.AlphaAt(FillAlpha, now);

        /// <summary>Whether the fill is drawn at <paramref name="now"/>: it fades out, and ready drops it.</summary>
        public bool FillShown(double now) => Fill.HasValue && !IsReady(now) && FillAlphaNow(now) > 0f;

        public bool HasOutline => LineWidth > 0f && LineAlpha > 0f;

        /// <summary>Whether anything of the zone is drawn at this time and zoom: the drawing and the hover both ask this.</summary>
        public bool IsShown(double now, float zoom) => Visibility.InZoom(zoom) && (HasOutline || FillShown(now));

        public Color OutlineColor(double now) => IsReady(now) ? ReadyColor.Value : Color;

        /// <summary>The colour the hover box swatches the zone with: what is drawn of it.</summary>
        public Color Swatch(double now) => IsReady(now) ? ReadyColor.Value : FillShown(now) ? Fill.Value : Color;

        public bool Covers(float wx, float wy) =>
            wx >= BoundingRectangle.X && wy >= BoundingRectangle.Y && wx <= BoundingRectangle.Right && wy <= BoundingRectangle.Bottom
            && WorldMapOverlay.Contains(Vertices, wx, wy);
    }

    /// <summary>
    /// A grid layer, held as 64-cell-square chunk textures built on first draw, each with a
    /// one-texel apron of its neighbours so a smooth layer blends across chunk seams.
    /// </summary>
    private sealed class GridLayer : IDisposable
    {
        public const int CHUNK = 64;
        private const int SIDE = CHUNK + 2;

        /// <summary>A cell: which palette colour, at what opacity.</summary>
        public readonly record struct Cell(int Palette, float Alpha);

        public string Label;
        public string Detail;
        public int OriginX, OriginY, CellW, CellH;
        public bool Smooth;
        public float Alpha;
        public OverlayVisibility Visibility;
        public readonly Dictionary<Point, Cell> Cells = new Dictionary<Point, Cell>();
        public readonly List<Color> Palette = new List<Color>();
        public readonly Dictionary<Point, string> Text = new Dictionary<Point, string>();
        public readonly HashSet<Point> ChunkKeys = new HashSet<Point>();
        private readonly Dictionary<Point, Texture2D> _chunks = new Dictionary<Point, Texture2D>();

        public GridLayer(ZonesFileGridData data)
        {
            Label = data.Label;
            Detail = data.Detail;
            OriginX = data.Origin is { Count: >= 2 } ? data.Origin[0] : 0;
            OriginY = data.Origin is { Count: >= 2 } ? data.Origin[1] : 0;
            CellW = Math.Max(1, data.Cell is { Count: >= 1 } ? data.Cell[0] : 1);
            CellH = Math.Max(1, data.Cell is { Count: >= 2 } ? data.Cell[1] : CellW);
            Smooth = data.Smooth ?? false;
            Alpha = Math.Clamp(data.Alpha ?? 1f, 0f, 1f);
            Visibility = new OverlayVisibility(null, null, null, null, data.MinZoom, data.MaxZoom);

            foreach (string name in data.Palette ?? new List<string>())
                Palette.Add(ParseColor(name, Microsoft.Xna.Framework.Color.White, data.Sure));

            if (Palette.Count == 0)
                Palette.Add(Microsoft.Xna.Framework.Color.White);

            foreach (List<float> cell in data.Cells ?? new List<List<float>>())
            {
                if (cell == null || cell.Count < 2)
                    continue;

                var at = new Point((int)cell[0], (int)cell[1]);
                int index = cell.Count > 2 ? Math.Clamp((int)cell[2], 0, Palette.Count - 1) : 0;
                Cells[at] = new Cell(index, cell.Count > 3 ? cell[3] : 1f);
                ChunkKeys.Add(new Point(WorldMapOverlay.FloorDiv(at.X, CHUNK), WorldMapOverlay.FloorDiv(at.Y, CHUNK)));
            }

            if (data.Text != null)
            {
                foreach (KeyValuePair<string, string> kv in data.Text)
                {
                    string[] xy = kv.Key.Split(',');
                    if (xy.Length == 2 && int.TryParse(xy[0], out int cx) && int.TryParse(xy[1], out int cy))
                        Text[new Point(cx, cy)] = kv.Value;
                }
            }
        }

        /// <summary>Whether the layer is drawn at this zoom.</summary>
        public bool IsShown(float zoom) => Alpha > 0f && Visibility.InZoom(zoom);

        /// <summary>The world rectangle chunk <paramref name="key"/> covers.</summary>
        public Rectangle ChunkWorld(Point key) =>
            new Rectangle(OriginX + key.X * CHUNK * CellW, OriginY + key.Y * CHUNK * CellH, CHUNK * CellW, CHUNK * CellH);

        /// <summary>The cell under world point (wx, wy), if the layer draws one there (a cell of no opacity is not drawn).</summary>
        public bool TryCell(float wx, float wy, out Point at, out Color swatch)
        {
            at = new Point((int)Math.Floor((wx - OriginX) / CellW), (int)Math.Floor((wy - OriginY) / CellH));
            swatch = default;

            if (!Cells.TryGetValue(at, out Cell cell) || !(cell.Alpha > 0f))
                return false;

            swatch = Palette[cell.Palette];
            return true;
        }

        public Texture2D Chunk(GraphicsDevice device, Point key)
        {
            if (_chunks.TryGetValue(key, out Texture2D tex) && !tex.IsDisposed)
                return tex;

            var data = new Color[SIDE * SIDE];
            int bx = key.X * CHUNK - 1, by = key.Y * CHUNK - 1;

            for (int ty = 0; ty < SIDE; ty++)
            {
                for (int tx = 0; tx < SIDE; tx++)
                {
                    if (Cells.TryGetValue(new Point(bx + tx, by + ty), out Cell cell))
                        data[ty * SIDE + tx] = WorldMapOverlay.Premultiply(Palette[cell.Palette], cell.Alpha);
                }
            }

            tex = new Texture2D(device, SIDE, SIDE, false, SurfaceFormat.Color);
            tex.SetData(data);
            _chunks[key] = tex;
            return tex;
        }

        public void Dispose()
        {
            foreach (Texture2D tex in _chunks.Values)
                tex.Dispose();

            _chunks.Clear();
        }
    }

    private sealed class Glow
    {
        public string Label;
        public string Detail;
        public float X, Y, R;
        public Color Color;
        public float Alpha;
        public OverlayVisibility Visibility;

        public Glow(ZonesFileGlowData data)
        {
            Label = data.Label;
            Detail = data.Detail;
            X = data.X;
            Y = data.Y;
            R = Math.Max(0.5f, data.R);
            Color = ParseColor(data.Color, Microsoft.Xna.Framework.Color.Red, data.Sure);
            Alpha = Math.Clamp(data.Alpha ?? 0.5f, 0f, 1f);
            Visibility = new OverlayVisibility(data.Since, data.Due, data.AlphaTo, data.DueLabel, data.MinZoom, data.MaxZoom);
        }

        // The tile's middle: a glow at a spot is round that spot.
        public float CX => X + 0.5f;
        public float CY => Y + 0.5f;

        public float AlphaNow(double now) => Visibility.AlphaAt(Alpha, now);

        /// <summary>Whether the glow is drawn at this time and zoom: a faded-out one is not, and does not answer hover.</summary>
        public bool IsShown(double now, float zoom) => Visibility.InZoom(zoom) && AlphaNow(now) > 0f;

        /// <summary>The radius it is drawn at, which the hover answers within too.</summary>
        public float RadiusPx(float zoom) => WorldMapOverlay.GlowRadiusPx(R, zoom);

        public bool Covers(float wx, float wy, float zoom) => WorldMapOverlay.GlowCovers(CX, CY, R, zoom, wx, wy);
    }

    private partial class ZoneSet
    {
        public List<GridLayer> Grids = new List<GridLayer>();
        public List<Glow> Glows = new List<Glow>();

        private bool _hidden;

        /// <summary>The collection this set is held in, told when <see cref="Hidden"/> changes; null until added.</summary>
        public ZoneSets Owner;

        private void LoadOverlays(ZonesFile zf)
        {
            foreach (ZonesFileZoneData data in zf.Zones ?? new List<ZonesFileZoneData>())
            {
                if (data?.Polygon != null)
                    Zones.Add(new Zone(data));
            }

            foreach (ZonesFileGridData data in zf.Grids ?? new List<ZonesFileGridData>())
            {
                if (data != null)
                    Grids.Add(new GridLayer(data));
            }

            foreach (ZonesFileGlowData data in zf.Glows ?? new List<ZonesFileGlowData>())
            {
                if (data != null)
                    Glows.Add(new Glow(data));
            }
        }

        public bool Hidden
        {
            get => _hidden;
            set
            {
                if (_hidden == value)
                    return;

                _hidden = value;
                Owner?.Touch();
            }
        }

        /// <summary>Whether the set is drawn on map <paramref name="mapIndex"/>.</summary>
        public bool IsShownOn(int mapIndex) => MapIndex == mapIndex && !_hidden;

        public void DisposeGrids()
        {
            foreach (GridLayer grid in Grids)
                grid.Dispose();
        }
    }

    private partial class ZoneSets
    {
        /// <summary>Counts every change to what the sets hold or show, so a cache built from them knows when it is stale.</summary>
        public int Version { get; private set; }

        public void Touch() => Version++;

        /// <summary>The sets shown on map <paramref name="mapIndex"/>, in load order. Allocates: the per-frame passes loop over <see cref="ZoneSetDict"/> and ask <see cref="ZoneSet.IsShownOn"/>.</summary>
        public IEnumerable<ZoneSet> Shown(int mapIndex) => ZoneSetDict.Values.Where(set => set.IsShownOn(mapIndex));
    }

    private void LoadZones(bool quiet)
    {
        Log.Trace("LoadZones()...");

        _zoneSets.Clear();

        List<string> zonefiles = ZoneFilesOnDisk();
        _zoneStamps.Reset(zonefiles);

        foreach (string filename in zonefiles)
            LoadZoneFile(filename, _zoneStamps.Read(filename), quiet);
    }

    /// <summary>
    /// Reads one zones file into its set. <paramref name="stamp"/> is the file's write time as
    /// read before the parse: a write during it leaves the file changed for the next poll, and
    /// a file caught mid-write is tried again rather than waiting for its next write.
    /// </summary>
    private void LoadZoneFile(string filename, long stamp, bool quiet)
    {
        bool hidden = _zoneSets.ZoneSetDict.TryGetValue(filename, out ZoneSet set)
            ? set.Hidden
            : !string.IsNullOrEmpty(_hiddenZoneFiles.FirstOrDefault(x => x.Contains(filename)));

        if (_zoneSets.AddZoneSetByFileName(World, filename, hidden, quiet))
            _zoneStamps.Accept(filename, stamp);
        else
            _zoneStamps.Reject(filename, stamp);
    }

    /// <summary>Every zones file in the map directories, in path order so the stacking is the same on every load.</summary>
    private static List<string> ZoneFilesOnDisk()
    {
        List<string> zonefiles = new();
        foreach (string s in _mapFilesPath)
        {
            if (Directory.Exists(s))
                zonefiles.AddRange(Directory.GetFiles(s, "*.zones.json"));
        }

        zonefiles.Sort(StringComparer.Ordinal);
        return zonefiles;
    }

    /// <summary>
    /// A script rewrites its zones file as it learns (master_miner's vein map), so the
    /// map re-reads the zone files when one appears, goes, or changes on disk, quietly,
    /// rather than waiting for "Reload zones" from the context menu.
    /// </summary>
    private void ReloadZonesIfChanged()
    {
        if (!_zonePoll.Due(Time.Ticks, ZONE_FILES_CHECK_MS))
            return;

        if (_zoneStamps.Scan(ZoneFilesOnDisk(), _changedFiles))
        {
            LoadZones(true);
            BuildContextMenu();
            return;
        }

        // The same files: re-read only those written since, in place, so a small file a
        // script rewrites every few seconds (master_tamer_v3's pets) does not re-parse the
        // big ones (its 600 KB ground, the vein and wood maps) every time.
        foreach ((string path, long stamp) in _changedFiles)
            LoadZoneFile(path, stamp, true);
    }

    private static readonly string[] _markerFilePatterns = ["*.map", "*.csv", "*.xml"];
    private static readonly string[] _markerIconPatterns = ["*.cur", "*.ico", "*.png", "*.jpg"];

    /// <summary>
    /// Every marker file there is: the user's, then each directory's <c>.map</c>, <c>.csv</c> and
    /// <c>.xml</c>, each group in path order.
    /// </summary>
    /// <param name="createDirs">Make the marker directories that are missing.</param>
    private static List<string> MarkerFilesOnDisk(bool createDirs = false)
    {
        var dirEnumOptions = new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive };
        List<string> files = File.Exists(UserMarkersFilePath) ? [UserMarkersFilePath] : [];

        foreach (string s in _mapFilesPath)
        {
            if (!DirectoryExists(s, createDirs))
                continue;

            foreach (string pattern in _markerFilePatterns)
            {
                string[] found = Directory.GetFiles(s, pattern, dirEnumOptions);
                Array.Sort(found, StringComparer.Ordinal);
                files.AddRange(found);
            }
        }

        return files;
    }

    /// <summary>Every marker icon file there is, each directory's in turn.</summary>
    /// <param name="createDirs">Make the icon directories that are missing.</param>
    private static List<string> MarkerIconsOnDisk(bool createDirs = false)
    {
        var dirEnumOptions = new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive };
        List<string> icons = [];

        foreach (string s in _mapIconsPath)
        {
            if (!DirectoryExists(s, createDirs))
                continue;

            foreach (string pattern in _markerIconPatterns)
            {
                string[] found = Directory.GetFiles(s, pattern, dirEnumOptions);
                Array.Sort(found, StringComparer.Ordinal);
                icons.AddRange(found);
            }
        }

        return icons;
    }

    private static bool DirectoryExists(string path, bool create)
    {
        if (Directory.Exists(path))
            return true;

        if (!create)
            return false;

        try
        {
            Directory.CreateDirectory(path);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Scripts append to their marker files as they play (a tamer's death, a house
    /// met, a rare creature), often from another client, so the map re-reads the
    /// marker files when one appears, goes, or changes on disk, quietly, rather than
    /// waiting for "Reload markers" or a restart (live 2026-12-04: a death written
    /// by Schiele's client never showed on the map open in the player's).
    /// </summary>
    /// <remarks>
    /// Only the files that changed are read again, in place; the icons, which every marker
    /// holds a texture of, are rebuilt (with every file) only when an icon file changed.
    /// </remarks>
    private void ReloadMarkersIfChanged()
    {
        if (!_mapMarkersLoaded || !_markerPoll.Due(Time.Ticks, MARKER_FILES_CHECK_MS))
            return;

        // The user's file is where the map's own markers are saved: a full load makes it again.
        if (!File.Exists(UserMarkersFilePath))
        {
            LoadMarkers(true);
            return;
        }

        List<string> icons;
        List<string> files;

        try
        {
            icons = MarkerIconsOnDisk();
            files = MarkerFilesOnDisk();
        }
        catch
        {
            return;
        }

        bool iconsChanged = _markerIconStamps.Scan(icons, _changedFiles) || _changedFiles.Count > 0;

        if (iconsChanged)
        {
            LoadMarkers(true);
            return;
        }

        bool listingChanged = _markerStamps.Scan(files, _changedFiles);

        if (!listingChanged && _changedFiles.Count == 0)
            return;

        var byPath = new Dictionary<string, WMapMarkerFile>(_markerFiles.Count);

        foreach (WMapMarkerFile known in _markerFiles)
            byPath[known.FullPath] = known;

        foreach ((string path, long stamp) in _changedFiles)
        {
            if (!byPath.TryGetValue(path, out WMapMarkerFile file))
            {
                byPath[path] = LoadMarkerFile(path, true);
                _markerStamps.Accept(path, stamp);
                continue;
            }

            // A file caught mid-write keeps the markers it had, and is read again next poll.
            try
            {
                ReloadMarkerFile(file);
                _markerStamps.Accept(path, stamp);
            }
            catch (Exception e)
            {
                if (_markerStamps.Reject(path, stamp))
                    Log.Error($"Failed to reload marker file {path}: {e}");
            }
        }

        if (!listingChanged)
            return;

        // A file appeared or went: the list follows the disk, and the menu that names them.
        _markerFiles.Clear();

        foreach (string path in files)
        {
            if (byPath.TryGetValue(path, out WMapMarkerFile file))
                _markerFiles.Add(file);
        }

        BuildContextMenu();
    }

    private static bool IsCursorIcon(string iconPath)
    {
        string extension = Path.GetExtension(iconPath);

        return extension.Equals(".cur", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".ico", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// What one frame of the overlay passes draws against, and the hover reads the map back
    /// through: the one projection, the visible rectangle and the clock.
    /// </summary>
    private readonly struct OverlayView
    {
        public readonly Vector2 Origin;
        public readonly Point Center;
        public readonly float Zoom;
        public readonly bool Flip;
        public readonly Rectangle Clip;
        public readonly double Now;

        public OverlayView(Vector2 origin, Point center, float zoom, bool flip, Rectangle clip, double now)
        {
            Origin = origin;
            Center = center;
            Zoom = zoom;
            Flip = flip;
            Clip = clip;
            Now = now;
        }

        /// <summary>A world point in gump pixels, in floats: zones, grids, glows and the hover all land in the same place at every zoom.</summary>
        public Vector2 ToGump(float wx, float wy) => WorldMapOverlay.WorldToGump(wx, wy, Center, Zoom, Flip, Origin);
    }

    private OverlayView ViewOf(int x, int y, int width, int height) =>
        new OverlayView(new Vector2(x + width, y + height), _center, Zoom, _flipMap, new Rectangle(x, y, 2 * width, 2 * height), WorldMapOverlay.Now());

    /// <summary>
    /// The script-written overlays of the shown zone sets: grids are washes, under everything;
    /// then the zones; glows are dangers, over them.
    /// </summary>
    private void DrawZoneOverlays(UltimaBatcher2D batcher, Rectangle srcRect, int x, int y, int width, int height)
    {
        OverlayView view = ViewOf(x, y, width, height);
        int map = _map.Index;

        foreach (ZoneSet set in _zoneSets.ZoneSetDict.Values)
        {
            if (!set.IsShownOn(map))
                continue;

            foreach (GridLayer grid in set.Grids)
                DrawGridLayer(batcher, grid, srcRect, view);
        }

        foreach (ZoneSet set in _zoneSets.ZoneSetDict.Values)
        {
            if (!set.IsShownOn(map))
                continue;

            foreach (Zone zone in set.Zones)
            {
                if (zone.BoundingRectangle.Intersects(srcRect) && zone.IsShown(view.Now, view.Zoom))
                    DrawZone(batcher, zone, view);
            }
        }

        DrawGlows(batcher, srcRect, view);
    }

    // The most dashes drawn along one edge: a dash finer than the view can read is a solid line.
    private const int DASH_MAX_PER_EDGE = 512;

    private void DrawZone(UltimaBatcher2D batcher, Zone zone, in OverlayView view)
    {
        double now = view.Now;
        float progress = zone.Visibility.Progress(now);

        if (zone.FillShown(now))
        {
            // A band drawn as a line as thick as the band is tall: the batcher's line
            // extends to the right of its direction, which is +y in world, and the map
            // only ever rotates, so the quad lands on the band at any zoom or flip.
            Texture2D fill = SolidColorTextureCache.GetTexture(zone.Fill.Value);
            Vector3 fillHue = ShaderHueTranslator.GetHueVector(0, false, zone.FillAlphaNow(now));

            foreach (Rectangle r in zone.FillRects)
                batcher.DrawLine(fill, view.ToGump(r.X, r.Y), view.ToGump(r.Right, r.Y), fillHue, r.Height * view.Zoom, 0f);
        }

        if (!zone.HasOutline)
            return;

        Vector3 hueVector = ShaderHueTranslator.GetHueVector(0, false, zone.LineAlpha);
        Texture2D texture = SolidColorTextureCache.GetTexture(zone.OutlineColor(now));

        if (zone.Ring && progress >= 0f && progress < 1f)
            DrawRing(batcher, zone, texture, progress, view);

        for (int i = 0, j = 1; i < zone.Vertices.Count; i++, j++)
        {
            j %= zone.Vertices.Count;

            Vector2 start = view.ToGump(zone.Vertices[i].X, zone.Vertices[i].Y);
            Vector2 end = view.ToGump(zone.Vertices[j].X, zone.Vertices[j].Y);

            DrawEdge(batcher, texture, start, end, zone.LineWidth, zone.Dash, hueVector, view.Clip);
        }
    }

    /// <summary>
    /// One outline edge, solid or dashed in screen pixels (so the pattern reads the same at every
    /// zoom), only the part within <paramref name="clip"/>. Each edge starts on a dash, so a corner
    /// is always drawn.
    /// </summary>
    private static void DrawEdge(UltimaBatcher2D batcher, Texture2D texture, Vector2 start, Vector2 end, float stroke, int dash, Vector3 hue, Rectangle clip)
    {
        // The line grows to the right of its direction by `stroke`: reach that far past the view.
        int margin = (int)Math.Ceiling(stroke);
        clip.Inflate(margin, margin);

        if (!WorldMapOverlay.ClipSegment(start, end, clip, out float t0, out float t1))
            return;

        if (dash <= 0)
        {
            batcher.DrawLine(texture, start, end, hue, stroke, 0f);
            return;
        }

        float length = Vector2.Distance(start, end);

        if (length <= 0f)
            return;

        Vector2 step = (end - start) / length;
        float from = t0 * length, to = t1 * length;

        if (!WorldMapOverlay.DashRange(from, to, dash, DASH_MAX_PER_EDGE, out int first, out int last))
        {
            batcher.DrawLine(texture, start + step * from, start + step * to, hue, stroke, 0f);
            return;
        }

        for (int k = first; k <= last; k++)
        {
            if (WorldMapOverlay.DashSpan(k, dash, from, to, out float s, out float e))
                batcher.DrawLine(texture, start + step * s, start + step * e, hue, stroke, 0f);
        }
    }

    // Overlays listed at most under the cursor: past this the box hides the map it explains.
    private const int HOVER_PAD = 4;
    private const int HOVER_SWATCH = 8;

    private readonly OverlayHoverRows _hover = new OverlayHoverRows();
    private HoverKey _hoverKey;

    /// <summary>What the hover box was built from; the box is rebuilt only when one of them moves.</summary>
    private readonly record struct HoverKey(Vector2 World, float Zoom, int MapIndex, int ZonesVersion, long Second, int FontIndex);

    /// <summary>
    /// What the script-written overlays say about the ground under the cursor, topmost
    /// first: each glow, zone and grid cell there, as its colour, its Label, its Detail and,
    /// when timed, how long until it is due. The details live here, not on the map, so the
    /// map can stay dense and still answer.
    /// </summary>
    private void DrawOverlayHover(UltimaBatcher2D batcher, int x, int y, int width, int height)
    {
        IGui over = UIManager.MouseOverControl;
        if (over == null || !(ReferenceEquals(over, this) || ReferenceEquals(over.RootParent, this)))
            return;

        Point m = Mouse.Position;
        if (m.X < x || m.Y < y || m.X >= x + 2 * width || m.Y >= y + 2 * height)
            return;

        OverlayView view = ViewOf(x, y, width, height);
        Vector2 w = WorldMapOverlay.GumpToWorld(new Vector2(m.X, m.Y), _center, Zoom, _flipMap, view.Origin);

        // Built once for as long as nothing under the cursor changes: the rows, their text and
        // the box's size (a time-bound line changes at most once a second).
        var key = new HoverKey(w, Zoom, _map.Index, _zoneSets.Version, (long)view.Now, _markerFontIndex);
        if (!key.Equals(_hoverKey))
        {
            BuildHover(w, view.Now, Zoom);
            _hoverKey = key;
        }

        if (_hover.Rows.Count == 0)
            return;

        float lineH = _hover.LineHeight;
        int bw = (int)_hover.Width + 2 * HOVER_PAD;
        int bh = (int)(_hover.Rows.Count * lineH) + 2 * HOVER_PAD;
        int bx = m.X + 16, by = m.Y + 16;

        if (bx + bw > x + 2 * width)
            bx = Math.Max(x, m.X - 16 - bw);

        if (by + bh > y + 2 * height)
            by = Math.Max(y, m.Y - 16 - bh);

        batcher.Draw(SolidColorTextureCache.GetTexture(Color.Black), new Rectangle(bx, by, bw, bh), ShaderHueTranslator.GetHueVector(0, false, 0.8f));

        Vector3 bright = ShaderHueTranslator.GetHueVector(0);
        Vector3 dimmed = ShaderHueTranslator.GetHueVector(0, false, 0.7f);
        float ty = by + HOVER_PAD;

        foreach ((Color swatch, string text, bool title) in _hover.Rows)
        {
            int tx = bx + HOVER_PAD + HOVER_SWATCH + 4;

            if (title)
            {
                batcher.Draw
                (
                    SolidColorTextureCache.GetTexture(swatch),
                    new Rectangle(bx + HOVER_PAD, (int)(ty + (lineH - HOVER_SWATCH) / 2), HOVER_SWATCH, HOVER_SWATCH),
                    bright
                );
            }

            batcher.DrawString(_markerFont, text, tx, (int)ty, title ? bright : dimmed);
            ty += lineH;
        }
    }

    private readonly List<ZoneSet> _hoverSets = new List<ZoneSet>();

    /// <summary>
    /// Fills <see cref="_hover"/> with what lies under world point <paramref name="w"/>: the same
    /// things the passes above draw at this time and zoom (<c>IsShown</c>, <c>Covers</c>), topmost
    /// first, and measures the box.
    /// </summary>
    private void BuildHover(Vector2 w, double now, float zoom)
    {
        int map = _map.Index;
        _hover.Clear();
        _hoverSets.Clear();

        foreach (ZoneSet set in _zoneSets.ZoneSetDict.Values)
        {
            if (set.IsShownOn(map))
                _hoverSets.Add(set);
        }

        for (int i = _hoverSets.Count - 1; i >= 0; i--)
        {
            foreach (Glow glow in _hoverSets[i].Glows)
            {
                if (glow.IsShown(now, zoom) && glow.Covers(w.X, w.Y, zoom))
                    _hover.Add(glow.Color, glow.Label, glow.Detail, glow.Visibility.DueText(now));
            }
        }

        for (int i = _hoverSets.Count - 1; i >= 0; i--)
        {
            List<Zone> zones = _hoverSets[i].Zones;

            for (int j = zones.Count - 1; j >= 0; j--)
            {
                Zone zone = zones[j];

                if (zone.IsShown(now, zoom) && zone.Covers(w.X, w.Y))
                    _hover.Add(zone.Swatch(now), zone.Label, zone.Detail, zone.Visibility.DueText(now));
            }
        }

        for (int i = _hoverSets.Count - 1; i >= 0; i--)
        {
            foreach (GridLayer grid in _hoverSets[i].Grids)
            {
                if (grid.IsShown(zoom) && grid.TryCell(w.X, w.Y, out Point cell, out Color swatch))
                    _hover.Add(swatch, grid.Label, grid.Text.TryGetValue(cell, out string text) ? text : grid.Detail, null);
            }
        }

        _hover.LineHeight = _markerFont.MeasureString("Ag").Y;
        _hover.Width = 0f;

        foreach ((Color _, string text, bool _) in _hover.Rows)
            _hover.Width = Math.Max(_hover.Width, _markerFont.MeasureString(text).X + HOVER_SWATCH + 4);
    }

    // The ring's smallest radius on screen: below it a clock is a smudge, and the fill's
    // fade still tells the time.
    private const float RING_MIN_PX = 3f;
    private const int RING_SEGMENTS = 32;

    /// <summary>
    /// A clock in the middle of a timed zone: a dim full circle in its outline's colour and,
    /// over it, the arc from twelve o'clock clockwise to how far it is from Since to Due, in
    /// the ReadyColor it is growing toward (else its own).
    /// </summary>
    private void DrawRing(UltimaBatcher2D batcher, Zone zone, Texture2D texture, float progress, in OverlayView view)
    {
        Rectangle b = zone.BoundingRectangle;
        float r = 0.38f * Math.Min(b.Width, b.Height) * view.Zoom;
        if (r < RING_MIN_PX)
            return;

        Vector2 c = view.ToGump(b.X + b.Width / 2f, b.Y + b.Height / 2f);
        float stroke = Math.Clamp(r / 4f, 1f, 3f);
        Vector3 dim = ShaderHueTranslator.GetHueVector(0, false, 0.3f * zone.LineAlpha);
        Vector3 lit = ShaderHueTranslator.GetHueVector(0, false, zone.LineAlpha);
        float end = RING_SEGMENTS * progress;
        Texture2D toward = zone.ReadyColor.HasValue ? SolidColorTextureCache.GetTexture(zone.ReadyColor.Value) : texture;

        for (int i = 0; i < RING_SEGMENTS; i++)
            batcher.DrawLine(texture, RingPoint(c, r, i), RingPoint(c, r, i + 1), dim, stroke, 0f);

        for (int i = 0; i < end; i++)
            batcher.DrawLine(toward, RingPoint(c, r, i), RingPoint(c, r, Math.Min(i + 1, end)), lit, stroke, 0f);
    }

    // A point on the ring, `step` segments clockwise from twelve o'clock.
    private static Vector2 RingPoint(Vector2 c, float r, float step)
    {
        double a = -Math.PI / 2 + 2 * Math.PI * step / RING_SEGMENTS;
        return new Vector2(c.X + r * (float)Math.Cos(a), c.Y + r * (float)Math.Sin(a));
    }

    /// <summary>
    /// A grid layer's chunks in view, each one textured quad: thousands of cells cost what
    /// a few sprites do. Smooth layers are sampled bilinearly, so they read as a field.
    /// </summary>
    private void DrawGridLayer(UltimaBatcher2D batcher, GridLayer grid, Rectangle srcRect, in OverlayView view)
    {
        if (!grid.IsShown(view.Zoom))
            return;

        float rotation = view.Flip ? (float)(Math.PI / 4) : 0f;
        var scale = new Vector2(grid.CellW * view.Zoom, grid.CellH * view.Zoom);
        var src = new Rectangle(1, 1, GridLayer.CHUNK, GridLayer.CHUNK);
        Vector3 hue = ShaderHueTranslator.GetHueVector(0, false, grid.Alpha);
        bool sampled = false;

        foreach (Point key in grid.ChunkKeys)
        {
            Rectangle world = grid.ChunkWorld(key);
            if (!world.Intersects(srcRect))
                continue;

            if (grid.Smooth && !sampled)
            {
                batcher.SetSampler(SamplerState.LinearClamp);
                sampled = true;
            }

            Texture2D tex = grid.Chunk(Client.Game.GraphicsDevice, key);
            Vector2 at = view.ToGump(world.X, world.Y);
            batcher.Draw(tex, at, src, hue, rotation, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }

        if (sampled)
            batcher.SetSampler(null);
    }

    private const int GLOW_TEXTURE = 64;
    private const int GLOW_COLOR_STEP = 8;
    private readonly Dictionary<Color, Texture2D> _glowTextures = new Dictionary<Color, Texture2D>();

    /// <summary>
    /// The glow's soft disc in <paramref name="color"/>, held for this map only. The batcher tints
    /// by hue index, not by colour, so the colour is in the texels; it is rounded to a step of
    /// <see cref="GLOW_COLOR_STEP"/> (invisibly) so the washes of a changing <c>Sure</c> share
    /// textures instead of making one each.
    /// </summary>
    private Texture2D GlowTexture(Color color)
    {
        color = new Color(QuantiseChannel(color.R), QuantiseChannel(color.G), QuantiseChannel(color.B));

        if (_glowTextures.TryGetValue(color, out Texture2D tex) && !tex.IsDisposed)
            return tex;

        var data = new Color[GLOW_TEXTURE * GLOW_TEXTURE];
        float half = GLOW_TEXTURE / 2f;

        for (int j = 0; j < GLOW_TEXTURE; j++)
        {
            for (int i = 0; i < GLOW_TEXTURE; i++)
            {
                float dx = (i + 0.5f - half) / half, dy = (j + 0.5f - half) / half;
                data[j * GLOW_TEXTURE + i] = WorldMapOverlay.Premultiply(color, WorldMapOverlay.GlowFalloff((float)Math.Sqrt(dx * dx + dy * dy)));
            }
        }

        tex = new Texture2D(Client.Game.GraphicsDevice, GLOW_TEXTURE, GLOW_TEXTURE, false, SurfaceFormat.Color);
        tex.SetData(data);
        _glowTextures[color] = tex;
        return tex;
    }

    private static byte QuantiseChannel(byte value) => (byte)Math.Min(255, (value + GLOW_COLOR_STEP / 2) / GLOW_COLOR_STEP * GLOW_COLOR_STEP);

    private void DrawGlows(UltimaBatcher2D batcher, Rectangle srcRect, in OverlayView view)
    {
        bool sampled = false;
        int map = _map.Index;

        foreach (ZoneSet set in _zoneSets.ZoneSetDict.Values)
        {
            if (!set.IsShownOn(map))
                continue;

            foreach (Glow glow in set.Glows)
            {
                if (!glow.IsShown(view.Now, view.Zoom))
                    continue;

                float px = glow.RadiusPx(view.Zoom);
                int r = (int)Math.Ceiling(px / view.Zoom);
                if (!srcRect.Intersects(new Rectangle((int)glow.X - r, (int)glow.Y - r, 2 * r + 1, 2 * r + 1)))
                    continue;

                if (!sampled)
                {
                    batcher.SetSampler(SamplerState.LinearClamp);
                    sampled = true;
                }

                Vector2 c = view.ToGump(glow.CX, glow.CY);
                batcher.Draw
                (
                    GlowTexture(glow.Color),
                    new Vector2(c.X - px, c.Y - px),
                    new Rectangle(0, 0, GLOW_TEXTURE, GLOW_TEXTURE),
                    ShaderHueTranslator.GetHueVector(0, false, glow.AlphaNow(view.Now)),
                    0f,
                    Vector2.Zero,
                    new Vector2(2 * px / GLOW_TEXTURE),
                    SpriteEffects.None,
                    0f
                );
            }
        }

        if (sampled)
            batcher.SetSampler(null);
    }

    /// <summary>Frees what the overlays hold on the GPU: grid chunks and glow discs.</summary>
    private void ReleaseOverlays()
    {
        _zoneSets.Clear();

        foreach (Texture2D tex in _glowTextures.Values)
            tex.Dispose();

        _glowTextures.Clear();
    }

    /// <summary>
    /// A zone or marker colour: a name from the colour map, "#rrggbb", or "hue:N", a UO
    /// hue at the brightest shade of its ramp, the shade hued text takes, so a script
    /// can colour the map with the same hues it marks tiles and writes journal lines in
    /// (the ore hues). Anything else is not a colour.
    /// </summary>
    public static bool TryParseColor(string s, out Color color) => WorldMapOverlay.TryParseColor(s, _colorMap, HueColor, out color);

    /// <summary><see cref="TryParseColor"/> washed by <paramref name="sure"/>, <paramref name="fallback"/> where the text is no colour.</summary>
    private static Color ParseColor(string s, Color fallback, float? sure) => WorldMapOverlay.ParseColor(s, fallback, sure, _colorMap, HueColor);

    private static bool HueColor(ushort hue, out Color color)
    {
        color = Color.White;
        uint c = Client.Game.UO.FileManager.Hues.GetPolygoneColor(31, hue);

        if (c == 0xFF010101)
            return false;

        color = new Color((int)(c & 0xFF), (int)((c >> 8) & 0xFF), (int)((c >> 16) & 0xFF));
        return true;
    }
}
