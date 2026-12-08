using System;
using System.Collections.Generic;

namespace Bootman.Game.Art
{
    /// <summary>
    /// Parked-car models built from smooth lofted sections: painted body, tinted greenhouse, roof and pillars, chrome
    /// belt line, lamps, mirrors and ten-spoke alloy wheels (after sedan-two-clamps-cutout / clamp-on-alloy-wheel-closeup).
    /// FIRST-PASS GENERATED ART: procedural meshes with no brand styling, not artist models.
    /// Local frame: origin on the ground under the centre, +Z forward, driver side at -X.
    /// </summary>
    public static class CarModel
    {
        public const string Paint = "paint", Glass = "glass", Tyre = "tyre", Alloy = "alloy", WheelDark = "wheelDark", Chrome = "chrome",
            Black = "blackTrim", Head = "headlamp", Tail = "taillamp", Plate = "plate";
        public const float TyreWidth = .24f;
        /// <summary>Tyres stand this far proud of the body side so the whole wheel (and the clamp on it) is visible.</summary>
        public const float TyreProud = .02f;

        /// <summary>X of the wheel centre for the given half width (outer tyre face = halfWidth + TyreProud).</summary>
        public static float WheelCentreX(float width) => width / 2 + TyreProud - TyreWidth / 2;

        sealed class Shape
        {
            public float RearBase, RoofRear, RoofFront, Cowl;      // positions along the length, 0 = tail, 1 = nose
            public float Deck, HoodCowl, HoodFront;                // heights as fractions of the overall height
            public float Tumble = .2f, CPillar = .11f; public bool Bed;
        }

        static Shape For(string type)
        {
            switch (type)
            {
                case "hatch": return new Shape { RearBase = .03f, RoofRear = .12f, RoofFront = .60f, Cowl = .77f, Deck = .62f, HoodCowl = .63f, HoodFront = .54f, CPillar = .09f };
                case "suv": return new Shape { RearBase = .02f, RoofRear = .08f, RoofFront = .62f, Cowl = .77f, Deck = .60f, HoodCowl = .64f, HoodFront = .57f, Tumble = .14f, CPillar = .1f };
                case "coupe": return new Shape { RearBase = .10f, RoofRear = .36f, RoofFront = .56f, Cowl = .73f, Deck = .66f, HoodCowl = .65f, HoodFront = .53f, Tumble = .24f, CPillar = .13f };
                case "pickup": return new Shape { RearBase = .43f, RoofRear = .465f, RoofFront = .66f, Cowl = .79f, Deck = .56f, HoodCowl = .63f, HoodFront = .57f, Tumble = .12f, CPillar = .08f, Bed = true };
                default: return new Shape { RearBase = .13f, RoofRear = .30f, RoofFront = .58f, Cowl = .75f, Deck = .64f, HoodCowl = .63f, HoodFront = .53f };
            }
        }

        static float Lerp(float a, float b, float t) => a + (b - a) * Math.Max(0, Math.Min(1, t));
        static float Smooth(float t) { t = Math.Max(0, Math.Min(1, t)); return t * t * (3 - 2 * t); }

        public static List<MeshPart> Build(string type, float length, float width, float height, float wheelbase, float wheelRadius)
        {
            var sh = For(type); float L = length, W = width, H = height, r = wheelRadius;
            float Z(float t) => (t - .5f) * L;
            // Plan view: full width amidships, pulled in and rounded toward both ends
            float End(float t) { float e = Math.Max(0, Math.Max(.03f - t, t - .97f)) / .03f; return e * e; } // 0..1 in the last 3% each end
            float HalfW(float t) { float u = Math.Abs(2 * t - 1); return W / 2 * (1 - .10f * u * u * u * u) * (1 - .10f * End(t)); }
            float Bottom(float t) { float u = Math.Abs(2 * t - 1); return r * .58f + .05f * (float)Math.Pow(u, 6) + .07f * End(t); }
            float BodyTop(float t)
            {
                float y = t <= sh.RearBase ? Lerp(sh.Deck - .03f, sh.Deck, t / Math.Max(.001f, sh.RearBase))
                    : t <= sh.Cowl ? Lerp(sh.Deck, sh.HoodCowl, (t - sh.RearBase) / (sh.Cowl - sh.RearBase))
                    : Lerp(sh.HoodCowl, sh.HoodFront, Smooth((t - sh.Cowl) / (1 - sh.Cowl)) * .5f + (t - sh.Cowl) / (1 - sh.Cowl) * .5f);
                return y * H - .09f * H * End(t);
            }
            float RoofY(float t)
            {
                float y0 = BodyTop(t) - .012f;
                if (t <= sh.RearBase || t >= sh.Cowl) return y0;
                if (t < sh.RoofRear) return Lerp(BodyTop(sh.RearBase) - .012f, H - .025f, (t - sh.RearBase) / (sh.RoofRear - sh.RearBase));
                if (t > sh.RoofFront) return Lerp(H - .02f, BodyTop(sh.Cowl) - .012f, (t - sh.RoofFront) / (sh.Cowl - sh.RoofFront));
                float m = (t - sh.RoofRear) / (sh.RoofFront - sh.RoofRear);
                return H - .022f + .022f * (float)Math.Sin(m * Math.PI);
            }
            float GlassBottomW(float t) => HalfW(t) * .93f;
            float GlassTopW(float t) => GlassBottomW(t) * (t <= sh.RearBase + 1e-4f || t >= sh.Cowl - 1e-4f ? .97f : 1 - sh.Tumble);

            V3[] Ring(float z, params float[] xy)
            {
                int n = xy.Length / 2; var ring = new V3[n * 2];
                for (int i = 0; i < n; i++) { ring[i] = new V3(xy[i * 2], xy[i * 2 + 1], z); ring[n * 2 - 1 - i] = new V3(-xy[i * 2], xy[i * 2 + 1], z); }
                return ring;
            }

            var parts = new List<MeshPart>();

            // ---- painted lower body
            var ts = new SortedSet<float> { 0, .008f, .018f, .03f, .06f, .1f, .94f, .97f, .982f, .992f, 1, sh.RearBase, sh.Cowl };
            for (float t = .15f; t < .93f; t += .05f) ts.Add(t);
            var paint = new MeshBuilder(); var rings = new List<V3[]>();
            foreach (float t in ts)
            {
                float w = HalfW(t), yb = Bottom(t), yt = BodyTop(t), hh = yt - yb;
                rings.Add(Ring(Z(t), w * .80f, yb, w * .97f, yb + .10f * hh, w, yb + .45f * hh, w * .985f, yb + .80f * hh, w * .93f, yt - .025f, w * .76f, yt, w * .38f, yt + .018f));
            }
            paint.Loft(rings);

            // ---- greenhouse (tinted glass volume), roof panel and pillars
            var glass = new MeshBuilder(); rings = new List<V3[]>();
            float tMid = (sh.RoofRear + sh.RoofFront) / 2;
            foreach (float t in new[] { sh.RearBase, sh.RoofRear, tMid, sh.RoofFront, sh.Cowl })
            {
                float wb = GlassBottomW(t), wt = GlassTopW(t), y0 = BodyTop(t) - .05f, yr = RoofY(t);
                rings.Add(Ring(Z(t), wb, y0, (wb + wt) / 2, (y0 + yr - .03f) / 2, wt, yr - .03f, wt * .9f, yr, wt * .45f, yr + .012f));
            }
            glass.Loft(rings);
            rings = new List<V3[]>();
            foreach (float t in new[] { sh.RoofRear - .012f, sh.RoofRear + .02f, tMid, sh.RoofFront - .02f, sh.RoofFront + .012f })
            {
                float wt = GlassBottomW(t) * (1 - sh.Tumble) + .014f, yr = RoofY(t) + .008f;
                rings.Add(Ring(Z(t), wt, yr - .06f, wt + .004f, yr - .02f, wt * .9f, yr + .012f, wt * .45f, yr + .026f));
            }
            paint.Loft(rings);
            foreach (int s in new[] { -1, 1 })
            {
                V3 Corner(float t) => new V3(s * GlassTopW(t), RoofY(t) - .03f, Z(t));
                V3 Base(float t) => new V3(s * GlassBottomW(t), BodyTop(t) - .03f, Z(t));
                var outward = new V3(s, sh.Tumble * 1.6f, 0).Normalized;
                float dA = .028f, dC = sh.CPillar;
                paint.Panel(Base(sh.Cowl), Corner(sh.RoofFront), Corner(sh.RoofFront - dA * .6f), Base(sh.Cowl - dA), outward, -.01f, .022f);          // A pillar
                paint.Panel(Base(sh.RearBase), Corner(sh.RoofRear), Corner(sh.RoofRear + dC * .45f), Base(sh.RearBase + dC), outward, -.01f, .022f); // C pillar
                var black = new MeshBuilder();
                black.Bar(Base(tMid) + new V3(0, .02f, 0), V3.Lerp(Base(tMid), Corner(tMid), .9f), .08f, .03f, .01f, new V3(1, 0, 0)); // B pillar: 8 cm along the car, 3 cm proud
                parts.Add(black.Finish("BPillar" + (s < 0 ? "Driver" : "Passenger"), Black));
                // Chrome belt line under the side glass
                var chrome = new MeshBuilder(); var belt = new List<V3>();
                for (int i = 0; i <= 6; i++) { float t = Lerp(sh.RearBase + .02f, sh.Cowl - .02f, i / 6f); belt.Add(new V3(s * (GlassBottomW(t) + .012f), BodyTop(t) - .028f, Z(t))); }
                chrome.Sweep(belt, Profiles.RoundRect(.02f, .022f, .006f, 2));
                // Door handles
                foreach (float t in new[] { Lerp(sh.RoofRear, tMid, .75f), Lerp(tMid, sh.RoofFront, .8f) })
                    if (!(sh.Bed && t < tMid)) chrome.Box(new V3(s * (HalfW(t) * .992f), BodyTop(t) - .16f, Z(t)), .03f, .03f, .16f);
                parts.Add(chrome.Finish("Chrome" + (s < 0 ? "Driver" : "Passenger"), Chrome));
                // Door mirror
                float tm = sh.Cowl - .035f;
                paint.Bar(new V3(s * (HalfW(tm) * .93f), BodyTop(tm) + .05f, Z(tm)), new V3(s * (HalfW(tm) + .15f), BodyTop(tm) + .06f, Z(tm) - .02f), .11f, .1f, .03f, new V3(0, 1, 0));
            }
            if (sh.Bed)
            {
                var bed = new MeshBuilder(); float t0 = .035f, t1 = sh.RearBase - .02f;
                bed.Box(new V3(0, sh.Deck * H + .012f, (Z(t0) + Z(t1)) / 2), W * .76f, .02f, Z(t1) - Z(t0));
                parts.Add(bed.Finish("BedLiner", Black));
            }
            parts.Add(paint.Finish("Body", Paint, 42));
            parts.Add(glass.Finish("Glass", Glass, 35));

            // ---- lamps, grille, plate
            var head = new MeshBuilder(); var tail = new MeshBuilder(); var trim = new MeshBuilder(); var plate = new MeshBuilder();
            foreach (int s in new[] { -1, 1 })
            {
                // Lamp strips that wrap round each corner, lying on the body surface
                V3 OnBody(float t, float inFromSide) { float yb = Bottom(t), hh = BodyTop(t) - yb; return new V3(s * (HalfW(t) * .995f + .006f - inFromSide), yb + .80f * hh, Z(t)); }
                var hp = new List<V3> { OnBody(.925f, 0), OnBody(.955f, 0), OnBody(.98f, 0), OnBody(.996f, .03f), new V3(s * HalfW(1) * .72f, OnBody(1, 0).Y, L / 2 + .006f), new V3(s * HalfW(1) * .42f, OnBody(1, 0).Y, L / 2 + .006f) };
                var tp = new List<V3> { OnBody(.085f, 0), OnBody(.045f, 0), OnBody(.02f, 0), OnBody(.004f, .03f), new V3(s * HalfW(0) * .72f, OnBody(0, 0).Y, -L / 2 - .006f), new V3(s * HalfW(0) * .36f, OnBody(0, 0).Y, -L / 2 - .006f) };
                var taper = new List<float> { .45f, .9f, 1, 1, 1, .7f };
                head.Sweep(hp, Profiles.Ellipse(.05f, .12f, 10), taper);
                tail.Sweep(tp, Profiles.Ellipse(.05f, .14f, 10), taper);
            }
            trim.Bar(new V3(-W * .2f, Bottom(1) + .2f, L / 2 - .005f), new V3(W * .2f, Bottom(1) + .2f, L / 2 - .005f), .05f, .16f, .02f);
            plate.Box(new V3(0, BodyTop(0) - .2f, -L / 2 - .004f), .5f, .14f, .02f);
            parts.Add(head.Finish("Headlamps", Head)); parts.Add(tail.Finish("Taillamps", Tail)); parts.Add(plate.Finish("Plate", Plate));

            // ---- wheels (driver side is -X) with dark arch liners on the body side
            var tyre = new MeshBuilder(); var alloy = new MeshBuilder(); var dark = new MeshBuilder();
            float wx = WheelCentreX(W), hw = TyreWidth / 2;
            foreach (int front in new[] { 1, -1 })
                foreach (int side in new[] { -1, 1 })
                {
                    var c = new V3(side * wx, r, front * wheelbase / 2);
                    Func<V3, V3> xf = p => new V3(c.X + (p.X - c.X) * side, p.Y, p.Z); // mirror so +offset = outboard on both sides
                    tyre.Transform = alloy.Transform = dark.Transform = trim.Transform = xf;
                    tyre.LatheX(c, new[] { new[] { -hw, r * .70f }, new[] { -hw, r * .92f }, new[] { -hw + .03f, r }, new[] { hw - .03f, r }, new[] { hw, r * .92f }, new[] { hw, r * .70f }, new[] { hw - .025f, r * .66f }, new[] { -hw + .025f, r * .66f } }, 28, true);
                    // Rim barrel and lip, dark recess, ten spokes and hub cap
                    alloy.LatheX(c, new[] { new[] { hw - .06f, r * .71f }, new[] { hw + .004f, r * .73f }, new[] { hw + .004f, r * .64f }, new[] { hw - .06f, r * .62f } }, 28);
                    dark.LatheX(c, new[] { new[] { -hw + .01f, r * .66f }, new[] { hw - .05f, r * .66f } }, 20);
                    for (int k = 0; k < 10; k++)
                    {
                        double a = k * Math.PI / 5; var radial = new V3(0, (float)Math.Cos(a), (float)Math.Sin(a)); var tang = new V3(0, -(float)Math.Sin(a), (float)Math.Cos(a));
                        alloy.Box(c + new V3(hw - .022f, 0, 0) + radial * (r * .39f), new V3(.011f, 0, 0), radial * (r * .27f), tang * (r * .05f));
                    }
                    alloy.LatheX(c, new[] { new[] { hw - .04f, r * .17f }, new[] { hw - .004f, r * .15f }, new[] { hw + .002f, r * .08f } }, 16);
                    // Arch liner: a thin dark half disc on the flank above the wheel so it reads as a wheel well
                    var arch = new List<V3[]>(); float ax = c.X + (W / 2 - .012f - wx);
                    for (int k = 0; k <= 14; k++)
                    {
                        double a = (8 + k * 164 / 14.0) * Math.PI / 180; float cs = (float)Math.Cos(a), sn = (float)Math.Sin(a);
                        V3 inner = new V3(ax, r + sn * r * .5f, c.Z + cs * r * .5f), outer = new V3(ax, r + sn * r * 1.2f, c.Z + cs * r * 1.2f);
                        arch.Add(new[] { inner, outer, outer + new V3(.016f, 0, 0), inner + new V3(.016f, 0, 0) });
                    }
                    trim.Loft(arch);
                    tyre.Transform = alloy.Transform = dark.Transform = trim.Transform = null;
                }
            parts.Add(tyre.Finish("Tyres", Tyre, 60)); parts.Add(alloy.Finish("Alloys", Alloy, 40)); parts.Add(dark.Finish("WheelRecess", WheelDark));
            parts.Add(trim.Finish("Trim", Black));
            return parts;
        }
    }
}
