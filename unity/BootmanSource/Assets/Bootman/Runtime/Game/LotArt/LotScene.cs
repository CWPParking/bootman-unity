using System;
using System.Collections.Generic;

namespace Bootman.Game.LotArt
{
    public enum PrimKind { Box, Cyl, Ball, Text }

    /// <summary>One primitive of a lot scene, in the lot's own frame (Unity axes and Euler degrees). Engine-free.</summary>
    public sealed class Prim
    {
        public PrimKind Kind; public string Name, Group, Color, Text;
        public float X, Y, Z, Sx, Sy, Sz, Rx, Ry, Smooth = .1f, TextSize;
        public bool Metallic, Flat;
    }

    public sealed class SceneList
    {
        public readonly List<Prim> Items = new List<Prim>();
        public string Group = "Ground";
        Prim Add(Prim p) { p.Group = Group; Items.Add(p); return p; }
        public Prim Box(string n, float x, float y, float z, float sx, float sy, float sz, string color, float smooth = .1f, float ry = 0, float rx = 0, bool metallic = false)
            => Add(new Prim { Kind = PrimKind.Box, Name = n, X = x, Y = y, Z = z, Sx = sx, Sy = sy, Sz = sz, Color = color, Smooth = smooth, Ry = ry, Rx = rx, Metallic = metallic });
        /// <summary>Upright cylinder: diameter d, length len (tilt with rx).</summary>
        public Prim Cyl(string n, float x, float y, float z, float d, float len, string color, float smooth = .1f, bool metallic = false, float rx = 0, float ry = 0)
            => Add(new Prim { Kind = PrimKind.Cyl, Name = n, X = x, Y = y, Z = z, Sx = d, Sy = len, Sz = d, Color = color, Smooth = smooth, Metallic = metallic, Rx = rx, Ry = ry });
        public Prim Ball(string n, float x, float y, float z, float sx, float sy, float sz, string color, float smooth = .05f)
            => Add(new Prim { Kind = PrimKind.Ball, Name = n, X = x, Y = y, Z = z, Sx = sx, Sy = sy, Sz = sz, Color = color, Smooth = smooth });
        /// <summary>Text painted on the ground (flat) or standing upright facing -Z.</summary>
        public Prim Label(string n, float x, float y, float z, string text, string color, float size, float yaw = 0, bool flat = true)
            => Add(new Prim { Kind = PrimKind.Text, Name = n, X = x, Y = y, Z = z, Text = text, Color = color, TextSize = size, Ry = yaw, Flat = flat });
    }

    /// <summary>
    /// Turns a LotPlan into primitives: ground, fire-lane curbs, bay markings, entrance, the business building and its
    /// props. FIRST-PASS ART: primitive geometry in the same style as the front lot, not authored models.
    /// </summary>
    public static class LotSceneBuilder
    {
        const float Line = .12f, Paint = .012f;
        const string Asphalt = "#3b3f43", White = "#f2f0e8", Red = "#d8312b", Concrete = "#c9c2b3", Grass = "#5f7f3a", CurbGrey = "#a9a497",
            Yellow = "#f6c945", Blue = "#2f5fb3", Green = "#2f6b45", Stencil = "#ff6a5f", PoleGrey = "#555555", Leaf = "#3f6b2a", Trunk = "#5b4330", Bush = "#4f7d33";

        static float Sin(float deg) => (float)Math.Sin(deg * Math.PI / 180);
        static float Cos(float deg) => (float)Math.Cos(deg * Math.PI / 180);

        public static SceneList Build(LotPlan p)
        {
            var s = new SceneList();
            Ground(s, p); Markings(s, p); Islands(s, p); Entrance(s, p);
            s.Group = "Building";
            switch (p.Style) { case "pharmacy": Pharmacy(s, p); break; case "tavernRear": TavernRear(s, p); break; case "market": MarketStore(s, p); break; }
            RoofSign(s, p);
            Landscaping(s, p);
            return s;
        }

        // The patrol camera looks down from the south, so the wall signs are too small and too steep to read on arrival.
        // A large board leaning back on the roof edge carries the business name toward that camera.
        static void RoofSign(SceneList s, LotPlan p)
        {
            string board = p.Style == "pharmacy" ? "#ffffff" : p.Style == "market" ? "#2f6b45" : "#1c1412";
            string ink = p.Style == "pharmacy" ? "#1f8a8a" : p.Style == "market" ? "#f4efe0" : "#f1d9a0";
            float top = p.Style == "tavernRear" ? 5.8f : p.Style == "market" ? 5.2f : 4.8f, z = p.MaxZ + 6.4f;
            string text = p.Property.ToUpperInvariant(); const float size = 1.9f, tilt = 40f;
            float w = Math.Min(p.MaxX - p.MinX, text.Length * size * .40f + 2f), h = 2.1f;
            float cy = top + .2f + Cos(tilt) * h / 2, cz = z + Sin(tilt) * h / 2;
            s.Box("RoofSignBoard", 0, cy, cz, w, h, .14f, board, .3f, 0, tilt);
            s.Box("RoofSignFrame", 0, cy - .02f, cz + .06f, w + .3f, h + .3f, .08f, p.Style == "pharmacy" ? "#1f8a8a" : "#c0241f", .3f, 0, tilt);
            s.Label("RoofSignText", 0, cy + .1f, cz - .12f, text, ink, size, 0, false).Rx = tilt;
            foreach (var x in new[] { -w / 2 + .6f, w / 2 - .6f }) s.Box("RoofSignStrut", x, top + .45f, cz + .9f, .12f, 1.1f, .12f, PoleGrey, .4f, 0, -25, true);
        }

        static void Ground(SceneList s, LotPlan p)
        {
            s.Group = "Ground";
            float w = p.MaxX - p.MinX, d = p.MaxZ - p.MinZ, cx = (p.MaxX + p.MinX) / 2, cz = (p.MaxZ + p.MinZ) / 2, e = p.EntranceHalfWidth;
            s.Box("Grass", 0, -.06f, cz + 1.5f, 96, .1f, d + 52, Grass, .05f);
            s.Box("Asphalt", cx, -.01f, cz, w, .02f, d, Asphalt, .15f);
            float sz = p.MinZ - 7.5f;
            s.Box("Street", 0, -.005f, sz, 96, .02f, 9f, "#34373a", .15f);
            s.Box("CentreLineA", 0, Paint, sz + .1f, 96, .01f, .1f, "#e8c440");
            s.Box("CentreLineB", 0, Paint, sz - .15f, 96, .01f, .1f, "#e8c440");
            s.Box("SidewalkStreetSouth", 0, .06f, sz - 5.5f, 96, .12f, 2f, Concrete);
            s.Box("SidewalkTop", 0, .06f, p.MaxZ + 2.2f, w + 6, .12f, 4.4f, Concrete);
            float side = w / 2 - e;
            s.Box("SidewalkBottomL", p.MinX + side / 2 - 1.5f, .06f, p.MinZ - 1.5f, side + 3, .12f, 3f, Concrete);
            s.Box("SidewalkBottomR", p.MaxX - side / 2 + 1.5f, .06f, p.MinZ - 1.5f, side + 3, .12f, 3f, Concrete);
            s.Box("DrivewayApron", 0, 0, p.MinZ - 1.5f, e * 2, .02f, 3f, Asphalt, .15f);

            s.Box("FireCurbL", p.MinX - .12f, .09f, cz, .25f, .18f, d, Red, .2f);
            s.Box("FireCurbR", p.MaxX + .12f, .09f, cz, .25f, .18f, d, Red, .2f);
            s.Box("FireCurbT", cx, .09f, p.MaxZ + .12f, w + .5f, .18f, .25f, p.TopStencils ? Red : CurbGrey, .2f);
            s.Box("CurbBL", (p.MinX - e) / 2, .09f, p.MinZ - .1f, side, .18f, .2f, CurbGrey);
            s.Box("CurbBR", (p.MaxX + e) / 2, .09f, p.MinZ - .1f, side, .18f, .2f, CurbGrey);
            s.Box("FireLineL", p.MinX + .25f, Paint, cz, .18f, .01f, d - .4f, Red, .2f);
            s.Box("FireLineR", p.MaxX - .25f, Paint, cz, .18f, .01f, d - .4f, Red, .2f);
            if (p.TopStencils) s.Box("FireLineT", cx, Paint, p.MaxZ - .25f, w - .4f, .01f, .18f, Red, .2f);
            foreach (var z in p.StencilZ)
            {
                FireStencil(s, p.MinX + 2.2f, z, 90f); FireStencil(s, p.MaxX - 2.2f, z, -90f);
            }
            if (p.TopStencils) { FireStencil(s, -7f, p.MaxZ - 2.2f, 0f); if (p.Style != "market") FireStencil(s, 7f, p.MaxZ - 2.2f, 0f); }
        }

        // Two painted lines read from inside the lot; the first line sits nearer the curb.
        static void FireStencil(SceneList s, float x, float z, float yaw)
        {
            float ox = yaw == 0 ? 0 : yaw > 0 ? -.45f : .45f, oz = yaw == 0 ? .45f : 0;
            s.Label("FireLaneStencil", x + ox, Paint * 2, z + oz, "FIRE LANE", Stencil, 1.1f, yaw);
            s.Label("NoParkingStencil", x - ox, Paint * 2, z - oz, "NO PARKING", Stencil, .9f, yaw);
        }

        static void Markings(SceneList s, LotPlan p)
        {
            s.Group = "Markings";
            foreach (var b in p.Bays)
            {
                float fx = Sin(b.Heading), fz = Cos(b.Heading), lx = -fz, lz = fx; // forward and left on the ground
                float yaw = Math.Abs(b.Heading - 180f) < 1 ? 0 : b.Heading;
                if (b.FireLane)
                {
                    // A position inside the fire lane: no bay, only the red cross-hatching the car is standing on.
                    for (float t = -2.4f; t <= 2.41f; t += 1.2f)
                        s.Box("FireHatch", b.X + fx * t, Paint * 1.5f, b.Z + fz * t, 2.3f, .01f, .14f, Red, .2f, b.Heading + 40);
                    continue;
                }
                s.Box("BayLine", b.X + lx * b.Width / 2, Paint, b.Z + lz * b.Width / 2, Line, .01f, b.Depth, White, .1f, b.Heading);
                s.Box("BayLine", b.X - lx * b.Width / 2, Paint, b.Z - lz * b.Width / 2, Line, .01f, b.Depth, White, .1f, b.Heading);
                s.Box("BayEnd", b.X + fx * b.Depth / 2, Paint, b.Z + fz * b.Depth / 2, b.Width + Line, .01f, Line, White, .1f, b.Heading);
                float nx = b.X - fx * (b.Depth / 2 - .55f), nz = b.Z - fz * (b.Depth / 2 - .55f);
                float tx = b.X + fx * (b.Depth / 2 - 1.0f), tz = b.Z + fz * (b.Depth / 2 - 1.0f);
                string fill = b.Zone == "accessible" ? Blue : b.Zone == "reserved" ? Green : null;
                if (fill != null) s.Box(b.Zone + "Fill", b.X, Paint * .8f, b.Z, b.Width - .3f, .01f, b.Depth - .3f, fill, .1f, b.Heading);
                s.Label("Bay" + b.Bay, nx, Paint * 3, nz, b.Bay.ToString(), "#ffffff", .6f, yaw);
                string text = b.Zone == "accessible" ? "PERMIT" : b.Zone == "reserved" ? "RESERVED" : b.Zone == "delivery30" ? "30 MIN" : b.Zone == "delivery" ? "DELIVERY" : null;
                if (text != null) s.Label(b.Zone + "Label", tx, Paint * 3, tz, text, fill != null ? "#ffffff" : Yellow, .5f, yaw);
                if (b.Zone == "delivery" || b.Zone == "delivery30")
                    for (float t = -1.2f; t <= 1.21f; t += .8f)
                        s.Box("DeliveryHatch", b.X + fx * t, Paint * 1.5f, b.Z + fz * t, b.Width - .5f, .01f, .12f, Yellow, .1f, b.Heading + 35);
            }
        }

        static void Islands(SceneList s, LotPlan p)
        {
            s.Group = "Islands";
            foreach (var i in p.Islands)
            {
                float cx = (i.MinX + i.MaxX) / 2, cz = (i.MinZ + i.MaxZ) / 2, w = i.MaxX - i.MinX, d = i.MaxZ - i.MinZ;
                if (i.Kind == "planter")
                {
                    s.Box("PlanterCurb", cx, .09f, cz, w, .18f, d, CurbGrey);
                    s.Box("PlanterSoil", cx, .19f, cz, w - .3f, .04f, d - .3f, "#6b5138", .05f);
                    int n = Math.Max(2, (int)(d / 4.5f));
                    for (int k = 0; k < n; k++)
                    {
                        float z = i.MinZ + d * (k + .5f) / n;
                        Tree(s, cx, z, .8f);
                        s.Ball("Shrub", cx, .45f, z + d / n / 2 - .5f, 1.1f, .7f, 1.1f, Bush);
                        s.Ball("Flowers", cx, .62f, z - d / n / 2 + .9f, .8f, .45f, .8f, "#e889a8");
                    }
                    s.Box("Bench", cx, .36f, i.MinZ - .7f, 1.5f, .08f, .45f, "#8a6a48", .2f);
                    s.Box("BenchLegs", cx, .16f, i.MinZ - .7f, 1.3f, .32f, .08f, PoleGrey, .3f, 0, 0, true);
                }
                else if (i.Kind == "hatch")
                {
                    s.Box("HatchLine", cx, Paint, i.MaxZ, w, .01f, Line, White); s.Box("HatchLine", i.MaxX, Paint, cz, Line, .01f, d, White);
                    s.Box("HatchLine", cx, Paint, i.MinZ, w, .01f, Line, White);
                    for (float x = i.MinX + .7f; x < i.MaxX - .3f; x += .9f) s.Box("NoParkHatch", x, Paint * 1.5f, cz, .14f, .01f, d * 1.05f, Yellow, .1f, 35);
                    Lamp(s, cx, cz);
                    s.Box("LampBase", cx, .3f, cz, .6f, .6f, .6f, Concrete);
                }
                else if (i.Kind == "corral")
                {
                    s.Box("CorralPad", cx, Paint, cz, w, .01f, d, "#4a4f54", .15f);
                    foreach (var x in new[] { i.MinX, cx, i.MaxX }) s.Box("CorralRail", x, .55f, cz, .07f, .07f, d, "#c9ced3", .5f, 0, 0, true);
                    foreach (var x in new[] { i.MinX, cx, i.MaxX }) foreach (var z in new[] { i.MinZ, i.MaxZ }) s.Cyl("CorralPost", x, .28f, z, .07f, .56f, "#c9ced3", .5f, true);
                    s.Box("CorralSign", cx, 1.5f, i.MaxZ, 1.5f, .45f, .05f, Green, .3f);
                    s.Label("CorralText", cx, 1.5f, i.MaxZ - .04f, "RETURN CARTS HERE", "#ffffff", .16f, 0, false);
                    s.Cyl("CorralSignPost", cx, .75f, i.MaxZ, .06f, 1.5f, PoleGrey, .4f, true);
                    for (int k = 0; k < 3; k++) Cart(s, i.MinX + w * .25f, i.MaxZ - .6f - k * .45f);
                    Cart(s, i.MinX + w * .75f, i.MaxZ - .7f);
                }
            }
        }

        static void Cart(SceneList s, float x, float z)
        {
            s.Box("CartBasket", x, .62f, z, .55f, .4f, .8f, "#b9c0c6", .5f, 0, 0, true);
            s.Box("CartHandle", x, .95f, z - .42f, .55f, .05f, .05f, Green, .3f);
            s.Box("CartFrame", x, .22f, z, .5f, .06f, .8f, "#8d949a", .5f, 0, 0, true);
        }

        static void Entrance(SceneList s, LotPlan p)
        {
            s.Group = "Entrance";
            float z0 = p.MinZ - .5f, e = p.EntranceHalfWidth;
            Arrow(s, p.LaneOffset, z0 + 3.2f, 0f); Arrow(s, -p.LaneOffset, z0 + 3.2f, 180f);
            s.Box("CentreLine", 0, Paint, z0 + 1.6f, .12f, .01f, 3.6f, Yellow);
            Sign(s, e + 2.4f, p.MinZ - 1.4f, 2.1f, 1.5f, 1.1f, "#1f5a3c", "PAID\nPARKING\nENTRANCE", .3f);
            s.Box("PayStationBody", e + 1.1f, .75f, p.MinZ - 1.2f, .45f, 1.5f, .35f, "#f2b632", .35f);
            s.Box("PayStationScreen", e + 1.1f, 1.15f, p.MinZ - 1.38f, .3f, .25f, .02f, "#1b2a33", .8f);
            Sign(s, e + 3.9f, p.MinZ - 1.4f, 2f, 1.5f, 1.4f, "#c8452f", "P\n" + p.Name.ToUpperInvariant() + "\nPAY TO PARK", .2f);
            Lamp(s, p.MinX - 1f, p.MinZ - 1.2f); Lamp(s, p.MaxX + 1f, p.MinZ - 1.2f);
        }

        static void Sign(SceneList s, float x, float z, float boardY, float bw, float bh, string color, string text, float size)
        {
            s.Cyl("SignPost", x, boardY / 2, z, .08f, boardY, PoleGrey, .4f, true);
            s.Box("SignBoard", x, boardY, z, bw, bh, .06f, color, .3f);
            s.Label("SignText", x, boardY, z - .05f, text, "#ffffff", size, 0, false);
        }

        static void Arrow(SceneList s, float x, float z, float yaw)
        {
            float k = yaw == 0 ? 1 : -1;
            s.Box("ArrowShaft", x, Paint * 2, z - .3f * k, .22f, .01f, 1.6f, White);
            s.Box("ArrowHeadL", x - .22f * k, Paint * 2, z + .55f * k, .2f, .01f, .8f, White, .1f, yaw + 35);
            s.Box("ArrowHeadR", x + .22f * k, Paint * 2, z + .55f * k, .2f, .01f, .8f, White, .1f, yaw - 35);
        }

        static void Lamp(SceneList s, float x, float z)
        {
            s.Cyl("LampPole", x, 2.2f, z, .12f, 4.4f, "#2b2b2b", .4f, true);
            s.Ball("LampHead", x, 4.5f, z, .45f, .3f, .45f, "#ffe699", .9f);
        }

        static void Tree(SceneList s, float x, float z, float k)
        {
            s.Cyl("TreeTrunk", x, 1.2f * k, z, .3f * k, 2.4f * k, Trunk);
            s.Ball("TreeCrown", x, 3f * k, z, 2.8f * k, 2.4f * k, 2.8f * k, Leaf);
        }

        static void Landscaping(SceneList s, LotPlan p)
        {
            s.Group = "Landscaping";
            if (p.Style != "tavernRear")
                for (float z = p.MinZ + 3; z <= p.MaxZ - 2; z += 5.2f) { Tree(s, p.MinX - 3.2f, z, 1f); Tree(s, p.MaxX + 3.2f, z + 2.6f, 1.05f); }
            float e = p.EntranceHalfWidth;
            for (float x = e + 6.2f; x < p.MaxX + .5f; x += 2.5f)
                foreach (var k in new[] { -1f, 1f })
                {
                    if (k > 0 && x < e + 5f) continue;
                    s.Ball("Shrub", x * k, .45f, p.MinZ - 2.2f, 1.3f, .9f, 1f, Bush);
                    s.Ball("Flowers", x * k, .85f, p.MinZ - 2.2f, .6f, .35f, .6f, p.Style == "market" ? "#f0b93a" : "#e889a8");
                }
        }

        // ---------- Corner Care Pharmacy ----------
        static void Pharmacy(SceneList s, LotPlan p)
        {
            float z = p.MaxZ + 4.4f, w = p.MaxX - p.MinX + 2f; const string teal = "#1f8a8a", wall = "#eef0ec";
            s.Box("Building", 0, 2.3f, z + 5, w, 4.6f, 10, wall, .15f);
            s.Box("Roof", 0, 4.7f, z + 5, w + .4f, .2f, 10.4f, "#7d8288", .2f);
            s.Box("TealBand", 0, 4.05f, z - .06f, w, .7f, .12f, teal, .3f);
            s.Box("BaseBand", 0, .3f, z - .04f, w, .6f, .08f, "#b9bdb8", .15f);
            for (int i = -5; i <= 5; i++)
                if (Math.Abs(i) > 1) s.Box("Window", i * 2.4f, 1.9f, z - .02f, 1.9f, 2f, .05f, "#9fc7da", .9f);
            s.Box("DoorFrame", 0, 1.45f, z - .03f, 3.6f, 2.9f, .08f, "#d9dedb", .3f);
            s.Box("DoorGlassL", -.85f, 1.3f, z - .08f, 1.55f, 2.5f, .04f, "#8fbfd6", .9f);
            s.Box("DoorGlassR", .85f, 1.3f, z - .08f, 1.55f, 2.5f, .04f, "#8fbfd6", .9f);
            s.Box("EntryCanopy", 0, 3.15f, z - 1f, 5f, .18f, 2f, teal, .3f);
            s.Cyl("CanopyPostL", -2.3f, 1.6f, z - 1.85f, .12f, 3.1f, "#d9dedb", .4f, true);
            s.Cyl("CanopyPostR", 2.3f, 1.6f, z - 1.85f, .12f, 3.1f, "#d9dedb", .4f, true);
            s.Box("SignBoard", 0, 4.05f, z - .16f, 9.5f, .62f, .1f, "#ffffff", .3f);
            s.Label("SignText", .5f, 4.05f, z - .24f, p.Property.ToUpperInvariant(), teal, .5f, 0, false);
            // Plain medical cross (generic symbol, not a brand mark)
            s.Box("CrossV", -4.2f, 4.05f, z - .24f, .16f, .48f, .04f, "#2f9a55", .3f);
            s.Box("CrossH", -4.2f, 4.05f, z - .24f, .48f, .16f, .04f, "#2f9a55", .3f);
            // Prescription pick-up window with its own canopy on the east end
            float px = p.MaxX - 3.2f;
            s.Box("PickupCanopy", px, 3f, z - 1.1f, 4.2f, .16f, 2.2f, teal, .3f);
            s.Box("PickupWindow", px, 1.6f, z - .04f, 1.6f, 1.2f, .06f, "#8fbfd6", .9f);
            s.Box("PickupShelf", px, .98f, z - .2f, 1.8f, .06f, .4f, "#d9dedb", .3f);
            s.Label("PickupText", px, 2.55f, z - .08f, "PRESCRIPTION PICK-UP", teal, .2f, 0, false);
            s.Box("RoofUnitA", -6, 5.2f, z + 6, 1.4f, .8f, 1.4f, "#b8b8b8", .3f, 0, 0, true);
            s.Box("RoofUnitB", 5, 5.2f, z + 6, 2f, .8f, 1.4f, "#b8b8b8", .3f, 0, 0, true);
            // Sidewalk furniture: benches, planters, a permit sign for each accessible bay row
            foreach (var x in new[] { -8f, -5.5f, 5.5f })
            {
                s.Box("Bench", x, .5f, p.MaxZ + 3.6f, 1.6f, .08f, .45f, "#8a6a48", .2f);
                s.Box("BenchLegs", x, .3f, p.MaxZ + 3.6f, 1.4f, .36f, .08f, PoleGrey, .3f, 0, 0, true);
            }
            foreach (var x in new[] { -3.2f, 3.2f, -10.5f })
            {
                s.Box("PlanterBox", x, .42f, p.MaxZ + 3.5f, .8f, .6f, .8f, "#8d8f8a", .15f);
                s.Ball("PlanterShrub", x, .95f, p.MaxZ + 3.5f, .85f, .7f, .85f, Bush);
            }
            // Low hedges give the lot its courtyard edge
            float cz = (p.MinZ + p.MaxZ) / 2, d = p.MaxZ - p.MinZ;
            s.Box("HedgeL", p.MinX - 1.1f, .5f, cz, .9f, 1f, d - 1, "#44702f", .05f);
            s.Box("HedgeR", p.MaxX + 1.1f, .5f, cz, .9f, 1f, d - 1, "#44702f", .05f);
        }

        // ---------- Red Door Tavern and Bar, rear ----------
        static void TavernRear(SceneList s, LotPlan p)
        {
            float z = p.MaxZ + 4.4f, w = p.MaxX - p.MinX + 2f; const string brick = "#7a3b2e", dark = "#4b2a22";
            s.Box("Building", 0, 2.7f, z + 5, w, 5.4f, 10, brick, .1f);
            s.Box("Parapet", 0, 5.55f, z + .2f, w + .2f, .5f, .5f, dark, .1f);
            s.Box("Roof", 0, 5.45f, z + 5, w, .1f, 10, "#3a3a3c", .1f);
            for (float y = .9f; y < 5.2f; y += .9f) s.Box("BrickCourse", 0, y, z - .01f, w, .03f, .03f, "#693226", .1f);
            // The red rear door, lit from above
            s.Box("DoorFrame", 0, 1.3f, z - .04f, 1.5f, 2.6f, .1f, "#2a1a16", .3f);
            s.Box("RedDoor", 0, 1.22f, z - .09f, 1.2f, 2.35f, .06f, "#c0241f", .55f);
            s.Ball("DoorKnob", .42f, 1.15f, z - .14f, .1f, .1f, .1f, "#d6b25e", .8f);
            s.Box("DoorLampArm", 0, 2.95f, z - .2f, .1f, .08f, .4f, "#2b2b2b", .4f, 0, 0, true);
            s.Ball("DoorLamp", 0, 2.85f, z - .4f, .32f, .26f, .32f, "#ffd27a", .9f);
            s.Box("DoorStep", 0, .2f, z - .7f, 2.4f, .16f, 1.4f, Concrete);
            s.Box("SignBoard", 0, 3.9f, z - .08f, 6.6f, 1f, .1f, "#1c1412", .4f);
            s.Label("SignText", 0, 4.08f, z - .16f, p.Property.ToUpperInvariant(), "#f1d9a0", .55f, 0, false);
            s.Label("SignSub", 0, 3.62f, z - .16f, "REAR ENTRANCE", "#e2574c", .34f, 0, false);
            foreach (var x in new[] { -6.5f, -3.5f, 3.5f }) s.Box("HighWindow", x, 3.6f, z - .03f, 1.5f, .7f, .06f, "#f0c36a", .9f);
            // Loading dock with a roll-up door by the delivery bays
            float dx = 9.4f;
            s.Box("DockPlatform", dx, .6f, z - 1.1f, 5.4f, 1.0f, 2.2f, Concrete);
            s.Box("DockBumperL", dx - 1.8f, .75f, z - 2.25f, .3f, .5f, .12f, "#222222", .1f);
            s.Box("DockBumperR", dx + 1.8f, .75f, z - 2.25f, .3f, .5f, .12f, "#222222", .1f);
            s.Box("RollDoor", dx, 2.55f, z - .04f, 3.6f, 2.9f, .08f, "#9aa0a6", .4f, 0, 0, true);
            for (float y = 1.4f; y < 3.9f; y += .35f) s.Box("RollSlat", dx, y, z - .09f, 3.6f, .03f, .02f, "#7d848b", .4f, 0, 0, true);
            s.Box("DockStairs", dx - 3.2f, .3f, z - 1.1f, 1f, .5f, 1.4f, Concrete);
            s.Label("DockText", dx, 4.3f, z - .06f, "DELIVERIES", "#f1d9a0", .26f, 0, false);
            foreach (var (kx, kz, ky) in new[] { (7.6f, -1.3f, 1.45f), (8.2f, -1.3f, 1.45f), (7.9f, -1.3f, 2.1f) })
                s.Cyl("Keg", kx, ky, z + kz, .5f, .62f, "#c3c8cc", .7f, true);
            // Fenced bin store at the west end
            float bx = -10.2f, bz = p.MaxZ + 2.6f;
            s.Box("BinFenceBack", bx, 1f, bz + 1.6f, 5.2f, 1.9f, .1f, "#8a6a48", .1f);
            s.Box("BinFenceL", bx - 2.6f, 1f, bz + .2f, .1f, 1.9f, 2.9f, "#8a6a48", .1f);
            s.Box("BinFenceR", bx + 2.6f, 1f, bz + .2f, .1f, 1.9f, 2.9f, "#8a6a48", .1f);
            foreach (var x in new[] { bx - 1.2f, bx + 1.2f })
            {
                s.Box("Dumpster", x, .8f, bz + .5f, 1.9f, 1.25f, 1.4f, "#2f6b45", .3f);
                s.Box("DumpsterLid", x, 1.5f, bz + .45f, 2f, .1f, 1.5f, "#22262a", .3f, 0, -6);
            }
            s.Box("CrateStack", bx + 3.4f, .52f, bz + 1f, .7f, .8f, .5f, "#b98a4e", .1f);
            s.Box("CrateStack", bx + 3.4f, 1.12f, bz + 1f, .6f, .4f, .5f, "#a77a40", .1f);
            // Roof plant: kitchen extract and condensers
            s.Cyl("ExtractStack", -4f, 6.2f, z + 3f, .7f, 1.6f, "#a9afb5", .5f, true);
            s.Box("Condenser", 4f, 5.95f, z + 4f, 2.2f, 1f, 1.4f, "#b8b8b8", .3f, 0, 0, true);
            // Timber fences close the lot's sides
            float cz = (p.MinZ + p.MaxZ) / 2, d = p.MaxZ - p.MinZ;
            s.Box("FenceL", p.MinX - 1f, .95f, cz, .12f, 1.9f, d, "#8a6a48", .1f);
            s.Box("FenceR", p.MaxX + 1f, .95f, cz, .12f, 1.9f, d, "#8a6a48", .1f);
            for (float fz = p.MinZ + 1; fz < p.MaxZ; fz += 3f)
            { s.Box("FencePost", p.MinX - 1f, 1.05f, fz, .2f, 2.1f, .2f, "#6f5338", .1f); s.Box("FencePost", p.MaxX + 1f, 1.05f, fz, .2f, 2.1f, .2f, "#6f5338", .1f); }
            Sign(s, -1.45f, p.MaxZ + .9f, 1.9f, .7f, .7f, Blue, "PERMIT\nONLY", .16f);
            Sign(s, -8.7f, p.MaxZ + .9f, 1.9f, 1f, .6f, Green, "RESERVED\nSTAFF", .16f);
            Sign(s, 8.7f, p.MaxZ + .9f, 1.9f, 1f, .6f, "#1f5a3c", "DELIVERY\nONLY", .16f);
        }

        // ---------- Harvest Lane Market ----------
        static void MarketStore(SceneList s, LotPlan p)
        {
            float z = p.MaxZ + 4.4f, w = p.MaxX - p.MinX + 2f; const string wall = "#e8dcc0", green = "#2f6b45", cream = "#f4efe0";
            s.Box("Building", 0, 2.5f, z + 5, w, 5f, 10, wall, .15f);
            s.Box("Roof", 0, 5.1f, z + 5, w + .4f, .2f, 10.4f, "#6f6a63", .2f);
            s.Box("Gable", 0, 5.7f, z + .1f, 10f, 1.4f, .3f, green, .3f);
            s.Label("SignText", 0, 5.7f, z - .1f, p.Property.ToUpperInvariant(), cream, .52f, 0, false);
            for (int i = -4; i <= 4; i++)
                if (i != 0) s.Box("Storefront", i * 2.7f, 1.6f, z - .02f, 2.3f, 2.6f, .05f, "#a9cfd9", .9f);
            s.Box("DoorFrame", 0, 1.5f, z - .03f, 2.6f, 3f, .08f, "#f1ece0", .3f);
            s.Box("DoorGlassL", -.6f, 1.35f, z - .08f, 1.1f, 2.6f, .04f, "#8fbfd6", .9f);
            s.Box("DoorGlassR", .6f, 1.35f, z - .08f, 1.1f, 2.6f, .04f, "#8fbfd6", .9f);
            // Striped awning along the whole storefront
            int stripes = (int)(w / 1.2f);
            for (int i = 0; i < stripes; i++)
                s.Box("AwningStripe", -w / 2 + (i + .5f) * (w / stripes), 3.45f, z - .8f, w / stripes, .12f, 1.8f, i % 2 == 0 ? green : cream, .3f, 0, -14);
            // Produce stands and pumpkins on the sidewalk
            string[] fruit = { "#e2622b", "#c9302c", "#e8c440", "#6aa84f" };
            int f = 0;
            foreach (var x in new[] { -9f, -6.2f, -3.6f, 7.5f, 10f })
            {
                s.Box("StandLegs", x, .35f, p.MaxZ + 3.4f, 1.7f, .7f, .8f, "#8a6a48", .1f);
                s.Box("StandTray", x, .78f, p.MaxZ + 3.35f, 1.9f, .14f, 1f, "#b98a4e", .1f, 0, -12);
                for (int k = -2; k <= 2; k++)
                    s.Ball("Produce", x + k * .34f, .95f, p.MaxZ + 3.3f + (k % 2) * .16f, .32f, .3f, .32f, fruit[(f + (k + 2) / 2) % fruit.Length], .3f);
                f++;
            }
            s.Box("CartBay", 3.6f, .5f, p.MaxZ + 3.7f, 2.2f, .06f, .9f, "#b9c0c6", .5f, 0, 0, true);
            Cart(s, 3.1f, p.MaxZ + 3.6f); Cart(s, 4.1f, p.MaxZ + 3.6f);
            Sign(s, 9.2f, p.MaxZ + .9f, 1.9f, 1.1f, .6f, "#1f5a3c", "LOADING\n30 MIN", .17f);
            // The loading bay sits on a yellow kerb, not the red fire-lane kerb
            s.Box("LoadingCurb", 5f, .095f, p.MaxZ + .12f, 6.2f, .19f, .27f, Yellow, .2f);
            s.Box("LoadingLine", 5f, Paint * 1.2f, p.MaxZ - .25f, 6.2f, .01f, .2f, Yellow, .2f);
            Sign(s, -9.6f, p.MaxZ + .9f, 1.9f, .7f, .7f, Blue, "PERMIT\nONLY", .16f);
            s.Box("RoofUnitA", -5, 5.6f, z + 6, 1.6f, .8f, 1.4f, "#b8b8b8", .3f, 0, 0, true);
            s.Box("RoofUnitB", 6, 5.6f, z + 6, 1.6f, .8f, 1.4f, "#b8b8b8", .3f, 0, 0, true);
        }
    }
}
