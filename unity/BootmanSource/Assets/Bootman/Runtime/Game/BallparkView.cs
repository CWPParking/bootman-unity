using System.Collections.Generic;
using UnityEngine;

namespace Bootman.Game
{
    /// <summary>
    /// Bootman Field for the Home Run Derby, following the web game's park (derby-ui.js): dusk sky, outfield wall with
    /// a yellow cap and 365 / 385 / 365 signs, bleachers, infield diamond, mound and a "BOOTMAN FIELD" scoreboard.
    /// Home plate is the origin, +Z is straight-away centre field. Spray is the angle from centre in radians (the
    /// domain's DerbyShot.Spray): positive goes to +X; beyond 0.79 either way is foul territory.
    /// Distances are real: feet from the domain times 0.3048.
    /// TEMPORARY ART: primitive geometry with procedural textures (see ASSET_REQUESTS.md).
    /// </summary>
    public static class BallparkView
    {
        public const float Ft = .3048f, MoundZ = 18.44f, ReleaseZ = 17.1f, WallHeight = 3f, FoulAngle = .79f, BasePath = 27.43f;

        /// <summary>Fence distance in feet at a spray angle: the domain's 365 + 20 * (1 - |spray|), unrounded.</summary>
        public static float FenceFeet(float spray) => 365 + 20 * (1 - Mathf.Min(1.05f, Mathf.Abs(spray)));
        public static Vector3 Dir(float spray) => new Vector3(Mathf.Sin(spray), 0, Mathf.Cos(spray));
        public static Vector3 OnField(float spray, float feet, float y = 0) { var p = Dir(spray) * feet * Ft; p.y = y; return p; }

        public sealed class Built
        {
            public Transform Root; public TextMesh BoardShot; public GameObject ContactRing, ApproachRing;
        }

        public static Built Build(Transform root)
        {
            var b = new Built { Root = root };
            Ground(root); Wall(root, b); Lights(root);
            b.ContactRing = BeerPongArt.FlatDecal("ContactRing", root, new Vector3(0, .04f, 0), Vector2.one * 1.5f, BeerPongArt.Ring, new Color(1f, .88f, .55f, .5f), 2);
            b.ApproachRing = BeerPongArt.FlatDecal("ApproachRing", root, new Vector3(0, .045f, 0), Vector2.one * 1.5f, BeerPongArt.Ring, new Color(1f, 1f, 1f, .5f), 3);
            return b;
        }

        static void Ground(Transform root)
        {
            var shell = new List<GameObject>();
            shell.Add(Shapes.Box("Grass", root, new Vector3(0, -.05f, 80), new Vector3(420, .1f, 420), BeerPongArt.Textured(BeerPongArt.Grass, Mats.Hex("#5fa35a"), new Vector2(30, 30), .05f)));
            var dirt = BeerPongArt.Textured(BeerPongArt.Dirt, Mats.Hex("#c08a5c"), new Vector2(8, 8), .05f);
            var infieldGrass = BeerPongArt.Textured(BeerPongArt.Grass, Mats.Hex("#69ad62"), new Vector2(4, 4), .05f);
            float half = BasePath * Mathf.Sqrt(2) / 2; // home to the centre of the diamond
            shell.Add(Shapes.Box("InfieldDirt", root, new Vector3(0, .004f, half), new Vector3(BasePath + 5, .01f, BasePath + 5), dirt, new Vector3(0, 45, 0)));
            shell.Add(Shapes.Box("InfieldGrass", root, new Vector3(0, .008f, half), new Vector3(BasePath - 4, .012f, BasePath - 4), infieldGrass, new Vector3(0, 45, 0)));
            shell.Add(Shapes.Cyl("HomeDirt", root, new Vector3(0, .01f, 0), 8, .012f, dirt));
            shell.Add(Shapes.Cyl("Mound", root, new Vector3(0, .1f, MoundZ), 5.5f, .26f, dirt));
            Shapes.Box("Rubber", root, new Vector3(0, .24f, MoundZ), new Vector3(.61f, .03f, .15f), Mats.Get("#f4efe0", .2f));
            var white = Mats.Get("#f6f1df", .2f);
            Shapes.Box("HomePlate", root, new Vector3(0, .02f, 0), new Vector3(.43f, .02f, .43f), white, new Vector3(0, 45, 0));
            Shapes.Box("FirstBase", root, new Vector3(half, .03f, half), new Vector3(.38f, .06f, .38f), white, new Vector3(0, 45, 0));
            Shapes.Box("ThirdBase", root, new Vector3(-half, .03f, half), new Vector3(.38f, .06f, .38f), white, new Vector3(0, 45, 0));
            Shapes.Box("SecondBase", root, new Vector3(0, .03f, half * 2), new Vector3(.38f, .06f, .38f), white, new Vector3(0, 45, 0));
            foreach (var side in new[] { -1f, 1f })
            {
                float len = FenceFeet(FoulAngle) * Ft;
                Shapes.Box("FoulLine", root, Dir(side * Mathf.PI / 4) * len / 2 + Vector3.up * .014f, new Vector3(.12f, .01f, len), white, new Vector3(0, side * 45, 0));
                Shapes.Box("BattersBox", root, new Vector3(side * .95f, .013f, 0), new Vector3(1.2f, .01f, 1.8f), Mats.Get("#b07e52", .05f));
                Shapes.Cyl("FoulPole", root, OnField(side * Mathf.PI / 4, FenceFeet(FoulAngle), 7), .25f, 14, Mats.Get("#f6cd5a", .4f));
            }
            foreach (var g in shell) BeerPongArt.NoShadows(g);
        }

        static void Wall(Transform root, Built b)
        {
            var wall = Mats.Get("#183e48", .2f); var cap = Mats.Get("#f6cd5a", .3f);
            var stands = BeerPongArt.Textured(BeerPongArt.Crowd, Color.white, new Vector2(4, 1), .05f); var concrete = Mats.Get("#243d51", .1f);
            const int segs = 28; float a0 = -Mathf.PI / 4 - .12f, a1 = Mathf.PI / 4 + .12f;
            for (int i = 0; i < segs; i++)
            {
                float ta = Mathf.Lerp(a0, a1, i / (float)segs), tb = Mathf.Lerp(a0, a1, (i + 1) / (float)segs), tm = (ta + tb) / 2;
                Vector3 pa = OnField(ta, FenceFeet(ta)), pb = OnField(tb, FenceFeet(tb)), mid = (pa + pb) / 2, d = pb - pa;
                float len = d.magnitude + .05f, yaw = Mathf.Atan2(-d.z, d.x) * Mathf.Rad2Deg; var e = new Vector3(0, yaw, 0); var outward = Dir(tm);
                Shapes.Box("Fence", root, mid + Vector3.up * WallHeight / 2, new Vector3(len, WallHeight, .4f), wall, e);
                Shapes.Box("FenceCap", root, mid + Vector3.up * (WallHeight + .1f), new Vector3(len, .22f, .5f), cap, e);
                for (int k = 0; k < 5; k++)
                {   // bleachers stepping up and away behind the wall
                    var pos = mid + outward * (3.5f + k * 3.2f) + Vector3.up * (WallHeight + .6f + k * 2.1f);
                    BeerPongArt.NoShadows(Shapes.Box("Bleachers", root, pos, new Vector3(len * (1 + k * .03f), 2.4f, 3.4f), k % 2 == 0 ? stands : stands, e));
                }
                BeerPongArt.NoShadows(Shapes.Box("StandBack", root, mid + outward * 21f + Vector3.up * 9f, new Vector3(len * 1.2f, 18f, 1f), concrete, e));
            }
            foreach (var (spray, label) in new[] { (-.72f, "365"), (0f, "385"), (.72f, "365") })
            {
                var p = OnField(spray, FenceFeet(spray) - 1.2f, 1.7f);
                Shapes.Box("SignBack", root, p + Dir(spray) * .1f, new Vector3(5.2f, 2.4f, .1f), Mats.Get("#0d2c36", .2f), new Vector3(0, spray * Mathf.Rad2Deg, 0));
                Shapes.Text("FenceSign", root, p, label, Mats.Hex("#f6cd5a"), 3.6f, spray * Mathf.Rad2Deg, false);
            }
            // Scoreboard above straight-away centre
            float cz = FenceFeet(0) * Ft + 24;
            BeerPongArt.NoShadows(Shapes.Box("Scoreboard", root, new Vector3(0, 21, cz), new Vector3(38, 13, 1), Mats.Get("#0d3148", .2f)));
            BeerPongArt.NoShadows(Shapes.Box("ScoreboardTrim", root, new Vector3(0, 21, cz + .2f), new Vector3(39.5f, 14.5f, 1), Mats.Get("#8aa8a7", .3f)));
            foreach (var x in new[] { -14f, 14f }) BeerPongArt.NoShadows(Shapes.Box("ScoreboardLeg", root, new Vector3(x, 8, cz + .3f), new Vector3(1.2f, 16, 1.2f), Mats.Get("#243d51", .2f)));
            Shapes.Text("BoardTitle", root, new Vector3(0, 24.2f, cz - .7f), "BOOTMAN FIELD", Mats.Hex("#f7f1e1"), 5.2f, 0, false);
            b.BoardShot = Shapes.Text("BoardShot", root, new Vector3(0, 18.6f, cz - .7f), "CLEAR THE FENCE", Mats.Hex("#f6c945"), 4.6f, 0, false).GetComponent<TextMesh>();
            // Dusk sky behind everything (opaque gradient on an unlit quad)
            BeerPongArt.Billboard("Sky", root, new Vector3(0, 150, 330), new Vector2(3200, 420), BeerPongArt.Sky, Color.white, -10);
            BeerPongArt.Billboard("Sun", root, new Vector3(150, 46, 325), new Vector2(60, 60), BeerPongArt.SoftDisc, new Color(1f, .88f, .63f, .85f), -9);
        }

        static void Lights(Transform root)
        {
            var steel = Mats.Get("#3a4a55", .4f, true); var lamp = Mats.Get(new Color(1f, .97f, .85f), .9f, false, true);
            foreach (var spray in new[] { -.95f, -.35f, .35f, .95f })
            {
                var p = OnField(spray, FenceFeet(spray) + 95);
                BeerPongArt.NoShadows(Shapes.Cyl("LightTower", root, p + Vector3.up * 21, 1.1f, 42, steel));
                BeerPongArt.NoShadows(Shapes.Box("LampBank", root, p + Vector3.up * 43, new Vector3(11, 5, .8f), lamp, new Vector3(0, spray * Mathf.Rad2Deg, 0)));
                BeerPongArt.Billboard("LampGlow", root, p + Vector3.up * 43 - Dir(spray) * 1.5f, new Vector2(46, 34), BeerPongArt.SoftDisc, new Color(1f, .95f, .8f, .38f), -8);
            }
        }
    }
}
