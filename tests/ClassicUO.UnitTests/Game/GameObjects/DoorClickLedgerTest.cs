using ClassicUO.Game.GameObjects;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.GameObjects
{
    /// <summary>
    /// The auto-open's memory of the doors it clicked: debounce, the backoff on a door that
    /// stayed shut, and which open doors are the client's to close.
    /// </summary>
    public class DoorClickLedgerTest
    {
        private const uint DOOR = 0x40000001;
        private const uint OTHER = 0x40000002;
        private const uint T0 = 50_000;

        [Fact]
        public void AClickHoldsTheSameDoorForTheDebounceOnly()
        {
            var ledger = new DoorClickLedger();
            ledger.Clicked(DOOR, T0, closing: false);

            ledger.IsHeld(DOOR, T0 + 999).Should().BeTrue();
            ledger.IsHeld(OTHER, T0 + 999).Should().BeFalse("the debounce is per door");
        }

        [Fact]
        public void TheGlobalGateIsOneClickWideForEveryDoor()
        {
            var ledger = new DoorClickLedger();
            ledger.IsGloballyLimited(T0).Should().BeFalse("nothing clicked yet");

            ledger.Clicked(DOOR, T0, closing: false);

            ledger.IsGloballyLimited(T0 + 299).Should().BeTrue();
            ledger.IsGloballyLimited(T0 + 300).Should().BeFalse();
        }

        [Fact]
        public void ADoorThatStaysShutIsLeftAloneForAFewSecondsThenTriedAgain()
        {
            var ledger = new DoorClickLedger();
            ledger.Clicked(DOOR, T0, closing: false);

            ledger.IsHeld(DOOR, T0 + DoorClickLedger.REOPEN_COOLDOWN_MS).Should().BeTrue("locked: the confirm window passed, still shut");
            ledger.IsHeld(DOOR, T0 + DoorClickLedger.UNOPENED_BACKOFF_MS - 1).Should().BeTrue();
            ledger.IsHeld(DOOR, T0 + DoorClickLedger.UNOPENED_BACKOFF_MS).Should().BeFalse();
        }

        [Fact]
        public void ADoorSeenOpenIsNotBackedOffAndIsMineWithinTheConfirmWindow()
        {
            var ledger = new DoorClickLedger();
            ledger.Clicked(DOOR, T0, closing: false);

            ledger.Updated(DOOR, isOpen: true, T0 + 400);

            ledger.IsMine(DOOR, T0 + 401).Should().BeTrue();
            ledger.IsHeld(DOOR, T0 + 2000).Should().BeFalse("it opened; a later close may be clicked again");
        }

        [Fact]
        public void ADoorSeenOpenAfterTheConfirmWindowIsSomeoneElses()
        {
            var ledger = new DoorClickLedger();
            ledger.Clicked(DOOR, T0, closing: false);

            ledger.Updated(DOOR, isOpen: true, T0 + DoorClickLedger.OPEN_CONFIRM_MS + 1);

            ledger.IsMine(DOOR, T0 + 2000).Should().BeFalse();
            ledger.IsHeld(DOOR, T0 + 2000).Should().BeFalse("the pending open is spent: nothing left to back off from");
        }

        [Fact]
        public void ADoorNeverClickedByUsIsNotMine()
        {
            var ledger = new DoorClickLedger();

            ledger.Updated(DOOR, isOpen: true, T0);

            ledger.IsMine(DOOR, T0).Should().BeFalse();
        }

        [Fact]
        public void OwnershipEndsWhenTheDoorIsSeenShutOrAfterTheSafetyNet()
        {
            var ledger = new DoorClickLedger();
            ledger.Clicked(DOOR, T0, closing: false);
            ledger.Updated(DOOR, isOpen: true, T0 + 100);
            ledger.IsMine(DOOR, T0 + DoorClickLedger.OWNED_MS + 99).Should().BeTrue();
            ledger.IsMine(DOOR, T0 + DoorClickLedger.OWNED_MS + 100).Should().BeFalse("ServUO shuts it by itself after 20 s");

            ledger.Clicked(OTHER, T0, closing: false);
            ledger.Updated(OTHER, isOpen: true, T0 + 100);
            ledger.Updated(OTHER, isOpen: false, T0 + 200);
            ledger.IsMine(OTHER, T0 + 300).Should().BeFalse();
        }

        [Fact]
        public void ClosingADoorGivesItUp()
        {
            var ledger = new DoorClickLedger();
            ledger.Clicked(DOOR, T0, closing: false);
            ledger.Updated(DOOR, isOpen: true, T0 + 100);

            ledger.Clicked(DOOR, T0 + 5000, closing: true);

            ledger.IsMine(DOOR, T0 + 5001).Should().BeFalse();
            ledger.IsHeld(DOOR, T0 + 5001).Should().BeTrue("debounced like any click");
            ledger.IsHeld(DOOR, T0 + 7000).Should().BeFalse("a close leaves no pending open to back off from");
        }

        [Fact]
        public void ManyDoorsDoNotLeakEntries()
        {
            var ledger = new DoorClickLedger();

            for (uint i = 0; i < 200; i++)
                ledger.Clicked(0x40001000 + i, T0 + i * 10, closing: false);

            // Far later every entry is stale: the next click trims them and the old ones are free.
            ledger.Clicked(DOOR, T0 + 100_000, closing: false);

            ledger.IsHeld(0x40001000, T0 + 100_001).Should().BeFalse();
            ledger.IsHeld(DOOR, T0 + 100_001).Should().BeTrue();
        }
    }
}
