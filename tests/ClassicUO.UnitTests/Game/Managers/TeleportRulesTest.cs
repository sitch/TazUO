// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Game.Managers;
using Xunit;

namespace ClassicUO.UnitTests.Game.Managers
{
    public class TeleportRulesTest
    {
        private sealed class FakeWorld : ITeleportWorld
        {
            public readonly Dictionary<(int, int), int> Z = new();
            public readonly Dictionary<(int, int), ushort> Ids = new();
            public readonly HashSet<(int, int)> Rock = new();
            public readonly HashSet<(int, int)> Houses = new();
            public readonly Dictionary<(int, int), List<TeleportPiece>> On = new();

            public int LandZ(int x, int y) => Z.TryGetValue((x, y), out int z) ? z : 0;
            public ushort LandId(int x, int y) => Ids.TryGetValue((x, y), out ushort id) ? id : (ushort)3;
            public bool LandImpassable(int x, int y) => Rock.Contains((x, y));
            public IReadOnlyList<TeleportPiece> Pieces(int x, int y) =>
                On.TryGetValue((x, y), out List<TeleportPiece> p) ? p : Array.Empty<TeleportPiece>();
            public bool House(int x, int y) => Houses.Contains((x, y));

            public void Add(int x, int y, TeleportPiece p)
            {
                if (!On.TryGetValue((x, y), out List<TeleportPiece> l))
                    On[(x, y)] = l = new List<TeleportPiece>();
                l.Add(p);
            }
        }

        private static TeleportPiece Wall(int z = 0, int h = 20) =>
            new(TeleportPieceKind.Static, z, h, false, true, false, true, false);

        private static TeleportPiece Floor(int z, int h = 0) =>
            new(TeleportPieceKind.Static, z, h, true, false, false, false, false);

        private static TeleportVerdict Land(FakeWorld w, int x, int y, int px = 100, int py = 100, int pz = 0)
        {
            TeleportRules.AverageZ(w, x, y, out _, out int avg, out int top);
            return TeleportRules.Judge(w, px, py, pz, x, y, avg, top + 1);
        }

        private static TeleportVerdict Piece(FakeWorld w, int x, int y, TeleportPiece p) =>
            TeleportRules.Judge(w, 100, 100, 0, x, y, p.DestinationZ, p.AimZ);

        [Fact]
        public void OpenGround_IsTakenToTwelveTiles()
        {
            var w = new FakeWorld();
            for (int x = 88; x <= 112; x++)
                for (int y = 88; y <= 112; y++)
                    Assert.Equal(TeleportVerdict.Ok, Land(w, x, y));

            Assert.Equal(TeleportVerdict.TooFar, Land(w, 113, 100));
            Assert.Equal(TeleportVerdict.TooFar, Land(w, 100, 87));
        }

        [Fact]
        public void Wall_HidesWhatIsBehindIt()
        {
            var w = new FakeWorld();
            for (int y = 80; y <= 120; y++)
                w.Add(104, y, Wall());

            Assert.Equal(TeleportVerdict.Ok, Land(w, 103, 100));
            Assert.Equal(TeleportVerdict.NoSight, Land(w, 105, 100));
            Assert.Equal(TeleportVerdict.NoSight, Land(w, 110, 104));
            // Its own tile is seen and is blocked.
            Assert.Equal(TeleportVerdict.Blocked, Land(w, 104, 100));
        }

        [Fact]
        public void RoofGrazedFromBelow_IsClear_AndOneReachedBlocks()
        {
            // Live: from (2837,802,0) a roof piece at 29 whose aim passes one under another at 29.
            var w = new FakeWorld();
            TeleportPiece roof = new(TeleportPieceKind.Static, 29, 3, false, false, false, true, false);
            w.Add(100, 109, roof);
            w.Add(100, 111, roof);

            Assert.True(TeleportRules.LineOfSight(w, 100, 100, 14, 100, 111, 31));
            Assert.Equal(TeleportVerdict.Blocked, Piece(w, 100, 111, roof));

            w.Add(100, 109, new TeleportPiece(TeleportPieceKind.Static, 28, 3, false, false, false, true, false));
            Assert.False(TeleportRules.LineOfSight(w, 100, 100, 14, 100, 111, 31));
        }

        [Fact]
        public void Fence_IsSeenAndTeleportedOver()
        {
            var w = new FakeWorld();
            for (int y = 80; y <= 120; y++)
                w.Add(104, y, new TeleportPiece(TeleportPieceKind.Static, 0, 10, false, true, false, false, false));

            Assert.Equal(TeleportVerdict.Ok, Land(w, 106, 100));
            Assert.Equal(TeleportVerdict.Blocked, Land(w, 104, 100));
        }

        [Theory]
        [InlineData(0, 9, 0, 1, 0)]   // left and right differ more: top with bottom
        [InlineData(9, 0, 1, 0, 0)]
        [InlineData(0, 2, 2, 11, 2)]  // top and bottom differ more: left with right
        [InlineData(-1, 0, 0, 0, 0)]
        [InlineData(-3, 0, 0, -2, 0)]
        public void AverageZ_FollowsTheLevellerDiagonal(int top, int left, int right, int bottom, int expected)
        {
            var w = new FakeWorld();
            w.Z[(10, 10)] = top;
            w.Z[(10, 11)] = left;
            w.Z[(11, 10)] = right;
            w.Z[(11, 11)] = bottom;
            TeleportRules.AverageZ(w, 10, 10, out int low, out int avg, out int high);

            Assert.Equal(expected, avg);
            Assert.Equal(Math.Min(Math.Min(top, left), Math.Min(right, bottom)), low);
            Assert.Equal(Math.Max(Math.Max(top, left), Math.Max(right, bottom)), high);
        }

        [Fact]
        public void RockAndWater_HoldNobodyUp()
        {
            var w = new FakeWorld();
            w.Rock.Add((103, 100));
            Assert.Equal(TeleportVerdict.Blocked, Land(w, 103, 100));

            // A dock over the water does.
            TeleportPiece dock = Floor(3);
            w.Add(103, 100, dock);
            Assert.Equal(TeleportVerdict.Ok, Piece(w, 103, 100, dock));
            Assert.Equal(TeleportVerdict.Blocked, Land(w, 103, 100));
        }

        [Fact]
        public void Table_IsStoodOn_AndStairsHalfwayUp()
        {
            var w = new FakeWorld();
            var table = new TeleportPiece(TeleportPieceKind.Static, 0, 6, true, true, false, false, false);
            w.Add(102, 100, table);
            Assert.Equal(6, table.DestinationZ);
            // Impassable: its top is no surface.
            Assert.Equal(TeleportVerdict.Blocked, Piece(w, 102, 100, table));

            var stair = new TeleportPiece(TeleportPieceKind.Static, 0, 5, true, false, true, false, false);
            w.Add(103, 100, stair);
            Assert.Equal(2, stair.DestinationZ);
            Assert.Equal(TeleportVerdict.Ok, Piece(w, 103, 100, stair));
        }

        [Fact]
        public void MovableItem_IsNoFooting()
        {
            var w = new FakeWorld();
            var crate = new TeleportPiece(TeleportPieceKind.Item, 0, 4, true, false, false, false, true);
            w.Add(102, 100, crate);
            Assert.Equal(TeleportVerdict.Blocked, Piece(w, 102, 100, crate));

            var locked = new TeleportPiece(TeleportPieceKind.Item, 0, 4, true, false, false, false, false);
            w.Add(103, 100, locked);
            Assert.Equal(TeleportVerdict.Ok, Piece(w, 103, 100, locked));
        }

        [Fact]
        public void Mobile_BlocksItsTile_ButNotTheFloorAbove()
        {
            var w = new FakeWorld();
            w.Add(102, 100, new TeleportPiece(TeleportPieceKind.Mobile, 0, 16, false, false, false, false, false));
            Assert.Equal(TeleportVerdict.Blocked, Land(w, 102, 100));

            TeleportPiece loft = Floor(20);
            w.Add(102, 100, loft);
            Assert.True(TeleportRules.CanFit(w, 102, 100, loft.DestinationZ));
        }

        [Fact]
        public void Creature_IsJudgedByRangeAndSightBeforeItsFooting()
        {
            // As a bull frog swimming under Papua's floor: "Target cannot be seen", not "blocked".
            var frog = new TeleportPiece(TeleportPieceKind.Mobile, -40, 16, false, false, false, false, false);
            var w = new FakeWorld();
            w.Add(104, 100, frog);
            Assert.Equal(TeleportVerdict.NoSight, Piece(w, 104, 100, frog));

            var near = new TeleportPiece(TeleportPieceKind.Mobile, 0, 16, false, false, false, false, false);
            w.Add(102, 100, near);
            Assert.Equal(TeleportVerdict.Blocked, Piece(w, 102, 100, near));
            Assert.Equal(TeleportVerdict.TooFar, Piece(w, 113, 100, near));
        }

        [Fact]
        public void LowCeiling_LeavesNoRoom()
        {
            var w = new FakeWorld();
            w.Add(102, 100, Floor(10));
            Assert.False(TeleportRules.CanFit(w, 102, 100, 0));
            w.On.Clear();
            w.Add(102, 100, Floor(20));
            Assert.True(TeleportRules.CanFit(w, 102, 100, 0));
        }

        [Fact]
        public void House_IsRefusedLast()
        {
            var w = new FakeWorld();
            w.Houses.Add((102, 100));
            Assert.Equal(TeleportVerdict.House, Land(w, 102, 100));
            w.Rock.Add((102, 100));
            Assert.Equal(TeleportVerdict.Blocked, Land(w, 102, 100));
        }

        [Fact]
        public void Ridge_HidesTheFarSide()
        {
            var w = new FakeWorld();
            for (int y = 80; y <= 120; y++)
                w.Z[(104, y)] = 30;

            Assert.Equal(TeleportVerdict.NoSight, Land(w, 108, 100));
            Assert.Equal(TeleportVerdict.Ok, Land(w, 101, 100));
        }

        [Fact]
        public void CaveGround_IsNotThere()
        {
            var w = new FakeWorld();
            for (int x = 95; x <= 110; x++)
                for (int y = 95; y <= 110; y++)
                {
                    w.Ids[(x, y)] = 2;
                    w.Z[(x, y)] = 5;
                    w.Add(x, y, Floor(0));
                }

            Assert.Equal(TeleportVerdict.Ok, Piece(w, 105, 100, Floor(0)));
            Assert.Equal(TeleportVerdict.Blocked, Land(w, 105, 100));
        }

        [Fact]
        public void Void_StopsSightOnlyWhenBare()
        {
            var w = new FakeWorld();
            w.Ids[(103, 100)] = 0x244;
            Assert.Equal(TeleportVerdict.NoSight, Land(w, 106, 100));
            w.Add(103, 100, Floor(0));
            Assert.Equal(TeleportVerdict.Ok, Land(w, 106, 100));
        }

        [Fact]
        public void Sight_IsTheSameBothWays_OnBareGround()
        {
            var w = new FakeWorld();
            w.Add(103, 102, Wall());
            for (int x = 95; x <= 110; x++)
                for (int y = 95; y <= 110; y++)
                    if ((x, y) != (103, 102))
                        Assert.Equal(
                            TeleportRules.LineOfSight(w, 100, 100, 14, x, y, 14),
                            TeleportRules.LineOfSight(w, x, y, 14, 100, 100, 14));
        }

        [Theory]
        [InlineData(0f, 1f)]
        [InlineData(15f, 0.5f)]
        [InlineData(30f, 0f)]
        [InlineData(34f, 0f)]   // the server may hold it this long
        public void Remaining_FallsOverTheServersThirtySeconds(float age, float expected) =>
            Assert.Equal(expected, TeleportTargets.RemainingAt(age), 3);

        [Theory]
        [InlineData("That location is blocked.", "blocked")]
        [InlineData("Target cannot be seen.", "nosight")]
        [InlineData("That is too far away.", "toofar")]
        [InlineData("Cannot teleport to that spot.", "house")]
        [InlineData("The spell fizzles.", null)]
        public void Outcome_IsReadFromTheMessage(string text, string expected) =>
            Assert.Equal(expected, TeleportTargets.OutcomeOf(text));

        [Theory]
        [InlineData("The spell fizzles.", true)]
        [InlineData("Your concentration is disturbed, thus ruining thy spell.", true)]
        [InlineData("Insufficient mana for this spell.", true)]
        [InlineData("Target cannot be seen.", false)]
        public void Cast_EndsOnTheShardsWords(string text, bool ends) =>
            Assert.Equal(ends, TeleportTargets.EndsCast(text));

        // ── Climbs ──────────────────────────────────────────────────────

        private static List<TeleportClimbs.Climb> Climb(FakeWorld w, float detour, params TeleportClimbs.Stand[] stands)
        {
            var found = new List<TeleportClimbs.Climb>();
            var spots = new[] { new TeleportSecrets.Spot(120, 100, 20, -1, detour, false) };

            foreach (bool _ in TeleportClimbs.Search(w, spots, new[] { 21 }, stands, found)) { }

            return found;
        }

        [Fact]
        public void Climb_IsFromTheNearestTileThatSeesTheRoof()
        {
            var w = new FakeWorld();
            w.Add(114, 100, Wall(0, 60));
            var near = new TeleportClimbs.Stand(109, 100, 0, 9);
            var blind = new TeleportClimbs.Stand(112, 100, 0, 12);
            var seeing = new TeleportClimbs.Stand(112, 104, 0, 16);

            TeleportClimbs.Climb c = Assert.Single(Climb(w, 1f, near, blind, seeing, new TeleportClimbs.Stand(116, 100, 0, 30)));
            Assert.Equal(seeing, c.From);
            Assert.Equal((120, 100, 20), (c.X, c.Y, c.Z));
        }

        [Fact]
        public void Climb_IsNotSoughtForABuildingInReach_NorWithNowhereToStand()
        {
            Assert.Empty(Climb(new FakeWorld(), 0f, new TeleportClimbs.Stand(112, 104, 0, 16)));
            Assert.Empty(Climb(new FakeWorld(), 1f));
        }
    }
}
