using System;
using System.Collections.Generic;
using System.Threading;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers.SpellVisualRange;
using ClassicUO.Game.Managers.Structs;
using ClassicUO.Utility.Logging;

namespace ClassicUO.Game.Managers;

// The hold on the armaments taken off for a cast or a potion: when the re-arm may be queued,
// and the recovery after a fault.
public sealed partial class AutoUnequipActionManager
{
    #region Re-arm hold

    // Equipping anything while a spell is being cast disturbs it on RunUO-style servers
    // (Spell.OnCasterEquiping), so the re-arm cannot be queued straight behind the cast: it has to
    // wait until the cast is over. "Over" is the spell's target cursor having opened and closed, a
    // failure message, or, for a spell with no cursor, its cast time plus the margin below.

    /// <summary>How often the consumer looks at a cast it is holding the armaments for (ms)</summary>
    private const int REARM_POLL_MS = 50;

    /// <summary>
    ///     How long past a spell's own cast time, with no target cursor seen, it is taken to be over (ms).
    ///     Covers the round trip and a late server tick; shorter re-arms into a cast still running.
    /// </summary>
    private const uint NO_CURSOR_MARGIN_MS = 1500;

    /// <summary>
    ///     The same wait for a spell whose cast time is unknown (ms). Longer than any known cast: shards
    ///     delay Recall, Gate Travel and the summons by many seconds (7-8 s on In Mani Ylem).
    /// </summary>
    private const uint NO_CURSOR_UNKNOWN_MS = 12000;

    /// <summary>How long a queued cast may sit unsent before the hold gives up on it (ms)</summary>
    private const uint UNSENT_CAST_TIMEOUT_MS = 15000;

    /// <summary>The armaments taken off and not yet put back</summary>
    private readonly RearmHold _hold = new();

    private int _castsQueued;      // casts handed to the action queue and not yet sent
    private uint _holdStartTick;   // when the last batch was queued
    private uint _castSentTick;    // main thread: when the last held cast went out
    private uint _noCursorWaitMs;  // main thread: how long that cast may go without a cursor
    private uint _cursorsAtCast;   // main thread: TargetManager.ServerCursorCount at that moment

    #endregion

    /// <summary>
    ///     An iteration of the consumer failed. Whatever it held is queued back onto the player, the
    ///     hold is released and the consumer carries on. Actions of the failed batch that were not
    ///     yet queued are lost.
    /// </summary>
    private void RecoverFromFault(Exception fault)
    {
        Log.Error($"Auto-Unequip action consumer faulted, re-arming and carrying on: {fault}");

        Armament[] held = _hold.Abort();
        if (held.Length == 0)
            return;

        try
        {
            EnqueueReEquip(held);
        }
        catch (Exception ex)
        {
            Log.Error($"Auto-Unequip could not queue the re-arm after a fault: {ex}");
        }
    }

    /// <summary>
    ///     Main thread, right after a held cast's packet went out: the cast is over when a target
    ///     cursor newer than this has closed, or a failure newer than this was reported.
    /// </summary>
    private void OnHeldCastSent(int spellIndex)
    {
        _castSentTick = Time.Ticks;

        // The spell's own cast time, which the shard timings mod calibrates: a flat wait re-armed
        // four seconds into this shard's seven-second Recall and disturbed it.
        _noCursorWaitMs = SpellVisualRangeManager.Instance.SpellRangeCache.TryGetValue(spellIndex, out SpellRangeInfo info) && info.CastTime > 0
            ? (uint)(info.CastTime * 1000) + NO_CURSOR_MARGIN_MS
            : NO_CURSOR_UNKNOWN_MS;
        _cursorsAtCast = _world?.TargetManager?.ServerCursorCount ?? 0;

        if (Interlocked.Decrement(ref _castsQueued) < 0)
            Interlocked.Exchange(ref _castsQueued, 0);
    }

    /// <summary>
    ///     Main thread. Whether the cast the armaments are off for is over, so equipping can no longer disturb it.
    /// </summary>
    /// <returns>True when over, false while casting or targeting, null when the player is gone</returns>
    private bool? IsHeldCastOver()
    {
        if (!IsPlayerBackpackAvailable)
            return null;

        if (Volatile.Read(ref _castsQueued) > 0)
        {
            // Still waiting its turn in the action queue. If the queue was cleared it never will run.
            if (Time.Ticks - _holdStartTick < UNSENT_CAST_TIMEOUT_MS)
                return false;

            Interlocked.Exchange(ref _castsQueued, 0);
            return true;
        }

        // No mana, no reagents, disturbed, fizzled...
        if (SpellVisualRangeManager.Instance.LastCastFailedTick > _castSentTick)
            return true;

        // The cursor is counted rather than watched, because an auto-target can answer it within the
        // packet handler and it is never seen open.
        TargetManager targets = _world.TargetManager;
        if (targets.ServerCursorCount != _cursorsAtCast)
            return !targets.IsTargeting;

        return Time.Ticks - _castSentTick > _noCursorWaitMs;
    }

    /// <summary>
    ///     Consumer poll while armaments are off: queue the re-arm once the cast is over, and let
    ///     go of the hold once the re-arm has run.
    /// </summary>
    private void ReEquipWhenCastIsOver()
    {
        if (_hold.Phase == RearmPhase.Rearming)
        {
            if (_hold.IsRearmDone)
                _hold.Release();
            return;
        }

        bool? over = MainThreadQueue.BubblingInvokeOnMainThread(IsHeldCastOver, _cTokenSource.Token);
        if (over == null)
            _hold.Release();
        else if (over.Value)
            _hold.BeginRearm(EnqueueReEquip(_hold.Held));
    }

    /// <summary>
    ///     Enqueues the given armaments for re-equipment
    /// </summary>
    /// <param name="arms">The armaments to re-equip</param>
    /// <returns>The queued re-arm, for the hold to wait on</returns>
    private Rearm EnqueueReEquip(IReadOnlyCollection<Armament> arms)
    {
        var rearm = new Rearm(arms.Count);

        foreach (Armament arm in arms)
        {
            var queued = new ObjectActionQueueItem(() =>
            {
                Item item = _world?.Items?.Get(arm.Serial);
                Item backpackItem = _world?.Player?.Backpack;

                if (item != null && backpackItem != null && item.Container == backpackItem.Serial)
                    MoveRequest.EquipItem(arm.Serial, arm.Layer)?.Execute();
            }, _ => rearm.ItemDone());

            rearm.Items.Add(queued);
            ObjectActionQueue.Instance.Enqueue(queued, ActionPriority.EquipItem);
        }

        return rearm;
    }
}
