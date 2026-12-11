using System;
using ClassicUO.Configuration;
using ClassicUO.Game.Data;

namespace ClassicUO.Game.GameObjects
{
    // Auto-open doors for In Mani Ylem: 0x06 Use Object instead of the 0x12/0x58 packet the
    // shard punishes, and the movement blocks that share its idea of a door.
    public partial class PlayerMobile
    {
        private readonly DoorClickLedger _doors = new();

        // Public so the DenyWalk packet handler can also trigger this when the player
        // bumps into a door while already facing it (no position/direction change → the
        // OnPositionChanged/OnDirectionChanged hooks below don't fire).
        //
        // Acts only on doors in the player's forward half-plane (the 3 tiles in facing
        // direction, by dx*fdx + dy*fdy > 0), the tile straight ahead first (DoorScan), and
        // looks those tiles up rather than scanning the world. Doors sideways or behind are
        // ignored — so a hard turn at a corner near a door can't re-trigger a double-click on
        // the just-passed door. A per-serial cooldown is a second defense, because the
        // client's local graphic state can lag the actual door state; a door that stays shut
        // after a click (locked) is left alone for a few seconds (DoorClickLedger). A global
        // cooldown bounds total click traffic to the shard's measured 0.3 s use-object
        // rate-limit.
        //
        // Open or closed is read from the graphic (DoorData), never IsImpassable: this
        // shard's tiledata marks open and closed doors alike impassable, so that test
        // let open doors through and the click shut them in people's faces.
        //
        // `includeOpen` lets the DenyWalk path also close an open door that's blocking
        // the direction we just tried to walk (some doors on this shard swing into the
        // corridor when open), and only one this client opened (see IsMyOpenDoor). Used
        // as a *fallback only* by DenyWalk — if the default `false` scan finds any
        // candidate in the half-plane, we don't fall back, since closing an open door
        // when the actual blocker was a mob/weight/lag is exactly the slam-shut bug.
        //
        // Returns true iff this scan handled the situation in some way:
        //   - clicked a door, OR
        //   - saw a closed candidate in the half-plane that's only rate-limited, OR
        //   - we're globally rate-limited (no use-object can fire right now).
        // Returns false only when no candidate matched in this mode — the caller may
        // then try a different mode. The movement hooks ignore the return value.
        //
        // The double-click goes through GameActions.DoubleClick (packet 0x06) because
        // the In Mani Ylem shard rejects the dedicated 0x12/0x58 Open Door packet and
        // rubberbands the player. See IN-MANI-YLEM-SERVER-PROFILE.md "Door interaction".
        //
        // Mounted, a door used rolls a fall: (100 - the average of Animal Lore,
        // Veterinary and Animal Taming) in a hundred (the 2007 server page; live
        // 2026-12-08 a tamer at an average of 85 was thrown riding through Yew with
        // no other action of his). So mounted, the movement scan clicks only the door
        // straight ahead, the one the next step goes through, never one ridden past;
        // `blocked` (DenyWalk: the server refused the step) keeps the whole
        // half-plane, since then a door is what stands in the way. That the straight-ahead
        // tile always comes first is what lets DenyWalk set the facing and let its hook scan
        // run before its own call: the restricted scan can only click the door the full one
        // would click first.
        public bool TryOpenDoors(bool includeOpen = false, bool blocked = false)
        {
            if (World.Player.IsDead || !ProfileManager.CurrentProfile.AutoOpenDoors) return false;
            if (IsHidden && !ProfileManager.CurrentProfile.AutoOpenDoorsIfHidden) return false;

            return ScanDoors(includeOpen, blocked);
        }

        // The Open Door macro: the player asked, so neither the auto-open setting nor hiding
        // holds it back (the macro used to send the 0x12/0x58 packet the shard punishes). The
        // whole forward half-plane, as for a denied step, and never shuts a door.
        internal bool OpenDoorOnRequest() => !IsDead && ScanDoors(includeOpen: false, blocked: true);

        private bool ScanDoors(bool includeOpen, bool blocked)
        {
            uint now = Time.Ticks;
            // Global gate, checked ONCE before the scan. Must not be per-door or the first
            // successful click would arm the gate and cause the following candidates of the
            // same call to early-out.
            if (_doors.IsGloballyLimited(now))
                return true;

            Span<(int Dx, int Dy)> offsets = stackalloc (int, int)[DoorScan.MAX_OFFSETS];
            int count = DoorScan.ForwardOffsets((int)(Direction & Direction.Mask), !blocked && IsMounted, offsets);

            bool sawCandidate = false;

            for (int i = 0; i < count; i++)
            {
                foreach (Item door in new DoorsOnTile(World.Map, X + offsets[i].Dx, Y + offsets[i].Dy, Z))
                {
                    bool open = DoorData.IsOpenDoor(door.Graphic);
                    if (open && (!includeOpen || !IsMyOpenDoor(door))) continue;
                    sawCandidate = true;
                    if (_doors.IsHeld(door.Serial, now)) continue;
                    ClickDoor(door.Serial, now, open);
                    return true;
                }
            }

            return sawCandidate;
        }

        private void ClickDoor(uint serial, uint now, bool closing)
        {
            GameActions.DoubleClick(World, serial);
            _doors.Clicked(serial, now, closing);
        }

        // True when this open door is one the client opened itself, so closing it is safe.
        // The door must already be known to be open; only open doors are ever owned.
        internal bool IsMyOpenDoor(Item door) => _doors.IsMine(door.Serial, Time.Ticks);

        // Called for every server update to a door already in the world.
        internal void OnDoorUpdated(Item door) => _doors.Updated(door.Serial, DoorData.IsOpenDoor(door.Graphic), Time.Ticks);

        // Block walking into a door when auto open is off to avoid spamming the server with
        // walk requests that get denied and cause the client to bounce back. Open doors are
        // blocked too because the client's notion of a door's state may not match the server's.
        // While the smooth-door (pathfinding) setting is on, closed doors are exempt since they
        // are opened as part of the approach instead.
        private bool IsBlockedByDoor(int startX, int startY, int x, int y, sbyte z)
        {
            if (TileHasDoor(x, y, z))
            {
                return true;
            }

            // A diagonal step cuts across the corner shared by two tiles, and the server
            // rejects it when either flanking tile blocks. Mirror that here so a door
            // beside the path still stops the diagonal.
            if (startX != x && startY != y)
            {
                return IsFlankingDoorBlocked(startX, y, z) || IsFlankingDoorBlocked(x, startY, z);
            }

            return false;
        }

        private bool TileHasDoor(int x, int y, sbyte z)
        {
            Profile profile = ProfileManager.CurrentProfile;

            if (!profile.BlockDoorMovement || profile.AutoOpenDoors || IsDead)
            {
                return false;
            }

            return FindDoorOnTile(x, y, z, out _);
        }

        // Auto-open only ever touches the tile the player is facing, so a door beside a
        // diagonal path is never handled there. An open door still blocks the corner the
        // server checks, so when auto-close is on, shut it right before the step so the walk
        // can go through — but only a door this client opened, and through the same rate
        // gates as auto-open (Walk runs every frame the key is held, and an ungated click
        // here toggled the door open and shut). Anyone else's open door is a wall to
        // Pathfinder, so CanWalk has already slid the diagonal to a straight step; reaching
        // here with one falls back to the block-walking option.
        private bool IsFlankingDoorBlocked(int x, int y, sbyte z)
        {
            Profile profile = ProfileManager.CurrentProfile;

            if (profile.AutoOpenDoors && !IsDead)
            {
                if (FindDoorOnTile(x, y, z, out Item door))
                {
                    if (ProfileManager.GlobalSettings.AutoCloseDoors && DoorData.IsOpenDoor(door.Graphic) && IsMyOpenDoor(door))
                    {
                        uint now = Time.Ticks;
                        if (_doors.IsGloballyLimited(now))
                            return true;
                        ClickDoor(door.Serial, now, closing: true);
                        return false;
                    }

                    return profile.BlockDoorMovement;
                }

                return false;
            }

            return TileHasDoor(x, y, z);
        }

        private bool FindDoorOnTile(int x, int y, sbyte z, out Item door)
        {
            bool smooth = ProfileManager.CurrentProfile.SmoothDoors;

            foreach (Item candidate in new DoorsOnTile(World.Map, x, y, z))
            {
                if (!smooth || DoorData.IsOpenDoor(candidate.Graphic))
                {
                    door = candidate;

                    return true;
                }
            }

            door = null;

            return false;
        }
    }
}
