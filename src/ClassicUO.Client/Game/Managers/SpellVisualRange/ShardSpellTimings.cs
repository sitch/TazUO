using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using ClassicUO.Configuration;
using ClassicUO.Utility.Logging;

namespace ClassicUO.Game.Managers.SpellVisualRange
{
    internal static class ShardSpellTimings
    {
        // The cast bar starts when the server echoes the power words, so it wants the server's own
        // cast delay: pre-AOS 0.5 s + 0.25 s per circle, which words -> target cursor matches to
        // the hundredth here (cast_timer_check.py).
        private const double FALLBACK_CIRCLE1_CAST_SEC = 0.5;
        private const double CAST_INCREMENT_PER_CIRCLE_SEC = 0.25;
        private const double FALLBACK_RECOVERY_SEC = 0.7;

        // server_calibrate.py times the cast request -> target cursor, which is the cast delay
        // plus one round trip (0.107-0.131 s across the eight circles' averages). The bar never
        // sees that round trip, so it comes off every calibrated sample.
        private const double CALIBRATION_ROUND_TRIP_SEC = 0.12;

        // Summons, Recall and Gate Travel take a flat 6 s longer than the circle's delay on this
        // shard (pre-AOS RunUO does it for summons). Measured from the journal, power words to
        // "(summoned)" / the rune cursor: elementals ~8 s against 2.25 s for an ordinary circle 8,
        // Recall 7 s every time against 1.25 s, Gate Travel 8 s against 2.0 s. Mark is ordinary.
        // None of these are in the calibration (summons open no cursor, travel needs a rune), so
        // they always fall back; without this the cast bar finished ~6 s before the spell did.
        private const double LONG_CAST_EXTRA_SEC = 6.0;

        // Recall, Blade Spirits, Summon Creature, Gate Travel, Energy Vortex, Air Elemental,
        // Summon Daemon, Earth / Fire / Water Elemental.
        private static readonly HashSet<int> LongCastSpellIds = new() { 32, 33, 40, 52, 58, 60, 61, 62, 63, 64 };

        /// <summary>
        /// Sets the shard's cast and recovery times as an overlay on each Magery spell
        /// (<see cref="SpellRangeInfo.ShardCastTime"/>): every reader of CastTime and RecoveryTime sees
        /// them, while the player's own values, the only ones saved, are left as they were.
        /// </summary>
        public static void LoadAndApply(Dictionary<int, SpellRangeInfo> cache)
        {
            foreach (SpellRangeInfo entry in cache.Values)
            {
                entry.ShardCastTime = null;
                entry.ShardRecoveryTime = null;
            }

            if (ProfileManager.CurrentProfile?.UseShardSpellTimings != true)
                return;

            string path = Path.Combine(CUOEnviroment.ExecutablePath ?? string.Empty, "Data", "Client", "in_mani_ylem_server_profile.json");
            if (!File.Exists(path))
                return;

            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
                JsonElement root = doc.RootElement;

                string shard = TryGetString(root, "shard") ?? "unknown shard";
                string calibratedAt = TryGetString(root, "calibrated_at") ?? "unknown date";

                Dictionary<string, (double? avg, int samples)> castBySpell = new(StringComparer.Ordinal);
                Dictionary<string, double?> recoveryBySpell = new(StringComparer.Ordinal);
                Dictionary<int, double?> recoveryByCircle = new();

                if (root.TryGetProperty("spell_cast", out JsonElement castEl) &&
                    castEl.TryGetProperty("by_spell", out JsonElement castBy))
                {
                    foreach (JsonProperty p in castBy.EnumerateObject())
                    {
                        double? avg = TryGetDouble(p.Value, "avg");
                        int samples = TryGetInt(p.Value, "samples") ?? 0;
                        castBySpell[NormName(p.Name)] = (avg, samples);
                    }
                }

                if (root.TryGetProperty("spell_recovery", out JsonElement recEl))
                {
                    if (recEl.TryGetProperty("by_spell", out JsonElement recBy))
                    {
                        foreach (JsonProperty p in recBy.EnumerateObject())
                            recoveryBySpell[NormName(p.Name)] = TryGetDouble(p.Value, "min_stable_pause_sec");
                    }

                    if (recEl.TryGetProperty("by_circle", out JsonElement recCircleEl))
                    {
                        foreach (JsonProperty p in recCircleEl.EnumerateObject())
                        {
                            if (TryParseCircleKey(p.Name, out int circle))
                                recoveryByCircle[circle] = TryGetDouble(p.Value, "max_recovery_sec");
                        }
                    }
                }

                int overrideCount = 0;
                int extrapolatedCount = 0;

                foreach (SpellRangeInfo entry in cache.Values)
                {
                    if (entry.School != "Magery")
                        continue;

                    int circle = MageryCircleFromId(entry.ID);
                    if (circle < 1 || circle > 8)
                        continue;

                    string key = NormName(entry.Name);

                    if (castBySpell.TryGetValue(key, out (double? avg, int samples) sample) && sample.samples > 0 && sample.avg.HasValue)
                    {
                        entry.ShardCastTime = Math.Max(0.0, sample.avg.Value - CALIBRATION_ROUND_TRIP_SEC);
                    }
                    else
                    {
                        entry.ShardCastTime = FALLBACK_CIRCLE1_CAST_SEC + CAST_INCREMENT_PER_CIRCLE_SEC * (circle - 1)
                            + (LongCastSpellIds.Contains(entry.ID) ? LONG_CAST_EXTRA_SEC : 0.0);
                        extrapolatedCount++;
                    }

                    if (recoveryBySpell.TryGetValue(key, out double? spellMin) && spellMin.HasValue)
                        entry.ShardRecoveryTime = spellMin.Value;
                    else if (recoveryByCircle.TryGetValue(circle, out double? circMax) && circMax.HasValue)
                        entry.ShardRecoveryTime = circMax.Value;
                    else
                        entry.ShardRecoveryTime = FALLBACK_RECOVERY_SEC;

                    overrideCount++;
                }

                Log.Info($"[ShardTimings] Loaded {shard} profile (calibrated {calibratedAt}), overlaid CastTime/RecoveryTime on {overrideCount} Magery spells ({extrapolatedCount} extrapolated).");
            }
            catch (Exception ex)
            {
                Log.Error($"[ShardTimings] Failed to apply shard profile: {ex}");
            }
        }

        private static string NormName(string s) => (s ?? string.Empty).Replace(" ", string.Empty).ToLowerInvariant();

        private static int MageryCircleFromId(int id) => id >= 1 && id <= 64 ? ((id - 1) / 8) + 1 : -1;

        private static bool TryParseCircleKey(string name, out int circle)
        {
            circle = 0;
            const string prefix = "circle_";
            return name != null && name.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(name.Substring(prefix.Length), out circle);
        }

        private static string TryGetString(JsonElement el, string prop) =>
            el.TryGetProperty(prop, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        private static double? TryGetDouble(JsonElement el, string prop) =>
            el.TryGetProperty(prop, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

        private static int? TryGetInt(JsonElement el, string prop) =>
            el.TryGetProperty(prop, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;
    }
}
