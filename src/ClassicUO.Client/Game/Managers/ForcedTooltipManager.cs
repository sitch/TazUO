using System.Collections.Generic;
using ClassicUO.Configuration;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Utility.Logging;

namespace ClassicUO.Game.Managers
{
    internal static class ForcedTooltipManager
    {
        //This class is intended to help generate tooltips for servers before tooltips existed,
        //or for modern-tooltip clients on shards that send rich item properties only via the
        //single-click label channel (gated by the MergeSingleClickIntoTooltip profile flag).

        private static readonly Dictionary<uint, long> _requestedSingleClick = new();
        private static readonly HashSet<MessageType> _ignoredTypesLogged = new();
        private const long DELAY = 500;
        private const uint UPDATE_DELAY = 1500;

        private static bool ForceMerge => ProfileManager.CurrentProfile?.MergeSingleClickIntoTooltip == true;

        public static void RequestName(World world, uint serial)
        {
            bool force = ForceMerge;

            if (world.ClientFeatures.TooltipsEnabled && !force) return;

            if (_requestedSingleClick.TryGetValue(serial, out long timeRequested))
                if (Time.Ticks < timeRequested)
                    return;

            // The rev-greater-than-ticks guard was designed for the old-client path where
            // ForcedTooltipManager writes its own revision as `Time.Ticks + UPDATE_DELAY`.
            // Real server OPL revisions (from 0xD6 MegaCliloc) are arbitrary uint values
            // and almost always exceed Time.Ticks, which would suppress every request.
            // The 500ms _requestedSingleClick throttle above already rate-limits this path.
            if (!force && world.OPL.TryGetRevision(serial, out uint revision) && revision > Time.Ticks) return;

            _requestedSingleClick[serial] = Time.Ticks + DELAY;
            GameActions.SingleClick(world, serial);
        }

        /// <summary>
        /// Forgets the single-click request made for <paramref name="serial"/>, which left the world.
        /// </summary>
        public static void Forget(uint serial) => _requestedSingleClick.Remove(serial);

        /// <summary>Forgets every pending single-click request, as the world is cleared.</summary>
        public static void ForgetAll() => _requestedSingleClick.Clear();

        /// <summary>
        /// Whether the object text just received is the answer to a single-click this manager sent,
        /// and so was taken as the entity's name or a label line instead of being shown.
        /// With the merger on, only <see cref="MessageType.Label"/> text can be that answer.
        /// </summary>
        /// <param name="type">The message type the text arrived with</param>
        /// <returns>True when the text was consumed, false when it should flow on as ordinary text</returns>
        public static bool IsObjectTextRequested(World world, Entity parent, string text, ushort hue, MessageType type)
        {
            if (parent == null || (world.ClientFeatures.TooltipsEnabled && !ForceMerge)) return false;

            if (!_requestedSingleClick.TryGetValue(parent.Serial, out long windowEnd)) return false;

            if (Time.Ticks > windowEnd)
            {
                _requestedSingleClick.Remove(parent.Serial);
                return false;
            }

            // RunUO answers a single-click with LabelTo (an item's name and every property
            // line: "[Exceptional]", "(locked down)", a house sign's "This house is...",
            // a container's "(N items, M stones)"), typed Label; shard code that answers
            // with PrivateOverheadMessage types it as it likes, Regular most often, and which
            // this shard does is unmeasured. So the merger takes Label and Regular and turns
            // away the speech that is never an answer (emote, whisper, yell, spell, system,
            // guild). Each type is logged once: a Regular answer seen live says whether the
            // window can be Label alone. Stock old-client servers are not known to type
            // theirs, so only the merger is strict.
            if (ForceMerge && type != MessageType.Label)
            {
                bool regular = type == MessageType.Regular;
                if (_ignoredTypesLogged.Add(type))
                    Log.Info(regular
                        ? $"Label window: Regular text from {parent.Serial:X8} taken as a single-click answer: \"{text}\""
                        : $"Label window: {type} text from {parent.Serial:X8} is not a single-click answer: \"{text}\"");

                if (!regular)
                    return false;
            }

            // Action feedback ("You are unable to pick this lock", "The lock quickly yields
            // to your skill.") arrives addressed to the targeted item's serial and lands
            // inside the single-click window, which a chest whose glow is still undecided
            // keeps open on every frame. Real item properties are noun phrases or
            // "Key: value" lines. Returning false here lets the message flow to the journal
            // normally (no swallow) and skips OPL.AddLabel (no tooltip pollution).
            if (LooksLikePlayerDirected(text) || IsLockYieldMessage(text)) return false;

            // "cannot be picked by normal means" is not a property of the chest either:
            // record it as a puzzle position (so the in-world glow flips magenta) and let
            // the player, and a script waiting on the pick, hear it.
            if (PickedChestRegistry.IsPuzzleLockFailMessage(text))
            {
                PickedChestRegistry.RecordPuzzle(parent.X, parent.Y, world.MapIndex);
                return false;
            }

            // In Mani Ylem mod: every line of the answer, the bare name included, tells
            // the locked-down check that the shard answered and what it said.
            LockedDownLabels.OnLabel(parent.Serial, text);

            bool hasPrior = world.OPL.TryGetNameAndData(parent.Serial, out string name, out _);

            if (hasPrior && !string.IsNullOrEmpty(name))
            {
                // We have a server-supplied name. The incoming text is either:
                //   1. The bare name (server echoing back our single-click) — ignore.
                //   2. "Name: [Property/Property/...]" — strip the prefix, store as LabelData.
                //   3. Some other annotation — store as-is.
                if (name == text) return true;

                string labelText = text;
                string prefix = name + ": ";
                if (labelText.StartsWith(prefix))
                    labelText = labelText.Substring(prefix.Length).TrimStart();

                world.OPL.AddLabel(parent.Serial, labelText);
            }
            else
            {
                // No prior OPL entry — use the label text as the Name. Matches the original
                // ForcedTooltipManager behavior for pre-OPL shards.
                //
                // Guard: on this shard a single single-click triggers a *burst* of label
                // packets, and the first to arrive isn't always the real name. If it
                // looks like property text (e.g. "(15 items, 51 stones)", "[Exceptional]"),
                // don't promote it to OPL.Name — wait for a real name (either a later
                // label or the subsequent 0xD6 MegaCliloc rebroadcast).
                if (LooksLikePropertyText(text)) return true;
                world.OPL.Add(parent.Serial, Time.Ticks + UPDATE_DELAY, text, string.Empty, 0);
            }
            return true;
        }

        /// <summary>
        /// Takes <paramref name="candidate"/> as the entity's name when it has none and the text
        /// is not a property line. On this shard a single-click's reply burst can land a property
        /// line ("(15 items, 51 stones)") first, and the first-empty-wins rule would otherwise
        /// lock that string in as the name for the session.
        /// </summary>
        public static void AdoptName(Entity entity, string candidate)
        {
            if (string.IsNullOrEmpty(entity.Name) && !string.IsNullOrEmpty(candidate) && !LooksLikePropertyText(candidate))
                entity.Name = candidate;
        }

        // Heuristic: action-feedback sentences begin "You ..." (skill fails, cooldowns,
        // range/LOS checks, etc.). Item property labels are noun phrases or Key: value
        // lines and never start with this token.
        private static bool LooksLikePlayerDirected(string text)
        {
            return !string.IsNullOrEmpty(text)
                && text.StartsWith("You ", System.StringComparison.OrdinalIgnoreCase);
        }

        // Cliloc 502076, the answer to a pick that opened the lock. The shard addresses it to
        // the chest; swallowed, a chest picked open looked like one that was never locked.
        internal static bool IsLockYieldMessage(string text)
        {
            return !string.IsNullOrEmpty(text)
                && text.StartsWith("The lock quickly yields", System.StringComparison.OrdinalIgnoreCase);
        }

        // True for strings that are clearly property/tooltip text rather than an item's
        // actual name. Used to keep these out of the entity Name / OPL.Name slots,
        // which would otherwise cause the gump title / overhead label / hover tooltip
        // to render the property line as if it were the name (e.g. a container titled
        // "(15 items, 51 stones)" instead of "wooden chest"). Patterns observed on
        // this shard:
        //   - "(N items, M stones)" — container content summary.
        //   - "[Exceptional/Massive]", "[Unidentified]", "[Lizardman Slaughter]" —
        //     bracket-delimited quality / property summaries.
        //   - "You ..." — player-directed action feedback.
        internal static bool LooksLikePropertyText(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            char c0 = text[0];
            if (c0 == '(' || c0 == '[') return true;
            return LooksLikePlayerDirected(text);
        }
    }
}
