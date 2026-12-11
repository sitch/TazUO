using System.Collections.Generic;
using System.Threading;
using ClassicUO.Game.Data;

namespace ClassicUO.Game.Managers
{
    /// <summary>An item taken off the player's hands, and the layer to put it back on</summary>
    internal readonly record struct Armament(uint Serial, Layer Layer);

    /// <summary>Where the auto-unequip's hold on the player's armaments stands</summary>
    internal enum RearmPhase
    {
        /// <summary>Nothing is off</summary>
        Idle,

        /// <summary>Armaments are off; neither a cast to wait for nor a re-arm is queued yet</summary>
        Disarmed,

        /// <summary>Armaments are off until the spell cast for them is over</summary>
        WaitingForCast,

        /// <summary>The re-arm is queued behind the actions; the hold ends when it has run</summary>
        Rearming,
    }

    /// <summary>
    /// A queued re-arm: one action per armament, and how many have yet to run or be dropped
    /// from the queue. Items are completed from the main thread, polled from the consumer's.
    /// </summary>
    internal sealed class Rearm
    {
        private int _remaining;

        public Rearm(int count) => _remaining = count;

        public List<ObjectActionQueueItem> Items { get; } = new();

        /// <summary>How many of <see cref="Items"/> have not yet run</summary>
        public int Remaining => Volatile.Read(ref _remaining);

        /// <summary>One item ran, or was dropped from the queue</summary>
        public void ItemDone() => Interlocked.Decrement(ref _remaining);

        /// <summary>Keeps the queued items from running</summary>
        public void Cancel()
        {
            foreach (ObjectActionQueueItem item in Items)
                item.SetCanceled();
        }
    }

    /// <summary>
    /// The armaments the auto-unequip has taken off and not yet put back, and which stage of
    /// the take-off, wait and re-arm they are in. Mutated by the consumer task only;
    /// <see cref="IsHolding"/> is the one member the main thread reads.
    /// </summary>
    internal sealed class RearmHold
    {
        private readonly List<Armament> _held = new();
        private Rearm _rearm;
        private volatile RearmPhase _phase;

        public RearmPhase Phase => _phase;

        /// <summary>
        /// True while armaments are off and not yet back. A cast made now is intercepted even with
        /// empty hands, so it can cancel a queued re-arm instead of being disturbed by it.
        /// </summary>
        public bool IsHolding => _phase != RearmPhase.Idle;

        public IReadOnlyList<Armament> Held => _held;

        /// <summary>The queued re-arm, while <see cref="Phase"/> is <see cref="RearmPhase.Rearming"/></summary>
        public Rearm Rearm => _rearm;

        /// <summary>Takes <paramref name="arms"/> into the hold, those not held already</summary>
        public void Disarm(IEnumerable<Armament> arms)
        {
            foreach (Armament arm in arms)
                if (!_held.Exists(held => held.Serial == arm.Serial))
                    _held.Add(arm);

            if (_held.Count > 0 && _phase == RearmPhase.Idle)
                _phase = RearmPhase.Disarmed;
        }

        /// <summary>A re-arm queued for an earlier cast would run before newer actions and disturb them</summary>
        public void CancelRearm()
        {
            if (_rearm == null)
                return;

            _rearm.Cancel();
            _rearm = null;

            if (_phase == RearmPhase.Rearming)
                _phase = RearmPhase.Disarmed;
        }

        /// <summary>The armaments stay off until a cast, queued for them, is over</summary>
        public void AwaitCast()
        {
            if (_held.Count > 0)
                _phase = RearmPhase.WaitingForCast;
        }

        /// <summary>The re-arm for the held armaments has been queued</summary>
        public void BeginRearm(Rearm rearm)
        {
            _rearm = rearm;
            _phase = RearmPhase.Rearming;
        }

        /// <summary>Whether the queued re-arm has run (or been dropped) to the last item</summary>
        public bool IsRearmDone => _rearm != null && _rearm.Remaining <= 0;

        /// <summary>
        /// Forgets the hold: the armaments are back in hand, or there is no player to hand them to.
        /// </summary>
        public void Release()
        {
            _held.Clear();
            _rearm = null;
            _phase = RearmPhase.Idle;
        }

        /// <summary>
        /// Gives the hold up after a fault: the queued re-arm is dropped and the hold released.
        /// </summary>
        /// <returns>What was held, for the caller to queue a fresh re-arm of</returns>
        public Armament[] Abort()
        {
            CancelRearm();
            Armament[] held = _held.ToArray();
            Release();

            return held;
        }
    }
}
