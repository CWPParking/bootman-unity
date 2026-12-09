using System.Collections.Generic;
using System.Linq;
using Bootman.Domain;
using NUnit.Framework;

namespace Bootman.QaTests
{
    /// <summary>QA attacks on the lucky wheel, scratch tickets and ticket drops.</summary>
    public class QaLuckTests
    {
        sealed class Fixed : IRandom { public double V; public Fixed(double v) { V = v; } public double Next01() => V; }
        const long T0 = 1_800_000_000_000;
        static GameState Started() { var s = PatrolEngine.Fresh(); PatrolEngine.StartShift(s); return s; }
        static void Ok(GameState s, string step) => Assert.IsNull(PatrolEngine.Validate(s), step);
        bool _purchases;
        // GAME_REQUIREMENTS: found tickets only. The old purchase rule stays behind a static switch; these attacks turn it on.
        [SetUp] public void Enable() { _purchases = ScratchTickets.PurchasesEnabled; ScratchTickets.PurchasesEnabled = true; }
        [TearDown] public void Restore() => ScratchTickets.PurchasesEnabled = _purchases;

        [Test]
        public void TicketsCannotBeBoughtByDefault()
        {
            ScratchTickets.PurchasesEnabled = false; var s = Started(); int c = s.Credits;
            Assert.AreEqual("disabled", ScratchTickets.Buy(s, T0, new Fixed(.1)).Reason); Assert.AreEqual(c, s.Credits);
            Assert.IsFalse(ScratchTickets.Available(s, T0).Ready); Ok(s, "nothing bought");
        }

        [Test]
        public void WheelSpinsOncePerMinuteAndSurvivesClockRollback()
        {
            var s = Started(); int c = s.Credits;
            var a = LuckyBreak.Spin(s, T0, new Fixed(.85)); Assert.IsTrue(a.Ok); Assert.AreEqual(c + a.Credits, s.Credits); Ok(s, "spin");
            Assert.AreEqual("cooldown", LuckyBreak.Spin(s, T0 + 59_999, new Fixed(.85)).Reason);
            Assert.AreEqual("cooldown", LuckyBreak.Spin(s, T0 - 10 * 60_000, new Fixed(.85)).Reason, "clock turned back");
            Assert.AreEqual("clock", LuckyBreak.Spin(s, -1, new Fixed(.85)).Reason);
            Ok(s, "after refusals");
            Assert.IsTrue(LuckyBreak.Spin(s, T0 + 60_000, new Fixed(.95), "spin-2").Ok);
            Assert.AreEqual("duplicate", LuckyBreak.Spin(s, T0 + 999_999, new Fixed(.95), "spin-2").Reason);
            Ok(s, "second spin");
            s.Credits += 10; Assert.IsNotNull(PatrolEngine.Validate(s), "wallet edited after spins");
        }

        [Test]
        public void ScratchRevealPaysOnceAndNeedsFortyPercent()
        {
            var s = Started(); int c = s.Credits;
            Assert.IsTrue(ScratchTickets.Buy(s, T0, new Fixed(.995)).Ok); Assert.AreEqual(c - ScratchTickets.Price, s.Credits); Ok(s, "bought");
            var part = ScratchTickets.Scratch(s, Enumerable.Range(0, ScratchTickets.RevealCells - 1)); Assert.IsFalse(part.NewlyRevealed); Ok(s, "partly scratched");
            Assert.IsFalse(ScratchTickets.Scratch(s, new[] { -1 }).Ok); Assert.IsFalse(ScratchTickets.Scratch(s, new[] { ScratchTickets.Cells }).Ok);
            Assert.IsFalse(ScratchTickets.Scratch(s, Enumerable.Range(0, ScratchTickets.RevealCells - 1)).Changed, "same cells again change nothing");
            var r = ScratchTickets.Scratch(s, new[] { ScratchTickets.RevealCells - 1 }); Assert.IsTrue(r.NewlyRevealed);
            Assert.AreEqual(250, r.Credits, "top 1% prize for roll .995"); int after = s.Credits;
            Assert.IsFalse(ScratchTickets.Reveal(s).Ok); Assert.IsFalse(ScratchTickets.Scratch(s, new[] { 300 }).Ok);
            Assert.AreEqual(after, s.Credits, "double reveal pays nothing"); Ok(s, "revealed");
            Assert.AreEqual("cooldown", ScratchTickets.Buy(s, T0 - 5_000_000, new Fixed(.1)).Reason, "rollback");
        }

        [Test]
        public void PrizeOddsMatchTheDisclosedTable()
        {
            int[] seen = new int[ScratchTickets.Prizes.Length];
            for (int i = 0; i < 10000; i++)
            {
                var s = Started(); ScratchTickets.Buy(s, T0, new Fixed((i + .5) / 10000)); seen[s.Scratch.Active.PrizeIndex]++;
            }
            for (int i = 0; i < seen.Length; i++) Assert.AreEqual(ScratchTickets.Prizes[i].chance * 100, seen[i], "prize " + i);
        }

        /// <summary>Bootman boots one violation in his lot and settles every booted car there.</summary>
        static void BootOneAndSettle(GameState s, IRandom r, int n)
        {
            var j = s.JobsIn().FirstOrDefault(x => x.Status == JobStatus.Parked && PatrolEngine.Profile(x).Eligible);
            if (j == null) { j = s.JobsIn().First(x => x.Status == JobStatus.Vacant && !(s.Arrival.Active && s.Arrival.SlotId == x.SlotId)); j.Status = JobStatus.Parked; j.Vehicle.CaseId = "unpaid"; j.Inspected = false; }
            PatrolEngine.Inspect(s, j.SlotId); Assert.IsTrue(PatrolEngine.Install(s, j.SlotId), "boot " + n);
            foreach (var b in s.JobsIn().Where(x => x.Status == JobStatus.Booted).ToList())
            {
                for (int k = 0; k < 40 && b.Wait > 0; k++) { if (s.Remaining <= 30) s.Remaining = Rules.ShiftSeconds; PatrolEngine.Tick(s, 1, r); }
                var c = b.Customer; if (c.NeedsGreeting) PatrolEngine.Greet(s, b.SlotId);
                if (c.CrashCase) { PatrolEngine.RecordCrash(s, b.SlotId); PatrolEngine.AcknowledgeCrash(s, b.SlotId); }
                Appeals.Prepare(s, b.SlotId, r); if (Appeals.Pending(b.Customer)) Appeals.Answer(s, b.SlotId, false);
                PatrolEngine.Collect(s, b.SlotId, r);
            }
            Ok(s, "boot " + n);
        }

        static GameState WithDrop(out TicketDrop drop)
        {
            var s = Started(); ShopRules.ApplyFastPass(s, "grant-luck"); var r = new SystemRandom(3); drop = null;
            for (int n = 1; n <= TicketDrops.Min && drop == null; n++) { BootOneAndSettle(s, r, n); drop = TicketDrops.In(s).FirstOrDefault(); }
            Assert.IsNotNull(drop, "the first ticket drops at the 5th booted car"); Assert.AreEqual(TicketDrops.Min, s.TicketDrops.LastAt);
            return s;
        }

        [Test]
        public void TicketsDropAtTheFifthBootThenTenToFifteenApartThenFifteenToTwenty()
        {
            var s = Started(); ShopRules.ApplyFastPass(s, "grant-luck"); var r = new SystemRandom(5); var at = new List<int>();
            for (int n = 1; n <= 120; n++)
            {
                int earned = s.TicketDrops.Earned; BootOneAndSettle(s, r, n);
                if (s.TicketDrops.Earned != earned) { Assert.AreEqual(earned + 1, s.TicketDrops.Earned, "one ticket per boot"); at.Add(s.TicketDrops.Booted); }
            }
            TestContext.Out.WriteLine("tickets at booted cars: " + string.Join(", ", at));
            Assert.GreaterOrEqual(at.Count, 6); Assert.AreEqual(5, at[0], "first ticket at the 5th booted car");
            for (int i = 1; i < at.Count; i++)
            {
                int gap = at[i] - at[i - 1];
                if (i <= 3) Assert.That(gap, Is.InRange(10, 15), "ticket " + (i + 1)); else Assert.That(gap, Is.InRange(15, 20), "ticket " + (i + 1));
            }
            var d = s.TicketDrops; int next = d.NextAt;
            d.NextAt = d.LastAt + 21; Assert.IsNotNull(PatrolEngine.Validate(s), "a gap longer than 20 is forged"); d.NextAt = next; Ok(s, "restored");
        }

        [Test]
        public void FoundTicketPicksUpOnceOnlyInItsLotAndIsFree()
        {
            var s = WithDrop(out var drop); int c = s.Credits; var r = new SystemRandom(4);
            PatrolEngine.VisitLot(s, "courtyard", r);
            Assert.AreEqual("missing", ScratchTickets.Pickup(s, drop.Id, r).Reason, "can't pick up from another lot");
            PatrolEngine.VisitLot(s, drop.Area, r);
            Assert.IsTrue(ScratchTickets.Pickup(s, drop.Id, new Fixed(.5), "pick-1").Ok);
            Assert.IsFalse(ScratchTickets.Pickup(s, drop.Id, new Fixed(.5), "pick-2").Ok, "picked twice");
            Assert.AreEqual(c, s.Credits, "found tickets are free"); Assert.AreEqual(1, s.Scratch.Found); Ok(s, "picked");
            Assert.AreEqual("pending", ScratchTickets.Buy(s, T0, new Fixed(.1)).Reason, "found ticket comes first");
            ScratchTickets.Reveal(s); Ok(s, "found revealed");
        }

        [Test]
        public void AnUnfinishedTicketBlocksOpeningAnotherAndBuying()
        {
            var s = WithDrop(out var d1);
            Assert.IsTrue(ScratchTickets.Pickup(s, d1.Id, new Fixed(.2)).Ok); int first = s.Scratch.Active.Number;
            ScratchTickets.Scratch(s, Enumerable.Range(0, 10));
            Assert.AreEqual("pending", ScratchTickets.OpenNext(s).Reason);
            Assert.AreEqual("pending", ScratchTickets.Buy(s, T0, new Fixed(.1)).Reason);
            Assert.AreEqual(first, s.Scratch.Active.Number); Ok(s, "half scratched");
            ScratchTickets.Reveal(s); Assert.AreEqual("empty", ScratchTickets.OpenNext(s).Reason); Ok(s, "done");
        }

        [Test]
        public void HandEditedScratchAndDropStateIsRejected()
        {
            var s = Started(); ScratchTickets.Buy(s, T0, new Fixed(.1)); Ok(s, "bought");
            s.Scratch.Active.PrizeIndex = 5; Assert.IsNull(PatrolEngine.Validate(s), "(unrevealed prize swap is undetectable by design)");
            ScratchTickets.Reveal(s); Ok(s, "revealed");
            s.Scratch.Counts[5]++; Assert.IsNotNull(PatrolEngine.Validate(s), "extra claimed prize"); s.Scratch.Counts[5]--;
            s.TicketDrops.Ground.Add(new TicketDrop { Id = 1, Area = FrontLot.AreaId, SlotId = FrontLot.Slots[0].Id }); Assert.IsNotNull(PatrolEngine.Validate(s), "phantom ticket on the ground");
        }
    }
}
