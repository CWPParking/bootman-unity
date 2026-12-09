using System;
using System.Collections.Generic;
using System.Linq;
using Bootman.Domain;
using NUnit.Framework;

namespace Bootman.QaTests
{
    /// <summary>QA attacks on Alex patrolling a lot alone and on the campfire secret / Brian's limo.</summary>
    public class QaAlexSecretTests
    {
        static GameState Started() { var s = PatrolEngine.Fresh(); PatrolEngine.StartShift(s); return s; }
        static GameState Veteran(int paid)
        {
            var s = Started();
            s.Paid = paid; s.NextCustomer = paid + 1; s.TipsTotal = paid / Rules.TipEvery * 10; s.RepairsPaid = paid / Rules.CrashEvery;
            s.RivalsCompleted = paid / Rival.Every; s.Community.TotalBooted = Community.TotalBooted(s); s.Level = Rules.LevelForCollections(paid); s.Credits = PatrolEngine.ExpectedCredits(s);
            Assert.IsNull(PatrolEngine.Validate(s)); return s;
        }
        static PatrolCommands Commands(GameState s, IRandom r) => new PatrolCommands(() => s, r, null, () => 1_000_000, () => "2026-12-08");
        static void Ok(GameState s, string step)
        {
            Assert.IsNull(PatrolEngine.Validate(s), step);
            Assert.AreEqual(PatrolEngine.ExpectedCredits(s), s.Credits, "ledger " + step);
            var a = Alex.BootStock(s); Assert.GreaterOrEqual(a.Ready, 0, "alex stock " + step); Assert.AreEqual(a.Capacity, a.Ready + a.Deployed + a.Reserved);
            Assert.GreaterOrEqual(PatrolEngine.Stats(s).Ready, 0, "bootman stock " + step);
        }

        /// <summary>Bootman plays greedily in the lot he stands in: inspects, boots, greets, settles crashes and collects.</summary>
        static void BootmanActs(GameState s, IRandom r, Random pick)
        {
            foreach (var j in s.JobsIn().OrderBy(_ => pick.Next()).ToList())
            {
                if (j.Status == JobStatus.Parked) { PatrolEngine.Inspect(s, j.SlotId); if (pick.Next(3) == 0) PatrolEngine.Install(s, j.SlotId); }
                else if (j.Status == JobStatus.Booted && j.Customer.Present && j.Wait <= 0)
                {
                    var c = j.Customer;
                    if (c.NeedsGreeting) PatrolEngine.Greet(s, j.SlotId);
                    if (c.CrashCase) { PatrolEngine.RecordCrash(s, j.SlotId); PatrolEngine.AcknowledgeCrash(s, j.SlotId); }
                    bool alexs = j.Worker == Alex.Id; bool ok = PatrolEngine.Collect(s, j.SlotId, r);
                    if (alexs) Assert.IsFalse(ok, "Bootman must not collect Alex's own customer " + j.SlotId);
                }
            }
            if (s.Rookie.ExplanationPending) AlexPatrol.AcknowledgeExplanation(s);
        }

        [TestCase(1)] [TestCase(2)] [TestCase(3)] [TestCase(4)] [TestCase(5)] [TestCase(6)]
        public void AlexAndBootmanWorkingTheSameLotKeepTheSaveValid(int seed)
        {
            var r = new SystemRandom(seed); var pick = new Random(seed); var s = Veteran(100); Assert.IsTrue(Alex.Hire(s, "hire"));
            Assert.IsTrue(AlexPatrol.Assign(s, "front").Ok); int crashTurnsByAlex = 0; var counted = new HashSet<int>();
            for (int step = 0; step < 4800; step++)
            {
                if (s.Remaining <= 30) s.Remaining = Rules.ShiftSeconds;
                if (PatrolEngine.CanStartPatrolRound(s)) PatrolEngine.NextPatrolRound(s, r);
                PatrolEngine.Tick(s, .5f, r);
                foreach (var e in AlexPatrol.Tick(s, .5f, r, "2026-12-08")) Assert.AreEqual("front", Lots.AreaOf(e.SlotId), e.Type);
                foreach (var j in s.Jobs.Where(j => j.Worker == Alex.Id && j.Customer.Present))
                    if (j.Customer.Number % Rules.CrashEvery == Rules.CrashEvery - 1 && counted.Add(j.Customer.Number))
                    { crashTurnsByAlex++; }
                Assert.IsFalse(s.Rookie.Help.Present, "alone he never calls Bootman");
                Ok(s, "seed " + seed + " step " + step + " alex " + s.Rookie.Autopilot.Stage);
                BootmanActs(s, r, pick);
                Ok(s, "after bootman, step " + step);
            }
            Assert.Greater(s.Rookie.Completed, 3, "Alex got real work done"); Assert.Greater(s.Paid, 110, "Bootman did too");
            TestContext.Out.WriteLine($"seed {seed}: alex {s.Rookie.Completed}, paid {s.Paid}, alex crash-turn customers {crashTurnsByAlex}");
        }

        [Test]
        public void AlexAloneTakesACrashTurnCustomerAsAnOrdinaryCollection()
        {
            var r = new SystemRandom(7); var s = Veteran(Rules.CrashEvery * 6 - 2); // next customers 119, 120: 119 is a crash turn
            Assert.IsTrue(Alex.Hire(s, "hire")); Assert.IsTrue(AlexPatrol.Assign(s, "courtyard").Ok);
            bool sawCrashTurn = false; int repairs = s.RepairsPaid;
            for (int step = 0; step < 6000 && s.NextCustomer < Rules.CrashEvery * 6 + 2; step++)
            {
                s.Remaining = Rules.ShiftSeconds; PatrolEngine.Tick(s, .5f, r); AlexPatrol.Tick(s, .5f, r); AlexPatrol.AcknowledgeExplanation(s);
                foreach (var j in s.Jobs.Where(j => j.Worker == Alex.Id && j.Customer.Present && j.Wait <= 0))
                    if (j.Customer.Number % Rules.CrashEvery == Rules.CrashEvery - 1) { sawCrashTurn = true; Assert.IsFalse(j.Customer.CrashCase, "no crash scene for Alex alone"); }
                Ok(s, "step " + step);
            }
            Assert.IsTrue(sawCrashTurn, "Alex served customer 119"); Assert.AreEqual(repairs, s.RepairsPaid, "no repair bill");
        }

        [Test]
        public void AlexsBootsAllOutMeansHeWaitsAndNeverBorrowsBootmans()
        {
            var r = new SystemRandom(9); var s = Veteran(100); Assert.IsTrue(Alex.Hire(s, "hire")); Assert.IsTrue(AlexPatrol.Assign(s, "courtyard").Ok);
            // Strand six of his boots on courtyard cars as if earlier handoffs left them there.
            int stranded = 0;
            foreach (var j in s.JobsIn("courtyard").Where(j => j.Status == JobStatus.Parked && PatrolEngine.Profile(j)?.Eligible == true).Take(3).ToList())
            { j.Status = JobStatus.Booted; j.BootOwner = Alex.Id; j.Inspected = true; j.Wait = 9999; stranded++; }
            Assume.That(stranded, Is.EqualTo(3), "need three violations in the courtyard");
            Assert.AreEqual(2, Alex.BootStock(s).Ready);
            int ownBoots = PatrolEngine.Stats(s).Ready, installs = 0;
            for (int step = 0; step < 2000; step++)
            {
                s.Remaining = Rules.ShiftSeconds; foreach (var j in s.JobsIn("courtyard").Where(j => j.Wait > 100)) j.Wait = 9999;
                installs += AlexPatrol.Tick(s, .5f, r).Count(e => e.Type == "installation-start"); AlexPatrol.AcknowledgeExplanation(s);
                var a = Alex.BootStock(s); Assert.GreaterOrEqual(a.Ready, 0); Assert.LessOrEqual(a.Deployed, a.Capacity);
                Assert.AreEqual(ownBoots, PatrolEngine.Stats(s).Ready, "Bootman's boots untouched");
            }
            Assert.AreEqual(0, Alex.BootStock(s).Ready, "he used his last pair");
            Assert.AreEqual(1, installs, "one more car with his last pair, then no more while his drivers have not called");
            Assert.AreEqual("waiting", s.Rookie.Autopilot.Stage); // the stranded boots are forged, so no full Validate here
        }

        // ---------------------------------------------------------------- secret

        /// <summary>Rear lot bought, campfire done, 15 donated, two boots elsewhere, back in the Rear lot: the helper is ready.</summary>
        static GameState HelperReady(int seed, out IRandom r, out PatrolCommands c, bool hireAlex = false)
        {
            r = new SystemRandom(seed); var s = Veteran(Rules.CourtyardCollections + 100);
            Assert.IsTrue(ShopRules.Purchase(s, "service", 0).Ok);
            if (hireAlex) Assert.IsTrue(Alex.Hire(s, "hire"));
            c = Commands(s, r); c.VisitLot("service");
            foreach (var round in new[] { 10, 16, 10, 10 }) { c.SecretTap(); c.SecretTap(); c.SecretTap(); Clock(s, r, round); }
            Play(s, c); Assert.IsTrue(c.SecretDonate(true)); Play(s, c); Assert.AreEqual("waiting", s.Secret.Helper);
            c.VisitLot("courtyard"); BootTwoHere(s, r); c.VisitLot("service");
            Assert.AreEqual("ready", s.Secret.Helper); Ok(s, "ready");
            return s;
        }
        static void Clock(GameState s, IRandom r, float seconds) { for (float t = 0; t < seconds; t += 1) { s.Remaining = Rules.ShiftSeconds; PatrolEngine.Tick(s, 1, r); } }
        static void Play(GameState s, PatrolCommands c) { for (int i = 0; i < 200 && s.Secret.Scene.Present && !(s.Secret.Scene.Stage == "ask" && s.Secret.Scene.Elapsed >= Secret.Delay); i++) { c.SecretStep(2.5f); Ok(s, "scene " + s.Secret.Scene.Kind + " " + s.Secret.Scene.Stage); } }
        static void BootTwoHere(GameState s, IRandom r)
        {
            for (int n = 0, guard = 0; n < 2 && guard < 4000; guard++)
            {
                var j = s.JobsIn().FirstOrDefault(x => x.Status == JobStatus.Parked && PatrolEngine.Profile(x)?.Eligible == true);
                if (j != null && PatrolEngine.Inspect(s, j.SlotId) && PatrolEngine.Install(s, j.SlotId)) { n++; continue; }
                s.Remaining = Rules.ShiftSeconds; if (PatrolEngine.CanStartPatrolRound(s)) PatrolEngine.NextPatrolRound(s, r); else PatrolEngine.Tick(s, 1, r);
            }
        }
        static void ToLimoParked(GameState s, PatrolCommands c) { Assert.AreEqual("guide", c.SecretBegin().Kind); Play(s, c); Assert.AreEqual("parked", s.Secret.LimoPhase); }

        [Test]
        public void NobodyButBootmanTouchesTheLimoOrItsBays()
        {
            var s = HelperReady(31, out var r, out var c, hireAlex: true); ToLimoParked(s, c);
            Assert.IsTrue(AlexPatrol.Assign(s, "service").Ok);
            c.VisitLot("front");
            for (int step = 0; step < 2400; step++)
            {
                s.Remaining = Rules.ShiftSeconds; PatrolEngine.Tick(s, .5f, r);
                foreach (var e in AlexPatrol.Tick(s, .5f, r)) Assert.IsFalse(Secret.Special(s, e.SlotId), "Alex " + e.Type + " at " + e.SlotId);
                AlexPatrol.AcknowledgeExplanation(s);
                Assert.AreEqual(JobStatus.Parked, s.Job(Secret.LimoId).Status, "the limo waits for Bootman");
                foreach (var bay in Secret.LimoBays) Assert.AreEqual(JobStatus.Vacant, s.Job(bay).Status, bay);
                Assert.IsFalse(s.RivalQueue.Any(e => Secret.Special(s, e.TargetSlot)));
                Assert.IsFalse(s.Community.Helpers.Any(h => h.Targets.Any(t => Secret.Special(s, t.SlotId))));
                Ok(s, "step " + step);
            }
            Assert.Greater(s.Rookie.Completed, 0, "Alex worked the Rear lot meanwhile");
        }

        [Test]
        public void TheLimoCannotBeCollectedBeforeBriansIntroAndGiftsPayExactlyOnceAcrossAnInterruptedSave()
        {
            var s = HelperReady(32, out var r, out var c); ToLimoParked(s, c);
            Assert.IsTrue(PatrolEngine.Inspect(s, Secret.LimoId)); Assert.IsTrue(PatrolEngine.Install(s, Secret.LimoId));
            for (int i = 0; i < 400 && s.Job(Secret.LimoId).Wait > 0; i++) Clock(s, r, 1);
            var limo = s.Job(Secret.LimoId); if (limo.Customer.NeedsGreeting) PatrolEngine.Greet(s, Secret.LimoId);
            Assert.IsFalse(PatrolEngine.CanCollect(s, Secret.LimoId)); Assert.IsFalse(PatrolEngine.Collect(s, Secret.LimoId, r), "no collection before Brian's intro");
            Assert.IsNull(c.SecretBegin(), "Brian needs the limo selected"); Assert.AreEqual("intro", c.SecretBegin(Secret.LimoId).Kind);
            Assert.IsFalse(PatrolEngine.Collect(s, Secret.LimoId, r), "no collection during the intro");
            int before = s.Credits;
            while (s.Secret.Scene.Stage != "gift") { c.SecretStep(2.5f); Ok(s, "intro " + s.Secret.Scene.Stage); }
            c.SecretStep(4f); int mid = s.Secret.FirstPaid; Assert.That(mid, Is.InRange(1, Secret.FirstGift - 1)); Ok(s, "mid gift");
            // "Reload": the saved scene keeps its place; replaying earlier progress pays nothing more.
            Assert.IsFalse(Secret.Checkpoint(s, "gift", s.Secret.Scene.Elapsed - 1), "time does not run back");
            Assert.IsFalse(Secret.Checkpoint(s, "trunk", 10), "no step back");
            Assert.IsTrue(Secret.Checkpoint(s, "gift", s.Secret.Scene.Elapsed)); Assert.AreEqual(mid, s.Secret.FirstPaid);
            Play(s, c); Assert.AreEqual(before + Secret.FirstGift, s.Credits); Assert.AreEqual("removeReady", s.Secret.LimoPhase);
            Assert.IsFalse(Secret.Checkpoint(s, "gift", 10)); Assert.AreEqual(before + Secret.FirstGift, s.Credits);
            Assert.IsTrue(PatrolEngine.CanCollect(s, Secret.LimoId)); Assert.IsTrue(PatrolEngine.Collect(s, Secret.LimoId, r)); Ok(s, "collected");
            Assert.IsFalse(PatrolEngine.Collect(s, Secret.LimoId, r), "only once");
        }

        [Test]
        public void BootingACarInBay17WhileTheLimoIsBeingRevealedNeverLosesTheJob()
        {
            var s = HelperReady(33, out var r, out var c);
            var bay = Secret.LimoBays.Select(s.Job).FirstOrDefault(j => j.Status == JobStatus.Parked && PatrolEngine.Profile(j)?.Eligible == true);
            Assume.That(bay, Is.Not.Null, "need a violation in bays 17-19");
            Assert.AreEqual("guide", c.SecretBegin().Kind); Assert.AreEqual("clearing", s.Secret.Scene.Stage);
            bool booted = PatrolEngine.Inspect(s, bay.SlotId) && PatrolEngine.Install(s, bay.SlotId);
            TestContext.Out.WriteLine("booting " + bay.SlotId + " during the clearing step: " + (booted ? "allowed" : "refused"));
            Ok(s, "after boot attempt");
            for (int i = 0; i < 40; i++) { c.SecretStep(2.5f); Ok(s, "guide " + s.Secret.Scene.Stage); }
            if (booted)
            {
                Assert.AreEqual(JobStatus.Booted, bay.Status, "the booted car is not driven away"); Assert.IsFalse(s.Secret.LimoCreated, "and the limo waits");
                for (int i = 0; i < 400 && bay.Wait > 0; i++) Clock(s, r, 1);
                if (bay.Customer.NeedsGreeting) PatrolEngine.Greet(s, bay.SlotId);
                if (bay.Customer.CrashCase) { PatrolEngine.RecordCrash(s, bay.SlotId); PatrolEngine.AcknowledgeCrash(s, bay.SlotId); }
                Assert.IsTrue(PatrolEngine.Collect(s, bay.SlotId, r)); Ok(s, "collected in bay");
                Play(s, c);
            }
            Assert.AreEqual("parked", s.Secret.LimoPhase, "the reveal finishes once the bay is free"); Ok(s, "limo parked");
        }

        [Test]
        public void AlexOnTheRearLotDuringTheRevealKeepsTheSaveValid()
        {
            for (int seed = 40; seed < 52; seed++)
            {
                var s = HelperReady(seed, out var r, out var c, hireAlex: true);
                Assert.IsTrue(AlexPatrol.Assign(s, "service").Ok);
                Assert.AreEqual("guide", c.SecretBegin().Kind);
                for (int i = 0; i < 600 && (s.Secret.Scene.Present || i < 40); i++)
                {
                    s.Remaining = Rules.ShiftSeconds; PatrolEngine.Tick(s, .5f, r);
                    AlexPatrol.Tick(s, .5f, r); AlexPatrol.AcknowledgeExplanation(s); Ok(s, "seed " + seed + " alex " + s.Rookie.Autopilot.Stage + " " + s.Rookie.Autopilot.SlotId + " scene " + s.Secret.Scene.Stage);
                    if (s.Secret.Scene.Present) { c.SecretStep(.5f); Ok(s, "seed " + seed + " after step " + s.Secret.Scene.Stage); }
                }
                Assert.AreEqual("parked", s.Secret.LimoPhase, "seed " + seed);
            }
        }

        [Test]
        public void ACarDrivingIntoAnEmptyBayDuringTheRevealNeverParksUnderTheLimo()
        {
            for (int seed = 60; seed < 72; seed++)
            {
                var s = HelperReady(seed, out var r, out var c);
                // Empty bay 18 first so traffic has somewhere to go there, and clear other work in the lot.
                foreach (var j in s.JobsIn().Where(j => j.Status == JobStatus.Parked && !Secret.LimoBays.Contains(j.SlotId) && j.SlotId != Secret.LimoId)) { j.Status = JobStatus.Vacant; j.Inspected = false; j.Customer = new Customer(); }
                var b = s.Job("service-18"); if (b.Status == JobStatus.Parked) { b.Status = JobStatus.Vacant; b.Inspected = false; b.Customer = new Customer(); }
                if (PatrolEngine.Validate(s) != null) continue;
                Assert.AreEqual("guide", c.SecretBegin().Kind);
                for (int i = 0; i < 400 && s.Secret.Scene.Present; i++)
                {
                    s.Remaining = Rules.ShiftSeconds; PatrolEngine.Tick(s, .5f, r); Ok(s, "seed " + seed + " tick, scene " + s.Secret.Scene.Stage + " arrival " + s.Arrival.Active + " " + s.Arrival.SlotId);
                    c.SecretStep(.5f); Ok(s, "seed " + seed + " step " + s.Secret.Scene.Stage);
                }
                for (int i = 0; i < 120; i++) { s.Remaining = Rules.ShiftSeconds; PatrolEngine.Tick(s, .5f, r); Ok(s, "seed " + seed + " after reveal"); }
                foreach (var bay in Secret.LimoBays) Assert.AreEqual(JobStatus.Vacant, s.Job(bay).Status, "seed " + seed + " " + bay);
            }
        }
    }
}
