using ClassicUO.Game.Data;
using System;
using System.Linq;
using System.Text.Json.Serialization;

namespace ClassicUO.Game.Managers.SpellVisualRange;

/// <summary>
/// Encapsulates spell range, cast time, recovery time, and visual indicator configuration for a spell.
/// </summary>
public class SpellRangeInfo
{
    public int ID { get; set; } = -1;
    public string Name { get; set; } = "";
    public string PowerWords { get; set; } = "";
    public int CursorSize { get; set; } = 0;
    public int CastRange { get; set; } = 1;
    public ushort Hue { get; set; } = 32;
    public ushort CursorHue { get; set; } = 10;
    public int MaxDuration { get; set; } = 10;
    public bool IsLinear { get; set; } = false;

    private double _castTime;
    private double _recoveryTime;

    /// <summary>
    /// Seconds to cast: the shard's measured time while <see cref="ShardCastTime"/> is set, else the
    /// player's own. Setting it sets the player's own, which is all that is saved
    /// (<see cref="SavedCastTime"/>).
    /// </summary>
    [JsonIgnore]
    public double CastTime
    {
        get => ShardCastTime ?? _castTime;
        set => _castTime = value;
    }

    /// <summary>The player's own cast time, as saved; never the shard's overlay.</summary>
    [JsonPropertyName("CastTime")]
    public double SavedCastTime
    {
        get => _castTime;
        set => _castTime = value;
    }

    /// <summary>The shard's cast time for this spell, set by <see cref="ShardSpellTimings"/>; never saved.</summary>
    [JsonIgnore]
    public double? ShardCastTime { get; set; }
    public bool ShowCastRangeDuringCasting { get; set; } = false;
    public bool FreezeCharacterWhileCasting { get; set; } = false;
    public bool ExpectTargetCursor { get; set; } = false;

    /// <summary>As <see cref="CastTime"/>, for the time to recover after the cast.</summary>
    [JsonIgnore]
    public double RecoveryTime
    {
        get => ShardRecoveryTime ?? _recoveryTime;
        set => _recoveryTime = value;
    }

    /// <summary>The player's own recovery time, as saved; never the shard's overlay.</summary>
    [JsonPropertyName("RecoveryTime")]
    public double SavedRecoveryTime
    {
        get => _recoveryTime;
        set => _recoveryTime = value;
    }

    /// <summary>The shard's recovery time for this spell, set by <see cref="ShardSpellTimings"/>; never saved.</summary>
    [JsonIgnore]
    public double? ShardRecoveryTime { get; set; }
    public string School { get; set; } = "";
    public int MaxFasterCasting { get; set; } = 0;
    public int MaxFasterCastRecovery { get; set; } = 0;
    public bool? CapChivalryFasterCasting { get; set; } = null;

    private int? _mageryIndex;
    private int? _mysticismIndex;
    private World World => Client.Game.UO.World;
    private const float CHIVALRY_SKILL_THRESHOLD = 70.0f;

    public SpellRangeInfo() { }

    public static SpellRangeInfo FromSpellDef(SpellDefinition spell) => new SpellRangeInfo() { ID = spell.ID, Name = spell.Name, PowerWords = spell.PowerWords };

    /// <summary>
    /// Calculates the effective cast time for this spell, accounting for the player's Faster Casting stat
    /// and any school-specific caps (e.g., Chivalry with Magery/Mysticism requirements).
    /// </summary>
    /// <returns>The effective cast time in seconds, with a minimum of 0.25 seconds.</returns>
    public double GetEffectiveCastTime()
    {
        if (World?.Player == null)
            return CastTime;

        int maxFasterCasting = MaxFasterCasting;
        if (School == "Chivalry" && CapChivalryFasterCasting == true)
        {
            _mageryIndex ??= World.Player.Skills.FirstOrDefault(x => x.Name == "Magery")?.Index;
            _mysticismIndex ??= World.Player.Skills.FirstOrDefault(x => x.Name == "Mysticism")?.Index;

            float mageryValue = _mageryIndex.HasValue ? World.Player.Skills[_mageryIndex.Value].Value : 0;
            float mysticismValue = _mysticismIndex.HasValue ? World.Player.Skills[_mysticismIndex.Value].Value : 0;
            maxFasterCasting = mageryValue > CHIVALRY_SKILL_THRESHOLD || mysticismValue > CHIVALRY_SKILL_THRESHOLD ? 2 : 4;
        }

        int fasterCasting = Math.Min(World.Player.FasterCasting, maxFasterCasting);
        double time = CastTime - (0.25 * fasterCasting);
        return time < 0.25 ? 0.25 : time;
    }

    /// <summary>
    /// Calculates the effective recovery time for this spell, accounting for the player's Faster Cast Recovery stat.
    /// </summary>
    /// <returns>The effective recovery time in seconds, with a minimum of 0 seconds.</returns>
    public double GetEffectiveRecoveryTime()
    {
        if (World?.Player == null)
            return RecoveryTime;

        int fasterCastRecovery = Math.Min(World.Player.FasterCastRecovery, MaxFasterCastRecovery);
        double time = RecoveryTime - (0.25 * fasterCastRecovery);
        return time < 0 ? 0 : time;
    }
}

[JsonSerializable(typeof(SpellRangeInfo))]
[JsonSerializable(typeof(SpellRangeInfo[]))]
public partial class SpellRangeInfoJsonContext : JsonSerializerContext
{
}
