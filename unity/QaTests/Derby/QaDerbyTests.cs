using System;
using System.Linq;
using Bootman.Domain;
using NUnit.Framework;

namespace Bootman.QaTests
{
    /// <summary>
    /// Independent checks for Chris's Home Run Derby validation list (2026-12-08 spec). Written against the DerbyGame
    /// API on main 8230d4b; tests marked SPEC GAP fail there because that version predates the new spec.
    /// </summary>
    public class QaDerbyTests
    {
        sealed class Fixed : IRandom { public double V; public Fixed(double v) { V = v; } public double Next01() => V; }
        static DerbyGame Playing(double power = 1) { var g = new DerbyGame(new Fixed(.4)); g.SetPower(power); Assert.IsTrue(g.Start()); return g; }

        /// <summary>Steps until the current pitch reaches the plate plus offset seconds (offset &lt; 0 = early).</summary>
        static void StepToPlate(DerbyGame g, double offset)
        {
            double target = g.PlateTime + offset;
            while (g.Time + .005 < target && g.Phase == DerbyPhase.Playing && g.Wait <= 0) g.Step(Math.Min(.01, target - g.Time));
        }
        static void Settle(DerbyGame g) { for (int i = 0; i < 1000 && g.Wait > 0 && g.Phase == DerbyPhase.Playing; i++) g.Step(.02); }

        // ---- power vs timing window ----

        [Test]
        public void MorePowerMeansNarrowerWindowAndLongerPotentialDistance()
        {
            DerbyModeInfo prev = null;
            for (int i = 0; i <= 20; i++)
            {
                var m = DerbyGame.Info(i / 20.0);
                if (prev != null)
                {
                    Assert.That(m.Window, Is.LessThanOrEqualTo(prev.Window)); Assert.That(m.HomeRunWindow, Is.LessThanOrEqualTo(prev.HomeRunWindow));
                    Assert.That(m.Distance, Is.GreaterThanOrEqualTo(prev.Distance));
                }
                prev = m;
            }
            Assert.Greater(DerbyGame.Info(0.0).HomeRunWindow / DerbyGame.Info(1.0).HomeRunWindow, 1.25, "tradeoff must be clearly noticeable");
        }

        [Test]
        public void MaxPowerDoesNotGuaranteeAHomeRun()
        {
            var g = Playing(1);
            StepToPlate(g, -DerbyGame.Info(1.0).HomeRunWindow - .03);
            Assert.IsTrue(g.Swing());
            Assert.IsFalse(g.LastShot.HomeRun, "a mistimed max-power swing is not a homer");
        }

        [Test]
        public void ATimingThatHomersAtControlCanMissAtMax()
        {
            double offset = (DerbyGame.Info(0.0).HomeRunWindow + DerbyGame.Info(1.0).HomeRunWindow) / 2;
            var lo = Playing(0); StepToPlate(lo, -offset); lo.Swing();
            var hi = Playing(1); StepToPlate(hi, -offset); hi.Swing();
            Assert.IsTrue(lo.LastShot.HomeRun, "control: wider window"); Assert.IsFalse(hi.LastShot.HomeRun, "max: narrower window");
        }

        /// <summary>SPEC GAP: "Lock that setting from the pitcher's windup until the pitch resolves."</summary>
        [Test]
        public void PowerIsLockedFromWindupUntilThePitchResolves()
        {
            var g = Playing(.5);
            g.Step(g.Pitch.Delay + .05); // past windup, ball on its way
            Assert.IsFalse(g.SetPower(1), "power changed mid-pitch");
            Assert.AreEqual(.5, g.PowerLevel, 1e-9);
        }

        // ---- one swing / one outcome per pitch ----

        [Test]
        public void RepeatedTapsGiveOneSwingAndOneOutcome()
        {
            var g = Playing(1); StepToPlate(g, 0);
            Assert.IsTrue(g.Swing());
            for (int i = 0; i < 10; i++) { Assert.IsFalse(g.Swing()); g.Step(.05); }
            Assert.AreEqual(1, g.Attempts); Assert.AreEqual(1, g.HomeRuns + g.OutCount);
        }

        [Test]
        public void EveryResolvedPitchIsExactlyOneHomerOrOneOutOverAFullRound()
        {
            var rng = new Random(11);
            for (int round = 0; round < 20; round++)
            {
                var g = Playing(rng.NextDouble());
                while (g.Phase == DerbyPhase.Playing)
                {
                    int before = g.HomeRuns + g.OutCount;
                    if (g.Wait <= 0) { StepToPlate(g, (rng.NextDouble() - .5) * .5); g.Swing(); g.Swing(); }
                    Settle(g); if (g.Phase == DerbyPhase.Playing && g.Wait <= 0) g.Step(.001);
                    Assert.That(g.HomeRuns + g.OutCount - before, Is.InRange(0, 1));
                    Assert.AreEqual(g.HomeRuns * DerbyGame.PointsPerHomer, g.Score, "each homer adds exactly one");
                }
                Assert.That(g.OutCount, Is.LessThanOrEqualTo(DerbyGame.Outs));
                Assert.IsTrue(g.OutCount == DerbyGame.Outs || g.Remaining == 0);
            }
        }

        // ---- fair homers vs fouls ----

        [Test]
        public void HomeRunsAreFairAndClearTheFenceAcrossEveryTiming()
        {
            foreach (var power in new[] { 0, .5, 1 })
                for (double off = -.3; off <= .3; off += .005)
                {
                    var g = Playing(power); StepToPlate(g, off);
                    if (!g.Swing()) continue;
                    var s = g.LastShot;
                    if (s.HomeRun) { Assert.IsFalse(s.Foul, $"foul homer p={power} off={off}"); Assert.GreaterOrEqual(s.Distance, s.Fence); }
                    if (s.Foul) Assert.IsFalse(s.HomeRun);
                    if (s.HomeRun) Assert.AreEqual(1, g.HomeRuns); else Assert.AreEqual(1, g.OutCount, "foul/short/miss is one out");
                }
        }

        /// <summary>SPEC GAP: "A taken ball outside the strike zone does not count as an out." Never swinging for a
        /// whole round must leave some pitches that were not outs.</summary>
        [Test]
        public void TakenBallsOutsideTheZoneAreNotOuts()
        {
            var g = Playing(.5); int pitches = 0; double turn = -1;
            while (g.Phase == DerbyPhase.Playing) { if (g.Turn != turn) { pitches++; turn = g.Turn; } g.Step(.02); }
            Assert.Less(g.OutCount, pitches, "every taken pitch was called an out");
        }

        // ---- timer ----

        [Test]
        public void BallInFlightAtTheBuzzerStillCounts()
        {
            var g = Playing(0); g.Remaining = 3; StepToPlate(g, 0);
            Assert.IsTrue(g.Swing()); Assert.IsTrue(g.LastShot.HomeRun);
            for (int i = 0; i < 300 && g.Phase == DerbyPhase.Playing; i++) g.Step(.02);
            Assert.AreEqual(DerbyPhase.Done, g.Phase); Assert.AreEqual(1, g.HomeRuns);
        }

        /// <summary>SPEC GAP: "Resolve the final pitch already released before the timer expires." A pitch that left
        /// the pitcher's hand before 0:00 must still be swingable and resolve to one outcome.</summary>
        [Test]
        public void PitchReleasedBeforeTheBuzzerIsStillPlayed()
        {
            var g = Playing(0);
            g.Step(g.Pitch.Delay + .1); // released
            g.Remaining = .05;
            StepToPlate(g, 0);
            Assert.AreEqual(DerbyPhase.Playing, g.Phase, "round ended with the ball on its way");
            Assert.IsTrue(g.Swing(), "player can swing at the released pitch");
            Settle(g); g.Step(.01);
            Assert.AreEqual(DerbyPhase.Done, g.Phase);
            Assert.AreEqual(1, g.HomeRuns + g.OutCount);
        }

        [Test]
        public void NoNewPitchStartsAfterTimeExpires()
        {
            var g = Playing(1); StepToPlate(g, 0); g.Swing();
            g.Remaining = .01; double turn = g.Turn;
            for (int i = 0; i < 400; i++) g.Step(.02);
            Assert.AreEqual(DerbyPhase.Done, g.Phase); Assert.AreEqual(turn, g.Turn, "a new pitch was started");
            Assert.IsFalse(g.Swing());
        }

        [Test]
        public void InvalidFrameTimesAreIgnoredAndLongFramesCapped()
        {
            var g = Playing(1); double r = g.Remaining;
            foreach (var dt in new[] { double.NaN, double.PositiveInfinity, -1, 0 }) g.Step(dt);
            Assert.AreEqual(r, g.Remaining); g.Step(500); Assert.AreEqual(r - 1, g.Remaining, 1e-9);
        }

        // ---- records and replay ----

        [Test]
        public void RecordsUpdateOnceAndPersonalBestOnlyWhenBeaten()
        {
            var rec = QuestRecords.Restore(null);
            var g = Playing(0); StepToPlate(g, 0); g.Swing(); Assert.IsTrue(g.LastShot.HomeRun);
            Assert.IsFalse(rec.Record(g), "round still running");
            g.Remaining = .01; for (int i = 0; i < 400 && g.Phase == DerbyPhase.Playing; i++) g.Step(.02);
            Assert.IsTrue(rec.Record(g)); Assert.IsFalse(rec.Record(g));
            Assert.AreEqual(100, rec.Get("baseball").Best); Assert.AreEqual(1, rec.Get("baseball").Played);
            var zero = Playing(1); zero.Remaining = .01; for (int i = 0; i < 400 && zero.Phase == DerbyPhase.Playing; i++) zero.Step(.02);
            rec.Record(zero);
            Assert.AreEqual(100, rec.Get("baseball").Best, "worse round keeps the best");
            Assert.AreEqual(2, rec.Get("baseball").Played);
        }

        [Test]
        public void TamperedDerbyRecordsReset()
        {
            var raw = new QuestRecords(); raw.Records.Add(new QuestRecord { Id = "baseball", Best = 999999, Played = 1, Rules = DerbyGame.RulesId });
            Assert.AreEqual(0, QuestRecords.Restore(raw).Get("baseball").Best);
            raw.Records[0].Best = 300; raw.Records[0].Rules = "old";
            Assert.AreEqual(0, QuestRecords.Restore(raw).Get("baseball").Best);
        }

        [Test]
        public void ReplayStartsClean()
        {
            var g = new DerbyGame(new Fixed(.4)); g.Start();
            Assert.AreEqual(90, g.Remaining); Assert.AreEqual(0, g.HomeRuns); Assert.AreEqual(0, g.OutCount);
            Assert.AreEqual(0, g.Longest); Assert.AreEqual(0, g.Streak); Assert.AreEqual(0, g.Attempts);
        }
    }
}
