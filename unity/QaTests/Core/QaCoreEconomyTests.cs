using System.Linq;
using Bootman.Domain;
using NUnit.Framework;

namespace Bootman.QaTests
{
    /// <summary>QA attacks on shop, equipment, crash, Alex and the wallet ledger (core branch, save schema 2).</summary>
    public class QaCoreEconomyTests
    {
        const long Day = 24L * 60 * 60 * 1000, T0 = 1_800_000_000_000;
        static GameState Rich() { var s = PatrolEngine.Fresh(); PatrolEngine.StartShift(s); Assert.AreEqual(50000, ShopRules.ApplyFastPass(s, "grant-1")); Assert.IsNull(PatrolEngine.Validate(s)); return s; }
        static string Violation(GameState s) => s.Jobs.First(j => j.Status == JobStatus.Parked && PatrolEngine.Profile(j).Eligible).SlotId;
        static void ToCall(GameState s, string id, IRandom r) { for (int i = 0; i < 40 && s.Job(id).Wait > 0; i++) PatrolEngine.Tick(s, 1, r); }

        [Test]
        public void FastPassGrantIsIdempotent()
        {
            var s = Rich(); int c = s.Credits;
            Assert.AreEqual(0, ShopRules.ApplyFastPass(s, "grant-1"));
            Assert.AreEqual(0, ShopRules.ApplyFastPass(s, "grant-2"), "a second grant id must not add money either");
            Assert.AreEqual(c, s.Credits);
        }

        /// <summary>Replay protection only remembers the LAST operation id. A request retried after any other commit
        /// (e.g. a network retry that arrives late) is applied again. Energy drinks are repeatable, so this double-charges.</summary>
        [Test]
        public void LateRetryOfAnOlderPurchaseIsNotAppliedTwice()
        {
            var s = Rich();
            Assert.IsTrue(ShopRules.Purchase(s, "xs", T0, operationId: "buy-xs-1").Ok);
            Assert.IsTrue(ShopRules.Purchase(s, "pinwheels", T0, operationId: "buy-pin-1").Ok);
            int credits = s.Credits;
            var retry = ShopRules.Purchase(s, "xs", T0 + 1000, operationId: "buy-xs-1");
            Assert.IsFalse(retry.Ok, "operation buy-xs-1 was already applied");
            Assert.AreEqual(credits, s.Credits);
        }

        [Test]
        public void ImmediateRetryIsRejected()
        {
            var s = Rich();
            Assert.IsTrue(ShopRules.Purchase(s, "xs", T0, operationId: "op-1").Ok);
            Assert.AreEqual("duplicate", ShopRules.Purchase(s, "xs", T0, operationId: "op-1").Reason);
            Assert.IsNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void EnergyDailyLimitSurvivesClockRollback()
        {
            var s = Rich();
            Assert.IsTrue(ShopRules.Purchase(s, "xs", T0).Ok);
            Assert.IsTrue(ShopRules.Purchase(s, "xs", T0 + 1).Ok);
            Assert.AreEqual("daily-limit", ShopRules.Purchase(s, "xs", T0 + 2).Reason);
            Assert.AreEqual("daily-limit", ShopRules.Purchase(s, "xs", T0 - 3 * Day).Reason, "turning the device clock back");
            Assert.AreEqual("daily-limit", ShopRules.Purchase(s, "xs", -1).Reason);
            Assert.IsTrue(ShopRules.Purchase(s, "xs", T0 + Day + 2).Ok, "a real day later");
            Assert.IsNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void UpgradeTimerCannotBeSkippedOrUndoneByClockChanges()
        {
            var s = Rich();
            Assert.IsTrue(EquipmentRules.Purchase(s, EquipmentRules.Bootman, "shoes", T0).Ok);
            var up = EquipmentRules.StartUpgrade(s, EquipmentRules.Bootman, "shoes", T0);
            Assert.IsTrue(up.Ok, up.Reason);
            Assert.Greater(up.DurationMs, 0);
            Assert.IsEmpty(EquipmentRules.FinishUpgrades(s, T0 - 10 * Day), "clock rolled back");
            Assert.IsEmpty(EquipmentRules.FinishUpgrades(s, -5));
            Assert.IsEmpty(EquipmentRules.FinishUpgrades(s, long.MaxValue), "absurd future clock is ignored");
            Assert.IsEmpty(EquipmentRules.FinishUpgrades(s, up.ReadyAt - 1));
            Assert.AreEqual(1, EquipmentRules.FinishUpgrades(s, up.ReadyAt).Count);
            Assert.AreEqual(2, EquipmentRules.Tier(s, EquipmentRules.Bootman, "shoes"));
            Assert.IsEmpty(EquipmentRules.FinishUpgrades(s, T0), "finishing is not repeated");
            Assert.IsNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void EquipmentPurchaseReplayAndDoubleBuyChargeOnce()
        {
            var s = Rich(); int c = s.Credits;
            Assert.IsTrue(EquipmentRules.Purchase(s, EquipmentRules.Bootman, "toolkit", T0, "eq-1").Ok);
            Assert.IsFalse(EquipmentRules.Purchase(s, EquipmentRules.Bootman, "toolkit", T0, "eq-1").Ok);
            Assert.IsFalse(EquipmentRules.Purchase(s, EquipmentRules.Bootman, "toolkit", T0, "eq-2").Ok);
            Assert.AreEqual(c - 2250, s.Credits);
            Assert.IsNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void HandEditedWalletOrPurchasesAreRejected()
        {
            var s = Rich(); ShopRules.Purchase(s, "shoes", T0);
            s.Credits += 1; Assert.AreEqual("ledger", PatrolEngine.Validate(s)); s.Credits -= 1;
            s.Shop.Owned.Add("shoes"); Assert.IsNotNull(PatrolEngine.Validate(s), "owned twice"); s.Shop.Owned.RemoveAt(s.Shop.Owned.Count - 1);
            s.Equipment.Spent = -500; s.Credits += 500; Assert.IsNotNull(PatrolEngine.Validate(s), "negative spending refunds money");
            s.Equipment.Spent = 0; s.Credits -= 500;
            s.FastPass.Funding = 999999; s.Credits += 999999 - 50000; Assert.IsNotNull(PatrolEngine.Validate(s), "inflated grant");
        }

        [Test]
        public void CrashCustomerPaysFifteenOnlyAfterTheCrashIsHandled()
        {
            var s = PatrolEngine.Fresh(); PatrolEngine.StartShift(s); var r = new SystemRandom(4);
            s.NextCustomer = Rules.CrashEvery - 1; // next customer is #19
            var id = Violation(s); PatrolEngine.Inspect(s, id); PatrolEngine.Install(s, id); ToCall(s, id, r);
            var c = s.Job(id).Customer; Assert.IsTrue(c.CrashCase);
            Assert.IsFalse(PatrolEngine.Collect(s, id, r), "not before the crash");
            Assert.IsFalse(PatrolEngine.AcknowledgeCrash(s, id), "stages in order");
            Assert.IsTrue(PatrolEngine.RecordCrash(s, id)); Assert.IsFalse(PatrolEngine.RecordCrash(s, id));
            Assert.IsFalse(PatrolEngine.Collect(s, id, r));
            Assert.IsTrue(PatrolEngine.AcknowledgeCrash(s, id));
            int before = s.Credits;
            Assert.IsTrue(PatrolEngine.Collect(s, id, r, "crash-pay"));
            Assert.AreEqual(150, s.Credits - before); Assert.AreEqual(1, s.RepairsPaid);
            Assert.IsFalse(PatrolEngine.Collect(s, id, r, "crash-pay"));
            Assert.AreEqual(8, PatrolEngine.Stats(s).Ready);
        }

        [Test]
        public void AlexUsesHisOwnEightBootsAndBootmansStockIsUntouched()
        {
            var s = Rich(); Assert.IsTrue(s.Rookie.Hired);
            var ask = Alex.Ask(s, Violation(s)); Assert.IsTrue(ask.Ok, ask.Reason);
            var ans = Alex.Answer(s, true, "alex-yes"); Assert.IsTrue(ans.Booted, ans.Reason);
            Assert.AreEqual(8, PatrolEngine.Stats(s).Ready, "Bootman's trunk unchanged");
            Assert.AreEqual(6, Alex.BootStock(s).Ready);
            Assert.IsFalse(Alex.Answer(s, true, "alex-yes").Booted, "replayed yes");
            Assert.IsFalse(PatrolEngine.Collect(s, ans.SlotId, new SystemRandom(1)), "Bootman can't pocket Alex's job");
            Assert.IsNull(PatrolEngine.Validate(s));
            var job = s.Job(ans.SlotId); job.BootOwner = "bootman"; job.Worker = "";
            Assert.IsNotNull(PatrolEngine.Validate(s), "moving Alex's boots onto Bootman's books");
        }

        [Test]
        public void AlexsFreeRemovalIsNotPaidEarnings()
        {
            var s = Rich(); var r = new SystemRandom(9);
            for (int round = 0; round < 40; round++)
            {
                if (s.Rookie.ReportOpen) Alex.AcknowledgeReport(s);
                if (!s.Jobs.Any(j => j.Status == JobStatus.Parked && PatrolEngine.Profile(j).Eligible)) { foreach (var j in s.Jobs.Where(j => j.Status != JobStatus.Booted)) { j.Status = JobStatus.Parked; j.Inspected = false; j.Vehicle.CaseId = "unpaid"; j.Vehicle.Serial = s.NextSerial++; } }
                var a = Alex.Ask(s, Violation(s)); if (!a.Ok) continue;
                if (!Alex.Answer(s, true).Booted) continue;
                ToCall(s, a.SlotId, r);
                int paid = s.Paid, credits = s.Credits;
                var res = Alex.Collect(s, r);
                if (res.NeedsHelp) { if (s.Rookie.Help.Present) { Alex.AcknowledgeHelp(s); Alex.FinishHelp(s); } continue; }
                if (res.Result != null && res.Result.Kind == AlexKind.Free) { Assert.AreEqual(paid, s.Paid); Assert.AreEqual(credits, s.Credits, "free removal adds no money"); }
                Assert.IsNull(PatrolEngine.Validate(s), "round " + round);
            }
        }
    }
}
