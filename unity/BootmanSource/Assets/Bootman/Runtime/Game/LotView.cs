using Bootman.Domain;
using UnityEngine;

namespace Bootman.Game
{
    /// <summary>
    /// Builds the Neighborhood Cafe front lot from FrontLot data, following the approved target layout image:
    /// rectangular asphalt lot, centred two-column bay block (accessible + reserved on the cafe-side row),
    /// U-shaped red fire-lane curb with stencils, cafe and patio at the top, two-way entrance and pay sign at the bottom.
    /// TEMPORARY ART: primitive geometry only.
    /// </summary>
    public static class LotView
    {
        const float Line = .12f, Paint = .012f;

        public static Transform Build(Transform parent)
        {
            var root = Shapes.Node("FrontLot", parent, Vector3.zero).transform;
            var asphalt = Mats.Get("#3b3f43", .15f);
            var white = Mats.Get("#f2f0e8", .1f);
            var red = Mats.Get("#d8312b", .2f);
            var concrete = Mats.Get("#c9c2b3", .1f);
            var grass = Mats.Get("#5f7f3a", .05f);
            var curbGrey = Mats.Get("#a9a497", .1f);

            float w = FrontLot.MaxX - FrontLot.MinX, d = FrontLot.MaxZ - FrontLot.MinZ;
            float cx = (FrontLot.MaxX + FrontLot.MinX) / 2, cz = (FrontLot.MaxZ + FrontLot.MinZ) / 2;

            // Ground: grass everywhere, street, sidewalks, lot asphalt
            Shapes.Box("Grass", root, new Vector3(0, -.06f, 2), new Vector3(90, .1f, 80), grass);
            Shapes.Box("Asphalt", root, new Vector3(cx, -.01f, cz), new Vector3(w, .02f, d), asphalt);
            Street(root, asphalt, white);
            Shapes.Box("SidewalkTop", root, new Vector3(0, .06f, FrontLot.MaxZ + 2.2f), new Vector3(w + 6, .12f, 4.4f), concrete);
            float sideW = (w / 2 - FrontLot.EntranceHalfWidth);
            Shapes.Box("SidewalkBottomL", root, new Vector3(FrontLot.MinX + sideW / 2 - 1.5f, .06f, FrontLot.MinZ - 1.5f), new Vector3(sideW + 3, .12f, 3f), concrete);
            Shapes.Box("SidewalkBottomR", root, new Vector3(FrontLot.MaxX - sideW / 2 + 1.5f, .06f, FrontLot.MinZ - 1.5f), new Vector3(sideW + 3, .12f, 3f), concrete);
            Shapes.Box("DrivewayApron", root, new Vector3(0, .0f, FrontLot.MinZ - 1.5f), new Vector3(FrontLot.EntranceHalfWidth * 2, .02f, 3f), asphalt);

            // U-shaped fire lane: red curbs on the left, top and right edges; low grey curb at the bottom.
            Shapes.Box("FireCurbL", root, new Vector3(FrontLot.MinX - .12f, .09f, cz), new Vector3(.25f, .18f, d), red);
            Shapes.Box("FireCurbR", root, new Vector3(FrontLot.MaxX + .12f, .09f, cz), new Vector3(.25f, .18f, d), red);
            Shapes.Box("FireCurbT", root, new Vector3(cx, .09f, FrontLot.MaxZ + .12f), new Vector3(w + .5f, .18f, .25f), red);
            Shapes.Box("CurbBL", root, new Vector3((FrontLot.MinX - FrontLot.EntranceHalfWidth) / 2, .09f, FrontLot.MinZ - .1f), new Vector3(sideW, .18f, .2f), curbGrey);
            Shapes.Box("CurbBR", root, new Vector3((FrontLot.MaxX + FrontLot.EntranceHalfWidth) / 2, .09f, FrontLot.MinZ - .1f), new Vector3(sideW, .18f, .2f), curbGrey);
            // Red fire-lane edge lines painted inside the curb
            Shapes.Box("FireLineL", root, new Vector3(FrontLot.MinX + .25f, Paint, cz), new Vector3(.18f, .01f, d - .4f), red);
            Shapes.Box("FireLineR", root, new Vector3(FrontLot.MaxX - .25f, Paint, cz), new Vector3(.18f, .01f, d - .4f), red);
            Shapes.Box("FireLineT", root, new Vector3(cx, Paint, FrontLot.MaxZ - .25f), new Vector3(w - .4f, .01f, .18f), red);
            var stencil = Mats.Hex("#ff6a5f");
            foreach (var (x, z, yaw) in new[] { (-9.6f, 6f, 90f), (-9.6f, -6f, 90f), (9.6f, 9f, -90f), (9.6f, -7f, -90f), (-5f, 13.6f, 0f), (5f, 13.6f, 0f) })
            {
                Shapes.Text("FireLaneStencil", root, new Vector3(x, Paint * 2, z + .45f), "FIRE LANE", stencil, 1.1f, yaw);
                Shapes.Text("NoParkingStencil", root, new Vector3(x + (yaw == 0 ? 0 : (yaw > 0 ? .9f : -.9f)), Paint * 2, z + (yaw == 0 ? -.45f : .45f)), "NO PARKING", stencil, .9f, yaw);
            }

            BayBlock(root, white);
            Entrance(root, white, concrete);
            Cafe(root, concrete);
            Landscaping(root);
            return root;
        }

        static void BayBlock(Transform root, Material white)
        {
            float l = FrontLot.BlockMinX, r = FrontLot.BlockMaxX, b = FrontLot.BlockMinZ, t = FrontLot.BlockMaxZ, split = FrontLot.RowSplitZ;
            // Outline of the block and the centre divider of the two horizontal columns
            Shapes.Box("BlockLineL", root, new Vector3(l, Paint, (b + t) / 2), new Vector3(Line, .01f, t - b), white);
            Shapes.Box("BlockLineR", root, new Vector3(r, Paint, (b + t) / 2), new Vector3(Line, .01f, t - b), white);
            Shapes.Box("BlockLineT", root, new Vector3(0, Paint, t), new Vector3(r - l, .01f, Line), white);
            Shapes.Box("BlockLineB", root, new Vector3(0, Paint, b), new Vector3(r - l, .01f, Line), white);
            Shapes.Box("Divider", root, new Vector3(0, Paint, (b + split) / 2), new Vector3(Line, .01f, split - b), white);
            for (float z = b + 3f; z < split - .1f; z += 3f)
            {
                Shapes.Box("BayLineL", root, new Vector3(l / 2, Paint, z), new Vector3(-l, .01f, Line), white);
                Shapes.Box("BayLineR", root, new Vector3(r / 2, Paint, z), new Vector3(r, .01f, Line), white);
            }
            Shapes.Box("RowSplit", root, new Vector3(0, Paint, split), new Vector3(r - l, .01f, Line), white);

            // Top row: accessible bay (blue), hatched access aisle, reserved bay (green)
            var blue = Mats.Get("#2f5fb3", .1f); var green = Mats.Get("#2f6b45", .1f);
            float rowMid = (split + t) / 2, rowDepth = t - split - .2f;
            Shapes.Box("AccessibleFill", root, new Vector3(-3.5f, Paint, rowMid), new Vector3(3.6f, .01f, rowDepth), blue);
            Shapes.Text("AccessibleLabel", root, new Vector3(-3.5f, Paint * 3, split + .9f), "ACCESSIBLE", Color.white, .8f, 0);
            Shapes.Box("ReservedFill", root, new Vector3(3.5f, Paint, rowMid), new Vector3(3.6f, .01f, rowDepth), green);
            Shapes.Text("ReservedLabel", root, new Vector3(3.5f, Paint * 3, split + .9f), "RESERVED", Color.white, .8f, 0);
            Shapes.Box("TopRowLineA", root, new Vector3(-1.7f, Paint, rowMid), new Vector3(Line, .01f, t - split), white);
            Shapes.Box("TopRowLineB", root, new Vector3(1.7f, Paint, rowMid), new Vector3(Line, .01f, t - split), white);
            var hatch = Mats.Get("#e9eef7", .1f);
            for (float z = split + 1.0f; z < t - .8f; z += .8f)
                Shapes.Box("AccessAisleHatch", root, new Vector3(0, Paint * 2, z), new Vector3(3.0f, .01f, .14f), hatch, new Vector3(0, 35, 0));

            // Bay numbers and the delivery bay marking
            foreach (var s in FrontLot.Slots)
            {
                if (s.Bay == 0) continue;
                var p = new Vector3(s.X, Paint * 3, s.Z);
                if (s.HeadingDeg == 90f) p.x = l + .55f; else if (s.HeadingDeg == 270f) p.x = r - .55f; else p.z = t - .55f;
                Shapes.Text("Bay" + s.Bay, root, p, s.Bay.ToString(), new Color(1, 1, 1, .85f), .6f, s.HeadingDeg == 180 ? 0 : s.HeadingDeg);
                if (s.Zone == "delivery30")
                    Shapes.Text("DeliveryStencil", root, new Vector3(r - 1.6f, Paint * 3, s.Z), "30 MIN\nDELIVERY", Mats.Hex("#f6c945"), .55f, -90);
            }
        }

        static void Entrance(Transform root, Material white, Material concrete)
        {
            float z0 = FrontLot.MinZ - .5f;
            // Two-way arrows: in-lane (east) points north, out-lane (west) points south
            Arrow(root, new Vector3(FrontLot.LaneOffset, Paint * 2, z0 + 3.2f), 0f, white);
            Arrow(root, new Vector3(-FrontLot.LaneOffset, Paint * 2, z0 + 3.2f), 180f, white);
            Shapes.Box("CentreLine", root, new Vector3(0, Paint, z0 + 1.6f), new Vector3(.12f, .01f, 3.6f), Mats.Get("#f6c945", .1f));

            // Pay station and signs at the right of the entrance
            var sign = Shapes.Node("PaySign", root, new Vector3(FrontLot.EntranceHalfWidth + 2.4f, 0, FrontLot.MinZ - 1.4f)).transform;
            Shapes.Cyl("Post", sign, new Vector3(0, 1.1f, 0), .08f, 2.2f, Mats.Get("#555555", .4f, true));
            Shapes.Box("Board", sign, new Vector3(0, 2.1f, 0), new Vector3(1.5f, 1.1f, .06f), Mats.Get("#1f5a3c", .3f));
            Shapes.Text("SignText", sign, new Vector3(0, 2.15f, -.05f), "PAID\nPARKING\nENTRANCE →", Color.white, .32f, 0, false);
            var kiosk = Shapes.Node("PayStation", root, new Vector3(FrontLot.EntranceHalfWidth + 1.1f, 0, FrontLot.MinZ - 1.2f)).transform;
            Shapes.Box("Body", kiosk, new Vector3(0, .75f, 0), new Vector3(.45f, 1.5f, .35f), Mats.Get("#f2b632", .35f));
            Shapes.Box("Screen", kiosk, new Vector3(0, 1.15f, -.18f), new Vector3(.3f, .25f, .02f), Mats.Get("#1b2a33", .8f));
            var biz = Shapes.Node("CustomerParkingSign", root, new Vector3(FrontLot.EntranceHalfWidth + 3.9f, 0, FrontLot.MinZ - 1.4f)).transform;
            Shapes.Cyl("Post", biz, new Vector3(0, 1f, 0), .08f, 2f, Mats.Get("#555555", .4f, true));
            Shapes.Box("Board", biz, new Vector3(0, 2f, 0), new Vector3(1.1f, 1.4f, .06f), Mats.Get("#c8452f", .3f));
            Shapes.Text("SignText", biz, new Vector3(0, 2f, -.05f), "P\nCUSTOMER\nPARKING\nPAY TO PARK", Color.white, .22f, 0, false);
        }

        static void Arrow(Transform root, Vector3 at, float yaw, Material m)
        {
            var a = Shapes.Node("LaneArrow", root, at, new Vector3(0, yaw, 0)).transform;
            Shapes.Box("Shaft", a, new Vector3(0, 0, -.3f), new Vector3(.22f, .01f, 1.6f), m);
            Shapes.Box("HeadL", a, new Vector3(-.22f, 0, .55f), new Vector3(.2f, .01f, .8f), m, new Vector3(0, 35, 0));
            Shapes.Box("HeadR", a, new Vector3(.22f, 0, .55f), new Vector3(.2f, .01f, .8f), m, new Vector3(0, -35, 0));
        }

        static void Street(Transform root, Material asphalt, Material white)
        {
            Shapes.Box("Street", root, new Vector3(0, -.005f, -22.5f), new Vector3(90, .02f, 9f), Mats.Get("#34373a", .15f));
            var yellow = Mats.Get("#e8c440", .1f);
            Shapes.Box("CentreLineA", root, new Vector3(0, Paint, -22.4f), new Vector3(90, .01f, .1f), yellow);
            Shapes.Box("CentreLineB", root, new Vector3(0, Paint, -22.65f), new Vector3(90, .01f, .1f), yellow);
            Shapes.Box("SidewalkStreetSouth", root, new Vector3(0, .06f, -28f), new Vector3(90, .12f, 2f), Mats.Get("#c9c2b3", .1f));
        }

        static void Cafe(Transform root, Material concrete)
        {
            float z = FrontLot.MaxZ + 4.4f;
            var cafe = Shapes.Node("Cafe", root, new Vector3(0, 0, z)).transform;
            Shapes.Box("Building", cafe, new Vector3(0, 2.2f, 5f), new Vector3(26f, 4.4f, 10f), Mats.Get("#d9cdb6", .15f));
            Shapes.Box("Roof", cafe, new Vector3(0, 4.5f, 5f), new Vector3(26.4f, .2f, 10.4f), Mats.Get("#6f6a63", .2f));
            var glass = Mats.Get(new Color(1f, .82f, .48f), .9f);
            for (int i = -5; i <= 5; i++)
            {
                if (i == 0) continue;
                Shapes.Box("Window", cafe, new Vector3(i * 2.2f, 1.6f, -.02f), new Vector3(1.8f, 2.2f, .05f), glass);
            }
            Shapes.Box("Door", cafe, new Vector3(0, 1.3f, -.03f), new Vector3(1.6f, 2.6f, .06f), Mats.Get("#5a3320", .5f));
            var awning = Mats.Get("#8a4b2a", .3f); // warm brown/orange: original look, not a coffee-chain green
            Shapes.Box("AwningL", cafe, new Vector3(-6.6f, 3.1f, -.6f), new Vector3(11f, .15f, 1.4f), awning, new Vector3(-15, 0, 0));
            Shapes.Box("AwningR", cafe, new Vector3(6.6f, 3.1f, -.6f), new Vector3(11f, .15f, 1.4f), awning, new Vector3(-15, 0, 0));
            Shapes.Box("SignBoard", cafe, new Vector3(0, 3.75f, -.1f), new Vector3(7f, .8f, .12f), Mats.Get("#5a3320", .4f));
            Shapes.Text("SignText", cafe, new Vector3(0, 3.75f, -.2f), FrontLot.Property.ToUpperInvariant(), Color.white, .42f, 0, false);
            // Large board leaning back on the roof edge so the name reads from the patrol camera (same as the other lots)
            {
                const float tilt = 40f, h = 2.1f, size = 1.9f; string name = FrontLot.Property.ToUpperInvariant();
                float w = Mathf.Min(FrontLot.MaxX - FrontLot.MinX, name.Length * size * .40f + 2f);
                float cy = 4.8f + Mathf.Cos(tilt * Mathf.Deg2Rad) * h / 2, bz = 2f + Mathf.Sin(tilt * Mathf.Deg2Rad) * h / 2;
                Shapes.Box("RoofSignFrame", cafe, new Vector3(0, cy - .02f, bz + .06f), new Vector3(w + .3f, h + .3f, .08f), awning, new Vector3(tilt, 0, 0));
                Shapes.Box("RoofSignBoard", cafe, new Vector3(0, cy, bz), new Vector3(w, h, .14f), Mats.Get("#f6ecd6", .3f), new Vector3(tilt, 0, 0));
                var label = Shapes.Text("RoofSignText", cafe, new Vector3(0, cy + .1f, bz - .12f), name, Mats.Hex("#5a3320"), size, 0, false);
                label.transform.localEulerAngles = new Vector3(tilt, 0, 0);
                foreach (var x in new[] { -w / 2 + .6f, w / 2 - .6f })
                    Shapes.Box("RoofSignStrut", cafe, new Vector3(x, 5.05f, bz + .9f), new Vector3(.12f, 1.1f, .12f), Mats.Get("#555555", .4f, true), new Vector3(-25, 0, 0));
            }
            Shapes.Box("RoofUnitA", cafe, new Vector3(-6, 4.9f, 6), new Vector3(1.4f, .8f, 1.4f), Mats.Get("#b8b8b8", .3f, true));
            Shapes.Box("RoofUnitB", cafe, new Vector3(6, 4.9f, 6), new Vector3(1.4f, .8f, 1.4f), Mats.Get("#b8b8b8", .3f, true));

            // Patio tables with umbrellas on the sidewalk
            var umbrella = Mats.Get("#d9822b", .3f); var table = Mats.Get("#4a3b2e", .3f);
            foreach (var x in new[] { -8f, -4.5f, 4.5f, 8f })
            {
                var t = Shapes.Node("PatioTable", root, new Vector3(x, .12f, FrontLot.MaxZ + 2.6f)).transform;
                Shapes.Cyl("Top", t, new Vector3(0, .75f, 0), .9f, .05f, table);
                Shapes.Cyl("Leg", t, new Vector3(0, .38f, 0), .08f, .75f, table);
                Shapes.Cyl("Pole", t, new Vector3(0, 1.3f, 0), .05f, 2.2f, Mats.Get("#dddddd", .5f, true));
                Shapes.Cyl("Canopy", t, new Vector3(0, 2.35f, 0), 2.1f, .12f, umbrella);
                Shapes.Box("ChairA", t, new Vector3(-.75f, .25f, 0), new Vector3(.4f, .5f, .4f), table);
                Shapes.Box("ChairB", t, new Vector3(.75f, .25f, 0), new Vector3(.4f, .5f, .4f), table);
            }
            // Delivery / accessible sign posts at the top curb
            var post = Shapes.Node("DeliverySign", root, new Vector3(9.5f, .12f, FrontLot.MaxZ + .9f)).transform;
            Shapes.Cyl("Post", post, new Vector3(0, 1f, 0), .07f, 2f, Mats.Get("#555555", .4f, true));
            Shapes.Box("Board", post, new Vector3(0, 1.9f, 0), new Vector3(1f, .6f, .05f), Mats.Get("#1f5a3c", .3f));
            Shapes.Text("Text", post, new Vector3(0, 1.9f, -.04f), "DELIVERY\n30 MIN", Color.white, .2f, 0, false);
            var acc = Shapes.Node("AccessibleSign", root, new Vector3(-3.5f, .12f, FrontLot.MaxZ + .9f)).transform;
            Shapes.Cyl("Post", acc, new Vector3(0, 1f, 0), .07f, 2f, Mats.Get("#555555", .4f, true));
            Shapes.Box("Board", acc, new Vector3(0, 1.9f, 0), new Vector3(.6f, .7f, .05f), Mats.Get("#2f5fb3", .3f));
            Shapes.Text("Text", acc, new Vector3(0, 1.9f, -.04f), "PERMIT\nONLY", Color.white, .18f, 0, false);
            // Crosswalk from the entrance aisle to the cafe door
            for (int i = 0; i < 6; i++)
                Shapes.Box("Crosswalk", root, new Vector3(0, Paint, FrontLot.MaxZ - .7f - i * .45f), new Vector3(2.4f, .01f, .22f), Mats.Get("#f2f0e8", .1f));
        }

        static void Landscaping(Transform root)
        {
            var leaf = Mats.Get("#3f6b2a", .05f); var trunk = Mats.Get("#5b4330", .1f); var flower = Mats.Get("#e889a8", .1f); var bush = Mats.Get("#4f7d33", .05f);
            void Tree(float x, float z, float s)
            {
                var t = Shapes.Node("Tree", root, new Vector3(x, 0, z)).transform;
                Shapes.Cyl("Trunk", t, new Vector3(0, 1.2f * s, 0), .3f * s, 2.4f * s, trunk);
                Shapes.Ball("Crown", t, new Vector3(0, 3f * s, 0), new Vector3(2.8f, 2.4f, 2.8f) * s, leaf);
            }
            for (float z = -12; z <= 14; z += 5.2f) { Tree(-15.2f, z, 1f); Tree(15.2f, z + 2.6f, 1.05f); }
            foreach (var x in new[] { -12f, -9.5f, -7f, 7f, 9.5f, 12f })
            {
                var b = Shapes.Ball("Shrub", root, new Vector3(x, .45f, FrontLot.MinZ - 1.3f), new Vector3(1.3f, .9f, 1f), bush);
                Shapes.Ball("Flowers", b.transform, new Vector3(0, .4f, 0), new Vector3(.6f, .35f, .6f), flower);
            }
            // Street lamps
            foreach (var x in new[] { -FrontLot.MaxX - 1f, FrontLot.MaxX + 1f })
            {
                var l = Shapes.Node("StreetLamp", root, new Vector3(x, 0, FrontLot.MinZ - 1.2f)).transform;
                Shapes.Cyl("Pole", l, new Vector3(0, 2.2f, 0), .12f, 4.4f, Mats.Get("#2b2b2b", .4f, true));
                Shapes.Ball("Lamp", l, new Vector3(0, 4.5f, 0), new Vector3(.45f, .3f, .45f), Mats.Get(new Color(1f, .9f, .6f), .9f));
            }
        }
    }
}
