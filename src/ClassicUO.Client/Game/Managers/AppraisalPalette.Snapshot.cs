// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Managers
{
    internal static partial class AppraisalPalette
    {
        /// <summary>
        /// Every value the palette serves, parsed from one file in one go. A reload builds
        /// a whole new snapshot and swaps the reference, so a file that fails halfway
        /// leaves the previous one serving in full instead of a mix of old and new.
        /// Anything absent from the file keeps its compiled default, so parsing "{}" gives
        /// the defaults.
        /// </summary>
        internal sealed class Snapshot
        {
            public Color[] Tiers;
            public Color Unidentified;
            public Color DurabilityPip;
            public Color GenericWand;
            public Color ContainerOutline;
            public Color[] CapacityRamp;
            public string[] RareNames;
            public int TopTierBorderBonus;
            public HashSet<ushort> RareGraphics;
            public Dictionary<string, Color> Slayers;
            public Dictionary<string, Color> Wands;
            /// <summary>The wand keys longest first, so "greater healing" beats "healing".</summary>
            public string[] WandKeysByLength;
            public Dictionary<string, Color> Kegs;
            public Color[] TreasureLevels;
            public Color TreasureUnknown;
            public Color TreasureSpent;
            public Dictionary<string, Color> TreasureFacets;
            public Dictionary<HighlightGrade, GradeStyle> Grades;
            public Color Exceptional;
            public float PulsePeriod;
            public float PulseFloor;
            public float XrayChest;
            public float XrayLooted;
            public float XrayCapacity;
            public int XrayCulledRange;
            public float ChimeGap;
            public (string Name, ushort Hue, int Tier)[] SeedColors;
            public (string Name, ushort Hue, int Tier)[] SeedColorsByLength;
            public Color PlainSeed;
            public Dictionary<string, Color> SeedOverride;
            public string[] PlantTypes;
            public string[] BonsaiCategories;
            public Dictionary<string, Color> BonusColors;
            public Dictionary<string, ushort> BonusHues;
            public RareRule[] RareRules;
            public MobileRule[] RareMobiles;
            public bool HasLandmarks;
            public LooseStyle LooseTown;
            public LooseStyle LooseHouse;
            public LooseStyle LooseWild;
            public LooseStyle LooseStealable;
            public LooseStyle SecretDoor;
            public LooseStyle SecretSwitch;
            public LooseStyle SecretWall;
            public string LooseZones;
            public Dictionary<uint, HighlightGrade> RareContainers;

            public static Snapshot Defaults() => Parse("{}");

            /// <summary>Parses palette JSON; throws <see cref="JsonException"/> when it is not JSON.</summary>
            public static Snapshot Parse(string json)
            {
                using JsonDocument doc = JsonDocument.Parse(json);
                return Parse(doc.RootElement);
            }

            /// <summary>
            /// The palette in <paramref name="root"/>. A malformed entry falls back to its
            /// default; a file that is not JSON at all throws, and the caller keeps what it had.
            /// </summary>
            public static Snapshot Parse(JsonElement root)
            {
                var s = new Snapshot();

                var tiers = new List<Color>();
                if (root.TryGetProperty("tiers", out JsonElement te) && te.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement e in te.EnumerateArray())
                    {
                        if (e.ValueKind == JsonValueKind.String && TryHex(e.GetString(), out Color c))
                            tiers.Add(c);
                    }
                }
                s.Tiers = tiers.Count == DefaultTiers.Length ? tiers.ToArray() : (Color[])DefaultTiers.Clone();

                s.Unidentified = ReadColor(root, "unidentified", DefaultUnidentified);
                s.DurabilityPip = ReadColor(root, "durabilityPip", DefaultDurabilityPip);
                s.GenericWand = ReadColor(root, "genericWand", DefaultGenericWand);
                s.ContainerOutline = ReadColor(root, "containerOutline", DefaultContainerOutline);

                var ramp = new List<Color>();
                if (root.TryGetProperty("capacityRamp", out JsonElement cr) && cr.ValueKind == JsonValueKind.Array)
                    foreach (JsonElement e in cr.EnumerateArray())
                        if (e.ValueKind == JsonValueKind.String && TryHex(e.GetString(), out Color cc)) ramp.Add(cc);
                s.CapacityRamp = ramp.Count >= 2 ? ramp.ToArray() : (Color[])DefaultCapacityRamp.Clone();

                var rnames = new List<string>();
                if (root.TryGetProperty("rareNames", out JsonElement rn) && rn.ValueKind == JsonValueKind.Array)
                    foreach (JsonElement e in rn.EnumerateArray())
                    {
                        string v = e.ValueKind == JsonValueKind.String ? e.GetString() : null;
                        if (!string.IsNullOrWhiteSpace(v)) rnames.Add(v.Trim());
                    }
                s.RareNames = rnames.Count > 0 ? rnames.ToArray() : (string[])DefaultRareNames.Clone();

                var rares = new HashSet<ushort>();
                if (root.TryGetProperty("rareGraphics", out JsonElement re) && re.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement e in re.EnumerateArray())
                    {
                        // Accept both 0x1234 strings and plain numbers, since a hand-edited
                        // list will naturally be written in hex.
                        if (TryHue(e, out ushort gv)) rares.Add(gv);
                    }
                }
                s.RareGraphics = rares.Count > 0 ? rares : new HashSet<ushort>(DefaultRareGraphics);

                s.TopTierBorderBonus = root.TryGetProperty("topTierBorderBonus", out JsonElement tb)
                                       && TryInt32(tb, out int tbv) && tbv >= 0 && tbv <= 4
                                       ? tbv : DefaultTopTierBorderBonus;

                s.Slayers = ReadMap(root, "slayers", DefaultSlayers, StringComparer.Ordinal);
                s.Wands = ReadMap(root, "wands", DefaultWands, StringComparer.OrdinalIgnoreCase);
                s.WandKeysByLength = KeysByLength(s.Wands);
                s.Kegs = ReadMap(root, "kegs", DefaultKegs, StringComparer.OrdinalIgnoreCase);

                s.TreasureLevels = (Color[])DefaultTreasureLevels.Clone();
                s.TreasureUnknown = DefaultTreasureUnknown;
                s.TreasureSpent = DefaultTreasureSpent;
                s.TreasureFacets = new(DefaultTreasureFacets, StringComparer.OrdinalIgnoreCase);
                if (root.TryGetProperty("treasureMaps", out JsonElement tm) && tm.ValueKind == JsonValueKind.Object)
                {
                    var levels = new List<Color>();
                    if (tm.TryGetProperty("levels", out JsonElement tl) && tl.ValueKind == JsonValueKind.Array)
                        foreach (JsonElement e in tl.EnumerateArray())
                            if (e.ValueKind == JsonValueKind.String && TryHex(e.GetString(), out Color lc)) levels.Add(lc);
                    if (levels.Count == DefaultTreasureLevels.Length)
                        s.TreasureLevels = levels.ToArray();
                    s.TreasureUnknown = ReadColor(tm, "unknown", DefaultTreasureUnknown);
                    s.TreasureSpent = ReadColor(tm, "completed", DefaultTreasureSpent);
                    s.TreasureFacets = ReadMap(tm, "facets", DefaultTreasureFacets, StringComparer.OrdinalIgnoreCase);
                }

                s.Grades = ReadGrades(root);
                s.Exceptional = ReadColor(root, "exceptional", DefaultExceptional);

                s.PulsePeriod = DefaultPulsePeriod;
                s.PulseFloor = DefaultPulseFloor;
                if (root.TryGetProperty("pulse", out JsonElement pe) && pe.ValueKind == JsonValueKind.Object)
                {
                    s.PulsePeriod = ReadFloat(pe, "period", DefaultPulsePeriod, 0.2f, 10f);
                    s.PulseFloor = ReadFloat(pe, "floor", DefaultPulseFloor, 0f, 1f);
                }

                s.XrayChest = DefaultXrayChest;
                s.XrayLooted = DefaultXrayLooted;
                s.XrayCapacity = DefaultXrayCapacity;
                s.XrayCulledRange = DefaultXrayCulledRange;
                if (root.TryGetProperty("xray", out JsonElement xe) && xe.ValueKind == JsonValueKind.Object)
                {
                    s.XrayChest = ReadFloat(xe, "chest", DefaultXrayChest, 0f, 1f);
                    s.XrayLooted = ReadFloat(xe, "looted", DefaultXrayLooted, 0f, 1f);
                    s.XrayCapacity = ReadFloat(xe, "capacity", DefaultXrayCapacity, 0f, 1f);
                    s.XrayCulledRange = (int)ReadFloat(xe, "culledRange", DefaultXrayCulledRange, 0f, 40f);
                }

                s.ChimeGap = ReadFloat(root, "chimeGap", DefaultChimeGap, 0f, 60f);

                var seeds = new List<(string, ushort, int)>();
                var overrides = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase);
                if (root.TryGetProperty("seedColors", out JsonElement se) && se.ValueKind == JsonValueKind.Object)
                {
                    foreach (JsonProperty p in se.EnumerateObject())
                    {
                        if (p.Value.ValueKind != JsonValueKind.Object) continue;
                        int hue = (int)ReadFloat(p.Value, "hue", -1, -1, 0xFFFF);
                        int tier = (int)ReadFloat(p.Value, "tier", 1, 1, 4);
                        if (hue < 0) continue;
                        string key = p.Name.Trim().ToLowerInvariant();
                        seeds.Add((key, (ushort)hue, tier));
                        if (TryHex(Str(p.Value, "color"), out Color oc)) overrides[key] = oc;
                    }
                }
                s.SeedColors = seeds.Count > 0 ? seeds.ToArray() : DefaultSeedColors;
                s.SeedColorsByLength = ByLength(s.SeedColors);
                s.SeedOverride = overrides;
                s.PlainSeed = ReadColor(root, "plainSeed", DefaultPlainSeed);

                s.PlantTypes = ReadStrings(root, "plantTypes", DefaultPlantTypes);
                s.BonsaiCategories = ReadStrings(root, "bonsaiCategories", DefaultBonsaiCategories);

                s.BonusColors = ReadMap(root, "bonusColors", DefaultBonusColors, StringComparer.OrdinalIgnoreCase);
                s.BonusHues = new Dictionary<string, ushort>(DefaultBonusHues, StringComparer.OrdinalIgnoreCase);
                if (root.TryGetProperty("bonusHues", out JsonElement bh) && bh.ValueKind == JsonValueKind.Object)
                    foreach (JsonProperty p in bh.EnumerateObject())
                        if (TryUInt16(p.Value, out ushort hv)) s.BonusHues[p.Name] = hv;

                s.RareRules = ReadRules(root);
                s.RareMobiles = ReadMobileRules(root);
                s.HasLandmarks = Array.Exists(s.RareRules, rule => rule.Landmark);

                s.LooseTown = DefaultLooseTown;
                s.LooseHouse = DefaultLooseHouse;
                s.LooseWild = DefaultLooseWild;
                s.LooseStealable = DefaultLooseStealable;
                s.LooseZones = DefaultLooseZones;
                if (root.TryGetProperty("loose", out JsonElement lo) && lo.ValueKind == JsonValueKind.Object)
                {
                    s.LooseTown = ReadLoose(lo, "town", DefaultLooseTown);
                    s.LooseHouse = ReadLoose(lo, "house", DefaultLooseHouse);
                    s.LooseWild = ReadLoose(lo, "wild", DefaultLooseWild);
                    s.LooseStealable = ReadLoose(lo, "stealable", DefaultLooseStealable);
                    string zones = Str(lo, "zones");
                    if (zones != null) s.LooseZones = zones.Trim();
                }

                s.SecretDoor = DefaultSecretDoor;
                s.SecretSwitch = DefaultSecretSwitch;
                s.SecretWall = DefaultSecretWall;
                if (root.TryGetProperty("secrets", out JsonElement sec) && sec.ValueKind == JsonValueKind.Object)
                {
                    s.SecretDoor = ReadLoose(sec, "door", DefaultSecretDoor);
                    s.SecretSwitch = ReadLoose(sec, "switch", DefaultSecretSwitch);
                    s.SecretWall = ReadLoose(sec, "wall", DefaultSecretWall);
                }

                s.RareContainers = new Dictionary<uint, HighlightGrade>(DefaultRareContainers);
                if (root.TryGetProperty("rareContainers", out JsonElement rc) && rc.ValueKind == JsonValueKind.Array)
                {
                    s.RareContainers.Clear();
                    foreach (JsonElement e in rc.EnumerateArray())
                    {
                        if (e.ValueKind == JsonValueKind.Object
                            && e.TryGetProperty("serial", out JsonElement sv) && TryUInt32(sv, out uint serial))
                        {
                            s.RareContainers[serial] = ParseGrade(Str(e, "grade"), HighlightGrade.Rare);
                        }
                    }
                }

                return s;
            }
        }

        // The Try* readers check the element's kind first: JsonElement's own TryGet*
        // throw on anything but a number, and a typo mid-edit must dim one entry, not
        // reject the file.
        private static bool TryInt32(JsonElement e, out int value)
        {
            value = 0;
            return e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out value);
        }

        private static bool TryUInt16(JsonElement e, out ushort value)
        {
            value = 0;
            return e.ValueKind == JsonValueKind.Number && e.TryGetUInt16(out value);
        }

        private static bool TryUInt32(JsonElement e, out uint value)
        {
            value = 0;
            return e.ValueKind == JsonValueKind.Number && e.TryGetUInt32(out value);
        }

        private static Color ReadColor(JsonElement root, string name, Color fallback) =>
            TryHex(Str(root, name), out Color c) ? c : fallback;

        private static string Str(JsonElement obj, string name) =>
            obj.TryGetProperty(name, out JsonElement e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;

        private static float ReadFloat(JsonElement obj, string name, float fallback, float min, float max)
        {
            if (obj.TryGetProperty(name, out JsonElement e) && e.ValueKind == JsonValueKind.Number
                && e.TryGetDouble(out double v) && v >= min && v <= max)
            {
                return (float)v;
            }
            return fallback;
        }

        private static string[] ReadStrings(JsonElement root, string name, string[] fallback)
        {
            var list = new List<string>();
            if (root.TryGetProperty(name, out JsonElement e) && e.ValueKind == JsonValueKind.Array)
                foreach (JsonElement v in e.EnumerateArray())
                    if (v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()))
                        list.Add(v.GetString().Trim().ToLowerInvariant());
            return list.Count > 0 ? list.ToArray() : fallback;
        }

        private static HighlightGrade ParseGrade(string s, HighlightGrade fallback) =>
            Enum.TryParse(s, true, out HighlightGrade g) && g != HighlightGrade.None ? g : fallback;

        private static Dictionary<HighlightGrade, GradeStyle> ReadGrades(JsonElement root)
        {
            var map = new Dictionary<HighlightGrade, GradeStyle>(DefaultGrades);
            if (!root.TryGetProperty("grades", out JsonElement ge) || ge.ValueKind != JsonValueKind.Object)
                return map;

            foreach (JsonProperty p in ge.EnumerateObject())
            {
                HighlightGrade g = ParseGrade(p.Name, HighlightGrade.None);
                if (g == HighlightGrade.None || p.Value.ValueKind != JsonValueKind.Object) continue;

                GradeStyle d = DefaultGrades[g];
                JsonElement v = p.Value;
                map[g] = new GradeStyle(
                    TryHex(Str(v, "color"), out Color c) ? c : d.Color,
                    ReadFloat(v, "alpha", d.Alpha, 0f, 1f),
                    (int)ReadFloat(v, "weight", d.Weight, 1, 3),
                    ReadBool(v, "label") ?? d.Label,
                    (ushort)ReadFloat(v, "labelHue", d.LabelHue, 0, 0xFFFF),
                    (ushort)ReadFloat(v, "sound", d.Sound, 0, 0xFFFF),
                    ReadFloat(v, "xray", d.Xray, 0f, 1f),
                    ReadBool(v, "pulse") ?? d.Pulse);
            }
            return map;
        }

        private static LooseStyle ReadLoose(JsonElement obj, string name, LooseStyle d)
        {
            if (!obj.TryGetProperty(name, out JsonElement e) || e.ValueKind != JsonValueKind.Object)
                return d;
            string label = e.TryGetProperty("label", out JsonElement le) && le.ValueKind == JsonValueKind.String
                ? le.GetString() : d.Label;
            return new LooseStyle(
                TryHex(Str(e, "color"), out Color c) ? c : d.Color,
                ReadFloat(e, "alpha", d.Alpha, 0f, 1f),
                ReadFloat(e, "xray", d.Xray, 0f, 1f),
                (int)ReadFloat(e, "weight", d.Weight, 1, 3),
                ReadBool(e, "pulse") ?? d.Pulse,
                string.IsNullOrWhiteSpace(label) ? null : label.Trim(),
                (ushort)ReadFloat(e, "labelHue", d.LabelHue, 0, 0xFFFF),
                (ushort)ReadFloat(e, "sound", d.Sound, 0, 0xFFFF));
        }

        private static bool? ReadBool(JsonElement obj, string name) =>
            obj.TryGetProperty(name, out JsonElement e)
            && (e.ValueKind == JsonValueKind.True || e.ValueKind == JsonValueKind.False)
                ? e.GetBoolean() : null;

        private static HashSet<ushort> ReadGraphics(JsonElement obj, string name)
        {
            if (!obj.TryGetProperty(name, out JsonElement ga) || ga.ValueKind != JsonValueKind.Array)
                return null;
            var graphics = new HashSet<ushort>();
            foreach (JsonElement g in ga.EnumerateArray())
            {
                if (TryHue(g, out ushort value)) graphics.Add(value);
            }
            return graphics;
        }

        /// <summary>A hue list: numbers, "0x" strings, and [lo, hi] pairs for ranges.</summary>
        private static HueSet ReadHues(JsonElement obj, string name)
        {
            if (!obj.TryGetProperty(name, out JsonElement ha) || ha.ValueKind != JsonValueKind.Array)
                return null;
            var set = new HueSet();
            foreach (JsonElement h in ha.EnumerateArray())
            {
                if (h.ValueKind == JsonValueKind.Array && h.GetArrayLength() == 2
                    && TryHue(h[0], out ushort lo) && TryHue(h[1], out ushort hi))
                    set.Range(lo, hi);
                else if (TryHue(h, out ushort v))
                    set.Range(v, v);
            }
            return set.Empty ? null : set;
        }

        /// <summary>A hue or a graphic: a number, or a string in hex ("0x1234" or "1234").</summary>
        private static bool TryHue(JsonElement e, out ushort hue)
        {
            hue = 0;
            if (e.ValueKind == JsonValueKind.String) return TryHexUShort(e.GetString(), out hue);
            return TryUInt16(e, out hue);
        }

        /// <summary>A rule's grade: "none" is allowed and means "not a collectible".</summary>
        private static HighlightGrade RuleGrade(JsonElement e) =>
            string.Equals(Str(e, "grade"), "none", StringComparison.OrdinalIgnoreCase)
                ? HighlightGrade.None
                : ParseGrade(Str(e, "grade"), HighlightGrade.Rare);

        private static MobileRule[] ReadMobileRules(JsonElement root)
        {
            if (!root.TryGetProperty("rareMobiles", out JsonElement re) || re.ValueKind != JsonValueKind.Array)
                return DefaultRareMobiles;

            var rules = new List<MobileRule>();
            foreach (JsonElement e in re.EnumerateArray())
            {
                if (e.ValueKind != JsonValueKind.Object) continue;
                string name = Str(e, "name");
                HashSet<ushort> bodies = ReadGraphics(e, "bodies");
                bool? hued = ReadBool(e, "hued");
                if (string.IsNullOrWhiteSpace(name) && (bodies == null || bodies.Count == 0)) continue;
                HighlightGrade g = RuleGrade(e);
                if (g == HighlightGrade.None) continue;
                rules.Add(new MobileRule(name?.Trim(), bodies, hued, g, Str(e, "label"),
                    ReadHues(e, "hues"), ReadHues(e, "exceptHues")));
            }
            return rules.ToArray();
        }

        private static RareRule[] ReadRules(JsonElement root)
        {
            if (!root.TryGetProperty("rareRules", out JsonElement re) || re.ValueKind != JsonValueKind.Array)
                return DefaultRareRules;

            var rules = new List<RareRule>();
            foreach (JsonElement e in re.EnumerateArray())
            {
                if (e.ValueKind != JsonValueKind.Object) continue;

                string name = Str(e, "name");
                HashSet<ushort> graphics = ReadGraphics(e, "graphics");
                bool? onGround = ReadBool(e, "onGround");

                if (string.IsNullOrWhiteSpace(name) && (graphics == null || graphics.Count == 0)) continue;
                rules.Add(new RareRule(name?.Trim(), graphics, onGround,
                    RuleGrade(e), Str(e, "label"), ReadBool(e, "hued"),
                    ReadHues(e, "hues"), ReadHues(e, "exceptHues"), ReadBool(e, "landmark") == true));
            }
            return rules.ToArray();
        }

        private static Dictionary<string, Color> ReadMap(
            JsonElement root, string name, Dictionary<string, Color> fallback, StringComparer cmp)
        {
            var map = new Dictionary<string, Color>(fallback, cmp);
            if (root.TryGetProperty(name, out JsonElement e) && e.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty p in e.EnumerateObject())
                {
                    if (p.Value.ValueKind == JsonValueKind.String && TryHex(p.Value.GetString(), out Color c))
                        map[p.Name] = c;
                }
            }
            return map;
        }

        private static string[] KeysByLength(Dictionary<string, Color> map)
        {
            var keys = new List<string>(map.Keys);
            keys.Sort((a, b) => b.Length.CompareTo(a.Length));
            return keys.ToArray();
        }

        private static (string Name, ushort Hue, int Tier)[] ByLength((string Name, ushort Hue, int Tier)[] colors)
        {
            var sorted = ((string Name, ushort Hue, int Tier)[])colors.Clone();
            Array.Sort(sorted, (a, b) => b.Name.Length.CompareTo(a.Name.Length));
            return sorted;
        }

        private static bool TryHexUShort(string s, out ushort value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(s)) return false;
            s = s.Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s.Substring(2);
            return ushort.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryHex(string s, out Color color)
        {
            color = Color.White;
            if (string.IsNullOrWhiteSpace(s)) return false;
            s = s.Trim().TrimStart('#');
            if (s.Length != 6) return false;
            if (!int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v)) return false;
            color = new Color((v >> 16) & 0xFF, (v >> 8) & 0xFF, v & 0xFF);
            return true;
        }
    }
}
