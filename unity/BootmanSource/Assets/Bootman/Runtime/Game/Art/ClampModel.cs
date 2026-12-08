using System;
using System.Collections.Generic;

namespace Bootman.Game.Art
{
    /// <summary>
    /// The Bootman wheel clamp, modelled on Chris's product reference (wheel-clamp-product.webp, clamp-on-alloy-wheel-closeup):
    /// a yellow base bar lying on the ground outside the tyre with a chunky block at each end, two yellow arms
    /// that reach in under the tyre front and rear, black rubber tips that lie on the tread and curl up round it, and a keyed lock on the
    /// outer face of the rear block. FIRST-PASS GENERATED ART (procedural mesh, not an artist model).
    /// Local frame (same as the old primitive clamp): origin on the ground at the tyre's outer face under the axle,
    /// +X away from the car, +Z along the car, tyre occupying x in [-TyreWidth, 0].
    /// </summary>
    public static class ClampModel
    {
        public const string Yellow = "clampYellow", Rubber = "rubber", Steel = "steel", Black = "blackTrim";
        public const float TyreWidth = .24f, BarX = .21f, BarHalfLength = .27f;

        /// <summary>Tread centre line in X, and how far the rubber stands off the tread.</summary>
        public const float TreadX = -TyreWidth / 2, TipStandOff = .045f;

        /// <summary>Point on the rubber tip: on the tread centre line, angleDeg round the tyre from straight down.</summary>
        public static V3 OnTread(float r, int sign, float angleDeg)
        {
            double a = angleDeg * Math.PI / 180; float R = r + TipStandOff;
            return new V3(TreadX, r - R * (float)Math.Cos(a), sign * R * (float)Math.Sin(a));
        }

        /// <summary>Yellow steel arm (sign = +1 front, -1 rear): from the end block in under the tyre to the tread.</summary>
        public static List<V3> ArmPath(float r, int sign)
        {
            var end = OnTread(r, sign, 46);
            return new List<V3>
            {
                new V3(BarX + .01f, .07f, sign * (BarHalfLength - .03f)),
                new V3(.15f, .07f, sign * (BarHalfLength + .02f)),
                new V3(.04f, .065f, sign * (Math.Abs(end.Z) + .035f)),
                new V3(-.05f, .062f, sign * (Math.Abs(end.Z) + .02f)),
                new V3(end.X, end.Y - .004f, end.Z),
            };
        }

        /// <summary>Black rubber tip: lies on the tread and curls up round the tyre, as in the close-up reference.</summary>
        public static List<V3> TipPath(float r, int sign)
        {
            var p = new List<V3>();
            foreach (float a in new[] { 44f, 52f, 60f, 68f, 76f, 82f }) p.Add(OnTread(r, sign, a));
            return p;
        }

        public static List<MeshPart> Build(float wheelRadius = .33f)
        {
            var parts = new List<MeshPart>(); float r = wheelRadius;
            var yellow = new MeshBuilder(); var rubber = new MeshBuilder(); var steel = new MeshBuilder(); var black = new MeshBuilder();

            // Base bar and its two end blocks (rounded rectangular steel tube)
            yellow.Bar(new V3(BarX, .055f, -BarHalfLength), new V3(BarX, .055f, BarHalfLength), .12f, .09f, .018f);
            foreach (int s in new[] { -1, 1 })
            {
                yellow.Bar(new V3(BarX, .065f, s * (BarHalfLength - .05f)), new V3(BarX, .065f, s * (BarHalfLength + .05f)), .16f, .13f, .022f);
                yellow.Sweep(Profiles.Smooth(ArmPath(r, s), 6), Profiles.RoundRect(.075f, .055f, .018f));
                // Rubber pad: wide across the tread, thin radially, tapering to a blunt tip
                var tipPath = Profiles.Smooth(TipPath(r, s), 5);
                var scale = new List<float>();
                for (int i = 0; i < tipPath.Count; i++) { float t = i / (float)(tipPath.Count - 1); scale.Add(t < .8f ? 1 : 1 - (t - .8f) / .2f * .4f); }
                rubber.Sweep(tipPath, Profiles.Ellipse(.06f, .13f, 12), scale, new V3(1, 0, 0));
            }
            // Keyed lock: dark housing with a steel face and a keyhole, on the outer face of the rear block
            var lockC = new V3(BarX + .08f, .068f, -BarHalfLength);
            black.LatheX(lockC, new[] { new[] { -.01f, .036f }, new[] { .016f, .036f }, new[] { .02f, .03f } }, 18);
            steel.LatheX(lockC + new V3(.02f, 0, 0), new[] { new[] { 0f, .026f }, new[] { .006f, .024f } }, 18);
            black.Box(lockC + new V3(.027f, 0, 0), .004f, .022f, .007f);

            parts.Add(yellow.Finish("ClampSteel", Yellow));
            parts.Add(rubber.Finish("ClampRubberTips", Rubber, 70));
            parts.Add(steel.Finish("ClampLockFace", Steel));
            parts.Add(black.Finish("ClampLock", Black));
            return parts;
        }
    }
}
