using System;
using System.Collections.Generic;
using System.Linq;

namespace Bootman.Domain
{
    /// <summary>
    /// The navigation shape of one parking lot: surface bounds (camera limits), Bootman's hatchback, the walking ring
    /// round the bay block, the driving ring, the entrance lanes, the street and the door drivers come out of.
    /// Bootman walks the walking ring; cars drive the driving ring. All routes are axis-aligned.
    /// The front lot keeps its approved numbers (<see cref="FrontLotGeometry"/>). The other lots use
    /// <see cref="GridLotGeometry"/> derived from their provisional slot grid until the art thread supplies a layout:
    /// a lot view may register its own subclass with <see cref="Register"/>.
    /// </summary>
    public class LotGeometry
    {
        public string Area;
        public float MinX, MaxX, MinZ, MaxZ;
        public float VanX, VanZ, VanHeading;
        public float WalkL, WalkR, WalkB, WalkT;
        public float DriveL, DriveR, DriveB, DriveT;
        /// <summary>Cars enter on x = +LaneOffset and leave on x = -LaneOffset, crossing EntranceZ to and from StreetLaneZ.</summary>
        public float LaneOffset, EntranceZ, StreetLaneZ;
        /// <summary>Where a returning driver first appears (business door).</summary>
        public P2 DriverDoor;
        /// <summary>Centre of the lot for the camera.</summary>
        public P2 Centre;

        // ---------------------------------------------------------------- registry

        static readonly Dictionary<string, LotGeometry> Registered = new Dictionary<string, LotGeometry>();
        public static readonly LotGeometry Front = new FrontLotGeometry();

        public static LotGeometry For(string area)
        {
            if (string.IsNullOrEmpty(area) || area == FrontLot.AreaId) return Registered.TryGetValue(FrontLot.AreaId, out var f) ? f : Front;
            if (Registered.TryGetValue(area, out var g)) return g;
            // The art thread's approved plan when the rules use its coordinates; the provisional grid otherwise.
            var plan = Lots.UseArtPlan ? Bootman.Game.LotArt.LotPlans.For(area) : null;
            g = plan != null && Bootman.Game.LotArt.LotPlanRules.MatchesRules(plan) ? new Bootman.Game.LotArt.PlanLotGeometry(plan) : (LotGeometry)GridLotGeometry.From(area);
            Registered[area] = g; return g;
        }

        /// <summary>Replaces the geometry for a lot (a lot view with an approved layout).</summary>
        public static void Register(LotGeometry g) { if (g?.Area != null) Registered[g.Area] = g; }

        // ---------------------------------------------------------------- walking

        public P2 VanTrunkStand => new P2(VanX, VanZ - VehicleDims.For("hatch").Length / 2 - .8f);
        protected virtual P2 VanSpur => new P2(WalkL, VanTrunkStand.Z);

        /// <summary>From a point to the walking ring. The default goes from the van stand along its spur, and from any other
        /// point straight to the nearest ring edge along one axis (bays must leave that line clear).</summary>
        protected virtual List<P2> Approach(P2 p)
        {
            if ((p - VanTrunkStand).Length < .05f) return new List<P2> { p, VanSpur, Nearest(VanSpur, WalkL, WalkR, WalkB, WalkT) };
            return new List<P2> { p, Nearest(p, WalkL, WalkR, WalkB, WalkT) };
        }

        /// <summary>Walking route between two points on this lot.</summary>
        public List<P2> Walk(P2 from, P2 to)
        {
            var a = Approach(from); var b = Approach(to); b.Reverse();
            var path = new List<P2>();
            if (Math.Abs(from.X - to.X) < 1e-3f || Math.Abs(from.Z - to.Z) < 1e-3f)
                if ((from - to).Length < 6.5f) { path.Add(from); path.Add(to); return path; } // same side line of one car
            AppendUnique(path, a);
            AppendUnique(path, RingBetween(a[a.Count - 1], b[0], WalkL, WalkR, WalkB, WalkT));
            AppendUnique(path, b);
            return path;
        }

        /// <summary>A driver's route from the business door to the spot beside their car.</summary>
        public List<P2> DriverWalk(P2 to)
        {
            var path = new List<P2> { DriverDoor, new P2(DriverDoor.X, WalkT) };
            path.AddRange(Walk(new P2(DriverDoor.X, WalkT), to).Skip(1));
            return path;
        }

        // ---------------------------------------------------------------- driving

        protected virtual P2 BayApproach(SlotDef s)
        {
            if (s.InFireLane) return new P2(DriveR, s.Z - 7f);
            if (Math.Abs(s.HeadingDeg - 90) < 1) return new P2(DriveL, s.Z);
            if (Math.Abs(s.HeadingDeg - 270) < 1) return new P2(DriveR, s.Z);
            return new P2(s.X, DriveT);
        }

        public virtual List<P2> DriveIn(SlotDef s)
        {
            var entry = new P2(LaneOffset, DriveB);
            var path = new List<P2> { new P2(34, StreetLaneZ), new P2(LaneOffset + 3, StreetLaneZ), new P2(LaneOffset, EntranceZ) };
            var appr = BayApproach(s);
            AppendUnique(path, RingBetween(entry, Nearest(appr, DriveL, DriveR, DriveB, DriveT), DriveL, DriveR, DriveB, DriveT));
            AppendUnique(path, new[] { appr, LotPaths.Center(s) });
            return path;
        }

        public virtual List<P2> DriveOut(SlotDef s)
        {
            var exit = new P2(-LaneOffset, DriveB);
            var appr = BayApproach(s);
            var path = new List<P2> { LotPaths.Center(s), appr };
            AppendUnique(path, RingBetween(Nearest(appr, DriveL, DriveR, DriveB, DriveT), exit, DriveL, DriveR, DriveB, DriveT));
            AppendUnique(path, new[] { new P2(-LaneOffset, EntranceZ), new P2(-LaneOffset - 3, StreetLaneZ), new P2(-34, StreetLaneZ) });
            return path;
        }

        // ---------------------------------------------------------------- ring routing

        protected static void AppendUnique(List<P2> path, IEnumerable<P2> pts)
        { foreach (var p in pts) if (path.Count == 0 || (path[path.Count - 1] - p).Length > 1e-3f) path.Add(p); }

        protected static P2 Nearest(P2 p, float l, float r, float b, float t)
        {
            float x = Math.Max(l, Math.Min(r, p.X)), z = Math.Max(b, Math.Min(t, p.Z));
            bool inside = p.X > l && p.X < r && p.Z > b && p.Z < t;
            if (!inside) return new P2(x, z);
            float dl = p.X - l, dr = r - p.X, db = p.Z - b, dt = t - p.Z, m = Math.Min(Math.Min(dl, dr), Math.Min(db, dt));
            if (m == dl) return new P2(l, p.Z); if (m == dr) return new P2(r, p.Z); if (m == db) return new P2(p.X, b); return new P2(p.X, t);
        }

        static float Perimeter(float l, float r, float b, float t) => 2 * ((r - l) + (t - b));

        // perimeter coordinate, counter-clockwise from the bottom-left corner
        static float S(P2 p, float l, float r, float b, float t)
        {
            float w = r - l, h = t - b;
            if (Math.Abs(p.Z - b) < 1e-3f) return p.X - l;
            if (Math.Abs(p.X - r) < 1e-3f) return w + (p.Z - b);
            if (Math.Abs(p.Z - t) < 1e-3f) return w + h + (r - p.X);
            return 2 * w + h + (t - p.Z);
        }

        protected static List<P2> RingBetween(P2 a, P2 b, float l, float r, float bo, float t)
        {
            var corners = new[] { new P2(l, bo), new P2(r, bo), new P2(r, t), new P2(l, t) };
            float P = Perimeter(l, r, bo, t), sa = S(a, l, r, bo, t), sb = S(b, l, r, bo, t);
            float forward = (sb - sa + P) % P; bool ccw = forward <= P - forward;
            float[] cs = { 0, r - l, (r - l) + (t - bo), 2 * (r - l) + (t - bo) };
            var list = new List<(float, P2)>();
            for (int i = 0; i < 4; i++)
            {
                float d = ccw ? (cs[i] - sa + P) % P : (sa - cs[i] + P) % P, total = ccw ? forward : P - forward;
                if (d > 1e-3f && d < total - 1e-3f) list.Add((d, corners[i]));
            }
            list.Sort((x, y) => x.Item1.CompareTo(y.Item1));
            var res = new List<P2> { a }; foreach (var c in list) res.Add(c.Item2); res.Add(b); return res;
        }
    }

    /// <summary>The Neighborhood Cafe front lot: the approved layout, numbers unchanged from LotPaths.</summary>
    public sealed class FrontLotGeometry : LotGeometry
    {
        public FrontLotGeometry()
        {
            Area = FrontLot.AreaId;
            MinX = FrontLot.MinX; MaxX = FrontLot.MaxX; MinZ = FrontLot.MinZ; MaxZ = FrontLot.MaxZ;
            VanX = FrontLot.VanX; VanZ = FrontLot.VanZ; VanHeading = FrontLot.VanHeading;
            WalkL = LotPaths.WalkL; WalkR = LotPaths.WalkR; WalkB = LotPaths.WalkB; WalkT = LotPaths.WalkT;
            DriveL = LotPaths.DriveL; DriveR = LotPaths.DriveR; DriveB = LotPaths.DriveB; DriveT = LotPaths.DriveT;
            LaneOffset = FrontLot.LaneOffset; EntranceZ = -15.5f; StreetLaneZ = LotPaths.StreetLaneZ;
            DriverDoor = new P2(-.8f, FrontLot.MaxZ + 2.5f);
            Centre = new P2(0, 1.5f);
        }

        protected override List<P2> Approach(P2 p)
        {
            if ((p - VanTrunkStand).Length < .05f) return new List<P2> { p, VanSpur, Nearest(VanSpur, WalkL, WalkR, WalkB, WalkT) };
            // Top-row (cafe-side) bays are reached from the cafe aisle; the side columns from the side aisles.
            if (p.Z > FrontLot.RowSplitZ && p.Z < WalkT && p.X > WalkL && p.X < WalkR) return new List<P2> { p, new P2(p.X, WalkT) };
            if (p.Z >= FrontLot.BlockMinZ && p.Z <= FrontLot.RowSplitZ && p.X > WalkL && p.X < WalkR) return new List<P2> { p, new P2(p.X < 0 ? WalkL : WalkR, p.Z) };
            return new List<P2> { p, Nearest(p, WalkL, WalkR, WalkB, WalkT) };
        }
    }

    /// <summary>
    /// PROVISIONAL geometry for a lot laid out on the plain grid in <see cref="Lots"/> (cars face +Z in columns with wide
    /// gaps between them). Bootman reaches a car's driver side through the column gap; cars arrive through the gap to
    /// the right of their column. Replace with an approved layout when the art thread delivers one.
    /// </summary>
    public sealed class GridLotGeometry : LotGeometry
    {
        public static GridLotGeometry From(string area)
        {
            var slots = Lots.In(area).ToList(); // the courtyard's fire-lane opening sits inside the rings like any bay
            float minX = slots.Min(s => s.X), maxX = slots.Max(s => s.X), minZ = slots.Min(s => s.Z), maxZ = slots.Max(s => s.Z);
            var g = new GridLotGeometry { Area = area };
            g.WalkL = minX - Lots.GridX / 2; g.WalkR = maxX + Lots.GridX / 2; g.WalkB = minZ - 4.2f; g.WalkT = maxZ + 4.2f;
            g.DriveL = g.WalkL - 1.4f; g.DriveR = g.WalkR + 1.4f; g.DriveB = g.WalkB - 1.9f; g.DriveT = g.WalkT + 1.5f;
            g.MinX = g.DriveL - 2.5f; g.MaxX = g.DriveR + 4.5f; g.MinZ = g.DriveB - 3.5f; g.MaxZ = g.DriveT + 2.5f;
            // Hatchback outside the right-hand driving lane (the courtyard's fire-lane opening is on the left).
            g.VanX = g.DriveR + 2.2f; g.VanZ = g.WalkB + 1.2f; g.VanHeading = 0;
            g.LaneOffset = 1.8f; g.EntranceZ = g.MinZ - .5f; g.StreetLaneZ = g.MinZ - 6.3f;
            g.DriverDoor = new P2(0, g.MaxZ + 2.5f);
            g.Centre = new P2((g.MinX + g.MaxX) / 2, (g.MinZ + g.MaxZ) / 2);
            return g;
        }

        protected override P2 VanSpur => new P2(WalkR, VanTrunkStand.Z);

        protected override List<P2> Approach(P2 p)
        {
            if ((p - VanTrunkStand).Length < .05f) return new List<P2> { p, VanSpur, Nearest(VanSpur, WalkL, WalkR, WalkB, WalkT) };
            // Inside the block: walk along the column gap (constant x) to the nearer of the bottom and top aisles.
            if (p.X > WalkL && p.X < WalkR && p.Z > WalkB && p.Z < WalkT)
                return new List<P2> { p, new P2(p.X, p.Z - WalkB <= WalkT - p.Z ? WalkB : WalkT) };
            return new List<P2> { p, Nearest(p, WalkL, WalkR, WalkB, WalkT) };
        }

        // Cars come up the gap to the right of their column and pull across into the bay.
        protected override P2 BayApproach(SlotDef s) => new P2(s.X + Lots.GridX / 2, s.Z);

        public override List<P2> DriveIn(SlotDef s)
        {
            var appr = BayApproach(s);
            var path = new List<P2> { new P2(34, StreetLaneZ), new P2(LaneOffset + 3, StreetLaneZ), new P2(LaneOffset, EntranceZ), new P2(LaneOffset, DriveB) };
            AppendUnique(path, RingBetween(new P2(LaneOffset, DriveB), new P2(appr.X, DriveB), DriveL, DriveR, DriveB, DriveT));
            AppendUnique(path, new[] { appr, LotPaths.Center(s) });
            return path;
        }

        public override List<P2> DriveOut(SlotDef s)
        {
            var appr = BayApproach(s);
            var path = new List<P2> { LotPaths.Center(s), appr, new P2(appr.X, DriveB) };
            AppendUnique(path, RingBetween(new P2(appr.X, DriveB), new P2(-LaneOffset, DriveB), DriveL, DriveR, DriveB, DriveT));
            AppendUnique(path, new[] { new P2(-LaneOffset, EntranceZ), new P2(-LaneOffset - 3, StreetLaneZ), new P2(-34, StreetLaneZ) });
            return path;
        }
    }
}
