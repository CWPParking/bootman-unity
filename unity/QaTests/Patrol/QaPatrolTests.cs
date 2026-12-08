using System.Linq;
using Bootman.Domain;
using NUnit.Framework;

namespace Bootman.QaTests
{
    /// <summary>QA edge cases for flow A (inspect, two driver-side boots, payment, both boots recovered).</summary>
    public class QaPatrolTests
    {
        static GameState Started() { var s = PatrolEngine.Fresh(); PatrolEngine.StartShift(s); return s; }
        static string[] Violations(GameState s) => s.Jobs.Where(j => j.Status == JobStatus.Parked && PatrolEngine.Profile(j).Eligible).Select(j => j.SlotId).ToArray();

        static void ToCall(GameState s, string id, IRandom r)
        {
            for (int i = 0; i < 40 && s.Job(id).Wait > 0; i++) PatrolEngine.Tick(s, 1, r);
            if (s.Job(id).Customer.NeedsGreeting) Assert.IsTrue(PatrolEngine.Greet(s, id));
        }

        [Test]
        public void StockNeverGoesBelowZeroAndAFifthCarIsRefused()
        {
            var s = Started(); var r = new SystemRandom(3);
            // make every bay a verified violation so we can try five cars
            foreach (var j in s.Jobs) { j.Status = JobStatus.Parked; j.Vehicle.CaseId = "unpaid"; }
            var ids = s.Jobs.Select(j => j.SlotId).Take(5).ToArray();
            for (int i = 0; i < 4; i++) { Assert.IsTrue(PatrolEngine.Inspect(s, ids[i])); Assert.IsTrue(PatrolEngine.Install(s, ids[i]), "car " + i); }
            Assert.AreEqual(0, PatrolEngine.Stats(s).Ready);
            Assert.AreEqual(8, PatrolEngine.Stats(s).Deployed);
            Assert.IsTrue(PatrolEngine.Inspect(s, ids[4]));
            long rev = s.Revision;
            Assert.IsFalse(PatrolEngine.Install(s, ids[4]), "no boots left");
            Assert.AreEqual(rev, s.Revision, "failed install must not commit");
            ToCall(s, ids[0], r);
            Assert.IsTrue(PatrolEngine.Collect(s, ids[0], r));
            Assert.AreEqual(2, PatrolEngine.Stats(s).Ready, "both boots come back on payment");
            Assert.IsTrue(PatrolEngine.Install(s, ids[4]));
        }

        [Test]
        public void LegalAndUnknownCarsCanNeverBeBooted()
        {
            foreach (var p in Cases.Profiles.Values.Where(p => !p.Eligible))
            {
                var s = Started(); var job = s.Jobs.First();
                job.Status = JobStatus.Parked; job.Vehicle.CaseId = p.Id;
                Assert.IsTrue(PatrolEngine.Inspect(s, job.SlotId));
                Assert.IsFalse(PatrolEngine.Install(s, job.SlotId), p.Id);
                Assert.AreEqual(8, PatrolEngine.Stats(s).Ready, p.Id);
            }
        }

        [Test]
        public void PaymentIsAppliedOnceEvenWhenCollectIsRetried()
        {
            var s = Started(); var r = new SystemRandom(5); var id = Violations(s)[0];
            PatrolEngine.Inspect(s, id); PatrolEngine.Install(s, id, "install-1"); ToCall(s, id, r);
            Assert.IsTrue(PatrolEngine.Collect(s, id, r, "collect-1"));
            int credits = s.Credits, paid = s.Paid;
            Assert.IsFalse(PatrolEngine.Collect(s, id, r, "collect-1"), "same operation id replayed");
            Assert.IsFalse(PatrolEngine.Collect(s, id, r, "collect-2"), "new id, but the car is already released");
            Assert.IsFalse(PatrolEngine.Collect(s, id, r), "no id");
            Assert.AreEqual(credits, s.Credits); Assert.AreEqual(paid, s.Paid);
            Assert.AreEqual(8, PatrolEngine.Stats(s).Ready);
            Assert.IsNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void InstallIsNotRepeatableOnTheSameCar()
        {
            var s = Started(); var id = Violations(s)[0];
            PatrolEngine.Inspect(s, id);
            Assert.IsTrue(PatrolEngine.Install(s, id, "op"));
            Assert.IsFalse(PatrolEngine.Install(s, id, "op"));
            Assert.IsFalse(PatrolEngine.Install(s, id, "op-2"));
            Assert.AreEqual(6, PatrolEngine.Stats(s).Ready);
        }

        [Test]
        public void BadTickValuesChangeNothing()
        {
            var s = Started(); var r = new SystemRandom(1); var id = Violations(s)[0];
            PatrolEngine.Inspect(s, id); PatrolEngine.Install(s, id);
            float wait = s.Job(id).Wait, remaining = s.Remaining;
            foreach (var dt in new[] { 0f, -5f, float.NaN, float.NegativeInfinity }) PatrolEngine.Tick(s, dt, r);
            Assert.AreEqual(wait, s.Job(id).Wait); Assert.AreEqual(remaining, s.Remaining);
            PatrolEngine.Tick(s, float.PositiveInfinity, r);
            Assert.AreEqual(0, s.Remaining, "an infinite step only ends the shift");
            Assert.IsNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void NoMoneyWhenTheShiftIsOver()
        {
            var s = Started(); var r = new SystemRandom(1); var id = Violations(s)[0];
            PatrolEngine.Inspect(s, id); PatrolEngine.Install(s, id);
            PatrolEngine.Tick(s, Rules.ShiftSeconds, r);
            Assert.AreEqual(0, s.Remaining);
            int credits = s.Credits;
            PatrolEngine.Tick(s, 100, r);
            Assert.AreEqual(credits, s.Credits, "time after the shift adds nothing");
        }

        /// <summary>BUG (found 2026-12-08): a booted car whose call is due (Wait 0) but has no customer can never be
        /// collected (Tick only welcomes a customer while Wait goes from &gt;0 to 0), so its two boots are stuck forever.
        /// The web restore rejects this shape (engine.js: booted && wait&lt;=0 && !customer -> freshState). Unity's
        /// Validate accepts it.</summary>
        [Test]
        public void ValidateRejectsABootedCarWhoseCallIsDueButHasNoCustomer()
        {
            var s = Started(); var r = new SystemRandom(2); var id = Violations(s)[0];
            PatrolEngine.Inspect(s, id); PatrolEngine.Install(s, id);
            var job = s.Job(id); job.Wait = 0; job.Customer = new Customer();
            for (int i = 0; i < 30; i++) PatrolEngine.Tick(s, 1, r);
            Assert.IsFalse(PatrolEngine.CanCollect(s, id), "precondition: this car is stuck");
            Assert.IsNotNull(PatrolEngine.Validate(s), "a stuck booted car must not load");
        }

        /// <summary>Web restore checks customer.number &lt; nextCustomer, unique numbers and upset == (number % 5 == 0).</summary>
        [Test]
        public void ValidateRejectsInconsistentCustomers()
        {
            var s = Started(); var r = new SystemRandom(2); var id = Violations(s)[0];
            PatrolEngine.Inspect(s, id); PatrolEngine.Install(s, id); ToCall(s, id, r);
            Assert.IsNull(PatrolEngine.Validate(s));
            var c = s.Job(id).Customer;
            c.Number = s.NextCustomer + 5;
            Assert.IsNotNull(PatrolEngine.Validate(s), "customer number from the future");
            c.Number = 1; c.Upset = !c.Upset; c.Greeted = true;
            Assert.IsNotNull(PatrolEngine.Validate(s), "upset flag must follow every 5th customer");
        }

        [Test]
        public void NoRealBrandNamesAnywhereInDialogueOrCases()
        {
            var banned = new[] { "starbucks", "walgreens", "publix", "shell", "uber", "doordash", "grubhub", "lyft", "mcdonald", "walmart", "target", "costco", "7-eleven", "dunkin", "chick-fil", "venmo", "paypal", "cash app", "tesla", "ferrari", "porsche", "bmw", "mercedes", "toyota", "honda", "ford", "chevy" };
            var texts = new System.Collections.Generic.List<string> { FrontLot.Property };
            foreach (var list in new[] { Dialogue.DriverQuips, Dialogue.PatientQuips, Dialogue.WaitingQuips })
                foreach (var q in list) { texts.Add(q.Line); if (q.Reply != null) texts.Add(q.Reply); }
            foreach (var p in Cases.Profiles.Values) { texts.Add(p.Reason); texts.Add(p.Note); foreach (var c in p.Checks) { texts.Add(c.Label); texts.Add(c.Value); } }
            var hits = texts.Where(t => t != null).SelectMany(t => banned.Where(b => System.Text.RegularExpressions.Regex.IsMatch(t.ToLowerInvariant(), @"\b" + System.Text.RegularExpressions.Regex.Escape(b) + @"\b")).Select(b => b + ": " + t)).ToList();
            Assert.IsEmpty(hits, string.Join("\n", hits));
        }
    }
}
