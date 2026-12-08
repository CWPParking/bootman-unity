using System;
using System.Collections.Generic;
using Bootman.Domain;
using UnityEngine;

namespace Bootman.Game
{
    /// <summary>
    /// Builds the 3D view of the lot Bootman is patrolling. The front lot is the approved LotView. A lot view registers its
    /// builder here (art thread); a lot without one gets a PLACEHOLDER built from its provisional slot grid and geometry
    /// (asphalt, bay lines, curbs, a name sign) so travel and play work before its art exists.
    /// Only the current lot is built; PatrolDirector destroys the old root when Bootman travels.
    /// </summary>
    public static class LotScenes
    {
        static readonly Dictionary<string, Func<Transform, LotGeometry, Transform>> Builders = new Dictionary<string, Func<Transform, LotGeometry, Transform>>
        {
            { FrontLot.AreaId, (parent, g) => LotView.Build(parent) },
        };

        public static void Register(string area, Func<Transform, LotGeometry, Transform> build) { if (area != null && build != null) Builders[area] = build; }
        public static bool HasApprovedView(string area) => area != null && Builders.ContainsKey(area);

        public static Transform Build(string area, Transform parent)
        {
            var g = LotGeometry.For(area);
            return Builders.TryGetValue(area ?? FrontLot.AreaId, out var b) ? b(parent, g) : Placeholder(area, parent, g);
        }

        /// <summary>TEMPORARY ART for a lot without an approved view.</summary>
        static Transform Placeholder(string area, Transform parent, LotGeometry g)
        {
            var root = Shapes.Node("Lot-" + area, parent, Vector3.zero).transform;
            var asphalt = Mats.Get("#3b3f43", .15f); var white = Mats.Get("#f2f0e8", .1f); var red = Mats.Get("#d8312b", .2f);
            var concrete = Mats.Get("#c9c2b3", .1f); var grass = Mats.Get("#5f7f3a", .05f); var curb = Mats.Get("#a9a497", .1f);
            float w = g.MaxX - g.MinX, d = g.MaxZ - g.MinZ, cx = (g.MaxX + g.MinX) / 2, cz = (g.MaxZ + g.MinZ) / 2;
            Shapes.Box("Grass", root, new Vector3(cx, -.06f, cz), new Vector3(w + 60, .1f, d + 60), grass);
            Shapes.Box("Asphalt", root, new Vector3(cx, -.01f, cz), new Vector3(w, .02f, d), asphalt);
            Shapes.Box("Street", root, new Vector3(cx, -.005f, g.StreetLaneZ), new Vector3(w + 60, .02f, 8f), asphalt);
            Shapes.Box("StreetLine", root, new Vector3(cx, .012f, g.StreetLaneZ), new Vector3(w + 60, .01f, .15f), Mats.Get("#e8c547", .1f));
            Shapes.Box("CurbL", root, new Vector3(g.MinX - .12f, .09f, cz), new Vector3(.25f, .18f, d), curb);
            Shapes.Box("CurbR", root, new Vector3(g.MaxX + .12f, .09f, cz), new Vector3(.25f, .18f, d), curb);
            Shapes.Box("CurbT", root, new Vector3(cx, .09f, g.MaxZ + .12f), new Vector3(w + .5f, .18f, .25f), curb);
            Shapes.Box("Sidewalk", root, new Vector3(cx, .06f, g.MaxZ + 2.2f), new Vector3(w + 6, .12f, 4.4f), concrete);
            float gap = 2 * g.LaneOffset + 2.4f, side = (w - gap) / 2;
            Shapes.Box("CurbBL", root, new Vector3(g.MinX + side / 2, .09f, g.MinZ - .1f), new Vector3(side, .18f, .2f), curb);
            Shapes.Box("CurbBR", root, new Vector3(g.MaxX - side / 2, .09f, g.MinZ - .1f), new Vector3(side, .18f, .2f), curb);
            Shapes.Box("Apron", root, new Vector3(0, 0, (g.MinZ + g.StreetLaneZ) / 2), new Vector3(gap, .02f, g.MinZ - g.StreetLaneZ), asphalt);
            foreach (var slot in Lots.In(area))
            {
                var c = new Vector3(slot.X, .012f, slot.Z); var rot = Quaternion.Euler(0, slot.HeadingDeg, 0);
                var mat = slot.InFireLane ? red : white; float hw = 1.35f, hl = 2.7f;
                Shapes.Box("BayL", root, c + rot * new Vector3(-hw, 0, 0), new Vector3(Line, .01f, hl * 2), mat, rot.eulerAngles);
                Shapes.Box("BayR", root, c + rot * new Vector3(hw, 0, 0), new Vector3(Line, .01f, hl * 2), mat, rot.eulerAngles);
                Shapes.Text("BayNo", root, c + rot * new Vector3(0, .01f, -hl + .5f), slot.InFireLane ? "FIRE LANE" : slot.Bay.ToString(), slot.InFireLane ? Mats.Hex("#ff6a5f") : Mats.Hex("#f2f0e8"), .8f, slot.HeadingDeg);
            }
            var def = Areas.Get(area);
            Shapes.Text("LotSign", root, new Vector3(cx, 3.2f, g.MaxZ + 3.8f), (def?.Detail ?? area).ToUpperInvariant(), Mats.Hex("#f2c14e"), 2.2f, 180f, flat: false);
            return root;
        }

        const float Line = .12f;
    }
}
