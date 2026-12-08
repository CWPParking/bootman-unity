using System;
using System.Linq;
using Bootman.Domain;
using NUnit.Framework;

namespace Bootman.Tests
{
    /// <summary>Rules of the Home Run Derby, "derby-v2" (Chris's spec of 2026-12-08).</summary>
    public class DerbyTests
    {
        sealed class Fixed : IRandom { readonly double _v; public Fixed(double v) { _v = v; } public double Next01() => _v; }
        static readonly DerbyPitch Middle = new DerbyPitch { Kind = "Fastball", Mph = 94, Duration = 1.38, Delay = .62 };
        static DerbyGame New() => new DerbyGame(new Fixed(.5));
        /// <summary>A derby whose every pitch is down the middle, so timing and power are the only variables.</summary>
        static DerbyGame Grooved(double power = 1) { var g = New(); foreach (var p in g.PitchDeck) { p.X = 0; p.Y = 0; } g.SetPower(power); g.Start(); return g; }
        static void AtPlate(DerbyGame g, double error = 0) { g.Time = g.PlateTime + error; }
        static void Settle(DerbyGame g) { for (int i = 0; i < 40 && g.Wait > 0; i++) g.Step(.1); }
        static DerbyShot Hit(double power, double error, DerbyPitch pitch = null) => DerbyGame.Evaluate(new DerbyTuning(), pitch ?? Middle, power, error);
        static double HomerSpan(double power) => Enumerable.Range(-250, 501).Select(i => i * .002).Count(e => Hit(power, e)?.HomeRun == true) * .002;

        [Test]
        public void OffersNinetySecondsTenOutsAndAVariedDeckWithBallsAndStrikes()
        {
            var g = New(); Assert.AreEqual(90, g.Remaining); Assert.AreEqual(DerbyPhase.Ready, g.Phase); Assert.AreEqual(10, DerbyGame.Outs);
            Assert.AreEqual(3, g.PitchDeck.Select(p => p.Kind).Distinct().Count()); Assert.AreEqual(60, g.PitchDeck.Count);
            int balls = g.PitchDeck.Count(p => !p.IsStrike);
            Assert.That(balls, Is.InRange(8, 24), "about a quarter of the pitches miss the zone");
            foreach (var p in g.PitchDeck) { if (p.IsStrike) Assert.LessOrEqual(p.Radius, .8 + 1e-9); else Assert.That(p.Radius, Is.InRange(1.2, 1.56)); }
            Assert.Greater(g.PitchDeck.Where(p => p.IsStrike).Select(p => Math.Round(p.X, 2)).Distinct().Count(), 20, "locations vary even with a fixed random source");
            foreach (var p in new DerbyGame(new SystemRandom(3)).PitchDeck) { Assert.That(p.Mph, Is.InRange(69, 97)); Assert.That(p.Duration, Is.InRange(1.3, 2.13)); }
            Assert.AreEqual(78, new DerbyGame(new Fixed(double.NaN)).PitchDeck[0].Mph, "a broken RNG falls back to .5");
            Assert.IsTrue(g.Start()); Assert.IsFalse(g.Start()); StringAssert.Contains("mph", g.Message);
        }

        [Test]
        public void ThePitchClockRunsSetWindupFlightAndTheSwingReadsTheSameClock()
        {
            var g = Grooved();
            Assert.AreEqual(DerbyPitchStage.Set, g.Stage); Assert.IsFalse(g.Released);
            g.Step(g.Tuning.SetSeconds + .01); Assert.AreEqual(DerbyPitchStage.Windup, g.Stage); Assert.That(g.WindupProgress, Is.InRange(0, .1));
            g.Time = g.ReleaseTime + .001; Assert.AreEqual(DerbyPitchStage.Flight, g.Stage); Assert.IsTrue(g.Released); Assert.Less(g.PitchProgress, .01);
            AtPlate(g); Assert.AreEqual(1, g.PitchProgress, 1e-9);
            Assert.AreEqual(g.Turn + g.Tuning.SetSeconds + g.Pitch.Delay + g.Pitch.Duration, g.PlateTime, 1e-12);
        }

        [Test]
        public void PerfectMaxPowerContactIsOneHomeRunWithRealNumbersAndOneSwingPerPitch()
        {
            var g = Grooved(); AtPlate(g);
            Assert.IsTrue(g.Swing());
            var s = g.LastShot;
            Assert.IsTrue(s.Contact); Assert.IsTrue(s.HomeRun); Assert.AreEqual(DerbyTiming.Perfect, s.Timing);
            Assert.AreEqual(112, s.ExitVelocity); Assert.AreEqual(28, s.LaunchAngle, 1e-9); Assert.AreEqual(487, s.Distance); Assert.AreEqual(385, s.Fence); Assert.AreEqual(0, s.Spray, 1e-9);
            // distance is the ballistic carry: v^2 sin(2a) / g, times the drag factor
            double v = 112 * 5280.0 / 3600.0; Assert.AreEqual(v * v * Math.Sin(56 * Math.PI / 180) / 32.174 * .7, s.CarryFeet, 1e-6);
            Assert.AreEqual(100, g.Score); Assert.AreEqual(1, g.HomeRuns); Assert.AreEqual(0, g.OutCount); Assert.AreEqual(487, g.Longest);
            // repeated taps: nothing more happens until the next pitch is live
            for (int i = 0; i < 5; i++) Assert.IsFalse(g.Swing());
            Assert.AreEqual(100, g.Score); Assert.AreEqual(1, g.Attempts); Assert.AreEqual(1, g.Swings);
            Settle(g); Assert.AreEqual(DerbyPhase.Playing, g.Phase); Assert.IsTrue(g.CanSwing);
            AtPlate(g); g.Swing(); Assert.AreEqual(2, g.HomeRuns); Assert.AreEqual(2, g.Streak); StringAssert.Contains("2 in a row", g.Message);
        }

        [Test]
        public void MorePowerMeansATighterWindowAndALongerBall()
        {
            var t = new DerbyTuning(); DerbyShot prev = null; double prevWindow = double.MaxValue;
            for (int i = 0; i <= 10; i++)
            {
                double p = i / 10.0; var s = Hit(p, 0);
                Assert.Less(t.Window(p), prevWindow); prevWindow = t.Window(p);
                if (prev != null) { Assert.Greater(s.Distance, prev.Distance); Assert.Greater(s.ExitVelocity, prev.ExitVelocity - 1); }
                prev = s;
            }
            Assert.AreEqual(436, Hit(0, 0).Distance); Assert.AreEqual(106, Hit(0, 0).ExitVelocity); Assert.IsTrue(Hit(0, 0).HomeRun);
            // noticeably easier to time at CONTROL: the stretch of timings that leave the park is about half as wide again
            Assert.Greater(HomerSpan(0), HomerSpan(1) * 1.45); Assert.Greater(HomerSpan(.5), HomerSpan(1)); Assert.Greater(HomerSpan(0), HomerSpan(.5));
            // a swing that is a hit at control is a clean miss at max
            Assert.IsNotNull(Hit(0, .25)); Assert.IsNull(Hit(1, .25));
            // and some timing homers at control but not at max
            Assert.IsTrue(Enumerable.Range(-250, 501).Select(i => i * .002).Any(e => Hit(0, e)?.HomeRun == true && Hit(1, e)?.HomeRun != true));
        }

        [Test]
        public void MaxPowerNeverGuaranteesAHomeRun()
        {
            Assert.IsFalse(Hit(1, -.12).HomeRun, "early at max power stays in the park or goes foul");
            Assert.IsFalse(Hit(1, .13).HomeRun);
            Assert.IsNull(Hit(1, .2), "outside the window is a miss");
            var g = Grooved(); AtPlate(g, -.12); g.Swing(); Assert.AreEqual(0, g.Score); Assert.AreEqual(1, g.OutCount);
        }

        [Test]
        public void PitchLocationChangesTheResult()
        {
            var low = new DerbyPitch { Kind = "Fastball", Duration = 1.38, Delay = .62, X = 0, Y = -.8 };
            var high = new DerbyPitch { Kind = "Fastball", Duration = 1.38, Delay = .62, X = 0, Y = .8 };
            var chase = new DerbyPitch { Kind = "Curveball", Duration = 1.76, Delay = .62, X = 1.1, Y = -.9 };
            Assert.Less(Hit(1, 0, low).Quality, Hit(1, 0).Quality); Assert.Less(Hit(1, 0, low).ExitVelocity, Hit(1, 0).ExitVelocity);
            Assert.Less(Hit(1, 0, low).LaunchAngle, 28); Assert.Greater(Hit(1, 0, high).LaunchAngle, 28);
            Assert.Less(Hit(1, 0, low).Distance, Hit(1, 0).Distance);
            Assert.IsTrue(Hit(1, 0, low).HomeRun, "a low strike can still be driven out at max power");
            Assert.IsFalse(Hit(0, 0, low).HomeRun, "but not on a control swing");
            Assert.IsFalse(chase.IsStrike); Assert.IsTrue(Hit(1, 0, chase).Ball);
            Assert.IsFalse(Hit(1, 0, chase).HomeRun, "chasing a ball outside the zone, even with perfect timing, is not a home run");
            Assert.Greater(Hit(1, 0, new DerbyPitch { X = .8, Y = 0 }).Spray, 0, "an outside pitch goes the other way");
        }

        [Test]
        public void TakingABallCostsNothingButATakenStrikeIsAnOut()
        {
            var g = New(); g.PitchDeck[0].X = 1.3; g.PitchDeck[0].Y = 0; g.PitchDeck[1].X = 0; g.PitchDeck[1].Y = 0; g.Start();
            for (int i = 0; i < 80 && g.Attempts == 0; i++) g.Step(.05);
            Assert.AreEqual(1, g.Attempts); Assert.AreEqual(0, g.OutCount); Assert.AreEqual(1, g.BallsTaken); Assert.IsTrue(g.LastShot.Taken); Assert.IsTrue(g.LastShot.Ball);
            StringAssert.Contains("Ball", g.Message); Assert.AreEqual(DerbyFeedback.None, g.Feedback);
            Settle(g);
            for (int i = 0; i < 80 && g.Attempts == 1; i++) g.Step(.05);
            Assert.AreEqual(2, g.Attempts); Assert.AreEqual(1, g.OutCount); Assert.IsTrue(g.LastShot.Taken); Assert.IsFalse(g.LastShot.Ball); StringAssert.Contains("Strike", g.Message);
        }

        [Test]
        public void MissesFoulsAndBallsThatStayInTheParkAreEachOneOut()
        {
            var g = Grooved();
            g.Swing(); Assert.AreEqual(1, g.OutCount); Assert.IsFalse(g.LastShot.Contact); StringAssert.Contains("Too early", g.Message); Settle(g);
            AtPlate(g, .13); g.Swing(); Assert.IsTrue(g.LastShot.Foul); Assert.IsFalse(g.LastShot.HomeRun); Assert.AreEqual(2, g.OutCount); StringAssert.Contains("Foul", g.Message); Settle(g);
            AtPlate(g, -.1); g.Swing(); var s = g.LastShot;
            Assert.IsTrue(s.Contact); Assert.IsFalse(s.Foul); Assert.IsFalse(s.HomeRun); Assert.Greater(s.Distance, 150); Assert.AreEqual(3, g.OutCount); StringAssert.Contains("Stayed in the park", g.Message);
            Assert.AreEqual(0, g.Score); Assert.AreEqual(0, g.Streak); Assert.AreEqual(3, g.Attempts);
        }

        [Test]
        public void AHomeRunIsAFairBallStillAboveTheWallAtTheFence()
        {
            var t = new DerbyTuning(); int homers = 0, offTheWall = 0;
            foreach (double p in new[] { 0, .25, .5, .75, 1 })
                for (int i = -160; i <= 160; i++)
                {
                    var s = DerbyGame.Evaluate(t, Middle, p, i * .002); if (s == null) continue;
                    bool clears = !s.Foul && !s.Grounder && s.CarryFeet > s.Fence && s.HeightFeetAt(s.Fence / s.CarryFeet) >= t.WallFeet;
                    Assert.AreEqual(clears, s.HomeRun);
                    if (s.HomeRun) { homers++; Assert.GreaterOrEqual(s.Distance, s.Fence); Assert.LessOrEqual(Math.Abs(s.Spray), t.FoulSpray); Assert.Greater(s.ApexFeet, 30); }
                    else if (!s.Foul && s.CarryFeet > s.Fence) offTheWall++;
                    Assert.AreEqual(0, s.HeightFeetAt(1), 1e-9, "the carry is where it comes down");
                }
            Assert.Greater(homers, 50); Assert.Greater(offTheWall, 0, "a ball that reaches the fence below the top of the wall is not a home run");
            // ground balls: with a tuning that drives the ball down, contact is a grounder and never a home run
            var chop = new DerbyTuning { IdealLaunch = 1 }; var grounder = DerbyGame.Evaluate(chop, Middle, 1, 0);
            Assert.IsTrue(grounder.Grounder); Assert.IsFalse(grounder.HomeRun); Assert.AreEqual(0, grounder.ApexFeet);
        }

        [Test]
        public void PowerCanBeSetBeforeThePitchAndLocksFromTheWindupUntilItResolves()
        {
            var g = New(); foreach (var p in g.PitchDeck) { p.X = 0; p.Y = 0; }
            Assert.IsTrue(g.SetPower(.3)); Assert.IsFalse(g.SetPower(.3)); Assert.IsFalse(g.SetPower(double.NaN));
            g.Start(); Assert.IsFalse(g.PowerLocked); Assert.IsTrue(g.SetPower(.82), "free while the pitcher is set");
            g.Step(g.Tuning.SetSeconds + .01); Assert.IsTrue(g.PowerLocked); Assert.IsFalse(g.SetPower(.1)); Assert.AreEqual(.82, g.PowerLevel);
            g.Time = g.ReleaseTime + .3; Assert.IsFalse(g.SetPower(1));
            AtPlate(g); g.Swing(); Assert.AreEqual(Round(DerbyTuning.Lerp(106, 112, .82)), g.LastShot.ExitVelocity, "the locked setting is the one used");
            Assert.IsFalse(g.PowerLocked); Assert.IsTrue(g.SetPower(1), "free again once the pitch has resolved");
            Assert.IsTrue(g.SetPower(-3)); Assert.AreEqual(0, g.PowerLevel);
        }
        static int Round(double v) => (int)Math.Floor(v + .5);

        [Test]
        public void APitchReleasedBeforeTheBuzzerIsPlayedOutAndNoPitchStartsAfterIt()
        {
            var g = Grooved();
            g.Time = g.ReleaseTime + .2; g.Remaining = .1; g.Step(.3);
            Assert.AreEqual(0, g.Remaining); Assert.AreEqual(DerbyPhase.Playing, g.Phase, "the pitch on its way is still live"); Assert.IsTrue(g.CanSwing);
            AtPlate(g); Assert.IsTrue(g.Swing()); Assert.AreEqual(1, g.HomeRuns);
            Assert.AreEqual(DerbyPhase.Playing, g.Phase, "the flight completes");
            Settle(g); Assert.AreEqual(DerbyPhase.Done, g.Phase); Assert.AreEqual(DerbyFinish.Time, g.FinishedBecause); Assert.AreEqual(1, g.Attempts); Assert.AreEqual(100, g.Score);
            Assert.IsFalse(g.Swing()); g.Step(1); Assert.AreEqual(1, g.Attempts);

            var h = Grooved(); h.Remaining = .2; h.Step(.3); // time runs out while the pitcher is still set
            Assert.AreEqual(DerbyPhase.Done, h.Phase); Assert.AreEqual(DerbyFinish.Time, h.FinishedBecause); Assert.AreEqual(0, h.Attempts); Assert.AreEqual(0, h.OutCount);

            var k = Grooved(); k.Time = k.ReleaseTime + .2; k.Remaining = .1; // released, never swung at: it is called, then the derby ends
            for (int i = 0; i < 100 && k.Phase == DerbyPhase.Playing; i++) k.Step(.05);
            Assert.AreEqual(DerbyPhase.Done, k.Phase); Assert.AreEqual(1, k.Attempts); Assert.AreEqual(1, k.OutCount);
        }

        [Test]
        public void TenOutsEndsTheDerbyAndEveryPitchIsExactlyOneOutcome()
        {
            var g = Grooved();
            for (int i = 0; i < 4000 && g.Phase == DerbyPhase.Playing; i++) g.Step(.05);
            Assert.AreEqual(DerbyPhase.Done, g.Phase); Assert.AreEqual(DerbyFinish.Outs, g.FinishedBecause); Assert.AreEqual(10, g.OutCount); Assert.AreEqual(0, g.Score); Assert.AreEqual(10, g.Attempts);
            StringAssert.Contains("Ten outs", g.Result);

            var rng = new SystemRandom(11); var r = new DerbyGame(new SystemRandom(5)); r.Start();
            for (int i = 0; i < 20000 && r.Phase == DerbyPhase.Playing; i++)
            {
                r.Step(.016);
                if (rng.Next01() < .02) { r.Swing(); r.Swing(); }
                if (rng.Next01() < .05) r.SetPower(rng.Next01());
                Assert.AreEqual(r.Attempts, r.HomeRuns + r.OutCount + r.BallsTaken, "one home run, one out or one ball per resolved pitch");
                Assert.LessOrEqual(r.OutCount, 10);
            }
            Assert.AreEqual(DerbyPhase.Done, r.Phase);
        }

        [Test]
        public void IgnoresBadTimeStepsAndRecordsAFinishedDerbyOnce()
        {
            var g = Grooved(); double t = g.Time;
            g.Step(double.NaN); g.Step(-1); g.Step(double.PositiveInfinity); g.Step(0); Assert.AreEqual(t, g.Time);
            g.Step(50); Assert.AreEqual(t + 1, g.Time, 1e-12, "a long frame advances at most one second");
            var h = Grooved(); AtPlate(h); h.Swing(); h.Remaining = 0; Settle(h);
            Assert.AreEqual(DerbyPhase.Done, h.Phase);
            var rec = QuestRecords.Restore(null);
            Assert.IsTrue(rec.Record(h)); Assert.IsFalse(rec.Record(h));
            Assert.AreEqual(100, rec.Get("baseball").Best); Assert.AreEqual(1, rec.Get("baseball").Played); Assert.AreEqual(DerbyGame.RulesId, rec.Get("baseball").Rules);
            var old = new QuestRecords(); old.Records.Add(new QuestRecord { Id = "baseball", Best = 900, Played = 4, Rules = "derby-v1" });
            Assert.AreEqual(0, QuestRecords.Restore(old).Get("baseball").Best, "bests from the old rules are not compared with the new game");
            Assert.AreEqual(4, QuestRecords.Restore(old).Get("baseball").Played);
        }
    }
}
