using System;
using System.Linq;
using Bootman.Domain;
using NUnit.Framework;

namespace Bootman.Tests
{
    /// <summary>Ports of reference-web/tests/sidequests.test.mjs for hide and seek, fetch and the hot dog contest.</summary>
    public class ArcadeQuestTests
    {
        sealed class Fixed : IRandom { readonly double _v; public Fixed(double v) { _v = v; } public double Next01() => _v; }
        static ArcadeQuest Begin(string id) { var g = ArcadeQuest.Create(id, new Fixed(.25)); g.Start(); return g; }
        static void Wait(ArcadeQuest g) { for (int i = 0; i < 12; i++) g.Step(.1); }

        [Test]
        public void FiveGamesAreListedAndOnlyTheArcadeThreeAreCreatedHere()
        {
            Assert.AreEqual(5, SideQuests.All.Length);
            foreach (var id in new[] { "hide", "fetch", "hotdog" }) { var g = ArcadeQuest.Create(id); Assert.AreEqual(SideQuests.Get(id).Seconds, g.Remaining); Assert.AreEqual(ArcadePhase.Ready, g.Phase); }
            Assert.IsNull(ArcadeQuest.Create("missing")); Assert.IsNull(ArcadeQuest.Create("pong")); Assert.IsNull(ArcadeQuest.Create("baseball"));
        }

        [Test]
        public void HideAndSeekHidesThreeUniqueKidsRejectsRepeatsFinishesAndRecordsOnce()
        {
            var g = Begin("hide"); Assert.AreEqual(3, g.Hidden.Distinct().Count()); Assert.IsTrue(g.Hidden.All(s => s >= 0 && s < 8));
            Assert.IsFalse(g.Search(8)); Assert.IsFalse(g.Search(-1));
            foreach (var i in g.Hidden) { bool last = g.Found.Count == 2; Assert.IsTrue(g.Search(i)); Assert.IsFalse(g.Search(i)); if (!last) Assert.AreEqual(ArcadePhase.Playing, g.Phase); }
            Assert.AreEqual(300, g.Score); Assert.AreEqual(ArcadePhase.Done, g.Phase);
            var records = QuestRecords.Restore(null);
            Assert.IsTrue(records.Record(g)); Assert.IsFalse(records.Record(g));
            Assert.AreEqual(1, records.Get("hide").Played); Assert.AreEqual(300, records.Get("hide").Best);
            foreach (var seed in Enumerable.Range(0, 20)) Assert.AreEqual(3, ArcadeQuest.Create("hide", new SystemRandom(seed)).Hidden.Distinct().Count());
        }

        [Test]
        public void HideAndSeekEndsWhenEverySpotHasBeenCheckedAndEmptySpotsScoreNothing()
        {
            var g = Begin("hide"); int empty = Enumerable.Range(0, 8).First(s => !g.Hidden.Contains(s));
            Assert.IsTrue(g.Search(empty)); Assert.AreEqual(0, g.Score); StringAssert.Contains("Nobody here", g.Message);
            foreach (var s in Enumerable.Range(0, 8).Where(s => !g.Hidden.Contains(s) && s != empty)) g.Search(s);
            Assert.AreEqual(ArcadePhase.Playing, g.Phase);
            foreach (var s in g.Hidden) g.Search(s);
            Assert.AreEqual(ArcadePhase.Done, g.Phase); Assert.AreEqual(300, g.Score);
        }

        [Test]
        public void FetchHasFiveTimedThrowsBlocksDoubleTapsAndCountsActualCatches()
        {
            var g = Begin("fetch");
            for (int i = 0; i < 5; i++) { g.Time = 0; Assert.IsTrue(g.MeterInZone); Assert.IsTrue(g.Throw()); Assert.IsFalse(g.Throw()); Wait(g); }
            Assert.AreEqual(ArcadePhase.Done, g.Phase); Assert.AreEqual(500, g.Score); Assert.AreEqual(5, g.Attempts);
            var miss = Begin("fetch"); miss.Time = Math.PI / 2 / 2.7; Assert.IsFalse(miss.MeterInZone); miss.Throw();
            Assert.AreEqual(0, miss.Score); Assert.AreEqual(1, miss.Attempts); StringAssert.Contains("A little wide", miss.Message);
            Assert.IsFalse(g.Search(0), "wrong game's action is ignored");
        }

        [Test]
        public void HotDogContestNeedsAlternatingBiteAndChewRejectsRapidRepeatsAndEndsOnTime()
        {
            var g = Begin("hotdog"); Assert.IsFalse(g.Chew()); Assert.IsTrue(g.Bite()); Assert.IsFalse(g.Chew(), "too fast after the bite");
            foreach (var chew in new[] { true, false, true, false, true }) { g.Step(.25); Assert.IsTrue(chew ? g.Chew() : g.Bite()); }
            Assert.AreEqual(100, g.Score); Assert.AreEqual(0, g.Bites);
            while (g.Phase == ArcadePhase.Playing) g.Step(1);
            Assert.AreEqual(0, g.Remaining); Assert.AreEqual(ArcadePhase.Done, g.Phase); Assert.IsFalse(g.Bite());
        }

        [Test]
        public void EveryGameTimesOutCleanlyAndInvalidFramesAreIgnored()
        {
            foreach (var id in new[] { "hide", "fetch", "hotdog" })
            {
                var g = Begin(id); double before = g.Remaining;
                foreach (var dt in new[] { 0, -1, double.NaN, double.PositiveInfinity }) g.Step(dt);
                Assert.AreEqual(before, g.Remaining);
                g.Step(50); Assert.AreEqual(before - 1, g.Remaining, 1e-9, "a long frame counts as one second");
                while (g.Phase == ArcadePhase.Playing) g.Step(1);
                Assert.AreEqual(ArcadePhase.Done, g.Phase); Assert.AreEqual(0, g.Score);
                var records = QuestRecords.Restore(null); Assert.IsTrue(records.Record(g)); Assert.AreEqual(1, records.Get(id).Played); Assert.AreEqual(0, records.Get(id).Best);
            }
        }
    }
}
