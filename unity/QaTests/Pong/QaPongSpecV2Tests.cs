using System;
using System.Linq;
using System.Reflection;
using Bootman.Domain;
using NUnit.Framework;

namespace Bootman.QaTests
{
    /// <summary>Checks for Chris's full Red Door Beer Pong spec (2026-12-08 20:36). SPEC GAP tests fail on main 1b391ba.</summary>
    public class QaPongSpecV2Tests
    {
        // Scene sizes from RedDoorTavernView on main: cup opening radius .12 m, ball radius .05 m.
        const double CupOpening = .12, BallRadius = .05;

        static PongGame Playing() { var g = new PongGame(); Assert.IsTrue(g.Start()); return g; }
        static void Settle(PongGame g) { for (int i = 0; i < 400 && g.Flight != null; i++) g.Step(.02); }
        static PongGame Finished(int cupsToClear, int extraMisses)
        {
            var g = Playing();
            for (int i = 0; i < extraMisses; i++) { g.Aim(22, 1); g.Toss(); Settle(g); }
            for (int i = 0; i < cupsToClear; i++) { var (a, p) = PongGame.AimFor(PongGame.Cups[i]); g.Aim(a, p); g.Toss(); Settle(g); }
            for (int i = 0; i < 200 && g.Phase == PongPhase.Playing; i++) g.Step(1);
            Assert.AreEqual(PongPhase.Done, g.Phase); return g;
        }

        [Test]
        public void MoreBackwardPullMeansMorePowerAndSidewaysPullIsConsistent()
        {
            double lastPower = -1;
            for (double y = 12; y <= 85; y += 5)
            {
                var g = Playing(); g.DragStart(); g.Drag(0, y);
                Assert.That(g.Power, Is.GreaterThanOrEqualTo(lastPower)); lastPower = g.Power;
                Assert.AreEqual(0, g.Angle, 1e-12, "straight pull aims straight");
            }
            Assert.AreEqual(1, lastPower, 1e-9, "full pull reaches max power");
            var left = Playing(); left.DragStart(); left.Drag(-40, 50);
            var right = Playing(); right.DragStart(); right.Drag(40, 50);
            Assert.AreEqual(-left.Angle, right.Angle, 1e-12, "left and right mirror");
            Assert.AreNotEqual(0, left.Angle);
            var far = Playing(); far.DragStart(); far.Drag(-10000, 10000);
            Assert.AreEqual(PongGame.MaxAngle, Math.Abs(far.Angle), 1e-9); Assert.AreEqual(1, far.Power, 1e-9);
        }

        [Test]
        public void SmallPullIsADeadZoneAndCancelUsesNoShot()
        {
            var g = Playing(); g.DragStart(); g.Drag(5, 8);
            Assert.IsFalse(g.DragRelease()); Assert.AreEqual(0, g.Attempts); Assert.IsNull(g.Flight);
            g.DragStart(); g.Drag(30, 60); Assert.IsTrue(g.DragCancel());
            Assert.AreEqual(0, g.Attempts); Assert.IsTrue(g.CanAct);
        }

        [Test]
        public void RapidReleasesAndTapsCreateOneBall()
        {
            var g = Playing(); g.DragStart(); g.Drag(0, 60);
            Assert.IsTrue(g.DragRelease());
            for (int i = 0; i < 5; i++) { Assert.IsFalse(g.DragRelease()); Assert.IsFalse(g.Toss()); Assert.IsFalse(g.DragStart()); }
            Assert.AreEqual(1, g.Attempts);
        }

        /// <summary>SPEC GAP: "Touching the rim must not award a score." A ball whose centre lands farther than
        /// (opening - ball radius) from the cup centre strikes the rim; it must not count as a clean make.</summary>
        [Test]
        public void BallThatStrikesTheRimDoesNotScore()
        {
            var cup = PongGame.Cups[5]; double d = (CupOpening - BallRadius + CupOpening) / 2; // inside .07..0.12 band
            var g = Playing(); var (a, p) = PongGame.AimFor(new PongVec(cup.X, cup.Y + d)); g.Aim(a, p); g.Toss(); Settle(g);
            Assert.IsFalse(g.LastShot.Hit, $"ball centre {d:0.000} m from centre overlaps the rim but scored");
        }

        [Test]
        public void ACleanCentreShotScoresExactlyOnce()
        {
            var g = Playing(); var (a, p) = PongGame.AimFor(PongGame.Cups[5]); g.Aim(a, p); g.Toss(); Settle(g);
            Assert.AreEqual(1, g.CupsCleared);
            g.Aim(a, p); g.Toss(); Settle(g);
            Assert.AreEqual(1, g.CupsCleared, "same spot again cannot re-score a cleared cup");
            Assert.AreEqual(2, g.Attempts, "a miss still consumes a shot");
        }

        [Test]
        public void ReplayResetsCupsCountersAndBall()
        {
            Finished(3, 2);
            var g = Playing();
            Assert.AreEqual(6, g.CupsLeft); Assert.AreEqual(0, g.Attempts); Assert.AreEqual(0, g.Score); Assert.IsNull(g.Flight); Assert.IsNull(g.LastShot);
            Assert.AreEqual(90, g.Remaining);
        }

        static string Snapshot(QuestRecord r) => string.Join("|", r.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance).Where(f => f.Name != "Played").Select(f => f.Name + "=" + f.GetValue(r)));

        /// <summary>SPEC GAP: "Rank rounds by cups cleared first, fewer shots second, faster completion third." Two
        /// six-cup rounds differ only in shots; the saved record must prefer the one with fewer shots.</summary>
        [Test]
        public void RecordsRankCupsThenFewerShots()
        {
            var rec = QuestRecords.Restore(null);
            rec.Record(Finished(6, 2)); string eightShots = Snapshot(rec.Get("pong"));
            rec.Record(Finished(6, 0)); string sixShots = Snapshot(rec.Get("pong"));
            Assert.AreNotEqual(eightShots, sixShots, "a 6-cup round in 6 shots beats 6 cups in 8 shots, but the record did not change");
            rec.Record(Finished(6, 3));
            Assert.AreEqual(sixShots, Snapshot(rec.Get("pong")), "a worse 6-cup round must not replace the best");
            rec.Record(Finished(5, 0));
            Assert.AreEqual(sixShots, Snapshot(rec.Get("pong")), "fewer cups never beats more cups");
        }
    }
}
