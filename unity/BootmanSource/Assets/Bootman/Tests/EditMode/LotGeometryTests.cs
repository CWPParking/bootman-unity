using System.Collections.Generic;
using System.Linq;
using Bootman.Domain;
using NUnit.Framework;

namespace Bootman.Tests
{
    /// <summary>Every lot Bootman can travel to has walkable and drivable routes (provisional grid lots included).</summary>
    public class LotGeometryTests
    {
        static IEnumerable<string> OtherLots => Areas.Core.Select(a => a.Id).Where(a => a != FrontLot.AreaId);

        static void AssertClear(List<P2> path, string area, SlotDef target, string targetType, float pad, string label, bool skipTargetLastLeg = false)
        {
            for (int i = 1; i < path.Count; i++)
                foreach (var other in Lots.In(area))
                {
                    if (skipTargetLastLeg && other == target && i == path.Count - 1) continue;
                    string type = other == target ? targetType : "pickup";
                    Assert.IsFalse(LotPaths.SegmentHitsCar(path[i - 1], path[i], other, type, pad),
                        $"{label}: segment {path[i - 1]}->{path[i]} crosses {other.Id} ({type})");
                }
        }

        [Test]
        public void FrontLotGeometryMatchesTheApprovedRoutes()
        {
            Assert.AreSame(LotGeometry.Front, LotGeometry.For(FrontLot.AreaId));
            var slot = FrontLot.Slots[0];
            Assert.AreEqual(LotPaths.Walk(LotPaths.VanTrunkStand, LotPaths.KneelPoint(slot, "sedan", true)).Count,
                LotGeometry.For("front").Walk(LotGeometry.Front.VanTrunkStand, LotPaths.KneelPoint(slot, "sedan", true)).Count);
        }

        [Test]
        public void TechnicianReachesBothDriverSideTyresInEveryOtherLot()
        {
            foreach (var area in OtherLots)
            {
                var g = LotGeometry.For(area);
                Assert.AreEqual(area, g.Area);
                foreach (var slot in Lots.In(area))
                {
                    var van = g.VanTrunkStand;
                    var front = LotPaths.KneelPoint(slot, "pickup", true);
                    var rear = LotPaths.KneelPoint(slot, "pickup", false);
                    AssertClear(g.Walk(van, front), area, slot, "pickup", .15f, slot.Id + " van->front");
                    AssertClear(g.Walk(front, rear), area, slot, "pickup", .15f, slot.Id + " front->rear");
                    AssertClear(g.Walk(rear, van), area, slot, "pickup", .15f, slot.Id + " rear->van");
                    AssertClear(g.DriverWalk(LotPaths.DriverWaitPoint(slot, "pickup")), area, slot, "pickup", .15f, slot.Id + " driver");
                }
            }
        }

        [Test]
        public void CarsDriveInAndOutOfEveryOtherLotWithoutCrossingParkedCars()
        {
            foreach (var area in OtherLots)
                foreach (var slot in Lots.In(area))
                {
                    AssertClear(LotPaths.DriveIn(slot), area, slot, "sedan", .1f, slot.Id + " drive in", skipTargetLastLeg: true);
                    var outPath = LotPaths.DriveOut(slot); outPath.Reverse();
                    AssertClear(outPath, area, slot, "sedan", .1f, slot.Id + " drive out", skipTargetLastLeg: true);
                }
        }

        [Test]
        public void FastPassUnlocksEveryLotAndVisitsKeepTheSaveValid()
        {
            var s = PatrolEngine.Fresh(); PatrolEngine.StartShift(s);
            Assert.Greater(ShopRules.ApplyFastPass(s, "travel-test"), 0); // the fast-pass grant unlocks every lot
            Assert.IsNull(PatrolEngine.Validate(s));
            var rng = new SystemRandom(7);
            Assert.IsTrue(PatrolEngine.VisitLot(s, "courtyard", rng).Changed);
            Assert.IsTrue(PatrolEngine.VisitLot(s, "service", rng).Changed);
            Assert.IsTrue(PatrolEngine.VisitLot(s, "front", rng).Changed);
            Assert.IsNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void FastPassLetsTheAlexSoloSmokeTestHireAndAssignHim()
        {
            var s = PatrolEngine.Fresh(); PatrolEngine.StartShift(s);
            var c = new PatrolCommands(() => s, new SystemRandom(3), () => { }, () => 0, () => "2026-12-09");
            Assert.Greater(ShopRules.ApplyFastPass(s, "alex-test"), 0);
            Assert.IsTrue(s.Rookie.Hired, "the fast pass hires Alex");
            Assert.IsTrue(c.AlexAssign("courtyard").Ok, "assign");
            Assert.IsNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void HatchbackSitsOnTheLotClearOfEveryBay()
        {
            foreach (var area in OtherLots)
            {
                var g = LotGeometry.For(area); var van = new P2(g.VanX, g.VanZ);
                Assert.That(g.VanX > g.MinX && g.VanX < g.MaxX && g.VanZ > g.MinZ && g.VanZ < g.MaxZ, area + " van inside bounds");
                foreach (var slot in Lots.In(area)) Assert.Greater((van - LotPaths.Center(slot)).Length, 4.5f, area + " van clear of " + slot.Id);
            }
        }
    }
}
