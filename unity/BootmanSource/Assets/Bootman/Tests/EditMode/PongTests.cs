using System;
using Bootman.Domain;
using NUnit.Framework;

namespace Bootman.Tests
{
    /// <summary>Ports of reference-web/tests/pong.test.mjs (rules), plus side-quest record handling.</summary>
    public class PongTests
    {
        static PongGame Begin() { var g = new PongGame(); g.Start(); return g; }
        static bool AimCup(PongGame g, int i) { var (a, p) = PongGame.AimFor(PongGame.Cups[i]); return g.Aim(a, p); }
        static void Settle(PongGame g) { for (int n = 0; n < 40 && g.Phase == PongPhase.Playing && g.Wait > 0; n++) g.Step(.1); }

        [Test]
        public void EstimatorEndsAtTheSimulatedLandingPointWithAnAirborneApex()
        {
            var g = Begin();
            foreach (var c in PongGame.Cups)
            {
                var (a, p) = PongGame.AimFor(c); g.Aim(a, p);
                var s = g.Preview(); var end = PongGame.Position(s, s.Duration);
                Assert.Less(Math.Abs(end.X - c.X), 1e-10); Assert.Less(Math.Abs(end.Y - c.Y), 1e-10); Assert.Less(end.Z, 1e-10);
                Assert.Greater(PongGame.Position(s, s.Duration * .5).Z, .3);
            }
            Assert.AreEqual("8.0 ft", PongGame.Feet(8 / 3.28084));
        }

        [Test]
        public void AllSixCupsCanBeClearedOneScorePerResolvedFlight()
        {
            var g = Begin();
            for (int i = 0; i < PongGame.Cups.Length; i++)
            {
                Assert.IsTrue(AimCup(g, i)); Assert.IsTrue(g.Toss()); Assert.AreEqual(i * 100, g.Score);
                Assert.IsFalse(g.Toss(), "no second throw while the ball is in flight");
                Assert.IsFalse(g.Aim(0, 0), "aim locked during flight");
                Settle(g); Assert.IsFalse(g.CupsUp[i]); Assert.AreEqual((i + 1) * 100, g.Score);
            }
            Assert.AreEqual(6, g.Attempts); Assert.AreEqual(PongPhase.Done, g.Phase); Assert.AreEqual(600, g.Score); Assert.IsFalse(g.Toss());
        }

        [Test]
        public void WrongDistanceGivesShortAndLongFeedback()
        {
            var g = Begin(); for (int i = 0; i < 6; i++) g.CupsUp[i] = i == 1;
            g.Aim(0, (1.75 - .8) / 2.05); g.Toss(); Settle(g); Assert.AreEqual(0, g.Score); Assert.IsTrue(g.CupsUp[1]); StringAssert.Contains("SHORT", g.Message); Assert.AreEqual(PongMiss.Short, g.LastMiss);
            g.Aim(0, 1); g.Toss(); Settle(g); Assert.AreEqual(0, g.Score); StringAssert.Contains("LONG", g.Message);
        }

        [Test]
        public void RimGrazesMissAndACupCannotScoreTwice()
        {
            var g = Begin(); AimCup(g, 5); g.Toss(); Settle(g); Assert.AreEqual(100, g.Score);
            AimCup(g, 5); g.Toss(); Settle(g); Assert.AreEqual(100, g.Score);
            var rim = Begin(); for (int i = 0; i < 6; i++) rim.CupsUp[i] = i == 5;
            rim.Aim(0, (1.9 - .8) / 2.05); rim.Toss(); Settle(rim); Assert.AreEqual(0, rim.Score); StringAssert.Contains("RIM OUT", rim.Message);
        }

        [Test]
        public void WideShotsSayWhichSide()
        {
            var g = Begin(); for (int i = 0; i < 6; i++) g.CupsUp[i] = i == 1;
            g.Aim(-15, (2.45 - .8) / 2.05); g.Toss(); Settle(g); StringAssert.Contains("WIDE LEFT", g.Message);
            g.Aim(15, (2.45 - .8) / 2.05); g.Toss(); Settle(g); StringAssert.Contains("WIDE RIGHT", g.Message);
        }

        [Test]
        public void DraggingAimsAndCancellingNeverSpendsAShot()
        {
            var g = Begin(); double oa = g.Angle, op = g.Power;
            Assert.IsTrue(g.DragStart()); Assert.IsTrue(g.Drag(25, 70)); Assert.Less(g.Angle, 0); Assert.Greater(g.Power, op);
            Assert.IsTrue(g.DragCancel()); Assert.AreEqual(oa, g.Angle); Assert.AreEqual(op, g.Power); Assert.AreEqual(0, g.Attempts);
            g.DragStart(); g.Drag(0, 4); Assert.IsFalse(g.DragRelease(), "a tiny pull is a cancel"); Assert.AreEqual(0, g.Attempts); Assert.IsFalse(g.Dragging);
            g.DragStart(); g.Drag(-15, 60); Assert.IsTrue(g.DragRelease()); Assert.AreEqual(1, g.Attempts); Assert.Greater(g.Flight.Angle, 0);
        }

        [Test]
        public void RoundEndsAfterTenShotsAndABuzzerShotStillResolves()
        {
            var g = Begin(); g.Aim(22, 0);
            for (int i = 0; i < PongGame.Shots; i++) { Assert.IsTrue(g.Toss()); Settle(g); }
            Assert.AreEqual(PongPhase.Done, g.Phase); Assert.AreEqual(10, g.Attempts); Assert.AreEqual(0, g.Score);

            var buzzer = Begin(); AimCup(buzzer, 0); buzzer.Remaining = .01; buzzer.Toss(); Settle(buzzer);
            Assert.AreEqual(100, buzzer.Score); Assert.AreEqual(0, buzzer.Remaining); Assert.AreEqual(PongPhase.Done, buzzer.Phase);

            var timeout = Begin(); timeout.Step(double.NaN); timeout.Step(-1); Assert.AreEqual(0, timeout.Time);
            for (int i = 0; i < 90; i++) timeout.Step(1);
            Assert.AreEqual(PongPhase.Done, timeout.Phase); Assert.AreEqual(0, timeout.Score);
        }

        [Test]
        public void InvalidAimCannotPoisonPhysics()
        {
            var g = Begin(); Assert.IsFalse(g.Aim(double.NaN, 0)); Assert.IsTrue(g.Aim(100, 8));
            Assert.AreEqual(22, g.Angle); Assert.AreEqual(1, g.Power); Assert.IsFalse(double.IsNaN(g.Preview().Duration));
            Assert.IsFalse(g.Drag(1, 1), "drag without drag-start is ignored");
        }

        [Test]
        public void RecordsCountEachFinishedRoundOnceAndSanitiseLoadedValues()
        {
            var rec = QuestRecords.Restore(null);
            Assert.AreEqual(5, rec.Records.Count);
            var g = Begin(); Assert.IsFalse(rec.Record(g), "an unfinished round is not recorded");
            AimCup(g, 0); g.Toss(); Settle(g); g.Remaining = 0; g.Step(.1);
            Assert.AreEqual(PongPhase.Done, g.Phase);
            Assert.IsTrue(rec.Record(g)); Assert.IsFalse(rec.Record(g), "recorded once");
            Assert.AreEqual(1, rec.Get("pong").Played); Assert.AreEqual(100, rec.Get("pong").Best);

            var tampered = new QuestRecords();
            tampered.Records.Add(new QuestRecord { Id = "pong", Best = 9999, Played = 3, Rules = PongGame.RulesId });
            tampered.Records.Add(new QuestRecord { Id = "hide", Best = 200, Played = -4 });
            tampered.Records.Add(new QuestRecord { Id = "baseball", Best = 500, Played = 1, Rules = "old-runs" });
            var clean = QuestRecords.Restore(tampered);
            Assert.AreEqual(0, clean.Get("pong").Best); Assert.AreEqual(3, clean.Get("pong").Played);
            Assert.AreEqual(200, clean.Get("hide").Best); Assert.AreEqual(0, clean.Get("hide").Played);
            Assert.AreEqual(0, clean.Get("baseball").Best, "bests from older rules do not carry over");
        }
    }
}
