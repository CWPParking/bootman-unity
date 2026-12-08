using System;
using System.Linq;
using Bootman.Domain;
using NUnit.Framework;

namespace Bootman.Tests
{
    /// <summary>Ports of reference-web/tests/derby.test.mjs (rules of the approved Home Run Derby, "derby-v1").</summary>
    public class DerbyTests
    {
        sealed class Fixed : IRandom { readonly double _v; public Fixed(double v) { _v = v; } public double Next01() => _v; }
        static DerbyGame New() => new DerbyGame(new Fixed(.5));
        static DerbyGame Begin() { var g = New(); g.Start(); return g; }
        static void AtPlate(DerbyGame g) { g.Time = g.PlateTime; }
        static void CompleteFlight(DerbyGame g) { for (int i = 0; i < 30 && g.Wait > 0; i++) g.Step(.1); }

        [Test]
        public void OffersAFullRoundWithVariedPitchesAndTwoSwingStyles()
        {
            var g = New(); Assert.AreEqual(90, g.Remaining); Assert.AreEqual(DerbyPhase.Ready, g.Phase);
            Assert.AreEqual(3, g.PitchDeck.Select(p => p.Kind).Distinct().Count()); Assert.AreEqual(60, g.PitchDeck.Count);
            Assert.IsTrue(g.Start()); Assert.IsFalse(g.Start());
            Assert.AreEqual(DerbyMode.Power, g.Mode);
            Assert.IsTrue(g.SetMode(DerbyMode.Contact)); Assert.IsFalse(g.SetMode(DerbyMode.Contact));
            Assert.Greater(DerbyGame.Contact.Window, DerbyGame.Power.Window);
            Assert.AreEqual(DerbyMode.Contact, g.Mode);
            StringAssert.Contains("mph", g.Message);
        }

        [Test]
        public void PitchDeckFollowsTheSourceFormulaForAnyRandomSource()
        {
            var g = New(); // variation .5: base speeds and durations, cadence Curveball, Changeup, Fastball (start = 1)
            CollectionAssert.AreEqual(new[] { "Curveball", "Changeup", "Fastball" }, g.PitchDeck.Take(3).Select(p => p.Kind).ToArray());
            Assert.AreEqual(78, g.PitchDeck[0].Mph); Assert.AreEqual(1.76, g.PitchDeck[0].Duration, 1e-12);
            Assert.AreEqual(.62, g.PitchDeck[0].Delay, 1e-12); Assert.AreEqual(.70, g.PitchDeck[1].Delay, 1e-12); Assert.AreEqual(.78, g.PitchDeck[2].Delay, 1e-12);
            var lo = new DerbyGame(new Fixed(0)); // start 0, variation 0: 3 mph slower, .07 s quicker
            Assert.AreEqual("Fastball", lo.PitchDeck[0].Kind); Assert.AreEqual(91, lo.PitchDeck[0].Mph); Assert.AreEqual(1.31, lo.PitchDeck[0].Duration, 1e-12);
            var bad = new DerbyGame(new Fixed(double.NaN)); // a broken RNG falls back to .5
            Assert.AreEqual(78, bad.PitchDeck[0].Mph);
            foreach (var p in new DerbyGame(new SystemRandom(3)).PitchDeck) { Assert.That(p.Mph, Is.InRange(69, 97)); Assert.That(p.Duration, Is.InRange(1.3, 2.13)); }
        }

        [Test]
        public void PerfectPowerContactCountsOneHomerAndBlocksASecondSwingInFlight()
        {
            var g = Begin(); AtPlate(g); Assert.Less(Math.Abs(g.PitchProgress - 1), 1e-8);
            Assert.IsTrue(g.Swing()); Assert.AreEqual(100, g.Score); Assert.AreEqual(0, g.OutCount); Assert.IsTrue(g.LastShot.HomeRun); Assert.AreEqual(480, g.Longest);
            Assert.IsFalse(g.Swing()); Assert.AreEqual(100, g.Score); Assert.AreEqual(1, g.Attempts);
            CompleteFlight(g); Assert.AreEqual(0, g.Wait); Assert.AreEqual(DerbyPhase.Playing, g.Phase); Assert.AreEqual(DerbyFeedback.None, g.Feedback);
            AtPlate(g); g.Swing(); Assert.AreEqual(2, g.Streak); Assert.AreEqual(2, g.BestStreak);
            StringAssert.Contains("2 in a row", g.Message);
        }

        [Test]
        public void BadTimingAndFoulOrShortContactCountOutsWithUsefulFeedback()
        {
            var g = Begin(); g.Swing(); Assert.AreEqual(0, g.Score); Assert.AreEqual(1, g.OutCount); StringAssert.Contains("Too early", g.Message); CompleteFlight(g);
            g.Time = g.PlateTime - .1; g.Swing(); Assert.AreEqual(2, g.OutCount); Assert.Greater(g.LastShot.Distance, 0); Assert.IsFalse(g.LastShot.HomeRun); StringAssert.Contains("Short", g.Message); CompleteFlight(g);
            g.Time = g.PlateTime + .15; g.Swing(); Assert.IsTrue(g.LastShot.Foul); Assert.AreEqual(3, g.OutCount); StringAssert.Contains("Foul", g.Message);
        }

        [Test]
        public void ContactHasAWiderHomeRunWindowWhilePerfectPowerTravelsFarther()
        {
            var contact = Begin(); contact.SetMode(DerbyMode.Contact); AtPlate(contact); contact.Time += .08; contact.Swing();
            Assert.IsTrue(contact.LastShot.HomeRun); Assert.AreEqual(100, contact.Score); Assert.GreaterOrEqual(contact.LastShot.Distance, contact.LastShot.Fence);
            var power = Begin(); AtPlate(power); power.Time += .1; power.Swing(); Assert.IsFalse(power.LastShot.HomeRun); Assert.AreEqual(0, power.Score);
            var perfectContact = Begin(); perfectContact.SetMode(DerbyMode.Contact); AtPlate(perfectContact); perfectContact.Swing();
            var perfectPower = Begin(); AtPlate(perfectPower); perfectPower.Swing();
            Assert.AreEqual(420, perfectContact.Longest); Assert.AreEqual(480, perfectPower.Longest);
            foreach (var offset in new[] { -.1, .1 }) { var g = Begin(); g.SetMode(DerbyMode.Contact); AtPlate(g); g.Time += offset; g.Swing(); Assert.IsTrue(g.LastShot.HomeRun); }
            foreach (var offset in new[] { -.07, .07 }) { var g = Begin(); AtPlate(g); g.Time += offset; g.Swing(); Assert.IsTrue(g.LastShot.HomeRun); }
        }

        [Test]
        public void DistancesUseJavaScriptRounding()
        {
            // Power, .05 late: spray -.2763, fence round(379.47) = 379, distance round(480 - 100 * .5) = 430.
            var g = Begin(); AtPlate(g); g.Time += .05; g.Swing();
            Assert.AreEqual(379, g.LastShot.Fence); Assert.AreEqual(430, g.LastShot.Distance); Assert.AreEqual(DerbyTiming.Late, g.LastShot.Timing);
            Assert.AreEqual(-.05 / .19 * 1.05, g.LastShot.Spray, 1e-9);
        }

        [Test]
        public void WatchingPitchesGoByEndsTheDerbyAtTenOutsWithoutScoring()
        {
            var g = Begin(); for (int i = 0; i < 200 && g.Phase == DerbyPhase.Playing; i++) g.Step(1);
            Assert.AreEqual(DerbyPhase.Done, g.Phase); Assert.AreEqual(10, g.OutCount); Assert.AreEqual(10, g.Attempts); Assert.AreEqual(0, g.Score); Assert.AreEqual(DerbyFinish.Outs, g.FinishedBecause);
            Assert.IsFalse(g.Swing()); Assert.IsFalse(g.SetMode(DerbyMode.Contact));
            Assert.AreEqual("Ten outs. Derby complete.", g.Result); Assert.AreEqual("—", g.LongestText);
        }

        [Test]
        public void TimerWaitsForALaunchedBallAndPreservesItsFinalHomeRun()
        {
            var g = Begin(); AtPlate(g); g.Remaining = .05; g.Swing(); g.Step(.1);
            Assert.AreEqual(0, g.Remaining); Assert.AreEqual(DerbyPhase.Playing, g.Phase); Assert.AreEqual(100, g.Score); Assert.Greater(g.Wait, 0);
            CompleteFlight(g); Assert.AreEqual(DerbyPhase.Done, g.Phase); Assert.AreEqual(DerbyFinish.Time, g.FinishedBecause); Assert.AreEqual(480, g.Longest);
            Assert.AreEqual("480 ft", g.LongestText); Assert.AreEqual("Time’s up. Derby complete.", g.Result);
        }

        [Test]
        public void TimerClosesAnUnswungPitchAndIgnoresInvalidFrameDurations()
        {
            var g = Begin(); double time = g.Time, remaining = g.Remaining; int key = g.RenderKey;
            foreach (var dt in new[] { 0, -2, double.NaN, double.PositiveInfinity }) g.Step(dt);
            Assert.AreEqual(time, g.Time); Assert.AreEqual(remaining, g.Remaining); Assert.AreEqual(key, g.RenderKey); Assert.AreEqual(DerbyPhase.Playing, g.Phase);
            g.Remaining = .02; g.Step(.1); Assert.AreEqual(DerbyPhase.Done, g.Phase); Assert.AreEqual(0, g.Score); Assert.AreEqual(0, g.Attempts);
        }

        [Test]
        public void ALongFrameIsCappedAtOneSecondAndScoreIsCapped()
        {
            var g = Begin(); g.Step(30); Assert.AreEqual(89, g.Remaining, 1e-9);
            var cap = Begin(); cap.Score = 9950; AtPlate(cap); cap.Swing(); Assert.AreEqual(DerbyGame.MaxScore, cap.Score);
        }

        [Test]
        public void RecordsCountEachFinishedDerbyOnce()
        {
            var records = QuestRecords.Restore(null);
            var g = Begin(); AtPlate(g); g.Swing();
            Assert.IsFalse(records.Record(g), "an unfinished derby is not recorded");
            for (int i = 0; i < 300 && g.Phase == DerbyPhase.Playing; i++) g.Step(1);
            Assert.IsTrue(records.Record(g)); Assert.IsFalse(records.Record(g));
            Assert.AreEqual(100, records.Get("baseball").Best); Assert.AreEqual(1, records.Get("baseball").Played);
            Assert.AreEqual(DerbyGame.RulesId, records.Get("baseball").Rules);
            Assert.AreEqual(0, records.Get("pong").Played, "other games untouched");
        }

        [Test]
        public void PowerSliderEndsAreTheApprovedStylesAndTheMiddleTradesControlForDistance()
        {
            Assert.AreSame(DerbyGame.Contact, DerbyGame.Info(0.0)); Assert.AreSame(DerbyGame.Power, DerbyGame.Info(1.0));
            Assert.AreSame(DerbyGame.Power, DerbyGame.Info(7.0)); Assert.AreSame(DerbyGame.Contact, DerbyGame.Info(-1.0));
            DerbyModeInfo prev = DerbyGame.Info(0.0);
            for (int i = 1; i <= 10; i++)
            {
                var m = DerbyGame.Info(i / 10.0);
                Assert.Greater(m.Distance, prev.Distance, "more power, longer perfect ball");
                Assert.Less(m.Window, prev.Window); Assert.Less(m.HomeRunWindow, prev.HomeRunWindow); Assert.Less(m.PerfectWindow, prev.PerfectWindow);
                prev = m;
            }
            var half = DerbyGame.Info(.5);
            Assert.AreEqual(450, half.Distance); Assert.AreEqual(.09, half.HomeRunWindow, 1e-9);

            var g = new DerbyGame(); g.Start();
            Assert.AreEqual(1, g.PowerLevel); Assert.AreEqual(DerbyMode.Power, g.Mode);
            Assert.IsTrue(g.SetPower(.82)); Assert.IsFalse(g.SetPower(.82)); Assert.AreEqual(DerbyMode.Power, g.Mode);
            g.Time = g.PlateTime; Assert.IsTrue(g.Swing());
            Assert.AreEqual(469, g.LastShot.Distance); Assert.IsTrue(g.LastShot.HomeRun); Assert.AreEqual(DerbyTiming.Perfect, g.LastShot.Timing);
            Assert.IsTrue(g.SetPower(.2)); Assert.AreEqual(DerbyMode.Contact, g.Mode);
            Assert.IsTrue(g.SetMode(DerbyMode.Power)); Assert.AreEqual(1, g.PowerLevel);
            Assert.IsTrue(g.SetMode(DerbyMode.Contact)); Assert.AreEqual(0, g.PowerLevel);
            Assert.IsFalse(g.SetPower(double.NaN));
            Assert.AreEqual(104, DerbyGame.ExitVelocityMph(480)); Assert.AreEqual(91, DerbyGame.ExitVelocityMph(420)); Assert.AreEqual(0, DerbyGame.ExitVelocityMph(0));
        }
    }
}
