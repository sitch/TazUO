// SPDX-License-Identifier: BSD-2-Clause

using System;

namespace ClassicUO.Game.Managers
{
    /// <summary>
    /// Says when verdicts worked out earlier are worth redoing: when a cheap reading of what they depend
    /// on (<c>read</c>) differs from the one they were made under. The reading is taken at most every
    /// <c>scanMs</c> and a redo is held back until <c>minGapMs</c> after the last one, so a crowd that
    /// never stops moving costs no more than that gap allows. Pure, so it is unit-tested.
    /// </summary>
    internal sealed class TeleportChangeGate
    {
        private readonly uint _scanMs;
        private readonly uint _minGapMs;
        private uint _scannedAt;
        private bool _scanned;
        private ulong _accepted;

        public TeleportChangeGate(uint scanMs, uint minGapMs)
        {
            _scanMs = scanMs;
            _minGapMs = minGapMs;
        }

        /// <summary>
        /// Whether to redo now, given the tick, the tick of the last redo and the reading. A change
        /// that arrives inside the gap is not lost: it is still different when the gap is over.
        /// </summary>
        public bool Due(uint now, uint lastRedoAt, Func<ulong> read)
        {
            if (_scanned && now - _scannedAt < _scanMs)
                return false;
            _scanned = true;
            _scannedAt = now;

            return now - lastRedoAt >= _minGapMs && read() != _accepted;
        }

        /// <summary>The reading the redone verdicts stand on.</summary>
        public void Accept(ulong reading) => _accepted = reading;
    }
}
