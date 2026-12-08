using System;
using System.Linq;
using Bootman.Domain;
using NUnit.Framework;

namespace Bootman.QaTests
{
    /// <summary>QA edge cases for flow B (Red Door Beer Pong: 6 cups, 10 shots, 90 s, shared flight physics).</summary>
    public class QaPongTests
    {
        static PongGame Playing() { var g = new PongGame(); Assert.IsTrue(g.Start()); return g; }
        static void Settle(PongGame g) { for (int i = 0; i < 400 && g.Flight != null; i++) g.Step(.02); }
        static void ThrowAt(PongGame g, PongVec target) { var (a, p) = PongGame.AimFor(target); Assert.IsTrue(g.Aim(a, p)); Assert.IsTrue(g.Toss()); Settle(g); }

        [Test]
        public void RulesAreSixCupsTenShotsNinetySeconds()
        {
            Assert.AreEqual(6, PongGame.CupCount); Assert.AreEqual(6, PongGame.Cups.Length);
            Assert.AreEqual(10, PongGame.Shots); Assert.AreEqual(90, PongGame.Seconds);
            Assert.AreEqual(90, new PongGame().Remaining);
        }

        [Test]
        public void PreviewIsTheExactFlightAtEveryAim()
        {
            for (double a = -PongGame.MaxAngle; a <= PongGame.MaxAngle; a += 5.5)
                for (double p = 0; p <= 1.0001; p += .125)
                {
                    var g = Playing(); g.Aim(a, p);
                    var preview = g.Preview();
                    g.Toss();
                    var flight = g.Flight;
                    foreach (var f in new[] { 0, .25, .5, .75, 1 })
                    {
                        var x = PongGame.Position(preview, preview.Duration * f); var y = PongGame.Position(flight, flight.Duration * f);
                        Assert.AreEqual(x.X, y.X, 1e-12); Assert.AreEqual(x.Y, y.Y, 1e-12); Assert.AreEqual(x.Z, y.Z, 1e-12);
                    }
                    var end = PongGame.Position(flight, flight.Duration);
                    Assert.AreEqual(flight.Landing.X, end.X, 1e-9); Assert.AreEqual(flight.Landing.Y, end.Y, 1e-9);
                    Assert.AreEqual(0, end.Z, 1e-9, "ball comes down on the cup plane at the landing marker");
                }
        }

        [Test]
        public void CentredShotHasAVisibleArc()
        {
            var s = PongGame.MakeShot(0, .5);
            var apex = PongGame.Position(s, s.Vz / PongGame.Gravity);
            Assert.Greater(apex.Z, .5, "centred arc must rise well above the table");
            Assert.AreEqual(0, apex.X, 1e-12);
        }

        [Test]
        public void EveryCupDepthIsReachableWithinAimLimits()
        {
            foreach (var c in PongGame.Cups)
            {
                var (a, p) = PongGame.AimFor(c);
                Assert.That(Math.Abs(a), Is.LessThanOrEqualTo(PongGame.MaxAngle));
                Assert.That(p, Is.InRange(0, 1));
            }
            Assert.AreEqual(3, PongGame.Cups.Select(c => c.Y).Distinct().Count(), "cups sit at three distinct depths");
        }

        [Test]
        public void NoSecondThrowWhileTheBallIsInFlight()
        {
            var g = Playing();
            Assert.IsTrue(g.Toss());
            Assert.IsFalse(g.Toss()); Assert.IsFalse(g.DragStart()); Assert.IsFalse(g.Aim(5, .5));
            Assert.AreEqual(1, g.Attempts);
        }

        [Test]
        public void NeverMoreThanTenShots()
        {
            var g = Playing();
            for (int i = 0; i < 15; i++) { g.Aim(22, 1); g.Toss(); Settle(g); }
            Assert.AreEqual(10, g.Attempts); Assert.AreEqual(PongPhase.Done, g.Phase);
            Assert.IsFalse(g.Toss());
        }

        [Test]
        public void ClearingAllSixCupsEndsTheRoundEarly()
        {
            var g = Playing();
            foreach (var c in PongGame.Cups) ThrowAt(g, c);
            Assert.AreEqual(600, g.Score); Assert.AreEqual(0, g.CupsLeft); Assert.AreEqual(6, g.Attempts);
            Assert.AreEqual(PongPhase.Done, g.Phase);
        }

        [Test]
        public void LongFrameHitchesAreCappedAtOneSecond()
        {
            var g = Playing(); g.Step(1000);
            Assert.AreEqual(89, g.Remaining, 1e-9); Assert.AreEqual(PongPhase.Playing, g.Phase);
            g.Step(double.PositiveInfinity); g.Step(double.NaN); g.Step(-3);
            Assert.AreEqual(89, g.Remaining, 1e-9);
        }

        [Test]
        public void ShotReleasedAtTheBuzzerStillScores()
        {
            var g = Playing();
            for (int i = 0; i < 89; i++) g.Step(1);
            g.Step(.95);
            Assert.IsTrue(g.CanAct);
            var (a, p) = PongGame.AimFor(PongGame.Cups[5]); g.Aim(a, p); Assert.IsTrue(g.Toss());
            Settle(g);
            Assert.AreEqual(0, g.Remaining); Assert.AreEqual(100, g.Score); Assert.AreEqual(PongPhase.Done, g.Phase);
        }

        [Test]
        public void AbandonedRoundIsNotRecordedAndFinishedRoundIsRecordedOnce()
        {
            var rec = QuestRecords.Restore(null);
            var g = Playing(); ThrowAt(g, PongGame.Cups[0]);
            Assert.IsFalse(rec.Record(g), "round still running (player quit or replayed)");
            Assert.AreEqual(0, rec.Get("pong").Played);
            for (int i = 0; i < 100; i++) g.Step(1);
            Assert.IsTrue(rec.Record(g)); Assert.IsFalse(rec.Record(g));
            Assert.AreEqual(1, rec.Get("pong").Played); Assert.AreEqual(100, rec.Get("pong").Best);
            var replay = Playing();
            Assert.AreEqual(0, replay.Score); Assert.AreEqual(6, replay.CupsLeft); Assert.AreEqual(0, replay.Attempts);
            for (int i = 0; i < 100; i++) replay.Step(1);
            rec.Record(replay);
            Assert.AreEqual(100, rec.Get("pong").Best, "replay keeps the personal best");
        }

        [Test]
        public void TamperedPongRecordsResetOnLoad()
        {
            var raw = new QuestRecords();
            raw.Records.Add(new QuestRecord { Id = "pong", Best = 700, Played = 3, Rules = PongGame.RulesId });
            Assert.AreEqual(0, QuestRecords.Restore(raw).Get("pong").Best, "more than six cups");
            raw.Records[0].Best = 400; raw.Records[0].Rules = "old-v0";
            Assert.AreEqual(0, QuestRecords.Restore(raw).Get("pong").Best, "old rules version");
            raw.Records[0].Rules = PongGame.RulesId;
            Assert.AreEqual(400, QuestRecords.Restore(raw).Get("pong").Best);
            raw.Records[0].Played = -1;
            Assert.AreEqual(0, QuestRecords.Restore(raw).Get("pong").Played);
        }
    }
}
