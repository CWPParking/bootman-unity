using System;
using System.Collections.Generic;
using System.Linq;
using Bootman.Domain;
using NUnit.Framework;

namespace Bootman.Tests
{
    /// <summary>Crash events, shop/progression, equipment upgrades and Alex (engine-free rules).</summary>
    public class CoreGameplayTests
    {
        const long Minute = 60_000, Day = 24 * 60 * Minute;

        /// <summary>Returns scripted values first, then a fixed fallback.</summary>
        sealed class Scripted : IRandom
        {
            readonly Queue<double> _q = new Queue<double>(); readonly double _rest;
            public Scripted(double rest, params double[] first) { _rest = rest; foreach (var v in first) _q.Enqueue(v); }
            public double Next01() => _q.Count > 0 ? _q.Dequeue() : _rest;
        }

        static GameState Started() { var s = PatrolEngine.Fresh(); PatrolEngine.StartShift(s); return s; }

        /// <summary>A save with this many ordinary paid collections behind it (tips at the minimum).</summary>
        static GameState Veteran(int paid)
        {
            var s = Started();
            s.Paid = paid; s.NextCustomer = paid + 1; s.TipsTotal = paid / Rules.TipEvery * 10; s.RepairsPaid = paid / Rules.CrashEvery;
            s.RivalsCompleted = paid / Rival.Every; s.Community.TotalBooted = Community.TotalBooted(s); s.Level = Rules.LevelForCollections(paid); s.Credits = PatrolEngine.ExpectedCredits(s);
            Assert.IsNull(PatrolEngine.Validate(s));
            return s;
        }

        static string Violation(GameState s) => s.JobsIn().First(j => j.Status == JobStatus.Parked && PatrolEngine.Profile(j).Eligible).SlotId;

        static void WaitForCall(GameState s, string id, IRandom r)
        {
            for (int i = 0; i < 400 && s.Job(id).Wait > 0; i++) { if (s.Remaining <= 0) PatrolEngine.StartShift(s); PatrolEngine.Tick(s, 1, r); }
            Assert.AreEqual(0, s.Job(id).Wait); Assert.IsTrue(s.Job(id).Customer.Present);
        }

        /// <summary>Bootman settles whatever the customer needs (greeting, crash scene) and takes the payment.</summary>
        static void Settle(GameState s, string id, IRandom r)
        {
            var c = s.Job(id).Customer;
            if (c.NeedsGreeting) Assert.IsTrue(PatrolEngine.Greet(s, id));
            if (c.CrashCase) { Assert.IsTrue(PatrolEngine.RecordCrash(s, id)); Assert.IsTrue(PatrolEngine.AcknowledgeCrash(s, id)); }
            Assert.IsTrue(PatrolEngine.Collect(s, id, r), "collect " + id);
        }

        /// <summary>Waits for the next violation to show up (a patrol round early on, an arriving car later).</summary>
        static string NextViolation(GameState s, IRandom r)
        {
            for (int i = 0; i < 2000 && !s.JobsIn().Any(j => j.Status == JobStatus.Parked && PatrolEngine.Profile(j).Eligible); i++)
            {
                if (s.Remaining <= 0) PatrolEngine.StartShift(s);
                if (PatrolEngine.CanStartPatrolRound(s)) PatrolEngine.NextPatrolRound(s, r); else PatrolEngine.Tick(s, 1, r);
            }
            return Violation(s);
        }

        static string BootOne(GameState s, IRandom r)
        {
            var id = NextViolation(s, r); Assert.IsTrue(PatrolEngine.Inspect(s, id)); Assert.IsTrue(PatrolEngine.Install(s, id)); return id;
        }

        /// <summary>Plays honest patrol work until the target number of paid collections, validating the save throughout.</summary>
        static void PlayUntilPaid(GameState s, int target, IRandom r)
        {
            for (int guard = 0; s.Paid < target && guard < 200000; guard++)
            {
                if (s.Remaining <= 0) PatrolEngine.StartShift(s);
                foreach (var j in s.JobsIn().Where(j => j.Status == JobStatus.Parked && !j.Inspected).ToList()) PatrolEngine.Inspect(s, j.SlotId);
                foreach (var j in s.JobsIn().Where(j => j.Status == JobStatus.Parked).ToList())
                    if (s.Paid + s.JobsIn().Count(x => x.Status == JobStatus.Booted) < target) PatrolEngine.Install(s, j.SlotId); // leave no job half done at the target
                foreach (var j in s.JobsIn().Where(j => j.Status == JobStatus.Booted && j.Wait <= 0).ToList()) if (s.Paid < target) Settle(s, j.SlotId, r);
                var st = PatrolEngine.Stats(s);
                Assert.GreaterOrEqual(st.Ready, 0); Assert.AreEqual(Rules.Capacity, st.Ready + st.Deployed);
                Assert.IsNull(PatrolEngine.Validate(s), "save stays valid at paid " + s.Paid);
                if (PatrolEngine.CanStartPatrolRound(s)) PatrolEngine.NextPatrolRound(s, r); else PatrolEngine.Tick(s, 1, r);
            }
            Assert.AreEqual(target, s.Paid);
        }

        // ------------------------------------------------------------------ crash events

        [Test]
        public void NineteenthCustomerCrashesAndPaysFifteenAfterTheScene()
        {
            var r = new SystemRandom(7); var s = Veteran(18);
            var id = BootOne(s, r); WaitForCall(s, id, r);
            var c = s.Job(id).Customer;
            Assert.AreEqual(19, c.Number); Assert.IsTrue(c.CrashCase); Assert.AreEqual(CrashStage.Pending, c.CrashStage);
            Assert.AreEqual(-1, c.PatientQuipIndex, "crash customers have no patient remark");
            Assert.AreEqual(Rules.CrashPayment, PatrolEngine.RemovalFee(s, id));
            Assert.IsFalse(PatrolEngine.CanCollect(s, id), "no payment before the crash is assessed");
            Assert.IsFalse(PatrolEngine.AcknowledgeCrash(s, id), "stages cannot be skipped");
            Assert.IsTrue(PatrolEngine.RecordCrash(s, id)); Assert.IsFalse(PatrolEngine.RecordCrash(s, id));
            Assert.IsFalse(PatrolEngine.Collect(s, id, r));
            Assert.IsNull(PatrolEngine.Validate(s), "a reload mid-scene keeps the committed stage");
            Assert.IsTrue(PatrolEngine.AcknowledgeCrash(s, id));
            int credits = s.Credits, ready = PatrolEngine.Stats(s).Ready;
            Assert.IsTrue(PatrolEngine.Collect(s, id, r));
            Assert.AreEqual(credits + 150, s.Credits, "15 credits for repair and removal");
            Assert.AreEqual(ready + 2, PatrolEngine.Stats(s).Ready, "both damaged boots come back");
            Assert.AreEqual(1, s.RepairsPaid); Assert.IsTrue(s.LastCollection.Crash); Assert.AreEqual(150, s.LastCollection.Fee);
            Assert.IsNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void OrdinaryCustomersAreNeverCrashCasesAndEveryTenthDetours()
        {
            var r = new SystemRandom(3); var s = Started();
            PlayUntilPaid(s, 9, r);
            var id = BootOne(s, r); WaitForCall(s, id, r);
            var c = s.Job(id).Customer;
            Assert.AreEqual(10, c.Number); Assert.IsTrue(c.Upset); Assert.IsTrue(c.Detour); Assert.IsFalse(c.CrashCase);
            Assert.IsFalse(PatrolEngine.RecordCrash(s, id));
        }

        [Test]
        public void HonestPlayToLevelThreeKeepsEveryInvariant()
        {
            var r = new SystemRandom(11); var s = Started();
            PlayUntilPaid(s, 20, r); Assert.AreEqual(2, s.Level);
            PlayUntilPaid(s, 100, r); Assert.AreEqual(3, s.Level);
            Assert.AreEqual(5, s.RepairsPaid, "customers 19, 39, 59, 79 and 99 crashed");
            Assert.AreEqual(300 + 100 * 75 + 5 * 75 + s.TipsTotal, s.Credits);
            Assert.AreEqual(s.Credits - 300, PatrolEngine.Stats(s).Earned);
        }

        [Test]
        public void CrashTimelinesMatchSource()
        {
            Assert.AreEqual(10.15f, CrashTimelines.IncidentDuration(), 1e-4f);
            Assert.AreEqual(5.2f, CrashTimelines.IncidentDuration(true), 1e-4f, "after a reload the drive and impact are skipped");
            Assert.AreEqual(20.1f, CrashTimelines.RecoveryDuration(), 1e-4f);
            Assert.AreEqual(1f, CrashTimelines.ApproachSeconds(2)); Assert.AreEqual(6f, CrashTimelines.ApproachSeconds(100));
            Assert.IsFalse(CrashTimelines.Incident(1f).Impacted); Assert.IsTrue(CrashTimelines.Incident(3.4f).Impacted);
            Assert.IsTrue(CrashTimelines.Incident(0, true).Impacted);
            var end = CrashTimelines.Incident(99); Assert.IsTrue(end.Complete); Assert.AreEqual("ready", end.Stage);
            int last = 0;
            for (float t = 0; t <= 21; t += .05f)
            {
                var f = CrashTimelines.Recovery(t);
                Assert.GreaterOrEqual(f.Recovered, last, "boots are never un-recovered"); last = f.Recovered;
                Assert.AreEqual(f.Recovered, (f.Front ? 0 : 1) + (f.Rear ? 0 : 1));
                if (f.FrontWheelOff > 0) Assert.AreEqual(1f, f.FrontLift, 1e-4f, "the wheel only comes off while the car is fully jacked up");
                if (f.RearWheelOff > 0) Assert.AreEqual(1f, f.RearLift, 1e-4f);
            }
            Assert.AreEqual(2, last); Assert.IsTrue(CrashTimelines.Recovery(float.NaN).Front);
        }

        // ------------------------------------------------------------------ shop and progression

        [Test]
        public void ShopPricesOwnershipAndReplayProtection()
        {
            var s = Started();
            Assert.AreEqual("credits", ShopRules.Purchase(s, "shoes", 0).Reason, "30 starting credits do not buy 150-credit shoes");
            Assert.AreEqual(300, s.Credits);
            s = Veteran(60); int before = s.Credits;
            Assert.IsTrue(ShopRules.Purchase(s, "shoes", 0, operationId: "buy-1").Ok);
            Assert.AreEqual(before - 1500, s.Credits);
            Assert.AreEqual("duplicate", ShopRules.Purchase(s, "toolkit", 0, operationId: "buy-1").Reason, "a retried request never charges twice");
            Assert.AreEqual("owned", ShopRules.Purchase(s, "shoes", 0).Reason);
            Assert.AreEqual(before - 1500, s.Credits);
            Assert.AreEqual(1.1, ShopRules.Speed(s).WalkSpeed, 1e-9); Assert.AreEqual(1.0, ShopRules.Speed(s).WorkSpeed, 1e-9);
            Assert.IsTrue(ShopRules.Purchase(s, "toolkit", 0).Ok);
            Assert.AreEqual(1.15, ShopRules.Speed(s, SpeedKind.Installation).WorkSpeed, 1e-9);
            Assert.IsNull(PatrolEngine.Validate(s));
            Assert.AreEqual("unavailable", ShopRules.Purchase(s, "free-money", 0).Reason);
        }

        [Test]
        public void LotsUnlockInOrder()
        {
            var s = Veteran(9); s.Credits += 0;
            Assert.IsTrue(ShopRules.LotUnlocked(s, "front")); Assert.IsFalse(ShopRules.LotUnlocked(s, "courtyard"));
            Assert.AreEqual("collections", ShopRules.Purchase(s, "courtyard", 0).Reason);
            Assert.AreEqual("prerequisite", ShopRules.Purchase(s, "service", 0).Reason);
            s = Veteran(10);
            Assert.IsTrue(ShopRules.LotUnlocked(s, "courtyard"), "courtyard is free after 10 paid collections");
            Assert.IsFalse(PatrolEngine.CanStartPatrolRound(s));
            Assert.AreEqual("credits", ShopRules.Purchase(s, "service", 0).Reason);
            s = Veteran(19);
            Assert.IsTrue(ShopRules.Purchase(s, "service", 0).Ok); Assert.IsTrue(ShopRules.LotUnlocked(s, "service"));
            Assert.AreEqual("level", ShopRules.Purchase(s, "market", 0).Reason, "the market lot needs Level 2");
            s = Veteran(70);
            Assert.AreEqual("prerequisite", ShopRules.Purchase(s, "market", 0).Reason);
            Assert.IsTrue(ShopRules.Purchase(s, "service", 0).Ok); Assert.IsTrue(ShopRules.Purchase(s, "market", 0).Ok);
            Assert.IsTrue(ShopRules.LotUnlocked(s, "market")); Assert.IsNull(PatrolEngine.Validate(s));
            Assert.IsFalse(ShopRules.LotUnlocked(s, "moon-base"));
            Assert.AreEqual("lot", ShopRules.Purchase(Veteran(5), "flowers", 0, "courtyard").Reason);
            Assert.IsTrue(ShopRules.Purchase(s, "flowers", 0, "courtyard").Ok); Assert.AreEqual("owned", ShopRules.Purchase(s, "flowers", 0, "courtyard").Reason);
            Assert.IsTrue(ShopRules.Purchase(s, "flowers", 0, "front").Ok, "scenery is bought per lot");
            Assert.IsNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void UniformStaysNavyUnlessTheCosmeticIsOwned()
        {
            var s = Veteran(40);
            Assert.AreEqual("navy", s.Shop.Uniform); Assert.IsFalse(ShopRules.EquipUniform(s, "burgundy"));
            Assert.IsTrue(ShopRules.Purchase(s, "uniform", 0).Ok); Assert.AreEqual("forest", s.Shop.Uniform);
            Assert.IsTrue(ShopRules.EquipUniform(s, "navy")); Assert.IsFalse(ShopRules.EquipUniform(s, "pink"));
            Assert.IsFalse(ShopRules.EquipDecal(s, true)); Assert.IsTrue(ShopRules.Purchase(s, "decal", 0).Ok);
            Assert.IsTrue(ShopRules.EquipDecal(s, true, "green")); Assert.AreEqual("green", s.Shop.DecalColor);
            Assert.IsNull(PatrolEngine.Validate(s));
            s.Shop.Owned.Remove("uniform"); s.Shop.Uniform = "burgundy"; s.Credits += 750;
            Assert.IsNotNull(PatrolEngine.Validate(s), "an unowned shirt colour is rejected");
        }

        [Test]
        public void EnergyBoostIsLimitedAndUsedUpByJobs()
        {
            var r = new SystemRandom(5); var s = Veteran(30); long now = 1_000_000;
            Assert.IsTrue(ShopRules.Purchase(s, "xs", now).Ok); Assert.IsTrue(ShopRules.Purchase(s, "xs", now + Minute).Ok);
            var third = ShopRules.Purchase(s, "xs", now + 2 * Minute);
            Assert.AreEqual("daily-limit", third.Reason); Assert.AreEqual(now + Day, third.NextAt);
            Assert.AreEqual("daily-limit", ShopRules.Purchase(s, "xs", 0).Reason, "winding the clock back does not reset the limit");
            Assert.AreEqual(10, s.Shop.Energy.BootsRemaining); Assert.AreEqual(10, s.Shop.Energy.CollectionsRemaining);
            Assert.AreEqual(2.0, ShopRules.Speed(s).WalkSpeed, 1e-9); Assert.AreEqual(2.0, ShopRules.Speed(s, SpeedKind.Installation).WorkSpeed, 1e-9);
            Assert.AreEqual(1.0, ShopRules.Speed(s, SpeedKind.Patrol).WorkSpeed, 1e-9);
            var id = BootOne(s, r); Assert.AreEqual(9, s.Shop.Energy.BootsRemaining);
            WaitForCall(s, id, r); Settle(s, id, r); Assert.AreEqual(9, s.Shop.Energy.CollectionsRemaining);
            Assert.IsNull(PatrolEngine.Validate(s));
            Assert.IsTrue(ShopRules.Purchase(s, "xs", now + Day + Minute).Ok, "available again a day after the first");
            s.Shop.Energy.BootsRemaining = 99; Assert.IsNotNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void EnergyIntroIsOfferedOnceAfterFifteenCollections()
        {
            var s = Veteran(14); Assert.IsFalse(ShopRules.OpenEnergyIntro(s));
            s = Veteran(15); Assert.IsFalse(ShopRules.ResolveEnergyIntro(s, true, 5)); Assert.IsTrue(ShopRules.OpenEnergyIntro(s));
            int credits = s.Credits; Assert.IsTrue(ShopRules.ResolveEnergyIntro(s, true, 5));
            Assert.AreEqual(credits - 150, s.Credits); Assert.AreEqual("purchased", s.Shop.EnergyIntro);
            Assert.IsFalse(ShopRules.OpenEnergyIntro(s)); Assert.IsNull(PatrolEngine.Validate(s));
            s = Veteran(15); ShopRules.OpenEnergyIntro(s); Assert.IsTrue(ShopRules.ResolveEnergyIntro(s, false, 5));
            Assert.AreEqual("declined", s.Shop.EnergyIntro); Assert.AreEqual(0, s.Shop.Energy.Purchases.Count);
        }

        // ------------------------------------------------------------------ equipment

        [Test]
        public void EquipmentUpgradesCostMoreTakeRealTimeAndAreCappedByLevel()
        {
            Assert.IsTrue(EquipmentRules.UpgradeQuote("shoes", 2, out var q2)); Assert.AreEqual(1500, q2.Price); Assert.AreEqual(Minute, q2.DurationMs);
            Assert.IsTrue(EquipmentRules.UpgradeQuote("shoes", 3, out var q3)); Assert.AreEqual(3000, q3.Price); Assert.AreEqual(3 * Minute, q3.DurationMs);
            Assert.IsFalse(EquipmentRules.UpgradeQuote("shoes", 1, out _)); Assert.IsFalse(EquipmentRules.UpgradeQuote("shoes", 101, out _));

            var s = Veteran(19); long now = 5_000_000;
            Assert.AreEqual("not-owned", EquipmentRules.StartUpgrade(s, "bootman", "shoes", now).Reason);
            Assert.IsTrue(EquipmentRules.Purchase(s, "bootman", "shoes", now).Ok); Assert.Contains("shoes", s.Shop.Owned);
            Assert.AreEqual("level", EquipmentRules.StartUpgrade(s, "bootman", "shoes", now).Reason, "Level 1 allows tier 1 only");

            s = Veteran(100); Assert.IsTrue(EquipmentRules.Purchase(s, "bootman", "shoes", now).Ok);
            int credits = s.Credits; var up = EquipmentRules.StartUpgrade(s, "bootman", "shoes", now, "up-1");
            Assert.IsTrue(up.Ok); Assert.AreEqual(credits - 1500, s.Credits); Assert.AreEqual(now + Minute, up.ReadyAt);
            Assert.AreEqual("duplicate", EquipmentRules.StartUpgrade(s, "bootman", "shoes", now, "up-1").Reason);
            Assert.AreEqual("upgrading", EquipmentRules.StartUpgrade(s, "bootman", "shoes", now).Reason);
            Assert.AreEqual(1, EquipmentRules.Tier(s, "bootman", "shoes"), "paid, but not finished yet");
            Assert.AreEqual(.5, EquipmentRules.Status(s, "bootman", "shoes", now + Minute / 2).Progress, .02);
            Assert.AreEqual(0, EquipmentRules.FinishUpgrades(s, now + Minute - 1).Count);
            Assert.AreEqual(0, EquipmentRules.FinishUpgrades(s, 0).Count, "a clock set backwards is ignored");
            Assert.AreEqual(1, EquipmentRules.Status(s, "bootman", "shoes", 0).RemainingMs, "and does not add waiting time");
            Assert.IsNull(PatrolEngine.Validate(s), "a save with an upgrade in progress is valid");
            var done = EquipmentRules.FinishUpgrades(s, now + Minute);
            Assert.AreEqual(1, done.Count); Assert.AreEqual(2, EquipmentRules.Tier(s, "bootman", "shoes"));
            Assert.AreEqual(1.1 * 1.05, ShopRules.Speed(s).WalkSpeed, 1e-9);
            Assert.IsTrue(EquipmentRules.StartUpgrade(s, "bootman", "shoes", now + Minute).Ok);
            EquipmentRules.FinishUpgrades(s, now + 10 * Minute); Assert.AreEqual(3, EquipmentRules.Tier(s, "bootman", "shoes"));
            Assert.AreEqual("level", EquipmentRules.StartUpgrade(s, "bootman", "shoes", now + 10 * Minute).Reason, "Level 3 caps tiers at 3");
            Assert.AreEqual(1500 + 3000, s.Equipment.Spent); Assert.IsNull(PatrolEngine.Validate(s));

            s.Equipment.Entry("bootman", "shoes").Tier = 2; Assert.IsNotNull(PatrolEngine.Validate(s), "edited tiers break the spending ledger");
            s = Veteran(100); s.Equipment.Entry("bootman", "gloves").Tier = 1; Assert.IsNotNull(PatrolEngine.Validate(s), "free equipment is rejected");
            Assert.AreEqual("hire", EquipmentRules.Purchase(Veteran(100), "alex", "training", now).Reason);
            Assert.AreEqual("unavailable", EquipmentRules.Purchase(Veteran(100), "bootman", "training", now).Reason);
        }

        [Test]
        public void EquipmentEffectsFollowSourceNumbers()
        {
            var s = Veteran(100); var fx = EquipmentRules.Effects(s);
            Assert.AreEqual(0, fx.CalmChance); Assert.AreEqual(.20, fx.Recognition, 1e-9); Assert.AreEqual(30, fx.CallReminderSeconds, 1e-9); Assert.AreEqual(1, fx.WorkMultiplier, 1e-9);
            foreach (var id in new[] { "handbook", "jokes", "gloves", "radio", "trunkrack", "bobblehead" }) Assert.IsTrue(EquipmentRules.Purchase(s, "bootman", id, 0).Ok, id);
            fx = EquipmentRules.Effects(s);
            Assert.AreEqual(.03, fx.CalmChance, 1e-9); Assert.AreEqual(.025, fx.JokeTipChance, 1e-9); Assert.AreEqual(.015, fx.LuckTipChance, 1e-9);
            Assert.AreEqual(1.03, fx.WorkMultiplier, 1e-9); Assert.AreEqual(1.05, fx.VanSpeed, 1e-9); Assert.AreEqual(30 / 1.05, fx.CallReminderSeconds, 1e-9);
            Assert.AreEqual(1.03, ShopRules.Speed(s, SpeedKind.Collection).WorkSpeed, 1e-9);
            Assert.AreEqual(1000 + 750 + 1250 + 1000 + 1500 + 750, s.Equipment.Spent); Assert.IsNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void JokeBookAndBobbleheadTipsAreRecordedInTheLedger()
        {
            var s = Veteran(40); var plain = new SystemRandom(2);
            Assert.IsTrue(EquipmentRules.Purchase(s, "bootman", "jokes", 0).Ok); Assert.IsTrue(EquipmentRules.Purchase(s, "bootman", "bobblehead", 0).Ok);
            var id = BootOne(s, plain); WaitForCall(s, id, plain);
            Assert.IsFalse(s.Job(id).Customer.Upset); int credits = s.Credits;
            // rolls: vacant visits, joke tip (wins), lucky tip (wins)
            Assert.IsTrue(PatrolEngine.Collect(s, id, new Scripted(0, .5, 0, 0)));
            Assert.AreEqual(credits + 75 + 20, s.Credits); Assert.AreEqual(20, s.LastCollection.UpgradeTip); Assert.AreEqual(0, s.LastCollection.JokeIndex);
            Assert.AreEqual(1, s.UpgradeRewards.JokeTips); Assert.AreEqual(1, s.UpgradeRewards.LuckyTips); Assert.IsNull(PatrolEngine.Validate(s));
            id = BootOne(s, plain); WaitForCall(s, id, plain); credits = s.Credits;
            Assert.IsTrue(PatrolEngine.Collect(s, id, new Scripted(.99)));
            Assert.AreEqual(credits + 75, s.Credits, "no luck, no bonus"); Assert.AreEqual(1, s.LastCollection.JokeIndex, "he still tells the next joke");
            s.UpgradeRewards.JokeTips = 30; s.Credits += 290; Assert.IsNull(PatrolEngine.Validate(s)); // consistent ledger within bounds
            s.UpgradeRewards.JokeTips = 999; Assert.IsNotNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void HandbookCanCalmAnUpsetCustomerOnce()
        {
            var r = new SystemRandom(9); var s = Veteran(44);
            var id = BootOne(s, r); WaitForCall(s, id, r);
            Assert.IsTrue(s.Job(id).Customer.Upset);
            Assert.IsFalse(EquipmentRules.TryCalmCustomer(s, id, new Scripted(0)), "no handbook, no roll");
            Assert.IsFalse(s.Job(id).Customer.CalmChecked);
            Assert.IsTrue(EquipmentRules.Purchase(s, "bootman", "handbook", 0).Ok);
            Assert.IsFalse(EquipmentRules.TryCalmCustomer(s, id, new Scripted(.5)), "3% chance missed");
            Assert.IsFalse(EquipmentRules.TryCalmCustomer(s, id, new Scripted(0)), "only one roll per customer");
            Assert.IsTrue(s.Job(id).Customer.NeedsGreeting);
            Settle(s, id, r);
            PlayUntilPaid(s, 49, r);
            id = BootOne(s, r); WaitForCall(s, id, r);
            Assert.IsTrue(EquipmentRules.TryCalmCustomer(s, id, new Scripted(0)));
            Assert.IsFalse(s.Job(id).Customer.NeedsGreeting); Assert.IsTrue(PatrolEngine.CanCollect(s, id)); Assert.AreEqual(1, s.UpgradeRewards.Calmed);
        }

        // ------------------------------------------------------------------ Alex

        static GameState WithAlex(out IRandom r)
        {
            r = new SystemRandom(21); var s = Veteran(100);
            Assert.IsTrue(Alex.Hire(s, "hire-alex")); return s;
        }

        [Test]
        public void AlexIsHiredAtLevelThreeAndMayBeBoughtOnCredit()
        {
            var s = Veteran(99); Assert.IsFalse(Alex.Unlocked(s)); Assert.IsFalse(Alex.Hire(s));
            Assert.AreEqual("busy", Alex.Ask(s).Reason);
            s = Veteran(100); int credits = s.Credits;
            Assert.IsTrue(Alex.Hire(s, "hire")); Assert.AreEqual(credits - 1500, s.Credits); Assert.IsFalse(Alex.Hire(s, "hire-again"));
            Assert.AreEqual(8, Alex.BootStock(s).Ready); Assert.IsNull(PatrolEngine.Validate(s));

            s = Veteran(100); ShopRules.Purchase(s, "shoes", 0); ShopRules.Purchase(s, "toolkit", 0); ShopRules.Purchase(s, "service", 0); ShopRules.Purchase(s, "market", 0);
            int left = s.Credits; Assert.Less(left, 1500);
            Assert.IsTrue(Alex.Hire(s)); Assert.AreEqual(left - 1500, s.Credits); Assert.AreEqual(1500 - left, s.Rookie.Borrowed); Assert.AreEqual(1500 - left, Alex.Debt(s));
            Assert.IsNull(PatrolEngine.Validate(s), "a wallet in debt to Alex's hiring cost is a valid save");
            Assert.AreEqual("credits", ShopRules.Purchase(s, "uniform", 0).Reason, "nothing can be bought while in debt");
        }

        [Test]
        public void AlexAsksAndIsCoachedWithoutBooting()
        {
            var s = WithAlex(out _);
            string legal = s.JobsIn().First(j => j.Vehicle.CaseId == "paid").SlotId, unknown = s.JobsIn().First(j => j.Vehicle.CaseId == "unknown").SlotId, bad = Violation(s);
            Assert.IsTrue(Alex.Ask(s, legal).Ok); Assert.IsTrue(s.Job(legal).Inspected);
            Assert.AreEqual("busy", Alex.Ask(s, bad).Reason, "one question at a time");
            var a = Alex.Answer(s, true); Assert.IsTrue(a.Ok); Assert.IsFalse(a.Booted); Assert.AreEqual("wrong-yes", s.Rookie.Coaching);
            Assert.AreEqual(JobStatus.Parked, s.Job(legal).Status, "Alex never boots a legal car, even when told to");
            Assert.AreEqual("busy", Alex.Ask(s, bad).Reason, "the coaching card must be closed first"); Assert.IsTrue(Alex.AcknowledgeReport(s));
            Assert.AreEqual("no-cars", Alex.Ask(s, legal).Reason, "he does not ask twice about the same car");
            Assert.IsTrue(Alex.Ask(s, unknown).Ok); Alex.Answer(s, false); Assert.AreEqual("unverified", s.Rookie.Coaching); Alex.AcknowledgeReport(s);
            Assert.IsTrue(Alex.Ask(s, bad).Ok);
            Assert.IsFalse(PatrolEngine.Install(s, bad), "Bootman cannot boot the car Alex is asking about");
            Alex.Answer(s, false); Assert.AreEqual("declined", s.Rookie.Coaching); Alex.AcknowledgeReport(s);
            Assert.AreEqual(8, Alex.BootStock(s).Ready); Assert.AreEqual(8, PatrolEngine.Stats(s).Ready); Assert.IsNull(PatrolEngine.Validate(s));
        }

        static string AlexBoots(GameState s, IRandom r)
        {
            var id = NextViolation(s, r); Assert.IsTrue(Alex.Ask(s, id).Ok);
            var a = Alex.Answer(s, true); Assert.IsTrue(a.Booted); WaitForCall(s, id, r); return id;
        }

        [Test]
        public void AlexUsesHisOwnBootsAndPaysCommission()
        {
            var s = WithAlex(out var r); var id = AlexBoots(s, r);
            Assert.AreEqual(8, PatrolEngine.Stats(s).Ready, "Bootman's trunk is untouched"); Assert.AreEqual(6, Alex.BootStock(s).Ready);
            Assert.IsFalse(PatrolEngine.CanCollect(s, id), "Alex's job is Alex's to collect"); Assert.IsFalse(PatrolEngine.Collect(s, id, r));
            Assert.IsNull(PatrolEngine.Validate(s));
            int credits = s.Credits, paid = s.Paid;
            // rolls: mistake check (0.9 = no mistake), vacant visits
            var res = Alex.Collect(s, new Scripted(.9), "alex-collect-1");
            Assert.IsTrue(res.Ok); Assert.AreEqual(AlexKind.Full, res.Result.Kind);
            Assert.AreEqual(credits + 75 - 35, s.Credits, "7.5 fee less Alex's 3.5 commission"); Assert.AreEqual(paid + 1, s.Paid);
            Assert.AreEqual(8, Alex.BootStock(s).Ready); Assert.AreEqual("alex", s.LastCollection.Worker); Assert.IsTrue(s.Rookie.ReportOpen);
            Assert.AreEqual("unavailable", Alex.Collect(s, r, "alex-collect-1").Reason);
            Assert.IsNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void AlexSometimesDiscountsOrGivesItAwayWithAnExcuse()
        {
            var s = WithAlex(out var r); int free = 0, discount = 0, full = 0;
            for (int i = 0; i < 60; i++)
            {
                if (!s.JobsIn().Any(j => j.Status == JobStatus.Parked && PatrolEngine.Profile(j).Eligible && !s.Rookie.Seen.Contains(j.SlotId + ":" + j.Vehicle.Serial)))
                { for (int t = 0; t < 30; t++) { if (s.Remaining <= 0) PatrolEngine.StartShift(s); PatrolEngine.Tick(s, 1, r); } continue; }
                var id = AlexBoots(s, r); int credits = s.Credits, paid = s.Paid; var c = s.Job(id).Customer;
                var res = Alex.Collect(s, r);
                if (res.NeedsHelp)
                {
                    Assert.IsTrue(Alex.AcknowledgeHelp(s)); Assert.IsTrue(Alex.FinishHelp(s));
                    if (res.HelpKind == AlexHelpKind.Crash) { Settle(s, id, r); Assert.AreEqual(8, Alex.BootStock(s).Ready); Assert.IsNull(PatrolEngine.Validate(s)); continue; }
                    res = Alex.Collect(s, r); Assert.IsFalse(res.NeedsHelp, "the manager only has to come once");
                }
                Assert.IsTrue(res.Ok, res.Reason); var k = res.Result.Kind; int tip = s.LastCollection.Tip;
                if (k == AlexKind.Free) { free++; Assert.AreEqual(credits, s.Credits); Assert.AreEqual(paid, s.Paid, "a free removal is not a paid collection"); Assert.AreEqual(AlexKind.Free, Alex.Excuses[res.Result.ExcuseIndex].Kind); }
                else if (k == AlexKind.Discount) { discount++; Assert.AreEqual(credits + tip, s.Credits, "3.5 received, 3.5 commission"); Assert.AreEqual(paid + 1, s.Paid); }
                else { full++; Assert.AreEqual(credits + 40 + tip, s.Credits); }
                Assert.IsNull(PatrolEngine.Validate(s)); Assert.IsTrue(Alex.AcknowledgeReport(s));
            }
            Assert.Greater(full, free + discount, "most collections are at the full fee"); Assert.Greater(free + discount, 0, "about one in five goes wrong");
            Assert.AreEqual(s.Rookie.PaidCollections * 35, s.Rookie.CommissionTotal);
        }

        [Test]
        public void UpsetCustomerCanDemandTheManager()
        {
            var s = WithAlex(out var r); PlayUntilPaid(s, 104, r);
            var id = AlexBoots(s, r); Assert.IsTrue(s.Job(id).Customer.Upset);
            var res = Alex.Collect(s, new Scripted(0)); // 0 < 35% manager demand
            Assert.IsTrue(res.NeedsHelp); Assert.AreEqual(AlexHelpKind.Manager, res.HelpKind);
            Assert.AreEqual(JobStatus.Booted, s.Job(id).Status); Assert.IsNull(PatrolEngine.Validate(s));
            Assert.IsFalse(Alex.FinishHelp(s), "Bootman has to answer the call first"); Assert.IsFalse(PatrolEngine.CanCollect(s, id));
            Assert.IsTrue(Alex.AcknowledgeHelp(s)); Assert.IsTrue(Alex.FinishHelp(s));
            Assert.IsFalse(s.Job(id).Customer.NeedsGreeting);
            Assert.IsTrue(Alex.Collect(s, new Scripted(.9)).Result.Present); Assert.IsNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void AlexHandsACrashToBootmanAndGetsHisBootsBack()
        {
            var s = WithAlex(out var r); PlayUntilPaid(s, 118, r);
            Assert.AreEqual(119, s.NextCustomer);
            var id = AlexBoots(s, r); Assert.IsTrue(s.Job(id).Customer.CrashCase);
            var res = Alex.Collect(s, r); Assert.IsTrue(res.NeedsHelp); Assert.AreEqual(AlexHelpKind.Crash, res.HelpKind);
            Assert.IsFalse(PatrolEngine.RecordCrash(s, id), "still Alex's job until Bootman takes over");
            Assert.IsTrue(Alex.AcknowledgeHelp(s)); Assert.IsNull(PatrolEngine.Validate(s)); Assert.IsTrue(Alex.FinishHelp(s));
            Assert.AreEqual("handoff", s.Rookie.Coaching); Assert.IsFalse(s.Rookie.Pending.Present);
            Assert.AreEqual(6, Alex.BootStock(s).Ready, "the boots on the wreck are still Alex's"); Assert.AreEqual(8, PatrolEngine.Stats(s).Ready);
            Assert.IsNull(PatrolEngine.Validate(s));
            int credits = s.Credits; Settle(s, id, r);
            Assert.AreEqual(150, s.Credits - credits - s.LastCollection.Tip - s.LastCollection.UpgradeTip, "Bootman collects the full repair, no commission");
            Assert.AreEqual(8, Alex.BootStock(s).Ready); Assert.AreEqual(8, PatrolEngine.Stats(s).Ready); Assert.IsNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void AlexCannotBootMoreThanFourCars()
        {
            var s = WithAlex(out var r); int booted = 0;
            foreach (var id in s.JobsIn().Where(j => j.Status == JobStatus.Parked && PatrolEngine.Profile(j).Eligible).Select(j => j.SlotId).ToList())
            {
                Assert.IsTrue(Alex.Ask(s, id).Ok); var a = Alex.Answer(s, true);
                if (a.Booted) { booted++; s.Rookie.Pending = new AlexPending(); s.Job(id).Worker = ""; } // test shortcut: free Alex for the next car, boots stay his
                else { Assert.AreEqual("boots", a.Reason); break; }
            }
            Assert.AreEqual(4, booted); Assert.AreEqual(0, Alex.BootStock(s).Ready); Assert.AreEqual(8, PatrolEngine.Stats(s).Ready);
        }

        // ------------------------------------------------------------------ appeals

        /// <summary>Boots a car, waits for the driver and makes the story roll come up (0 < 25%).</summary>
        static string WithStory(GameState s, IRandom r, out CustomerAppeal appeal)
        {
            var id = BootOne(s, r); WaitForCall(s, id, r);
            while (s.Job(id).Customer.CrashCase)
            {
                Assert.IsFalse(Appeals.Prepare(s, id, new Scripted(0)), "crash customers have no story to tell");
                Settle(s, id, r); id = BootOne(s, r); WaitForCall(s, id, r);
            }
            if (s.Job(id).Customer.NeedsGreeting) PatrolEngine.Greet(s, id);
            Assert.IsTrue(Appeals.Prepare(s, id, new Scripted(0))); appeal = s.Job(id).Customer.Appeal;
            Assert.IsTrue(appeal.Present); Assert.AreEqual(AppealStage.Question, appeal.Stage);
            return id;
        }

        [Test]
        public void MostCustomersTellNoStoryAndTheRollHappensOnce()
        {
            var r = new SystemRandom(8); var s = Started();
            var id = BootOne(s, r);
            Assert.IsFalse(Appeals.Prepare(s, id, new Scripted(0)), "no story before the driver is back");
            WaitForCall(s, id, r);
            Assert.IsTrue(Appeals.Prepare(s, id, new Scripted(.25)), "25% or more: no story");
            Assert.IsFalse(s.Job(id).Customer.Appeal.Present); Assert.IsFalse(Appeals.Pending(s.Job(id).Customer));
            Assert.IsFalse(Appeals.Prepare(s, id, new Scripted(0)), "one roll per customer");
            Assert.IsFalse(Appeals.Answer(s, id, true)); Assert.IsTrue(PatrolEngine.CanCollect(s, id));
            Assert.IsNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void StoryMustBeAnsweredAndSetsTheFee()
        {
            var r = new SystemRandom(8); var s = Veteran(30);
            // keep the normal fee
            var id = WithStory(s, r, out var a);
            Assert.IsFalse(PatrolEngine.CanCollect(s, id), "the story has to be answered first"); Assert.AreEqual("appeal", PatrolEngine.CollectBlocker(s, id));
            Assert.IsFalse(Appeals.ChooseRelief(s, id, Relief.Free), "options only open after saying yes");
            Assert.IsNull(PatrolEngine.Validate(s));
            Assert.IsTrue(Appeals.Answer(s, id, false)); Assert.AreEqual(Relief.Full, a.Decision); Assert.IsFalse(Appeals.Answer(s, id, true), "a decision is final");
            int credits = s.Credits, paid = s.Paid; Assert.IsTrue(PatrolEngine.Collect(s, id, r));
            Assert.AreEqual(75, s.LastCollection.Fee); Assert.AreEqual(paid + 1, s.Paid); Assert.AreEqual(Relief.Full, s.LastCollection.Relief);
            // 3-credit discount
            id = WithStory(s, r, out a); Assert.IsTrue(Appeals.Answer(s, id, true)); Assert.AreEqual(AppealStage.Options, a.Stage);
            Assert.IsFalse(PatrolEngine.CanCollect(s, id)); Assert.IsFalse(Appeals.ChooseRelief(s, id, Relief.Full));
            Assert.IsTrue(Appeals.ChooseRelief(s, id, Relief.Discount)); Assert.AreEqual(30, PatrolEngine.RemovalFee(s, id));
            credits = s.Credits; paid = s.Paid; int ready = PatrolEngine.Stats(s).Ready; Assert.IsTrue(PatrolEngine.Collect(s, id, r));
            Assert.AreEqual(credits + 30 + s.LastCollection.Tip, s.Credits); Assert.AreEqual(paid + 1, s.Paid); Assert.AreEqual(1, s.Mercy.Discounted);
            Assert.AreEqual(ready + 2, PatrolEngine.Stats(s).Ready); Assert.IsNull(PatrolEngine.Validate(s));
            // free removal: both boots back, no money, not a paid collection
            id = WithStory(s, r, out a); Assert.IsTrue(Appeals.Answer(s, id, true)); Assert.IsTrue(Appeals.ChooseRelief(s, id, Relief.Free));
            credits = s.Credits; paid = s.Paid; ready = PatrolEngine.Stats(s).Ready; Assert.IsTrue(PatrolEngine.Collect(s, id, r));
            Assert.AreEqual(credits, s.Credits); Assert.AreEqual(paid, s.Paid); Assert.AreEqual(1, s.Mercy.Free); Assert.IsTrue(s.LastCollection.Free);
            Assert.AreEqual(ready + 2, PatrolEngine.Stats(s).Ready); Assert.IsNull(PatrolEngine.Validate(s));
            // changing your mind at the options step keeps the normal fee
            id = WithStory(s, r, out a); Appeals.Answer(s, id, true); Assert.IsTrue(Appeals.Answer(s, id, false)); Assert.AreEqual(75, PatrolEngine.RemovalFee(s, id));
            s.Mercy.Discounted = 40; Assert.IsNotNull(PatrolEngine.Validate(s), "invented discounts break the ledger");
        }

        [Test]
        public void StoriesFitTheViolationDoNotRepeatAndHeartfeltOnesWaitForLevelThree()
        {
            var r = new SystemRandom(13); var s = Veteran(30); var told = new List<string>();
            for (int i = 0; i < 9; i++)
            {
                var id = WithStory(s, r, out var a); var story = Appeals.Get(a.Id);
                Assert.IsFalse(story.Heartfelt, "heartfelt stories need Level 3 and Alex"); Assert.IsTrue(story.Matches(s.Job(id).Vehicle.CaseId), a.Id + " on " + s.Job(id).Vehicle.CaseId);
                told.Add(a.Id); Appeals.Answer(s, id, false); Settle(s, id, r);
            }
            Assert.AreEqual(told.Take(4).Distinct().Count(), 4, "no repeats while unheard stories remain");
            s = WithAlex(out var r2); bool heartfelt = false;
            for (int i = 0; i < 30 && !heartfelt; i++) { var id = WithStory(s, r2, out var a); heartfelt = Appeals.Get(a.Id).Heartfelt; Appeals.Answer(s, id, false); Settle(s, id, r2); }
            Assert.IsTrue(heartfelt); Assert.IsNull(PatrolEngine.Validate(s));
            Assert.AreEqual(14, Appeals.Stories.Length); Assert.AreEqual(5, Appeals.Stories.Count(x => x.Heartfelt));
        }

        // ------------------------------------------------------------------ rival

        [Test]
        public void EveryFiftiethCollectionQueuesTheRivalWhoLocksOneCustomer()
        {
            var r = new SystemRandom(17); var s = Veteran(49);
            var a = BootOne(s, r); var b = BootOne(s, r); WaitForCall(s, a, r); WaitForCall(s, b, r);
            Assert.AreEqual(0, s.RivalQueue.Count); Assert.IsNull(Rival.AssignTarget(s));
            Settle(s, a, r); Assert.AreEqual(50, s.Paid); Assert.AreEqual(1, s.RivalQueue.Count); Assert.AreEqual("pending", s.RivalQueue[0].Stage);
            Assert.IsTrue(PatrolEngine.CanCollect(s, b) || s.Job(b).Customer.NeedsGreeting, "nothing is locked until she picks someone");
            var e = Rival.AssignTarget(s); Assert.AreEqual(b, e.TargetSlot); Assert.AreEqual("conspire", e.Stage);
            if (s.Job(b).Customer.NeedsGreeting) PatrolEngine.Greet(s, b);
            Assert.IsFalse(PatrolEngine.CanCollect(s, b)); Assert.AreEqual("rival", PatrolEngine.CollectBlocker(s, b)); Assert.IsFalse(PatrolEngine.Collect(s, b, r));
            Assert.IsFalse(Appeals.Prepare(s, b, r)); Assert.IsNull(PatrolEngine.Validate(s));
            Assert.IsFalse(Rival.Update(s, "excuse", 0), "stages cannot be skipped"); Assert.IsFalse(Rival.Finish(s));
            Assert.IsTrue(Rival.Update(s, "conspire", 2)); Assert.IsFalse(Rival.Update(s, "conspire", 1), "time does not run backwards");
            for (var stage = "conspire"; stage != null; stage = Rival.NextStage(stage)) Assert.IsTrue(Rival.Update(s, stage, Rival.Stages[Rival.StageIndex(stage)].Seconds), stage);
            Assert.IsFalse(Rival.Update(s, "conspire", 0)); Assert.IsNull(PatrolEngine.Validate(s));
            int credits = s.Credits, ready = PatrolEngine.Stats(s).Ready;
            Assert.IsTrue(Rival.Finish(s)); Assert.IsFalse(Rival.Finish(s));
            Assert.AreEqual(1, s.RivalsCompleted); Assert.AreEqual(0, s.RivalQueue.Count); Assert.AreEqual(credits, s.Credits); Assert.AreEqual(ready, PatrolEngine.Stats(s).Ready, "she never gets the boots");
            Assert.IsTrue(PatrolEngine.Collect(s, b, r)); Assert.IsNull(PatrolEngine.Validate(s));
            s.RivalsCompleted = 0; Assert.IsNotNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void RivalSceneNumbersMatchSource()
        {
            Assert.AreEqual(29, Rival.Stages.Length); Assert.AreEqual(126.8f, Rival.Duration(), 1e-3f);
            var knee = Rival.Frame("knee", 30); Assert.IsTrue(knee.Crying); Assert.IsTrue(knee.CanContinue); Assert.AreEqual(30, knee.Remaining); Assert.AreEqual(.5f, knee.Progress, 1e-5f);
            Assert.IsTrue(Rival.Frame("threat", 0).Scared); Assert.AreEqual(1f, Rival.Frame("escape", 1).TreeDown); Assert.AreEqual(0f, Rival.Frame("push", 99).TreeDown);
            Assert.IsTrue(Rival.Frame("finish", .7f).Complete); Assert.IsNull(Rival.NextStage("finish")); Assert.AreEqual("customer", Rival.NextStage("conspire"));
        }

        [Test]
        public void RivalTakesAlexsCustomerAwayFromHim()
        {
            var s = WithAlex(out var r); PlayUntilPaid(s, 149, r);
            var mine = BootOne(s, r); WaitForCall(s, mine, r);
            var his = AlexBoots(s, r);
            Settle(s, mine, r); Assert.AreEqual(150, s.Paid); Assert.AreEqual(1, s.RivalQueue.Count);
            Assert.AreEqual("", Rival.AssignTarget(s).TargetSlot, "she does not approach Alex's customers");
            s.RivalQueue[0].TargetSlot = his; s.RivalQueue[0].Serial = s.Job(his).Vehicle.Serial; s.RivalQueue[0].Stage = "conspire"; // source-allowed edge: target fixed before Alex took the job
            var res = Alex.Collect(s, r); Assert.IsTrue(res.Handoff); Assert.AreEqual("", s.Job(his).Worker); Assert.AreEqual("handoff", s.Rookie.Coaching);
            Assert.AreEqual(6, Alex.BootStock(s).Ready); Assert.IsNull(PatrolEngine.Validate(s));
        }

        // ------------------------------------------------------------------ town events

        [Test]
        public void ANeighbourAsksForADonationOnceInEveryHundredBoots()
        {
            var r = new SystemRandom(23); var s = Started(); var asked = new List<int>();
            for (int paid = 1; paid <= 300; paid++)
            {
                PlayUntilPaid(s, paid, r);
                while (Community.Current(s) != null)
                {
                    var req = Community.Begin(s); asked.Add(req.Id); Assert.AreEqual("approach", req.Stage);
                    Assert.IsFalse(Community.ChooseDonation(s, true), "he has not asked yet"); Assert.IsFalse(Community.Update(s, "leave", 0), "nobody leaves before an answer");
                    Assert.IsTrue(Community.Update(s, "asking", 1)); Assert.IsNull(PatrolEngine.Validate(s));
                    int credits = s.Credits; bool yes = asked.Count % 2 == 1;
                    Assert.IsTrue(Community.ChooseDonation(s, yes, "donate-" + req.Id)); Assert.IsFalse(Community.ChooseDonation(s, !yes), "one answer per request");
                    Assert.AreEqual(credits - (yes ? 40 : 0), s.Credits); Assert.AreEqual(yes ? "blessing" : "leave", req.Stage);
                    Assert.IsFalse(Community.Update(s, "asking", 0), "the scene does not run backwards");
                    if (yes) { Assert.IsFalse(Community.Finish(s)); Assert.IsTrue(Community.Update(s, "leave", 0)); }
                    Assert.IsNull(PatrolEngine.Validate(s)); Assert.IsTrue(Community.Finish(s));
                }
            }
            Assert.AreEqual(3, asked.Count, "one request in each hundred booted cars");
            Assert.IsTrue(asked[0] >= 1 && asked[0] <= 100 && asked[1] >= 101 && asked[1] <= 200 && asked[2] >= 201 && asked[2] <= 300, string.Join(",", asked));
            Assert.AreEqual(80, s.Community.Donated); Assert.AreEqual(2, s.Community.Helpers.Count);
            Assert.AreEqual(s.Paid + s.JobsIn().Count(j => j.Status == JobStatus.Booted), s.Community.TotalBooted);
            s.Community.Donated = 0; Assert.IsNotNull(PatrolEngine.Validate(s), "donations are part of the wallet ledger");
        }

        [Test]
        public void DonationNeedsFourCredits()
        {
            var r = new SystemRandom(2); var s = Started();
            s.Community.NextAt = 1; var id = BootOne(s, r);
            var req = Community.Begin(s); Assert.IsNotNull(req); Community.Update(s, "asking", 0);
            s.Shop.Scenery.Add(new SceneryOwned { Area = "front", Id = "pinwheels" }); s.Credits -= 250; Assert.IsNull(PatrolEngine.Validate(s));
            s.Credits = 30; Assert.IsFalse(Community.ChooseDonation(s, true), "3 credits cannot give 4"); Assert.AreEqual(30, s.Credits);
            Assert.IsTrue(Community.ChooseDonation(s, false)); Assert.IsTrue(Community.Finish(s)); Assert.AreEqual(0, s.Community.Helpers.Count);
        }

        [Test]
        public void DailyTallyCountsBootedCarsPerLocalDay()
        {
            var s = Veteran(100); Alex.Hire(s); string mon = DailyBoots.Key(new DateTime(2026, 12, 7)), tue = "2026-12-08";
            Assert.AreEqual("2026-12-07", mon);
            var a = Violation(s); PatrolEngine.Inspect(s, a); Assert.IsTrue(PatrolEngine.Install(s, a, "i1", mon));
            var b = Violation(s); Assert.IsTrue(Alex.Ask(s, b).Ok); Assert.IsTrue(Alex.Answer(s, true, "i2", mon).Booted);
            var c = Violation(s); PatrolEngine.Inspect(s, c); Assert.IsTrue(PatrolEngine.Install(s, c, "i3", tue));
            var d = Violation(s); PatrolEngine.Inspect(s, d); Assert.IsTrue(PatrolEngine.Install(s, d, "i4", "not-a-date"));
            Assert.AreEqual(2, DailyBoots.Booted(s, mon)); Assert.AreEqual(1, DailyBoots.Booted(s, tue)); Assert.AreEqual(0, DailyBoots.Booted(s, "2026-12-09"));
            s.DailyBoots.Add(new DayCount { Day = "junk", Count = -5 }); Assert.IsNull(PatrolEngine.Validate(s)); Assert.AreEqual(2, s.DailyBoots.Count, "bad tally rows are dropped, not fatal");
        }

        [Test]
        public void BootmanGetsBoredAfterTwoQuietMinutes()
        {
            var clock = new BoredomClock(); var b = new BoredomState(); var r = new SystemRandom(1);
            Assert.IsNull(clock.Update(119)); Assert.AreEqual("yawn", clock.Update(1)); Assert.IsNull(clock.Update(500), "one bit at a time");
            clock.Complete(); Assert.IsNull(clock.Update(29)); Assert.AreEqual("variety", clock.Update(1));
            clock.Activity(); Assert.IsNull(clock.Update(100)); Assert.IsNull(clock.Update(100, enabled: false)); Assert.IsNull(clock.Update(119)); Assert.AreEqual("yawn", clock.Update(1));
            var seen = new List<string>(); string last = null;
            for (int i = 0; i < 18; i++) { var k = Boredom.Draw(b, r); Assert.AreNotEqual("yawn", k); Assert.AreNotEqual(last, k, "never the same bit twice in a row"); last = k; seen.Add(k); }
            Assert.AreEqual(6, seen.Take(6).Distinct().Count());
            Assert.AreEqual(7f, Boredom.Duration("pushups")); var f = Boredom.Frame("pushups", 3.5f); Assert.AreEqual(1, f.Reps); Assert.IsFalse(f.Complete);
            Assert.AreEqual("Yaaawn…", Boredom.Frame("yawn", 4).Line); Assert.IsTrue(Boredom.Frame("yawn", 4).Complete);
            var s = Started(); s.Boredom = b; Assert.IsNull(PatrolEngine.Validate(s)); s.Boredom.Bag.Add("yawn"); Assert.IsNotNull(PatrolEngine.Validate(s));
        }

        // ------------------------------------------------------------------ commands layer used by the screens

        static PatrolCommands Commands(GameState s, IRandom r, Action save = null, long now = 1_000_000) =>
            new PatrolCommands(() => s, r, save, () => now, () => "2026-12-08");

        [Test]
        public void ShopScreenRowsExplainWhatCanBeBoughtAndBuyingSavesOnce()
        {
            var s = Veteran(22); int saves = 0, changes = 0; var c = Commands(s, new SystemRandom(1), () => saves++); c.Changed += () => changes++;
            var rows = c.ShopRows(); Assert.AreEqual(ShopRules.Items.Length, rows.Count);
            string Why(string id) => rows.First(x => x.Item.Id == id).Reason;
            Assert.IsNull(Why("shoes")); Assert.AreEqual("credits", Why("toolkit")); Assert.AreEqual("owned", Why("courtyard")); Assert.AreEqual("prerequisite", Why("market")); Assert.IsNull(Why("xs"));
            Assert.AreEqual(2, rows.First(x => x.Item.Id == "xs").EnergyLeftToday);
            Assert.AreEqual("credits", c.Buy("toolkit").Reason); Assert.AreEqual(0, saves);
            Assert.IsTrue(c.Buy("shoes").Ok); Assert.AreEqual(1, saves); Assert.AreEqual(1, changes);
            Assert.AreEqual("owned", c.ShopRows().First(x => x.Item.Id == "shoes").Reason);
            Assert.IsTrue(c.Buy("xs", operationId: "tap-1").Ok); Assert.AreEqual("duplicate", c.Buy("xs", operationId: "tap-1").Reason, "a double tap with the same id buys one");
            Assert.IsTrue(c.Buy("xs").Ok); Assert.AreEqual("daily-limit", c.ShopRows().First(x => x.Item.Id == "xs").Reason);
            foreach (var row in c.ShopRows()) Assert.AreEqual(row.CanBuy, c.Buy(row.Item.Id).Ok, row.Item.Id + " row and purchase agree");
            Assert.IsNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void EquipmentAndAlexScreensWorkThroughCommands()
        {
            var s = Veteran(100); var r = new SystemRandom(31); long now = 1_000_000; int saves = 0;
            var c = new PatrolCommands(() => s, r, () => saves++, () => now, () => "2026-12-08");
            Assert.AreEqual(11, c.EquipmentRows().Count); Assert.AreEqual(3, c.EquipmentRows("alex").Count);
            Assert.IsTrue(c.BuyEquipment("bootman", "gloves").Ok); Assert.IsTrue(c.UpgradeEquipment("bootman", "gloves").Ok);
            Assert.AreEqual(0, c.FinishUpgrades().Count); now += 60_000; Assert.AreEqual(1, c.FinishUpgrades().Count);
            Assert.AreEqual(2, c.EquipmentRows().First(x => x.Id == "gloves").Tier);

            var a = c.Alex; Assert.IsTrue(a.Unlocked); Assert.IsTrue(a.CanHire); Assert.AreEqual(1500, a.HireCost); Assert.IsFalse(a.CanAsk);
            Assert.IsTrue(c.HireAlex()); Assert.IsFalse(c.HireAlex()); Assert.IsTrue(c.Alex.CanAsk);
            var legal = s.JobsIn().First(j => j.Vehicle.CaseId == "paid").SlotId;
            Assert.IsTrue(c.AlexAsk(legal).Ok); Assert.IsTrue(c.Alex.WaitingForAnswer); c.AlexAnswer(true);
            Assert.AreEqual("Hang on, Boss. We do not have a verified violation here.", c.Alex.CoachingText); Assert.IsTrue(c.AlexCloseReport());
            var bad = Violation(s); Assert.IsTrue(c.AlexAsk(bad).Ok); Assert.IsTrue(c.AlexAnswer(true).Booted);
            Assert.AreEqual(1, c.BootedToday); Assert.IsFalse(c.Alex.CanCollect); WaitForCall(s, bad, r); Assert.IsTrue(c.Alex.CanCollect);
            var res = c.AlexCollect();
            if (res.NeedsHelp) { Assert.IsTrue(c.AlexAcknowledgeHelp()); Assert.IsTrue(c.AlexFinishHelp()); res = c.AlexCollect(); }
            Assert.IsTrue(res.Result.Present); Assert.IsTrue(c.Alex.ReportOpen); Assert.AreEqual(6 + 2, c.Alex.Boots.Ready);
            Assert.Greater(saves, 5); Assert.IsNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void RivalAndCommunityScenesCanBeDrivenByFrameTime()
        {
            var r = new SystemRandom(17); var s = Veteran(49); var c = Commands(s, r);
            var a = BootOne(s, r); var b = BootOne(s, r); WaitForCall(s, a, r); WaitForCall(s, b, r);
            Assert.IsNull(c.RivalStep(.1f)); Settle(s, a, r);
            var first = c.RivalStep(.1f); Assert.IsTrue(first.HasValue); Assert.AreEqual("conspire", first.Value.Stage.Id); Assert.IsTrue(c.RivalActive);
            Assert.IsFalse(c.RivalContinue(), "only the crying minute can be skipped");
            float clock = 0; bool cried = false;
            for (int i = 0; i < 100000 && c.RivalEvent != null; i++)
            {
                var f = c.RivalStep(.1f); clock += .1f;
                if (f.HasValue && f.Value.CanContinue && !cried) { cried = true; Assert.IsTrue(c.RivalContinue()); }
                Assert.IsNull(PatrolEngine.Validate(s));
            }
            Assert.IsNull(c.RivalEvent); Assert.AreEqual(1, s.RivalsCompleted); Assert.Less(clock, Rival.Duration() - 50, "continue skipped most of the minute");
            if (s.Job(b).Customer.NeedsGreeting) PatrolEngine.Greet(s, b); Assert.IsTrue(PatrolEngine.CanCollect(s, b));

            Assert.IsNull(c.CommunityStep(.1f)); s.Community.NextAt = s.Community.TotalBooted + 1; BootOne(s, r);
            var req = c.CommunityStep(.1f); Assert.AreEqual("approach", req.Stage); Assert.IsFalse(c.CanDonate);
            for (int i = 0; i < 100; i++) c.CommunityStep(.1f);
            Assert.AreEqual("asking", c.CommunityRequest.Stage, "waits for the player"); Assert.IsTrue(c.CanDonate);
            int credits = s.Credits; Assert.IsTrue(c.Donate(true)); Assert.AreEqual(credits - 40, s.Credits); Assert.AreEqual(40, c.DonatedTotal);
            for (int i = 0; i < 100 && c.CommunityRequest != null; i++) c.CommunityStep(.1f);
            Assert.IsNull(c.CommunityRequest); Assert.IsNull(PatrolEngine.Validate(s));
        }

        // ------------------------------------------------------------------ replay protection

        [Test]
        public void LateRetryOfAnOlderRequestIsNeverAppliedTwice()
        {
            var s = Veteran(60); int start = s.Credits;
            Assert.IsTrue(ShopRules.Purchase(s, "xs", 1000, operationId: "buy-xs-1").Ok);
            Assert.IsTrue(ShopRules.Purchase(s, "pinwheels", 1000, operationId: "buy-pin-1").Ok);
            Assert.AreEqual("duplicate", ShopRules.Purchase(s, "xs", 2000, operationId: "buy-xs-1").Reason);
            Assert.AreEqual(start - 150 - 250, s.Credits); Assert.AreEqual(1, s.Shop.Energy.Purchases.Count);
            for (int i = 0; i < 150; i++) { var j = s.JobsIn().First(x => x.Status == JobStatus.Parked && PatrolEngine.Profile(x).Eligible); PatrolEngine.Inspect(s, j.SlotId); Assert.IsTrue(PatrolEngine.Install(s, j.SlotId, "install-" + i)); j.Status = JobStatus.Parked; j.Wait = 0; }
            Assert.IsFalse(PatrolEngine.IsReplay(s, "buy-xs-1"), "only the most recent hundred ids are remembered");
            s.Community.TotalBooted = Community.TotalBooted(s); s.TicketDrops = new TicketDropState(); // the loop above un-boots cars by hand
            Assert.LessOrEqual(s.RecentOperations.Count, PatrolEngine.OperationMemory); Assert.IsNull(PatrolEngine.Validate(s));
        }

        // ------------------------------------------------------------------ fast pass, saves

        [Test]
        public void FastPassGrantAppliesExactlyOnce()
        {
            var s = Started(); Assert.AreEqual(-1, ShopRules.ApplyFastPass(s, " "));
            Assert.AreEqual(50000, ShopRules.ApplyFastPass(s, "grant-abc")); Assert.AreEqual(0, ShopRules.ApplyFastPass(s, "grant-abc")); Assert.AreEqual(0, ShopRules.ApplyFastPass(s, "grant-other"));
            Assert.AreEqual(300 + 50000, s.Credits); Assert.AreEqual(3, s.Level); Assert.IsTrue(s.Rookie.Hired); Assert.AreEqual(0, s.Rookie.InvestCost);
            Assert.IsTrue(ShopRules.LotUnlocked(s, "market")); Assert.IsNull(PatrolEngine.Validate(s));
            var t = Started(); t.Credits += 50000; Assert.IsNotNull(PatrolEngine.Validate(t), "credits without a recorded grant are rejected");
            t = Started(); t.Level = 3; Assert.IsNotNull(PatrolEngine.Validate(t));
        }

        [Test]
        public void PrototypeSavesUpgradeInPlace()
        {
            var r = new SystemRandom(4); var s = Started(); PlayUntilPaid(s, 3, r);
            s.Schema = 1; s.Shop = null; s.Equipment = null; s.Rookie = null; s.UpgradeRewards = null; s.FastPass = null; // what a schema-1 file lacks
            s.Mercy = null; s.RivalQueue = null; s.Community = null; s.DailyBoots = null; s.Boredom = null; s.RecentOperations = null;
            Assert.IsNull(PatrolEngine.Validate(s)); Assert.AreEqual(Rules.SaveSchema, s.Schema);
            Assert.AreEqual(300 + 3 * 75, s.Credits); PlayUntilPaid(s, 5, r);
            var future = Started(); future.Schema = Rules.SaveSchema + 1; Assert.AreEqual("schema", PatrolEngine.Validate(future));
        }

        [Test]
        public void ValidateRejectsStuckOrInconsistentCustomers()
        {
            var r = new SystemRandom(6); var s = Started();
            var id = BootOne(s, r); s.Job(id).Wait = 0;
            Assert.IsNotNull(PatrolEngine.Validate(s), "a due call with no customer would strand two boots");
            s = Started(); id = BootOne(s, r); WaitForCall(s, id, r); Assert.IsNull(PatrolEngine.Validate(s));
            s.Job(id).Customer.Number = 50; Assert.IsNotNull(PatrolEngine.Validate(s), "customer number from the future");
            s.Job(id).Customer.Number = 1; s.Job(id).Customer.Upset = true; s.Job(id).Customer.Greeted = false; Assert.IsNotNull(PatrolEngine.Validate(s), "upset flag must follow the every-fifth rule");
            s.Job(id).Customer.Upset = false; s.Job(id).Customer.Greeted = true; Assert.IsNull(PatrolEngine.Validate(s));
            s.Job(id).Customer.CrashCase = true; s.Job(id).Customer.CrashStage = CrashStage.Ready; Assert.IsNotNull(PatrolEngine.Validate(s), "a fabricated crash fee is rejected");
            s = Veteran(10); var a = BootOne(s, r); var b = BootOne(s, r); WaitForCall(s, a, r); WaitForCall(s, b, r);
            s.Job(b).Customer.Number = s.Job(a).Customer.Number; s.Job(b).Customer.Upset = s.Job(a).Customer.Upset; s.Job(b).Customer.Greeted = true;
            Assert.IsNotNull(PatrolEngine.Validate(s), "duplicate customer numbers");
        }

        // ---------------------------------------------------------------- other lots and lot travel

        [Test]
        public void TownHasFourLotsWithTheWebGameBaysAndStartingCars()
        {
            Assert.AreEqual(FrontLot.Slots.Count, Lots.In("front").Count);
            Assert.AreEqual(11, Lots.In("courtyard").Count, "ten bays and the fire-lane opening");
            Assert.AreEqual(20, Lots.In("service").Count(x => !x.Special)); Assert.AreEqual(8, Lots.In("market").Count);
            Assert.AreEqual(Lots.All.Count, Lots.All.Select(x => x.Id).Distinct().Count());
            CollectionAssert.AreEqual(new[] { "double", "reservedMissing", "accessValid" }, Lots.In("courtyard").Take(3).Select(x => x.Initial.CaseId).ToArray());
            CollectionAssert.AreEqual(new[] { "accessExpired", "delivery", "unknown" }, Lots.In("service").Take(3).Select(x => x.Initial.CaseId).ToArray());
            foreach (var slot in Lots.All) Assert.Contains(slot.Initial.CaseId, slot.Zone == "delivery30" ? Cases.Delivery30Refill.ToList() : Cases.ZoneCases[slot.Zone].ToList(), slot.Id);
            foreach (var area in new[] { "courtyard", "service", "market" })
                Assert.LessOrEqual(Lots.In(area).Count(x => !x.StartsVacant && x.Initial.CaseId == "fire"), 1, "one fire-lane car per lot");
            var s = Started(); Assert.IsNull(PatrolEngine.Validate(s)); Assert.AreEqual(Lots.All.Count, s.Jobs.Count);
            Assert.AreEqual(JobStatus.Vacant, s.Job("courtyard-firelane").Status);
            Assert.AreEqual(s.Jobs.Count, s.Jobs.Select(j => j.Vehicle.Serial).Distinct().Count());
            Assert.IsTrue(s.Jobs.All(j => j.Vehicle.Serial < s.NextSerial));
        }

        [Test]
        public void LockedLotsCannotBeVisitedAndCarsElsewhereCannotBeWorked()
        {
            var r = new SystemRandom(2); var s = Started();
            var locked = PatrolEngine.VisitLot(s, "courtyard", r); Assert.IsFalse(locked.Changed); Assert.AreEqual("locked", locked.Reason); Assert.AreEqual("front", s.Area);
            Assert.IsFalse(PatrolEngine.VisitLot(s, "nowhere", r).Changed); Assert.IsFalse(PatrolEngine.VisitLot(s, "front", r).Changed);
            string far = Lots.In("courtyard")[0].Id; int inspections = s.Inspections;
            Assert.IsFalse(PatrolEngine.Inspect(s, far)); Assert.IsFalse(PatrolEngine.Install(s, far)); Assert.AreEqual(inspections, s.Inspections);

            s = Veteran(Rules.CourtyardCollections); string near = Violation(s); PatrolEngine.Inspect(s, near); Assert.IsTrue(PatrolEngine.Install(s, near));
            var went = PatrolEngine.VisitLot(s, "courtyard", r); Assert.IsTrue(went.Changed); Assert.AreEqual("courtyard", s.Area); Assert.AreEqual(1, s.Visit("courtyard").Visits);
            Assert.IsNull(PatrolEngine.Validate(s));
            Assert.IsTrue(PatrolEngine.Inspect(s, far)); Assert.IsTrue(PatrolEngine.Install(s, far), "the double-parked courtyard car");
            WaitForCall(s, near, r); Assert.IsFalse(PatrolEngine.CanCollect(s, near), "the front-lot customer waits until Bootman drives back");
            Assert.IsFalse(PatrolEngine.Collect(s, near, r)); Assert.AreEqual(4, PatrolEngine.Stats(s).Deployed, "boots in both lots count against the same eight");
            PatrolEngine.VisitLot(s, "front", r); Settle(s, near, r); Assert.AreEqual(Rules.CourtyardCollections + 1, s.Paid);
            Assert.IsNull(PatrolEngine.Validate(s));
            s.Area = "market"; Assert.AreEqual("area", PatrolEngine.Validate(s), "standing in a lot that is not unlocked");
        }

        [Test]
        public void ThirdEmptyReturnToALotBringsAViolator()
        {
            var r = new SystemRandom(8); var s = Veteran(Rules.CourtyardCollections);
            foreach (var j in s.JobsIn("courtyard")) { j.Status = JobStatus.Vacant; j.Inspected = true; j.VacantVisits = 50; }
            foreach (var j in s.JobsIn("front")) if (!PatrolEngine.Profile(j).Eligible) { j.Status = JobStatus.Vacant; j.Inspected = true; j.VacantVisits = 50; }
            Assert.IsNull(PatrolEngine.Validate(s));
            for (int trip = 1; trip <= 3; trip++)
            {
                Assert.IsEmpty(PatrolEngine.VisitLot(s, "courtyard", r).Arrivals);
                Assert.AreEqual(trip == 1 ? 0 : trip - 1, s.Visit("courtyard").EmptyReturns);
                Assert.IsFalse(s.Arrival.Active, "no guaranteed car before the third empty return");
                PatrolEngine.VisitLot(s, "front", r); Assert.AreEqual(0, s.Visit("front").EmptyReturns, "the front lot still has work");
            }
            PatrolEngine.VisitLot(s, "courtyard", r);
            Assert.IsTrue(s.Arrival.Active); Assert.AreEqual("courtyard", s.Arrival.Area); Assert.IsNull(PatrolEngine.Validate(s));
            string slot = s.Arrival.SlotId; PatrolEngine.Tick(s, Rules.DriveInSeconds, r);
            Assert.AreEqual(JobStatus.Parked, s.Job(slot).Status); Assert.IsTrue(PatrolEngine.Profile(s.Job(slot)).Eligible);
            Assert.AreEqual(0, s.Visit("courtyard").EmptyReturns); Assert.IsNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void ReturningToALotRefillsSpacesThatEmptiedAndKeepsItsArrivalClock()
        {
            var r = new SystemRandom(3); var s = Veteran(Rules.CourtyardCollections);
            var bay = s.Job(Lots.In("courtyard")[5].Id); int oldSerial = bay.Vehicle.Serial; bay.Status = JobStatus.Vacant; bay.Inspected = true; bay.VacantVisits = 1;
            Assert.IsEmpty(PatrolEngine.VisitLot(s, "courtyard", r).Arrivals, "the space sits out one visit first");
            s.TrafficWait = 7; PatrolEngine.VisitLot(s, "front", r); Assert.AreEqual(7f, s.Visit("courtyard").Wait); Assert.AreEqual(0f, s.TrafficWait);
            var back = PatrolEngine.VisitLot(s, "courtyard", r);
            CollectionAssert.AreEqual(new[] { bay.SlotId }, back.Arrivals); Assert.AreEqual(JobStatus.Parked, bay.Status); Assert.AreNotEqual(oldSerial, bay.Vehicle.Serial);
            Assert.AreEqual(JobStatus.Vacant, s.Job("courtyard-firelane").Status, "the fire-lane opening only fills from traffic");
            Assert.IsNull(PatrolEngine.Validate(s));
            Assert.AreEqual(Rules.ArrivalWait, PatrolEngine.ArrivalWait(s));
            s.FastPass.Active = true; Assert.AreEqual(Rules.SlowArrivalWait, PatrolEngine.ArrivalWait(s), "three or more open lots slow arrivals down");
        }

        [Test]
        public void FrontLotOnlySavesGainTheOtherLotsOnLoad()
        {
            var r = new SystemRandom(5); var s = Started(); PlayUntilPaid(s, 4, r); int credits = s.Credits, next = s.NextSerial;
            s.Jobs.RemoveAll(j => Lots.AreaOf(j.SlotId) != "front"); s.AreaVisits.Clear(); s.Schema = 2; s.Secret = null; s.Maintenance = null; // what a schema-2 file holds
            Assert.IsNull(PatrolEngine.Validate(s)); Assert.AreEqual(Rules.SaveSchema, s.Schema);
            Assert.AreEqual(Lots.All.Count, s.Jobs.Count); Assert.AreEqual(credits, s.Credits); Assert.AreEqual(4, s.Paid);
            Assert.AreEqual(next + Lots.All.Count - FrontLot.Slots.Count, s.NextSerial, "new cars take fresh serials");
            s.Jobs.RemoveAt(s.Jobs.Count - 1); Assert.IsNotNull(PatrolEngine.Validate(s), "a current save with a missing space is rejected, not patched");
        }

        [Test]
        public void LotTravelCommandSavesAndListsLots()
        {
            var s = Veteran(Rules.CourtyardCollections); int saves = 0; var c = Commands(s, new SystemRandom(1), () => saves++);
            var rows = c.LotRows(); Assert.AreEqual(4, rows.Count);
            Assert.IsTrue(rows.Single(x => x.area.Id == "front").here); Assert.IsTrue(rows.Single(x => x.area.Id == "courtyard").unlocked); Assert.IsFalse(rows.Single(x => x.area.Id == "service").unlocked);
            Assert.AreEqual("locked", c.VisitLot("service").Reason); Assert.AreEqual(0, saves);
            Assert.IsTrue(c.VisitLot("courtyard").Changed); Assert.AreEqual(1, saves); Assert.AreEqual("courtyard", c.Area);
        }

        // ---------------------------------------------------------------- town events that need lot travel

        /// <summary>A save with every core lot open (courtyard by collections, Rear lot bought).</summary>
        static GameState WithRearLot()
        {
            var s = Veteran(Rules.CourtyardCollections + 40);
            Assert.IsTrue(ShopRules.Purchase(s, "service", 0).Ok, "buy the Rear lot"); Assert.IsNull(PatrolEngine.Validate(s));
            return s;
        }

        [Test]
        public void PaidHelperPointsOutTwoRearLotViolationsAfterTwoBootsElsewhere()
        {
            var r = new SystemRandom(9); var s = WithRearLot(); var c = Commands(s, r);
            s.Community.Requests.Add(new CommunityRequest { Id = s.Community.TotalBooted, Area = "front", Stage = "asking" });
            Assert.IsTrue(c.Donate(true)); var helper = s.Community.Helpers.Single(); Assert.AreEqual("waiting", helper.Phase);
            s.Community.Requests[0].Stage = "leave"; Assert.IsTrue(Community.Finish(s)); Assert.IsNull(PatrolEngine.Validate(s));

            BootOne(s, r); Assert.AreEqual(0, helper.OtherBoots, "boots before Bootman leaves the lot do not count");
            c.VisitLot("service"); Assert.IsTrue(helper.Departed); Assert.AreEqual("waiting", helper.Phase); Assert.IsNull(c.GuideBegin());
            BootOne(s, r); Assert.AreEqual(0, helper.OtherBoots, "Rear lot boots do not count either");
            c.VisitLot("courtyard"); BootOne(s, r); BootOne(s, r); Assert.AreEqual(2, helper.OtherBoots);
            c.VisitLot("service"); Assert.AreEqual("ready", helper.Phase); Assert.IsNull(PatrolEngine.Validate(s));

            var guide = c.GuideBegin(); Assert.AreSame(helper, guide); Assert.AreEqual("guiding", guide.Phase); Assert.AreEqual(2, guide.Targets.Count);
            foreach (var t in guide.Targets) { var j = s.Job(t.SlotId); Assert.AreEqual("service", Lots.AreaOf(t.SlotId)); Assert.IsTrue(PatrolEngine.Profile(j).Eligible); Assert.AreEqual(JobStatus.Parked, j.Status); }
            Assert.IsNull(PatrolEngine.Validate(s)); Assert.AreSame(guide, c.GuideBegin(), "asking again resumes the same visit");
            var pointed = s.Job(guide.Targets[0].SlotId); pointed.Status = JobStatus.Vacant; pointed.Inspected = true; // as after it was booted, paid off and left
            Assert.IsNull(PatrolEngine.Validate(s), "a pointed-at car being dealt with is normal play");
            Assert.IsFalse(c.GuideFinish(guide.Id), "he has not finished pointing");
            foreach (var stage in Community.GuideStages) Assert.IsTrue(c.GuideUpdate(guide.Id, stage, 1));
            Assert.IsFalse(c.GuideUpdate(guide.Id, "emerge", 0), "stages never go backwards");
            int credits = s.Credits; Assert.IsTrue(c.GuideFinish(guide.Id));
            Assert.IsEmpty(s.Community.Helpers); Assert.AreEqual(1, s.Community.Completed); Assert.AreEqual(credits, s.Credits); Assert.IsNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void KickedPlanterIsCleanedUpOnTheFifthReturnToThatLot()
        {
            var r = new SystemRandom(11); var s = Veteran(29); var c = Commands(s, r); // next customer is number 30: upset, with a detour
            var id = BootOne(s, r); WaitForCall(s, id, r); var customer = s.Job(id).Customer;
            Assert.AreEqual(30, customer.Number); Assert.IsTrue(customer.Detour);
            Assert.IsFalse(c.KickPlanter(id, "nowhere")); Assert.IsTrue(c.KickPlanter(id, "left-1"));
            Assert.IsFalse(c.KickPlanter(id, "right-0"), "one kick per customer");
            var mess = c.Planters().Single(); Assert.AreEqual("mess", mess.Stage); Assert.AreEqual(30, mess.CausedBy); Assert.AreEqual(mess.DamagedVisit + 5, mess.DueVisit);
            Assert.IsNull(PatrolEngine.Validate(s)); Settle(s, id, r);

            for (int back = 1; back <= 4; back++) { c.VisitLot("courtyard"); c.VisitLot("front"); Assert.IsNull(c.CleanupBegin(), "return " + back); }
            c.VisitLot("courtyard"); Assert.IsNull(c.CleanupBegin(), "the caretaker only appears in the damaged lot");
            c.VisitLot("front"); var cleanup = c.CleanupBegin(); Assert.AreSame(mess, cleanup); Assert.AreEqual("walkOut", cleanup.Stage);
            Assert.IsFalse(c.CleanupUpdate(cleanup.Id, "sweep", 0), "no skipping stages"); Assert.IsFalse(c.CleanupFinish(cleanup.Id));
            foreach (var stage in Maintenance.Stages) { Assert.IsTrue(c.CleanupUpdate(cleanup.Id, stage, 2)); Assert.AreEqual(Array.IndexOf(Maintenance.Stages, stage) >= 3, cleanup.Signed, stage); Assert.IsNull(PatrolEngine.Validate(s)); }
            int credits = s.Credits; Assert.IsTrue(c.CleanupFinish(cleanup.Id)); Assert.AreEqual("done", cleanup.Stage); Assert.AreEqual(credits, s.Credits);
            Assert.IsNull(c.CleanupBegin()); Assert.IsNull(PatrolEngine.Validate(s));
            cleanup.Stage = "mess"; cleanup.DueVisit = 0; Assert.IsNotNull(PatrolEngine.Validate(s), "a forged schedule is rejected");
        }

        // ---------------------------------------------------------------- Alex patrolling a lot on his own

        /// <summary>Runs the game clock and Alex's own clock together while Bootman stands still.</summary>
        static List<AlexPatrolEvent> RunAlex(GameState s, IRandom r, float seconds, Func<bool> until = null)
        {
            var all = new List<AlexPatrolEvent>();
            for (float t = 0; t < seconds && (until == null || !until()); t += .5f)
            {
                s.Remaining = Rules.ShiftSeconds; PatrolEngine.Tick(s, .5f, r); all.AddRange(AlexPatrol.Tick(s, .5f, r, "2026-12-08"));
                Assert.AreEqual(PatrolEngine.ExpectedCredits(s), s.Credits);
            }
            return all;
        }

        [Test]
        public void AlexRecognitionMatchesTheWebGameHash()
        {
            Assert.IsFalse(AlexPatrol.Recognizes("courtyard-01", 12, .2)); Assert.IsFalse(AlexPatrol.Recognizes("front-03", 3, .2));
            Assert.IsTrue(AlexPatrol.Recognizes("service-17", 250, .2), "0.1889 in the web game"); Assert.IsFalse(AlexPatrol.Recognizes("service-17", 250, .18));
            Assert.IsTrue(AlexPatrol.Recognizes("market-08", 9999, .62)); Assert.IsFalse(AlexPatrol.Recognizes("market-08", 9999, .61));
        }

        [Test]
        public void AlexAloneInspectsBootsWaitsAndCollectsOnHisAssignedLot()
        {
            var s = WithAlex(out var r);
            Assert.AreEqual("not-hired", AlexPatrol.Assign(Veteran(100), "courtyard").Reason); Assert.AreEqual("locked", AlexPatrol.Assign(s, "market").Reason);
            Assert.AreEqual("not-assigned", AlexPatrol.Stop(s).Reason);
            Assert.IsTrue(AlexPatrol.Assign(s, "courtyard").Ok); Assert.IsTrue(AlexPatrol.Assign(s, "courtyard").Unchanged); Assert.AreEqual("busy", Alex.Ask(s).Reason);
            Assert.IsNull(PatrolEngine.Validate(s)); Assert.AreEqual("front", s.Area);

            var events = RunAlex(s, r, 600, () => s.Rookie.Autopilot.Stage == "installing");
            CollectionAssert.AreEqual(new[] { "inspection-start", "inspected", "installation-start" }, events.Select(e => e.Type).ToArray());
            string id = events[0].SlotId; Assert.AreEqual("courtyard", Lots.AreaOf(id)); Assert.IsTrue(s.Job(id).Inspected);
            Assert.AreEqual(2, Alex.BootStock(s).Reserved); Assert.AreEqual(6, Alex.BootStock(s).Ready); Assert.IsNull(PatrolEngine.Validate(s));
            Assert.AreEqual("finish-job", AlexPatrol.Stop(s).Reason); Assert.AreEqual("finish-job", AlexPatrol.Assign(s, "front").Reason);

            events = RunAlex(s, r, 600, () => s.Rookie.Autopilot.Stage == "waiting");
            Assert.AreEqual("installed", events.Single().Type); var job = s.Job(id);
            Assert.AreEqual(JobStatus.Booted, job.Status); Assert.IsTrue(job.AlexBoots); Assert.LessOrEqual(job.Wait, AlexPatrol.CallWait, "his drivers call after six seconds");
            Assert.AreEqual(8, PatrolEngine.Stats(s).Ready, "Bootman's own eight boots are untouched"); Assert.IsNull(PatrolEngine.Validate(s));

            int credits = s.Credits, paid = s.Paid;
            events = RunAlex(s, r, 600, () => s.Rookie.Completed == 1);
            CollectionAssert.AreEqual(new[] { "collection-start", "collected" }, events.Where(e => e.SlotId == id).Select(e => e.Type).ToArray());
            Assert.AreEqual(paid + 1, s.Paid); Assert.GreaterOrEqual(s.Credits - credits, Rules.Payment - Alex.Commission, "7.5 credits less his 3.5 commission (plus any tip)");
            Assert.AreEqual(AlexKind.Full, s.Rookie.LastResult.Kind); Assert.IsFalse(s.Rookie.ReportOpen, "alone he does not stop to report"); Assert.IsFalse(s.Rookie.Help.Present);
            Assert.AreEqual(JobStatus.Vacant, job.Status); Assert.IsNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void AlexAloneMakesOneFreeAndOneDiscountMistakePerWindowAndExplainsEach()
        {
            var s = WithAlex(out var r); AlexPatrol.Assign(s, "courtyard"); var seen = new List<AlexPatrolEvent>(); var kinds = new List<AlexKind>(); int done = 0;
            for (int guard = 0; guard < 400 && s.Rookie.Experience.Seconds < 300; guard++)
            {
                seen.AddRange(RunAlex(s, r, 5));
                if (s.Rookie.Completed != done) { done = s.Rookie.Completed; kinds.Add(s.Rookie.LastResult.Kind); }
                if (s.Rookie.ExplanationPending)
                {
                    double at = s.Rookie.Experience.Seconds; Assert.IsEmpty(RunAlex(s, r, 5), "he waits until Bootman has heard him out"); Assert.AreEqual(at, s.Rookie.Experience.Seconds);
                    Assert.IsNull(PatrolEngine.Validate(s)); Assert.IsTrue(AlexPatrol.AcknowledgeExplanation(s));
                }
            }
            Assert.GreaterOrEqual(s.Rookie.Experience.Seconds, 300); Assert.GreaterOrEqual(kinds.Count, 5);
            Assert.AreEqual(1, s.Rookie.FreeRemovals); Assert.AreEqual(1, s.Rookie.Discounts);
            Assert.Less(kinds.IndexOf(AlexKind.Free), kinds.IndexOf(AlexKind.Discount), "the free removal comes a third of the way in, the discount two thirds in");
            Assert.AreEqual(AlexKind.Full, kinds[0]);
            for (int guard = 0; guard < 2000 && !seen.Any(e => e.Type == "patrol-arrival"); guard++) { seen.AddRange(RunAlex(s, r, 5)); AlexPatrol.AcknowledgeExplanation(s); }
            Assert.IsTrue(seen.Any(e => e.Type == "patrol-arrival"), "a dry lot gets a new violator");
            Assert.IsFalse(seen.Any(e => Lots.AreaOf(e.SlotId) != "courtyard")); Assert.IsFalse(s.Rookie.Help.Present);
            Assert.IsNull(PatrolEngine.Validate(s));
            AlexPatrol.AcknowledgeExplanation(s); RunAlex(s, r, 600, () => s.Rookie.Autopilot.Stage == "idle" && !s.Rookie.Pending.Present);
            var stop = AlexPatrol.Stop(s); Assert.IsTrue(stop.Ok, stop.Reason + " " + s.Rookie.Autopilot.Stage + " pending=" + s.Rookie.Pending.Present + " expl=" + s.Rookie.ExplanationPending + " t=" + s.Rookie.Experience.Seconds); Assert.AreEqual("", s.Rookie.AssignedLot); Assert.IsNull(PatrolEngine.Validate(s));
            s.Rookie.Experience.Window = 3; Assert.IsNotNull(PatrolEngine.Validate(s), "experience he has not earned");
        }

        [Test]
        public void AlexPatrolCommandsSaveOnEventsOnly()
        {
            var s = WithAlex(out var r); int saves = 0; var c = Commands(s, r, () => saves++);
            Assert.IsTrue(c.AlexStartPatrol().Ok); Assert.AreEqual("front", c.AlexLot, "he starts where Bootman stands"); Assert.AreEqual(1, saves);
            Assert.IsNotEmpty(c.AlexPatrolStep(.5f)); Assert.AreEqual(2, saves); Assert.AreEqual("inspecting", c.AlexWork.Stage);
            Assert.IsEmpty(c.AlexPatrolStep(.5f)); Assert.AreEqual(2, saves, "a quiet frame is not saved");
            string mine = c.AlexWork.SlotId; Assert.IsNotEmpty(mine);
            Assert.IsEmpty(c.AlexPatrolStep(60, new[] { mine }), "a car presentation has blocked is left alone"); Assert.AreEqual("inspecting", c.AlexWork.Stage);
        }

        // ---------------------------------------------------------------- campfire secret and Brian's limo

        static void Clock(GameState s, IRandom r, float seconds) { for (float t = 0; t < seconds; t += 1) { s.Remaining = Rules.ShiftSeconds; PatrolEngine.Tick(s, 1, r); } }
        static void PlayScene(GameState s, PatrolCommands c, string kind)
        {
            Assert.IsTrue(s.Secret.Scene.Present && s.Secret.Scene.Kind == kind, "scene " + kind);
            for (int i = 0; i < 200 && s.Secret.Scene.Present && !(s.Secret.Scene.Stage == "ask" && s.Secret.Scene.Elapsed >= Secret.Delay); i++)
            { c.SecretStep(2.5f); Assert.IsNull(PatrolEngine.Validate(s), kind + " " + s.Secret.Scene.Stage); Assert.AreEqual(PatrolEngine.ExpectedCredits(s), s.Credits); }
        }

        [Test]
        public void CampfireSecretLeadsToBriansLimoAndBothGifts()
        {
            var r = new SystemRandom(13); var s = WithRearLot(); var c = Commands(s, r);
            Assert.IsFalse(c.SecretTap().Accepted, "the campsite is beyond the Rear lot"); c.VisitLot("service");
            foreach (var camp in new[] { "pile", "fire", "dancing", "spent" })
            {
                Assert.IsTrue(c.SecretTap().Accepted); Assert.AreEqual(2, c.SecretTap().Taps); Assert.AreEqual(camp, c.SecretTap().Action);
                if (camp != "spent") Assert.AreEqual(10, c.SecretTap().Cooldown, "ten seconds between rounds"); Assert.IsNull(PatrolEngine.Validate(s));
                Clock(s, r, camp == "fire" ? 16 : 10); if (camp == "fire") Assert.AreEqual("seated", s.Secret.Camp);
            }
            PlayScene(s, c, "help"); Assert.AreEqual("ask", s.Secret.Scene.Stage); Assert.AreEqual("Could you spare 15 credits to help me and my dog?", c.SecretStepInfo.Line);
            c.SecretStep(30); Assert.AreEqual("ask", s.Secret.Scene.Stage, "he waits for an answer");
            int credits = s.Credits; Assert.IsTrue(c.SecretDonate(true)); Assert.IsFalse(c.SecretDonate(true)); Assert.AreEqual(credits - 150, s.Credits);
            PlayScene(s, c, "help"); Assert.AreEqual("waiting", s.Secret.Helper); Assert.IsFalse(c.SecretTap().Accepted, "the camp is spent");

            BootOne(s, r); Assert.AreEqual(0, s.Secret.OtherBoots); Assert.IsNull(c.SecretBegin());
            c.VisitLot("courtyard"); BootOne(s, r); BootOne(s, r); Assert.AreEqual(2, s.Secret.OtherBoots);
            c.VisitLot("service"); Assert.AreEqual("ready", s.Secret.Helper); Assert.IsNull(PatrolEngine.Validate(s));
            Assert.AreEqual(JobStatus.Vacant, s.Job(Secret.LimoId).Status); Assert.IsFalse(PatrolEngine.Inspect(s, Secret.LimoId));

            Assert.AreEqual("guide", c.SecretBegin().Kind); PlayScene(s, c, "guide");
            Assert.AreEqual("parked", s.Secret.LimoPhase); var limo = s.Job(Secret.LimoId); Assert.AreEqual("limo", limo.Vehicle.Type); Assert.AreEqual(JobStatus.Parked, limo.Status);
            foreach (var bay in Secret.LimoBays) { Assert.AreEqual(JobStatus.Vacant, s.Job(bay).Status); Assert.IsTrue(Secret.Reserved(s, bay)); }
            c.VisitLot("front"); Assert.IsEmpty(c.VisitLot("service").Arrivals.Intersect(Secret.LimoBays), "nothing parks under the limo");
            Assert.IsNull(c.SecretBegin(Secret.LimoId), "Brian only comes once it is booted and its call is due");

            Assert.IsTrue(PatrolEngine.Inspect(s, Secret.LimoId)); Assert.IsTrue(PatrolEngine.Install(s, Secret.LimoId)); WaitForCall(s, Secret.LimoId, r);
            Assert.IsFalse(PatrolEngine.CanCollect(s, Secret.LimoId), "not before Brian has had his say"); Assert.IsFalse(limo.Customer.CrashCase);
            Assert.AreEqual("intro", c.SecretBegin(Secret.LimoId).Kind); credits = s.Credits; PlayScene(s, c, "intro");
            Assert.AreEqual(credits + 1000, s.Credits); Assert.AreEqual("removeReady", s.Secret.LimoPhase);
            int paid = s.Paid; Settle(s, Secret.LimoId, r); Assert.AreEqual(paid + 1, s.Paid); Assert.AreEqual("exitPending", s.Secret.LimoPhase); Assert.IsNull(PatrolEngine.Validate(s));

            Assert.AreEqual("departure", c.SecretBegin().Kind); PlayScene(s, c, "departure"); Assert.AreEqual("away", s.Secret.LimoPhase); Assert.IsFalse(Secret.Reserved(s, "service-17"));
            Clock(s, r, 179); Assert.IsNull(c.SecretBegin()); Clock(s, r, 1); Assert.AreEqual("returnPending", s.Secret.LimoPhase);
            Assert.AreEqual("return", c.SecretBegin().Kind); credits = s.Credits; PlayScene(s, c, "return");
            Assert.AreEqual(credits + 3000, s.Credits); Assert.AreEqual("done", s.Secret.LimoPhase); Assert.IsTrue(s.Secret.MudTrack); Assert.IsNull(c.SecretBegin());
            Assert.IsNull(PatrolEngine.Validate(s));
            s.Secret.SecondPaid = 0; s.Credits -= 3000; Assert.IsNotNull(PatrolEngine.Validate(s));
            var fresh = Started(); fresh.Secret.FirstPaid = 1000; fresh.Credits += 1000; Assert.IsNotNull(PatrolEngine.Validate(fresh), "coins without the secret are rejected");
        }

        [Test]
        public void SayingNoAtTheCampfireEndsTheSecret()
        {
            var r = new SystemRandom(14); var s = WithRearLot(); var c = Commands(s, r); c.VisitLot("service");
            foreach (var round in new[] { 10, 16, 10, 10 }) { c.SecretTap(); c.SecretTap(); c.SecretTap(); Clock(s, r, round); }
            PlayScene(s, c, "help"); int credits = s.Credits; Assert.IsTrue(c.SecretDonate(false)); PlayScene(s, c, "help");
            Assert.AreEqual(credits, s.Credits); Assert.AreEqual("none", s.Secret.Helper); Assert.IsFalse(s.Secret.Scene.Present);
            c.VisitLot("courtyard"); BootOne(s, r); BootOne(s, r); c.VisitLot("service"); Assert.IsNull(c.SecretBegin()); Assert.IsNull(PatrolEngine.Validate(s));
        }

        // ---------------------------------------------------------------- lucky break, scratch tickets, ticket drops, the cat

        [Test]
        public void LuckyBreakPaysItsSectorOnceAMinute()
        {
            var s = Veteran(10); int credits = s.Credits; long now = 5_000_000; var c = new PatrolCommands(() => s, new Scripted(.85), null, () => now, () => "2026-12-08");
            Assert.AreEqual("not-started", LuckyBreak.Spin(PatrolEngine.Fresh(), now, new Scripted(.5)).Reason);
            Assert.IsTrue(c.LuckyReady.Ready); var spin = c.LuckySpin(); Assert.IsTrue(spin.Ok); Assert.AreEqual(8, spin.Sector); Assert.AreEqual(50, spin.Credits); Assert.AreEqual(credits + 50, s.Credits);
            now += 59_000; var early = c.LuckySpin(); Assert.AreEqual("cooldown", early.Reason); Assert.AreEqual(1000, early.RemainingMs); Assert.AreEqual(credits + 50, s.Credits);
            now -= 30_000; Assert.AreEqual(1000, c.LuckyReady.RemainingMs, "turning the clock back does not help");
            now += 31_000; Assert.IsTrue(c.LuckySpin().Ok); Assert.AreEqual(credits + 100, s.Credits); Assert.AreEqual(100, LuckyBreak.Total(s.Lucky));
            Assert.IsNull(PatrolEngine.Validate(s));
            s.Lucky.Counts[9]++; Assert.AreEqual("ledger", PatrolEngine.Validate(s), "a win that never reached the wallet"); s.Lucky.Counts[9]--;
            s.Lucky.LastSpinAt = 1000; Assert.AreEqual("lucky", PatrolEngine.Validate(s), "two spins cannot fit in one second");
        }

        [Test]
        public void ScratchTicketPurchaseIsOffByRequirementAndTheWebRuleStillWorksWhenEnabled()
        {
            var s = Veteran(10); int credits = s.Credits; long now = 9_000_000; int saves = 0;
            Assert.AreEqual("disabled", ScratchTickets.Buy(s, now, new Scripted(.5)).Reason, "requirements: found tickets only"); Assert.AreEqual(credits, s.Credits); Assert.IsFalse(ScratchTickets.Available(s, now).Ready);
            ScratchTickets.PurchasesEnabled = true; try {
            var luck = new Scripted(.5, .86); var c = new PatrolCommands(() => s, luck, () => saves++, () => now, () => "2026-12-08"); Func<ScratchResult> buy = () => ScratchTickets.Buy(s, now, luck); // .86 lands in the 5-credit band (85-95)
            Assert.IsTrue(buy().Ok); Assert.AreEqual(credits - 20, s.Credits); Assert.AreEqual(3, c.ScratchTicket.PrizeIndex); Assert.AreEqual(1, c.ScratchWaiting);
            Assert.AreEqual("pending", buy().Reason); Assert.IsNull(PatrolEngine.Validate(s));
            Assert.AreEqual("cells", c.ScratchCells(new[] { 384 }).Reason); saves = 0;
            var part = c.ScratchCells(Enumerable.Range(0, 100)); Assert.IsTrue(part.Changed); Assert.IsFalse(part.NewlyRevealed); Assert.AreEqual(0, saves, "strokes are not saved one by one"); Assert.IsNull(PatrolEngine.Validate(s));
            Assert.IsFalse(c.ScratchCells(Enumerable.Range(50, 50)).Changed);
            var done = c.ScratchCells(Enumerable.Range(100, ScratchTickets.RevealCells - 100)); Assert.IsTrue(done.NewlyRevealed); Assert.AreEqual(50, done.Credits); Assert.AreEqual(1, saves);
            Assert.AreEqual(credits - 20 + 50, s.Credits); Assert.AreEqual("revealed", c.ScratchCells(new[] { 1 }).Reason); Assert.IsNull(PatrolEngine.Validate(s));
            Assert.AreEqual("cooldown", buy().Reason); now += 60_000; Assert.IsTrue(buy().Ok); Assert.AreEqual(2, c.ScratchTicket.Number);
            Assert.IsTrue(c.ScratchRevealAll().NewlyRevealed); Assert.IsNull(PatrolEngine.Validate(s));
            s.Scratch.Counts[5]++; s.Credits += 250; Assert.IsNotNull(PatrolEngine.Validate(s), "a prize without a ticket");
            } finally { ScratchTickets.PurchasesEnabled = false; }
        }

        [Test]
        public void FoundTicketsGetRarerAfterTheFirstAndAgainAfterTheFourth()
        {
            var r = new SystemRandom(17); var s = Started(); var c = Commands(s, r); var gaps = new List<int>(); int last = 0;
            for (int i = 0; i < 130; i++)
            {
                var id = BootOne(s, r); WaitForCall(s, id, r); Settle(s, id, r);
                if (s.TicketDrops.Earned > gaps.Count) { gaps.Add(s.TicketDrops.Booted - last); last = s.TicketDrops.Booted; Assert.AreEqual(id, s.TicketDrops.Ground.Last().SlotId); }
                Assert.IsNull(PatrolEngine.Validate(s));
            }
            Assert.AreEqual(5, gaps[0], "the first ticket falls at the fifth booted car"); Assert.GreaterOrEqual(gaps.Count, 8);
            for (int i = 1; i <= 3; i++) Assert.That(gaps[i], Is.InRange(10, 15), "tickets 2 to 4 come 10 to 15 cars apart");
            for (int i = 4; i < gaps.Count; i++) Assert.That(gaps[i], Is.InRange(15, 20), "later tickets come 15 to 20 cars apart");
            Assert.AreEqual((10, 15), TicketDrops.GapAfter(1)); Assert.AreEqual((10, 15), TicketDrops.GapAfter(3)); Assert.AreEqual((15, 20), TicketDrops.GapAfter(4));
            var old = Started(); old.TicketDrops = new TicketDropState { Booted = 12, Earned = 2, LastAt = 11, NextAt = 18 }; old.TicketDrops.Ground.Add(new TicketDrop { Id = 1, SlotId = "front-01", X = Lots.Get("front-01").X, Z = Lots.Get("front-01").Z });
            old.TicketDrops.Ground.Add(new TicketDrop { Id = 2, SlotId = "front-02", X = Lots.Get("front-02").X, Z = Lots.Get("front-02").Z }); old.Community.TotalBooted = 12;
            Assert.AreNotEqual("ticket drops", PatrolEngine.Validate(old), "a save from the old 5 to 10 pace still passes the drop check");
            int credits = s.Credits, onGround = c.TicketsOnGround.Count; Assert.AreEqual(gaps.Count, onGround);
            Assert.AreEqual("missing", c.TicketPickup(999).Reason);
            var first = c.TicketPickup(c.TicketsOnGround[0].Id); Assert.IsTrue(first.Ok); Assert.AreEqual(1, first.Number); Assert.AreEqual(credits, s.Credits, "found tickets are free");
            Assert.IsTrue(c.TicketPickup(c.TicketsOnGround[0].Id).Ok); Assert.AreEqual(2, c.ScratchWaiting); Assert.AreEqual(onGround - 2, c.TicketsOnGround.Count); Assert.IsNull(PatrolEngine.Validate(s));
            Assert.AreEqual("pending", c.ScratchOpenNext().Reason); Assert.AreEqual("disabled", ScratchTickets.Buy(s, 0, r).Reason);
            Assert.IsTrue(c.ScratchRevealAll().Ok); Assert.IsTrue(c.ScratchOpenNext().Ok); Assert.AreEqual(2, c.ScratchTicket.Number); Assert.IsTrue(c.ScratchRevealAll().Ok);
            Assert.AreEqual("empty", c.ScratchOpenNext().Reason); Assert.AreEqual(PatrolEngine.ExpectedCredits(s), s.Credits); Assert.IsNull(PatrolEngine.Validate(s));
            s.Scratch.Found++; Assert.IsNotNull(PatrolEngine.Validate(s), "a found ticket that never lay on the ground");
        }

        [Test]
        public void CatReactionsFollowTheWebTimings()
        {
            Assert.AreEqual("friendly", Cat.Choose(new Scripted(0))); Assert.AreEqual("feisty", Cat.Choose(new Scripted(.5))); Assert.AreEqual("shy", Cat.Choose(new Scripted(.99)));
            Assert.AreEqual(7f, Cat.Duration("friendly"), 1e-4); Assert.AreEqual(2 + .7f + 10 + 1.1f + 2 + 1.1f + 3, Cat.Duration("feisty"), 1e-4); Assert.AreEqual(2 + .45f + 3 + .45f + 3, Cat.Duration("shy"), 1e-4);
            var chase = Cat.Frame(7.7f, "feisty"); Assert.AreEqual("chase", chase.Stage); Assert.AreEqual(.5f, chase.Progress, 1e-4); Assert.IsFalse(chase.Complete);
            Assert.IsTrue(Cat.Frame(99, "shy").Complete); Assert.AreEqual("hide", Cat.Frame(3, "shy").Stage);
            Assert.AreEqual(5f + 3 + 4, Cat.Duration("friendly", new CatTiming { Approach = 5, RunAway = 4 }), 1e-4);
        }

        [Test]
        public void ArtPlanCoordinatesAreHeldForEveryOtherLotBay()
        {
            CollectionAssert.AreEqual(new[] { -3.5f, -5f, 90f }, Lots.Plan("courtyard", 1)); CollectionAssert.AreEqual(new[] { -4.35f, 16.8f, 0f }, Lots.Plan("service", 20)); CollectionAssert.AreEqual(new[] { -2.75f, -6.5f, 90f }, Lots.Plan("service", 18));
            CollectionAssert.AreEqual(new[] { -10.8f, 2f, 180f }, Lots.Plan("market", 8)); Assert.IsTrue(Lots.PlanFireLane("market-08")); Assert.IsTrue(Lots.PlanFireLane("service-10"));
            foreach (var area in Areas.Core.Where(a => a.Id != "front"))
            {
                var plan = Enumerable.Range(1, area.Capacity).Select(b => Lots.Plan(area.Id, b)).ToList();
                Assert.AreEqual(area.Capacity, plan.Select(p => (p[0], p[1])).Distinct().Count(), area.Id + " plan positions are distinct");
                var bays = Lots.In(area.Id).Where(x => !x.Special && x.Bay > 0).ToList();
                Assert.AreEqual(bays.Count, bays.Select(b => (b.X, b.Z)).Distinct().Count(), area.Id + " positions in use are distinct");
                if (Lots.UseArtPlan) foreach (var b in bays) { Assert.AreEqual(Lots.Plan(area.Id, b.Bay)[0], b.X); Assert.AreEqual(Lots.Plan(area.Id, b.Bay)[1], b.Z); Assert.AreEqual(Lots.Plan(area.Id, b.Bay)[2], b.HeadingDeg); }
            }
        }

        // ---------------------------------------------------------------- holiday clothing on found tickets

        /// <summary>A started game with this many tickets lying in the front lot (hand-built, consistent with the drop rules).</summary>
        static GameState WithTicketsOnGround(int count)
        {
            var s = Started(); var r = new SystemRandom(23);
            for (int guard = 0; guard < 400 && s.TicketDrops.Earned < count; guard++) { var id = BootOne(s, r); WaitForCall(s, id, r); Settle(s, id, r); }
            Assert.AreEqual(count, s.TicketDrops.Ground.Count); Assert.IsNull(PatrolEngine.Validate(s)); return s;
        }

        [Test]
        public void HolidayPrizeBandsMatchTheWebGame()
        {
            Assert.IsNull(Holiday.TicketPrize(.2499)); Assert.AreEqual("hat", Holiday.TicketPrize(.25)); Assert.AreEqual("hat", Holiday.TicketPrize(.3099));
            Assert.AreEqual("shoes", Holiday.TicketPrize(.31)); Assert.AreEqual("shirt", Holiday.TicketPrize(.37)); Assert.AreEqual("pants", Holiday.TicketPrize(.43));
            Assert.AreEqual("full", Holiday.TicketPrize(.49)); Assert.AreEqual("full", Holiday.TicketPrize(.4999)); Assert.IsNull(Holiday.TicketPrize(.5));
            var counts = new Dictionary<string, int>(); for (int i = 0; i < 10000; i++) { var p = Holiday.TicketPrize((i + .5) / 10000) ?? "-"; counts[p] = counts.TryGetValue(p, out var n) ? n + 1 : 1; }
            Assert.AreEqual(600, counts["hat"]); Assert.AreEqual(600, counts["shoes"]); Assert.AreEqual(600, counts["shirt"]); Assert.AreEqual(600, counts["pants"]); Assert.AreEqual(100, counts["full"]); Assert.AreEqual(7500, counts["-"]);
        }

        [Test]
        public void FoundTicketCanCarryClothingWhichIsGrantedOnceAtReveal()
        {
            var s = WithTicketsOnGround(3); int credits = s.Credits; var c = Commands(s, new Scripted(.9, .26, .26, .495)); // hat, hat again, full costume
            Assert.IsTrue(c.TicketPickup(c.TicketsOnGround[0].Id).Ok); Assert.AreEqual("hat", c.ScratchTicket.HolidayPrize); Assert.AreEqual(0, c.ScratchTicket.PrizeIndex);
            Assert.IsEmpty(c.Wardrobe.Unlocked, "nothing is granted before the reveal"); Assert.IsNull(PatrolEngine.Validate(s));
            var part = c.ScratchCells(Enumerable.Range(0, 50)); Assert.IsNull(part.HolidayPrize);
            var won = c.ScratchRevealAll(); Assert.IsTrue(won.NewlyRevealed); Assert.AreEqual("hat", won.HolidayPrize); CollectionAssert.AreEqual(new[] { "hat" }, won.NewParts); Assert.AreEqual(0, won.Credits);
            CollectionAssert.AreEqual(new[] { "hat" }, c.Wardrobe.Unlocked); CollectionAssert.AreEqual(new[] { "hat" }, c.Wardrobe.Equipped); Assert.AreEqual(credits, s.Credits);
            Assert.AreEqual("revealed", c.ScratchRevealAll().Reason); Assert.AreEqual(1, c.Wardrobe.Unlocked.Count, "a second reveal grants nothing"); Assert.IsNull(PatrolEngine.Validate(s));

            Assert.IsTrue(c.TicketPickup(c.TicketsOnGround[0].Id).Ok); Assert.AreEqual("", c.ScratchTicket.HolidayPrize); Assert.AreEqual(Holiday.OwnedPrizeIndex, c.ScratchTicket.PrizeIndex);
            var owned = c.ScratchRevealAll(); Assert.AreEqual(50, owned.Credits, "an owned piece pays 5 credits instead"); Assert.IsNull(owned.HolidayPrize); Assert.AreEqual(credits + 50, s.Credits);

            Assert.IsTrue(c.TicketPickup(c.TicketsOnGround[0].Id).Ok); Assert.AreEqual("full", c.ScratchTicket.HolidayPrize);
            var full = c.ScratchRevealAll(); CollectionAssert.AreEquivalent(new[] { "shoes", "shirt", "pants" }, full.NewParts); Assert.IsTrue(Holiday.Complete(s));
            Assert.AreEqual(PatrolEngine.ExpectedCredits(s), s.Credits); Assert.IsNull(PatrolEngine.Validate(s));

            Assert.IsTrue(c.HolidayWear("hat")); CollectionAssert.DoesNotContain(c.Wardrobe.Equipped, "hat"); Assert.IsTrue(c.HolidayWear("none")); Assert.IsEmpty(c.Wardrobe.Equipped);
            Assert.IsTrue(c.HolidayWear("full")); Assert.AreEqual(4, c.Wardrobe.Equipped.Count); Assert.IsFalse(c.HolidayWear("cape")); Assert.AreEqual(4, c.Wardrobe.Unlocked.Count, "wearing never changes what is owned");
            Assert.IsFalse(Holiday.GrantWelcomeCostume(s), "the welcome costume adds nothing once all four are owned"); Assert.IsNull(PatrolEngine.Validate(s));
            s.Shop.Holiday.Equipped.Add("cape"); Assert.AreEqual("holiday", PatrolEngine.Validate(s));
        }

        [Test]
        public void ClothingTicketsSurviveTheQueueAndOlderSavesStillLoad()
        {
            var s = WithTicketsOnGround(2); var c = Commands(s, new Scripted(.9, .32, .44)); // boots, then pants while the first is unscratched
            c.TicketPickup(c.TicketsOnGround[0].Id); c.TicketPickup(c.TicketsOnGround[0].Id);
            Assert.AreEqual("shoes", c.ScratchTicket.HolidayPrize); Assert.AreEqual("pants", s.Scratch.Queued.Single().HolidayPrize); Assert.IsNull(PatrolEngine.Validate(s));
            c.ScratchRevealAll(); Assert.IsTrue(c.ScratchOpenNext().Ok); Assert.AreEqual("pants", c.ScratchTicket.HolidayPrize); c.ScratchRevealAll();
            CollectionAssert.AreEqual(new[] { "shoes", "pants" }, c.Wardrobe.Unlocked); Assert.IsNull(PatrolEngine.Validate(s));
            var twice = WithTicketsOnGround(2); var d = Commands(twice, new Scripted(.9, .26, .27)); int had = twice.Credits; // two hats queued before either is scratched
            d.TicketPickup(d.TicketsOnGround[0].Id); d.TicketPickup(d.TicketsOnGround[0].Id); Assert.AreEqual("hat", twice.Scratch.Queued.Single().HolidayPrize);
            Assert.AreEqual("hat", d.ScratchRevealAll().HolidayPrize); d.ScratchOpenNext(); var repeat = d.ScratchRevealAll();
            Assert.IsNull(repeat.HolidayPrize); Assert.AreEqual(50, repeat.Credits, "a repeated piece pays 5 credits, as it would at pickup"); Assert.AreEqual(had + 50, twice.Credits);
            Assert.AreEqual(1, twice.Shop.Holiday.Unlocked.Count); Assert.IsNull(PatrolEngine.Validate(twice));
            s.Scratch.Active.PrizeIndex = 5; Assert.IsNotNull(PatrolEngine.Validate(s), "a clothing ticket cannot also carry credits"); s.Scratch.Active.PrizeIndex = 0;
            s.Shop.Holiday = new HolidayWardrobe(); Assert.AreEqual("scratch ticket", PatrolEngine.Validate(s), "a revealed clothing ticket whose prize is missing from the wardrobe");
            var before = Started(); before.Shop.Holiday = null; Assert.IsNull(PatrolEngine.Validate(before), "a save from before the wardrobe existed"); Assert.IsEmpty(before.Shop.Holiday.Unlocked);
            var promo = Started(); Assert.IsTrue(Holiday.GrantWelcomeCostume(promo)); Assert.IsTrue(Holiday.Complete(promo)); Assert.IsNull(PatrolEngine.Validate(promo));
        }
    }
}
