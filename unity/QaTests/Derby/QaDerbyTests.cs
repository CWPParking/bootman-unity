using System;
using System.Linq;
using Bootman.Domain;
using NUnit.Framework;

namespace Bootman.QaTests
{
    /// <summary>Independent checks for Chris's Home Run Derby validation list (spec 2026-12-08), derby-v2 API.</summary>
    public class QaDerbyTests
    {
        sealed class Fixed : IRandom { public double V; public Fixed(double v) { V = v; } public double Next01() => V; }
        static readonly DerbyTuning T = new DerbyTuning();
        static DerbyPitch At(double x, double y) => new DerbyPitch { Kind = "Fastball", Mph = 94, Duration = 1.38, Delay = .7, X = x, Y = y };
        static DerbyGame Playing(double power = .8, double seed = .4) { var g = new DerbyGame(new Fixed(seed)); g.SetPower(power); Assert.IsTrue(g.Start()); return g; }
        static void StepTo(DerbyGame g, double time) { while (g.Time + 1e-9 < time && g.Phase == DerbyPhase.Playing && g.Wait <= 0) g.Step(Math.Min(.01, time - g.Time)); }
        static void Settle(DerbyGame g) { for (int i = 0; i < 1000 && g.Wait > 0 && g.Phase == DerbyPhase.Playing; i++) g.Step(.02); }
        static int Width(double power, Func<DerbyShot, bool> ok, DerbyPitch p)
        { int n = 0; for (double e = -.4; e <= .4; e += .001) { var s = DerbyGame.Evaluate(T, p, power, e); if (s != null && ok(s)) n++; } return n; }
        static int Outcomes(DerbyGame g) => g.HomeRuns + g.OutCount + g.BallsTaken;

        // ---- power vs timing window ----

        [Test]
        public void MorePowerNarrowsTheContactWindowAndRaisesPotentialDistance()
        {
            var middle = At(0, 0); int lastBest = 0;
            for (int i = 0; i <= 10; i++)
            {
                double p = i / 10.0;
                if (i > 0) Assert.Less(T.Window(p), T.Window(p - .1));
                int best = Enumerable.Range(-400, 801).Select(k => DerbyGame.Evaluate(T, middle, p, k / 1000.0)?.Distance ?? 0).Max();
                Assert.GreaterOrEqual(best, lastBest, "best distance at power " + p); lastBest = best;
            }
            int contact0 = Width(0, s => true, middle), contact1 = Width(1, s => true, middle);
            Assert.Greater(contact0 / (double)contact1, 1.5, $"contact window {contact0} ms vs {contact1} ms must feel different");
            TestContext.WriteLine($"contact ms: control {contact0}, max {contact1}; HR ms: control {Width(0, s => s.HomeRun, middle)}, max {Width(1, s => s.HomeRun, middle)}");
        }

        [Test]
        public void MaxPowerDoesNotGuaranteeAHomeRun()
        {
            var middle = At(0, 0);
            Assert.IsNull(DerbyGame.Evaluate(T, middle, 1, -T.Window(1) - .005), "just outside the max window is a miss");
            Assert.IsNotNull(DerbyGame.Evaluate(T, middle, 0, -T.Window(1) - .005), "the same timing connects at control");
            Assert.IsTrue(Enumerable.Range(-170, 341).Select(k => DerbyGame.Evaluate(T, middle, 1, k / 1000.0)).Any(s => s != null && !s.HomeRun), "max power has non-homer contact");
            Assert.IsTrue(Enumerable.Range(-170, 341).Select(k => DerbyGame.Evaluate(T, At(1.5, 0), 1, k / 1000.0)).All(s => s == null || !s.HomeRun) ||
                          Width(1, s => s.HomeRun, At(1.5, 0)) < Width(1, s => s.HomeRun, At(0, 0)), "chasing a ball is worse than a strike down the middle");
        }

        [Test]
        public void ResultsAreDeterministicAndDependOnLocationAndTiming()
        {
            for (double e = -.1; e <= .1; e += .01)
            {
                var a = DerbyGame.Evaluate(T, At(.3, -.2), .6, e); var b = DerbyGame.Evaluate(T, At(.3, -.2), .6, e);
                Assert.AreEqual(a?.Distance, b?.Distance); Assert.AreEqual(a?.HomeRun, b?.HomeRun); Assert.AreEqual(a?.LaunchAngle, b?.LaunchAngle);
            }
            double q0 = DerbyGame.Evaluate(T, At(0, 0), .5, 0).Quality, qEdge = DerbyGame.Evaluate(T, At(1, 0), .5, 0).Quality, qChase = DerbyGame.Evaluate(T, At(1.5, 0), .5, 0).Quality;
            Assert.Greater(q0, qEdge); Assert.Greater(qEdge, qChase);
            Assert.Greater(DerbyGame.Evaluate(T, At(0, 0), .5, 0).Quality, DerbyGame.Evaluate(T, At(0, 0), .5, .08).Quality, "perfect timing beats late");
        }

        [Test]
        public void PowerLocksFromWindupUntilThePitchResolvesAndUnlocksBetweenPitches()
        {
            var g = Playing(.5);
            Assert.IsTrue(g.SetPower(.6), "free while the pitcher is set");
            StepTo(g, g.WindupTime + .01);
            Assert.IsTrue(g.PowerLocked); Assert.IsFalse(g.SetPower(1)); Assert.AreEqual(.6, g.PowerLevel, 1e-12);
            StepTo(g, g.PlateTime); Assert.IsTrue(g.Swing());
            Assert.IsFalse(g.PowerLocked, "resolved"); Assert.IsTrue(g.SetPower(.2), "free again before the next windup");
        }

        // ---- one swing, one outcome ----

        [Test]
        public void RepeatedTapsGiveOneSwingAndOneOutcome()
        {
            var g = Playing(); StepTo(g, g.PlateTime);
            Assert.IsTrue(g.Swing());
            for (int i = 0; i < 10; i++) { Assert.IsFalse(g.Swing()); g.Step(.05); }
            Assert.AreEqual(1, g.Swings); Assert.AreEqual(1, g.Attempts); Assert.AreEqual(1, Outcomes(g));
        }

        [Test]
        public void EveryPitchResolvesToExactlyOneHomerOutOrBallOverManyRounds()
        {
            var rng = new Random(11);
            for (int round = 0; round < 40; round++)
            {
                var g = Playing(rng.NextDouble(), rng.NextDouble());
                while (g.Phase == DerbyPhase.Playing)
                {
                    int before = Outcomes(g), attempts = g.Attempts;
                    if (g.Wait <= 0 && rng.NextDouble() < .7) { StepTo(g, g.PlateTime + (rng.NextDouble() - .5) * .4); g.Swing(); g.Swing(); }
                    g.Step(.02); Settle(g);
                    Assert.AreEqual(g.Attempts - attempts, Outcomes(g) - before, "one outcome per resolved pitch");
                    Assert.AreEqual(g.Attempts, Outcomes(g));
                    Assert.AreEqual(g.HomeRuns * DerbyGame.PointsPerHomer, g.Score);
                }
                Assert.That(g.OutCount, Is.LessThanOrEqualTo(DerbyGame.Outs));
                Assert.IsTrue(g.OutCount == DerbyGame.Outs || g.Remaining == 0);
            }
        }

        [Test]
        public void TakenBallIsNotAnOutTakenStrikeIs()
        {
            var g = Playing(); int balls = 0, strikes = 0;
            while (g.Phase == DerbyPhase.Playing && (balls == 0 || strikes == 0))
            {
                bool strike = g.Pitch.IsStrike; int outs = g.OutCount, taken = g.BallsTaken;
                StepTo(g, g.PlateTime + 1); // never swing
                if (g.Wait <= 0) continue;
                Assert.IsTrue(g.LastShot.Taken);
                if (strike) { strikes++; Assert.AreEqual(outs + 1, g.OutCount); Assert.AreEqual(taken, g.BallsTaken); }
                else { balls++; Assert.AreEqual(outs, g.OutCount, "a ball outside the zone is not an out"); Assert.AreEqual(taken + 1, g.BallsTaken); Assert.IsTrue(g.LastShot.Ball); }
                Settle(g);
            }
            Assert.Greater(balls, 0); Assert.Greater(strikes, 0);
        }

        // ---- fair homers vs fouls and ground balls ----

        [Test]
        public void HomeRunsAreFairAirborneAndClearTheWall()
        {
            int homers = 0, wallBalls = 0;
            foreach (var p in new[] { 0, .5, 1 })
                for (double x = -1.5; x <= 1.5; x += .5)
                    for (double y = -1.5; y <= 1.5; y += .5)
                        for (int k = -320; k <= 320; k += 4)
                        {
                            var s = DerbyGame.Evaluate(T, At(x, y), p, k / 1000.0); if (s == null) continue;
                            if (s.HomeRun)
                            {
                                homers++;
                                Assert.IsFalse(s.Foul); Assert.IsFalse(s.Grounder);
                                Assert.Greater(s.CarryFeet, s.Fence);
                                Assert.GreaterOrEqual(s.HeightFeetAt(s.FenceAt, T.ContactHeightFeet), T.WallFeet);
                                Assert.GreaterOrEqual(s.Distance, s.Fence, "displayed distance reaches the fence");
                            }
                            else if (!s.Foul && !s.Grounder && s.CarryFeet > s.Fence) wallBalls++;
                            if (s.Grounder || s.Foul) Assert.IsFalse(s.HomeRun);
                        }
            Assert.Greater(homers, 0);
            TestContext.WriteLine($"homers {homers}, balls that carried past the fence line but hit the wall {wallBalls}");
        }

        [Test]
        public void FoulShortAndGroundBallsEachCountOneOut()
        {
            foreach (var p in new[] { 0, 1 })
                for (int k = -300; k <= 300; k += 10)
                {
                    var g = Playing(p); StepTo(g, g.PlateTime + k / 1000.0);
                    if (!g.Swing()) continue;
                    var s = g.LastShot;
                    if (s.HomeRun) Assert.AreEqual(0, g.OutCount); else Assert.AreEqual(1, g.OutCount, $"p={p} k={k}");
                }
        }

        // ---- timer ----

        [Test]
        public void ReleasedPitchAtTheBuzzerIsPlayedThenTheDerbyEnds()
        {
            var g = Playing(0);
            StepTo(g, g.ReleaseTime + .05); Assert.IsTrue(g.Released);
            g.Remaining = .02; double turn = g.Turn;
            StepTo(g, g.PlateTime);
            Assert.AreEqual(DerbyPhase.Playing, g.Phase); Assert.AreEqual(0, g.Remaining);
            Assert.IsTrue(g.Swing(), "the final released pitch can be swung at");
            for (int i = 0; i < 400 && g.Phase == DerbyPhase.Playing; i++) g.Step(.02);
            Assert.AreEqual(DerbyPhase.Done, g.Phase); Assert.AreEqual(1, Outcomes(g)); Assert.AreEqual(turn, g.Turn, "no new pitch");
        }

        [Test]
        public void PitchNotYetReleasedAtTheBuzzerIsCalledOff()
        {
            var g = Playing();
            StepTo(g, g.WindupTime + .05); Assert.IsFalse(g.Released);
            g.Remaining = .01; g.Step(.02);
            Assert.AreEqual(DerbyPhase.Done, g.Phase); Assert.AreEqual(0, g.Attempts); Assert.IsFalse(g.Swing());
        }

        [Test]
        public void InvalidFrameTimesAreIgnoredAndLongFramesCapped()
        {
            var g = Playing(); double r = g.Remaining;
            foreach (var dt in new[] { double.NaN, double.PositiveInfinity, -1, 0 }) g.Step(dt);
            Assert.AreEqual(r, g.Remaining); g.Step(500); Assert.AreEqual(r - 1, g.Remaining, 1e-9);
        }

        // ---- records and replay ----

        [Test]
        public void RecordsUpdateOnceAndKeepTheBest()
        {
            var rec = QuestRecords.Restore(null);
            var g = Playing(0); int guard = 0;
            while (g.HomeRuns == 0 && g.Phase == DerbyPhase.Playing && guard++ < 50)
            { StepTo(g, g.PlateTime); if (g.Pitch.IsStrike && g.Wait <= 0) g.Swing(); else StepTo(g, g.PlateTime + 1); Settle(g); }
            Assert.Greater(g.HomeRuns, 0, "a perfectly timed control swing at a strike homers somewhere in the deck");
            Assert.IsFalse(rec.Record(g), "round still running");
            g.Remaining = .01; for (int i = 0; i < 400 && g.Phase == DerbyPhase.Playing; i++) g.Step(.02);
            Assert.IsTrue(rec.Record(g)); Assert.IsFalse(rec.Record(g));
            int best = rec.Get("baseball").Best; Assert.AreEqual(g.Score, best);
            var zero = Playing(); zero.Remaining = .01; for (int i = 0; i < 400 && zero.Phase == DerbyPhase.Playing; i++) zero.Step(.02);
            rec.Record(zero);
            Assert.AreEqual(best, rec.Get("baseball").Best, "worse round keeps the best"); Assert.AreEqual(2, rec.Get("baseball").Played);
        }

        [Test]
        public void OldRulesOrTamperedDerbyRecordsReset()
        {
            var raw = new QuestRecords(); raw.Records.Add(new QuestRecord { Id = "baseball", Best = 999999, Played = 1, Rules = DerbyGame.RulesId });
            Assert.AreEqual(0, QuestRecords.Restore(raw).Get("baseball").Best);
            raw.Records[0].Best = 300; raw.Records[0].Rules = "derby-v1";
            Assert.AreEqual(0, QuestRecords.Restore(raw).Get("baseball").Best, "v1 scores aren't comparable");
        }

        [Test]
        public void ReplayStartsClean()
        {
            var g = new DerbyGame(new Fixed(.4)); g.Start();
            Assert.AreEqual(90, g.Remaining); Assert.AreEqual(0, Outcomes(g)); Assert.AreEqual(0, g.Longest); Assert.AreEqual(0, g.Streak);
            Assert.AreEqual(0, g.Attempts); Assert.AreEqual(0, g.Swings); Assert.IsNull(g.LastShot);
        }
    }
}
