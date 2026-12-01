// SPDX-License-Identifier: BSD-2-Clause

using System.Collections.Generic;
using ClassicUO.Game.Managers;
using Xunit;

namespace ClassicUO.UnitTests.Game.Managers
{
    public class TeleportSecretsTest
    {
        private static TeleportSecrets.Spot At(int x, int y, int z = 0, int walk = 4, float detour = 0f, bool hidden = false) =>
            new(x, y, z, walk, detour, hidden);

        [Fact]
        public void OpenFloor_IsNoSecret() =>
            Assert.Equal(new[] { TeleportSecret.None }, TeleportSecrets.Classify(new[] { At(1, 1) }));

        [Fact]
        public void FewTilesNobodyWalksTo_AreALedge_AFieldIsNot()
        {
            var spots = new List<TeleportSecrets.Spot> { At(50, 50, 30, -1, 1f), At(51, 51, 30, -1, 1f) };
            for (int x = 0; x < 4; x++)
                for (int y = 0; y < 4; y++)
                    spots.Add(At(x, y, 0, -1, 1f));

            TeleportSecret[] got = TeleportSecrets.Classify(spots);
            Assert.Equal(TeleportSecret.Ledge, got[0]);
            Assert.Equal(TeleportSecret.Ledge, got[1]);
            Assert.All(got[2..], s => Assert.Equal(TeleportSecret.None, s));
        }

        [Fact]
        public void Hidden_CountsWhenItIsFarRound()
        {
            TeleportSecret[] got = TeleportSecrets.Classify(new[]
            {
                At(1, 1, hidden: true), At(5, 5, walk: 30, detour: 0.9f, hidden: true), At(9, 9, walk: 30, detour: 0.9f),
            });
            Assert.Equal(new[] { TeleportSecret.None, TeleportSecret.Hidden, TeleportSecret.Gap }, got);
        }

        [Fact]
        public void TheEndOfAStrip_IsNoGap()
        {
            var spots = new[] { At(1, 1), At(2, 1, walk: 30, detour: 0.6f) };
            Assert.All(TeleportSecrets.Classify(spots), s => Assert.Equal(TeleportSecret.None, s));
        }

        [Fact]
        public void AFieldALongWayRound_IsInPlainSight()
        {
            var spots = new List<TeleportSecrets.Spot>();
            for (int x = 0; x < 4; x++)
                for (int y = 0; y < 4; y++)
                    spots.Add(At(x, y, walk: 30, detour: 0.9f));

            Assert.All(TeleportSecrets.Classify(spots), s => Assert.Equal(TeleportSecret.None, s));
        }

        [Fact]
        public void ABuilding_IsOneHoweverLargeOrSmall()
        {
            var spots = new List<TeleportSecrets.Spot> { new(50, 50, 30, -1, 1f, true, true) };
            for (int x = 0; x < 4; x++)
                for (int y = 0; y < 4; y++)
                    spots.Add(new(x, y, 20, -1, 1f, false, true));

            Assert.All(TeleportSecrets.Classify(spots), s => Assert.Equal(TeleportSecret.Building, s));
        }

        [Fact]
        public void Patches_JoinByCornersOnOneLevel_AndTheStarIsInTheMiddle()
        {
            var spots = new[] { At(0, 0), At(1, 1), At(2, 2), At(1, 1, 20), At(9, 9) };
            List<List<int>> patches = TeleportSecrets.Patches(spots, _ => true);
            Assert.Equal(3, patches.Count);
            Assert.Equal(1, TeleportSecrets.Middle(spots, patches[0]));
        }
    }
}
