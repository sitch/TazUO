// SPDX-License-Identifier: BSD-2-Clause

using System.Text.Json;
using ClassicUO.Game.Managers.SpellVisualRange;
using Xunit;

namespace ClassicUO.UnitTests.Game.Managers
{
    public class SpellRangeInfoTimingsTest
    {
        private static SpellRangeInfo Teleport() => new() { ID = 22, Name = "Teleport", School = "Magery" };

        [Fact]
        public void Readers_see_the_shards_timings_and_the_save_keeps_the_players_own()
        {
            SpellRangeInfo spell = Teleport();
            spell.CastTime = 1.0;
            spell.RecoveryTime = 0.5;
            spell.ShardCastTime = 1.1;
            spell.ShardRecoveryTime = 0.7;

            Assert.Equal(1.1, spell.CastTime);
            Assert.Equal(0.7, spell.RecoveryTime);

            using JsonDocument saved = JsonDocument.Parse(JsonSerializer.Serialize(spell, SpellRangeInfoJsonContext.Default.SpellRangeInfo));

            Assert.Equal(1.0, saved.RootElement.GetProperty("CastTime").GetDouble());
            Assert.Equal(0.5, saved.RootElement.GetProperty("RecoveryTime").GetDouble());
            Assert.False(saved.RootElement.TryGetProperty("ShardCastTime", out _));
        }

        [Fact]
        public void A_saved_file_loads_as_the_players_own_and_the_overlay_comes_off_with_the_option()
        {
            SpellRangeInfo spell = JsonSerializer.Deserialize("{\"ID\":22,\"CastTime\":1.5,\"RecoveryTime\":0.25}", SpellRangeInfoJsonContext.Default.SpellRangeInfo);

            Assert.Equal(1.5, spell.CastTime);
            Assert.Equal(0.25, spell.RecoveryTime);

            spell.ShardCastTime = 2.0;
            Assert.Equal(2.0, spell.CastTime);

            spell.ShardCastTime = null;
            Assert.Equal(1.5, spell.CastTime);
        }
    }
}
