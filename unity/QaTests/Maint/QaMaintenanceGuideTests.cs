using System.Linq;
using Bootman.Domain;
using NUnit.Framework;

namespace Bootman.QaTests
{
    /// <summary>QA attacks on planter maintenance and the community helper guide.</summary>
    public class QaMaintenanceGuideTests
    {
        sealed class Fixed : IRandom { public double V; public Fixed(double v) { V = v; } public double Next01() => V; }

        static string BootIn(GameState s, IRandom r)
        {
            var j = s.JobsIn().FirstOrDefault(x => x.Status == JobStatus.Parked && PatrolEngine.Profile(x).Eligible);
            if (j == null) { j = s.JobsIn().First(x => x.Status != JobStatus.Booted && !(s.Arrival.Active && s.Arrival.SlotId == x.SlotId)); j.Status = JobStatus.Parked; j.Inspected = false; j.Vehicle.CaseId = "unpaid"; j.Customer = new Customer(); j.Wait = 0; }
            Assert.IsTrue(PatrolEngine.Inspect(s, j.SlotId)); Assert.IsTrue(PatrolEngine.Install(s, j.SlotId), "install " + j.SlotId);
            return j.SlotId;
        }

        /// <summary>Gets a helper into the guiding phase in the Rear lot with two parked violations to point at.</summary>
        static (GameState s, CommunityHelper h) Guiding()
        {
            var s = PatrolEngine.Fresh(); PatrolEngine.StartShift(s); ShopRules.ApplyFastPass(s, "grant-guide"); var r = new SystemRandom(5);
            PatrolEngine.Tick(s, .1f, new Fixed(0)); BootIn(s, r);
            Assert.IsNotNull(Community.Begin(s)); Assert.IsTrue(Community.Update(s, "asking", 1)); Assert.IsTrue(Community.ChooseDonation(s, true));
            Assert.IsTrue(Community.Update(s, "leave", 0)); Assert.IsTrue(Community.Finish(s));
            PatrolEngine.VisitLot(s, "courtyard", r); BootIn(s, r); BootIn(s, r);
            PatrolEngine.VisitLot(s, Community.GuideArea, r);
            Assert.AreEqual("ready", s.Community.Helpers[0].Phase);
            foreach (var j in s.JobsIn(Community.GuideArea).Where(j => j.Status != JobStatus.Booted && !(s.Arrival.Active && s.Arrival.SlotId == j.SlotId)).Take(3))
            { j.Status = JobStatus.Parked; j.Inspected = false; j.Vehicle.CaseId = "unpaid"; j.Customer = new Customer(); j.Wait = 0; j.VacantVisits = 0; }
            Assert.IsNull(PatrolEngine.Validate(s));
            var h = Community.BeginGuide(s); Assert.IsNotNull(h); Assert.AreEqual("guiding", h.Phase);
            Assert.IsNull(PatrolEngine.Validate(s));
            return (s, h);
        }

        [Test]
        public void GuideRunsForwardOnlyAndPaysNothing()
        {
            var (s, h) = Guiding(); int credits = s.Credits;
            Assert.IsFalse(Community.FinishGuide(s, h.Id), "not at leave");
            Assert.IsFalse(Community.UpdateGuide(s, h.Id, "nonsense", 0)); Assert.IsFalse(Community.UpdateGuide(s, h.Id, "emerge", float.NaN));
            foreach (var st in Community.GuideStages.Skip(1)) Assert.IsTrue(Community.UpdateGuide(s, h.Id, st, 1), st);
            Assert.IsFalse(Community.UpdateGuide(s, h.Id, "emerge", 0), "backwards");
            Assert.IsTrue(Community.FinishGuide(s, h.Id)); Assert.IsFalse(Community.FinishGuide(s, h.Id));
            Assert.AreEqual(credits, s.Credits); Assert.AreEqual(1, s.Community.Completed); Assert.IsNull(PatrolEngine.Validate(s));
        }

        /// <summary>The helper points at violations; booting one of them is the natural thing to do. The save must stay
        /// valid while the guide scene is still playing (otherwise the next load rejects a legitimately played game).</summary>
        [Test]
        public void BootingACarTheHelperIsPointingAtKeepsTheSaveValid()
        {
            var (s, h) = Guiding(); var target = h.Targets[0].SlotId;
            Assert.IsTrue(Community.UpdateGuide(s, h.Id, "pointFirst", 1));
            Assert.IsTrue(PatrolEngine.Inspect(s, target)); Assert.IsTrue(PatrolEngine.Install(s, target), "booting the pointed-at car is allowed");
            Assert.IsNull(PatrolEngine.Validate(s), "save after booting a guided target");
        }

        [Test]
        public void ATargetCarDrivingAwayKeepsTheSaveValid()
        {
            var (s, h) = Guiding(); var r = new SystemRandom(6); var t = h.Targets[1].SlotId;
            Assert.IsTrue(PatrolEngine.Inspect(s, t)); Assert.IsTrue(PatrolEngine.Install(s, t));
            for (int i = 0; i < 40 && s.Job(t).Wait > 0; i++) PatrolEngine.Tick(s, 1, r);
            var c = s.Job(t).Customer;
            if (c.NeedsGreeting) PatrolEngine.Greet(s, t);
            if (c.CrashCase) { PatrolEngine.RecordCrash(s, t); PatrolEngine.AcknowledgeCrash(s, t); }
            Appeals.Prepare(s, t, r); if (Appeals.Pending(s.Job(t).Customer)) Appeals.Answer(s, t, false);
            if (Rival.Targets(s, t)) Assert.Inconclusive("rival targeted this car");
            Assert.IsTrue(PatrolEngine.Collect(s, t, r));
            Assert.IsNull(PatrolEngine.Validate(s), "save after the pointed-at car was paid off and left");
        }

        [Test]
        public void KickIsRecordedOncePerDetourCustomerAndSurvivesPayment()
        {
            var s = PatrolEngine.Fresh(); PatrolEngine.StartShift(s); var r = new SystemRandom(7);
            s.NextCustomer = 10; // the next customer is #10: upset and on a detour
            var id = BootIn(s, r); for (int i = 0; i < 40 && s.Job(id).Wait > 0; i++) PatrolEngine.Tick(s, 1, r);
            var c = s.Job(id).Customer; Assert.IsTrue(c.Upset && c.Detour);
            Assert.IsFalse(Maintenance.RecordKick(s, id, "not-a-planter"));
            Assert.IsTrue(Maintenance.RecordKick(s, id, "left-1"));
            Assert.IsFalse(Maintenance.RecordKick(s, id, "left-2"), "one kick per customer");
            Assert.AreEqual(1, s.Maintenance.Items.Count); Assert.IsNull(PatrolEngine.Validate(s));
            int credits = s.Credits;
            PatrolEngine.Greet(s, id); Appeals.Prepare(s, id, r); if (Appeals.Pending(s.Job(id).Customer)) Appeals.Answer(s, id, false);
            Assert.IsTrue(PatrolEngine.Collect(s, id, r));
            Assert.AreEqual(credits + 75, s.Credits - s.LastCollection.Tip - s.LastCollection.UpgradeTip, "kick moved no money");
            Assert.AreEqual(1, s.Maintenance.Items.Count, "mess stays after the driver pays");
            Assert.IsNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void OrdinaryCustomersCannotKickAndCleanupWaitsForTheFifthReturn()
        {
            var s = PatrolEngine.Fresh(); PatrolEngine.StartShift(s); ShopRules.ApplyFastPass(s, "grant-m"); var r = new SystemRandom(8);
            s.NextCustomer = 9; var a = BootIn(s, r); var b = BootIn(s, r);
            for (int i = 0; i < 40; i++) PatrolEngine.Tick(s, 1, r);
            var calm = s.Job(a).Customer.Number == 9 ? a : b; var detour = calm == a ? b : a;
            Assert.IsFalse(Maintenance.RecordKick(s, calm, "right-0"), "customer 9 is not a detour customer");
            Assert.IsTrue(Maintenance.RecordKick(s, detour, "right-0"));
            Assert.IsNull(Maintenance.Begin(s), "not due yet");
            for (int v = 0; v < 4; v++) { PatrolEngine.VisitLot(s, "courtyard", r); PatrolEngine.VisitLot(s, FrontLot.AreaId, r); Assert.IsNull(Maintenance.Begin(s), "return " + (v + 1)); }
            PatrolEngine.VisitLot(s, "courtyard", r); PatrolEngine.VisitLot(s, FrontLot.AreaId, r);
            var e = Maintenance.Begin(s); Assert.IsNotNull(e, "fifth return");
            Assert.IsFalse(Maintenance.Update(s, e.Id, "sweep", 0), "skipping a stage");
            foreach (var st in Maintenance.Stages.Skip(1)) Assert.IsTrue(Maintenance.Update(s, e.Id, st, 2), st);
            Assert.IsTrue(Maintenance.Finish(s, e.Id)); Assert.IsTrue(e.Signed);
            Assert.IsNull(PatrolEngine.Validate(s));
        }
    }
}
