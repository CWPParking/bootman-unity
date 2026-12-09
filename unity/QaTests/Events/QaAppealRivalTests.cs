using System.Linq;
using Bootman.Domain;
using NUnit.Framework;

namespace Bootman.QaTests
{
    /// <summary>QA attacks on customer appeals and the rival queue.</summary>
    public class QaAppealRivalTests
    {
        sealed class Fixed : IRandom { public double V; public Fixed(double v) { V = v; } public double Next01() => V; }

        static GameState Started() { var s = PatrolEngine.Fresh(); PatrolEngine.StartShift(s); return s; }

        /// <summary>Boots a violation and runs the clock to its call. Keeps the shift alive and lets traffic refill the lot.</summary>
        static string BootToCall(GameState s, IRandom r)
        {
            for (int i = 0; i < 400; i++)
            {
                if (s.Remaining < 60) s.Remaining = Rules.ShiftSeconds;
                var parked = s.Jobs.FirstOrDefault(j => j.Status == JobStatus.Parked && PatrolEngine.Profile(j).Eligible && !(s.Arrival.Active && s.Arrival.SlotId == j.SlotId));
                if (parked != null && PatrolEngine.Stats(s).Ready >= 2)
                {
                    var id = parked.SlotId;
                    Assert.IsTrue(PatrolEngine.Inspect(s, id)); Assert.IsTrue(PatrolEngine.Install(s, id));
                    for (int k = 0; k < 40 && s.Job(id).Wait > 0; k++) PatrolEngine.Tick(s, 1, r);
                    if (s.Job(id).Customer.NeedsGreeting) Assert.IsTrue(PatrolEngine.Greet(s, id));
                    return id;
                }
                if (PatrolEngine.CanStartPatrolRound(s)) PatrolEngine.NextPatrolRound(s, r); else PatrolEngine.Tick(s, 1, r);
            }
            Assert.Fail("no violation arrived"); return null;
        }

        static void PayNormally(GameState s, string id, IRandom r)
        {
            var c = s.Job(id).Customer;
            if (c.CrashCase) { Assert.IsTrue(PatrolEngine.RecordCrash(s, id)); Assert.IsTrue(PatrolEngine.AcknowledgeCrash(s, id)); }
            Appeals.Prepare(s, id, r);
            if (Appeals.Pending(s.Job(id).Customer)) Assert.IsTrue(Appeals.Answer(s, id, false));
            Assert.IsTrue(PatrolEngine.Collect(s, id, r), "collect " + id);
        }

        [Test]
        public void AppealBlocksCollectUntilAnsweredAndRollsOnlyOnce()
        {
            var s = Started(); var id = BootToCall(s, new SystemRandom(1));
            Assert.IsTrue(Appeals.Prepare(s, id, new Fixed(.1)));
            Assert.IsTrue(Appeals.Pending(s.Job(id).Customer));
            Assert.IsFalse(Appeals.Prepare(s, id, new Fixed(.9)), "story cannot be re-rolled away");
            Assert.IsFalse(PatrolEngine.Collect(s, id, new Fixed(.5)), "unanswered story");
            Assert.IsFalse(Appeals.ChooseRelief(s, id, Relief.Free), "relief needs a yes first");
            Assert.IsTrue(Appeals.Answer(s, id, true));
            Assert.IsFalse(Appeals.ChooseRelief(s, id, Relief.Full), "only discount or free are relief options");
            Assert.IsFalse(PatrolEngine.Collect(s, id, new Fixed(.5)), "options still open");
            Assert.IsNull(PatrolEngine.Validate(s));
        }

        [TestCase(false, Relief.None, 75, 1)]
        [TestCase(true, Relief.Discount, 30, 1)]
        [TestCase(true, Relief.Free, 0, 0)]
        public void AppealFeesAndPaidCount(bool yes, Relief relief, int fee, int paidDelta)
        {
            var s = Started(); var r = new SystemRandom(2); var id = BootToCall(s, r);
            Appeals.Prepare(s, id, new Fixed(.1));
            Assert.IsTrue(Appeals.Answer(s, id, yes));
            if (relief != Relief.None) Assert.IsTrue(Appeals.ChooseRelief(s, id, relief));
            Assert.IsFalse(Appeals.Answer(s, id, !yes), "decision is final");
            int credits = s.Credits, paid = s.Paid;
            Assert.IsTrue(PatrolEngine.Collect(s, id, r, "pay-" + relief));
            Assert.AreEqual(fee, s.Credits - credits);
            Assert.AreEqual(paidDelta, s.Paid - paid, "free removals are not paid collections");
            Assert.AreEqual(8, PatrolEngine.Stats(s).Ready, "both boots back either way");
            Assert.IsFalse(PatrolEngine.Collect(s, id, r, "pay-" + relief));
            Assert.IsNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void HandEditedAppealDecisionsAreRejected()
        {
            var s = Started(); var id = BootToCall(s, new SystemRandom(3));
            Appeals.Prepare(s, id, new Fixed(.1)); Appeals.Answer(s, id, true);
            var a = s.Job(id).Customer.Appeal;
            a.Decision = Relief.Free; Assert.IsNotNull(PatrolEngine.Validate(s), "decision without deciding");
            a.Decision = Relief.None; a.Stage = AppealStage.Decided; Assert.IsNotNull(PatrolEngine.Validate(s), "decided with no decision");
            a.Stage = AppealStage.Options; a.Id = "made-up"; Assert.IsNotNull(PatrolEngine.Validate(s), "unknown story");
            a.Id = Appeals.Stories[0].Id; s.Mercy.Free = 99; Assert.IsNotNull(PatrolEngine.Validate(s), "more free removals than customers");
        }

        [Test]
        public void RivalLocksItsTargetAndCannotBeSkippedOrRewound()
        {
            var s = Started(); var r = new SystemRandom(7);
            while (s.Paid < Rival.Every) PayNormally(s, BootToCall(s, r), r);
            Assert.AreEqual(1, s.RivalQueue.Count, "50th paid collection queues a visit");
            Assert.IsNull(PatrolEngine.Validate(s));

            var id = BootToCall(s, r);
            var e = Rival.AssignTarget(s); Assert.AreEqual(id, e.TargetSlot);
            Assert.AreSame(e, Rival.AssignTarget(s), "target does not change");
            Assert.IsFalse(PatrolEngine.CanCollect(s, id)); Assert.IsFalse(PatrolEngine.Collect(s, id, r));
            Assert.IsFalse(Appeals.Prepare(s, id, new Fixed(.1)), "no story for the rival's target");

            Assert.IsFalse(Rival.Finish(s), "not at finish");
            Assert.IsFalse(Rival.Update(s, Rival.Stages[2].Id, 0), "skipping a stage");
            Assert.IsFalse(Rival.Update(s, "finish", 99), "jumping to the end");
            Assert.IsFalse(Rival.Update(s, "nonsense", 0));
            Assert.IsFalse(Rival.Update(s, Rival.Stages[0].Id, float.NaN));
            Assert.IsTrue(Rival.Update(s, Rival.Stages[0].Id, 1));
            Assert.IsFalse(Rival.Update(s, Rival.Stages[0].Id, .5f), "time runs backwards");
            for (int i = 1; i < Rival.Stages.Length; i++)
            {
                Assert.IsTrue(Rival.Update(s, Rival.Stages[i].Id, Rival.Stages[i].Seconds), Rival.Stages[i].Id);
                Assert.IsFalse(Rival.Update(s, Rival.Stages[i - 1].Id, 0), "back to " + Rival.Stages[i - 1].Id);
                Assert.IsNull(PatrolEngine.Validate(s), "stage " + Rival.Stages[i].Id);
            }
            int credits = s.Credits, ready = PatrolEngine.Stats(s).Ready;
            Assert.IsTrue(Rival.Finish(s)); Assert.IsFalse(Rival.Finish(s));
            Assert.AreEqual(credits, s.Credits, "the scene moves no money"); Assert.AreEqual(ready, PatrolEngine.Stats(s).Ready);
            Assert.AreEqual(1, s.RivalsCompleted); Assert.IsEmpty(s.RivalQueue);
            PayNormally(s, id, r);
            Assert.IsNull(PatrolEngine.Validate(s));

            s.RivalsCompleted = 2; Assert.IsNotNull(PatrolEngine.Validate(s), "extra completed visit");
        }
    }
}
