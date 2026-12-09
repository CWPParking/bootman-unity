using System;
using System.Collections.Generic;

namespace Bootman.Game.LotArt
{
    /// <summary>One marked position in a lot plan. Same frame as SlotDef: metres, +X east, +Z north (toward the building),
    /// heading 0 = nose north, 90 = nose east. SlotId matches the id in Bootman.Domain.Lots.</summary>
    public sealed class BayPlan
    {
        public string SlotId, Zone; public int Bay; public float X, Z, Heading; public bool FireLane;
        public float Width = 3.0f, Depth = 5.4f;
    }

    public sealed class IslandPlan { public string Kind; public float MinX, MaxX, MinZ, MaxZ; }

    /// <summary>
    /// Proposed layout for one lot. Engine-free so it can be previewed without Unity and adopted by the rules.
    /// Layout logic follows the approved front lot: rectangular asphalt, red fire-lane curb on three sides, a centred
    /// island of back-to-back bays with a one-way ring aisle round it, the business at the top (+Z) and a two-way
    /// entrance at the bottom centre.
    /// </summary>
    public sealed class LotPlan
    {
        public string Area, Name, Property, Style;
        public float MinX, MaxX, MinZ, MaxZ;
        public float EntranceHalfWidth = 4.2f, LaneOffset = 1.8f;
        public float WalkL, WalkR, WalkB, WalkT, DriveL, DriveR, DriveB, DriveT;
        public float VanX, VanZ, VanHeading, DoorX, DoorZ;
        /// <summary>Bays whose tail is north of this line are a building-side row reached from the top aisle.</summary>
        public float TopRowZ = float.MaxValue;
        public readonly List<BayPlan> Bays = new List<BayPlan>();
        public readonly List<IslandPlan> Islands = new List<IslandPlan>();
        public float[] StencilZ = new float[0];
        public bool TopStencils = true;
        public float StreetLaneZ => MinZ - 6.3f;

        public BayPlan Bay(string slotId) { foreach (var b in Bays) if (b.SlotId == slotId) return b; return null; }
    }

    public static class LotPlans
    {
        static readonly Dictionary<string, LotPlan> Cache = new Dictionary<string, LotPlan>();
        public static readonly string[] Areas = { "courtyard", "service", "market" };

        public static LotPlan For(string area)
        {
            if (area == null) return null;
            if (Cache.TryGetValue(area, out var p)) return p;
            switch (area)
            {
                case "courtyard": p = Courtyard(); break;
                case "service": p = Rear(); break;
                case "market": p = Market(); break;
                default: return null;
            }
            Cache[area] = p; return p;
        }

        static void Add(LotPlan p, int bay, string zone, float x, float z, float heading, float width = 3.0f)
            => p.Bays.Add(new BayPlan { SlotId = $"{p.Area}-{bay:00}", Bay = bay, Zone = zone, X = x, Z = z, Heading = heading, Width = width });

        /// <summary>Corner Care Pharmacy. Ten bays in two columns either side of a planted median, pharmacy at the top,
        /// permit bays nearest the door, and the fire-lane opening on the west curb.</summary>
        static LotPlan Courtyard()
        {
            var p = new LotPlan
            {
                Area = "courtyard", Name = "Courtyard lot", Property = "Corner Care Pharmacy", Style = "pharmacy",
                MinX = -13.5f, MaxX = 13.5f, MinZ = -15f, MaxZ = 16f,
                WalkL = -7.8f, WalkR = 7.8f, WalkB = -8.1f, WalkT = 10.1f,
                DriveL = -9.6f, DriveR = 9.6f, DriveB = -11.5f, DriveT = 12.9f,
                VanX = -11.9f, VanZ = -10.6f, DoorX = 0f, DoorZ = 18.5f, StencilZ = new[] { 9.5f, -5.5f },
            };
            const float L = -3.5f, R = 3.5f;
            Add(p, 3, "accessible", L, 7f, 90); Add(p, 8, "accessible", R, 7f, 270);
            Add(p, 2, "reserved", L, 4f, 90); Add(p, 7, "reserved", R, 4f, 270);
            Add(p, 5, "paid", L, 1f, 90); Add(p, 6, "paid", R, 1f, 270);
            Add(p, 9, "paid", L, -2f, 90); Add(p, 4, "delivery30", R, -2f, 270);
            Add(p, 1, "double", L, -5f, 90); Add(p, 10, "double", R, -5f, 270);
            p.Bays.Add(new BayPlan { SlotId = "courtyard-firelane", Bay = 0, Zone = "fire", X = -12.2f, Z = 3f, Heading = 180f, FireLane = true });
            p.Islands.Add(new IslandPlan { Kind = "planter", MinX = -.5f, MaxX = .5f, MinZ = -6.5f, MaxZ = 8.5f });
            return p;
        }

        /// <summary>Rear lot behind the Red Door Tavern and Bar. Twenty positions: eight nose-in bays against the back wall
        /// (reserved, permit and delivery bays by the rear door and dock), an eleven-bay island, and one fire-zone
        /// position on the east curb.</summary>
        static LotPlan Rear()
        {
            var p = new LotPlan
            {
                Area = "service", Name = "Rear lot", Property = "Red Door Tavern and Bar", Style = "tavernRear",
                MinX = -13.5f, MaxX = 13.5f, MinZ = -17f, MaxZ = 20f,
                WalkL = -7f, WalkR = 7f, WalkB = -12.6f, WalkT = 8.6f,
                DriveL = -8.6f, DriveR = 8.6f, DriveB = -14f, DriveT = 10.5f,
                VanX = -11.9f, VanZ = -12.6f, DoorX = 0f, DoorZ = 22.5f, StencilZ = new[] { 4f, -8f }, TopStencils = false, TopRowZ = 13f,
            };
            int[] top = { 5, 12, 20, 1, 7, 14, 2, 4 };
            string[] topZone = { "reserved", "reserved", "paid", "accessible", "accessible", "accessible", "delivery", "delivery30" };
            for (int i = 0; i < 8; i++) Add(p, top[i], topZone[i], (i - 3.5f) * 2.9f, 16.8f, 0f, 2.9f);
            float[] rows = { 5.5f, 2.5f, -.5f, -3.5f, -6.5f, -9.5f };
            // Bays 17, 18 and 19 are neighbours at the south end of the west column: the limo parks across all three
            // (centre -2.75, -6.5, nose north).
            int[] left = { 3, 8, 11, 17, 18, 19 }, right = { 6, 9, 13, 16, 15 };
            for (int r = 0; r < 6; r++) Add(p, left[r], left[r] == 8 || left[r] == 17 ? "double" : left[r] == 19 ? "reserved" : "paid", -2.75f, rows[r], 90);
            for (int r = 0; r < 5; r++) Add(p, right[r], "paid", 2.75f, rows[r], 270);
            p.Bays.Add(new BayPlan { SlotId = "service-10", Bay = 10, Zone = "fire", X = 12.3f, Z = -2f, Heading = 0f, FireLane = true });
            p.Islands.Add(new IslandPlan { Kind = "hatch", MinX = .06f, MaxX = 5.4f, MinZ = -11f, MaxZ = -8f });
            return p;
        }

        /// <summary>Harvest Lane Market. Eight positions: a six-bay island with a cart corral at its south end, a 30 minute
        /// loading bay along the storefront curb and one fire-zone position on the west curb.</summary>
        static LotPlan Market()
        {
            var p = new LotPlan
            {
                Area = "market", Name = "Market lot", Property = "Harvest Lane Market", Style = "market",
                MinX = -12f, MaxX = 12f, MinZ = -13f, MaxZ = 14f,
                WalkL = -7f, WalkR = 7f, WalkB = -8.4f, WalkT = 6.1f,
                DriveL = -8.6f, DriveR = 8.6f, DriveB = -10.4f, DriveT = 8.3f,
                VanX = -10.7f, VanZ = -8.6f, DoorX = 0f, DoorZ = 16.5f, StencilZ = new[] { 8.5f, -4f },
            };
            const float L = -2.75f, R = 2.75f;
            Add(p, 1, "accessible", L, 3f, 90); Add(p, 4, "reserved", R, 3f, 270);
            Add(p, 3, "paid", L, 0f, 90); Add(p, 5, "paid", R, 0f, 270);
            Add(p, 6, "paid", L, -3f, 90); Add(p, 7, "double", R, -3f, 270);
            p.Bays.Add(new BayPlan { SlotId = "market-02", Bay = 2, Zone = "delivery30", X = 5f, Z = 12.75f, Heading = 270f, Width = 2.5f, Depth = 6f });
            p.Bays.Add(new BayPlan { SlotId = "market-08", Bay = 8, Zone = "fire", X = -10.8f, Z = 2f, Heading = 180f, FireLane = true });
            p.Islands.Add(new IslandPlan { Kind = "corral", MinX = -2.2f, MaxX = 2.2f, MinZ = -6.8f, MaxZ = -4.5f });
            return p;
        }
    }
}
