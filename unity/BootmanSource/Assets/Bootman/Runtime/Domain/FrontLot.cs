using System.Collections.Generic;

namespace Bootman.Domain
{
    /// <summary>A parking position. Coordinates are metres in lot space: +X east, +Z north (toward the cafe).
    /// HeadingDeg is the vehicle's facing (0 = north, 90 = east), matching Unity's Y rotation.</summary>
    public sealed class SlotDef
    {
        public readonly string Id; public readonly int Bay; public readonly string Zone;
        public readonly float X, Z, HeadingDeg; public readonly bool InFireLane;
        public readonly Vehicle Initial;
        public readonly string Area;        // "front", "courtyard", "service", "market"
        public readonly bool StartsVacant;  // an opening that is empty in a new game (courtyard fire lane)
        public bool Special;                // not a marked bay (Brian's limo across Rear lot bays 17-19): ordinary traffic never uses it
        public SlotDef(string id, int bay, string zone, float x, float z, float heading, bool fireLane, Vehicle initial, string area = "front", bool startsVacant = false)
        { Id = id; Bay = bay; Zone = zone; X = x; Z = z; HeadingDeg = heading; InFireLane = fireLane; Initial = initial; Area = area; StartsVacant = startsVacant; }
    }

    /// <summary>
    /// Neighborhood Cafe front lot. Geometry follows Chris's latest target layout (reference-images/lot-layout-u-shaped-fire-lane.png):
    /// a rectangular lot, centred two-column block of ten marked bays (accessible + reserved on the cafe-side top row),
    /// a U-shaped red fire lane aisle round the block, cafe at the top and a two-way entrance at the bottom.
    /// Case mix follows release-83 front-lot zones; see docs/DECISIONS.md (Unity #3) for the one placement change.
    /// </summary>
    public static class FrontLot
    {
        public const string AreaId = "front";
        public const string Property = Businesses.FrontLotCafe;
        public const string Name = "Front lot";

        // Lot surface bounds (metres)
        public const float MinX = -12f, MaxX = 12f, MinZ = -15f, MaxZ = 16f;
        // Centred bay block
        public const float BlockMinX = -5.4f, BlockMaxX = 5.4f, BlockMinZ = -8f, BlockMaxZ = 9.8f;
        public const float RowSplitZ = 4f; // top row (vertical bays) above this line
        public const float EntranceHalfWidth = 4.2f;
        public const float LaneOffset = 1.8f; // in-lane x = +LaneOffset, out-lane x = -LaneOffset

        // Bootman's work hatchback (trunk faces south toward the entrance curb)
        public const float VanX = -9.2f, VanZ = -10.5f, VanHeading = 0f;

        public static readonly List<SlotDef> Slots = new List<SlotDef>();
        public static readonly int MarkedBays;

        static Vehicle V(int serial, string c, int color, string type) => new Vehicle { Serial = serial, CaseId = c, ColorIndex = color, Type = type };

        static FrontLot()
        {
            int s = 1;
            // Top row: vertical bays entered nose-in from the cafe-side aisle (driver doors open toward the access aisle).
            Slots.Add(new SlotDef("front-01", 1, "accessible", -3.5f, 6.9f, 180f, false, V(s++, "accessExpired", 6, "suv")));
            Slots.Add(new SlotDef("front-02", 2, "reserved", 3.5f, 6.9f, 180f, false, V(s++, "reservedMissing", 4, "coupe")));
            // Two horizontal columns, back to back at x = 0. Left column faces east, right column faces west.
            float[] rows = { 2.5f, -0.5f, -3.5f, -6.5f };
            string[] leftCases = { "unpaid", "paid", "unpaid", "grace" };
            int[] leftColors = { 1, 2, 9, 5 }; string[] leftTypes = { "hatch", "suv", "sedan", "coupe" };
            string[] rightZones = { "delivery30", "paid", "paid", "paid" };
            string[] rightCases = { "deliveryOverstay", "paid", "unknown", "unpaid" };
            int[] rightColors = { 3, 10, 8, 0 }; string[] rightTypes = { "pickup", "sedan", "sedan", "hatch" };
            int bay = 3;
            for (int r = 0; r < rows.Length; r++)
            {
                Slots.Add(new SlotDef($"front-{bay:00}", bay, "paid", -2.75f, rows[r], 90f, false, V(s++, leftCases[r], leftColors[r], leftTypes[r]))); bay++;
                Slots.Add(new SlotDef($"front-{bay:00}", bay, rightZones[r], 2.75f, rows[r], 270f, false, V(s++, rightCases[r], rightColors[r], rightTypes[r]))); bay++;
            }
            MarkedBays = bay - 1;
            // Fire lane: right-hand aisle, parallel to the curb, facing north (as in the target layout image).
            Slots.Add(new SlotDef("front-firelane", 0, "fire", 10.5f, 1.0f, 0f, true, V(s++, "fire", 0, "sedan")));
        }

        public static SlotDef Get(string id) { foreach (var s in Slots) if (s.Id == id) return s; return null; }
        public static int FirstFreeSerial => Slots.Count + 1;
    }
}
