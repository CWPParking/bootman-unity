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

    /// <summary>Geometry helpers shared by every lot, plus front-lot defaults for the routing calls (kept for existing
    /// callers and tests). Per-lot routing lives on <see cref="LotGeometry"/>: use LotGeometry.For(area).</summary>
    public static class LotPaths
    {
        // Front-lot rings, kept as constants for callers that predate LotGeometry.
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
        public static P2 DriverWaitPoint(SlotDef s, string type) => KneelPoint(s, type, false) + Forward(s.HeadingDeg) * -1.6f;

        // Front-lot routing (LotGeometry.Front).
        public static P2 VanTrunkStand => LotGeometry.Front.VanTrunkStand;
        public static List<P2> Walk(P2 from, P2 to) => LotGeometry.Front.Walk(from, to);
        /// <summary>Drive-in route on the slot's own lot.</summary>
        public static List<P2> DriveIn(SlotDef s) => LotGeometry.For(s.Area).DriveIn(s);
        public static List<P2> DriveOut(SlotDef s) => LotGeometry.For(s.Area).DriveOut(s);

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
