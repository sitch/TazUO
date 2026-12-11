// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Game.Managers;
using Xunit;

namespace ClassicUO.UnitTests.Game.Managers
{
    public class TeleportChangeGateTest
    {
        private ulong _reading;
        private int _reads;

        private ulong Read()
        {
            _reads++;
            return _reading;
        }

        [Fact]
        public void An_unchanged_world_is_never_redone_and_is_read_no_oftener_than_the_scan()
        {
            var gate = new TeleportChangeGate(250, 1500);
            gate.Accept(7);
            _reading = 7;

            for (uint now = 10_000; now < 20_000; now += 16)
                Assert.False(gate.Due(now, 0, Read));

            Assert.True(_reads <= 10_000 / 250 + 1);
        }

        [Fact]
        public void A_change_is_redone_and_then_not_again_until_it_changes_again()
        {
            var gate = new TeleportChangeGate(250, 1500);
            gate.Accept(7);
            _reading = 8;

            Assert.True(gate.Due(10_000, 0, Read));
            gate.Accept(8);
            Assert.False(gate.Due(10_300, 10_000, Read));
            Assert.False(gate.Due(12_000, 10_000, Read));
        }

        [Fact]
        public void A_change_inside_the_gap_waits_for_it_and_is_not_lost()
        {
            var gate = new TeleportChangeGate(250, 1500);
            gate.Accept(7);
            _reading = 8;

            Assert.False(gate.Due(10_300, 10_000, Read));   // 300 ms after the last redo
            Assert.False(gate.Due(11_000, 10_000, Read));
            Assert.True(gate.Due(11_600, 10_000, Read));    // the gap is over, and it is still different
        }
    }
}
