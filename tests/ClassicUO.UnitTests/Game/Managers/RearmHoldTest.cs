using ClassicUO.Game.Data;
using ClassicUO.Game.Managers;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.Managers
{
    /// <summary>
    /// The auto-unequip's hold on the armaments it took off: idle, off, waiting on a cast, re-arming.
    /// </summary>
    public class RearmHoldTest
    {
        private static readonly Armament Sword = new(0x40000001, Layer.OneHanded);
        private static readonly Armament Shield = new(0x40000002, Layer.TwoHanded);

        private static Rearm RearmOf(params Armament[] arms)
        {
            var rearm = new Rearm(arms.Length);
            foreach (Armament arm in arms)
                rearm.Items.Add(new ObjectActionQueueItem(() => { }, _ => rearm.ItemDone()));

            return rearm;
        }

        [Fact]
        public void ANewHoldIsIdleAndHoldsNothing()
        {
            var hold = new RearmHold();

            hold.Phase.Should().Be(RearmPhase.Idle);
            hold.IsHolding.Should().BeFalse();
        }

        [Fact]
        public void DisarmingNothingKeepsItIdle()
        {
            var hold = new RearmHold();

            hold.Disarm([]);

            hold.Phase.Should().Be(RearmPhase.Idle);
        }

        [Fact]
        public void DisarmingHoldsEachArmamentOnce()
        {
            var hold = new RearmHold();

            hold.Disarm([Sword]);
            hold.Disarm([Sword, Shield]);

            hold.Phase.Should().Be(RearmPhase.Disarmed);
            hold.IsHolding.Should().BeTrue();
            hold.Held.Should().Equal(Sword, Shield);
        }

        [Fact]
        public void ASpellKeepsTheArmamentsOffUntilItsCastIsOver()
        {
            var hold = new RearmHold();
            hold.Disarm([Sword]);

            hold.AwaitCast();

            hold.Phase.Should().Be(RearmPhase.WaitingForCast);
            hold.IsHolding.Should().BeTrue();
        }

        [Fact]
        public void AwaitingACastWithNothingHeldDoesNothing()
        {
            var hold = new RearmHold();

            hold.AwaitCast();

            hold.Phase.Should().Be(RearmPhase.Idle);
        }

        [Fact]
        public void TheHoldEndsWhenEveryQueuedItemHasRunOrBeenDropped()
        {
            var hold = new RearmHold();
            hold.Disarm([Sword, Shield]);
            Rearm rearm = RearmOf(Sword, Shield);
            hold.BeginRearm(rearm);

            hold.Phase.Should().Be(RearmPhase.Rearming);
            hold.IsRearmDone.Should().BeFalse();

            rearm.ItemDone();
            hold.IsRearmDone.Should().BeFalse();

            rearm.ItemDone();
            hold.IsRearmDone.Should().BeTrue();

            hold.Release();

            hold.Phase.Should().Be(RearmPhase.Idle);
            hold.Held.Should().BeEmpty();
            hold.IsRearmDone.Should().BeFalse("there is no re-arm left to be done");
        }

        [Fact]
        public void ACastDuringTheRearmCancelsItAndKeepsTheArmamentsHeld()
        {
            var hold = new RearmHold();
            hold.Disarm([Sword]);
            Rearm rearm = RearmOf(Sword);
            hold.BeginRearm(rearm);

            hold.CancelRearm();

            rearm.Items.Should().OnlyContain(item => item.Canceled);
            hold.Rearm.Should().BeNull();
            hold.Phase.Should().Be(RearmPhase.Disarmed);
            hold.Held.Should().Equal(Sword);
            hold.IsHolding.Should().BeTrue("a cast made now must still be intercepted");
        }

        [Fact]
        public void CancelingTheRearmOfAHoldWaitingOnACastKeepsItWaiting()
        {
            var hold = new RearmHold();
            hold.Disarm([Sword]);
            hold.AwaitCast();

            hold.CancelRearm();

            hold.Phase.Should().Be(RearmPhase.WaitingForCast);
        }

        [Fact]
        public void AbortingGivesBackWhatWasHeldAndEndsTheHold()
        {
            var hold = new RearmHold();
            hold.Disarm([Sword, Shield]);
            Rearm rearm = RearmOf(Sword, Shield);
            hold.BeginRearm(rearm);

            Armament[] held = hold.Abort();

            held.Should().Equal(Sword, Shield);
            rearm.Items.Should().OnlyContain(item => item.Canceled);
            hold.Phase.Should().Be(RearmPhase.Idle);
            hold.Held.Should().BeEmpty();
        }

        [Fact]
        public void AbortingAnIdleHoldGivesNothing()
        {
            new RearmHold().Abort().Should().BeEmpty();
        }

        [Fact]
        public void ACanceledItemIsSeenCanceledByTheQueue()
        {
            var item = new ObjectActionQueueItem(() => { });

            item.Canceled.Should().BeFalse();
            item.SetCanceled();

            item.Canceled.Should().BeTrue();
        }
    }
}
