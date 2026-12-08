using System.Linq;
using Bootman.Domain;
using NUnit.Framework;

namespace Bootman.Tests
{
    /// <summary>Ports of the core reference-web/tests/game.test.mjs cases that apply to the front-lot prototype.</summary>
    public class PatrolEngineTests
    {
        sealed class FixedRandom : IRandom { readonly double v; public FixedRandom(double v) { this.v = v; } public double Next01() => v; }

        static GameState Started() { var s = PatrolEngine.Fresh(); PatrolEngine.StartShift(s); return s; }
        static string FirstViolation(GameState s) => s.JobsIn().First(j => j.Status == JobStatus.Parked && PatrolEngine.Profile(j).Eligible).SlotId;
        static void RunUntilCall(GameState s, IRandom r) { for (int i = 0; i < 40; i++) PatrolEngine.Tick(s, 1, r); }

        [Test]
        public void FreshStateMatchesSourceEconomy()
        {
            var s = PatrolEngine.Fresh();
            Assert.AreEqual(300, s.Credits); Assert.AreEqual("30", Rules.FormatCredits(s.Credits));
            Assert.AreEqual("7.5", Rules.FormatCredits(Rules.Payment));
            Assert.AreEqual(8, PatrolEngine.Stats(s).Ready);
            Assert.AreEqual(10, FrontLot.MarkedBays, "front lot has ten marked bays");
            Assert.IsNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void ACompletePaidJobUsesTwoBootsAndAwards75Once()
        {
            var s = Started(); var r = new SystemRandom(1); var id = FirstViolation(s);
            Assert.IsFalse(PatrolEngine.Install(s, id), "cannot boot before inspecting");
            Assert.IsTrue(PatrolEngine.Inspect(s, id));
            Assert.IsTrue(PatrolEngine.Install(s, id));
            Assert.AreEqual(6, PatrolEngine.Stats(s).Ready);
            Assert.IsFalse(PatrolEngine.Collect(s, id, r), "no payment before the removal call");
            RunUntilCall(s, r);
            var job = s.Job(id);
            if (job.Customer.NeedsGreeting) { Assert.IsFalse(PatrolEngine.Collect(s, id, r)); Assert.IsTrue(PatrolEngine.Greet(s, id)); }
            Assert.IsTrue(PatrolEngine.Collect(s, id, r));
            Assert.AreEqual(375, s.Credits);
            Assert.AreEqual(1, s.Paid);
            Assert.AreEqual(8, PatrolEngine.Stats(s).Ready, "both boots return");
            Assert.IsFalse(PatrolEngine.Collect(s, id, r), "second collection refused");
            Assert.AreEqual(375, s.Credits);
            Assert.IsNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void ValidParkingAndFailedLookupsCanNeverBeBooted()
        {
            var s = Started();
            foreach (var j in s.JobsIn().Where(j => !PatrolEngine.Profile(j).Eligible).ToList())
            {
                Assert.IsTrue(PatrolEngine.Inspect(s, j.SlotId));
                Assert.IsFalse(PatrolEngine.Install(s, j.SlotId), j.Vehicle.CaseId);
            }
            Assert.IsTrue(s.JobsIn().Any(j => j.Vehicle.CaseId == "unknown"), "lot includes an unable-to-verify case");
            Assert.AreEqual(8, PatrolEngine.Stats(s).Ready);
        }

        [Test]
        public void InventoryCannotExceedCapacityAndEveryRemovalReturnsExactlyTwo()
        {
            var s = Started(); var r = new SystemRandom(3);
            var violations = s.JobsIn().Where(j => PatrolEngine.Profile(j).Eligible).Select(j => j.SlotId).ToList();
            Assert.GreaterOrEqual(violations.Count, 5);
            int booted = 0;
            foreach (var id in violations) { PatrolEngine.Inspect(s, id); if (PatrolEngine.Install(s, id)) booted++; }
            Assert.AreEqual(4, booted, "eight boots cover four cars");
            Assert.AreEqual(0, PatrolEngine.Stats(s).Ready);
            RunUntilCall(s, r);
            var first = s.JobsIn().First(j => j.Status == JobStatus.Booted).SlotId;
            PatrolEngine.Greet(s, first);
            Assert.IsTrue(PatrolEngine.Collect(s, first, r));
            Assert.AreEqual(2, PatrolEngine.Stats(s).Ready);
        }

        [Test]
        public void OnlyEveryTenthPaidVehicleAddsATip()
        {
            var s = Started(); var r = new SystemRandom(9);
            for (int n = 1; n <= 10; n++)
            {
                if (!s.JobsIn().Any(j => j.Status == JobStatus.Parked && PatrolEngine.Profile(j).Eligible))
                {
                    if (PatrolEngine.CanStartPatrolRound(s)) PatrolEngine.NextPatrolRound(s, r);
                    for (int i = 0; i < 60 && !s.JobsIn().Any(j => j.Status == JobStatus.Parked && PatrolEngine.Profile(j).Eligible); i++) PatrolEngine.Tick(s, 1, r);
                }
                var id = FirstViolation(s);
                PatrolEngine.Inspect(s, id); Assert.IsTrue(PatrolEngine.Install(s, id));
                RunUntilCall(s, r); PatrolEngine.Greet(s, id);
                int before = s.Credits;
                Assert.IsTrue(PatrolEngine.Collect(s, id, r));
                int gained = s.Credits - before;
                if (n < 10) Assert.AreEqual(75, gained); else Assert.IsTrue(gained == 85 || gained == 95, "tip of 1 or 2 credits");
                s.Remaining = Rules.ShiftSeconds;
            }
            Assert.IsNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void FirstCallWaitsTwelveSecondsThenTwenty()
        {
            var s = Started(); var id = FirstViolation(s);
            PatrolEngine.Inspect(s, id); PatrolEngine.Install(s, id);
            Assert.AreEqual(12, s.Job(id).Wait);
            s.Paid = 1; s.Credits += 75; s.Level = 1;
            var second = FirstViolation(s); PatrolEngine.Inspect(s, second); PatrolEngine.Install(s, second);
            Assert.AreEqual(20, s.Job(second).Wait);
        }

        [Test]
        public void EveryFifthCustomerIsUpsetAndMustBeHeardBeforePaying()
        {
            var s = Started(); var r = new SystemRandom(5); s.NextCustomer = 5;
            var id = FirstViolation(s); PatrolEngine.Inspect(s, id); PatrolEngine.Install(s, id);
            RunUntilCall(s, r);
            var c = s.Job(id).Customer;
            Assert.IsTrue(c.Upset); Assert.IsTrue(c.NeedsGreeting); Assert.GreaterOrEqual(c.QuipIndex, 0);
            Assert.IsTrue(Dialogue.DriverQuips[c.QuipIndex].Matches(s.Job(id).Vehicle.CaseId));
            Assert.IsFalse(PatrolEngine.Collect(s, id, r));
            Assert.IsTrue(PatrolEngine.Greet(s, id));
            Assert.IsTrue(PatrolEngine.Collect(s, id, r));
            Assert.AreEqual(375, s.Credits, "listening never changes the fee");
        }

        [Test]
        public void LateRemarkStartsAfterAFullMinute()
        {
            var s = Started(); var r = new SystemRandom(2); s.NextCustomer = 1;
            var id = FirstViolation(s); PatrolEngine.Inspect(s, id); PatrolEngine.Install(s, id);
            for (int i = 0; i < 12; i++) PatrolEngine.Tick(s, 1, r);
            Assert.IsTrue(s.Job(id).Customer.Present);
            for (int i = 0; i < 59; i++) PatrolEngine.Tick(s, 1, r);
            Assert.AreEqual(-1, s.Job(id).Customer.LateQuipIndex);
            PatrolEngine.Tick(s, 1, r);
            Assert.GreaterOrEqual(s.Job(id).Customer.LateQuipIndex, 0);
            Assert.IsTrue(PatrolEngine.Greet(s, id));
            Assert.IsTrue(PatrolEngine.Collect(s, id, r));
            Assert.AreEqual(375, s.Credits);
        }

        [Test]
        public void ShiftTimeNeverRunsBackwardsOrBelowZero()
        {
            var s = Started(); var r = new SystemRandom(1);
            PatrolEngine.Tick(s, -5, r); Assert.AreEqual(300, s.Remaining);
            PatrolEngine.Tick(s, float.NaN, r); Assert.AreEqual(300, s.Remaining);
            PatrolEngine.Tick(s, 1000, r); Assert.AreEqual(0, s.Remaining);
            var id = FirstViolation(s); PatrolEngine.Inspect(s, id); PatrolEngine.Install(s, id);
            PatrolEngine.Tick(s, 30, r); Assert.AreEqual(12, s.Job(id).Wait, "no time passes after the shift ends");
        }

        [Test]
        public void TimeDoesNotAdvanceWhilePausedOrNotStarted()
        {
            var s = PatrolEngine.Fresh(); var r = new SystemRandom(1);
            var id = FirstViolation(s); PatrolEngine.Inspect(s, id); PatrolEngine.Install(s, id);
            PatrolEngine.Tick(s, 50, r);
            Assert.AreEqual(12, s.Job(id).Wait);
        }

        [Test]
        public void DuplicateOperationIdIsRejected()
        {
            var s = Started(); var r = new SystemRandom(4);
            var a = FirstViolation(s); PatrolEngine.Inspect(s, a); PatrolEngine.Install(s, a);
            var b = FirstViolation(s); PatrolEngine.Inspect(s, b); PatrolEngine.Install(s, b);
            RunUntilCall(s, r); PatrolEngine.Greet(s, a); PatrolEngine.Greet(s, b);
            Assert.IsTrue(PatrolEngine.Collect(s, a, r, "collect-1"));
            Assert.IsFalse(PatrolEngine.Collect(s, b, r, "collect-1"), "a replayed request id never pays twice");
            Assert.AreEqual(375, s.Credits);
        }

        [Test]
        public void ArrivalsComeOnlyWhenThereIsNoLotWorkAndAlwaysBringAViolation()
        {
            var s = Started(); var r = new SystemRandom(11);
            // Arrange a lot with only legal cars and empty bays (as after the violations were worked).
            foreach (var j in s.JobsIn()) if (PatrolEngine.Profile(j).Eligible) { j.Status = JobStatus.Vacant; j.Inspected = false; }
            Assert.IsNull(PatrolEngine.Validate(s));
            Assert.IsFalse(s.Arrival.Active);
            for (int i = 0; i < 14; i++) PatrolEngine.Tick(s, 1, r);
            Assert.IsFalse(s.Arrival.Active, "15 seconds of idle time before an arrival");
            PatrolEngine.Tick(s, 1, r);
            Assert.IsTrue(s.Arrival.Active);
            var slot = s.Arrival.SlotId; var v = s.Arrival.Vehicle;
            for (int i = 0; i < 3; i++) PatrolEngine.Tick(s, 1, r);
            Assert.IsTrue(s.Arrival.Active, "only one arrival at a time while it drives in");
            Assert.AreEqual(slot, s.Arrival.SlotId);
            Assert.IsTrue(Cases.Get(v.CaseId).Eligible);
            Assert.IsNull(PatrolEngine.Validate(s));
            for (int i = 0; i < 2; i++) PatrolEngine.Tick(s, 1, r);
            Assert.IsFalse(s.Arrival.Active);
            Assert.AreEqual(JobStatus.Parked, s.Job(slot).Status);
            Assert.AreEqual(v.Serial, s.Job(slot).Vehicle.Serial);
        }

        [Test]
        public void MalformedOrTamperedSavesAreRejected()
        {
            var s = Started();
            Assert.IsNull(PatrolEngine.Validate(s));
            var t = PatrolEngine.Fresh(); t.Credits = 99999; Assert.IsNotNull(PatrolEngine.Validate(t), "wallet not backed by work");
            t = PatrolEngine.Fresh(); t.Jobs.RemoveAt(0); Assert.IsNotNull(PatrolEngine.Validate(t));
            t = PatrolEngine.Fresh(); t.Jobs[0].Vehicle.CaseId = "bogus"; Assert.IsNotNull(PatrolEngine.Validate(t));
            t = PatrolEngine.Fresh(); var legal = t.Jobs.First(j => !PatrolEngine.Profile(j).Eligible); legal.Status = JobStatus.Booted; legal.Inspected = true;
            Assert.IsNotNull(PatrolEngine.Validate(t), "legal car cannot be stored as booted");
            t = PatrolEngine.Fresh(); foreach (var j in t.Jobs.Where(j => PatrolEngine.Profile(j).Eligible).Take(5)) { j.Status = JobStatus.Booted; j.Inspected = true; j.Wait = 5; }
            Assert.IsNotNull(PatrolEngine.Validate(t), "more than eight boots deployed");
            t = PatrolEngine.Fresh(); t.Jobs[1].Vehicle.Serial = t.Jobs[0].Vehicle.Serial; Assert.IsNotNull(PatrolEngine.Validate(t), "duplicate serial");
            t = PatrolEngine.Fresh(); t.Remaining = -1; Assert.IsNotNull(PatrolEngine.Validate(t));
            t = PatrolEngine.Fresh(); t.Paid = 25; t.NextCustomer = 26; t.Community.TotalBooted = 25; t.Credits = 300 + 25 * 75 + 20; t.TipsTotal = 20; t.Level = 1; Assert.IsNotNull(PatrolEngine.Validate(t), "level must match collections");
            t.Level = 2; Assert.IsNull(PatrolEngine.Validate(t));
            t.NextCustomer = 20; Assert.IsNotNull(PatrolEngine.Validate(t), "more paid collections than customers served");
        }

        [Test]
        public void InstallationCarriesTwoDevicesAndAttachesFrontThenRearWhileKneeling()
        {
            var tm = WorkTiming.Default; float total = Timelines.InstallationDuration(tm);
            bool sawCarryTwo = false; int maxInstalled = 0; bool frontBeforeRear = true;
            for (float t = 0; t <= total + .1f; t += .02f)
            {
                var f = Timelines.Installation(t, tm);
                if (f.Stage == "carry") { Assert.IsTrue(f.CarryFront && f.CarryRear); sawCarryTwo = true; }
                if (f.Rear && !f.Front) frontBeforeRear = false;
                if (f.InstalledCount > maxInstalled) { Assert.Greater(f.Kneel, .5f, "boots attach while kneeling"); maxInstalled = f.InstalledCount; }
            }
            Assert.IsTrue(sawCarryTwo); Assert.IsTrue(frontBeforeRear); Assert.AreEqual(2, maxInstalled);
            Assert.IsTrue(Timelines.Installation(total, tm).Complete);
        }

        [Test]
        public void RemovalVisitsBothDriverSideTiresAndRecoversExactlyTwo()
        {
            var tm = WorkTiming.Default;
            Assert.AreEqual(7.6f, Timelines.RemovalDuration(tm), 1e-4);
            int max = 0; bool frontFirst = true;
            for (float t = 0; t <= 8f; t += .02f)
            {
                var f = Timelines.Removal(t, tm);
                if (!f.RearOn && f.FrontOn) frontFirst = false;
                if (f.Recovered > max) { Assert.Greater(f.Kneel, .5f, "each boot is unlocked while kneeling"); max = f.Recovered; }
            }
            Assert.IsTrue(frontFirst); Assert.AreEqual(2, max);
            Assert.IsTrue(Timelines.Removal(7.6f, tm).Complete);
        }

        [Test]
        public void DialogueCataloguesArePortedVerbatim()
        {
            Assert.AreEqual(7, Dialogue.DriverQuips.Length);
            Assert.AreEqual(18, Dialogue.PatientQuips.Length);
            Assert.AreEqual(11, Dialogue.WaitingQuips.Length);
            Assert.AreEqual("I do this all the time!", Dialogue.DriverQuips[0].Line);
        }
    
        [Test]
        public void NoRealBrandNamesAppearInGameText()
        {
            var banned = new[] { "starbucks", "walgreens", "publix", "shell", "uber" };
            var texts = new System.Collections.Generic.List<string> { FrontLot.Property };
            foreach (var p in Cases.Profiles.Values) { texts.Add(p.Reason); texts.Add(p.Note); foreach (var c in p.Checks) { texts.Add(c.Label); texts.Add(c.Value); } }
            foreach (var a in new[] { "front", "courtyard", "service", "market", "gas-station" }) texts.Add(Businesses.ForArea(a));
            foreach (var t in texts) foreach (var b in banned) StringAssert.DoesNotContain(b, t.ToLowerInvariant());
            Assert.AreEqual("Red Door Tavern and Bar", Businesses.ForArea("service"));
        }
    }
}
