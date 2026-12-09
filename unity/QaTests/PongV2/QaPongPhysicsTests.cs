using System;
using System.Collections.Generic;
using System.Linq;
using Bootman.Domain;
using NUnit.Framework;

namespace Bootman.QaTests
{
    /// <summary>Independent checks of Red Door Beer Pong "physics-v2" against Chris's verification list.</summary>
    public class QaPongPhysicsTests
    {
        static readonly PongTuning T = PongTuning.Standard();
        static bool[] AllUp() => Enumerable.Repeat(true, 6).ToArray();
        static PongGame Ready() { var g = new PongGame(); Assert.IsTrue(g.Start()); return g; }
        static void Wait(PongGame g, double seconds) { double end = g.Time + seconds; while (g.Time + 1e-9 < end) g.Step(Math.Min(.5, end - g.Time)); }
        static void Play(PongGame g, double dt = .02) { for (int i = 0; i < 2000 && g.Busy; i++) g.Step(dt); }
        static IEnumerable<(double a, double p)> Grid(double da = 2, double dp = .02)
        { for (double a = -22; a <= 22; a += da) for (double p = 0; p <= 1.0001; p += dp) yield return (a, p); }

        // ---- shot model ----

        [Test]
        public void PullBackPowerAndSidewaysAimAreConsistentAndClamped()
        {
            double last = -1;
            for (double y = PongGame.PullDeadZone; y <= PongGame.PullBack; y += 4)
            { var g = Ready(); g.DragStart(); g.Drag(0, y); Assert.GreaterOrEqual(g.Power, last); Assert.AreEqual(0, g.Angle, 1e-12); last = g.Power; }
            var full = Ready(); full.DragStart(); full.Drag(0, PongGame.PullBack); Assert.AreEqual(1, full.Power, 1e-12);
            var l = Ready(); l.DragStart(); l.Drag(-30, 50); var r = Ready(); r.DragStart(); r.Drag(30, 50);
            Assert.AreEqual(-l.Angle, r.Angle, 1e-12); Assert.AreNotEqual(0, l.Angle);
            var far = Ready(); far.DragStart(); far.Drag(1e6, 1e6); Assert.AreEqual(T.MaxAngle, Math.Abs(far.Angle), 1e-9); Assert.AreEqual(1, far.Power, 1e-12);
            var bad = Ready(); bad.DragStart(); Assert.IsFalse(bad.Drag(double.NaN, 40)); Assert.IsFalse(bad.Drag(10, double.PositiveInfinity));
        }

        [Test]
        public void PreviewIsTheSameSimulationAsTheRealBallForAnyFrameRate()
        {
            foreach (var dt in new[] { 1 / 30.0, 1 / 60.0, .0137, 1 / 144.0, .3 })
                foreach (var (a, p) in Grid(11, .25))
                {
                    var g = Ready(); g.Aim(a, p);
                    var preview = g.Preview(); var reference = PongPhysics.Simulate(T, a, p, PongGame.Cups, AllUp());
                    Assert.IsTrue(g.Throw()); Play(g, dt);
                    var live = g.LastShot;
                    Assert.AreEqual(reference.End, live.End, $"dt={dt} a={a} p={p}"); Assert.AreEqual(reference.Cup, live.Cup);
                    Assert.AreEqual(reference.Steps, live.Steps); Assert.AreEqual(reference.P.X, live.P.X, 1e-12); Assert.AreEqual(reference.P.Y, live.P.Y, 1e-12);
                    Assert.AreEqual(live.Start.X, preview.Points[0].X, 1e-12); Assert.AreEqual(live.Start.Z, preview.Points[0].Z, 1e-12);
                    Assert.AreEqual(g.ReleasePoint.Z, live.Start.Z, 1e-12, "preview, animation release and physics share the release point");
                    if (live.Contacts.Count > 0)
                        Assert.AreEqual(live.Contacts[0].Time, preview.Seconds, 1.5 * T.FixedStep, "preview stops at the first real contact");
                }
        }

        [Test]
        public void DistanceIsHorizontalFeetFromReleaseToFirstContact()
        {
            foreach (var (a, p) in Grid(11, .25))
            {
                var pv = PongPhysics.Predict(T, a, p, PongGame.Cups, AllUp());
                Assert.AreEqual(Math.Sqrt(pv.Contact.X * pv.Contact.X + pv.Contact.Y * pv.Contact.Y), pv.Distance, 1e-9);
                Assert.That(PongGame.Feet(pv.Distance), Does.EndWith(" ft"));
            }
        }

        [Test]
        public void NoStepEverLeavesTheBallInsideACupWallOrThroughTheTable()
        {
            int flights = 0, cupTouches = 0;
            foreach (var (a, p) in Grid(1, .01))
            {
                var f = PongPhysics.Launch(T, a, p); var up = AllUp(); flights++;
                while (PongPhysics.Step(T, f, PongGame.Cups, up))
                {
                    if (T.OverTable(f.P.X, f.P.Y)) Assert.GreaterOrEqual(f.P.Z, T.BallRadius - 1e-9, "ball sank into the felt");
                    for (int i = 0; i < 6; i++)
                    {
                        double dx = f.P.X - PongGame.Cups[i].X, dy = f.P.Y - PongGame.Cups[i].Y, rho = Math.Sqrt(dx * dx + dy * dy);
                        if (f.P.Z < 0 || f.P.Z > T.CupHeight) continue;
                        double wall = T.CupRadiusAt(f.P.Z);
                        if (f.InsideCup == i) Assert.Less(rho, wall + 1e-6, "ball inside a cup crossed its wall");
                        else Assert.IsFalse(rho < wall - T.BallRadius * .5, $"tunnelled into cup {i} through its side (a={a}, p={p})");
                    }
                }
                cupTouches += f.TouchedCup ? 1 : 0;
            }
            TestContext.WriteLine($"{flights} flights, {cupTouches} touched a cup");
        }

        // ---- scoring ----

        [Test]
        public void EveryScoreEnteredThroughTheOpeningAndSankBelowTheRim()
        {
            int scored = 0, rimOnlyMisses = 0, rimIns = 0, bounces = 0;
            foreach (var (a, p) in Grid(.5, .005))
            {
                var f = PongPhysics.Launch(T, a, p); var up = AllUp(); bool enteredFromTop = false; double prevZ = f.P.Z;
                while (PongPhysics.Step(T, f, PongGame.Cups, up))
                {
                    for (int i = 0; i < 6; i++)
                    {
                        double dx = f.P.X - PongGame.Cups[i].X, dy = f.P.Y - PongGame.Cups[i].Y;
                        if (prevZ > T.CupHeight && f.P.Z <= T.CupHeight && Math.Sqrt(dx * dx + dy * dy) < T.CupTopRadius) enteredFromTop = true;
                    }
                    prevZ = f.P.Z;
                }
                if (f.Hit)
                {
                    scored++;
                    Assert.IsTrue(enteredFromTop, $"scored without coming down through an opening (a={a}, p={p})");
                    Assert.LessOrEqual(f.P.Z, T.CupHeight * (1 - T.ScoreDepth) + 1e-9);
                    var c = PongGame.Cups[f.Cup]; double rho = Math.Sqrt((f.P.X - c.X) * (f.P.X - c.X) + (f.P.Y - c.Y) * (f.P.Y - c.Y));
                    Assert.Less(rho, T.CupRadiusAt(f.P.Z), "finished inside the cup");
                    if (f.TouchedRim) rimIns++; if (f.TouchedTable) bounces++;
                }
                else if (f.TouchedRim && !f.TouchedTable) rimOnlyMisses++;
            }
            Assert.Greater(scored, 0); Assert.Greater(rimOnlyMisses, 0, "some rim contacts must stay out");
            TestContext.WriteLine($"scored {scored} (rim-in {rimIns}, bounce {bounces}); rim-out {rimOnlyMisses}");
        }

        [Test]
        public void ABounceShotScoresOnceAndIsLabelled()
        {
            var bounce = Grid(.25, .0025).Select(x => (x, f: PongPhysics.Simulate(T, x.a, x.p, PongGame.Cups, AllUp()))).FirstOrDefault(r => r.f.Hit && r.f.TouchedTable);
            Assert.IsNotNull(bounce.f, "no legal bounce shot exists anywhere on the aim grid");
            var g = Ready(); g.Aim(bounce.x.a, bounce.x.p); g.Throw(); Play(g);
            Assert.AreEqual(1, g.CupsCleared); Assert.AreEqual(PongOutcome.BounceShot, g.LastOutcome); Assert.AreEqual(1, g.BouncesScored);
            g.Aim(bounce.x.a, bounce.x.p); g.Throw(); Play(g);
            Assert.AreEqual(1, g.CupsCleared, "the cleared cup cannot score again"); Assert.AreEqual(2, g.Attempts);
        }

        [Test]
        public void AllSixCupsCanBeClearedWithAimForInSomeOrder()
        {
            var g = Ready();
            foreach (int i in new[] { 5, 3, 4, 0, 1, 2 }) { var (a, p) = g.AimFor(i); g.Aim(a, p); Assert.IsTrue(g.Throw()); Play(g); Assert.IsFalse(g.CupsUp[i], "cup " + i + " " + g.LastOutcome); }
            Assert.AreEqual(6, g.CupsCleared); Assert.AreEqual(6, g.Attempts); Assert.AreEqual(PongPhase.Done, g.Phase); Assert.Greater(g.CompletionMs, 0);
        }

        [Test]
        public void TargetHighlightOnlyWhenThePathEntersAnOpening()
        {
            int lit = 0;
            foreach (var (a, p) in Grid(1, .01))
            {
                var pv = PongPhysics.Predict(T, a, p, PongGame.Cups, AllUp());
                if (pv.TargetCup < 0) continue; lit++;
                var c = PongGame.Cups[pv.TargetCup]; double rho = Math.Sqrt((pv.Contact.X - c.X) * (pv.Contact.X - c.X) + (pv.Contact.Y - c.Y) * (pv.Contact.Y - c.Y));
                Assert.Less(rho, T.CupTopRadius + 1e-9, $"highlighted cup {pv.TargetCup} with the ball {rho:0.000} m off-centre");
                Assert.That(pv.Surface, Is.EqualTo(PongSurface.CupMouth).Or.EqualTo(PongSurface.CupRim).Or.EqualTo(PongSurface.CupInside));
            }
            Assert.Greater(lit, 0);
        }

        // ---- input and turn rules ----

        [Test]
        public void RapidInputCreatesOneBallAndCancelUsesNoShot()
        {
            var g = Ready(); g.DragStart(); g.Drag(0, 8); Assert.IsTrue(g.InDeadZone);
            Assert.IsFalse(g.DragRelease()); Assert.AreEqual(0, g.Attempts); Assert.AreEqual(PongState.Ready, g.State);
            g.DragStart(); g.Drag(20, 60); Assert.IsTrue(g.DragCancel()); Assert.AreEqual(0, g.Attempts);
            g.DragStart(); g.Drag(0, 60); Assert.IsTrue(g.DragRelease());
            for (int i = 0; i < 5; i++) { Assert.IsFalse(g.Throw()); Assert.IsFalse(g.DragStart()); Assert.IsFalse(g.DragRelease()); Assert.IsFalse(g.Aim(5, .5)); g.Step(.03); }
            Assert.AreEqual(1, g.Attempts); Assert.AreEqual(1, g.ShotSerial);
        }

        [Test]
        public void NeverMoreThanTenShotsAndAMissUsesOne()
        {
            var g = Ready();
            for (int i = 0; i < 15; i++) { g.Aim(22, 1); g.Throw(); Play(g); }
            Assert.AreEqual(10, g.Attempts); Assert.AreEqual(0, g.CupsCleared); Assert.AreEqual(PongPhase.Done, g.Phase); Assert.IsFalse(g.Throw());
        }

        [Test]
        public void ThrowCommittedBeforeTheBuzzerIsPlayedOut()
        {
            var g = Ready(); Wait(g, T.Seconds - .05);
            var (a, p) = g.AimFor(5); g.Aim(a, p); Assert.IsTrue(g.Throw());
            Play(g);
            Assert.AreEqual(1, g.CupsCleared, "buzzer throw still scores"); Assert.AreEqual(PongPhase.Done, g.Phase); Assert.AreEqual(0, g.Remaining);
        }

        [Test]
        public void HeldPullAtTheBuzzerIsCancelledNotThrown()
        {
            var g = Ready(); Wait(g, T.Seconds - .05); g.DragStart(); g.Drag(0, 60); g.Step(.2);
            Assert.AreEqual(PongPhase.Done, g.Phase); Assert.AreEqual(0, g.Attempts); Assert.IsFalse(g.DragRelease());
        }

        [Test]
        public void InvalidFrameTimesAreIgnoredAndHitchesCapped()
        {
            var g = Ready(); double r = g.Remaining;
            foreach (var dt in new[] { double.NaN, double.PositiveInfinity, -1, 0 }) g.Step(dt);
            Assert.AreEqual(r, g.Remaining); g.Step(500); Assert.AreEqual(r - 1, g.Remaining, 1e-9);
        }

        [Test]
        public void ReplayIsCompletelyFresh()
        {
            var g = new PongGame(); g.Start();
            Assert.AreEqual(6, g.CupsLeft); Assert.AreEqual(0, g.Attempts); Assert.AreEqual(0, g.Score); Assert.AreEqual(90, g.Remaining);
            Assert.IsNull(g.Flight); Assert.IsNull(g.LastShot); Assert.AreEqual(0, g.CompletionMs); Assert.AreEqual(0, g.BouncesScored); Assert.IsFalse(g.Recorded);
        }

        // ---- records ----

        static PongGame Round(int cups, int misses, double waitBeforeFirst = 0)
        {
            var g = Ready(); if (waitBeforeFirst > 0) Wait(g, waitBeforeFirst);
            for (int i = 0; i < misses; i++) { g.Aim(22, 1); g.Throw(); Play(g); }
            foreach (int i in new[] { 5, 3, 4, 0, 1, 2 }.Take(cups)) { var (a, p) = g.AimFor(i); g.Aim(a, p); g.Throw(); Play(g); }
            for (int i = 0; i < 200 && g.Phase != PongPhase.Done; i++) g.Step(1);
            return g;
        }

        [Test]
        public void RecordsRankCupsThenFewerShotsThenFasterTime()
        {
            var rec = QuestRecords.Restore(null);
            var a = Round(6, 2); Assert.IsTrue(rec.Record(a)); Assert.IsTrue(a.NewBest); Assert.IsFalse(rec.Record(a));
            var b = Round(6, 0, 5); rec.Record(b); Assert.IsTrue(b.NewBest, "6 cups in 6 shots beats 6 in 8");
            var c = Round(6, 0); rec.Record(c); Assert.IsTrue(c.NewBest, "same cups and shots, faster");
            var d = Round(6, 0, 10); rec.Record(d); Assert.IsFalse(d.NewBest, "slower");
            var e = Round(5, 0); rec.Record(e); Assert.IsFalse(e.NewBest, "fewer cups never wins");
            var best = rec.PongBest(); Assert.AreEqual(6, best.Cups); Assert.AreEqual(6, best.Shots); Assert.AreEqual(c.CompletionMs, best.Ms);
            Assert.AreEqual(5, rec.Get("pong").Played);
            var restored = QuestRecords.Restore(rec).PongBest(); Assert.AreEqual(best.Shots, restored.Shots); Assert.AreEqual(best.Ms, restored.Ms);
        }

        [Test]
        public void ZeroCupRoundIsNeverANewBest()
        {
            var rec = QuestRecords.Restore(null); var g = Round(0, 10); rec.Record(g);
            Assert.IsFalse(g.NewBest); Assert.AreEqual(1, rec.Get("pong").Played);
        }

        /// <summary>A saved best that claims fewer shots than cups (or a time faster than the throws allow) is
        /// impossible; loading it would make the record unbeatable.</summary>
        [Test]
        public void ImpossibleSavedBestsAreDropped()
        {
            var raw = new QuestRecords(); raw.Records.Add(new QuestRecord { Id = "pong", Best = 600, BestShots = 1, BestMs = 50, Played = 1, Rules = PongGame.RulesId });
            var b = QuestRecords.Restore(raw).PongBest();
            Assert.That(b.Shots == 0 || b.Shots >= b.Cups, $"kept {b.Cups} cups in {b.Shots} shots");
            Assert.That(b.Shots <= T.Shots);
            raw.Records[0].Rules = "trajectory-v1"; raw.Records[0].BestShots = 6; raw.Records[0].BestMs = 30000;
            Assert.AreEqual(0, QuestRecords.Restore(raw).Get("pong").Best, "v1 records are not comparable");
        }
    }
}
