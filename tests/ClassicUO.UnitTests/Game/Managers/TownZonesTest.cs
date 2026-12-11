// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.IO;
using ClassicUO.Game.Managers;
using Xunit;

namespace ClassicUO.UnitTests.Game.Managers
{
    [Collection("TownZones")]
    public class TownZonesTest : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "townzones-" + Guid.NewGuid().ToString("N"));

        public TownZonesTest() => Directory.CreateDirectory(_dir);

        public void Dispose() => Directory.Delete(_dir, true);

        private string Write(string name, string json, DateTime mtime)
        {
            string path = Path.Combine(_dir, name);
            File.WriteAllText(path, json);
            File.SetLastWriteTimeUtc(path, mtime);
            return path;
        }

        private const string Good = "{\"MapIndex\":1,\"Zones\":[{\"Polygon\":[[0,0],[10,0],[10,10],[0,10]]},{\"Polygon\":[[0,0],[1,1]]}]}";

        [Fact]
        public void A_good_file_gives_its_zones_and_a_zone_with_two_corners_is_dropped()
        {
            string path = Write("good.json", Good, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));

            TownZones.Refresh(path);

            Assert.Equal(1, TownZones.ZoneCount);
        }

        [Fact]
        public void A_malformed_file_is_parsed_once_and_again_only_when_it_changes()
        {
            var first = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc);
            string path = Write("bad.json", "{ not json", first);

            int before = TownZones.Parses;
            TownZones.Refresh(path);
            TownZones.Refresh(path);
            TownZones.Refresh(path);

            Assert.Equal(before + 1, TownZones.Parses);
            Assert.Equal(0, TownZones.ZoneCount);

            Write("bad.json", Good, first.AddMinutes(1));
            TownZones.Refresh(path);

            Assert.Equal(before + 2, TownZones.Parses);
            Assert.Equal(1, TownZones.ZoneCount);
        }
    }
}
