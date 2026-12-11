// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;

namespace ClassicUO.Game.UI.Gumps;

/// <summary>
/// A repeating deadline on <see cref="Time.Ticks"/>, a <c>uint</c> that wraps after 49.7 days;
/// the signed difference keeps it right across the wrap. Periods must stay under 2^31 ms.
/// </summary>
internal struct PollTimer
{
    private uint _next;
    private bool _armed;

    /// <summary>True the first time and then once per <paramref name="periodMs"/>, re-arming itself.</summary>
    public bool Due(uint now, uint periodMs)
    {
        if (_armed && unchecked((int)(_next - now)) > 0)
            return false;

        _next = unchecked(now + periodMs);
        _armed = true;
        return true;
    }
}

/// <summary>
/// What a poller has already handled of a set of files on disk, by last-write time: which
/// file appeared or went, which moved since. The caller reads a file's stamp <i>before</i> it
/// parses it and hands that stamp back, so a write landing during the parse leaves the file
/// changed for the next poll instead of being swallowed.
/// </summary>
/// <remarks>
/// A file that failed to load (caught mid-write) is not accepted, so the next poll tries it
/// again; after <see cref="MAX_ATTEMPTS"/> failures on one stamp it is given up until it is
/// written again, so a file that is simply broken is not parsed every second.
/// </remarks>
internal sealed class FileStamps
{
    /// <summary>Failures on one stamp after which the file is left alone until it changes.</summary>
    public const int MAX_ATTEMPTS = 3;

    private readonly Func<string, long> _read;
    private readonly Dictionary<string, long> _done = new();
    private readonly Dictionary<string, (long Stamp, int Count)> _failures = new();
    private readonly HashSet<string> _listed = new();

    /// <param name="read">The stamp of a file; defaults to its last-write time on disk.</param>
    public FileStamps(Func<string, long> read = null) => _read = read ?? ReadFromDisk;

    /// <summary>A file's last-write time in ticks, -1 when it cannot be read.</summary>
    public static long ReadFromDisk(string path)
    {
        try
        {
            return File.GetLastWriteTimeUtc(path).Ticks;
        }
        catch
        {
            return -1;
        }
    }

    /// <summary>The stamp to take before parsing <paramref name="path"/>.</summary>
    public long Read(string path) => _read(path);

    /// <summary>Forgets everything and takes <paramref name="files"/> as the listing: before a full load.</summary>
    public void Reset(List<string> files)
    {
        _done.Clear();
        _failures.Clear();
        Relist(files);
    }

    /// <summary>
    /// Takes <paramref name="files"/> as handled as they stand now: for files that are loaded
    /// in one go, or whose change is acted on at once (a directory of icons).
    /// </summary>
    public void Snapshot(List<string> files)
    {
        Reset(files);

        foreach (string path in files)
            _done[path] = _read(path);
    }

    /// <summary>
    /// Compares <paramref name="files"/> with what was handled. Fills <paramref name="changed"/>
    /// with each file, and the stamp read for it, that is new or has moved since it was accepted.
    /// </summary>
    /// <returns>True when a file appeared or went since the last scan; the listing is then taken as scanned.</returns>
    public bool Scan(List<string> files, List<(string Path, long Stamp)> changed)
    {
        changed.Clear();

        foreach (string path in files)
        {
            long stamp = _read(path);

            if (!_done.TryGetValue(path, out long was) || was != stamp)
                changed.Add((path, stamp));
        }

        bool listingChanged = files.Count != _listed.Count;

        for (int i = 0; !listingChanged && i < files.Count; i++)
            listingChanged = !_listed.Contains(files[i]);

        if (listingChanged)
            Relist(files);

        return listingChanged;
    }

    /// <summary>The file loaded: <paramref name="stamp"/>, as read before the parse, is handled.</summary>
    public void Accept(string path, long stamp)
    {
        _done[path] = stamp;
        _failures.Remove(path);
    }

    /// <summary>The file failed to load at <paramref name="stamp"/>.</summary>
    /// <returns>True when it is given up on until it is written again; false when the next poll retries it.</returns>
    public bool Reject(string path, long stamp)
    {
        int count = _failures.TryGetValue(path, out (long Stamp, int Count) was) && was.Stamp == stamp ? was.Count + 1 : 1;
        _failures[path] = (stamp, count);

        if (count < MAX_ATTEMPTS)
            return false;

        Accept(path, stamp);
        return true;
    }

    private void Relist(List<string> files)
    {
        _listed.Clear();

        foreach (string path in files)
            _listed.Add(path);

        // A file that went is forgotten, so one that comes back under the name is new.
        List<string> gone = null;

        foreach (string path in _done.Keys)
        {
            if (!_listed.Contains(path))
                (gone ??= new List<string>()).Add(path);
        }

        if (gone == null)
            return;

        foreach (string path in gone)
        {
            _done.Remove(path);
            _failures.Remove(path);
        }
    }
}
