using System;
using System.Collections.Generic;

namespace Bootman.Game.Art
{
    /// <summary>
    /// The Bootman wheel clamp, modelled on Chris's product reference (wheel-clamp-product.webp, clamp-on-alloy-wheel-closeup):
    /// a yellow base bar lying on the ground outside the tyre with a chunky block at each end, two curved yellow arms
    /// that sweep in either side of the tyre, black rubber tips that wrap round the tread, and a keyed lock on the
    /// outer face of the rear block. FIRST-PASS GENERATED ART (procedural mesh, not an artist model).
    /// Local frame (same as the old primitive clamp): origin on the ground at the tyre's outer face under the axle,
    /// +X away from the car, +Z along the car, tyre occupying x in [-TyreWidth, 0].
    /// </summary>
    public static class ClampModel
    {
        public const string Yellow = "clampYellow", Rubber = "rubber", Steel = "steel", Black = "blackTrim";
        public const float TyreWidth = .24f, BarX = .21f, BarHalfLength = .27f;

        /// <summary>Half chord of the tyre at height y above the ground.</summary>
        public static float HalfChord(float r, float y) { float d = r - y; return (float)Math.Sqrt(Math.Max(0, r * r - d * d)); }

        /// <summary>Centre line of one arm (sign = +1 front arm, -1 rear arm), from the end block to the rubber tip.</summary>
        public static List<V3> ArmPath(float r, int sign)
        {
            float gap = .07f; // clearance between tread and arm centre line
            V3 P(float x, float y, float inset = 0) => new V3(x, y, sign * (HalfChord(r, y) + gap - inset));
            return new List<V3>
            {
                new V3(BarX + .01f, .07f, sign * (BarHalfLength - .03f)),
                new V3(.17f, .075f, sign * (BarHalfLength + .01f)),
                new V3(.12f, .085f, sign * Math.Max(BarHalfLength + .03f, HalfChord(r, .085f) + gap)),
                P(.03f, .12f), P(-.07f, .17f), P(-.16f, .22f), P(-.235f, .26f, .02f), P(-.285f, .285f, .08f),
            };
        }

        /// <summary>Path parameter (0..1 along the control points) where yellow steel ends and black rubber begins.</summary>
        const int RubberFromControl = 3;

        public static List<MeshPart> Build(float wheelRadius = .33f)
        {
            var parts = new List<MeshPart>(); float r = wheelRadius;
            var yellow = new MeshBuilder(); var rubber = new MeshBuilder(); var steel = new MeshBuilder(); var black = new MeshBuilder();

            // Base bar and its two end blocks (rounded rectangular steel tube)
            yellow.Bar(new V3(BarX, .055f, -BarHalfLength), new V3(BarX, .055f, BarHalfLength), .12f, .09f, .018f);
            foreach (int s in new[] { -1, 1 })
            {
                yellow.Bar(new V3(BarX, .065f, s * (BarHalfLength - .05f)), new V3(BarX, .065f, s * (BarHalfLength + .05f)), .16f, .13f, .022f);
                var ctrl = ArmPath(r, s);
                // Yellow steel arm: flat bar, wider than it is thick, from the block to where the rubber starts
                var steelPath = Profiles.Smooth(ctrl.GetRange(0, RubberFromControl + 1), 6);
                yellow.Sweep(steelPath, Profiles.RoundRect(.075f, .06f, .02f));
                // Rubber sleeve: slightly fatter, rounded, tapering to a blunt tip
                var tipPath = Profiles.Smooth(ctrl.GetRange(RubberFromControl, ctrl.Count - RubberFromControl), 6);
                var scale = new List<float>();
                for (int i = 0; i < tipPath.Count; i++) { float t = i / (float)(tipPath.Count - 1); scale.Add(t < .8f ? 1 : 1 - (t - .8f) / .2f * .45f); }
                rubber.Sweep(tipPath, Profiles.Ellipse(.095f, .08f, 12), scale);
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
