using System.Linq;
using Bootman.Domain;
using NUnit.Framework;

namespace Bootman.QaTests
{
    /// <summary>QA attacks on the four lots and lot travel (save schema 3).</summary>
    public class QaLotTravelTests
    {
        static GameState Started() { var s = PatrolEngine.Fresh(); PatrolEngine.StartShift(s); return s; }
        static GameState AllUnlocked() { var s = Started(); ShopRules.ApplyFastPass(s, "grant-lots"); Assert.IsNull(PatrolEngine.Validate(s)); return s; }
        static bool Work(GameState s, string area) => s.JobsIn(area).Any(j => j.Status == JobStatus.Parked && PatrolEngine.Profile(j).Eligible || j.Status == JobStatus.Booted);

        [Test]
        public void LockedLotsCannotBeVisited()
        {
            var s = Started(); long rev = s.Revision;
            foreach (var area in new[] { "courtyard", "service", "market" })
            {
                var r = PatrolEngine.VisitLot(s, area, new SystemRandom(1));
                Assert.IsFalse(r.Changed); Assert.AreEqual("locked", r.Reason, area);
            }
            Assert.AreEqual(FrontLot.AreaId, s.Area); Assert.AreEqual(rev, s.Revision);
            Assert.IsFalse(PatrolEngine.VisitLot(s, "nowhere", new SystemRandom(1)).Changed);
            Assert.IsFalse(PatrolEngine.VisitLot(s, FrontLot.AreaId, new SystemRandom(1)).Changed, "already there");
        }

        [Test]
        public void CarsInAnotherLotCannotBeWorked()
        {
            var s = AllUnlocked(); var r = new SystemRandom(2);
            var front = s.JobsIn(FrontLot.AreaId).First(j => j.Status == JobStatus.Parked && PatrolEngine.Profile(j).Eligible).SlotId;
            Assert.IsTrue(PatrolEngine.Inspect(s, front)); Assert.IsTrue(PatrolEngine.Install(s, front));
            Assert.IsTrue(PatrolEngine.VisitLot(s, "courtyard", r).Changed);
            var other = s.JobsIn(FrontLot.AreaId).FirstOrDefault(j => j.Status == JobStatus.Parked)?.SlotId;
            if (other != null) { Assert.IsFalse(PatrolEngine.Inspect(s, other)); Assert.IsFalse(PatrolEngine.Install(s, other)); }
            for (int i = 0; i < 30; i++) PatrolEngine.Tick(s, 1, r);
            Assert.IsFalse(PatrolEngine.CanCollect(s, front), "collect only where you stand");
            Assert.IsFalse(PatrolEngine.Collect(s, front, r));
            Assert.IsNull(PatrolEngine.Validate(s));
            PatrolEngine.VisitLot(s, FrontLot.AreaId, r);
            if (s.Job(front).Customer.NeedsGreeting) PatrolEngine.Greet(s, front);
            if (s.Job(front).Customer.CrashCase) { PatrolEngine.RecordCrash(s, front); PatrolEngine.AcknowledgeCrash(s, front); }
            Appeals.Prepare(s, front, r); if (Appeals.Pending(s.Job(front).Customer)) Appeals.Answer(s, front, false);
            Assert.IsTrue(PatrolEngine.Collect(s, front, r), "back at the front lot the call can be paid");
            Assert.AreEqual(8, PatrolEngine.Stats(s).Ready);
        }

        [Test]
        public void TravelNeverMovesMoneyOrBoots()
        {
            var s = AllUnlocked(); var r = new SystemRandom(3); int credits = s.Credits, ready = PatrolEngine.Stats(s).Ready;
            foreach (var a in new[] { "courtyard", "service", "market", "front", "market", "courtyard", "front" })
            { PatrolEngine.VisitLot(s, a, r); Assert.AreEqual(credits, s.Credits); Assert.AreEqual(ready, PatrolEngine.Stats(s).Ready); Assert.IsNull(PatrolEngine.Validate(s), a); }
        }

        [Test]
        public void ThirdEmptyReturnToALotBringsAViolator()
        {
            var s = AllUnlocked(); var r = new SystemRandom(4);
            foreach (var j in s.JobsIn("courtyard")) { j.Status = JobStatus.Vacant; j.Inspected = false; j.VacantVisits = 50; }
            Assert.IsNull(PatrolEngine.Validate(s));
            int emptyArrivals = 0;
            for (int round = 0; round < 6; round++)
            {
                PatrolEngine.VisitLot(s, "courtyard", r);
                bool something = Work(s, "courtyard") || s.Arrival.Active && s.Arrival.Area == "courtyard";
                if (!something) emptyArrivals++; else break;
                Assert.Less(emptyArrivals, Rules.ReturnGuarantee + 1, "came back to an empty courtyard too many times");
                PatrolEngine.VisitLot(s, FrontLot.AreaId, r);
                Assert.IsNull(PatrolEngine.Validate(s));
            }
            Assert.IsTrue(Work(s, "courtyard") || s.Arrival.Active && s.Arrival.Area == "courtyard", "guarantee delivered");
        }

        [Test]
        public void HandEditedLotStateIsRejected()
        {
            var s = Started();
            s.Area = "market"; Assert.IsNotNull(PatrolEngine.Validate(s), "standing in a locked lot"); s.Area = FrontLot.AreaId;
            s.Visit("courtyard").Visits = 3; Assert.IsNotNull(PatrolEngine.Validate(s), "visited a locked lot"); s.Visit("courtyard").Visits = 0;
            Assert.IsNull(PatrolEngine.Validate(s));
            var u = AllUnlocked();
            u.Visit("courtyard").EmptyReturns = 9; Assert.IsNotNull(PatrolEngine.Validate(u)); u.Visit("courtyard").EmptyReturns = 0;
            u.Visit("courtyard").Wait = -1; Assert.IsNotNull(PatrolEngine.Validate(u)); u.Visit("courtyard").Wait = 0;
            u.AreaVisits.RemoveAt(u.AreaVisits.Count - 1); Assert.IsNotNull(PatrolEngine.Validate(u), "missing lot bookkeeping");
            var x = Started(); var cj = x.JobsIn("courtyard").First(); cj.Status = JobStatus.Booted; cj.Inspected = true; cj.Vehicle.CaseId = "unpaid"; cj.Wait = 10;
            Assert.IsNotNull(PatrolEngine.Validate(x), "boot in a locked lot");
            var y = Started(); y.Schema = 99; Assert.IsNotNull(PatrolEngine.Validate(y), "future schema");
        }
    }
}
