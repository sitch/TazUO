// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using ClassicUO.Utility;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Managers
{
    /// <summary>
    /// Every color the item appraisal uses, loaded from
    ///   Data/Client/appraisal_palette.json
    /// and hot-reloaded whenever that file changes on disk.
    ///
    /// Why this exists: tuning a palette by editing C# means rebuild + reinstall +
    /// restart for every single color tweak, which is a terrible loop for something
    /// judged entirely by eye. With the palette external, edits land on the next frame
    /// and the client keeps running. Same auto-reload pattern PickedChestRegistry uses
    /// for its CSVs — mtime checked at most once every RELOAD_INTERVAL_SEC, cheap enough
    /// to call from a render predicate.
    ///
    /// The tracked file in the uo repo is the reference for every knob; the client only
    /// reads it. Anything absent from the file keeps its compiled default.
    ///
    /// Missing or malformed entries fall back to the compiled defaults rather than
    /// throwing — a typo mid-edit should dim one swatch, not crash the client or leave
    /// the UI colorless. A file that cannot be read at all leaves the last good palette
    /// in force: a reload parses into a <see cref="Snapshot"/> and swaps it in whole.
    /// </summary>
    internal static partial class AppraisalPalette
    {
        private const double RELOAD_INTERVAL_SEC = 2.0;

        private static DateTime _lastCheck = DateTime.MinValue;
        private static DateTime _lastMtime = DateTime.MinValue;
        private static bool _loaded;

        private static string PalettePath =>
            Path.Combine(CUOEnviroment.ExecutablePath, "Data", "Client", "appraisal_palette.json");

        // ── Compiled defaults ────────────────────────────────────────────────────────
        // Tier is ordinal and owns the outer border. Because wand type now lives on its
        // own element (the left bar), tiers no longer have to share hue space with the
        // 13 wand colors — so they can go back to five genuinely distinct, vivid hues
        // in the loot-rarity order players already know.
        // Destiny / Destiny 2 rarity ramp: Basic / Uncommon / Rare / Legendary / Exotic.
        //
        // Destiny's shipped values are, in order:
        //   #C3BCB4  #366F42  #5076A3  #522F65  #CEAE33
        // Those are designed as BACKGROUND FILLS behind an item icon, where a deep,
        // desaturated tone reads as premium. As a 1px outline on a dark slot they fail:
        // Uncommon lands at luminance 96 and Legendary at 58, giving only 74 and 71
        // contrast against the backdrop — effectively invisible.
        //
        // So HUE and SATURATION are Destiny's exactly; only VALUE is lifted, and only on
        // the two that needed it, until each clears a luminance floor of ~128. Basic and
        // Exotic are already bright enough and are used verbatim. The result keeps
        // Destiny's colour identity while surviving the change of medium.
        //
        // To use the shipped values instead, paste the row above into appraisal_palette.json
        // — it hot-reloads, no restart.
        private static readonly Color[] DefaultTiers =
        {
            new Color(0xC3, 0xBC, 0xB4),   // Basic     — Destiny verbatim
            new Color(0x49, 0x95, 0x59),   // Uncommon  — hue/sat kept, value 0.44 -> 0.59
            new Color(0x5B, 0x87, 0xBA),   // Rare      — hue/sat kept, value 0.64 -> 0.73
            new Color(0xB5, 0x68, 0xDF),   // Legendary — hue/sat kept, value 0.40 -> 0.88
            // Exotic lifted off Destiny's verbatim #CEAE33, which sits at hue 47.6 —
            // right on the orange/gold boundary — and whose low value (0.81) let it read
            // as muddy orange. Now hue 52.3, value 0.94: clearly yellow-gold.
            // Saturation is deliberately not pushed further; past ~hue 55 it starts
            // reading as lemon rather than gold, and it closes on the bone-white T1
            // (110 apart here, 100 by hue 55).
            new Color(0xF0, 0xDC, 0x55),   // Exotic    — yellow gold
        };

        private static readonly Dictionary<string, Color> DefaultSlayers = new()
        {
            ["Undead"] = new Color(0xB0, 0xD8, 0xFF),
            ["Repond"] = new Color(0xE8, 0x5C, 0xA8),
            ["Reptilian"] = new Color(0x4F, 0xC4, 0x6A),
            ["Demonic"] = new Color(0xF0, 0x50, 0x3C),
            ["Arachnid"] = new Color(0x9B, 0x4F, 0xE8),
            ["Elemental"] = new Color(0x2E, 0xD0, 0xC4),
        };

        // Keyed by the charge-type token (without the trailing " charges").
        private static readonly Dictionary<string, Color> DefaultWands = new()
        {
            ["identification"] = new Color(0x18, 0xF2, 0xF2),
            ["greater healing"] = new Color(0x2A, 0xE8, 0x5A),
            ["healing"] = new Color(0x8C, 0xF0, 0xB0),
            ["mana drain"] = new Color(0x7B, 0x4D, 0xF2),
            ["lightning"] = new Color(0x2E, 0x7B, 0xFF),
            ["fireball"] = new Color(0xFF, 0x7A, 0x1A),
            ["harm"] = new Color(0x8C, 0x14, 0x20),
            ["magic arrow"] = new Color(0xFF, 0xE0, 0x3A),
            ["poison"] = new Color(0x86, 0xE0, 0x1E),
            ["lesser poison"] = new Color(0xB4, 0xE8, 0x6A),
            ["greater poison"] = new Color(0x4E, 0x94, 0x10),
            ["deadly poison"] = new Color(0x2E, 0x64, 0x08),
            ["clumsiness"] = new Color(0xC0, 0x60, 0xD0),
            ["feeblemind"] = new Color(0x4F, 0xA8, 0x9E),
            ["weakness"] = new Color(0x7A, 0x6E, 0x96),
            ["curse"] = new Color(0x9B, 0x4F, 0xC4),
            ["teleport"] = new Color(0x40, 0xC4, 0xFF),
            ["invisibility"] = new Color(0xB3, 0x9D, 0xFF),
            ["night sight"] = new Color(0x8F, 0xD8, 0xFF),
            ["spell reflection"] = new Color(0xFF, 0x57, 0xD9),
            ["curing"] = new Color(0x2F, 0xBF, 0xA0),
            ["restoration"] = new Color(0xB7, 0xF5, 0xC9),
            ["paralyzation"] = new Color(0x5C, 0x6B, 0xFF),
            ["bless"] = new Color(0xFF, 0xF0, 0xC0),
            ["strength"] = new Color(0xE0, 0xA0, 0x30),
            ["agility"] = new Color(0xD0, 0xC0, 0x40),
            ["cunning"] = new Color(0xC0, 0xB0, 0x60),
            ["protection"] = new Color(0x7F, 0xA8, 0xD0),
        };

        // Neutral mid grey. It had to move off white once T1 took that slot — an
        // unidentified item and a common one are very different things and must not
        // share a color. Grey reads as "unknown" and, being the only fully desaturated
        // entry besides bone white, is separated from it by luminance (138 vs 220).
        private static readonly Color DefaultUnidentified = new Color(0x90, 0x90, 0x90);
        private static readonly Color DefaultDurabilityPip = new Color(0x96, 0xA5, 0xB4);
        private static readonly Color DefaultGenericWand = new Color(0x9C, 0x7B, 0xE0);

        // Neutral edge for the universal container outline. Only the HUE is taken from
        // here — opacity is computed per container from how full it is, so this wants to
        // be something quiet that reads at low alpha against both grass and stone.
        private static readonly Color DefaultContainerOutline = new Color(0x8E, 0xA6, 0xC0);

        // Capacity ramp: colour of a container's FILLED portion, keyed to its weight on
        // a log scale up to 100000 stones. Cool green (light) through amber to deep red
        // (very heavy) — the standard "load" reading, and deliberately not any of the
        // rarity hues, since this is a different kind of claim about a different object.
        private static readonly Color[] DefaultCapacityRamp =
        {
            new Color(0x6E, 0xC8, 0x8A),   // light
            new Color(0xC8, 0xD4, 0x64),
            new Color(0xE8, 0xB4, 0x4A),
            new Color(0xE0, 0x7A, 0x38),
            new Color(0xC8, 0x3A, 0x38),   // very heavy
        };

        // Extra border thickness granted to the top tier (Vanquishing / Invulnerability),
        // so it carries visual weight and not only a colour. Exposed in the JSON because
        // it is a taste call that wants trying at 0, 1 and 2 without a rebuild each time.
        private const int DefaultTopTierBorderBonus = 1;

        // Shard-custom rares that REUSE ordinary art, so the graphic cannot identify them
        // and only the name can. Marijuana is drawn with the Nightshade graphic (0x0F88),
        // shared with 144 ordinary reagents in this player's own data; a Water Bong uses
        // the generic bottle art. Matched as a case-insensitive substring of the OPL name.
        private static readonly string[] DefaultRareNames =
        {
            "water bong",
            "handrolled joint",
            "marijuana",
            "crystal ball",
        };

        // Rares are identified by GRAPHIC, not by text: nothing in a rare's tooltip says
        // "rare" — that status is player/collector knowledge, so it has to be a list.
        //
        // WHOLE FAMILIES are listed, not just the graphic seen in the player's chest.
        // Lighting a candle or candelabra swaps its graphic to a lit variant (and lit
        // items have several animation frames), so a single-graphic entry silently stops
        // matching the moment the item is switched on — which is exactly how the first
        // version lost track of them. Families were read out of tiledata.mul by name, so
        // every state is covered without having to know the on/off pairings.
        //
        // Kept in the JSON so the list can grow as more are found, without a rebuild.
        private static readonly ushort[] DefaultRareGraphics =
        {
            // Only graphics CONFIRMED in the player's own rares chest / table, plus the
            // lit frames immediately adjacent to each. An earlier revision added whole
            // name-matched families out of tiledata, which swept in ordinary house decor
            // — the common candle and the short table candelabra among them.
            0x0A29,                                   // candelabra (tall floor)
            // Candle 0x0A26 pairs with the 0x0B1A lit frames, NOT the 0x0A0F group:
            // unlit 11x26 -> lit 11x30 (same width, 4px taller for the flame), whereas
            // 0x0A0F is 7x18 and pairs with the common 0x0A28 candle at 7x15.
            0x0A26, 0x0B1A, 0x0B1B, 0x0B1C,           // candle (tall single) + lit frames
            0x142C, 0x142D, 0x142E, 0x142F,           // candle + lit frames
            0x1430, 0x1431, 0x1432, 0x1433,           // candle (tall) + lit frames
            0x1857, 0x1858, 0x1859, 0x185A,           // skull with candle + lit frames
            // PLURAL "bottles of liquor" only. The singular 0x099B "a bottle of liquor"
            // is common tavern decor — ~45 of them exist across the world here — so it is
            // deliberately excluded even though it sits on the same table.
            0x099C, 0x099D, 0x099E,                   // bottles of liquor (plural)
            0x0E44, 0x0E45, 0x0E46, 0x0E47,           // empty jars
            0x0E48, 0x0E49, 0x0E4A, 0x0E4B,           // full jars
            0x0E4C, 0x0E4D, 0x0E4E, 0x0E4F,           // jars
            0x1005, 0x1006, 0x1007,                   // empty / full / half-empty jar
            0x0C41, 0x0C42,                           // dried herbs
            0x0C3B, 0x0C3C, 0x0C3D, 0x0C3E,           // dried flowers
            0x166E, 0x166F,                           // whip
            // PLURAL "gold ingots" only. The singular arts (0x1BE9, 0x1BEC) are left out
            // on the same principle as the liquor bottles. Note gold ingots are also a
            // normal crafting resource, so a mined stack would match these too.
            0x1BEA, 0x1BEB, 0x1BED, 0x1BEE,           // gold ingots
            0x0E2D, 0x0E2E, 0x0E2F, 0x0E30,           // crystal ball
            // Shard-custom items on borrowed art, but with NO ordinary counterpart in
            // this player's data, so the graphic is safe and — unlike a name match —
            // works before the item's tooltip has ever been fetched.
            0x1420, 0x1421,                           // a handrolled joint ("roll of string" art)
            0x0E28,                                   // a water bong ("bottle" art)
            // Rope, both ways round (RunUO flips 0x14F8 <-> 0x14FA). A collector piece
            // on Walter Goonsman, 2026-11-13; the coiled and ground ropes are other art.
            0x14F8, 0x14FA,                           // rope
        };

        // Potion kegs, keyed by potion family. UO's own potion colours — the same ones
        // the shard uses for an unnamed keg ("A keg of yellow liquid" is heal) — lifted
        // to read as a border on a dark grid slot. Night sight's black cannot, so it
        // takes a slate blue. "unknown" covers a keg whose contents can't be named.
        private static readonly Dictionary<string, Color> DefaultKegs = new()
        {
            ["heal"] = new Color(0xF2, 0xD4, 0x3A),
            ["cure"] = new Color(0xFF, 0x8C, 0x1A),
            ["poison"] = new Color(0x4F, 0xD0, 0x3A),
            ["agility"] = new Color(0x3A, 0x8C, 0xFF),
            ["strength"] = new Color(0xF0, 0xF0, 0xF0),
            ["refresh"] = new Color(0xE8, 0x38, 0x3A),
            ["explosion"] = new Color(0xB2, 0x5C, 0xFF),
            ["nightsight"] = new Color(0x7A, 0x86, 0xA8),
            ["unknown"] = new Color(0xB4, 0xA0, 0x82),
        };

        // Treasure maps, one colour a level, RunUO's 0-6 from youthful to ingeniously
        // drawn: cool and pale at the bottom, warm and bright at the top, so the deadly
        // ones read across a full bag. A dug map (its tooltip says "completed by") goes
        // the spent grey whatever its level; the level stays in its badge.
        private static readonly Color[] DefaultTreasureLevels =
        {
            new Color(0xB8, 0xC4, 0xA8),   // 0 youthful    — pale sage
            new Color(0x8C, 0xD0, 0x5A),   // 1 plainly     — green
            new Color(0x4F, 0xC0, 0xD8),   // 2 expertly    — cyan
            new Color(0x5B, 0x80, 0xFF),   // 3 adeptly     — blue
            new Color(0xB3, 0x6B, 0xFF),   // 4 cleverly    — violet
            new Color(0xFF, 0x6A, 0x50),   // 5 deviously   — red
            new Color(0xFF, 0xD2, 0x3F),   // 6 ingeniously — gold
        };
        private static readonly Color DefaultTreasureUnknown = new Color(0xC8, 0xB8, 0x96);
        private static readonly Color DefaultTreasureSpent = new Color(0x6E, 0x6A, 0x64);

        // The facet a map is for ("for somewhere in Trammel"), a short bar on the
        // slot's right edge.
        private static readonly Dictionary<string, Color> DefaultTreasureFacets = new()
        {
            ["felucca"] = new Color(0xE0, 0x50, 0x3C),
            ["trammel"] = new Color(0x5A, 0xA0, 0xFF),
            ["ilshenar"] = new Color(0x6C, 0xCB, 0x5F),
            ["malas"] = new Color(0xD0, 0xD0, 0xD8),
            ["tokuno"] = new Color(0xE8, 0xA0, 0x40),
        };


        // ── Highlight grades ─────────────────────────────────────────────────────────
        // How LOUD a collectible is, separate from what colour it is. A seed keeps its
        // own colour and a magic hat its bonus colour; the grade decides weight, alpha,
        // pulse, label, chime and how far it shows through walls. Five steps: the crate
        // next to Walter holds four of them, a common Magical Wizard's Hat that should
        // barely register, ordinary decor rares, magic clothing and jewelry, and the
        // callouts (a common seed that grows a bonsai); semi-rare sits between the hat
        // and the decor rares, for the furs in Walter's pack (the player, 2026-12-07).
        private static readonly Dictionary<HighlightGrade, GradeStyle> DefaultGrades = new()
        {
            [HighlightGrade.Trace] = new GradeStyle(new Color(0xC9, 0xA2, 0xB4), 0.4f, 1, false, 946, 0, 0f, false),
            [HighlightGrade.SemiRare] = new GradeStyle(new Color(0xE6, 0x9A, 0xBE), 0.75f, 1, false, 946, 0, 0.25f, false),
            [HighlightGrade.Rare] = new GradeStyle(new Color(0xFF, 0x6F, 0xA8), 1f, 1, false, 1166, 0, 0.45f, false),
            [HighlightGrade.Prized] = new GradeStyle(new Color(0xFF, 0x5C, 0xC8), 1f, 2, true, 1166, 0x055, 0.8f, false),
            [HighlightGrade.Callout] = new GradeStyle(new Color(0xFF, 0xE0, 0x7A), 1f, 2, true, 53, 0x1EB, 1f, true),
        };

        // Exceptional is quality, not power, so it gets a colour outside the tier ramp:
        // copper. Before this it borrowed tier 1's bone white on single-channel
        // surfaces, which made an exceptional Ruin weapon and a plain exceptional one
        // look identical.
        private static readonly Color DefaultExceptional = new Color(0xD9, 0x89, 0x4A);

        // Pulse: alpha swings between floor and 1 over period seconds, eased by a sine.
        private const float DefaultPulsePeriod = 1.8f;
        private const float DefaultPulseFloor = 0.35f;

        // X-ray opacity for container outlines, by state; appraisal x-ray rides on the
        // grade. Culled = above the player's ceiling, drawn without a depth test, so
        // the range keeps a house full of upstairs rares from flooding the screen.
        private const float DefaultXrayChest = 0.65f;
        private const float DefaultXrayLooted = 0.25f;
        private const float DefaultXrayCapacity = 0f;
        private const int DefaultXrayCulledRange = 24;

        // Minimum seconds between two first-sight chimes; the journal line still prints.
        private const float DefaultChimeGap = 2f;

        // ServUO PlantHue, in the order a plant breeds them. Tier is colour rarity:
        // 1 the four colours seeds drop in, 2 bright primaries and the secondaries,
        // 3 bright secondaries, 4 the mutants. The outline colour is read from the
        // hue itself at draw time, so a seed is outlined in its own colour.
        private static readonly (string Name, ushort Hue, int Tier)[] DefaultSeedColors =
        {
            ("plain", 0, 1), ("red", 1645, 1), ("blue", 1341, 1), ("yellow", 2213, 1),
            ("bright red", 33, 2), ("bright blue", 5, 2), ("bright yellow", 56, 2),
            ("purple", 13, 2), ("green", 1435, 2), ("orange", 1135, 2),
            ("bright purple", 16, 3), ("bright green", 66, 3), ("bright orange", 43, 3),
            ("black", 1109, 4), ("white", 1153, 4), ("pink", 1166, 4),
            ("magenta", 1158, 4), ("aqua", 1173, 4), ("fire red", 1161, 4),
        };

        // A plain seed is unhued; this stands in for a colour it doesn't have.
        private static readonly Color DefaultPlainSeed = new Color(0xD8, 0xC8, 0xA0);

        // ServUO PlantType order; a seed's index is its position here.
        private static readonly string[] DefaultPlantTypes =
        {
            "campion flowers", "poppies", "snowdrops", "bulrushes", "lilies",
            "pampas grass", "rushes", "elephant ear plant", "fern", "ponytail palm",
            "small palm", "century plant", "water plant", "snake plant",
            "prickly pear cactus", "barrel cactus", "tribarrel cactus",
        };

        // Seeds named for a category rather than a colour grow bonsai ("common seed").
        private static readonly string[] DefaultBonsaiCategories =
        {
            "common", "uncommon", "rare", "exceptional", "exotic", "peculiar", "fragrant",
        };

        // Bonus colours: stats in the colours UO players already read them in, skills
        // in gold. Hues for the text labels, colours for outlines.
        private static readonly Dictionary<string, Color> DefaultBonusColors = new()
        {
            ["str"] = new Color(0xF0, 0x5A, 0x4A),
            ["dex"] = new Color(0x5C, 0xD6, 0x7C),
            ["int"] = new Color(0x5E, 0x9E, 0xF5),
            ["skill"] = new Color(0xF2, 0xC8, 0x50),
        };

        private static readonly Dictionary<string, ushort> DefaultBonusHues = new()
        {
            ["str"] = 33,
            ["dex"] = 68,
            ["int"] = 88,
            ["skill"] = 2213,
        };

        // Spell scrolls, 0x1F2D-0x1F6C, first circle to eighth. Six of them are named
        // "Magic Arrow", "Magic Trap", "Magic Untrap", "Magic Lock", "Magic Unlock" and
        // "Magic Reflection", which the "^magic " clothing rule below took for magic
        // clothing and drew in Prized pink.
        private static readonly HashSet<ushort> SpellScrollGraphics = Range(0x1F2D, 0x1F6C);

        // From tiledata.mul: bear mask 0x1545/0x1546, deer mask 0x1547/0x1548, and the
        // bone arms, armor, gloves, helmet and legs, 0x144E-0x1457.
        private static readonly HashSet<ushort> BearMaskGraphics = new() { 0x1545, 0x1546 };
        private static readonly HashSet<ushort> DeerMaskGraphics = new() { 0x1547, 0x1548 };
        private static readonly HashSet<ushort> BoneArmorGraphics = Range(0x144E, 0x1457);

        // Coloured leather, which a tailor's bone armor takes the hue of: the shard's
        // spined 0x08AC, horned 0x0845 and barbed 0x0851 (_ui.METAL_HUE, from its BODs),
        // and later RunUO's 0x0283, 0x0227 and 0x01C1.
        private static readonly HueSet LeatherHues = new(0x08AC, 0x0845, 0x0851, 0x0283, 0x0227, 0x01C1);

        // From tiledata.mul: "bottles of wine" 0x09C4-0x09C6 (0x09C7 is one bottle, a
        // drink), "furs" 0x11F4-0x11FB and "fur" 0x1F73-0x1F7A.
        private static readonly HashSet<ushort> WineBottlesGraphics = Range(0x09C4, 0x09C6);
        private static readonly HashSet<ushort> FurGraphics = Union(Range(0x11F4, 0x11FB), Range(0x1F73, 0x1F7A));

        // Collector rules, first match wins, ahead of every other grade source. A rule
        // graded None is a deliberate "not a collectible" and stops every other source.
        private static readonly RareRule[] DefaultRareRules =
        {
            // A shard-named tree Walter stood beside (journal 2026-11-13, "You see: a
            // silver tree"), most likely the source of silverwood, the last of the nine
            // woods and probably a 100 Lumberjacking cut. It is set dressing to the
            // server (not movable), so only a landmark rule reaches it, and only once
            // its name has come in: its art and hue are not known yet.
            new RareRule("silver tree", null, true, HighlightGrade.Callout, "\u2605 Silver Tree", landmark: true),
            new RareRule(null, SpellScrollGraphics, null, HighlightGrade.None, null),
            // A key ring is a tinker's everyday item, empty (0x1011) or holding keys
            // (0x1769-0x176B), yet one drew Rare pink in town on 2026-11-13. By art,
            // whatever its label says, so no other source can grade it.
            new RareRule(null, new HashSet<ushort> { 0x1011, 0x1769, 0x176A, 0x176B }, null, HighlightGrade.None, null),
            // Ordinary magic clothing: the shard renamed it only because "magical
            // wizard's hat" was taken by the common vendor hat below.
            new RareRule("really really magic wizards hat", null, null, HighlightGrade.Prized, null),
            new RareRule("a magical wizard's hat", null, null, HighlightGrade.Trace, null),
            // Deer and bear hats, "rare spawns on ... deer and bears" (2009 page): night
            // sight and +5 Animal Lore. The white polar bear hat and white stag mask give
            // +10; ordinary masks are unhued, so a hued one is the white. Ahead of the
            // magic rules, so a magic one still reads as the hat it is.
            new RareRule(null, BearMaskGraphics, null, HighlightGrade.Callout, "\u2605 Polar Bear Hat", hued: true),
            new RareRule(null, DeerMaskGraphics, null, HighlightGrade.Callout, "\u2605 White Stag Mask", hued: true),
            new RareRule(null, BearMaskGraphics, null, HighlightGrade.Prized, "Bear Hat"),
            new RareRule(null, DeerMaskGraphics, null, HighlightGrade.Prized, "Deer Hat"),
            // Mage bone armor, "very rare ... recognized by its dark color": bone armor
            // with no meditation penalty and a little INT. Ordinary bone armor is unhued
            // (two chest finds, both 0) unless a tailor made it from coloured leather,
            // so any hue but the leathers' is the mage's. By name too, in case the
            // tooltip says so.
            new RareRule("mage bone", BoneArmorGraphics, null, HighlightGrade.Callout, "\u2605 Mage Bone Armor"),
            new RareRule(null, BoneArmorGraphics, null, HighlightGrade.Callout, "\u2605 Mage Bone Armor",
                hued: true, exceptHues: LeatherHues),
            new RareRule("antique", null, null, HighlightGrade.Prized, null),
            // Magic clothing is prized before its tooltip arrives; with the tooltip, the
            // Blessed + bonus lines say the same thing.
            new RareRule("^magic ", null, null, HighlightGrade.Prized, null),
            // Trays dress tables all over town (57 on the ground in this player's data),
            // so only one that has been picked up counts.
            new RareRule(null, new HashSet<ushort> { 0x0991, 0x0992 }, false, HighlightGrade.Rare, null),
            // Fertile Dirt, wanted for every plant. By graphic, so it shows before its
            // tooltip arrives (seed_harvester confirmed 0x0F81 in harvest drops).
            new RareRule(null, new HashSet<ushort> { 0x0F81 }, null, HighlightGrade.Rare, null),
            // The black sheep's wool, the only black dye on the shard (2009 server
            // page). Ordinary wool is unhued, so any hue on wool art is the black.
            new RareRule(null, new HashSet<ushort> { 0x0DF8, 0x0DF9 }, null, HighlightGrade.Prized, "Black Wool", hued: true),
            // The player's call on what Walter Goonsman carries (2026-12-07): the bottles
            // of wine are rare, his two furs semi-rare. By art, so they show before the
            // tooltip; the bottles dressing a house are locked down and stay unlit.
            new RareRule(null, WineBottlesGraphics, null, HighlightGrade.Rare, null),
            new RareRule(null, FurGraphics, null, HighlightGrade.SemiRare, null),
        };

        // Creatures worth a callout, first match wins. The 2009 server page: rare spawns
        // of many species, 1 in 200 to 1 in 1000, mixed in with their kind, and the
        // Moonglow Zoo shows them off. The zoo's census (2026-11-11, creature_census.py)
        // found every rare in a colour its species never wears otherwise, and under a name
        // of its own ("a black wolf", "an ancient gorilla", "a silver drake"), so a rule is
        // a body plus the colours that are not ordinary, labelled by the creature's name.
        //
        // Callout: the page's "rare colors and increased stats" species. Prized: its
        // "rare colors" only, and the zoo's rare bears and harts, which it does not list.
        private static readonly HashSet<ushort> BirdBodies = new() { 0x06 };

        private static readonly MobileRule[] DefaultRareMobiles =
        {
            // The black sheep ("a very valuable colored black wool"): nobody has seen one,
            // so by name, and as any hued sheep body (0xCF woolly, 0xDF shorn).
            new MobileRule("black sheep", null, null, HighlightGrade.Callout, "\u2605 Black Sheep"),
            new MobileRule(null, new HashSet<ushort> { 0xCF, 0xDF }, true, HighlightGrade.Callout, "\u2605 Black Sheep"),

            // Rare colours, increased stats. Every one of these bodies is unhued in the
            // wild, so any hue is the rare. Zoo: black wolf 0x17/0x076B, arctic wolf
            // 0x25/0x0481, giant black scorpion 0x30/0x076B, a black giant spider
            // 0x1C/0x076B, war horse 0xC8/0x076B, ancient gorilla 0x1D/0x0482, silver drake
            // 0x3D/0x076D, green drake 0x3D/0x08A4. The page's drake and dragon colours
            // slay: gold elementals, silver undead, blue humanoids, green snakes, black dragons.
            new MobileRule(null, new HashSet<ushort> { 0x17 }, true, HighlightGrade.Callout, null),               // dire wolf
            new MobileRule(null, new HashSet<ushort> { 0x22, 0x25 }, true, HighlightGrade.Callout, null),         // white wolf
            new MobileRule(null, new HashSet<ushort> { 0x30 }, true, HighlightGrade.Callout, null),               // scorpion
            new MobileRule(null, new HashSet<ushort> { 0x1C, 0x14, 0x0B }, true, HighlightGrade.Callout, null),   // giant, frost, dread spider
            new MobileRule(null, new HashSet<ushort> { 0xC8, 0xCC, 0xE2, 0xE4 }, true, HighlightGrade.Callout, null), // horses
            new MobileRule(null, new HashSet<ushort> { 0x1D }, true, HighlightGrade.Callout, null),               // gorilla
            new MobileRule(null, new HashSet<ushort> { 0x3C, 0x3D }, true, HighlightGrade.Callout, null),         // drakes
            new MobileRule(null, new HashSet<ushort> { 0x0C, 0x3B }, true, HighlightGrade.Callout, null),         // dragons
            new MobileRule(null, new HashSet<ushort> { 0xB4 }, true, HighlightGrade.Callout, null),               // white wyrm

            // Rare colours only. Zoo: albino giant rat 0xD7/0x047E, white hare 0xCD/0x047E,
            // white stag 0xEA/0x047E, dire bear 0xD4/0x0452. Rabbits are hued in the wild,
            // so a hare is matched by its white or its name; rats, dolphins, bears and
            // harts are not.
            new MobileRule(null, new HashSet<ushort> { 0xD7, 0xEE }, true, HighlightGrade.Prized, null),          // giant, sewer rat
            new MobileRule(null, new HashSet<ushort> { 0x97 }, true, HighlightGrade.Prized, null),                // dolphin
            new MobileRule(null, new HashSet<ushort> { 0xD4 }, true, HighlightGrade.Prized, null),                // grizzly bear
            new MobileRule(null, new HashSet<ushort> { 0xEA }, true, HighlightGrade.Prized, null),                // great hart
            new MobileRule("white hare", null, null, HighlightGrade.Prized, null),
            new MobileRule(null, new HashSet<ushort> { 0xCD }, null, HighlightGrade.Prized, null, new HueSet(0x047E)), // rabbit

            // Birds share one body. Ravens, crows and magpies wear 0x0901, every other wild
            // bird a hue in 0x0835-0x0853 (the zoo's commons: 0x0836-0x0851), and so does
            // an ordinary tropical bird. The zoo's rare tropical birds wore 0x0556, 0x055C,
            // 0x055F and 0x0562, so a bird in any other colour is the rare.
            new MobileRule(null, BirdBodies, true, HighlightGrade.Prized, null,
                exceptHues: new HueSet(0x0901).Range(0x0835, 0x0853)),
        };

        // Loose items: on the ground, movable, and in a town (a guard zone) or inside a
        // house. Not a grade, so no label and no chime; only a thin outline in a colour
        // no grade or tier uses. A house's loose items show through walls, floors and
        // ceilings, so what a burglar can carry off is plain from the street; a town's
        // stay in plain sight only, or every shop's shelves would flood the screen.
        private static readonly LooseStyle DefaultLooseTown = new LooseStyle(new Color(0x5C, 0xE0, 0xFF), 0.75f, 0f);
        // A house's loose things are a warning, not a find: anyone who walks in can
        // carry them off. Red, heavy, breathing, through every wall and floor, labelled,
        // and announced when each first shows.
        private static readonly LooseStyle DefaultLooseHouse = new LooseStyle(new Color(0xFF, 0x3B, 0x30), 1f, 1f,
            weight: 2, pulse: true, label: "Not locked down", labelHue: 33, sound: 0x055);
        private static readonly LooseStyle DefaultLooseWild = new LooseStyle(new Color(0xFF, 0xB8, 0x4D), 0.8f, 0f);
        // Not movable, but a thief can take it: RunUO's stealable artifacts, set
        // dressing at fixed spots that respawns once stolen. A find, not a warning, but
        // as loud as one: violet, heavy, breathing, through walls, labelled, chimed.
        private static readonly LooseStyle DefaultLooseStealable = new LooseStyle(new Color(0xA8, 0x6B, 0xFF), 1f, 0.8f,
            weight: 2, pulse: true, label: "Stealable", labelHue: 1153, sound: 0x1EB);
        // Things that open a way and are drawn to be missed (SecretPassages): lime, which
        // nothing else in the world wears, heavy, breathing, through walls, labelled. A
        // switch is plain to see once looked for, and a false wall only a guess, so both
        // are quieter.
        private static readonly LooseStyle DefaultSecretDoor = new LooseStyle(new Color(0xB8, 0xFF, 0x2E), 1f, 0.9f,
            weight: 2, pulse: true, label: "Secret door", labelHue: 68, sound: 0x1EB);
        private static readonly LooseStyle DefaultSecretSwitch = new LooseStyle(new Color(0xB8, 0xFF, 0x2E), 1f, 0.7f,
            label: "Switch", labelHue: 68, sound: 0x1EB);
        private static readonly LooseStyle DefaultSecretWall = new LooseStyle(new Color(0x8C, 0xC8, 0x3C), 0.9f, 0.6f,
            label: "False wall?", labelHue: 68);
        private const string DefaultLooseZones = "in_mani_ylem_guard_zones.zones.json";

        private static HashSet<ushort> Range(ushort first, ushort last)
        {
            var set = new HashSet<ushort>();
            for (int g = first; g <= last; g++) set.Add((ushort)g);
            return set;
        }

        private static HashSet<ushort> Union(HashSet<ushort> a, HashSet<ushort> b)
        {
            var set = new HashSet<ushort>(a);
            set.UnionWith(b);
            return set;
        }

        // Containers whose whole contents count as rare: the large crate next to
        // Walter Goonsman. Containers inside are holders, not items, and are skipped.
        private static readonly Dictionary<uint, HighlightGrade> DefaultRareContainers = new()
        {
            [1075862537] = HighlightGrade.Rare,
        };

        // ── Live values ──────────────────────────────────────────────────────────────
        // One snapshot serves every accessor; a reload swaps the reference (see Snapshot).
        // The loose styles are also kept as statics of their own, under these names: the
        // wood_swatches script swaps them by reflection to hide the loose outlines for a
        // moment, and the next reload puts the file's back.
        private static Snapshot _s;
        private static int _generation;
        private static LooseStyle _looseTown = DefaultLooseTown;
        private static LooseStyle _looseHouse = DefaultLooseHouse;
        private static LooseStyle _looseWild = DefaultLooseWild;
        private static LooseStyle _looseStealable = DefaultLooseStealable;

        public static Color Tier(int tier)
        {
            MaybeReload();
            if (tier < 1) tier = 1;
            if (tier > _s.Tiers.Length) tier = _s.Tiers.Length;
            return _s.Tiers[tier - 1];
        }

        public static Color Unidentified { get { MaybeReload(); return _s.Unidentified; } }

        /// <summary>A treasure map's border: its level's colour, or spent grey once dug.</summary>
        public static Color TreasureMap(int level, bool completed)
        {
            MaybeReload();
            if (completed) return _s.TreasureSpent;
            if (level < 0 || level >= _s.TreasureLevels.Length) return _s.TreasureUnknown;
            return _s.TreasureLevels[level];
        }

        public static bool TryTreasureFacet(string facet, out Color c)
        {
            MaybeReload();
            c = default;
            return facet != null && _s.TreasureFacets.TryGetValue(facet, out c);
        }
        public static Color DurabilityPip { get { MaybeReload(); return _s.DurabilityPip; } }
        public static Color GenericWand { get { MaybeReload(); return _s.GenericWand; } }
        public static Color ContainerOutline { get { MaybeReload(); return _s.ContainerOutline; } }

        /// <summary>Capacity-ramp colour for t in 0..1, linearly interpolated between stops.</summary>
        public static Color CapacityRamp(float t)
        {
            MaybeReload();
            Color[] r = _s.CapacityRamp;
            if (r.Length == 0) return Color.White;
            if (t <= 0f) return r[0];
            if (t >= 1f) return r[r.Length - 1];
            float pos = t * (r.Length - 1);
            int i = (int)pos;
            float f = pos - i;
            Color a = r[i], b = r[Math.Min(i + 1, r.Length - 1)];
            return new Color(
                (byte)(a.R + (b.R - a.R) * f),
                (byte)(a.G + (b.G - a.G) * f),
                (byte)(a.B + (b.B - a.B) * f));
        }
        public static int TopTierBorderBonus { get { MaybeReload(); return _s.TopTierBorderBonus; } }
        public static Color RareOutline => Grade(HighlightGrade.Rare).Color;

        public static GradeStyle Grade(HighlightGrade g)
        {
            MaybeReload();
            return _s.Grades.TryGetValue(g, out GradeStyle st) ? st : DefaultGrades[HighlightGrade.Rare];
        }

        public static Color Exceptional { get { MaybeReload(); return _s.Exceptional; } }

        /// <summary>Alpha multiplier for a pulsing highlight at time <paramref name="ms"/>.</summary>
        public static float Pulse(uint ms)
        {
            MaybeReload();
            float period = Math.Max(0.2f, _s.PulsePeriod) * 1000f;
            float phase = (ms % (uint)period) / period;
            float wave = 0.5f + 0.5f * (float)Math.Sin(phase * Math.PI * 2);
            return _s.PulseFloor + (1f - _s.PulseFloor) * wave;
        }

        public static float XrayChest { get { MaybeReload(); return _s.XrayChest; } }
        public static float XrayLooted { get { MaybeReload(); return _s.XrayLooted; } }
        public static float XrayCapacity { get { MaybeReload(); return _s.XrayCapacity; } }
        public static int XrayCulledRange { get { MaybeReload(); return _s.XrayCulledRange; } }
        public static float ChimeGap { get { MaybeReload(); return _s.ChimeGap; } }
        public static Color PlainSeed { get { MaybeReload(); return _s.PlainSeed; } }

        /// <summary>
        /// Outline colour for a seed: the palette's override, else the seed's own hue
        /// read from hues.mul, else the plain stand-in. Never the raw hue table.
        /// </summary>
        public static Color SeedOutline(string colorName, ushort hue)
        {
            MaybeReload();
            if (colorName != null && _s.SeedOverride.TryGetValue(colorName, out Color c)) return c;
            return hue == 0 ? _s.PlainSeed : HueColor(hue) ?? _s.PlainSeed;
        }

        // ── Hue colours ──────────────────────────────────────────────────────────────
        // A hue is a 32-shade ramp; an outline needs one colour. Shade 24 is where a hue
        // reads as itself on cloth, and a luminance floor keeps black seeds and dark
        // dyes from drawing an outline the ground swallows. Cached per hue, since the
        // hue file never changes under a running client.
        private const int HueShade = 24;
        private const float HueLumaFloor = 110f;
        private static readonly Dictionary<ushort, Color?> _hueColors = new();

        public static Color? HueColor(ushort hue)
        {
            if (hue == 0) return null;
            if (_hueColors.TryGetValue(hue, out Color? cached)) return cached;

            Color? result = null;
            try
            {
                var hues = Client.Game.UO.FileManager.Hues;
                int h = (hue & 0x3FFF) - 1;
                if (h >= 0 && h < hues.HuesCount)
                {
                    uint packed = HuesHelper.Color16To32(hues.HuesRange[h >> 3].Entries[h % 8].ColorTable[HueShade]);
                    var c = new Color { PackedValue = packed | 0xFF000000u };
                    float luma = 0.2126f * c.R + 0.7152f * c.G + 0.0722f * c.B;
                    if (luma < HueLumaFloor)
                    {
                        // Lift toward white, keeping the hue's direction.
                        float t = (HueLumaFloor - luma) / (255f - Math.Max(luma, 1f));
                        c = Color.Lerp(c, Color.White, Math.Clamp(t, 0f, 1f));
                    }
                    result = c;
                }
            }
            catch (Exception)
            {
                // No hue data (unit tests, or before the files load): no colour.
                return null;
            }
            _hueColors[hue] = result;
            return result;
        }

        /// <summary>Seed colours longest name first, so "bright red" wins over "red".</summary>
        public static (string Name, ushort Hue, int Tier)[] SeedColorsByLength()
        {
            MaybeReload();
            return _s.SeedColorsByLength;
        }

        public static bool TrySeedColor(string name, out ushort hue, out int tier)
        {
            MaybeReload();
            foreach ((string n, ushort h, int t) in _s.SeedColors)
            {
                if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase))
                {
                    hue = h;
                    tier = t;
                    return true;
                }
            }
            hue = 0;
            tier = 0;
            return false;
        }

        /// <summary>Colour name for a seed's hue, when its name doesn't carry one.</summary>
        public static string SeedColorForHue(ushort hue)
        {
            MaybeReload();
            foreach ((string n, ushort h, int _) in _s.SeedColors)
                if (h == hue) return n;
            return null;
        }

        public static string[] PlantTypes { get { MaybeReload(); return _s.PlantTypes; } }
        public static string[] BonsaiCategories { get { MaybeReload(); return _s.BonsaiCategories; } }

        public static Color BonusColor(string key)
        {
            MaybeReload();
            return key != null && _s.BonusColors.TryGetValue(key, out Color c) ? c : DefaultBonusColors["skill"];
        }

        public static ushort BonusHue(string key)
        {
            MaybeReload();
            return key != null && _s.BonusHues.TryGetValue(key, out ushort h) ? h : DefaultBonusHues["skill"];
        }

        /// <summary>First collector rule matching the item, or false.</summary>
        public static bool MatchRule(string name, ushort graphic, bool onGround, ushort hue, out HighlightGrade grade, out string label,
            bool fixedItem = false)
        {
            MaybeReload();
            foreach (RareRule rule in _s.RareRules)
            {
                if ((!fixedItem || rule.Landmark) && rule.Matches(name, graphic, onGround, hue))
                {
                    grade = rule.Grade;
                    label = rule.Label;
                    return true;
                }
            }
            grade = HighlightGrade.None;
            label = null;
            return false;
        }

        /// <summary>First creature rule matching the mobile, or false.</summary>
        public static bool MatchMobile(string name, ushort body, ushort hue, out HighlightGrade grade, out string label)
        {
            MaybeReload();
            foreach (MobileRule rule in _s.RareMobiles)
            {
                if (rule.Matches(name, body, hue))
                {
                    grade = rule.Grade;
                    label = rule.Label ?? CreatureLabel(name);
                    return true;
                }
            }
            grade = HighlightGrade.None;
            label = null;
            return false;
        }

        /// <summary>"a black wolf" → "★ Black Wolf"; the shard names each rare colour.</summary>
        internal static string CreatureLabel(string name)
        {
            string n = (name ?? "").Trim();
            foreach (string article in new[] { "a ", "an ", "the " })
                if (n.StartsWith(article, StringComparison.OrdinalIgnoreCase)) { n = n.Substring(article.Length); break; }
            if (n.Length == 0) return "\u2605 Rare Creature";
            var words = n.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < words.Length; i++)
                words[i] = char.ToUpperInvariant(words[i][0]) + words[i].Substring(1);
            return "\u2605 " + string.Join(" ", words);
        }

        /// <summary>Bodies some creature rule names, so most mobiles skip the rules.</summary>
        public static bool AnyMobileRules { get { MaybeReload(); return _s.RareMobiles.Length > 0; } }

        public static LooseStyle LooseTown { get { MaybeReload(); return _looseTown; } }
        public static LooseStyle LooseHouse { get { MaybeReload(); return _looseHouse; } }
        public static LooseStyle LooseWild { get { MaybeReload(); return _looseWild; } }
        public static LooseStyle LooseStealable { get { MaybeReload(); return _looseStealable; } }
        /// <summary>How a secret door, a switch or a false wall is drawn (<see cref="SecretPassages"/>).</summary>
        public static LooseStyle Secret(SecretKind kind)
        {
            MaybeReload();
            return kind == SecretKind.Switch ? _s.SecretSwitch : kind == SecretKind.Wall ? _s.SecretWall : _s.SecretDoor;
        }

        /// <summary>The guard-zone file in Data/Client that says where the towns are.</summary>
        public static string LooseZones { get { MaybeReload(); return _s.LooseZones; } }

        public static HighlightGrade RareContainer(uint serial)
        {
            MaybeReload();
            return _s.RareContainers.TryGetValue(serial, out HighlightGrade g) ? g : HighlightGrade.None;
        }

        public static bool HasRareContainers { get { MaybeReload(); return _s.RareContainers.Count > 0; } }

        /// <summary>Whether any rule reaches fixed ground items, so their names are worth asking for.</summary>
        public static bool HasLandmarks { get { MaybeReload(); return _s.HasLandmarks; } }

        public static int RareGraphicCount { get { MaybeReload(); return _s.RareGraphics.Count; } }

        /// <summary>True when the item's OPL name matches a shard-custom rare.</summary>
        public static bool IsRareName(string name)
        {
            MaybeReload();
            if (string.IsNullOrEmpty(name)) return false;
            foreach (string n in _s.RareNames)
                if (name.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        public static bool IsRare(ushort graphic)
        {
            MaybeReload();
            return _s.RareGraphics.Contains(graphic);
        }

        public static Color Slayer(string family)
        {
            MaybeReload();
            return _s.Slayers.TryGetValue(family, out Color c) ? c : Color.White;
        }

        public static bool TryWand(string type, out Color color)
        {
            MaybeReload();
            return _s.Wands.TryGetValue(type, out color);
        }

        /// <summary>Border colour for a potion keg's family; "unknown" for anything unlisted.</summary>
        public static Color Keg(string family)
        {
            MaybeReload();
            if (family != null && _s.Kegs.TryGetValue(family, out Color c)) return c;
            return _s.Kegs.TryGetValue("unknown", out Color u) ? u : DefaultKegs["unknown"];
        }

        /// <summary>Charge-type keys, longest first so "greater healing" beats "healing".</summary>
        public static string[] WandKeysByLength()
        {
            MaybeReload();
            return _s.WandKeysByLength;
        }

        /// <summary>Counts up each time a reload swaps in a new palette; a result computed from it is stale when this moves.</summary>
        public static int Generation
        {
            get
            {
                MaybeReload();
                return _generation;
            }
        }

        private static void MaybeReload()
        {
            DateTime now = DateTime.UtcNow;
            if (_loaded && (now - _lastCheck).TotalSeconds < RELOAD_INTERVAL_SEC)
                return;
            _lastCheck = now;

            try
            {
                if (_s == null)
                    Apply(Snapshot.Defaults());

                // No file: the compiled defaults stand. The tracked copy lives in the
                // uo repo (configs/TazUO/Data/Client/appraisal_palette.json, symlinked
                // in); the client no longer writes one, because rewriting a symlinked
                // file would replace the link with a plain copy.
                if (!File.Exists(PalettePath))
                {
                    _loaded = true;
                    return;
                }

                DateTime mtime = File.GetLastWriteTimeUtc(PalettePath);
                if (_loaded && mtime == _lastMtime)
                    return;

                Apply(Snapshot.Parse(File.ReadAllText(PalettePath)));
                _lastMtime = mtime;
                _loaded = true;
            }
            catch (IOException)
            {
                // Mid-write by an editor: try again on the next check.
            }
            catch (Exception ex)
            {
                // A typo mid-edit. The snapshot is only swapped in once the whole file has
                // parsed, so the palette keeps what it had; one warning per broken save.
                _lastMtime = File.GetLastWriteTimeUtc(PalettePath);
                _loaded = true;
                Log.Warn("AppraisalPalette: " + ex.Message);
            }
        }

        private static void Apply(Snapshot snapshot)
        {
            _s = snapshot;
            _looseTown = snapshot.LooseTown;
            _looseHouse = snapshot.LooseHouse;
            _looseWild = snapshot.LooseWild;
            _looseStealable = snapshot.LooseStealable;
            _generation++;
        }
    }

    /// <summary>How loud a collectible is; see AppraisalPalette's grade notes.</summary>
    internal enum HighlightGrade
    {
        None = 0,
        Trace,
        /// <summary>Above a trace, below a rare: worth keeping, not worth a shout (furs).</summary>
        SemiRare,
        Rare,
        Prized,
        Callout,
    }

    internal sealed class GradeStyle
    {
        public readonly Color Color;
        public readonly float Alpha;
        /// <summary>Outline thickness in pixels, 1-3.</summary>
        public readonly int Weight;
        /// <summary>Show the world label even when the item carries no data text.</summary>
        public readonly bool Label;
        public readonly ushort LabelHue;
        /// <summary>First-sight chime for a ground item, 0 for none.</summary>
        public readonly ushort Sound;
        /// <summary>Opacity of the outline where a wall or ceiling hides it, 0 for none.</summary>
        public readonly float Xray;
        public readonly bool Pulse;

        public GradeStyle(Color color, float alpha, int weight, bool label, ushort labelHue, ushort sound, float xray, bool pulse)
        {
            Color = color;
            Alpha = alpha;
            Weight = weight;
            Label = label;
            LabelHue = labelHue;
            Sound = sound;
            Xray = xray;
            Pulse = pulse;
        }

        /// <summary>Alpha now: the grade's, breathing between the palette's pulse floor and 1 when it pulses.</summary>
        public float CurrentAlpha() => Alpha * (Pulse ? AppraisalPalette.Pulse(Time.Ticks) : 1f);
    }

    internal sealed class RareRule
    {
        public readonly string Name;
        public readonly HashSet<ushort> Graphics;
        /// <summary>Null matches anywhere; false only off the ground; true only on it.</summary>
        public readonly bool? OnGround;
        public readonly HighlightGrade Grade;
        public readonly string Label;
        /// <summary>Null matches any hue; true only a hued item; false only an unhued one.</summary>
        public readonly bool? Hued;
        /// <summary>When set, the hue must be one of these.</summary>
        public readonly HueSet Hues;
        /// <summary>When set, the hue must be none of these.</summary>
        public readonly HueSet ExceptHues;
        /// <summary>
        /// Matches a ground item nobody can move, which every other rule skips as set
        /// dressing: a landmark worth finding (the silver tree), not a thing to carry off.
        /// </summary>
        public readonly bool Landmark;

        public RareRule(string name, HashSet<ushort> graphics, bool? onGround, HighlightGrade grade, string label,
            bool? hued = null, HueSet hues = null, HueSet exceptHues = null, bool landmark = false)
        {
            Landmark = landmark;
            Name = name;
            Graphics = graphics;
            OnGround = onGround;
            Grade = grade;
            Label = label;
            Hued = hued;
            Hues = hues;
            ExceptHues = exceptHues;
            _name = new NamePattern(name);
        }

        private readonly NamePattern _name;

        public bool Matches(string name, ushort graphic, bool onGround, ushort hue = 0)
        {
            if (OnGround.HasValue && OnGround.Value != onGround) return false;
            hue &= 0x7FFF;
            if (Hued.HasValue && Hued.Value != (hue != 0)) return false;
            if (Hues != null && !Hues.Contains(hue)) return false;
            if (ExceptHues != null && ExceptHues.Contains(hue)) return false;
            if (Graphics != null && Graphics.Count > 0 && !Graphics.Contains(graphic)) return false;
            return _name.Matches(name);
        }
    }

    /// <summary>
    /// A rule's name test, read once when the rule is built. Empty matches anything,
    /// "^text" the start of any line (a locked-down item's real name sits on the line
    /// after the label the merger promoted), anything else a substring. Case-insensitive.
    /// Matching allocates nothing, since every ground item and grid cell meets it each frame.
    /// </summary>
    internal readonly struct NamePattern
    {
        private readonly string _text;
        private readonly bool _atLineStart;

        public NamePattern(string rule)
        {
            _atLineStart = !string.IsNullOrEmpty(rule) && rule[0] == '^';
            _text = string.IsNullOrEmpty(rule) ? null : _atLineStart ? rule.Substring(1) : rule;
        }

        public bool Matches(string name)
        {
            if (_text == null) return true;
            if (string.IsNullOrEmpty(name)) return false;
            if (!_atLineStart) return name.IndexOf(_text, StringComparison.OrdinalIgnoreCase) >= 0;

            for (int start = 0; start <= name.Length;)
            {
                int end = name.IndexOf('\n', start);
                if (end < 0) end = name.Length;
                while (start < end && char.IsWhiteSpace(name[start])) start++;
                if (name.AsSpan(start, end - start).StartsWith(_text, StringComparison.OrdinalIgnoreCase))
                    return true;
                start = end + 1;
            }
            return false;
        }
    }

    /// <summary>A creature worth a callout: every condition given must hold.</summary>
    internal sealed class MobileRule
    {
        public readonly string Name;
        public readonly HashSet<ushort> Bodies;
        /// <summary>Null matches any hue; true only a hued body; false only an unhued one.</summary>
        public readonly bool? Hued;
        /// <summary>When set, the hue must be one of these.</summary>
        public readonly HueSet Hues;
        /// <summary>When set, the hue must be none of these: a species' ordinary colours.</summary>
        public readonly HueSet ExceptHues;
        public readonly HighlightGrade Grade;
        /// <summary>Null labels the creature by its own name (<see cref="AppraisalPalette.CreatureLabel"/>).</summary>
        public readonly string Label;

        public MobileRule(string name, HashSet<ushort> bodies, bool? hued, HighlightGrade grade, string label,
            HueSet hues = null, HueSet exceptHues = null)
        {
            Name = name;
            Bodies = bodies;
            Hued = hued;
            Hues = hues;
            ExceptHues = exceptHues;
            Grade = grade;
            Label = label;
            _name = new NamePattern(name);
        }

        private readonly NamePattern _name;

        public bool Matches(string name, ushort body, ushort hue)
        {
            if (Bodies != null && Bodies.Count > 0 && !Bodies.Contains(body)) return false;
            hue &= 0x7FFF;
            if (Hued.HasValue && Hued.Value != (hue != 0)) return false;
            if (Hues != null && !Hues.Contains(hue)) return false;
            if (ExceptHues != null && ExceptHues.Contains(hue)) return false;
            return _name.Matches(name);
        }
    }

    /// <summary>Hues as single values and inclusive ranges.</summary>
    internal sealed class HueSet
    {
        private readonly List<(ushort Lo, ushort Hi)> _ranges = new();

        public HueSet(params ushort[] hues)
        {
            foreach (ushort h in hues) _ranges.Add((h, h));
        }

        public HueSet Range(ushort lo, ushort hi)
        {
            _ranges.Add(lo <= hi ? (lo, hi) : (hi, lo));
            return this;
        }

        public bool Empty => _ranges.Count == 0;

        public bool Contains(ushort hue)
        {
            foreach ((ushort lo, ushort hi) in _ranges)
                if (hue >= lo && hue <= hi) return true;
            return false;
        }
    }

    /// <summary>How a loose ground item in a town, a house or the wild, or a stealable one, is outlined.</summary>
    internal sealed class LooseStyle
    {
        public readonly Color Color;
        public readonly float Alpha;
        /// <summary>Opacity through walls, floors and ceilings, 0 for none.</summary>
        public readonly float Xray;
        /// <summary>Outline thickness in pixels, 1-3.</summary>
        public readonly int Weight;
        public readonly bool Pulse;
        /// <summary>World label over the item, null for none.</summary>
        public readonly string Label;
        public readonly ushort LabelHue;
        /// <summary>
        /// A label or a sound makes it a warning: a journal line (and this sound, 0 for
        /// none) when an item first shows loose here.
        /// </summary>
        public readonly ushort Sound;

        public LooseStyle(Color color, float alpha, float xray, int weight = 1, bool pulse = false,
            string label = null, ushort labelHue = 0, ushort sound = 0)
        {
            Color = color;
            Alpha = alpha;
            Xray = xray;
            Weight = weight;
            Pulse = pulse;
            Label = label;
            LabelHue = labelHue;
            Sound = sound;
        }

        public bool Warns => Label != null || Sound != 0;

        /// <summary>Alpha now: the style's, breathing between the palette's pulse floor and 1 when it pulses.</summary>
        public float CurrentAlpha() => Alpha * (Pulse ? AppraisalPalette.Pulse(Time.Ticks) : 1f);
    }
}
