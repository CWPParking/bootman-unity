using System.Collections.Generic;
using UnityEngine;

namespace Bootman.Game
{
    /// <summary>
    /// Riverdale Field for the Home Run Derby, after Chris's first-person sunset reference: striped grass, red infield
    /// dirt, a green outfield wall with painted distances, low outfield bleachers, covered grandstands with bunting
    /// down both lines, a green scoreboard in right-centre, light towers and a tree line under a sunset sky.
    /// Home plate is the origin, +Z is straight-away centre field. Spray is the angle from centre in radians (the
    /// domain's DerbyShot.Spray): positive goes to +X; beyond 0.79 either way is foul territory.
    /// Distances are real: feet from the domain times 0.3048, so the painted 365 / 385 / 365 are the fence the rules use
    /// (365 ft down the lines rising to 385 ft in centre).
    /// TEMPORARY ART: primitive geometry with procedural textures (see ASSET_REQUESTS.md).
    /// </summary>
    public static class BallparkView
    {
        public const float Ft = .3048f, MoundZ = 18.44f, ReleaseZ = 17.1f, WallHeight = 3f, FoulAngle = .79f, BasePath = 27.43f;
        public const string FieldName = "RIVERDALE FIELD";
        /// <summary>Where bat meets ball: over the plate at belt height. The timing rings sit here.</summary>
        public static readonly Vector3 ContactPoint = new Vector3(0, .97f, 0);

        /// <summary>Fence distance in feet at a spray angle: the domain's 365 + 20 * (1 - |spray|), unrounded.</summary>
        public static float FenceFeet(float spray) => 365 + 20 * (1 - Mathf.Min(1.05f, Mathf.Abs(spray)));
        public static Vector3 Dir(float spray) => new Vector3(Mathf.Sin(spray), 0, Mathf.Cos(spray));
        public static Vector3 OnField(float spray, float feet, float y = 0) { var p = Dir(spray) * feet * Ft; p.y = y; return p; }

        public sealed class Built
        {
            public Transform Root; public DotSign BoardShot; public GameObject ContactRing, ApproachRing;
        }

        public static Built Build(Transform root)
        {
            var b = new Built { Root = root };
            Sky(root); Ground(root); Wall(root); Grandstands(root); Scoreboard(root, b); Lights(root);
            // Upright timing rings at the contact point, facing the batter.
            b.ContactRing = BeerPongArt.Billboard("ContactRing", root, ContactPoint, Vector2.one * .46f, BeerPongArt.Ring, new Color(1f, .88f, .55f, .5f), 6);
            b.ApproachRing = BeerPongArt.Billboard("ApproachRing", root, ContactPoint, Vector2.one * .46f, BeerPongArt.Ring, new Color(1f, 1f, 1f, .5f), 7);
            return b;
        }

        static void Sky(Transform root)
        {
            BeerPongArt.Billboard("Sky", root, new Vector3(0, 150, 420), new Vector2(3400, 420), BeerPongArt.Sunset, Color.white, -10);
            foreach (var side in new[] { -1f, 1f })
            {   // side walls of sky so a foul ball followed by the camera never shows the clear colour
                var q = BeerPongArt.Billboard("SkySide", root, new Vector3(side * 1500, 150, -330), new Vector2(1600, 420), BeerPongArt.Sunset, Color.white, -10);
                q.transform.localEulerAngles = new Vector3(0, side * 90, 0);
            }
            BeerPongArt.Billboard("SunGlow", root, new Vector3(-330, 34, 410), new Vector2(260, 150), BeerPongArt.SoftDisc, new Color(1f, .86f, .55f, .8f), -9);
            BeerPongArt.Billboard("Sun", root, new Vector3(-330, 30, 409), new Vector2(46, 46), BeerPongArt.SoftDisc, new Color(1f, .97f, .82f, 1f), -8);
            // Tree line beyond the park
            var greens = new[] { Mats.Get("#2f5a34", .02f), Mats.Get("#3b6b3a", .02f), Mats.Get("#27492d", .02f) };
            for (int i = 0; i < 80; i++)
            {
                float a = Mathf.Lerp(-1.4f, 1.4f, i / 79f), r = FenceFeet(a) * Ft + 50 + (i % 3) * 10, s = 13 + (i * 7 % 5) * 2.5f;
                BeerPongArt.NoShadows(Shapes.Ball("Tree", root, Dir(a) * r + Vector3.up * (s * .3f + 5), new Vector3(s * 1.1f, s * 1.05f, s), greens[i % 3]));
            }
        }

        static void Ground(Transform root)
        {
            var shell = new List<GameObject>();
            shell.Add(Shapes.Box("Grass", root, new Vector3(0, -.05f, 80), new Vector3(520, .1f, 520), BeerPongArt.Textured(BeerPongArt.Grass, Mats.Hex("#6aa84f"), new Vector2(34, 34), .05f)));
            var dirt = BeerPongArt.Textured(BeerPongArt.Dirt, Mats.Hex("#b3603f"), new Vector2(8, 8), .05f);
            var infieldGrass = BeerPongArt.Textured(BeerPongArt.Grass, Mats.Hex("#74b356"), new Vector2(5, 5), .05f);
            float half = BasePath * Mathf.Sqrt(2) / 2; // home to the centre of the diamond
            shell.Add(Shapes.Box("InfieldDirt", root, new Vector3(0, .004f, half), new Vector3(BasePath + 5, .01f, BasePath + 5), dirt, new Vector3(0, 45, 0)));
            shell.Add(Shapes.Box("InfieldGrass", root, new Vector3(0, .008f, half), new Vector3(BasePath - 4, .012f, BasePath - 4), infieldGrass, new Vector3(0, 45, 0)));
            shell.Add(Shapes.Cyl("HomeDirt", root, new Vector3(0, .01f, -.6f), 9.5f, .012f, dirt));
            shell.Add(Shapes.Cyl("Mound", root, new Vector3(0, .1f, MoundZ), 5.5f, .26f, dirt));
            Shapes.Box("Rubber", root, new Vector3(0, .24f, MoundZ), new Vector3(.61f, .03f, .15f), Mats.Get("#f4efe0", .2f));
            var white = Mats.Get("#f6f1df", .2f);
            // Home plate: square front toward the pitcher with the point toward the catcher
            Shapes.Box("HomePlate", root, new Vector3(0, .022f, .06f), new Vector3(.43f, .02f, .22f), white);
            Shapes.Box("HomePlatePoint", root, new Vector3(0, .021f, -.05f), new Vector3(.305f, .02f, .305f), white, new Vector3(0, 45, 0));
            Shapes.Box("FirstBase", root, new Vector3(half, .03f, half), new Vector3(.38f, .06f, .38f), white, new Vector3(0, 45, 0));
            Shapes.Box("ThirdBase", root, new Vector3(-half, .03f, half), new Vector3(.38f, .06f, .38f), white, new Vector3(0, 45, 0));
            Shapes.Box("SecondBase", root, new Vector3(0, .03f, half * 2), new Vector3(.38f, .06f, .38f), white, new Vector3(0, 45, 0));
            foreach (var side in new[] { -1f, 1f })
            {
                float len = FenceFeet(FoulAngle) * Ft;
                shell.Add(Shapes.Box("FoulLine", root, Dir(side * Mathf.PI / 4) * (len / 2 + 1.2f) + Vector3.up * .014f, new Vector3(.1f, .01f, len - 2.4f), white, new Vector3(0, side * 45, 0)));
                // chalk outline of the batter's box
                float cx = side * .92f;
                foreach (var z in new[] { -.9f, .9f }) shell.Add(Shapes.Box("BoxChalk", root, new Vector3(cx, .016f, z), new Vector3(1.22f, .01f, .07f), white));
                foreach (var x in new[] { -.61f, .61f }) shell.Add(Shapes.Box("BoxChalk", root, new Vector3(cx + x, .016f, 0), new Vector3(.07f, .01f, 1.87f), white));
                BeerPongArt.NoShadows(Shapes.Cyl("FoulPole", root, OnField(side * Mathf.PI / 4, FenceFeet(FoulAngle), 7), .25f, 14, Mats.Get("#f6cd5a", .4f)));
            }
            foreach (var g in shell) BeerPongArt.NoShadows(g);
        }

        /// <summary>Unlit crowd so the stands stay bright and colourful against the low sun.</summary>
        static Material CrowdMat(Vector2 tiling)
        {
            var m = new Material(Mats.Get(new Color(1f, .97f, .92f), .05f, false, true)) { name = "Ballpark_Crowd" };
            if (m.HasProperty("_BaseMap")) { m.SetTexture("_BaseMap", BeerPongArt.Crowd); m.SetTextureScale("_BaseMap", tiling); }
            if (m.HasProperty("_MainTex")) { m.SetTexture("_MainTex", BeerPongArt.Crowd); m.SetTextureScale("_MainTex", tiling); }
            return m;
        }

        static void Wall(Transform root)
        {
            var wall = Mats.Get("#1f4d3b", .15f); var cap = Mats.Get("#e8c64a", .3f);
            var stands = CrowdMat(new Vector2(.18f, .25f)); var rail = Mats.Get("#1b3d31", .1f); var roof = Mats.Get("#27483c", .2f); var steel = Mats.Get("#3a4a55", .4f, true);
            const int segs = 30; float a0 = -Mathf.PI / 4 - .03f, a1 = Mathf.PI / 4 + .03f;
            for (int i = 0; i < segs; i++)
            {
                float ta = Mathf.Lerp(a0, a1, i / (float)segs), tb = Mathf.Lerp(a0, a1, (i + 1) / (float)segs), tm = (ta + tb) / 2;
                Vector3 pa = OnField(ta, FenceFeet(ta)), pb = OnField(tb, FenceFeet(tb)), mid = (pa + pb) / 2, d = pb - pa;
                float len = d.magnitude + .05f, yaw = Mathf.Atan2(-d.z, d.x) * Mathf.Rad2Deg; var e = new Vector3(0, yaw, 0); var outward = Dir(tm);
                BeerPongArt.NoShadows(Shapes.Box("Fence", root, mid + Vector3.up * WallHeight / 2, new Vector3(len, WallHeight, .4f), wall, e));
                BeerPongArt.NoShadows(Shapes.Box("FenceCap", root, mid + Vector3.up * (WallHeight + .06f), new Vector3(len, .14f, .5f), cap, e));
                // Low outfield bleachers behind the wall, except where the scoreboard stands
                if (Mathf.Abs(tm - BoardSpray) < .13f) continue;
                for (int k = 0; k < 3; k++)
                    BeerPongArt.NoShadows(Shapes.Box("Bleachers", root, mid + outward * (3.2f + k * 2.6f) + Vector3.up * (WallHeight + .2f + k * 1.5f), new Vector3(len * (1 + k * .02f), 1.9f, 2.8f), stands, e));
                // The corners are covered grandstands (taller, roofed), as in the reference; the middle is open bleachers.
                bool covered = Mathf.Abs(tm) > .42f;
                if (covered)
                {
                    for (int k = 3; k < 6; k++)
                        BeerPongArt.NoShadows(Shapes.Box("Bleachers", root, mid + outward * (3.2f + k * 2.6f) + Vector3.up * (WallHeight + .2f + k * 1.5f), new Vector3(len * (1 + k * .02f), 1.9f, 2.8f), stands, e));
                    BeerPongArt.NoShadows(Shapes.Box("StandRoof", root, mid + outward * 10.5f + Vector3.up * (WallHeight + 13.2f), new Vector3(len * 1.1f, .45f, 17), roof, e));
                    BeerPongArt.NoShadows(Shapes.Box("StandBack", root, mid + outward * 18.6f + Vector3.up * (WallHeight + 6.6f), new Vector3(len * 1.12f, 13.2f, .4f), rail, e));
                    if (i % 2 == 0) BeerPongArt.NoShadows(Shapes.Cyl("RoofPost", root, mid + outward * 2.4f + Vector3.up * (WallHeight + 6.6f), .28f, 13.2f, steel));
                }
                else BeerPongArt.NoShadows(Shapes.Box("BleacherBack", root, mid + outward * 10.2f + Vector3.up * (WallHeight + 2.6f), new Vector3(len * 1.07f, 5.4f, .4f), rail, e));
                // bunting along the top of the wall
                BeerPongArt.NoShadows(Shapes.Cyl("Bunting", root, mid + outward * -.24f + Vector3.up * (WallHeight + .75f), 1.3f, .05f, Mats.Get(i % 3 == 0 ? "#c8392f" : i % 3 == 1 ? "#f4f1e6" : "#24467c", .2f), new Vector3(90, yaw + 0, 0)));
            }
            foreach (var (spray, label) in new[] { (-.36f, "365 FT"), (.11f, "385 FT"), (.6f, "365 FT") })
                new DotSign("FenceSign", root, OnField(spray, FenceFeet(spray), 1.5f) - Dir(spray) * 1.6f, label, Mats.Hex("#e9e4d2"), 2f, 0, spray * Mathf.Rad2Deg);
            // Flag pole in centre field
            var fp = OnField(-.1f, FenceFeet(.1f)) + Dir(-.1f) * 13;
            BeerPongArt.NoShadows(Shapes.Cyl("FlagPole", root, fp + Vector3.up * 11, .22f, 22, Mats.Get("#d9dde0", .5f, true)));
            BeerPongArt.NoShadows(Shapes.Box("Pennant", root, fp + new Vector3(2.4f, 19.6f, 0), new Vector3(4.8f, 2.8f, .06f), Mats.Get("#17324d", .2f)));
            BeerPongArt.NoShadows(Shapes.Box("PennantStripe", root, fp + new Vector3(2.4f, 19.6f, -.05f), new Vector3(4.8f, .7f, .06f), Mats.Get("#e8c64a", .2f)));
        }

        /// <summary>Covered grandstands down both lines, outside foul territory, with a low green wall and bunting.</summary>
        static void Grandstands(Transform root)
        {
            var stands = CrowdMat(new Vector2(2.2f, .25f));
            var green = Mats.Get("#1f4d3b", .15f); var roof = Mats.Get("#27483c", .2f); var steel = Mats.Get("#3a4a55", .4f, true);
            Color[] bunting = { Mats.Hex("#c8392f"), Mats.Hex("#f4f1e6"), Mats.Hex("#24467c") };
            foreach (var side in new[] { -1f, 1f })
            {
                var along = Dir(side * Mathf.PI / 4); var outward = Dir(side * 3 * Mathf.PI / 4); var e = new Vector3(0, side * 45, 0);
                float near = 24, far = FenceFeet(FoulAngle) * Ft - 4, len = far - near; var mid = along * (near + len / 2);
                BeerPongArt.NoShadows(Shapes.Box("LineWall", root, mid + outward * 13 + Vector3.up * .7f, new Vector3(.4f, 1.4f, len), green, e));
                for (int k = 0; k < 5; k++)
                    BeerPongArt.NoShadows(Shapes.Box("Grandstand", root, mid + outward * (15.5f + k * 2.6f) + Vector3.up * (1.6f + k * 1.5f), new Vector3(2.8f, 1.9f, len), stands, e));
                BeerPongArt.NoShadows(Shapes.Box("StandBack", root, mid + outward * 29.5f + Vector3.up * 6.5f, new Vector3(.5f, 13, len), roof, e));
                BeerPongArt.NoShadows(Shapes.Box("StandRoof", root, mid + outward * 22.5f + Vector3.up * 13.2f, new Vector3(15.5f, .5f, len + 2), roof, e));
                for (int i = 0; i <= 6; i++) BeerPongArt.NoShadows(Shapes.Cyl("RoofPost", root, along * (near + len * i / 6f) + outward * 15.2f + Vector3.up * 6.6f, .3f, 13.2f, steel));
                int n = Mathf.FloorToInt(len / 2.2f);
                for (int i = 0; i < n; i++)
                    BeerPongArt.NoShadows(Shapes.Cyl("Bunting", root, along * (near + 1.1f + i * 2.2f) + outward * 12.75f + Vector3.up * 1.05f, 1.5f, .06f, Mats.Get(bunting[i % 3], .2f), new Vector3(90, side * 45 + 90, 0)));
            }
        }

        public const float BoardSpray = .38f;

        static void Scoreboard(Transform root, Built b)
        {
            float yawDeg = BoardSpray * Mathf.Rad2Deg; var e = new Vector3(0, yawDeg, 0);
            var back = Dir(BoardSpray); var c = back * (FenceFeet(BoardSpray) * Ft + 9) + Vector3.up * 11.5f;
            var board = Mats.Get("#1c4a38", .2f); var trim = Mats.Get("#e9e4d2", .3f);
            BeerPongArt.NoShadows(Shapes.Box("ScoreboardTrim", root, c + back * .25f, new Vector3(25.2f, 11.2f, .6f), trim, e));
            BeerPongArt.NoShadows(Shapes.Box("Scoreboard", root, c, new Vector3(24, 10, .8f), board, e));
            BeerPongArt.NoShadows(Shapes.Box("ScoreboardCrest", root, c + Vector3.up * 6.2f, new Vector3(7, 2.6f, .8f), board, e));
            BeerPongArt.NoShadows(Shapes.Box("ScoreboardRule", root, c + Vector3.up * 1.1f - back * .42f, new Vector3(22, .18f, .05f), trim, e));
            foreach (var x in new[] { -8f, 8f }) BeerPongArt.NoShadows(Shapes.Box("ScoreboardLeg", root, c + Quaternion.Euler(e) * new Vector3(x, -8.5f, .3f), new Vector3(.9f, 8, .9f), Mats.Get("#1b3d31", .2f)));
            new DotSign("BoardTitle", root, c + Vector3.up * 3f - back * .46f, FieldName, Mats.Hex("#f7f1e1"), 2.1f, 21, yawDeg);
            b.BoardShot = new DotSign("BoardShot", root, c - Vector3.up * 1.9f - back * .46f, "CLEAR THE FENCE", Mats.Hex("#f6c945"), 3.4f, 21, yawDeg, true);
        }

        static void Lights(Transform root)
        {
            var steel = Mats.Get("#3a4a55", .4f, true); var lamp = Mats.Get(new Color(1f, .97f, .85f), .9f, false, true);
            foreach (var spray in new[] { -1.02f, -.42f, .52f, 1.02f })
            {
                var p = OnField(spray, FenceFeet(spray)) + Dir(spray) * 30;
                foreach (var dx in new[] { -1.6f, 1.6f }) BeerPongArt.NoShadows(Shapes.Cyl("LightTower", root, p + Quaternion.Euler(0, spray * Mathf.Rad2Deg, 0) * new Vector3(dx, 17, 0), .45f, 34, steel));
                for (int k = 0; k < 5; k++) BeerPongArt.NoShadows(Shapes.Box("TowerBrace", root, p + Vector3.up * (4 + k * 6.2f), new Vector3(3.4f, .25f, .25f), steel, new Vector3(0, spray * Mathf.Rad2Deg, k % 2 == 0 ? 28 : -28)));
                BeerPongArt.NoShadows(Shapes.Box("LampBank", root, p + Vector3.up * 36.5f, new Vector3(10, 5.5f, .8f), lamp, new Vector3(0, spray * Mathf.Rad2Deg, 0)));
                var glow = BeerPongArt.Billboard("LampGlow", root, p + Vector3.up * 36.5f - Dir(spray) * 1.5f, new Vector2(34, 24), BeerPongArt.SoftDisc, new Color(1f, .95f, .8f, .4f), -7);
                glow.transform.localEulerAngles = new Vector3(0, spray * Mathf.Rad2Deg, 0);
            }
        }
    }
}
