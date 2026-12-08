using System.Collections.Generic;
using System.Linq;
using Bootman.Domain;
using NUnit.Framework;

namespace Bootman.Tests
{
    /// <summary>Port of "the technician has unobstructed paths between the hatchback and every tire" for the Unity front lot.</summary>
    public class LotPathTests
    {
        static readonly string[] Types = VehicleLooks.BodyTypes;

        static void AssertClear(List<P2> path, SlotDef target, string targetType, string label)
        {
            for (int i = 1; i < path.Count; i++)
                foreach (var other in FrontLot.Slots)
                {
                    // every other bay occupied by the largest body; the target car itself must not be crossed either
                    string type = other == target ? targetType : "pickup";
                    Assert.IsFalse(LotPaths.SegmentHitsCar(path[i - 1], path[i], other, type, .22f),
                        $"{label}: segment {path[i - 1]}->{path[i]} crosses {other.Id} ({type})");
                }
        }

        [Test]
        public void TechnicianReachesBothDriverSideTyresOfEveryBayWithoutCrossingCars()
        {
            foreach (var slot in FrontLot.Slots)
                foreach (var type in Types)
                {
                    var van = LotPaths.VanTrunkStand;
                    var front = LotPaths.KneelPoint(slot, type, true);
                    var rear = LotPaths.KneelPoint(slot, type, false);
                    AssertClear(LotPaths.Walk(van, front), slot, type, slot.Id + " van->front");
                    AssertClear(LotPaths.Walk(front, rear), slot, type, slot.Id + " front->rear");
                    AssertClear(LotPaths.Walk(rear, van), slot, type, slot.Id + " rear->van");
                    foreach (var other in FrontLot.Slots.Where(o => o != slot))
                        AssertClear(LotPaths.Walk(rear, LotPaths.KneelPoint(other, "sedan", true)), other, "sedan", slot.Id + "->" + other.Id);
                }
        }

        [Test]
        public void DriverSideIsTheVehiclesLeftSide()
        {
            var slot = FrontLot.Slots.First(s => s.HeadingDeg == 90f); // facing east: driver side is north (+Z)
            Assert.Greater(LotPaths.DriverWheel(slot, "sedan", true).Z, slot.Z);
            Assert.Greater(LotPaths.DriverWheel(slot, "sedan", true).X, LotPaths.DriverWheel(slot, "sedan", false).X, "front tyre is ahead");
            var west = FrontLot.Slots.First(s => s.HeadingDeg == 270f);
            Assert.Less(LotPaths.DriverWheel(west, "sedan", true).Z, west.Z);
        }

        [Test]
        public void CarsDriveInThroughTheEntranceWithoutCrossingParkedCars()
        {
            foreach (var slot in FrontLot.Slots)
            {
                var din = LotPaths.DriveIn(slot); var dout = LotPaths.DriveOut(slot);
                Assert.AreEqual(slot.X, din[din.Count - 1].X, 1e-3); Assert.AreEqual(slot.Z, din[din.Count - 1].Z, 1e-3);
                foreach (var path in new[] { din, dout })
                    for (int i = 1; i < path.Count; i++)
                        foreach (var other in FrontLot.Slots.Where(o => o != slot))
                        {
                            // the final bay-entry segment may pass close to neighbours, but never through them
                            Assert.IsFalse(LotPaths.SegmentHitsCar(path[i - 1], path[i], other, "sedan", .05f), $"{slot.Id} route crosses {other.Id}: {path[i - 1]}->{path[i]}");
                        }
            }
        }

        [Test]
        public void BlockIsCentredAndEntranceIsTwoWay()
        {
            Assert.AreEqual(0, (FrontLot.BlockMinX + FrontLot.BlockMaxX) / 2, 1e-3);
            Assert.Less(-FrontLot.LaneOffset, 0); Assert.Greater(FrontLot.LaneOffset, 0);
            Assert.AreEqual(1, FrontLot.Slots.Count(s => s.Zone == "accessible"));
            Assert.AreEqual(1, FrontLot.Slots.Count(s => s.Zone == "reserved"));
            Assert.IsTrue(FrontLot.Slots.Where(s => s.Zone == "accessible" || s.Zone == "reserved").All(s => s.Z > FrontLot.RowSplitZ), "accessible and reserved bays are on the cafe-side top row");
        }
    }
}
