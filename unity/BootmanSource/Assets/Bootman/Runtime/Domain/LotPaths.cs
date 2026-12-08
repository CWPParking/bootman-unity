using System;
using System.Collections.Generic;

namespace Bootman.Domain
{
    public struct P2
    {
        public float X, Z;
        public P2(float x, float z) { X = x; Z = z; }
        public static P2 operator +(P2 a, P2 b) => new P2(a.X + b.X, a.Z + b.Z);
        public static P2 operator -(P2 a, P2 b) => new P2(a.X - b.X, a.Z - b.Z);
        public static P2 operator *(P2 a, float k) => new P2(a.X * k, a.Z * k);
        public float Length => (float)Math.Sqrt(X * X + Z * Z);
        public override string ToString() => $"({X:0.##},{Z:0.##})";
    }

    [Serializable]
    public struct CarDims { public float Length, Width, Height, Wheelbase, WheelRadius; }

    /// <summary>Placeholder vehicle proportions shared by geometry, presentation and path tests.</summary>
    public static class VehicleDims
    {
        public static CarDims For(string type)
        {
            switch (type)
            {
                case "hatch": return new CarDims { Length = 4.1f, Width = 1.8f, Height = 1.5f, Wheelbase = 2.55f, WheelRadius = .32f };
                case "suv": return new CarDims { Length = 4.7f, Width = 1.95f, Height = 1.75f, Wheelbase = 2.8f, WheelRadius = .37f };
                case "coupe": return new CarDims { Length = 4.4f, Width = 1.85f, Height = 1.35f, Wheelbase = 2.65f, WheelRadius = .33f };
                case "pickup": return new CarDims { Length = 5.2f, Width = 1.95f, Height = 1.8f, Wheelbase = 3.2f, WheelRadius = .38f };
                default: return new CarDims { Length = 4.5f, Width = 1.85f, Height = 1.45f, Wheelbase = 2.7f, WheelRadius = .33f };
            }
        }
    }

    /// <summary>Walking and driving routes for the front lot. Bootman walks the aisle ring round the bay block;
    /// cars drive the outer fire-lane aisle. All routes are axis-aligned through real gaps between vehicles.</summary>
    public static class LotPaths
    {
        // Walking ring (just outside the bay block) and driving ring (aisle centre line)
        public const float WalkL = -7f, WalkR = 7f, WalkB = -9.6f, WalkT = 11.4f;
        public const float DriveL = -8.0f, DriveR = 8.0f, DriveB = -11.5f, DriveT = 12.9f;
        public const float StreetLaneZ = -21.3f;
        public const float StandOff = .62f; // technician distance outside the tyre

        public static P2 Forward(float headingDeg) { var r = headingDeg * Math.PI / 180; return new P2((float)Math.Sin(r), (float)Math.Cos(r)); }
        public static P2 Left(float headingDeg) { var f = Forward(headingDeg); return new P2(-f.Z, f.X); }

        public static P2 Center(SlotDef s) => new P2(s.X, s.Z);

        /// <summary>Driver-side (US left-hand) wheel centre.</summary>
        public static P2 DriverWheel(SlotDef s, string type, bool front)
        {
            var d = VehicleDims.For(type);
            return Center(s) + Forward(s.HeadingDeg) * (front ? d.Wheelbase / 2 : -d.Wheelbase / 2) + Left(s.HeadingDeg) * (d.Width / 2 - .12f);
        }

        public static P2 KneelPoint(SlotDef s, string type, bool front) => DriverWheel(s, type, front) + Left(s.HeadingDeg) * StandOff;

        public static P2 VanTrunkStand => new P2(FrontLot.VanX, FrontLot.VanZ - VehicleDims.For("hatch").Length / 2 - .8f);
        static readonly P2 VanSpur = new P2(WalkL, FrontLot.VanZ - VehicleDims.For("hatch").Length / 2 - .8f);

        public static P2 DriverWaitPoint(SlotDef s, string type) => KneelPoint(s, type, false) + Forward(s.HeadingDeg) * -1.6f;

        // ---- ring routing ----
        static float Perimeter(float l, float r, float b, float t) => 2 * ((r - l) + (t - b));

        static P2 Nearest(P2 p, float l, float r, float b, float t)
        {
            float x = Math.Max(l, Math.Min(r, p.X)), z = Math.Max(b, Math.Min(t, p.Z));
            bool inside = p.X > l && p.X < r && p.Z > b && p.Z < t;
            if (!inside) return new P2(x, z);
            float dl = p.X - l, dr = r - p.X, db = p.Z - b, dt = t - p.Z, m = Math.Min(Math.Min(dl, dr), Math.Min(db, dt));
            if (m == dl) return new P2(l, p.Z); if (m == dr) return new P2(r, p.Z); if (m == db) return new P2(p.X, b); return new P2(p.X, t);
        }

        // perimeter coordinate, counter-clockwise from bottom-left corner
        static float S(P2 p, float l, float r, float b, float t)
        {
            float w = r - l, h = t - b;
            if (Math.Abs(p.Z - b) < 1e-3f) return p.X - l;
            if (Math.Abs(p.X - r) < 1e-3f) return w + (p.Z - b);
            if (Math.Abs(p.Z - t) < 1e-3f) return w + h + (r - p.X);
            return 2 * w + h + (t - p.Z);
        }

        static List<P2> RingBetween(P2 a, P2 b, float l, float r, float bo, float t)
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

        static void AppendUnique(List<P2> path, IEnumerable<P2> pts)
        { foreach (var p in pts) if (path.Count == 0 || (path[path.Count - 1] - p).Length > 1e-3f) path.Add(p); }

        static List<P2> Approach(P2 p)
        {
            // From a point to the walking ring; the van stand uses a spur that clears the hatchback.
            if ((p - VanTrunkStand).Length < .05f) return new List<P2> { p, VanSpur, Nearest(VanSpur, WalkL, WalkR, WalkB, WalkT) };
            // Top-row (cafe-side) bays are reached from the cafe aisle; the side columns from the side aisles.
            if (p.Z > FrontLot.RowSplitZ && p.Z < WalkT && p.X > WalkL && p.X < WalkR) return new List<P2> { p, new P2(p.X, WalkT) };
            if (p.Z >= FrontLot.BlockMinZ && p.Z <= FrontLot.RowSplitZ && p.X > WalkL && p.X < WalkR) return new List<P2> { p, new P2(p.X < 0 ? WalkL : WalkR, p.Z) };
            return new List<P2> { p, Nearest(p, WalkL, WalkR, WalkB, WalkT) };
        }

        /// <summary>Walking route between two points on the lot (each point must be reachable from the ring along an axis).</summary>
        public static List<P2> Walk(P2 from, P2 to)
        {
            var a = Approach(from); var b = Approach(to); b.Reverse();
            var path = new List<P2>();
            // Same side and directly visible: shortcut when both approach the ring at the same edge and share an axis.
            if (Math.Abs(from.X - to.X) < 1e-3f || Math.Abs(from.Z - to.Z) < 1e-3f)
            {
                if (SameGap(from, to)) { path.Add(from); path.Add(to); return path; }
            }
            AppendUnique(path, a);
            AppendUnique(path, RingBetween(a[a.Count - 1], b[0], WalkL, WalkR, WalkB, WalkT));
            AppendUnique(path, b);
            return path;
        }

        // Points on the same side line of one car (front tyre, rear tyre, driver's wait spot) are joined directly.
        static bool SameGap(P2 a, P2 b) => (a - b).Length < 6.5f;

        public static float Length(List<P2> path) { float d = 0; for (int i = 1; i < path.Count; i++) d += (path[i] - path[i - 1]).Length; return d; }

        public static P2 Sample(List<P2> path, float t, out P2 dir)
        {
            dir = new P2(0, 1);
            if (path.Count == 1) return path[0];
            float total = Length(path), want = Math.Max(0, Math.Min(1, t)) * total;
            for (int i = 1; i < path.Count; i++)
            {
                var seg = path[i] - path[i - 1]; float len = seg.Length;
                if (len < 1e-5f) continue;
                dir = seg * (1 / len);
                if (want <= len || i == path.Count - 1) return path[i - 1] + seg * (Math.Min(len, want) / len);
                want -= len;
            }
            return path[path.Count - 1];
        }

        // ---- driving ----
        static P2 BayApproach(SlotDef s)
        {
            if (s.InFireLane) return new P2(DriveR, s.Z - 7f);
            if (Math.Abs(s.HeadingDeg - 90) < 1) return new P2(DriveL, s.Z);
            if (Math.Abs(s.HeadingDeg - 270) < 1) return new P2(DriveR, s.Z);
            return new P2(s.X, DriveT);
        }

        public static List<P2> DriveIn(SlotDef s)
        {
            var entry = new P2(FrontLot.LaneOffset, DriveB);
            var path = new List<P2> { new P2(34, StreetLaneZ), new P2(FrontLot.LaneOffset + 3, StreetLaneZ), new P2(FrontLot.LaneOffset, -15.5f) };
            var appr = BayApproach(s);
            AppendUnique(path, RingBetween(entry, Nearest(appr, DriveL, DriveR, DriveB, DriveT), DriveL, DriveR, DriveB, DriveT));
            AppendUnique(path, new[] { appr, Center(s) });
            return path;
        }

        public static List<P2> DriveOut(SlotDef s)
        {
            var exit = new P2(-FrontLot.LaneOffset, DriveB);
            var appr = BayApproach(s);
            var path = new List<P2> { Center(s), appr };
            AppendUnique(path, RingBetween(Nearest(appr, DriveL, DriveR, DriveB, DriveT), exit, DriveL, DriveR, DriveB, DriveT));
            AppendUnique(path, new[] { new P2(-FrontLot.LaneOffset, -15.5f), new P2(-FrontLot.LaneOffset - 3, StreetLaneZ), new P2(-34, StreetLaneZ) });
            return path;
        }

        // ---- geometry checks (used by tests) ----
        public static bool SegmentHitsCar(P2 a, P2 b, SlotDef s, string type, float pad)
        {
            var d = VehicleDims.For(type); var f = Forward(s.HeadingDeg); var l = Left(s.HeadingDeg);
            float hl = d.Length / 2 + pad, hw = d.Width / 2 + pad;
            for (int i = 0; i <= 60; i++)
            {
                var p = a + (b - a) * (i / 60f) - Center(s);
                float pf = p.X * f.X + p.Z * f.Z, pl = p.X * l.X + p.Z * l.Z;
                if (Math.Abs(pf) < hl && Math.Abs(pl) < hw) return true;
            }
            return false;
        }
    }
}
