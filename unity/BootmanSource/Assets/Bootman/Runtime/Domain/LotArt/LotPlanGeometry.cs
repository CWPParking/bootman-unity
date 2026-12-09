using System;
using System.Collections.Generic;
using Bootman.Domain;

namespace Bootman.Game.LotArt
{
    /// <summary>
    /// Navigation for a lot built from a LotPlan: the same ring logic as the front lot. Island bays are reached from the
    /// side aisles, a building-side row from the top aisle, and kerbside positions straight from the ring.
    /// Valid only while the slot coordinates in Bootman.Domain.Lots match the plan (see LotPlans.MatchesRules).
    /// </summary>
    public sealed class PlanLotGeometry : LotGeometry
    {
        readonly LotPlan _plan;

        public PlanLotGeometry(LotPlan p)
        {
            _plan = p; Area = p.Area;
            MinX = p.MinX; MaxX = p.MaxX; MinZ = p.MinZ; MaxZ = p.MaxZ;
            VanX = p.VanX; VanZ = p.VanZ; VanHeading = p.VanHeading;
            WalkL = p.WalkL; WalkR = p.WalkR; WalkB = p.WalkB; WalkT = p.WalkT;
            DriveL = p.DriveL; DriveR = p.DriveR; DriveB = p.DriveB; DriveT = p.DriveT;
            LaneOffset = p.LaneOffset; EntranceZ = p.MinZ - .5f; StreetLaneZ = p.StreetLaneZ;
            DriverDoor = new P2(p.DoorX, p.DoorZ);
            Centre = new P2((p.MinX + p.MaxX) / 2, (p.MinZ + p.MaxZ) / 2 + 1.5f);
        }

        protected override List<P2> Approach(P2 p)
        {
            if ((p - VanTrunkStand).Length < .05f) return new List<P2> { p, VanSpur, Nearest(VanSpur, WalkL, WalkR, WalkB, WalkT) };
            // Building-side row: straight down between the cars to the top aisle, then along it to the ring.
            if (p.Z > _plan.TopRowZ) { var a = new P2(p.X, WalkT); return new List<P2> { p, a, Nearest(a, WalkL, WalkR, WalkB, WalkT) }; }
            // Island bays: out sideways through the gap between two rows.
            if (p.X > WalkL && p.X < WalkR && p.Z > WalkB && p.Z < WalkT) return new List<P2> { p, new P2(p.X < 0 ? WalkL : WalkR, p.Z) };
            return new List<P2> { p, Nearest(p, WalkL, WalkR, WalkB, WalkT) };
        }

        protected override P2 BayApproach(SlotDef s)
        {
            var f = LotPaths.Forward(s.HeadingDeg);
            bool alongZ = Math.Abs(f.Z) > .5f;
            if (alongZ && s.Z < _plan.TopRowZ && (s.X < DriveL || s.X > DriveR))   // kerbside on a side aisle: pull in from behind
                return new P2(s.X < 0 ? DriveL : DriveR, Math.Max(DriveB, Math.Min(DriveT, s.Z - 6f * f.Z)));
            if (!alongZ && s.Z > DriveT)                                             // kerbside along the storefront
                return new P2(Math.Max(DriveL, Math.Min(DriveR, s.X - 6f * f.X)), DriveT);
            if (!alongZ) return new P2(f.X > 0 ? DriveL : DriveR, s.Z);              // island column
            return new P2(s.X, DriveT);                                              // building-side row
        }
    }

    public static class LotPlanRules
    {
        /// <summary>True when every position of the plan sits where the rules data says it does.</summary>
        public static bool MatchesRules(LotPlan p)
        {
            if (p == null || Lots.In(p.Area).Count != p.Bays.Count) return false;
            foreach (var b in p.Bays)
            {
                var s = Lots.Get(b.SlotId);
                if (s == null || Math.Abs(s.X - b.X) > .01f || Math.Abs(s.Z - b.Z) > .01f || Math.Abs(s.HeadingDeg - b.Heading) > .5f) return false;
            }
            return true;
        }
    }
}
