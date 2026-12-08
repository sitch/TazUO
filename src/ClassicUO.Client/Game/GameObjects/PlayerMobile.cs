// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Linq;
using ClassicUO.Configuration;
using ClassicUO.Game.Data;
using ClassicUO.Game.Managers;
using ClassicUO.Game.UI.Gumps;
using ClassicUO.Network;
using ClassicUO.Utility;
using ClassicUO.Utility.Logging;
using ClassicUO.Assets;
using ClassicUO.Game.UI;

namespace ClassicUO.Game.GameObjects
{
    public class PlayerMobile : Mobile
    {
        private readonly Dictionary<BuffIconType, BuffIcon> _buffIcons = new Dictionary<BuffIconType, BuffIcon>();

        public PlayerMobile(World world, uint serial) : base(world, serial)
        {
            Skills = new Skill[Client.Game.UO.FileManager.Skills.SkillsCount];

            for (int i = 0; i < Skills.Length; i++)
            {
                SkillEntry skill = Client.Game.UO.FileManager.Skills.Skills[i];
                Skills[i] = new Skill(skill.Name, skill.Index, skill.HasAction);
            }

            Walker = new WalkerManager(this);
            Pathfinder = new Pathfinder(world);

            EventSink.SkillValueChangedEvent += (s, e) =>
            {
                if (ProfileManager.CurrentProfile.DisplaySkillBarOnChange)
                {
                    SkillProgressBar.QueManager.AddSkill(world, e.Index);
                }
            };

            IsPlayer = true;
        }

        public new bool IsVisible { get; set; } = true;

        public Skill[] Skills { get; }
        public override bool InWarMode { get; set; }
        public IReadOnlyDictionary<BuffIconType, BuffIcon> BuffIcons => _buffIcons;

        public ref Ability PrimaryAbility => ref Abilities[0];
        public ref Ability SecondaryAbility => ref Abilities[1];
        public override bool IsWalking => LastStepTime > Time.Ticks - Constants.PLAYER_WALKING_DELAY;

        public uint LastGumpID { get; set; }

        internal WalkerManager Walker { get; }
        public Pathfinder Pathfinder { get; }


        public readonly Ability[] Abilities = [Ability.Invalid, Ability.Invalid];

        //private bool _lastRun, _lastMount;
        //private int _lastDir = -1, _lastDelta, _lastStepTime;


        public readonly HashSet<uint> AutoOpenedCorpses = new HashSet<uint>();
        public readonly HashSet<uint> ManualOpenedCorpses = new HashSet<uint>();

        // Offset vector indexed by (Direction & Direction.Mask). Matches the
        // Pathfinder _offsetX/Y tables.
        private static readonly int[] _doorScanOffsetX = { 0, 1, 1, 1, 0, -1, -1, -1 };
        private static readonly int[] _doorScanOffsetY = { -1, -1, 0, 1, 1, 1, 0, -1 };
        // Per-door click debounce — see TryOpenDoors.
        private const uint DOOR_REOPEN_COOLDOWN_MS = 1000;
        // Inter-click rate cap across all door serials. Matches the shard's
        // measured 0.3 s use-object cooldown so a running burst can't
        // out-pace the server's rate-limit.
        private const uint DOOR_GLOBAL_COOLDOWN_MS = 300;
        // Trim each door tick table when it grows beyond this many entries.
        private const int DOOR_CLICK_CACHE_TRIM_THRESHOLD = 32;
        private readonly Dictionary<uint, uint> _recentDoorClickTicks = new();
        private uint _lastDoorClickTicks;
        // Door ownership. The client only ever shuts a door it opened itself: a door
        // someone else opened may be locked against us, and closing it shuts them (or
        // us) out. A click on a closed door is pending until the server shows that door
        // open; seen open within the confirm window, the door is ours until it is seen
        // closed. An open arriving later is someone else's doing.
        private const uint DOOR_OPEN_CONFIRM_MS = 1000;
        // Safety net for a close we never saw (out of range, missed update). ServUO's
        // doors swing shut on their own after 20 s, so ownership past that is stale.
        private const uint DOOR_OWNED_MS = 20000;
        private readonly Dictionary<uint, uint> _pendingDoorOpens = new();
        private readonly Dictionary<uint, uint> _doorsOpenedByMe = new();
        // While set, OnDirectionChanged does not call TryOpenDoors. DenyWalk
        // uses this to assign Direction without re-entering the door scan,
        // since it calls TryOpenDoors explicitly one line later. Toggle only
        // via BeginSuppressDoorScan / EndSuppressDoorScan so the flag is
        // cleared in a finally even if the setter throws.
        private bool _suppressDoorScanOnDirectionChange;

        public short ColdResistance;
        public short DamageIncrease;
        public short DamageMax;
        public short DamageMin;
        public long DeathScreenTimer;
        public short DefenseChanceIncrease;
        public Lock DexLock;
        public ushort Dexterity;
        public short DexterityIncrease;
        public short EnergyResistance;
        public short EnhancePotions;
        public short FasterCasting;
        public short FasterCastRecovery;
        public short FireResistance;
        public byte Followers;
        public byte FollowersMax;
        public uint Gold;
        public short HitChanceIncrease;
        public short HitPointsIncrease;
        public short HitPointsRegeneration;
        public ushort Intelligence;
        public short IntelligenceIncrease;
        public Lock IntLock;
        public short LowerManaCost;
        public short LowerReagentCost;
        public ushort Luck;
        public short ManaIncrease;
        public short ManaRegeneration;
        public short MaxColdResistence;
        public short MaxDefenseChanceIncrease;
        public short MaxEnergyResistence;
        public short MaxFireResistence;
        public short MaxHitPointsIncrease;
        public short MaxManaIncrease;
        public short MaxPhysicResistence;
        public short MaxPoisonResistence;
        public short MaxStaminaIncrease;
        public short PhysicalResistance;
        public short PoisonResistance;
        public short ReflectPhysicalDamage;
        public short SpellDamageIncrease;
        public short StaminaIncrease;
        public short StaminaRegeneration;
        public short StatsCap;
        public ushort Strength;
        public short StrengthIncrease;
        public Lock StrLock;
        public short SwingSpeedIncrease;
        public uint TithingPoints;
        public ushort Weight;
        public ushort WeightMax;
        /// <summary>
        /// True while a spell is being cast.
        /// </summary>
        public bool IsCasting { get; set; }

        /// <summary>
        /// True while a spell is in recovery phase.
        /// </summary>
        public bool IsRecovering => IsCasting; //May incorporate this again later, for now just reference is casting

        public Item FindBandage(ushort graphic = 0x0E21)
        {
            Item backpack = Backpack;
            Item item = null;

            if (backpack != null)
            {
                item = backpack.FindItem(graphic);
            }

            if (item == null)
                item = FindItemByLayer(Layer.Waist)?.FindItem(graphic);

            return item;
        }

        public Item FindItemByGraphic(ushort graphic)
        {
            Item backpack = Backpack;

            if (backpack != null)
            {
                return FindItemInContainerRecursive(backpack, graphic);
            }

            return null;
        }

        public Item FindItemByCliloc(int cliloc)
        {
            Item backpack = Backpack;

            if (backpack != null)
            {
                return FindItemByClilocInContainerRecursive(backpack, cliloc);
            }

            return null;
        }

        public Item FindItemByGraphicAndHue(ushort graphic, ushort? hue)
        {
            Item backpack = Backpack;

            if (backpack != null)
            {
                return FindItemByGraphicAndHueInContainerRecursive(backpack, graphic, hue);
            }

            return null;
        }

        private Item FindItemInContainerRecursive(Item container, ushort graphic)
        {
            Item found = null;

            if (container != null)
            {
                for (LinkedObject i = container.Items; i != null; i = i.Next)
                {
                    var item = (Item)i;

                    if (item.Graphic == graphic)
                    {
                        return item;
                    }

                    if (!item.IsEmpty)
                    {
                        found = FindItemInContainerRecursive(item, graphic);

                        if (found != null && found.Graphic == graphic)
                        {
                            return found;
                        }
                    }
                }
            }

            return found;
        }

        private Item FindItemByClilocInContainerRecursive(Item container, int cliloc)
        {
            Item found = null;

            if (container != null)
            {
                for (LinkedObject i = container.Items; i != null; i = i.Next)
                {
                    var item = (Item)i;


                    if (cliloc == World.OPL.GetNameCliloc(item.Serial))
                    {
                        return item;
                    }

                    if (!item.IsEmpty)
                    {
                        found = FindItemByClilocInContainerRecursive(item, cliloc);

                        if (found != null && cliloc == World.OPL.GetNameCliloc(found.Serial))
                        {
                            return found;
                        }
                    }
                }
            }

            return found;
        }

        private Item FindItemByGraphicAndHueInContainerRecursive(Item container, ushort graphic, ushort? hue)
        {
            Item found = null;

            if (container != null)
            {
                for (LinkedObject i = container.Items; i != null; i = i.Next)
                {
                    var item = (Item)i;

                    bool graphicMatches = item.Graphic == graphic;
                    bool hueMatches = !hue.HasValue || item.Hue == hue.Value;

                    if (graphicMatches && hueMatches)
                    {
                        return item;
                    }

                    if (!item.IsEmpty)
                    {
                        found = FindItemByGraphicAndHueInContainerRecursive(item, graphic, hue);

                        if (found != null)
                        {
                            return found;
                        }
                    }
                }
            }

            return found;
        }

        public Item FindPreferredItemByCliloc(System.Span<int> clilocs)
        {
            Item item = null;

            for (int i = 0; i < clilocs.Length; i++)
            {
                item = World.Player.FindItemByCliloc(clilocs[i]);

                if (item != null)
                {
                    break;
                }
            }

            return item;
        }

        public void AddBuff(BuffIconType type, ushort graphic, uint time, string text, string title = "")
        {
            _buffIcons[type] = new BuffIcon(type, graphic, time, text, title);

            if (ProfileManager.CurrentProfile.UseImprovedBuffBar)
                UIManager.ForEach<ImprovedBuffGump>(g => g.AddBuff(new BuffIcon(type, graphic, time, text, title)));

            EventSink.InvokeOnBuffAdded(null, new BuffEventArgs(_buffIcons[type]));
        }

        public bool IsBuffIconExists(BuffIconType graphic) => _buffIcons.ContainsKey(graphic);

        public void RemoveBuff(BuffIconType graphic)
        {
            if (_buffIcons.TryGetValue(graphic, out BuffIcon ev))
            {
                EventSink.InvokeOnBuffRemoved(null, new BuffEventArgs(ev));
                _buffIcons.Remove(graphic);
            }

            if (ProfileManager.CurrentProfile.UseImprovedBuffBar)
                UIManager.ForEach<ImprovedBuffGump>(g => g.RemoveBuff(graphic));
        }

        // Weapon graphics already reported as having no ability mapping, so the notice
        // is emitted once rather than on every re-equip.
        private static readonly HashSet<ushort> _abilityGapLogged = new HashSet<ushort>();

        public void UpdateAbilities()
        {
            AbilityData.DefaultItemAbilities.Set(Abilities);

            if ((FindItemByLayer(Layer.OneHanded) ?? FindItemByLayer(Layer.TwoHanded)) is { OriginalGraphic: > 0 } weapon)
            {
                ushort animId = weapon.ItemData.AnimID;
                ushort animGraphic = 0;

                if (Client.Game.UO.FileManager.TileData.StaticData[weapon.OriginalGraphic - 1].AnimID == animId)
                {
                    animGraphic = (ushort)(weapon.OriginalGraphic - 1);
                }
                else if (Client.Game.UO.FileManager.TileData.StaticData[weapon.OriginalGraphic + 1].AnimID == animId)
                {
                    animGraphic = (ushort)(weapon.OriginalGraphic + 1);
                }

                if (AbilityData.GraphicToAbilitiesMap.TryGetValue(weapon.OriginalGraphic, out ItemAbilities abilities) || AbilityData.GraphicToAbilitiesMap.TryGetValue(animGraphic, out abilities))
                {
                    abilities.Set(Abilities);
                }
                else
                {
                    // Not a warning: plenty of things tiledata flags as weapons have no
                    // special moves at all — a fishing pole (0x0DC0) is the common case
                    // here, and re-equipping one in a fishing loop fired this every few
                    // seconds. On a pre-AOS shard weapon abilities barely apply anyway.
                    // Logged once per graphic at Trace so a genuine gap is still findable.
                    if (_abilityGapLogged.Add(weapon.OriginalGraphic))
                    {
                        Log.Trace($"No ability data for weapon graphic 0x{weapon.OriginalGraphic:X4}" +
                                  (string.IsNullOrEmpty(weapon.Name) ? "" : $" \"{weapon.Name}\""));
                    }
                }
            }

            UIManager.ForEach<CombatBookGump>(g => g.RequestUpdateContents());
            UIManager.ForEach<UseAbilityButtonGump>(g => g.RequestUpdateContents());
        }

        protected override void OnPositionChanged()
        {
            base.OnPositionChanged();

            Plugin.UpdatePlayerPosition(X, Y, Z);

            // Record movement for script recording (only if position actually changed)
            ClassicUO.LegionScripting.ScriptRecorder.Instance.UpdatePlayerPosition(X, Y, IsRunning);

            TryOpenDoors();
            TryOpenCorpses();

            EventSink.InvokeOnPositionChanged(this, new PositionChangedArgs(new Microsoft.Xna.Framework.Vector3(X, Y, Z)));
        }

        public void TryOpenCorpses()
        {
            // Early return if both auto-open settings are disabled
            if (!ProfileManager.CurrentProfile.AutoOpenCorpses && !ProfileManager.CurrentProfile.AutoOpenOwnCorpse) return;

            // Use the optimized corpse collection instead of iterating all items
            Item[] corpses = World.GetCorpseSnapshot();

            foreach (Item item in corpses)
            {
                if (!item.IsDestroyed && item.Distance <= ProfileManager.CurrentProfile.AutoOpenCorpseRange && !AutoOpenedCorpses.Contains(item.Serial))
                {
                    // Don't reopen corpses the player has already opened when the per-server option is on.
                    if (ProfileManager.ServerSettings is { DoNotReopenCorpses: true }
                        && CorpseManager.IsCorpseOpened(item.Serial))
                        continue;

                    // Check if this is the player's own corpse
                    bool isOwnCorpse = !string.IsNullOrEmpty(item.Name) &&
                                       !string.IsNullOrEmpty(Name) &&
                                       item.Name.Equals($"the remains of {Name}", System.StringComparison.OrdinalIgnoreCase);

                    // Open if it's own corpse and AutoOpenOwnCorpse is enabled, or if AutoOpenCorpses is enabled
                    bool shouldOpen = (isOwnCorpse && ProfileManager.CurrentProfile.AutoOpenOwnCorpse) ||
                                      ProfileManager.CurrentProfile.AutoOpenCorpses;

                    if (shouldOpen)
                    {
                        // Check targeting and hidden restrictions only for auto open corpses (not own corpse)
                        if (!isOwnCorpse || !ProfileManager.CurrentProfile.AutoOpenOwnCorpse)
                        {
                            if ((ProfileManager.CurrentProfile.CorpseOpenOptions == 1 || ProfileManager.CurrentProfile.CorpseOpenOptions == 3) && World.TargetManager.IsTargeting)
                            {
                                continue;
                            }

                            if ((ProfileManager.CurrentProfile.CorpseOpenOptions == 2 || ProfileManager.CurrentProfile.CorpseOpenOptions == 3) && IsHidden)
                            {
                                continue;
                            }
                        }

                        AutoOpenedCorpses.Add(item.Serial);
                        GameActions.QueueOpenCorpse(item.Serial, isOwnCorpse);
                    }
                }
            }
        }

        protected override void OnDirectionChanged()
        {
            base.OnDirectionChanged();
            if (_suppressDoorScanOnDirectionChange) return;
            TryOpenDoors();
        }

        internal void BeginSuppressDoorScan() => _suppressDoorScanOnDirectionChange = true;
        internal void EndSuppressDoorScan() => _suppressDoorScanOnDirectionChange = false;

        // Public so the DenyWalk packet handler can also trigger this when the player
        // bumps into a door while already facing it (no position/direction change → the
        // OnPositionChanged/OnDirectionChanged hooks below don't fire).
        //
        // Acts only on doors in the player's forward half-plane (the 3 tiles in facing
        // direction, by dx*fdx + dy*fdy > 0). Doors sideways or behind are ignored — so
        // a hard turn at a corner near a door can't re-trigger a double-click on the
        // just-passed door. A per-serial cooldown is a second defense, because the
        // client's local graphic state can lag the actual door state. A global cooldown
        // bounds total click traffic to the shard's measured 0.3 s use-object rate-limit.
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
        // half-plane, since then a door is what stands in the way.
        public bool TryOpenDoors(bool includeOpen = false, bool blocked = false)
        {
            if (World.Player.IsDead || !ProfileManager.CurrentProfile.AutoOpenDoors) return false;
            if (IsHidden && !ProfileManager.CurrentProfile.AutoOpenDoorsIfHidden) return false;

            uint now = Time.Ticks;
            // Global gate, checked ONCE before the loop. Must not be per-item or the
            // first successful click would arm the gate and cause subsequent items in
            // the same call to early-out non-deterministically (dict iteration order).
            if (_lastDoorClickTicks != 0 && now - _lastDoorClickTicks < DOOR_GLOBAL_COOLDOWN_MS)
                return true;

            int px = X, py = Y, pz = Z;
            int dirIdx = (int)(Direction & Direction.Mask);
            int fdx = _doorScanOffsetX[dirIdx];
            int fdy = _doorScanOffsetY[dirIdx];

            bool sawCandidate = false;
            foreach (Item s in World.Items.Values)
            {
                if (!s.ItemData.IsDoor) continue;
                bool open = DoorData.IsOpenDoor(s.Graphic);
                if (open && (!includeOpen || !IsMyOpenDoor(s))) continue;
                if (s.Z + 15 < pz || s.Z - 15 > pz) continue;
                int dx = s.X - px;
                int dy = s.Y - py;
                if (dx < -1 || dx > 1 || dy < -1 || dy > 1) continue;
                if (dx == 0 && dy == 0) continue; // skip player's own tile
                // Forward half-plane: door must be in front of (or fore-side of) the
                // player relative to facing. dot product > 0 ⇒ 3 of 8 surrounding tiles
                // qualify for cardinal/diagonal facing alike.
                if (dx * fdx + dy * fdy <= 0) continue;
                if (!blocked && IsMounted && (dx != fdx || dy != fdy)) continue;
                sawCandidate = true;
                if (_recentDoorClickTicks.TryGetValue(s.Serial, out uint last) &&
                    now - last < DOOR_REOPEN_COOLDOWN_MS)
                    continue;
                ClickDoor(s.Serial, now, open);
                return true;
            }
            return sawCandidate;
        }

        private void ClickDoor(uint serial, uint now, bool closing)
        {
            GameActions.DoubleClick(World, serial);
            _recentDoorClickTicks[serial] = now;
            _lastDoorClickTicks = now;
            if (closing)
                _doorsOpenedByMe.Remove(serial);
            else
                _pendingDoorOpens[serial] = now;
            TrimDoorClickCache(now);
        }

        // True when this open door is one the client opened itself, so closing it is
        // safe: whoever could open it can open it again.
        internal bool IsMyOpenDoor(Item door)
        {
            return DoorData.IsOpenDoor(door.Graphic)
                && _doorsOpenedByMe.TryGetValue(door.Serial, out uint opened)
                && Time.Ticks - opened < DOOR_OWNED_MS;
        }

        // Called for every server update to a door already in the world. Opening or
        // closing changes the graphic (and position), so this sees each state change.
        internal void OnDoorUpdated(Item door)
        {
            uint serial = door.Serial;

            if (!DoorData.IsOpenDoor(door.Graphic))
            {
                _doorsOpenedByMe.Remove(serial);
                return;
            }

            if (_pendingDoorOpens.Remove(serial, out uint clicked)
                && Time.Ticks - clicked <= DOOR_OPEN_CONFIRM_MS)
            {
                _doorsOpenedByMe[serial] = Time.Ticks;
            }
        }

        private void TrimDoorClickCache(uint now)
        {
            TrimStale(_pendingDoorOpens, now, DOOR_OPEN_CONFIRM_MS);
            TrimStale(_doorsOpenedByMe, now, DOOR_OWNED_MS);
            TrimStale(_recentDoorClickTicks, now, DOOR_REOPEN_COOLDOWN_MS);
        }

        private static void TrimStale(Dictionary<uint, uint> ticks, uint now, uint maxAge)
        {
            if (ticks.Count < DOOR_CLICK_CACHE_TRIM_THRESHOLD) return;
            List<uint> stale = null;
            foreach (var kv in ticks)
            {
                if (now - kv.Value >= maxAge)
                    (stale ??= new List<uint>()).Add(kv.Key);
            }
            if (stale == null) return;
            foreach (uint serial in stale) ticks.Remove(serial);
        }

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
                    if (ProfileManager.GlobalSettings.AutoCloseDoors && IsMyOpenDoor(door))
                    {
                        uint now = Time.Ticks;
                        if (_lastDoorClickTicks != 0 && now - _lastDoorClickTicks < DOOR_GLOBAL_COOLDOWN_MS)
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

        // Walk the tile's linked list instead of scanning every item in the world.
        private bool FindDoorOnTile(int x, int y, sbyte z, out Item door)
        {
            Profile profile = ProfileManager.CurrentProfile;
            door = null;

            GameObject obj = World.Map.GetTile(x, y, false);

            while (obj?.TPrevious != null)
            {
                obj = obj.TPrevious;
            }

            for (; obj != null; obj = obj.TNext)
            {
                if (obj is Item d && d.ItemData.IsDoor && d.Z - 15 <= z && d.Z + 15 >= z
                    && (!profile.SmoothDoors || DoorData.IsOpenDoor(d.Graphic)))
                {
                    door = d;
                    return true;
                }
            }

            return false;
        }

        public override void Destroy()
        {
            if (IsDestroyed)
            {
                return;
            }

            DeathScreenTimer = 0;

            Log.Warn("PlayerMobile disposed!");
            base.Destroy();
        }

        public void CloseBank()
        {
            Item bank = FindItemByLayer(Layer.Bank);

            if (bank != null && bank.Opened)
            {
                if (!bank.IsEmpty)
                {
                    var first = (Item)bank.Items;

                    while (first != null)
                    {
                        var next = (Item)first.Next;

                        World.RemoveItem(first, true);

                        first = next;
                    }

                    bank.Items = null;
                }

                UIManager.ForEach<ContainerGump>(g=> g.Dispose(), bank.Serial);
                UIManager.ForEach<GridContainer>(g=> g.Dispose(), bank.Serial);

                bank.Opened = false;
            }
        }

        public void CloseRangedGumps()
        {
            for (int i = 0; i < UIManager.Gumps.Count; i++)
            {
                if (UIManager.Gumps.Count > i)
                    continue;

                IGui gump = UIManager.Gumps.ElementAt(i);
                //}
                //foreach (Gump gump in UIManager.Gumps)
                //{
                switch (gump)
                {
                    case ModernPaperdoll _:
                    case PaperDollGump _:
                    case MapGump _:
                    case SpellbookGump _:

                        if (World.Get(gump.LocalSerial) == null)
                        {
                            gump.Dispose();
                        }

                        break;

                    case TradingGump _:
                    case ShopGump _:

                        Entity ent = World.Get(gump.LocalSerial);
                        int distance = int.MaxValue;

                        if (ent != null)
                        {
                            if (SerialHelper.IsItem(ent.Serial))
                            {
                                Entity top = World.Get(((Item)ent).RootContainer);

                                if (top != null)
                                {
                                    distance = top.Distance;
                                }
                            }
                            else
                            {
                                distance = ent.Distance;
                            }
                        }

                        if (distance > Constants.MIN_VIEW_RANGE)
                        {
                            gump.Dispose();
                        }

                        break;

                    case ContainerGump _:
                        distance = int.MaxValue;

                        ent = World.Get(gump.LocalSerial);

                        if (ent != null)
                        {
                            if (SerialHelper.IsItem(ent.Serial))
                            {
                                Entity top = World.Get(((Item)ent).RootContainer);

                                if (top != null)
                                {
                                    distance = top.Distance;
                                }
                            }
                            else
                            {
                                distance = ent.Distance;
                            }
                        }

                        if (distance > Constants.MAX_CONTAINER_OPENED_ON_GROUND_RANGE)
                        {
                            gump.Dispose();
                        }

                        break;
                    #region GridContainer
                    case GridContainer _:
                        distance = int.MaxValue;

                        ent = World.Get(gump.LocalSerial);

                        if (ent != null)
                        {
                            if (SerialHelper.IsItem(ent.Serial))
                            {
                                Entity top = World.Get(((Item)ent).RootContainer);

                                if (top != null)
                                {
                                    distance = top.Distance;
                                }
                            }
                            else
                            {
                                distance = ent.Distance;
                            }
                        }

                        if (distance > Constants.MAX_CONTAINER_OPENED_ON_GROUND_RANGE)
                        {
                            gump.Dispose();
                        }

                        break;
                        #endregion
                }
            }
        }


        //public override void Update()
        //{
        //    base.Update();

        //    //const int TIME_TURN_TO_LASTTARGET = 2000;

        //    //if (TargetManager.LastAttack != 0 &&
        //    //    InWarMode &&
        //    //    Walker.LastStepRequestTime + TIME_TURN_TO_LASTTARGET < Time.Ticks)
        //    //{
        //    //    Mobile enemy = World.Mobiles.Get(TargetManager.LastAttack);

        //    //    if (enemy != null && enemy.Distance <= 1)
        //    //    {
        //    //        Direction pdir = DirectionHelper.GetDirectionAB(World.Player.X,
        //    //                                                        World.Player.Y,
        //    //                                                        enemy.X,
        //    //                                                        enemy.Y);

        //    //        if (Direction != pdir)
        //    //            Walk(pdir, false);
        //    //    }
        //    //}
        //}

        // ############# DO NOT DELETE IT! #############
        //protected override bool NoIterateAnimIndex()
        //{
        //    return false;
        //}
        // #############################################

        public bool Walk(Direction direction, bool run)
        {
            if (!ProfileManager.CurrentProfile.AutoAvoidObstacules
                || Pathfinder.AutoWalking)
            {
                return WalkNotAvoid(direction, run);
            }
            else
            {
                if (Walker.WalkingFailed || Walker.LastStepRequestTime > Time.Ticks || Walker.StepsCount >= Constants.MAX_STEP_COUNT || Client.Game.UO.Version >= ClientVersion.CV_60142 && IsParalyzed || SpeedMode == CharacterSpeedType.CantWalkOrRun)
                {
                    return false;
                }

                run |= ProfileManager.CurrentProfile.AlwaysRun;

                if (SpeedMode >= CharacterSpeedType.CantRun || Stamina <= 1 && !IsDead || IsHidden && !IsDead && ProfileManager.CurrentProfile.AlwaysRunUnlessHidden)
                {
                    run = false;
                }

                int x = X;
                int y = Y;
                sbyte z = Z;
                Direction oldDirection = Direction;

                bool emptyStack = Steps.Count == 0;

                if (!emptyStack)
                {
                    ref Step walkStep = ref Steps.Back();
                    x = walkStep.X;
                    y = walkStep.Y;
                    z = walkStep.Z;
                    oldDirection = (Direction)walkStep.Direction;
                }

                int startX = x;
                int startY = y;
                sbyte startZ = z;
                sbyte oldZ = z;
                ushort walkTime = ProfileManager.ServerSettings.TurnDelay;


                if (IsCardinalDirection(direction))
                {
                    if (IsObstacle(direction, x, y, z))
                    {
                        Direction newDir = TryToAvoid(direction, x, y, z);

                        if (!IsObstacle(newDir, x, y, z))
                        {
                            direction = newDir;
                            World.Player.ClearSteps();

                            World.Player.SetInWorldTile((ushort)x, (ushort)y, z);
                        }
                        else
                        {
                            return false;
                        }
                    }
                }

                if ((oldDirection & Direction.Mask) == (direction & Direction.Mask))
                {


                    Direction newDir = direction;
                    int newX = x;
                    int newY = y;
                    sbyte newZ = z;

                    if (!Pathfinder.CanWalk(ref newDir, ref newX, ref newY, ref newZ))
                    {
                        return false;
                    }

                    if ((direction & Direction.Mask) != newDir)
                    {
                        direction = newDir;
                    }
                    else
                    {
                        direction = newDir;
                        x = newX;
                        y = newY;
                        z = newZ;

                        walkTime = (ushort)MovementSpeed.TimeToCompleteMovement(run, IsMounted || SpeedMode == CharacterSpeedType.FastUnmount || SpeedMode == CharacterSpeedType.FastUnmountAndCantRun || IsFlying);
                    }
                }
                else
                {
                    Direction newDir = direction;
                    int newX = x;
                    int newY = y;
                    sbyte newZ = z;

                    if (!Pathfinder.CanWalk(ref newDir, ref newX, ref newY, ref newZ))
                    {
                        if ((oldDirection & Direction.Mask) == newDir)
                        {
                            return false;
                        }
                    }

                    if ((oldDirection & Direction.Mask) == newDir)
                    {
                        x = newX;
                        y = newY;
                        z = newZ;

                        walkTime = (ushort)MovementSpeed.TimeToCompleteMovement(run, IsMounted || SpeedMode == CharacterSpeedType.FastUnmount || SpeedMode == CharacterSpeedType.FastUnmountAndCantRun || IsFlying);
                    }

                    direction = newDir;
                }

                if (IsBlockedByDoor(startX, startY, x, y, z) && (x != startX || y != startY || z != startZ))
                {
                    return false;
                }

                CloseBank();

                if (emptyStack)
                {
                    if (!IsWalking)
                    {
                        SetAnimation(0xFF);
                    }

                    LastStepTime = Time.Ticks;
                }
                if (Walker.StepsCount == -1)
                {
                    Walker.StepsCount = 1;
                }


                int item = Walker.StepsCount;

                ref StepInfo step = ref Walker.StepInfos[item];
                step.Sequence = Walker.WalkSequence;
                step.Accepted = false;
                step.Running = run;
                step.OldDirection = (byte)(oldDirection & Direction.Mask);
                step.Direction = (byte)direction;
                step.Timer = Time.Ticks;
                step.X = (ushort)x;
                step.Y = (ushort)y;
                step.Z = z;
                step.NoRotation = step.OldDirection == (byte)direction && oldZ - z >= 11;

                Walker.StepsCount++;

                Steps.AddToBack
                (
                    new Step
                    {
                        X = x,
                        Y = y,
                        Z = z,
                        Direction = (byte)direction,
                        Run = run
                    }
                );

                AsyncNetClient.Socket.Send_WalkRequest(direction, Walker.WalkSequence, run, Walker.FastWalkStack.GetValue());

                if (Walker.WalkSequence == 0xFF)
                {
                    Walker.WalkSequence = 1;
                }
                else
                {
                    Walker.WalkSequence++;
                }

                Walker.UnacceptedPacketsCount++;

                AddToTile();

                int nowDelta = 0;

                Walker.LastStepRequestTime = Time.Ticks + walkTime - nowDelta;
                GetGroupForAnimation(this, 0, true);

                return true;
            }

        }

        bool IsCardinalDirection(Direction direction) => direction == Direction.North || direction == Direction.South ||
                   direction == Direction.East || direction == Direction.West;

        bool IsObstacle(Direction direction, int x, int y, sbyte z)
        {
            // Use local copies to avoid modifying the caller's x,y values
            int testX = x;
            int testY = y;
            return !Pathfinder.CanWalk(ref direction, ref testX, ref testY, ref z);
        }

        Direction TryToAvoid(Direction direction, int x, int y, sbyte z)
        {
            switch (direction)
            {
                case Direction.North:
                    return IsObstacle(Direction.East, x, y, z) ? Direction.West : Direction.East;
                case Direction.South:
                    return IsObstacle(Direction.East, x, y, z) ? Direction.West : Direction.East;
                case Direction.East:
                    return IsObstacle(Direction.North, x, y, z) ? Direction.South : Direction.North;
                case Direction.West:
                    return IsObstacle(Direction.North, x, y, z) ? Direction.South : Direction.North;
                default:
                    return direction;
            }
        }

        public bool WalkNotAvoid(Direction direction, bool run)
        {
            if (Walker.WalkingFailed || Walker.LastStepRequestTime > Time.Ticks || Walker.StepsCount >= Constants.MAX_STEP_COUNT || Client.Game.UO.Version >= ClientVersion.CV_60142 && IsParalyzed || SpeedMode == CharacterSpeedType.CantWalkOrRun)
            {
                return false;
            }

            run |= ProfileManager.CurrentProfile.AlwaysRun;

            if (SpeedMode >= CharacterSpeedType.CantRun || Stamina <= 1 && !IsDead || IsHidden && !IsDead && ProfileManager.CurrentProfile.AlwaysRunUnlessHidden)
            {
                run = false;
            }

            int x = X;
            int y = Y;
            sbyte z = Z;
            Direction oldDirection = Direction;

            bool emptyStack = Steps.Count == 0;

            if (!emptyStack)
            {
                ref Step walkStep = ref Steps.Back();
                x = walkStep.X;
                y = walkStep.Y;
                z = walkStep.Z;
                oldDirection = (Direction)walkStep.Direction;
            }

            int startX = x;
            int startY = y;
            sbyte startZ = z;
            sbyte oldZ = z;
            ushort walkTime = ProfileManager.ServerSettings.TurnDelay;

            if ((oldDirection & Direction.Mask) == (direction & Direction.Mask))
            {
                Direction newDir = direction;
                int newX = x;
                int newY = y;
                sbyte newZ = z;

                if (!Pathfinder.CanWalk(ref newDir, ref newX, ref newY, ref newZ))
                {
                    return false;
                }

                if ((direction & Direction.Mask) != newDir)
                {
                    direction = newDir;
                }
                else
                {
                    direction = newDir;
                    x = newX;
                    y = newY;
                    z = newZ;

                    walkTime = (ushort)MovementSpeed.TimeToCompleteMovement(run, IsMounted || SpeedMode == CharacterSpeedType.FastUnmount || SpeedMode == CharacterSpeedType.FastUnmountAndCantRun || IsFlying);
                }
            }
            else
            {
                Direction newDir = direction;
                int newX = x;
                int newY = y;
                sbyte newZ = z;

                if (!Pathfinder.CanWalk(ref newDir, ref newX, ref newY, ref newZ))
                {
                    if ((oldDirection & Direction.Mask) == newDir)
                    {
                        return false;
                    }
                }

                if ((oldDirection & Direction.Mask) == newDir)
                {
                    x = newX;
                    y = newY;
                    z = newZ;

                    walkTime = (ushort)MovementSpeed.TimeToCompleteMovement(run, IsMounted || SpeedMode == CharacterSpeedType.FastUnmount || SpeedMode == CharacterSpeedType.FastUnmountAndCantRun || IsFlying);
                }

                direction = newDir;
            }

            if (IsBlockedByDoor(startX, startY, x, y, z) && (x != startX || y != startY || z != startZ))
            {
                return false;
            }

            CloseBank();

            if (emptyStack)
            {
                if (!IsWalking)
                {
                    SetAnimation(0xFF);
                }

                LastStepTime = Time.Ticks;
            }

            ref StepInfo step = ref Walker.StepInfos[Walker.StepsCount];
            step.Sequence = Walker.WalkSequence;
            step.Accepted = false;
            step.Running = run;
            step.OldDirection = (byte)(oldDirection & Direction.Mask);
            step.Direction = (byte)direction;
            step.Timer = Time.Ticks;
            step.X = (ushort)x;
            step.Y = (ushort)y;
            step.Z = z;
            step.NoRotation = step.OldDirection == (byte)direction && oldZ - z >= 11;

            Walker.StepsCount++;

            Steps.AddToBack
            (
                new Step
                {
                    X = x,
                    Y = y,
                    Z = z,
                    Direction = (byte)direction,
                    Run = run
                }
            );


            AsyncNetClient.Socket.Send_WalkRequest(direction, Walker.WalkSequence, run, Walker.FastWalkStack.GetValue());


            if (Walker.WalkSequence == 0xFF)
            {
                Walker.WalkSequence = 1;
            }
            else
            {
                Walker.WalkSequence++;
            }

            Walker.UnacceptedPacketsCount++;

            AddToTile();

            int nowDelta = 0;

            //if (_lastDir == (int) direction && _lastMount == IsMounted && _lastRun == run)
            //{
            //    nowDelta = (int) (Time.Ticks - _lastStepTime - walkTime + _lastDelta);

            //    if (Math.Abs(nowDelta) > 70)
            //        nowDelta = 0;
            //    _lastDelta = nowDelta;
            //}
            //else
            //    _lastDelta = 0;

            //_lastStepTime = (int) Time.Ticks;
            //_lastRun = run;
            //_lastMount = IsMounted;
            //_lastDir = (int) direction;


            Walker.LastStepRequestTime = Time.Ticks + walkTime - nowDelta;
            GetGroupForAnimation(this, 0, true);

            return true;
        }

        public Item[] GetEquippedItems()
        {
            List<Item> items = new();

            for (LinkedObject i = Items; i != null; i = i.Next)
            {
                var it = (Item) i;

                if (!it.IsDestroyed)
                {
                    items.Add(it);
                }
            }

            return items.ToArray();
        }
    }
}
