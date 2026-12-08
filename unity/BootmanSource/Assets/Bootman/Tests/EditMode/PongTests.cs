using System;
using System.Collections.Generic;
using System.Linq;
using Bootman.Domain;
using NUnit.Framework;

namespace Bootman.Tests
{
    /// <summary>Shared helpers for the Red Door Beer Pong suites: real stepping, real flights, no mocks.</summary>
    static class PongKit
    {
        public const double Frame = 1 / 120.0;
        public static readonly bool[] AllUp = { true, true, true, true, true, true };
        public static readonly bool[] NoneUp = { false, false, false, false, false, false };

        public static PongGame Begin(PongTuning t = null) { var g = new PongGame(t); Assert.IsTrue(g.Start()); return g; }

        /// <summary>Steps the game for a stretch of game time in frames of dt.</summary>
        public static void Play(PongGame g, double seconds, double dt = Frame)
        {
            for (double left = seconds; left > 1e-12 && g.State != PongState.Results; left -= dt) g.Step(Math.Min(dt, left));
        }

        /// <summary>Steps until the committed throw is completely finished (back in Ready, or Results).</summary>
        public static void Settle(PongGame g, double dt = Frame)
        {
            for (int n = 0; n < 20000 && g.Busy; n++) g.Step(dt);
            Assert.IsFalse(g.Busy, "the throw must finish");
        }

        public static void AimCup(PongGame g, int cup) { var (a, p) = g.AimFor(cup); Assert.IsTrue(g.Aim(a, p), "aim accepted"); }

        public static void Shoot(PongGame g, double angle, double power)
        {
            Assert.IsTrue(g.Aim(angle, power), "aim accepted"); Assert.IsTrue(g.Throw(), "throw accepted"); Settle(g);
        }

        /// <summary>Clears one cup with a real throw at its centre.</summary>
        public static void Clear(PongGame g, int cup)
        {
            int before = g.Score; AimCup(g, cup); Assert.IsTrue(g.Throw()); Settle(g);
            Assert.AreEqual(before + PongGame.PointsPerCup, g.Score, "cup " + cup + " goes down"); Assert.IsFalse(g.CupsUp[cup]);
        }

        /// <summary>A deliberate miss: minimum power, hard right. Lands well short of the rack.</summary>
        public static void Miss(PongGame g)
        {
            int score = g.Score; Shoot(g, g.Tuning.MaxAngle, 0); Assert.AreEqual(score, g.Score, "the miss shot must not score");
        }

        /// <summary>Lets the clock run in Ready until exactly this much time remains.</summary>
        public static void BurnTo(PongGame g, double remaining)
        {
            for (int n = 0; n < 1000 && g.State == PongState.Ready && g.Remaining - remaining > 1e-9; n++) g.Step(Math.Min(1, g.Remaining - remaining));
            Assert.AreEqual(remaining, g.Remaining, 1e-6); Assert.AreEqual(PongState.Ready, g.State);
        }

        public static void RunOutTheClock(PongGame g)
        {
            for (int n = 0; n < 200 && g.State != PongState.Results; n++) g.Step(1);
            Assert.AreEqual(PongState.Results, g.State);
        }

        /// <summary>A finished round: idle first, then the misses, then the cups; the clock runs out if cups remain.</summary>
        public static PongGame FinishedRound(int cups, int misses, double idleSeconds = 0)
        {
            var g = Begin();
            if (idleSeconds > 0) Play(g, idleSeconds, .25);
            for (int i = 0; i < misses; i++) Miss(g);
            for (int i = 0; i < cups; i++) Clear(g, i);
            if (g.State != PongState.Results) RunOutTheClock(g);
            Assert.AreEqual(PongPhase.Done, g.Phase); Assert.AreEqual(cups, g.CupsCleared); Assert.AreEqual(cups + misses, g.Attempts);
            return g;
        }

        public static double Rho(PongVec p, int cup)
        {
            double dx = p.X - PongGame.Cups[cup].X, dy = p.Y - PongGame.Cups[cup].Y; return Math.Sqrt(dx * dx + dy * dy);
        }

        public static void AssertSame(PongVec expected, PongVec actual, double delta, string what)
        {
            Assert.AreEqual(expected.X, actual.X, delta, what + " X"); Assert.AreEqual(expected.Y, actual.Y, delta, what + " Y"); Assert.AreEqual(expected.Z, actual.Z, delta, what + " Z");
        }

        /// <summary>A flight stepped one fixed step at a time while an independent observer watches the geometry.</summary>
        public sealed class Trace
        {
            public double Angle, Power;
            public PongFlight F;
            /// <summary>Cup whose opening held the ball centre the last time it came down through the rim plane; -1 when
            /// that crossing was outside every opening; -2 when it never crossed.</summary>
            public int LastCrossingCup = -2;
            public double LastCrossingRho = -1;
            /// <summary>The centre was found well inside a cup's walls while the flight did not regard it as entered.</summary>
            public bool InsideWithoutEntry;
            public int InsideWithoutEntryStep = -1;
        }

        public static Trace Fly(PongTuning t, double angle, double power, bool[] cupsUp)
        {
            var cups = PongGame.Cups; var tr = new Trace { Angle = angle, Power = power, F = PongPhysics.Launch(t, angle, power) }; var f = tr.F;
            bool alive = true;
            while (alive)
            {
                double prevZ = f.P.Z;
                alive = PongPhysics.Step(t, f, cups, cupsUp);
                if (prevZ > t.CupHeight && f.P.Z <= t.CupHeight)
                {
                    tr.LastCrossingCup = -1; tr.LastCrossingRho = -1;
                    for (int i = 0; i < cups.Length; i++)
                        if (cupsUp[i] && Rho(f.P, i) < t.CupTopRadius) { tr.LastCrossingCup = i; tr.LastCrossingRho = Rho(f.P, i); }
                }
                for (int i = 0; i < cups.Length; i++)
                {
                    if (!cupsUp[i] || f.InsideCup == i) continue;
                    if (f.P.Z > 0 && f.P.Z < t.CupHeight - t.BallRadius && Rho(f.P, i) < t.CupRadiusAt(f.P.Z) - t.BallRadius * .5 && !tr.InsideWithoutEntry)
                    { tr.InsideWithoutEntry = true; tr.InsideWithoutEntryStep = f.Steps; }
                }
            }
            return tr;
        }

        public static string Describe(Trace tr) =>
            $"angle {tr.Angle:R} power {tr.Power:R}: end {tr.F.End} cup {tr.F.Cup} insideCup {tr.F.InsideCup} entryOffset {tr.F.EntryOffset:R} " +
            $"P ({tr.F.P.X:F4}, {tr.F.P.Y:F4}, {tr.F.P.Z:F4}) lastCrossingCup {tr.LastCrossingCup} contacts [{string.Join(",", tr.F.Contacts.Select(c => c.Surface + "#" + c.Cup))}]";

        static List<Trace> _sweep;
        /// <summary>Fine sweep of the whole aim range against the full rack: every 0.5 degrees, every 0.4% power.</summary>
        public static List<Trace> Sweep()
        {
            if (_sweep != null) return _sweep;
            var t = PongTuning.Standard(); var list = new List<Trace>();
            for (int a = -44; a <= 44; a++)
                for (int p = 0; p <= 250; p++) list.Add(Fly(t, a * .5, p / 250.0, AllUp));
            return _sweep = list;
        }

        public static bool CupTouchBeforeScoring(PongFlight f) => f.TouchedRim || f.Contacts.Any(c => c.Surface == PongSurface.CupOutside);
    }

    /// <summary>Red Door Beer Pong ("physics-v2"): round rules, input, the state machine, preview and feedback.</summary>
    public class PongTests
    {
        static PongGame Begin(PongTuning t = null) => PongKit.Begin(t);

        // ------------------------------------------------------------------ 1. round

        [Test]
        public void RoundIsSixCupsTenShotsNinetySeconds()
        {
            var g = new PongGame();
            Assert.AreEqual(6, PongGame.CupCount); Assert.AreEqual(6, PongGame.Cups.Length); Assert.AreEqual(6, g.CupsUp.Length);
            Assert.AreEqual(6, g.CupsLeft); Assert.IsTrue(g.CupsUp.All(c => c));
            Assert.AreEqual(10, g.Shots); Assert.AreEqual(10, g.Tuning.Shots);
            Assert.AreEqual(90, g.Seconds); Assert.AreEqual(90, g.Remaining);
            Assert.AreEqual(PongState.Intro, g.State); Assert.AreEqual(PongPhase.Ready, g.Phase);
            Assert.AreEqual("physics-v2", PongGame.RulesId);
        }

        [Test]
        public void RackIsATightTriangleOfTouchingCups()
        {
            var t = PongTuning.Standard(); var c = PongGame.Cups; var pairs = new List<double>();
            for (int i = 0; i < c.Length; i++)
                for (int j = i + 1; j < c.Length; j++) pairs.Add((c[i] - c[j]).Horizontal);
            Assert.AreEqual(PongGame.CupSpacing, pairs.Min(), 1e-12, "nearest neighbours are one spacing apart");
            Assert.AreEqual(9, pairs.Count(d => Math.Abs(d - PongGame.CupSpacing) < 1e-12), "a six-cup triangle has nine neighbouring pairs");
            Assert.IsTrue(pairs.All(d => d > PongGame.CupSpacing - 1e-12), "no pair is closer than one spacing");
            Assert.GreaterOrEqual(PongGame.CupSpacing, 2 * t.CupTopRadius, "rims do not overlap");
            Assert.Less(PongGame.CupSpacing - 2 * t.CupTopRadius, t.BallRadius, "tight: a ball cannot drop between neighbouring rims");

            // rows of 3, 2, 1 with the single cup nearest the thrower, mirrored about the centre line
            var rows = c.GroupBy(v => Math.Round(v.Y, 9)).OrderByDescending(r => r.Key).Select(r => r.Count()).ToArray();
            CollectionAssert.AreEqual(new[] { 3, 2, 1 }, rows);
            Assert.AreEqual(c.Min(v => v.Y), c[5].Y); Assert.AreEqual(0, c[5].X);
            foreach (var v in c) Assert.IsTrue(c.Any(o => Math.Abs(o.X + v.X) < 1e-12 && Math.Abs(o.Y - v.Y) < 1e-12), "rack is symmetric left/right");
            foreach (var v in c)
            {
                Assert.AreEqual(0, v.Z); Assert.IsTrue(t.OverTable(v.X - t.CupTopRadius, v.Y - t.CupTopRadius) && t.OverTable(v.X + t.CupTopRadius, v.Y + t.CupTopRadius), "cups stand on the table");
            }
        }

        [Test]
        public void RoundEndsWhenAllCupsAreCleared()
        {
            var g = Begin();
            for (int i = 0; i < 6; i++)
            {
                Assert.AreEqual(PongState.Ready, g.State); PongKit.Clear(g, i); Assert.AreEqual(5 - i, g.CupsLeft);
            }
            Assert.AreEqual(PongState.Results, g.State); Assert.AreEqual(PongPhase.Done, g.Phase);
            Assert.AreEqual(600, g.Score); Assert.AreEqual(6, g.Attempts); Assert.Greater(g.Remaining, 60);
            Assert.IsFalse(g.Throw()); Assert.IsFalse(g.DragStart()); Assert.IsFalse(g.Aim(0, .5));
        }

        [Test]
        public void RoundEndsWhenShotsRunOut()
        {
            var g = Begin();
            for (int i = 0; i < 10; i++)
            {
                Assert.AreEqual(PongState.Ready, g.State, "still playing before shot " + (i + 1)); PongKit.Miss(g); Assert.AreEqual(i + 1, g.Attempts);
            }
            Assert.AreEqual(PongState.Results, g.State); Assert.AreEqual(0, g.Score); Assert.AreEqual(6, g.CupsLeft); Assert.Greater(g.Remaining, 0);
            Assert.IsFalse(g.Throw(), "no eleventh shot"); Assert.AreEqual(10, g.Attempts);
        }

        [Test]
        public void RoundEndsWhenTimeExpires()
        {
            var g = Begin();
            for (int i = 0; i < 89; i++) g.Step(1);
            Assert.AreEqual(PongState.Ready, g.State); Assert.AreEqual(1, g.Remaining, 1e-9);
            g.Step(1);
            Assert.AreEqual(PongState.Results, g.State); Assert.AreEqual(0, g.Remaining); Assert.AreEqual(0, g.Attempts); Assert.AreEqual(0, g.Score);
            double time = g.Time; g.Step(1); Assert.AreEqual(time, g.Time, "the clock stops at Results");
        }

        [Test]
        public void ClockOnlyRunsDuringPlayAndAStepIsClampedToOneSecond()
        {
            var g = new PongGame();
            g.Step(1); Assert.AreEqual(0, g.Time, "nothing runs in the intro"); Assert.IsFalse(g.Throw()); Assert.IsFalse(g.DragStart()); Assert.IsFalse(g.Aim(0, .5));
            Assert.IsTrue(g.Start()); Assert.IsFalse(g.Start());
            g.Step(double.NaN); g.Step(double.PositiveInfinity); g.Step(-1); g.Step(0); Assert.AreEqual(0, g.Time);
            g.Step(5); Assert.AreEqual(1, g.Time, 1e-12); Assert.AreEqual(89, g.Remaining, 1e-12);
        }

        // ------------------------------------------------------------------ 2. buzzer

        [TestCase(.004, TestName = "BuzzerBeater_ThrownWithFourMsLeft_StillResolvesAndScores")]
        [TestCase(.1, TestName = "BuzzerBeater_BuzzerDuringTheThrowingMotion_StillResolvesAndScores")]
        [TestCase(.6, TestName = "BuzzerBeater_BuzzerWhileTheBallIsInTheAir_StillResolvesAndScores")]
        public void BuzzerBeater(double left)
        {
            var g = Begin(); PongKit.BurnTo(g, left); PongKit.AimCup(g, 1);
            Assert.IsTrue(g.Throw(), "a throw with time on the clock is accepted");
            bool unresolvedAfterBuzzer = false; int scoreAtBuzzer = -1;
            for (int n = 0; n < 5000 && g.State != PongState.Results; n++)
            {
                g.Step(1 / 240.0);
                if (g.Remaining <= 0 && g.State != PongState.Results)
                {
                    Assert.IsTrue(g.Busy, "after the buzzer the game may only finish the committed ball, state was " + g.State);
                    if (g.State == PongState.Throwing || g.BallInPlay) { unresolvedAfterBuzzer = true; scoreAtBuzzer = g.Score; }
                    Assert.IsFalse(g.Throw(), "no new throw after the buzzer"); Assert.IsFalse(g.DragStart());
                }
            }
            Assert.IsTrue(unresolvedAfterBuzzer, "the buzzer sounded while the ball was not yet resolved");
            Assert.AreEqual(0, scoreAtBuzzer, "the cup was not down yet at the buzzer");
            Assert.AreEqual(PongState.Results, g.State); Assert.AreEqual(100, g.Score); Assert.IsFalse(g.CupsUp[1]);
            Assert.AreEqual(1, g.Attempts); Assert.AreEqual(0, g.Remaining); Assert.IsNotNull(g.LastShot); Assert.IsTrue(g.LastShot.Hit);
            Assert.AreEqual(PongOutcome.PerfectArc, g.LastOutcome);
        }

        [Test]
        public void BuzzerBeaterMissAlsoResolvesBeforeResults()
        {
            var g = Begin(); PongKit.BurnTo(g, .004); g.Aim(0, 1);
            Assert.IsTrue(g.Throw()); PongKit.Settle(g);
            Assert.AreEqual(PongState.Results, g.State); Assert.AreEqual(1, g.Attempts); Assert.AreEqual(0, g.Score);
            Assert.IsNotNull(g.LastShot); Assert.IsTrue(g.LastShot.Resolved); Assert.AreEqual(PongOutcome.Long, g.LastOutcome);
        }

        [Test]
        public void PullStillHeldWhenTimeExpiresIsCancelledAndUsesNoShot()
        {
            var g = Begin(); g.Aim(3, .4); PongKit.BurnTo(g, .05);
            Assert.IsTrue(g.DragStart()); Assert.IsTrue(g.Drag(20, 70)); Assert.AreEqual(PongState.Aiming, g.State);
            PongKit.Play(g, .2, 1 / 240.0);
            Assert.AreEqual(PongState.Results, g.State); Assert.AreEqual(0, g.Remaining);
            Assert.AreEqual(0, g.Attempts); Assert.AreEqual(0, g.ShotSerial); Assert.IsNull(g.Flight); Assert.IsNull(g.LastShot);
            Assert.IsFalse(g.Dragging); Assert.AreEqual(0, g.PullX); Assert.AreEqual(0, g.PullY);
            Assert.AreEqual(3, g.Angle); Assert.AreEqual(.4, g.Power);
            Assert.IsFalse(g.DragRelease(), "letting go after the buzzer throws nothing"); Assert.IsFalse(g.Throw());
            Assert.AreEqual(0, g.Attempts);
        }

        // ------------------------------------------------------------------ 3. once per throw, once per cup

        [Test]
        public void RapidInputWhileBusyNeverCreatesASecondBall()
        {
            var g = Begin(); PongKit.AimCup(g, 1); double angle = g.Angle, power = g.Power;
            Assert.IsTrue(g.Throw());
            Assert.AreEqual(1, g.Attempts); Assert.AreEqual(1, g.ShotSerial);
            for (int i = 0; i < 25; i++) { Assert.IsFalse(g.Throw()); Assert.IsFalse(g.Toss()); }
            Assert.AreEqual(1, g.Attempts); Assert.AreEqual(1, g.ShotSerial);

            PongFlight ball = null; var seen = new HashSet<PongState>();
            for (int n = 0; n < 5000 && g.Busy; n++)
            {
                seen.Add(g.State);
                Assert.IsFalse(g.Throw(), "Throw refused in " + g.State);
                Assert.IsFalse(g.DragStart(), "DragStart refused in " + g.State);
                Assert.IsFalse(g.Drag(30, 60), "Drag refused in " + g.State);
                Assert.IsFalse(g.DragRelease(), "DragRelease refused in " + g.State);
                Assert.IsFalse(g.DragCancel(), "DragCancel refused in " + g.State);
                Assert.IsFalse(g.Aim(10, .2), "Aim refused in " + g.State);
                Assert.IsFalse(g.CanAct); Assert.IsFalse(g.Dragging);
                Assert.AreEqual(angle, g.Angle); Assert.AreEqual(power, g.Power);
                Assert.AreEqual(1, g.Attempts); Assert.AreEqual(1, g.ShotSerial);
                if (g.State == PongState.Resolving)
                {
                    Assert.IsNotNull(g.Flight);
                    if (ball == null) ball = g.Flight;
                    Assert.AreSame(ball, g.Flight, "one ball per throw");
                }
                g.Step(1 / 240.0);
            }
            CollectionAssert.IsSupersetOf(seen, new[] { PongState.Throwing, PongState.Resolving, PongState.Celebration });
            Assert.IsNotNull(ball); Assert.AreSame(ball, g.LastShot);
            Assert.AreEqual(100, g.Score, "one cup, one score"); Assert.AreEqual(5, g.CupsLeft);
            Assert.AreEqual(1, g.Attempts); Assert.AreEqual(1, g.ShotSerial);
        }

        [Test]
        public void AttemptsAndShotSerialIncreaseExactlyOncePerThrow()
        {
            var g = Begin();
            for (int i = 1; i <= 4; i++)
            {
                g.Aim(i % 2 == 0 ? 22 : -22, 0);
                Assert.IsTrue(g.Throw()); Assert.AreEqual(i, g.Attempts); Assert.AreEqual(i, g.ShotSerial);
                PongKit.Settle(g); Assert.AreEqual(i, g.Attempts); Assert.AreEqual(i, g.ShotSerial);
            }
            Assert.IsTrue(g.DragStart()); g.Drag(0, 60); Assert.AreEqual(4, g.Attempts, "pulling is not a throw");
            Assert.IsTrue(g.DragRelease()); Assert.AreEqual(5, g.Attempts); Assert.AreEqual(5, g.ShotSerial);
            Assert.IsFalse(g.DragRelease()); Assert.IsFalse(g.DragStart()); Assert.AreEqual(5, g.Attempts);
        }

        [Test]
        public void EachCupScoresOnceInAFullClearance()
        {
            var g = Begin(); int downEvents = 0; var wasUp = (bool[])g.CupsUp.Clone();
            for (int i = 0; i < 6; i++)
            {
                PongKit.AimCup(g, i); Assert.IsTrue(g.Throw());
                for (int n = 0; n < 5000 && g.Busy; n++)
                {
                    g.Step(PongKit.Frame);
                    for (int c = 0; c < 6; c++)
                    {
                        if (wasUp[c] && !g.CupsUp[c]) { downEvents++; Assert.AreEqual(i, c, "the cup that was aimed at goes down"); }
                        Assert.IsFalse(!wasUp[c] && g.CupsUp[c], "a cleared cup never comes back");
                        wasUp[c] = g.CupsUp[c];
                    }
                    Assert.AreEqual(downEvents * 100, g.Score, "score always equals cleared cups times 100");
                }
                Assert.AreEqual(i + 1, downEvents);
            }
            Assert.AreEqual(600, g.Score); Assert.AreEqual(6, g.CupsCleared); Assert.AreEqual(0, g.CupsLeft); Assert.AreEqual(6, g.Attempts);
        }

        [Test]
        public void AClearedCupCannotScoreAgain()
        {
            var g = Begin(); PongKit.Clear(g, 5);
            Assert.AreEqual(100, g.Score); Assert.AreEqual(1, g.Attempts);
            PongKit.AimCup(g, 5); Assert.IsTrue(g.Throw()); PongKit.Settle(g);
            Assert.AreEqual(100, g.Score, "the same cup cannot be scored twice"); Assert.AreEqual(2, g.Attempts, "the miss still used a shot");
            Assert.AreEqual(5, g.CupsLeft); Assert.IsFalse(g.LastShot.Hit); Assert.AreEqual(-1, g.LastShot.Cup);
            Assert.IsTrue(g.LastShot.Contacts.All(c => c.Cup != 5), "a cleared cup is not there to be touched");
            Assert.AreNotEqual(PongOutcome.None, g.LastOutcome);
            CollectionAssert.DoesNotContain(new[] { PongOutcome.PerfectArc, PongOutcome.GreatShot, PongOutcome.RimIn, PongOutcome.BounceShot }, g.LastOutcome);

            // the same ball, stepped by hand: it travels through the very spot that scored a moment ago
            var t = g.Tuning; var (a, p) = g.AimFor(5); var f = PongPhysics.Launch(t, a, p); bool throughTrigger = false;
            while (PongPhysics.Step(t, f, PongGame.Cups, g.CupsUp))
                if (f.P.Z <= t.CupHeight * (1 - t.ScoreDepth) && PongKit.Rho(f.P, 5) < t.CupRadiusAt(f.P.Z)) throughTrigger = true;
            Assert.IsTrue(throughTrigger, "the ball passes through where the cup was"); Assert.IsFalse(f.Hit);
            Assert.AreEqual(g.LastShot.Steps, f.Steps);
        }

        // ------------------------------------------------------------------ 4. a miss consumes a shot

        [Test]
        public void AMissConsumesAShot()
        {
            var g = Begin(); g.Aim(22, 0); Assert.IsTrue(g.Throw()); Assert.AreEqual(1, g.Attempts, "counted when committed");
            bool sawMiss = false;
            for (int n = 0; n < 5000 && g.Busy; n++) { g.Step(PongKit.Frame); if (g.Feedback == PongFeedback.Miss) sawMiss = true; Assert.AreNotEqual(PongFeedback.Hit, g.Feedback); }
            Assert.IsTrue(sawMiss); Assert.AreEqual(PongState.Ready, g.State);
            Assert.AreEqual(1, g.Attempts); Assert.AreEqual(0, g.Score); Assert.AreEqual(6, g.CupsLeft);
            Assert.AreEqual("1 of 10 shots · 6 cups left", g.Details);
            Assert.AreEqual(0, g.Round.Cups); Assert.AreEqual(1, g.Round.Shots); Assert.AreEqual(0, g.Round.Accuracy);
        }

        // ------------------------------------------------------------------ 5. determinism

        [Test]
        public void SameAimAndCupsGiveAnIdenticalFlightEveryTime()
        {
            var t = PongTuning.Standard(); var racks = new[] { PongKit.AllUp, new[] { true, false, true, false, true, false }, new[] { false, true, false, false, false, true } };
            int flights = 0;
            foreach (var up in racks)
                for (int a = -22; a <= 22; a += 4)
                    for (int p = 0; p <= 20; p++)
                    {
                        var x = PongPhysics.Simulate(t, a, p / 20.0, PongGame.Cups, up); var y = PongPhysics.Simulate(t, a, p / 20.0, PongGame.Cups, (bool[])up.Clone());
                        string what = $"angle {a} power {p / 20.0}";
                        Assert.IsTrue(x.Resolved, what); Assert.AreEqual(x.Steps, y.Steps, what); Assert.AreEqual(x.End, y.End, what); Assert.AreEqual(x.Cup, y.Cup, what);
                        Assert.AreEqual(x.Elapsed, y.Elapsed, what); Assert.AreEqual(x.EntryOffset, y.EntryOffset, what); Assert.AreEqual(x.CleanEntry, y.CleanEntry, what);
                        PongKit.AssertSame(x.P, y.P, 0, what + " end position"); PongKit.AssertSame(x.V, y.V, 0, what + " end velocity");
                        PongKit.AssertSame(x.Velocity0, y.Velocity0, 0, what + " launch velocity");
                        Assert.AreEqual(x.Contacts.Count, y.Contacts.Count, what);
                        for (int i = 0; i < x.Contacts.Count; i++)
                        {
                            Assert.AreEqual(x.Contacts[i].Surface, y.Contacts[i].Surface, what); Assert.AreEqual(x.Contacts[i].Cup, y.Contacts[i].Cup, what);
                            Assert.AreEqual(x.Contacts[i].Time, y.Contacts[i].Time, what); Assert.AreEqual(x.Contacts[i].Speed, y.Contacts[i].Speed, what);
                            PongKit.AssertSame(x.Contacts[i].Point, y.Contacts[i].Point, 0, what + " contact " + i);
                        }
                        flights++;
                    }
            Assert.Greater(flights, 700);
        }

        [TestCase(1 / 30.0)]
        [TestCase(1 / 60.0)]
        [TestCase(1 / 144.0)]
        [TestCase(.0137)]
        public void LiveBallMatchesTheReferenceSimulationAtAnyFrameRate(double dt)
        {
            foreach (var (angle, power) in new[] { (0.0, .8049), (-7.5, .33), (12.0, .9), (0.0, .135), (3.0, .66) })
            {
                var g = Begin(); g.Aim(angle, power); var reference = PongPhysics.Simulate(g.Tuning, angle, power, PongGame.Cups, g.CupsUp);
                Assert.IsTrue(g.Throw()); PongKit.Settle(g, dt);
                var live = g.LastShot; string what = $"angle {angle} power {power} dt {dt}";
                Assert.IsNotNull(live, what); Assert.AreEqual(reference.Steps, live.Steps, what); Assert.AreEqual(reference.End, live.End, what); Assert.AreEqual(reference.Cup, live.Cup, what);
                PongKit.AssertSame(reference.P, live.P, 0, what); Assert.AreEqual(reference.Contacts.Count, live.Contacts.Count, what);
                Assert.AreEqual(reference.Hit ? 100 : 0, g.Score, what);
            }
        }

        // ------------------------------------------------------------------ 6. pull-back mapping

        [Test]
        public void PullingFartherBackGivesMonotonicallyMorePowerUpToFull()
        {
            var g = Begin(); Assert.IsTrue(g.DragStart());
            double last = -1; bool reachedFull = false;
            for (double y = PongGame.PullForward; y <= PongGame.PullBack + 1e-9; y += .5)
            {
                Assert.IsTrue(g.Drag(0, y));
                Assert.GreaterOrEqual(g.Power, last, "power never drops as the pull grows, y=" + y);
                if (y >= PongGame.PullDeadZone && last < 1 && last >= 0 && y > PongGame.PullDeadZone) Assert.Greater(g.Power, last, "power strictly grows until it is full, y=" + y);
                Assert.GreaterOrEqual(g.Power, 0); Assert.LessOrEqual(g.Power, 1);
                if (g.Power >= 1) reachedFull = true;
                last = g.Power;
            }
            Assert.IsTrue(reachedFull); Assert.AreEqual(1.0, g.Power, "a full pull is 100%");
            g.Drag(0, PongGame.PullBack); Assert.AreEqual(1.0, g.Power); Assert.AreEqual(PongGame.PullBack, g.PullY);
            g.Drag(0, PongGame.PullBack + 400); Assert.AreEqual(1.0, g.Power, "clamped beyond the full pull"); Assert.AreEqual(PongGame.PullBack, g.PullY);
            g.Drag(0, PongGame.PullDeadZone); Assert.Greater(g.Power, 0, "the smallest throwable pull has some power"); Assert.Less(g.Power, .2);
            g.Drag(0, -400); Assert.AreEqual(0, g.Power); Assert.AreEqual(PongGame.PullForward, g.PullY);
        }

        [Test]
        public void StraightPullAimsStraightAndSidewaysPullMirrors()
        {
            var g = Begin(); g.DragStart();
            g.Drag(0, 60); Assert.AreEqual(0, g.Angle, "straight back aims straight");
            double lastMagnitude = 0;
            for (double x = 2; x <= PongGame.PullSide; x += 2)
            {
                g.Drag(x, 60); double right = g.Angle, powerRight = g.Power;
                g.Drag(-x, 60); double left = g.Angle, powerLeft = g.Power;
                Assert.AreEqual(-right, left, 1e-12, "mirror pull, mirror angle, x=" + x); Assert.AreEqual(powerRight, powerLeft, "sideways pull does not change power");
                Assert.Less(right, 0, "slingshot: pull right, ball goes left"); Assert.Greater(left, 0);
                Assert.GreaterOrEqual(Math.Abs(right), lastMagnitude, "more sideways pull never aims less far");
                Assert.LessOrEqual(Math.Abs(right), g.Tuning.MaxAngle);
                lastMagnitude = Math.Abs(right);
            }
            g.Drag(PongGame.PullSide, 60); Assert.AreEqual(-g.Tuning.MaxAngle, g.Angle, "clamped at the maximum angle");
            g.Drag(-PongGame.PullSide, 60); Assert.AreEqual(g.Tuning.MaxAngle, g.Angle);
            g.Drag(-9000, 60); Assert.AreEqual(g.Tuning.MaxAngle, g.Angle); Assert.AreEqual(-PongGame.PullSide, g.PullX);
            Assert.AreEqual(22, g.Tuning.MaxAngle);
        }

        [Test]
        public void MirroredPullsThrowMirroredBalls()
        {
            PongFlight Thrown(double x)
            {
                var g = Begin(); g.DragStart(); g.Drag(x, 66); Assert.IsTrue(g.DragRelease()); PongKit.Settle(g); return g.LastShot;
            }
            foreach (double x in new[] { 8.0, 21, 40, 75 })
            {
                var l = Thrown(x); var r = Thrown(-x);
                Assert.Less(l.Velocity0.X, 0); Assert.AreEqual(-l.Velocity0.X, r.Velocity0.X, 1e-12); Assert.AreEqual(l.Velocity0.Y, r.Velocity0.Y, 1e-12); Assert.AreEqual(l.Velocity0.Z, r.Velocity0.Z, 1e-12);
                Assert.AreEqual(l.Power, r.Power); Assert.AreEqual(-l.Angle, r.Angle, 1e-12);
                Assert.AreEqual(-l.Contacts[0].Point.X, r.Contacts[0].Point.X, 1e-9, "first contact is mirrored, pull " + x);
                Assert.AreEqual(l.Contacts[0].Point.Y, r.Contacts[0].Point.Y, 1e-9); Assert.AreEqual(l.Contacts[0].Surface, r.Contacts[0].Surface);
            }
        }

        [Test]
        public void ReleasingInsideTheDeadZoneCancelsWithoutUsingAShot()
        {
            var g = Begin(); g.Aim(-7, .3);
            foreach (double y in new[] { -25.0, 0, 4, PongGame.PullDeadZone - .01 })
            {
                Assert.IsTrue(g.DragStart()); Assert.IsTrue(g.Drag(40, y)); Assert.IsTrue(g.InDeadZone, "y=" + y);
                Assert.AreNotEqual(-7, g.Angle, "the pull moved the aim while held");
                Assert.IsFalse(g.DragRelease(), "a release inside the dead zone is a cancel, y=" + y);
                Assert.AreEqual(PongState.Ready, g.State); Assert.IsFalse(g.Dragging); Assert.IsFalse(g.InDeadZone);
                Assert.AreEqual(0, g.Attempts); Assert.AreEqual(0, g.ShotSerial); Assert.IsNull(g.Flight);
                Assert.AreEqual(-7, g.Angle, "previous aim restored"); Assert.AreEqual(.3, g.Power); Assert.AreEqual(0, g.PullX); Assert.AreEqual(0, g.PullY);
            }
            Assert.IsTrue(g.DragStart()); g.Drag(0, PongGame.PullDeadZone); Assert.IsFalse(g.InDeadZone);
            Assert.IsTrue(g.DragRelease(), "at the edge of the dead zone the release throws"); Assert.AreEqual(1, g.Attempts); Assert.AreEqual(PongState.Throwing, g.State);
        }

        [Test]
        public void DragCancelUsesNoShotAndRestoresThePreviousAim()
        {
            var g = Begin(); g.Aim(5, .62);
            Assert.IsFalse(g.DragCancel(), "nothing to cancel"); Assert.IsFalse(g.Drag(1, 1), "drag without drag-start is ignored"); Assert.IsFalse(g.DragRelease());
            Assert.IsTrue(g.DragStart()); Assert.IsFalse(g.DragStart(), "already pulling");
            Assert.IsTrue(g.Drag(25, 85)); Assert.Less(g.Angle, 0); Assert.AreEqual(1, g.Power); Assert.IsTrue(g.Dragging);
            Assert.IsTrue(g.DragCancel());
            Assert.AreEqual(5, g.Angle); Assert.AreEqual(.62, g.Power); Assert.AreEqual(0, g.Attempts); Assert.AreEqual(0, g.ShotSerial);
            Assert.AreEqual(PongState.Ready, g.State); Assert.IsFalse(g.Dragging); Assert.AreEqual(0, g.PullX); Assert.AreEqual(0, g.PullY);
            PongKit.Play(g, .5); Assert.AreEqual(PongState.Ready, g.State); Assert.IsNull(g.Flight); Assert.AreEqual(0, g.Attempts);
        }

        [Test]
        public void ReleasedPullThrowsWithExactlyTheAimThePullShowed()
        {
            var g = Begin(); g.DragStart(); g.Drag(-15, 60); double angle = g.Angle, power = g.Power; var shown = g.Preview();
            Assert.Greater(angle, 0); Assert.IsTrue(g.DragRelease()); Assert.AreEqual(1, g.Attempts);
            g.Step(g.Tuning.ThrowSeconds);
            Assert.AreEqual(angle, g.Flight.Angle, 1e-12); Assert.AreEqual(power, g.Flight.Power);
            PongKit.Settle(g);
            PongKit.AssertSame(PositionAtFirstContact(g.Tuning, angle, power, PongKit.AllUp), shown.Contact, 0, "the preview shown during the pull ends where the thrown ball first touches");
            Assert.AreEqual(shown.Seconds, g.LastShot.Contacts[0].Time, 1e-12);
        }

        [Test]
        public void InvalidInputCannotPoisonTheAim()
        {
            var g = Begin();
            Assert.IsFalse(g.Aim(double.NaN, 0)); Assert.IsFalse(g.Aim(0, double.PositiveInfinity)); Assert.AreEqual(0, g.Angle); Assert.AreEqual(.55, g.Power);
            Assert.IsTrue(g.Aim(100, 8)); Assert.AreEqual(22, g.Angle); Assert.AreEqual(1, g.Power);
            Assert.IsTrue(g.Aim(-100, -8)); Assert.AreEqual(-22, g.Angle); Assert.AreEqual(0, g.Power);
            g.DragStart(); Assert.IsFalse(g.Drag(double.NaN, 10)); Assert.IsFalse(g.Drag(10, double.NegativeInfinity));
            var p = g.Preview(); Assert.IsFalse(double.IsNaN(p.Distance)); Assert.IsFalse(double.IsNaN(p.Seconds));
            var f = PongPhysics.Launch(g.Tuning, double.NaN, double.NaN); Assert.AreEqual(0, f.Angle); Assert.AreEqual(0, f.Power); Assert.IsFalse(double.IsNaN(f.Velocity0.Length));
            Assert.AreEqual(22, PongPhysics.Launch(g.Tuning, 90, 3).Angle, 1e-12); Assert.AreEqual(1, PongPhysics.Launch(g.Tuning, 90, 3).Power);
        }

        // ------------------------------------------------------------------ 7. preview == live ball

        static PongVec PositionAtFirstContact(PongTuning t, double angle, double power, bool[] up)
        {
            var f = PongPhysics.Launch(t, angle, power);
            while (PongPhysics.Step(t, f, PongGame.Cups, up) && f.Contacts.Count == 0 && f.InsideCup < 0) { }
            return f.P;
        }

        [Test]
        public void PreviewPointsAreTheLiveBallsPositionsAndStopAtTheFirstContact()
        {
            var t = PongTuning.Standard(); var racks = new[] { PongKit.AllUp, new[] { true, true, true, false, false, false } };
            int checkedAims = 0, mouths = 0, tables = 0, cupHits = 0;
            foreach (var up in racks)
                for (int a = -22; a <= 22; a += 2)
                    for (int pi = 0; pi <= 40; pi++)
                    {
                        double power = pi / 40.0; string what = $"angle {a} power {power}";
                        var pv = PongPhysics.Predict(t, a, power, PongGame.Cups, up);
                        var f = PongPhysics.Launch(t, a, power);
                        PongKit.AssertSame(new PongVec(0, 0, t.ReleaseHeight), pv.Points[0], 0, what + " first point is the release point");
                        PongKit.AssertSame(f.Start, pv.Points[0], 0, what + " first point is the flight start");

                        // the live ball, stepped with the real step function until something first happens to it
                        int index = 1; bool alive = true;
                        while (alive)
                        {
                            alive = PongPhysics.Step(t, f, PongGame.Cups, up);
                            if (f.Contacts.Count > 0 || f.InsideCup >= 0 || !alive) break;
                            if (f.Steps % PongPhysics.PreviewStride == 0)
                            {
                                Assert.Less(index, pv.Points.Count - 1, what + ": the preview has a point for step " + f.Steps);
                                PongKit.AssertSame(f.P, pv.Points[index], 1e-12, what + " step " + f.Steps); index++;
                            }
                        }
                        Assert.AreEqual(pv.Points.Count - 1, index, what + ": no preview point after the first contact");
                        PongKit.AssertSame(f.P, pv.Points[pv.Points.Count - 1], 1e-12, what + " last point");
                        PongKit.AssertSame(f.P, pv.Contact, 1e-12, what + " contact");
                        Assert.AreEqual(f.Elapsed, pv.Seconds, 1e-12, what);
                        Assert.AreEqual(f.Steps * t.FixedStep, pv.Seconds, 1e-9, what);
                        Assert.Less((pv.Points.Count - 2) * PongPhysics.PreviewStride, f.Steps, what + ": every stride point lies before the contact step");
                        Assert.AreEqual((f.P - f.Start).Horizontal, pv.Distance, 1e-12, what + " distance");
                        if (f.Contacts.Count > 0)
                        {
                            Assert.AreEqual(f.Contacts[0].Surface, pv.Surface, what); Assert.AreEqual(f.Contacts[0].Cup, pv.Cup, what);
                            Assert.AreEqual(f.Contacts[0].Time, pv.Seconds, 1e-12, what + ": the preview ends when the first contact happens");
                            if (pv.Surface == PongSurface.Table) tables++; else if (pv.Cup >= 0) cupHits++;
                        }
                        else if (f.InsideCup >= 0)
                        {
                            Assert.AreEqual(PongSurface.CupMouth, pv.Surface, what); Assert.AreEqual(f.InsideCup, pv.Cup, what); Assert.AreEqual(f.InsideCup, pv.TargetCup, what);
                            Assert.LessOrEqual(f.P.Z, t.CupHeight, what); Assert.Greater(f.P.Z, t.CupHeight - .05, what + ": stopped at the mouth");
                            Assert.Less(PongKit.Rho(f.P, f.InsideCup), t.CupTopRadius, what);
                            mouths++;
                        }
                        else Assert.AreEqual(PongSurface.None, pv.Surface, what);
                        if (pv.Cup >= 0) Assert.IsTrue(up[pv.Cup], what + ": a cleared cup is never predicted");
                        checkedAims++;
                    }
            Assert.Greater(checkedAims, 1800); Assert.Greater(mouths, 10); Assert.Greater(tables, 100); Assert.Greater(cupHits, 10);
        }

        [Test]
        public void GamePreviewUsesTheCurrentAimAndTheCurrentRack()
        {
            var g = Begin(); PongKit.Clear(g, 5); PongKit.AimCup(g, 1);
            var mine = g.Preview(); var reference = PongPhysics.Predict(g.Tuning, g.Angle, g.Power, PongGame.Cups, g.CupsUp);
            Assert.AreEqual(reference.Points.Count, mine.Points.Count); Assert.AreEqual(reference.Surface, mine.Surface); Assert.AreEqual(reference.Cup, mine.Cup);
            for (int i = 0; i < mine.Points.Count; i++) PongKit.AssertSame(reference.Points[i], mine.Points[i], 0, "point " + i);
            Assert.AreEqual(PongSurface.CupMouth, mine.Surface); Assert.AreEqual(1, mine.TargetCup);
            var (a, p) = g.AimFor(5); g.Aim(a, p); var gone = g.Preview();
            Assert.AreEqual(PongSurface.Table, gone.Surface, "with the front cup cleared the path continues to the felt"); Assert.AreEqual(-1, gone.TargetCup);
        }

        [TestCase(0.0, .8049)]
        [TestCase(-9.0, .45)]
        [TestCase(14.0, .97)]
        [TestCase(0.0, .2)]
        public void LiveBallFlownByTheGameFollowsThePreviewedPath(double angle, double power)
        {
            var g = Begin(); g.Aim(angle, power); var pv = g.Preview();
            Assert.IsTrue(g.Throw()); g.Step(g.Tuning.ThrowSeconds);
            var ball = g.Flight; Assert.IsNotNull(ball); PongKit.AssertSame(pv.Points[0], ball.P, 0, "start");
            int compared = 0, lastSteps = 0;
            for (int n = 0; n < 20000 && g.State == PongState.Resolving && g.Flight != null && !g.Flight.Resolved; n++)
            {
                g.Step(g.Tuning.FixedStep * .5);    // half steps: the game advances the ball zero or one fixed step per call
                Assert.AreSame(ball, g.Flight); Assert.LessOrEqual(ball.Steps - lastSteps, 1); lastSteps = ball.Steps;
                int k = ball.Steps / PongPhysics.PreviewStride;
                if (ball.Steps % PongPhysics.PreviewStride == 0 && k >= 1 && k < pv.Points.Count - 1 && ball.Contacts.Count == 0 && ball.InsideCup < 0)
                { PongKit.AssertSame(pv.Points[k], ball.P, 1e-12, "step " + ball.Steps); compared++; }
                if (ball.Contacts.Count == 0 && ball.InsideCup < 0) Assert.LessOrEqual(ball.Elapsed, pv.Seconds + 1e-9, "nothing happens to the live ball later than the preview said");
            }
            Assert.Greater(compared, pv.Points.Count * 3 / 2, "every preview point was compared, on the step and on the half step");
            Assert.Greater(ball.Contacts.Count, 0);
            Assert.GreaterOrEqual(ball.Contacts[0].Time, pv.Seconds - 1e-9, "the live ball touches nothing before the preview's end");
        }

        [Test]
        public void BallStaysInHandUntilTheThrowingMotionEndsThenLeavesFromTheReleasePoint()
        {
            foreach (var (angle, power) in new[] { (0.0, .55), (-13.0, .2), (22.0, 1.0), (6.5, .7153) })
            {
                var g = Begin(); g.Aim(angle, power);
                Assert.AreEqual(0, g.ThrowProgress); Assert.IsTrue(g.Throw()); Assert.IsNull(g.Flight, "ball in hand");
                double t = 0, dt = g.Tuning.ThrowSeconds / 16;
                for (int i = 0; i < 15; i++)
                {
                    g.Step(dt); t += dt;
                    Assert.AreEqual(PongState.Throwing, g.State); Assert.IsNull(g.Flight, "still in hand at " + t); Assert.IsFalse(g.BallInPlay);
                    Assert.AreEqual(t / g.Tuning.ThrowSeconds, g.ThrowProgress, 1e-9); Assert.AreEqual(t, g.ThrowT, 1e-12);
                }
                g.Step(g.Tuning.ThrowSeconds - g.ThrowT);
                Assert.AreEqual(PongState.Resolving, g.State); Assert.IsNotNull(g.Flight); Assert.IsTrue(g.BallInPlay); Assert.AreEqual(1, g.ThrowProgress);
                Assert.AreEqual(g.Tuning.ThrowSeconds, g.Time, 1e-12);
                var launch = PongPhysics.Launch(g.Tuning, g.Angle, g.Power);
                Assert.AreEqual(0, g.Flight.Steps, "released, not yet moved");
                PongKit.AssertSame(g.ReleasePoint, g.Flight.P, 0, "live ball starts at the release point"); PongKit.AssertSame(g.ReleasePoint, g.Flight.Start, 0, "flight start");
                PongKit.AssertSame(launch.Velocity0, g.Flight.Velocity0, 0, "launch velocity"); PongKit.AssertSame(launch.Velocity0, g.Flight.V, 0, "live velocity at release");
                Assert.AreEqual(launch.Angle, g.Flight.Angle); Assert.AreEqual(launch.Power, g.Flight.Power); Assert.AreEqual(launch.Range, g.Flight.Range);
                PongKit.AssertSame(new PongVec(0, 0, g.Tuning.ReleaseHeight), g.ReleasePoint, 0, "release point");
                PongKit.AssertSame(g.ReleasePoint, g.Preview().Points[0], 0, "preview starts where the ball starts");
            }
        }

        [Test]
        public void BallIsReleasedOnTheSameInstantEvenWhenAFrameStraddlesTheRelease()
        {
            var g = Begin(); PongKit.AimCup(g, 1); g.Throw();
            g.Step(g.Tuning.ThrowSeconds - .001); Assert.IsNull(g.Flight);
            g.Step(.001 + 5 * g.Tuning.FixedStep + 1e-9);
            Assert.IsNotNull(g.Flight); Assert.AreEqual(5, g.Flight.Steps, "the rest of the frame is flown with the normal fixed steps");
            var f = PongPhysics.Launch(g.Tuning, g.Angle, g.Power); for (int i = 0; i < 5; i++) PongPhysics.Step(g.Tuning, f, PongGame.Cups, g.CupsUp);
            PongKit.AssertSame(f.P, g.Flight.P, 0, "position after five steps");
        }

        // ------------------------------------------------------------------ 8. distance

        [Test]
        public void FeetConvertsMetresWithOneDecimal()
        {
            Assert.AreEqual("8.0 ft", PongGame.Feet(8 / 3.28084));
            Assert.AreEqual("0.0 ft", PongGame.Feet(0)); Assert.AreEqual("3.3 ft", PongGame.Feet(1)); Assert.AreEqual("6.6 ft", PongGame.Feet(2));
            Assert.AreEqual("10.0 ft", PongGame.Feet(3.048)); Assert.AreEqual("8.2 ft", PongGame.Feet(2.5));
        }

        [Test]
        public void PreviewDistanceIsTheHorizontalDistanceFromReleaseToFirstContact()
        {
            var g = Begin();
            foreach (var (angle, power) in new[] { (0.0, 0.0), (0.0, .3), (10.0, .5), (-20.0, 1.0), (0.0, .52), (4.0, .8) })
            {
                g.Aim(angle, power); var pv = g.Preview(); var at = PositionAtFirstContact(g.Tuning, angle, power, g.CupsUp);
                double dx = at.X - g.ReleasePoint.X, dy = at.Y - g.ReleasePoint.Y;
                Assert.AreEqual(Math.Sqrt(dx * dx + dy * dy), pv.Distance, 1e-12, $"angle {angle} power {power}");
                PongKit.AssertSame(at, pv.Contact, 1e-12, "contact"); Assert.Greater(pv.Distance, .5);
            }
            g.Aim(0, .2); double near = g.Preview().Distance; g.Aim(0, .4); double far = g.Preview().Distance;
            Assert.Greater(far, near, "more power, longer shot");
        }

        [Test]
        public void DistanceOfAShotAimedAtACupIsTheCupsDistance()
        {
            var g = Begin();
            for (int i = 0; i < 6; i++)
            {
                PongKit.AimCup(g, i); var pv = g.Preview();
                double cup = (PongGame.Cups[i] - new PongVec(g.ReleasePoint.X, g.ReleasePoint.Y)).Horizontal;
                Assert.AreEqual(cup, pv.Distance, g.Tuning.BallRadius, "cup " + i);
                Assert.AreEqual(PongSurface.CupMouth, pv.Surface, "cup " + i); Assert.AreEqual(i, pv.Cup); Assert.AreEqual(i, pv.TargetCup);
                Assert.AreEqual(PongGame.Feet(cup), PongGame.Feet(pv.Distance), "cup " + i + " reads the same in feet");
            }
            PongKit.AimCup(g, 1); Assert.AreEqual("8.0 ft", PongGame.Feet(g.Preview().Distance), "the back-centre cup is eight feet away");
        }

        // ------------------------------------------------------------------ 16. state machine

        static List<PongState> StatesOf(PongGame g, Action act, double dt = 1 / 240.0)
        {
            var seen = new List<PongState> { g.State };
            void Note() { if (seen[seen.Count - 1] != g.State) seen.Add(g.State); }
            act(); Note();
            for (int n = 0; n < 5000 && (g.Busy || g.State == PongState.Aiming); n++) { g.Step(dt); Note(); }
            return seen;
        }

        [Test]
        public void ScoringThrowGoesReadyThrowingResolvingCelebrationReady()
        {
            var g = new PongGame(); Assert.AreEqual(PongState.Intro, g.State); g.Start(); PongKit.AimCup(g, 1);
            var seen = StatesOf(g, () => Assert.IsTrue(g.Throw()));
            CollectionAssert.AreEqual(new[] { PongState.Ready, PongState.Throwing, PongState.Resolving, PongState.Celebration, PongState.Ready }, seen);
            Assert.AreEqual(100, g.Score); Assert.IsNull(g.Flight); Assert.IsNotNull(g.LastShot); Assert.IsTrue(g.CanAct);
        }

        [Test]
        public void ScoringPullGoesReadyAimingThrowingResolvingCelebrationReady()
        {
            var g = Begin(); var states = new List<PongState> { g.State };
            void Note() { if (states[states.Count - 1] != g.State) states.Add(g.State); }
            // find, on the real pull mapping, a straight pull that drops the ball into a cup
            double pull = -1;
            for (double y = PongGame.PullDeadZone; y <= PongGame.PullBack && pull < 0; y += .25)
            {
                var probe = Begin(); probe.DragStart(); probe.Drag(0, y);
                if (PongPhysics.Simulate(probe.Tuning, probe.Angle, probe.Power, PongGame.Cups, probe.CupsUp).Hit && probe.Preview().Surface == PongSurface.CupMouth) pull = y;
            }
            Assert.Greater(pull, 0, "some straight pull sinks a cup");
            Assert.IsTrue(g.DragStart()); Note(); g.Step(.05); Note(); Assert.IsTrue(g.Drag(0, pull)); g.Step(.05); Note();
            Assert.IsTrue(g.DragRelease()); Note();
            for (int n = 0; n < 5000 && g.Busy; n++) { g.Step(1 / 240.0); Note(); }
            CollectionAssert.AreEqual(new[] { PongState.Ready, PongState.Aiming, PongState.Throwing, PongState.Resolving, PongState.Celebration, PongState.Ready }, states);
            Assert.AreEqual(100, g.Score); Assert.AreEqual(1, g.Attempts);
        }

        [Test]
        public void MissGoesReadyThrowingResolvingReadyWithoutCelebration()
        {
            var g = Begin(); g.Aim(22, 0);
            var seen = StatesOf(g, () => Assert.IsTrue(g.Throw()));
            CollectionAssert.AreEqual(new[] { PongState.Ready, PongState.Throwing, PongState.Resolving, PongState.Ready }, seen);
        }

        [Test]
        public void StateTimingsFollowTheTuning()
        {
            var g = Begin(); PongKit.AimCup(g, 1); g.Throw(); double dt = 1 / 480.0;
            var reference = PongPhysics.Simulate(g.Tuning, g.Angle, g.Power, PongGame.Cups, g.CupsUp);
            double throwing = 0, resolving = 0, celebrating = 0;
            for (int n = 0; n < 20000 && g.Busy; n++)
            {
                var s = g.State; g.Step(dt);
                if (s == PongState.Throwing) throwing += dt; else if (s == PongState.Resolving) resolving += dt; else celebrating += dt;
            }
            Assert.AreEqual(g.Tuning.ThrowSeconds, throwing, 2 * dt); Assert.AreEqual(reference.Elapsed, resolving, 3 * dt); Assert.AreEqual(g.Tuning.CelebrationSeconds, celebrating, 2 * dt);
            Assert.AreEqual(g.Tuning.ThrowSeconds + reference.Elapsed + g.Tuning.CelebrationSeconds, g.Time, 3 * dt, "the clock runs through the whole throw");
        }

        [Test]
        public void BuzzerDuringCelebrationLeadsToResults()
        {
            var g = Begin(); PongKit.BurnTo(g, 1.6); PongKit.AimCup(g, 1); Assert.IsTrue(g.Throw());
            bool celebratingAtBuzzer = false; var seen = new List<PongState> { g.State };
            for (int n = 0; n < 5000 && g.State != PongState.Results; n++)
            {
                g.Step(1 / 240.0);
                if (seen[seen.Count - 1] != g.State) seen.Add(g.State);
                if (g.Remaining <= 0 && g.State == PongState.Celebration) { celebratingAtBuzzer = true; Assert.AreEqual(100, g.Score); }
            }
            Assert.IsTrue(celebratingAtBuzzer, "the clock ran out during the celebration");
            CollectionAssert.AreEqual(new[] { PongState.Throwing, PongState.Resolving, PongState.Celebration, PongState.Results }, seen);
            Assert.AreEqual(100, g.Score); Assert.AreEqual(1, g.Attempts); Assert.AreEqual(0, g.Remaining); Assert.IsNull(g.Flight);
            Assert.IsFalse(g.Throw()); Assert.IsFalse(g.DragStart());
        }

        [Test]
        public void BuzzerDuringReadyLeadsToResults()
        {
            var g = Begin(); PongKit.Clear(g, 5); PongKit.BurnTo(g, .02);
            Assert.AreEqual(PongState.Ready, g.State); Assert.IsTrue(g.CanAct);
            g.Step(.05);
            Assert.AreEqual(PongState.Results, g.State); Assert.AreEqual(PongPhase.Done, g.Phase); Assert.AreEqual(0, g.Remaining);
            Assert.AreEqual(100, g.Score); Assert.AreEqual(1, g.Attempts); Assert.IsFalse(g.CanAct); Assert.IsFalse(g.Throw()); Assert.IsFalse(g.Aim(0, 0));
            Assert.AreEqual(90000, g.Round.Ms, 60, "an unfinished rack is timed to the buzzer");
        }

        // ------------------------------------------------------------------ 14. replay

        [Test]
        public void ANewGameAfterAFinishedOneStartsClean()
        {
            var cupsBefore = PongGame.Cups.Select(c => (c.X, c.Y, c.Z)).ToArray();
            var first = PongKit.FinishedRound(6, 1); Assert.AreEqual(600, first.Score);
            var baseline = PongKit.Begin(); for (int i = 5; i >= 0; i--) PongKit.Clear(baseline, i);
            var half = PongKit.FinishedRound(2, 8);
            foreach (var done in new[] { first, half })
            {
                var g = new PongGame();
                Assert.IsTrue(g.CupsUp.All(c => c)); Assert.AreEqual(6, g.CupsLeft); Assert.AreEqual(0, g.CupsCleared);
                Assert.AreEqual(0, g.Score); Assert.AreEqual(0, g.Attempts); Assert.AreEqual(0, g.ShotSerial);
                Assert.AreEqual(90, g.Remaining); Assert.AreEqual(0, g.Time); Assert.AreEqual(0, g.CompletionMs);
                Assert.IsNull(g.Flight); Assert.IsNull(g.LastShot); Assert.AreEqual(PongState.Intro, g.State);
                Assert.IsFalse(g.Recorded); Assert.IsFalse(g.NewBest); Assert.AreEqual(PongOutcome.None, g.LastOutcome); Assert.AreEqual(PongFeedback.None, g.Feedback);
                Assert.AreEqual(0, g.BouncesScored); Assert.AreEqual(0, g.CleanScored); Assert.AreEqual(0, g.PullX); Assert.AreEqual(0, g.PullY); Assert.IsFalse(g.Busy);
                Assert.AreEqual(PongState.Results, done.State, "the finished game is left as it was");
                Assert.IsTrue(g.Start());
                for (int i = 5; i >= 0; i--) PongKit.Clear(g, i);
                Assert.AreEqual(600, g.Score); Assert.AreEqual(6, g.Attempts); Assert.AreEqual(baseline.CompletionMs, g.CompletionMs, "the replay plays exactly like a first game");
            }
            CollectionAssert.AreEqual(cupsBefore, PongGame.Cups.Select(c => (c.X, c.Y, c.Z)).ToArray(), "the shared rack layout is never modified");
        }

        // ------------------------------------------------------------------ 15. difficulty

        [Test]
        public void ProHasTheSamePhysicsAndCupsAndOnlyLessAssistance()
        {
            var s = PongTuning.Standard(); var p = PongTuning.Pro();
            Assert.AreEqual(1, s.PreviewFraction); Assert.IsTrue(s.HighlightTarget);
            Assert.Less(p.PreviewFraction, 1); Assert.Greater(p.PreviewFraction, 0); Assert.IsFalse(p.HighlightTarget);
            Assert.AreNotEqual(s.Name, p.Name);

            Assert.AreEqual(s.CupTopRadius, p.CupTopRadius); Assert.AreEqual(s.CupBottomRadius, p.CupBottomRadius); Assert.AreEqual(s.CupHeight, p.CupHeight); Assert.AreEqual(s.BallRadius, p.BallRadius);
            Assert.AreEqual(s.TableHalfWidth, p.TableHalfWidth); Assert.AreEqual(s.TableNear, p.TableNear); Assert.AreEqual(s.TableFar, p.TableFar); Assert.AreEqual(s.RailHeight, p.RailHeight);
            Assert.AreEqual(s.ReleaseHeight, p.ReleaseHeight); Assert.AreEqual(s.MaxAngle, p.MaxAngle); Assert.AreEqual(s.MinRange, p.MinRange); Assert.AreEqual(s.RangeSpan, p.RangeSpan); Assert.AreEqual(s.LoftDegrees, p.LoftDegrees);
            Assert.AreEqual(s.Gravity, p.Gravity); Assert.AreEqual(s.FixedStep, p.FixedStep);
            Assert.AreEqual(s.TableRestitution, p.TableRestitution); Assert.AreEqual(s.TableFriction, p.TableFriction); Assert.AreEqual(s.RollFriction, p.RollFriction); Assert.AreEqual(s.RestSpeed, p.RestSpeed);
            Assert.AreEqual(s.CupRestitution, p.CupRestitution); Assert.AreEqual(s.CupFriction, p.CupFriction); Assert.AreEqual(s.RailRestitution, p.RailRestitution);
            Assert.AreEqual(s.ScoreDepth, p.ScoreDepth); Assert.AreEqual(s.SettleAfterContact, p.SettleAfterContact); Assert.AreEqual(s.MaxFlightSeconds, p.MaxFlightSeconds);
            Assert.AreEqual(s.Shots, p.Shots); Assert.AreEqual(s.Seconds, p.Seconds); Assert.AreEqual(s.ThrowSeconds, p.ThrowSeconds); Assert.AreEqual(s.PerfectOffset, p.PerfectOffset);

            for (int a = -22; a <= 22; a += 2)
                for (int i = 0; i <= 50; i++)
                {
                    var x = PongPhysics.Simulate(s, a, i / 50.0, PongGame.Cups, PongKit.AllUp); var y = PongPhysics.Simulate(p, a, i / 50.0, PongGame.Cups, PongKit.AllUp);
                    string what = $"angle {a} power {i / 50.0}";
                    Assert.AreEqual(x.Steps, y.Steps, what); Assert.AreEqual(x.End, y.End, what); Assert.AreEqual(x.Cup, y.Cup, what); Assert.AreEqual(x.Contacts.Count, y.Contacts.Count, what);
                    PongKit.AssertSame(x.P, y.P, 0, what); PongKit.AssertSame(x.Velocity0, y.Velocity0, 0, what);
                    var px = PongPhysics.Predict(s, a, i / 50.0, PongGame.Cups, PongKit.AllUp); var py = PongPhysics.Predict(p, a, i / 50.0, PongGame.Cups, PongKit.AllUp);
                    Assert.AreEqual(px.Points.Count, py.Points.Count, what + ": the prediction itself is the same, only less of it is drawn"); Assert.AreEqual(px.Distance, py.Distance, what);
                }
        }

        [Test]
        public void ProRoundPlaysByTheSameRules()
        {
            var g = Begin(PongTuning.Pro()); Assert.AreEqual(10, g.Shots); Assert.AreEqual(90, g.Seconds);
            for (int i = 0; i < 6; i++) PongKit.Clear(g, i);
            Assert.AreEqual(PongState.Results, g.State); Assert.AreEqual(600, g.Score);
            var std = Begin(); for (int i = 0; i < 6; i++) PongKit.Clear(std, i);
            Assert.AreEqual(std.CompletionMs, g.CompletionMs);
        }
    }

    /// <summary>Red Door Beer Pong ball physics: cup detection, bounce shots, feedback, tunnelling.</summary>
    public class PongPhysicsTests
    {
        static PongGame Begin(PongTuning t = null) => PongKit.Begin(t);

        // ------------------------------------------------------------------ 9. cup detection

        [Test]
        public void ABallAimedAtACupsCentreScoresThatCupForEachOfTheSix()
        {
            var t = PongTuning.Standard();
            for (int i = 0; i < 6; i++)
            {
                var g = Begin(); var (a, p) = g.AimFor(i);
                var f = PongPhysics.Simulate(t, a, p, PongGame.Cups, PongKit.AllUp);
                Assert.AreEqual(PongEnd.Scored, f.End, "cup " + i); Assert.AreEqual(i, f.Cup); Assert.AreEqual(i, f.InsideCup); Assert.IsTrue(f.CleanEntry);
                Assert.Less(f.EntryOffset, t.BallRadius * .5, "through the middle of cup " + i);
                Assert.IsTrue(f.Contacts.All(c => c.Cup == i && c.Surface == PongSurface.CupInside), "touches nothing but the inside of cup " + i);

                PongKit.AimCup(g, i); Assert.IsTrue(g.Throw()); int hitFrames = 0;
                for (int n = 0; n < 5000 && g.Busy; n++)
                {
                    int before = g.Score; g.Step(PongKit.Frame);
                    if (g.Score != before) { hitFrames++; Assert.AreEqual(before + 100, g.Score); Assert.AreEqual(PongFeedback.Hit, g.Feedback); Assert.AreEqual(PongState.Celebration, g.State); }
                }
                Assert.AreEqual(1, hitFrames, "cup " + i + " scores once"); Assert.AreEqual(100, g.Score); Assert.AreEqual(1, g.Attempts);
                for (int c = 0; c < 6; c++) Assert.AreEqual(c != i, g.CupsUp[c], "only cup " + i + " goes down");
                Assert.AreEqual("CUP DOWN! 1 of 6 cleared.", g.Message);
            }
        }

        [TestCase(1)]
        [TestCase(5)]
        [TestCase(0)]
        public void RimContactAloneCannotScore(int cup)
        {
            var t = PongTuning.Standard(); var (angle, ideal) = PongPhysics.AimFor(t, PongGame.Cups[cup]);
            var rimOuts = new List<double>(); int rimOnly = 0;
            for (int i = -200; i <= 200; i++)
            {
                double power = ideal + i * .0005; var f = PongPhysics.Simulate(t, angle, power, PongGame.Cups, PongKit.AllUp);
                if (!f.TouchedCup || f.Hit) continue;
                Assert.AreEqual(-1, f.Cup, "power " + power);
                rimOuts.Add(power); if (f.TouchedRim && f.InsideCup < 0) rimOnly++;
            }
            Assert.Greater(rimOuts.Count, 20, "shots a little off the ideal power clip the cup and stay out");
            Assert.Greater(rimOnly, 5, "some of them touched a rim and never got inside");
            foreach (double power in rimOuts.Where((_, n) => n % 6 == 0))
            {
                var g = Begin(); PongKit.Shoot(g, angle, power);
                Assert.AreEqual(0, g.Score, "power " + power); Assert.AreEqual(6, g.CupsLeft); Assert.AreEqual(1, g.Attempts);
                Assert.AreEqual(PongOutcome.RimOut, g.LastOutcome, "power " + power); StringAssert.Contains("RIM OUT", g.Message);
                Assert.IsTrue(g.LastShot.TouchedCup); Assert.IsFalse(g.LastShot.Hit); Assert.AreEqual(0, g.CleanScored); Assert.AreEqual(0, g.BouncesScored);
            }
        }

        [Test]
        public void EveryScoredBallCameDownThroughTheOpeningAndSankInsideTheCup()
        {
            var t = PongTuning.Standard(); int scored = 0; var perCup = new int[6];
            foreach (var tr in PongKit.Sweep())
            {
                var f = tr.F;
                if (!f.Hit) { Assert.AreEqual(-1, f.Cup, PongKit.Describe(tr)); continue; }
                scored++; perCup[f.Cup]++; string what = PongKit.Describe(tr);
                Assert.AreEqual(f.Cup, f.InsideCup, what + ": scored only while inside that cup");
                Assert.GreaterOrEqual(f.EntryOffset, 0, what); Assert.Less(f.EntryOffset, t.CupTopRadius, what + ": entered inside the rim circle");
                Assert.Less(f.P.Z, t.CupHeight, what + ": below the rim"); Assert.LessOrEqual(f.P.Z, t.CupHeight * (1 - t.ScoreDepth) + 1e-12, what + ": sunk to the scoring depth");
                Assert.GreaterOrEqual(f.P.Z, 0, what + ": above the felt");
                Assert.Less(PongKit.Rho(f.P, f.Cup), t.CupRadiusAt(f.P.Z), what + ": inside the cup wall at that height");
                Assert.AreEqual(f.Cup, tr.LastCrossingCup, what + ": the last time the centre came down through the rim plane it was inside this cup's opening");
                Assert.Less(tr.LastCrossingRho, t.CupTopRadius, what);
                Assert.IsFalse(tr.InsideWithoutEntry, what);
            }
            Assert.Greater(scored, 500, "the sweep contains plenty of scoring shots"); Assert.IsTrue(perCup.All(n => n > 20), "every cup is scored in the sweep: " + string.Join(",", perCup));
        }

        [Test]
        public void ABallThatCrossesTheRimPlaneOutsideEveryOpeningNeverScores()
        {
            int outside = 0, neverCrossed = 0;
            foreach (var tr in PongKit.Sweep())
            {
                if (tr.LastCrossingCup == -1) { outside++; Assert.IsFalse(tr.F.Hit, PongKit.Describe(tr)); Assert.AreEqual(-1, tr.F.Cup); }
                if (tr.LastCrossingCup == -2) { neverCrossed++; Assert.IsFalse(tr.F.Hit, PongKit.Describe(tr)); }
            }
            Assert.Greater(outside, 5000, "most of the sweep comes down outside the cups"); Assert.Less(neverCrossed, 20, "nearly every ball comes back down through the rim plane (a few are still dancing on the rims when the shot is called; they never score)");
        }

        [Test]
        public void NoOversizedTriggerScoringShotsAreAThinSliceOfTheAimRange()
        {
            var t = PongTuning.Standard(); var sweep = PongKit.Sweep();
            // Clean drops (nothing touched before the mouth): the centre is inside the opening, and the open arc was
            // aimed within one cup radius of that cup's centre. A bigger invisible trigger would break both.
            int clean = 0;
            foreach (var tr in sweep.Where(x => x.F.Hit && x.F.CleanEntry))
            {
                clean++; var f = tr.F; double a = f.Angle * Math.PI / 180;
                var aimPoint = new PongVec(Math.Sin(a) * f.Range, Math.Cos(a) * f.Range);
                Assert.Less((aimPoint - PongGame.Cups[f.Cup]).Horizontal, t.CupTopRadius + .01, PongKit.Describe(tr) + ": the arc was aimed into the opening");
            }
            Assert.Greater(clean, 100);
            double share = sweep.Count(x => x.F.Hit) / (double)sweep.Count;
            Assert.Less(share, .12, "scoring shots are a small share of all aims"); Assert.Greater(share, .01);
            // nothing scores from an aim that cannot reach the rack at all
            Assert.IsFalse(sweep.Any(x => x.F.Hit && Math.Abs(x.Angle) > 12 && !x.F.TouchedTable && !x.F.TouchedCup), "a clean score needs an angle that points at the rack");
        }

        [Test]
        public void HittingACupFromTheSideDoesNotScore()
        {
            var t = PongTuning.Standard(); int sideHits = 0;
            // Standard arc, a little short of the front cup: the ball comes down onto the outside of its wall.
            for (int i = 0; i <= 400; i++)
            {
                double power = .44 + i * .0003; var tr = PongKit.Fly(t, 0, power, PongKit.AllUp); var f = tr.F;
                if (f.Contacts.Count == 0 || f.Contacts[0].Surface != PongSurface.CupOutside) continue;
                sideHits++; var c = f.Contacts[0];
                Assert.AreEqual(5, c.Cup, "the front cup is the one in the way"); Assert.Less(c.Point.Z, t.CupHeight, "struck below the rim"); Assert.Less(c.Point.Y, PongGame.Cups[5].Y, "struck on the near side");
                Assert.AreNotEqual(5, f.Cup, "power " + power + ": the cup hit from the side is not cleared");
                if (f.Hit) Assert.AreEqual(f.Cup, tr.LastCrossingCup, "power " + power + ": a ricochet may only score by dropping through another opening");
                Assert.IsFalse(tr.InsideWithoutEntry, "power " + power);
            }
            Assert.Greater(sideHits, 50);

            var g = Begin(); PongKit.Shoot(g, 0, .53);
            Assert.AreEqual(PongSurface.CupOutside, g.LastShot.Contacts[0].Surface); Assert.AreEqual(0, g.Score); Assert.AreEqual(PongOutcome.RimOut, g.LastOutcome); Assert.AreEqual(1, g.Attempts);
        }

        [Test]
        public void ALowHardShotIntoACupWallDoesNotScore()
        {
            var flat = new PongTuning { LoftDegrees = 12, RangeSpan = 8 }; int wallHits = 0;
            for (int a = -4; a <= 4; a++)
                for (int i = 0; i <= 500; i++)
                {
                    var tr = PongKit.Fly(flat, a * .75, i / 500.0, PongKit.AllUp); var f = tr.F;
                    var first = f.Contacts.FirstOrDefault(c => c.Cup >= 0);
                    if (f.Contacts.Count == 0 || f.Contacts[0].Cup < 0 || f.Contacts[0].Surface != PongSurface.CupOutside) continue;
                    wallHits++; string what = PongKit.Describe(tr);
                    Assert.Less(first.Point.Z, flat.CupHeight, what + ": struck below the rim");
                    Assert.AreNotEqual(first.Cup, f.Cup, what + ": the struck cup is not cleared");
                    if (f.Hit) Assert.AreEqual(f.Cup, tr.LastCrossingCup, what);
                    Assert.IsFalse(tr.InsideWithoutEntry, what);
                }
            Assert.Greater(wallHits, 100, "the flat launch drives plenty of balls into cup walls");
        }

        [Test]
        public void TheCupIsSolidABallNeverSitsInsideTheWallsWithoutHavingEntered()
        {
            int touched = 0;
            foreach (var tr in PongKit.Sweep())
            {
                Assert.IsFalse(tr.InsideWithoutEntry, PongKit.Describe(tr) + " at step " + tr.InsideWithoutEntryStep);
                if (tr.F.TouchedCup) touched++;
            }
            Assert.Greater(touched, 2000);
        }

        // ------------------------------------------------------------------ 10. bounce shots

        static List<(double power, PongFlight f)> BounceShots()
        {
            var t = PongTuning.Standard(); var found = new List<(double, PongFlight)>();
            for (int i = 0; i <= 900; i++)
            {
                double power = i * .0005; var f = PongPhysics.Simulate(t, 0, power, PongGame.Cups, PongKit.AllUp);
                if (f.Hit && f.Contacts.Count > 0 && f.Contacts[0].Surface == PongSurface.Table) found.Add((power, f));
            }
            return found;
        }

        [Test]
        public void ABounceShotScoresExactlyOneCupOnceAndIsReportedAsABounceShot()
        {
            var t = PongTuning.Standard(); var shots = BounceShots();
            Assert.Greater(shots.Count, 20, "low-power straight throws that bounce in exist");
            var pure = shots.Where(s => s.f.Contacts.TakeWhile(c => c.Surface != PongSurface.CupInside).All(c => c.Surface == PongSurface.Table)).ToList();
            Assert.Greater(pure.Count, 5, "some go felt, then straight into the cup");
            foreach (var (power, f) in shots)
            {
                Assert.GreaterOrEqual(f.Cup, 0); Assert.AreEqual(f.Cup, f.InsideCup, "power " + power); Assert.IsFalse(f.CleanEntry, "a bounce is not a clean entry");
                Assert.Less(f.Contacts[0].Point.Y, PongGame.Cups[5].Y - t.CupTopRadius, "bounced on the felt in front of the rack");
                Assert.AreEqual(0, f.Contacts[0].Point.Z); Assert.Less(f.Contacts[0].Time, f.Elapsed);
            }
            foreach (var (power, f) in pure.Take(4).Concat(shots.Where((_, n) => n % 9 == 0)))
            {
                var g = Begin(); g.Aim(0, power); Assert.IsTrue(g.Throw()); int scoreChanges = 0;
                for (int n = 0; n < 5000 && g.Busy; n++) { int before = g.Score; g.Step(PongKit.Frame); if (g.Score != before) scoreChanges++; }
                Assert.AreEqual(1, scoreChanges, "power " + power + ": scores once"); Assert.AreEqual(100, g.Score); Assert.AreEqual(5, g.CupsLeft, "exactly one cup");
                Assert.IsFalse(g.CupsUp[f.Cup]); Assert.AreEqual(1, g.Attempts);
                Assert.AreEqual(PongOutcome.BounceShot, g.LastOutcome, "power " + power); Assert.AreEqual(1, g.BouncesScored); Assert.AreEqual(0, g.CleanScored);
                Assert.AreEqual(PongSurface.Table, g.LastShot.Contacts[0].Surface); Assert.AreEqual(f.Cup, g.LastShot.Cup); Assert.AreEqual(f.Steps, g.LastShot.Steps);
                Assert.AreEqual(PongSurface.Table, PongPhysics.Predict(t, 0, power, PongGame.Cups, PongKit.AllUp).Surface, "the preview stops at the bounce");
            }
        }

        [Test]
        public void TableBounceLosesEnergy()
        {
            var t = PongTuning.Standard(); var f = PongPhysics.Launch(t, 0, .135); int bounces = 0; double lastUp = double.PositiveInfinity;
            double apex = f.P.Z, apexAfter = 0;
            while (true)
            {
                var before = f.V; int n = f.Contacts.Count;
                bool alive = PongPhysics.Step(t, f, PongGame.Cups, PongKit.NoneUp);
                if (bounces == 0) apex = Math.Max(apex, f.P.Z); else if (bounces == 1) apexAfter = Math.Max(apexAfter, f.P.Z);
                if (f.Contacts.Count > n && f.Contacts[n].Surface == PongSurface.Table)
                {
                    var c = f.Contacts[n]; bounces++;
                    Assert.Less(before.Z, 0, "came down onto the felt"); Assert.Greater(f.V.Z, 0, "bounces back up");
                    Assert.Less(f.V.Length, before.Length, "slower after the bounce"); Assert.Less(f.V.Horizontal, before.Horizontal, "the felt takes forward speed too");
                    Assert.AreEqual(t.TableRestitution * c.Speed, f.V.Z, 1e-12, "vertical speed is scaled by the restitution");
                    Assert.AreEqual((1 - t.TableFriction) * before.Horizontal, f.V.Horizontal, 1e-12);
                    Assert.Less(f.V.Z, lastUp, "each bounce is lower than the one before"); lastUp = f.V.Z;
                    Assert.AreEqual(t.BallRadius, f.P.Z, 1e-12, "the ball rests on the felt, not in it");
                }
                if (!alive) break;
            }
            Assert.GreaterOrEqual(bounces, 2);
            Assert.Less(apexAfter, apex * .8, "the rebound is clearly lower than the throw");
            double g = t.Gravity, drop = 2 * g * (apex - t.BallRadius), rise = 2 * g * (apexAfter - t.BallRadius);
            Assert.AreEqual(t.TableRestitution, Math.Sqrt(rise / drop), .02, "rebound height matches the restitution");
        }

        [Test]
        public void TableRestitutionIsTunableAndZeroMeansNoBounce()
        {
            double Rebound(double restitution, out int tableContacts)
            {
                var t = new PongTuning { TableRestitution = restitution }; var f = PongPhysics.Launch(t, 0, .1); double top = 0; bool landed = false;
                while (PongPhysics.Step(t, f, PongGame.Cups, PongKit.NoneUp))
                {
                    if (f.Contacts.Count > 0) { landed = true; top = Math.Max(top, f.P.Z); Assert.LessOrEqual(f.P.Z, 5); }
                }
                Assert.IsTrue(landed); tableContacts = f.Contacts.Count(c => c.Surface == PongSurface.Table);
                return top;
            }
            double dead = Rebound(0, out int deadContacts), soft = Rebound(.4, out _), standard = Rebound(.78, out int liveContacts), lively = Rebound(.9, out _);
            Assert.AreEqual(new PongTuning().BallRadius, dead, 1e-9, "with no restitution the ball stays on the felt");
            Assert.AreEqual(1, deadContacts, "it lands once and rolls"); Assert.Greater(liveContacts, 1);
            Assert.Greater(soft, dead + .02); Assert.Greater(standard, soft + .05); Assert.Greater(lively, standard + .05);

            var flat = new PongTuning { TableRestitution = 0 }; var roll = PongPhysics.Launch(flat, 0, .1); bool down = false;
            while (PongPhysics.Step(flat, roll, PongGame.Cups, PongKit.NoneUp))
                if (roll.Contacts.Count > 0) { down = true; Assert.LessOrEqual(roll.V.Z, 0, "never moves upward after landing"); }
            Assert.IsTrue(down);
        }

        // ------------------------------------------------------------------ 11. feedback

        [Test]
        public void CentredCleanEntryIsAPerfectArc()
        {
            for (int i = 0; i < 6; i++)
            {
                var g = Begin(); PongKit.Clear(g, i);
                Assert.AreEqual(PongOutcome.PerfectArc, g.LastOutcome, "cup " + i); Assert.IsTrue(g.LastShot.CleanEntry); Assert.LessOrEqual(g.LastShot.EntryOffset, g.Tuning.PerfectOffset);
                Assert.AreEqual(1, g.CleanScored); Assert.AreEqual(0, g.BouncesScored);
            }
        }

        [Test]
        public void CleanButOffCentreEntryIsAGreatShot()
        {
            var t = PongTuning.Standard();
            var great = PongKit.Sweep().Where(x => x.F.Hit && !x.F.TouchedTable && !PongKit.CupTouchBeforeScoring(x.F) && x.F.CleanEntry && x.F.EntryOffset > t.PerfectOffset).ToList();
            var perfect = PongKit.Sweep().Where(x => x.F.Hit && !x.F.TouchedTable && !PongKit.CupTouchBeforeScoring(x.F) && x.F.CleanEntry && x.F.EntryOffset <= t.PerfectOffset).ToList();
            Assert.Greater(great.Count, 20, "clean off-centre drops exist"); Assert.Greater(perfect.Count, 20);
            foreach (var tr in great.Where((_, n) => n % (great.Count / 12 + 1) == 0))
            {
                var g = Begin(); PongKit.Shoot(g, tr.Angle, tr.Power);
                Assert.AreEqual(100, g.Score, PongKit.Describe(tr)); Assert.AreEqual(PongOutcome.GreatShot, g.LastOutcome, PongKit.Describe(tr));
                Assert.Greater(g.LastShot.EntryOffset, t.PerfectOffset); Assert.Less(g.LastShot.EntryOffset, t.CupTopRadius); Assert.IsFalse(g.LastShot.TouchedRim); Assert.AreEqual(1, g.CleanScored);
            }
            foreach (var tr in perfect.Where((_, n) => n % (perfect.Count / 12 + 1) == 0))
            {
                var g = Begin(); PongKit.Shoot(g, tr.Angle, tr.Power);
                Assert.AreEqual(PongOutcome.PerfectArc, g.LastOutcome, PongKit.Describe(tr)); Assert.LessOrEqual(g.LastShot.EntryOffset, t.PerfectOffset);
            }
        }

        [Test]
        public void RimThenInIsARimIn()
        {
            var rimIns = PongKit.Sweep().Where(x => x.F.Hit && !x.F.TouchedTable && x.F.TouchedRim).ToList();
            if (rimIns.Count == 0) Assert.Ignore("The fine sweep (0.5 degrees x 0.4% power) found no shot that touches a rim and then drops in, so RimIn could not be exercised.");
            foreach (var tr in rimIns.Where((_, n) => n % (rimIns.Count / 15 + 1) == 0))
            {
                var g = Begin(); PongKit.Shoot(g, tr.Angle, tr.Power);
                Assert.AreEqual(100, g.Score, PongKit.Describe(tr)); Assert.AreEqual(5, g.CupsLeft);
                Assert.AreEqual(PongOutcome.RimIn, g.LastOutcome, PongKit.Describe(tr));
                Assert.IsTrue(g.LastShot.TouchedRim); Assert.AreEqual(0, g.CleanScored, "a rim-in is not a clean shot"); Assert.AreEqual(0, g.BouncesScored);
            }
        }

        [Test]
        public void EveryResolvedShotGetsAnOutcomeThatMatchesWhatTheBallDid()
        {
            var t = PongTuning.Standard(); var counts = new Dictionary<PongOutcome, int>();
            foreach (var tr in PongKit.Sweep().Where((_, n) => n % 23 == 0))
            {
                var g = Begin(); g.Aim(tr.Angle, tr.Power); g.Throw(); PongKit.Settle(g); var f = g.LastShot; var o = g.LastOutcome; string what = PongKit.Describe(tr) + " -> " + o;
                counts[o] = counts.TryGetValue(o, out int c) ? c + 1 : 1;
                Assert.AreEqual(tr.F.End, f.End, what); Assert.AreEqual(tr.F.Steps, f.Steps, what);
                bool good = o == PongOutcome.PerfectArc || o == PongOutcome.GreatShot || o == PongOutcome.RimIn || o == PongOutcome.BounceShot;
                Assert.AreEqual(f.Hit, good, what); Assert.AreEqual(f.Hit ? 100 : 0, g.Score, what); Assert.AreNotEqual(PongOutcome.None, o, what);
                if (o == PongOutcome.BounceShot) Assert.IsTrue(f.TouchedTable, what);
                if (o == PongOutcome.RimIn) Assert.IsTrue(!f.TouchedTable && PongKit.CupTouchBeforeScoring(f), what);
                if (o == PongOutcome.PerfectArc) Assert.IsTrue(f.CleanEntry && f.EntryOffset <= t.PerfectOffset && !f.TouchedRim && !f.TouchedTable, what);
                if (o == PongOutcome.GreatShot) Assert.IsTrue(!f.TouchedRim && !f.TouchedTable && (f.EntryOffset > t.PerfectOffset || !f.CleanEntry), what);
                if (o == PongOutcome.RimOut) Assert.IsTrue(f.TouchedCup && !f.Hit, what);
                if (o == PongOutcome.Short || o == PongOutcome.Long || o == PongOutcome.WideLeft || o == PongOutcome.WideRight) Assert.IsFalse(f.TouchedCup, what);
                var at = f.Contacts.Count > 0 ? f.Contacts[0].Point : f.P;     // where it first came down
                if (o == PongOutcome.WideLeft) Assert.Less(at.X, -t.CupTopRadius, what);
                if (o == PongOutcome.WideRight) Assert.Greater(at.X, t.CupTopRadius, what);
                if (o == PongOutcome.Short) Assert.Less(at.Y, PongGame.RackBack, what);
                if (o == PongOutcome.Long) Assert.Greater(at.Y, PongGame.Cups[5].Y, what);
            }
            foreach (PongOutcome o in Enum.GetValues(typeof(PongOutcome)))
                if (o != PongOutcome.None) Assert.IsTrue(counts.ContainsKey(o), "the sweep produced " + o + " (" + string.Join(", ", counts.Select(k => k.Key + "=" + k.Value)) + ")");
        }

        [Test]
        public void MissesSayShortLongWideLeftOrWideRight()
        {
            PongGame Missed(double angle, double power)
            {
                var g = Begin(); PongKit.Shoot(g, angle, power);
                Assert.AreEqual(0, g.Score, $"angle {angle} power {power}"); Assert.AreEqual(1, g.Attempts); Assert.IsFalse(g.LastShot.TouchedCup, "a plain miss touches no cup");
                return g;
            }
            double front = PongGame.Cups[5].Y, back = PongGame.RackBack, r = PongTuning.Standard().CupTopRadius;

            foreach (double power in new[] { 0, .1, .3, .4 })
            {
                var g = Missed(power < .2 ? 22 : 0, power);
                Assert.AreEqual(PongOutcome.Short, g.LastOutcome, "power " + power); StringAssert.Contains("SHORT", g.Message);
                Assert.Less(g.LastShot.Contacts[0].Point.Y, front - r, "landed in front of the rack");
            }
            foreach (double power in new[] { .93, 1.0 })
            {
                var g = Missed(0, power);
                Assert.AreEqual(PongOutcome.Long, g.LastOutcome, "power " + power); StringAssert.Contains("LONG", g.Message);
                Assert.Greater(g.LastShot.Contacts[0].Point.Y, back + r, "landed behind the rack");
            }
            foreach (double power in new[] { .65, .8 })
            {
                var left = Missed(-15, power);
                Assert.AreEqual(PongOutcome.WideLeft, left.LastOutcome, "power " + power); StringAssert.Contains("WIDE LEFT", left.Message);
                Assert.Less(left.LastShot.Contacts[0].Point.X, -PongGame.CupSpacing - r, "landed left of the whole rack");
                var right = Missed(15, power);
                Assert.AreEqual(PongOutcome.WideRight, right.LastOutcome, "power " + power); StringAssert.Contains("WIDE RIGHT", right.Message);
                Assert.Greater(right.LastShot.Contacts[0].Point.X, PongGame.CupSpacing + r, "landed right of the whole rack");
            }
        }

        // ------------------------------------------------------------------ 12. no tunnelling

        // Flatter and faster launches than the game ever makes; walls are struck at up to 6.6, 9.4 and 16.8 m/s
        // (the standard throw leaves the hand at under 6 m/s). The last case moves 3.5 cm per fixed step, just
        // under one ball radius.
        [TestCase(12.0, .46, 8.0, 1000, TestName = "FastFlatBallsCannotTunnelThroughACup_Loft12")]
        [TestCase(3.0, .46, 8.0, 1000, TestName = "FastFlatBallsCannotTunnelThroughACup_Loft3")]
        [TestCase(1.0, .30, 8.0, 2000, TestName = "FastFlatBallsCannotTunnelThroughACup_Loft1LowRelease")]
        public void FastFlatBallsCannotTunnelThroughACup(double loft, double release, double rangeSpan, int need)
        {
            var fast = new PongTuning { LoftDegrees = loft, ReleaseHeight = release, RangeSpan = rangeSpan }; var slow = PongTuning.Standard(); double vmax = 0;
            Assert.Greater(PongPhysics.Launch(fast, 0, 1).Velocity0.Length, 2 * PongPhysics.Launch(slow, 0, 1).Velocity0.Length, "much faster than a normal throw");
            Assert.Less(PongPhysics.Launch(fast, 0, 1).Velocity0.Z / PongPhysics.Launch(fast, 0, 1).Velocity0.Y, .25, "much flatter");
            int intoWall = 0, stopped = 0;
            for (int a = -12; a <= 12; a++)
                for (int i = 0; i <= 1000; i++)
                {
                    double angle = a * .5, power = i / 1000.0;
                    // Where would the ball go if the cups were not there? Find the first step at which its centre is
                    // within the solid outline of a cup, below the rim: a wall is in the way.
                    var free = PongPhysics.Launch(fast, angle, power); int wallStep = -1, wallCup = -1; bool viaOpening = false; double prevZ = free.P.Z;
                    while (PongPhysics.Step(fast, free, PongGame.Cups, PongKit.NoneUp) && free.Contacts.Count == 0 && wallStep < 0)
                    {
                        for (int c = 0; c < 6 && wallStep < 0; c++)
                        {
                            double rho = PongKit.Rho(free.P, c);
                            if (prevZ > fast.CupHeight && free.P.Z <= fast.CupHeight && rho < fast.CupTopRadius) viaOpening = true;
                            if (free.P.Z > 0 && free.P.Z < fast.CupHeight && rho < fast.CupRadiusAt(free.P.Z)) { wallStep = free.Steps; wallCup = c; }
                        }
                        prevZ = free.P.Z;
                    }
                    var tr = PongKit.Fly(fast, angle, power, PongKit.AllUp); var f = tr.F; string what = PongKit.Describe(tr);
                    Assert.IsFalse(tr.InsideWithoutEntry, what + ": inside a cup without coming through the opening (step " + tr.InsideWithoutEntryStep + ")");
                    if (f.Hit)
                    {
                        Assert.AreEqual(f.Cup, tr.LastCrossingCup, what + ": scored without coming down through the opening");
                        Assert.AreEqual(f.Cup, f.InsideCup, what); Assert.Less(PongKit.Rho(f.P, f.Cup), fast.CupRadiusAt(f.P.Z), what);
                    }
                    if (wallStep < 0 || viaOpening) continue;
                    intoWall++;
                    // With the cups standing, the ball must have been stopped by a cup no later than that step.
                    var hit = f.Contacts.FirstOrDefault(c => c.Cup >= 0);
                    Assert.IsTrue(f.Contacts.Any(c => c.Cup >= 0), what + ": flew through cup " + wallCup + " with no contact");
                    Assert.LessOrEqual(hit.Time, (wallStep + 1) * fast.FixedStep + 1e-9, what + ": the wall of cup " + wallCup + " was noticed too late");
                    Assert.AreNotEqual(PongSurface.CupInside, hit.Surface, what + ": the first thing a wall-bound ball meets is the outside or the rim");
                    vmax = Math.Max(vmax, hit.Speed);
                    if (hit.Surface == PongSurface.CupOutside) { stopped++; Assert.AreNotEqual(hit.Cup, f.Cup, what + ": the cup struck on the wall is not cleared"); }
                }
            Assert.Greater(vmax, PongPhysics.Launch(slow, 0, 1).Velocity0.Length, "walls were struck harder than a full-power standard throw even leaves the hand");
            Assert.Greater(intoWall, need, "the sweep fires plenty of balls straight at cup walls"); Assert.Greater(stopped, need / 2);
        }

        [Test]
        public void ShippedTuningsNeverMoveTheBallMoreThanHalfARadiusPerStep()
        {
            foreach (var t in new[] { PongTuning.Standard(), PongTuning.Pro() })
            {
                double fastest = 0;
                for (int i = 0; i <= 100; i++)
                {   // fastest the ball can ever be: launch speed plus the fall from the top of its arc to the felt
                    var f = PongPhysics.Launch(t, 0, i / 100.0); double v0 = f.Velocity0.Length;
                    fastest = Math.Max(fastest, Math.Sqrt(v0 * v0 + 2 * t.Gravity * t.ReleaseHeight));
                }
                Assert.Less(fastest * t.FixedStep, t.BallRadius * .5, t.Name + ": per-step travel stays far below the ball radius, so a wall cannot be skipped");
                foreach (var tr in PongKit.Sweep().Where((_, n) => n % 97 == 0)) Assert.LessOrEqual(tr.F.Velocity0.Length, fastest);
            }
        }

        [Test]
        public void AFastBallFiredStraightAtTheFrontCupNeverComesOutTheOtherSideUntouched()
        {
            var fast = new PongTuning { LoftDegrees = 12, RangeSpan = 8 }; int aimedAtWall = 0; var front = PongGame.Cups[5];
            var onlyFront = new[] { false, false, false, false, false, true };
            for (int i = 0; i <= 2000; i++)
            {
                double power = i / 2000.0; var f = PongPhysics.Launch(fast, 0, power); bool passed = false, wasBelowRimInFront = false;
                while (PongPhysics.Step(fast, f, PongGame.Cups, onlyFront))
                {
                    if (f.Contacts.Count > 0) break;
                    if (f.P.Y > front.Y - fast.CupTopRadius - fast.BallRadius && f.P.Y < front.Y - fast.CupBottomRadius && f.P.Z < fast.CupHeight - .02 && f.P.Z > fast.BallRadius) wasBelowRimInFront = true;
                    if (wasBelowRimInFront && f.P.Y > front.Y + fast.CupTopRadius + fast.BallRadius) { passed = true; break; }
                }
                if (wasBelowRimInFront && f.Contacts.Count > 0 && f.Contacts[0].Cup < 0) continue;     // landed on the felt just in front of the cup first
                if (wasBelowRimInFront) aimedAtWall++;
                Assert.IsFalse(passed, $"power {power}: the ball was below the rim in front of the cup and came out behind it without any contact");
                if (wasBelowRimInFront)
                {
                    Assert.Greater(f.Contacts.Count, 0, "power " + power); Assert.AreEqual(5, f.Contacts[0].Cup, "power " + power);
                    Assert.Less(f.P.Y, front.Y, "power " + power + ": stopped on the near side"); Assert.Less(f.V.Y, f.Velocity0.Y, "power " + power + ": the wall took its speed");
                }
            }
            Assert.Greater(aimedAtWall, 50);
        }
    }

    /// <summary>Beer pong results, ranking and stored records.</summary>
    public class PongRecordsTests
    {
        static PongRound R(int cups, int shots, int ms) => new PongRound { Cups = cups, Shots = shots, Ms = ms };

        [Test]
        public void BetterRanksCupsFirstThenFewerShotsThenFasterTime()
        {
            Assert.IsTrue(PongRound.Better(R(5, 10, 90000), R(4, 4, 9000)), "more cups beats everything");
            Assert.IsFalse(PongRound.Better(R(4, 4, 9000), R(5, 10, 90000)));
            Assert.IsTrue(PongRound.Better(R(6, 6, 80000), R(6, 8, 20000)), "same cups: fewer shots beats a faster time");
            Assert.IsFalse(PongRound.Better(R(6, 8, 20000), R(6, 6, 80000)));
            Assert.IsTrue(PongRound.Better(R(6, 6, 20000), R(6, 6, 20001)), "same cups and shots: faster wins");
            Assert.IsFalse(PongRound.Better(R(6, 6, 20001), R(6, 6, 20000)));
            Assert.IsFalse(PongRound.Better(R(6, 6, 20000), R(6, 6, 20000)), "an equal round is not better");
            Assert.IsTrue(PongRound.Better(R(1, 10, 90000), default), "anything beats no record");
            Assert.IsFalse(PongRound.Better(default, R(1, 10, 90000)));
            Assert.IsTrue(PongRound.Better(R(3, 5, 30000), R(3, 0, 0)), "a known round replaces a best with unknown shots");
            Assert.IsTrue(PongRound.Better(R(3, 5, 30000), R(3, 5, 0)), "a known time replaces an unknown one");

            var ordered = new[] { R(6, 6, 12000), R(6, 6, 15000), R(6, 7, 9000), R(6, 10, 60000), R(5, 5, 8000), R(5, 10, 90000), R(1, 1, 90000) };
            for (int i = 0; i < ordered.Length; i++)
                for (int j = 0; j < ordered.Length; j++) Assert.AreEqual(i < j, PongRound.Better(ordered[i], ordered[j]), $"round {i} against round {j}");
        }

        [Test]
        public void AccuracyIsCupsOverShots()
        {
            Assert.AreEqual(1.0, R(6, 6, 1).Accuracy); Assert.AreEqual(.75, R(6, 8, 1).Accuracy); Assert.AreEqual(.3, R(3, 10, 1).Accuracy, 1e-12); Assert.AreEqual(0, R(0, 0, 0).Accuracy); Assert.AreEqual(0, R(0, 10, 1).Accuracy);
            Assert.IsTrue(R(6, 6, 1).Cleared); Assert.IsFalse(R(5, 10, 1).Cleared);

            var g = PongKit.Begin(); Assert.AreEqual(0, g.Round.Accuracy);
            PongKit.Miss(g); PongKit.Clear(g, 0); PongKit.Miss(g); PongKit.Clear(g, 1);
            Assert.AreEqual(2, g.Round.Cups); Assert.AreEqual(4, g.Round.Shots); Assert.AreEqual(.5, g.Round.Accuracy);
            var done = PongKit.FinishedRound(6, 2); Assert.AreEqual(.75, done.Round.Accuracy); Assert.IsTrue(done.Round.Cleared);
        }

        [Test]
        public void CompletionTimeIsStampedWhenTheSixthCupGoesDown()
        {
            var g = PongKit.Begin(); PongKit.Play(g, 3.3);
            for (int i = 0; i < 5; i++) { PongKit.Clear(g, i); Assert.AreEqual(0, g.CompletionMs, "not complete after " + (i + 1) + " cups"); }
            Assert.AreEqual((int)Math.Round(g.Time * 1000), g.Round.Ms, "an unfinished round is timed by the running clock");
            PongKit.AimCup(g, 5); g.Throw(); int stamped = -1;
            for (int n = 0; n < 5000 && g.Busy; n++)
            {
                g.Step(PongKit.Frame);
                if (g.CupsLeft == 0 && stamped < 0) { stamped = (int)Math.Round(g.Time * 1000); Assert.AreEqual(PongState.Celebration, g.State); }
                Assert.AreEqual(g.CupsLeft == 0 ? stamped : 0, g.CompletionMs, "set at the moment the last cup goes down, and only then");
            }
            Assert.AreEqual(PongState.Results, g.State); Assert.Greater(stamped, 3300 + 6 * 1000);
            Assert.AreEqual(stamped, g.CompletionMs); Assert.AreEqual(g.CompletionMs, g.Round.Ms, "the round time is the completion time");
            Assert.Greater((int)Math.Round(g.Time * 1000), g.CompletionMs + 900, "the celebration after the last cup is not counted");
            Assert.AreEqual(6, g.Round.Cups); Assert.AreEqual(6, g.Round.Shots);
        }

        [Test]
        public void AFinishedRoundIsRecordedExactlyOnce()
        {
            var rec = new QuestRecords();
            var playing = PongKit.Begin(); PongKit.Clear(playing, 0);
            Assert.IsFalse(rec.Record((PongGame)null)); Assert.IsFalse(rec.Record(new PongGame()), "a game that never started is not recorded");
            Assert.IsFalse(rec.Record(playing), "an unfinished round is not recorded"); Assert.IsFalse(playing.Recorded);
            Assert.AreEqual(0, rec.PongBest().Cups);

            var g = PongKit.FinishedRound(6, 0);
            Assert.IsTrue(rec.Record(g)); Assert.IsTrue(g.Recorded); Assert.IsTrue(g.NewBest);
            var r = rec.Get("pong"); Assert.AreEqual(1, r.Played); Assert.AreEqual(600, r.Best); Assert.AreEqual(6, r.BestShots); Assert.AreEqual(g.CompletionMs, r.BestMs); Assert.AreEqual(PongGame.RulesId, r.Rules);
            Assert.IsFalse(rec.Record(g), "second call changes nothing"); Assert.IsFalse(rec.Record(g));
            Assert.AreEqual(1, rec.Get("pong").Played); Assert.AreEqual(600, rec.Get("pong").Best); Assert.AreEqual(6, rec.Get("pong").BestShots);
            Assert.IsTrue(g.NewBest, "the flag is not disturbed by the refused second call");
            var best = rec.PongBest(); Assert.AreEqual(6, best.Cups); Assert.AreEqual(6, best.Shots); Assert.AreEqual(g.CompletionMs, best.Ms);
        }

        [Test]
        public void SixCupsInSixShotsBeatsSixCupsInEightShots()
        {
            var rec = new QuestRecords();
            var eight = PongKit.FinishedRound(6, 2); Assert.IsTrue(rec.Record(eight)); Assert.IsTrue(eight.NewBest);
            Assert.AreEqual(600, rec.Get("pong").Best); Assert.AreEqual(8, rec.Get("pong").BestShots); Assert.AreEqual(eight.CompletionMs, rec.Get("pong").BestMs);

            // slower on the clock, but fewer shots: shots rank above time
            var six = PongKit.FinishedRound(6, 0, 20); Assert.Greater(six.CompletionMs, eight.CompletionMs);
            Assert.IsTrue(rec.Record(six)); Assert.IsTrue(six.NewBest);
            Assert.AreEqual(600, rec.Get("pong").Best); Assert.AreEqual(6, rec.Get("pong").BestShots); Assert.AreEqual(six.CompletionMs, rec.Get("pong").BestMs);

            var worse = PongKit.FinishedRound(6, 2); Assert.IsTrue(rec.Record(worse), "the round is still counted"); Assert.IsFalse(worse.NewBest);
            Assert.AreEqual(6, rec.Get("pong").BestShots, "a worse round does not overwrite"); Assert.AreEqual(six.CompletionMs, rec.Get("pong").BestMs);
            Assert.AreEqual(3, rec.Get("pong").Played);
        }

        [Test]
        public void SameCupsAndShotsFasterTimeWins()
        {
            var rec = new QuestRecords();
            var slow = PongKit.FinishedRound(6, 0, 9); Assert.IsTrue(rec.Record(slow)); Assert.IsTrue(slow.NewBest);
            var fast = PongKit.FinishedRound(6, 0); Assert.Less(fast.CompletionMs, slow.CompletionMs - 8000);
            Assert.IsTrue(rec.Record(fast)); Assert.IsTrue(fast.NewBest); Assert.AreEqual(fast.CompletionMs, rec.Get("pong").BestMs); Assert.AreEqual(6, rec.Get("pong").BestShots);
            var slowAgain = PongKit.FinishedRound(6, 0, 9); Assert.IsTrue(rec.Record(slowAgain)); Assert.IsFalse(slowAgain.NewBest);
            Assert.AreEqual(fast.CompletionMs, rec.Get("pong").BestMs, "a slower round does not overwrite");
            var equal = PongKit.FinishedRound(6, 0); Assert.AreEqual(fast.CompletionMs, equal.CompletionMs, "identical play, identical time");
            Assert.IsTrue(rec.Record(equal)); Assert.IsFalse(equal.NewBest, "equalling the best is not a new best");
            Assert.AreEqual(4, rec.Get("pong").Played);
        }

        [Test]
        public void MoreCupsBeatsFewerShotsAndAWorseRoundNeverOverwrites()
        {
            var rec = new QuestRecords();
            var one = PongKit.FinishedRound(1, 0); Assert.AreEqual(1, one.Round.Shots);
            Assert.IsTrue(rec.Record(one)); Assert.IsTrue(one.NewBest); Assert.AreEqual(100, rec.Get("pong").Best); Assert.AreEqual(1, rec.Get("pong").BestShots);
            Assert.AreEqual(90000, rec.Get("pong").BestMs, 1100, "an unfinished rack is timed to the end of the round");

            var two = PongKit.FinishedRound(2, 8); Assert.AreEqual(PongState.Results, two.State); Assert.AreEqual(10, two.Round.Shots);
            Assert.IsTrue(rec.Record(two)); Assert.IsTrue(two.NewBest, "two cups in ten shots beats one cup in one shot");
            Assert.AreEqual(200, rec.Get("pong").Best); Assert.AreEqual(10, rec.Get("pong").BestShots); Assert.AreEqual(two.Round.Ms, rec.Get("pong").BestMs);

            var oneAgain = PongKit.FinishedRound(1, 0); Assert.IsTrue(rec.Record(oneAgain)); Assert.IsFalse(oneAgain.NewBest);
            Assert.AreEqual(200, rec.Get("pong").Best); Assert.AreEqual(10, rec.Get("pong").BestShots);

            var nothing = PongKit.FinishedRound(0, 10); Assert.IsTrue(rec.Record(nothing)); Assert.IsFalse(nothing.NewBest);
            Assert.AreEqual(200, rec.Get("pong").Best); Assert.AreEqual(4, rec.Get("pong").Played);

            var empty = new QuestRecords(); var zero = PongKit.FinishedRound(0, 10);
            Assert.IsTrue(empty.Record(zero)); Assert.IsFalse(zero.NewBest, "a round with no cups is never a best");
            Assert.AreEqual(0, empty.Get("pong").Best); Assert.AreEqual(0, empty.Get("pong").BestShots); Assert.AreEqual(0, empty.Get("pong").BestMs); Assert.AreEqual(1, empty.Get("pong").Played);
        }

        [Test]
        public void RestoreKeepsTheBestRoundForMatchingRules()
        {
            var rec = new QuestRecords(); var g = PongKit.FinishedRound(6, 1); rec.Record(g);
            var again = QuestRecords.Restore(rec); var r = again.Get("pong");
            Assert.AreEqual(600, r.Best); Assert.AreEqual(7, r.BestShots); Assert.AreEqual(g.CompletionMs, r.BestMs); Assert.AreEqual(1, r.Played); Assert.AreEqual(PongGame.RulesId, r.Rules);
            var best = again.PongBest(); Assert.AreEqual(6, best.Cups); Assert.AreEqual(7, best.Shots); Assert.AreEqual(g.CompletionMs, best.Ms);

            // the restored best is still the bar to beat
            var worse = PongKit.FinishedRound(6, 2); Assert.IsTrue(again.Record(worse)); Assert.IsFalse(worse.NewBest);
            var better = PongKit.FinishedRound(6, 0); Assert.IsTrue(again.Record(better)); Assert.IsTrue(better.NewBest); Assert.AreEqual(6, again.Get("pong").BestShots); Assert.AreEqual(3, again.Get("pong").Played);
        }

        [Test]
        public void RestoreResetsTheBestRoundWhenTheStoredRulesDiffer()
        {
            foreach (string rules in new[] { "arc-v1", null, "", "physics-v1" })
            {
                var old = new QuestRecords();
                old.Records.Add(new QuestRecord { Id = "pong", Best = 600, Played = 12, Rules = rules, BestShots = 6, BestMs = 14000 });
                var r = QuestRecords.Restore(old).Get("pong");
                Assert.AreEqual(0, r.Best, "best from rules '" + rules + "' does not carry over"); Assert.AreEqual(0, r.BestShots); Assert.AreEqual(0, r.BestMs);
                Assert.AreEqual(12, r.Played, "play count is kept"); Assert.AreEqual(PongGame.RulesId, r.Rules);
                Assert.AreEqual(0, QuestRecords.Restore(old).PongBest().Cups);

                var restored = QuestRecords.Restore(old); var g = PongKit.FinishedRound(1, 0);
                Assert.IsTrue(restored.Record(g)); Assert.IsTrue(g.NewBest, "any scoring round is a new best after a rules reset"); Assert.AreEqual(13, restored.Get("pong").Played);
            }
            var same = new QuestRecords();
            same.Records.Add(new QuestRecord { Id = "pong", Best = 600, Played = 12, Rules = PongGame.RulesId, BestShots = 6, BestMs = 14000 });
            var kept = QuestRecords.Restore(same).Get("pong");
            Assert.AreEqual(600, kept.Best); Assert.AreEqual(6, kept.BestShots); Assert.AreEqual(14000, kept.BestMs); Assert.AreEqual(12, kept.Played);
            Assert.AreEqual(PongGame.RulesId, SideQuests.Get("pong").Rules, "the quest list names the current rules");
        }

        [Test]
        public void RecordsCountEachFinishedRoundOnceAndSanitiseLoadedValues()
        {
            var rec = QuestRecords.Restore(null);
            Assert.AreEqual(SideQuests.All.Length, rec.Records.Count); Assert.IsNotNull(rec.Get("pong")); Assert.AreEqual(0, rec.Get("pong").Best); Assert.AreEqual(0, rec.Get("pong").Played);
            var g = PongKit.Begin(); Assert.IsFalse(rec.Record(g), "an unfinished round is not recorded");
            PongKit.Clear(g, 0); PongKit.RunOutTheClock(g);
            Assert.AreEqual(PongPhase.Done, g.Phase);
            Assert.IsTrue(rec.Record(g)); Assert.IsFalse(rec.Record(g), "recorded once");
            Assert.AreEqual(1, rec.Get("pong").Played); Assert.AreEqual(100, rec.Get("pong").Best); Assert.AreEqual(1, rec.Get("pong").BestShots);

            var tampered = new QuestRecords();
            tampered.Records.Add(new QuestRecord { Id = "pong", Best = 9999, Played = 3, Rules = PongGame.RulesId, BestShots = 2, BestMs = 500 });
            tampered.Records.Add(new QuestRecord { Id = "hide", Best = 200, Played = -4 });
            tampered.Records.Add(new QuestRecord { Id = "baseball", Best = 500, Played = 1, Rules = "old-runs" });
            tampered.Records.Add(new QuestRecord { Id = "no-such-game", Best = 5, Played = 5 });
            var clean = QuestRecords.Restore(tampered);
            Assert.AreEqual(SideQuests.All.Length, clean.Records.Count, "unknown games are dropped, missing ones added");
            Assert.AreEqual(0, clean.Get("pong").Best, "an impossible best is reset"); Assert.AreEqual(3, clean.Get("pong").Played);
            Assert.AreEqual(0, clean.Get("pong").BestShots, "tie-breaks go with the best they belonged to"); Assert.AreEqual(0, clean.Get("pong").BestMs);
            Assert.AreEqual(200, clean.Get("hide").Best); Assert.AreEqual(0, clean.Get("hide").Played);
            Assert.AreEqual(0, clean.Get("baseball").Best, "bests from older rules do not carry over");

            var negative = new QuestRecords();
            negative.Records.Add(new QuestRecord { Id = "pong", Best = 300, Played = 2, Rules = PongGame.RulesId, BestShots = -3, BestMs = -1 });
            var fixedUp = QuestRecords.Restore(negative).Get("pong");
            Assert.AreEqual(0, fixedUp.Best, "a best whose shots and time could not have happened is dropped"); Assert.AreEqual(0, fixedUp.BestShots); Assert.AreEqual(0, fixedUp.BestMs); Assert.AreEqual(2, fixedUp.Played);

            // Hand-edited saves: fewer shots than cups, too many shots, or an impossible clock never become an unbeatable best.
            foreach (var (shots, ms) in new[] { (1, 50), (5, 30000), (11, 30000), (6, 50), (6, 2000), (6, 200000), (0, 0) })
            {
                var forged = new QuestRecords();
                forged.Records.Add(new QuestRecord { Id = "pong", Best = 600, Played = 1, Rules = PongGame.RulesId, BestShots = shots, BestMs = ms });
                var got = QuestRecords.Restore(forged).Get("pong");
                Assert.AreEqual(0, got.Best, $"shots {shots}, ms {ms}"); Assert.AreEqual(0, got.BestShots); Assert.AreEqual(0, got.BestMs);
            }
            var honest = new QuestRecords();
            honest.Records.Add(new QuestRecord { Id = "pong", Best = 600, Played = 4, Rules = PongGame.RulesId, BestShots = 7, BestMs = 16180 });
            var kept = QuestRecords.Restore(honest).Get("pong");
            Assert.AreEqual(600, kept.Best); Assert.AreEqual(7, kept.BestShots); Assert.AreEqual(16180, kept.BestMs);
        }
    }
}
