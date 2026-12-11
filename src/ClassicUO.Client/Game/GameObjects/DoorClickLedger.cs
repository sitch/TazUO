using System.Collections.Generic;

namespace ClassicUO.Game.GameObjects
{
    /// <summary>
    /// What the player's auto-open remembers of the doors it clicked: when, whether the door
    /// then opened, and which open doors are the client's own to shut. Pure bookkeeping on
    /// ticks the caller passes in; main thread only.
    /// </summary>
    /// <remarks>
    /// The client only ever shuts a door it opened itself: a door someone else opened may be
    /// locked against us, and closing it shuts them (or us) out. A click on a closed door is
    /// pending until the server shows that door open; seen open within
    /// <see cref="OPEN_CONFIRM_MS"/>, the door is ours until it is seen closed. An open
    /// arriving later is someone else's doing.
    /// </remarks>
    internal sealed class DoorClickLedger
    {
        /// <summary>Per-door click debounce (ms); the client's idea of a door can lag the server's</summary>
        public const uint REOPEN_COOLDOWN_MS = 1000;

        /// <summary>
        /// Inter-click rate cap across all doors (ms). Matches the shard's measured 0.3 s
        /// use-object cooldown so a running burst can't out-pace the server's rate limit.
        /// </summary>
        public const uint GLOBAL_COOLDOWN_MS = 300;

        /// <summary>How long after a click on a closed door the server may take to show it open (ms)</summary>
        public const uint OPEN_CONFIRM_MS = 1000;

        /// <summary>
        /// How long a closed door that did not open after a click is left alone (ms). The usual
        /// reason is a lock, and a click on a locked door answers "locked" and opens nothing, so
        /// facing one re-clicked it every <see cref="REOPEN_COOLDOWN_MS"/> for as long as the
        /// player stood there. Five seconds cuts that to a fifth, and still tries again soon after
        /// a key has been used or the click was only dropped.
        /// </summary>
        public const uint UNOPENED_BACKOFF_MS = 5000;

        /// <summary>
        /// Safety net for a close we never saw (out of range, missed update). ServUO's doors swing
        /// shut on their own after 20 s, so ownership past that is stale.
        /// </summary>
        public const uint OWNED_MS = 20000;

        /// <summary>Each table is trimmed of stale entries once it holds this many</summary>
        private const int TRIM_THRESHOLD = 32;

        private readonly Dictionary<uint, uint> _recentClicks = new();
        private readonly Dictionary<uint, uint> _pendingOpens = new();
        private readonly Dictionary<uint, uint> _openedByMe = new();
        private uint _lastClick;

        /// <summary>Whether a click went out too recently for another, whichever door it was for</summary>
        public bool IsGloballyLimited(uint now) => _lastClick != 0 && now - _lastClick < GLOBAL_COOLDOWN_MS;

        /// <summary>
        /// Whether <paramref name="serial"/> is not to be clicked now: clicked a moment ago, or
        /// clicked shut and still closed after the server had time to open it.
        /// </summary>
        public bool IsHeld(uint serial, uint now)
        {
            if (_recentClicks.TryGetValue(serial, out uint last) && now - last < REOPEN_COOLDOWN_MS)
                return true;

            return _pendingOpens.TryGetValue(serial, out uint clicked)
                && now - clicked is >= OPEN_CONFIRM_MS and < UNOPENED_BACKOFF_MS;
        }

        /// <summary>
        /// Records a click. A click on an open door closes it, so the door is no longer ours;
        /// one on a closed door waits to be seen open.
        /// </summary>
        public void Clicked(uint serial, uint now, bool closing)
        {
            _recentClicks[serial] = now;
            _lastClick = now;

            if (closing)
                _openedByMe.Remove(serial);
            else
                _pendingOpens[serial] = now;

            Trim(now);
        }

        /// <summary>
        /// The server changed a door already in the world. Opening or closing changes the graphic,
        /// so this sees each state change.
        /// </summary>
        public void Updated(uint serial, bool isOpen, uint now)
        {
            if (!isOpen)
            {
                _openedByMe.Remove(serial);

                return;
            }

            if (_pendingOpens.Remove(serial, out uint clicked) && now - clicked <= OPEN_CONFIRM_MS)
                _openedByMe[serial] = now;
        }

        /// <summary>
        /// Whether the client opened this door, so shutting it is safe: whoever could open it can
        /// open it again. Only doors seen open are entered, so the caller needs no graphic check
        /// unless it holds a door it has not established as open.
        /// </summary>
        public bool IsMine(uint serial, uint now) => _openedByMe.TryGetValue(serial, out uint opened) && now - opened < OWNED_MS;

        private void Trim(uint now)
        {
            TrimStale(_pendingOpens, now, UNOPENED_BACKOFF_MS);
            TrimStale(_openedByMe, now, OWNED_MS);
            TrimStale(_recentClicks, now, REOPEN_COOLDOWN_MS);
        }

        private static void TrimStale(Dictionary<uint, uint> ticks, uint now, uint maxAge)
        {
            if (ticks.Count < TRIM_THRESHOLD)
                return;

            List<uint> stale = null;

            foreach (KeyValuePair<uint, uint> entry in ticks)
            {
                if (now - entry.Value >= maxAge)
                    (stale ??= new List<uint>()).Add(entry.Key);
            }

            if (stale == null)
                return;

            foreach (uint serial in stale)
                ticks.Remove(serial);
        }
    }
}
