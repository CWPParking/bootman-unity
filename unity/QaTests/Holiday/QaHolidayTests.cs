using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Bootman.Domain;
using NUnit.Framework;

namespace Bootman.QaTests
{
    /// <summary>QA attacks on holiday clothing prizes carried by found scratch tickets.</summary>
    public class QaHolidayTests
    {
        sealed class Fixed : IRandom { public double V; public Fixed(double v) { V = v; } public double Next01() => V; }
        static void Ok(GameState s, string step) { Assert.IsNull(PatrolEngine.Validate(s), step); Assert.AreEqual(PatrolEngine.ExpectedCredits(s), s.Credits, "ledger " + step); }
        static List<string> Owned(GameState s) => s.Shop.Holiday.Unlocked;

        /// <summary>A started shift with this many tickets lying in Bootman's lot.</summary>
        static GameState WithDrops(int count, int seed = 3)
        {
            var s = PatrolEngine.Fresh(); PatrolEngine.StartShift(s); var r = new SystemRandom(seed);
            for (int n = 1; n <= 200 && TicketDrops.In(s).Count < count; n++)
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
            }
            Assert.AreEqual(count, TicketDrops.In(s).Count); Ok(s, "drops ready");
            return s;
        }
        static ScratchResult Pick(GameState s, double roll, string op = null) => ScratchTickets.Pickup(s, TicketDrops.In(s)[0].Id, new Fixed(roll), op);

        [TestCase(.2499, null, 0)] [TestCase(.25, "hat", 0)] [TestCase(.3099, "hat", 0)] [TestCase(.31, "shoes", 0)] [TestCase(.37, "shirt", 0)]
        [TestCase(.43, "pants", 0)] [TestCase(.4899, "pants", 0)] [TestCase(.49, "full", 0)] [TestCase(.4999, "full", 0)] [TestCase(.5, null, 1)]
        public void PickupRollsMatchTheDisclosedBands(double roll, string clothing, int prizeIndex)
        {
            var s = WithDrops(1); Assert.IsTrue(Pick(s, roll).Ok);
            var t = s.Scratch.Active; Assert.AreEqual(clothing ?? "", t.HolidayPrize); Assert.AreEqual(prizeIndex, t.PrizeIndex); Ok(s, "picked " + roll);
            int c = s.Credits; var r = ScratchTickets.Reveal(s); Assert.IsTrue(r.NewlyRevealed); Assert.AreEqual(c + ScratchTickets.Prizes[prizeIndex].credits, s.Credits);
            if (clothing == null) Assert.IsEmpty(Owned(s));
            else CollectionAssert.AreEquivalent(clothing == "full" ? Holiday.Parts.Select(p => p.Id) : new[] { clothing }, Owned(s));
            Ok(s, "revealed " + roll);
        }

        [Test]
        public void ClothingIsGrantedOnceAtRevealNeverAtPickupAndNotByReplays()
        {
            var s = WithDrops(1);
            Assert.IsTrue(Pick(s, .26, "pick-1").Ok); Assert.IsEmpty(Owned(s), "nothing at pickup");
            Assert.AreEqual("duplicate", Pick2(s, "pick-1"));
            var r = ScratchTickets.Reveal(s); Assert.AreEqual("hat", r.HolidayPrize); CollectionAssert.AreEqual(new[] { "hat" }, r.NewParts); Ok(s, "revealed");
            var again = ScratchTickets.Reveal(s); Assert.IsFalse(again.Ok && again.NewParts != null && again.NewParts.Count > 0, "reveal twice grants nothing");
            CollectionAssert.AreEqual(new[] { "hat" }, Owned(s)); Ok(s, "after second reveal");
            // ownership is never lost: taking the hat off is fine, losing it is not
            Assert.IsTrue(Holiday.Equip(s, "hat")); CollectionAssert.AreEqual(new[] { "hat" }, Owned(s)); Ok(s, "unequipped");
            Owned(s).Remove("hat"); Assert.IsNotNull(PatrolEngine.Validate(s), "a revealed clothing ticket whose piece vanished");
        }
        static string Pick2(GameState s, string op) => TicketDrops.In(s).Count == 0 ? "duplicate" : ScratchTickets.Pickup(s, TicketDrops.In(s)[0].Id, new Fixed(.26), op).Reason;

        [Test]
        public void AnAlreadyOwnedPiecePaysFiveCreditsAndAddsNothing()
        {
            var s = WithDrops(1); Holiday.Award(s, "hat"); Ok(s, "owns hat");
            Assert.IsTrue(Pick(s, .26).Ok); Assert.AreEqual(Holiday.OwnedPrizeIndex, s.Scratch.Active.PrizeIndex); Assert.AreEqual("", s.Scratch.Active.HolidayPrize);
            int c = s.Credits; var r = ScratchTickets.Reveal(s); Assert.AreEqual(c + 50, s.Credits); Assert.IsNull(r.HolidayPrize); CollectionAssert.AreEqual(new[] { "hat" }, Owned(s)); Ok(s, "paid 5");
        }

        [Test]
        public void TwoQueuedTicketsForTheSamePieceGrantItOnceAndTheSecondPaysFiveCredits()
        {
            var s = WithDrops(2);
            Assert.IsTrue(Pick(s, .26).Ok); Assert.IsTrue(Pick(s, .27).Ok); Assert.AreEqual(1, s.Scratch.Queued.Count); Assert.AreEqual("hat", s.Scratch.Queued[0].HolidayPrize); Ok(s, "two queued");
            Assert.AreEqual(new[] { "hat" }, ScratchTickets.Reveal(s).NewParts.ToArray());
            Assert.IsTrue(ScratchTickets.OpenNext(s).Ok); Ok(s, "second opened"); int c = s.Credits; var r = ScratchTickets.Reveal(s);
            Assert.IsNull(r.HolidayPrize); Assert.IsTrue(r.NewParts == null || r.NewParts.Count == 0); Assert.AreEqual(50, r.Credits); Assert.AreEqual(c + 50, s.Credits, "same as owning it at pickup");
            Assert.AreEqual(Holiday.OwnedPrizeIndex, s.Scratch.Active.PrizeIndex); Assert.AreEqual("", s.Scratch.Active.HolidayPrize);
            Assert.IsFalse(ScratchTickets.Reveal(s).NewlyRevealed); Assert.AreEqual(c + 50, s.Credits, "paid once");
            CollectionAssert.AreEqual(new[] { "hat" }, Owned(s)); Ok(s, "second revealed");
        }

        [Test]
        public void FullCostumeRollWithThreePiecesOwnedAddsTheLastPiece()
        {
            var s = WithDrops(1); Holiday.Award(s, "hat"); Holiday.Award(s, "shoes"); Holiday.Award(s, "shirt");
            Assert.IsTrue(Pick(s, .495).Ok); Assert.AreEqual("full", s.Scratch.Active.HolidayPrize);
            CollectionAssert.AreEqual(new[] { "pants" }, ScratchTickets.Reveal(s).NewParts); Assert.IsTrue(Holiday.Complete(s)); Ok(s, "complete");
            Assert.IsTrue(Holiday.Equip(s, Holiday.Full)); Assert.IsTrue(Holiday.Equip(s, Holiday.None)); Assert.AreEqual(4, Owned(s).Count); Ok(s, "equip toggles keep ownership");
        }

        [Test]
        public void SaveAndReloadBetweenPickupAndRevealKeepsThePrizeAndGrantsOnce()
        {
            var s = WithDrops(1); Assert.IsTrue(Pick(s, .32).Ok);
            var o = new JsonSerializerOptions { IncludeFields = true };
            var loaded = JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(s, o), o);
            Ok(loaded, "reloaded"); Assert.AreEqual("shoes", loaded.Scratch.Active.HolidayPrize); Assert.IsEmpty(Owned(loaded));
            CollectionAssert.AreEqual(new[] { "shoes" }, ScratchTickets.Reveal(loaded).NewParts);
            var again = JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(loaded, o), o);
            Ok(again, "reloaded after reveal"); Assert.IsFalse(ScratchTickets.Reveal(again).NewlyRevealed); CollectionAssert.AreEqual(new[] { "shoes" }, Owned(again));
        }

        [Test]
        public void ForgedClothingTicketsAndOldSavesAreHandled()
        {
            var s = WithDrops(1); Assert.IsTrue(Pick(s, .26).Ok); var t = s.Scratch.Active;
            t.HolidayPrize = "cape"; Assert.IsNotNull(PatrolEngine.Validate(s), "unknown clothing id");
            t.HolidayPrize = "hat"; t.PrizeIndex = 5; Assert.IsNotNull(PatrolEngine.Validate(s), "clothing and 25 credits");
            t.PrizeIndex = 0; Ok(s, "restored");
            Owned(s).Add("cape"); Assert.IsNotNull(PatrolEngine.Validate(s), "unknown wardrobe piece"); Owned(s).Remove("cape");
            s.Shop.Holiday.Equipped.Add("pants"); Assert.IsNotNull(PatrolEngine.Validate(s), "wearing what is not owned"); s.Shop.Holiday.Equipped.Clear();
            // an older save: no wardrobe and no clothing field on tickets
            s.Shop.Holiday = null; t.HolidayPrize = null; Ok(s, "old save upgraded");
            Assert.IsNotNull(s.Shop.Holiday); Assert.AreEqual("", s.Scratch.Active.HolidayPrize);
        }
    }
}
