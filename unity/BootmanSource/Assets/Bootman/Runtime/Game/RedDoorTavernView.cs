using System.Collections.Generic;
using Bootman.Domain;
using UnityEngine;

namespace Bootman.Game
{
    /// <summary>
    /// Red Door Tavern beer-pong room, following Chris's renderings (reference-images/beerpong-*): warm pub, brick walls,
    /// bar with stools on the left, red door with "RED DOOR" neon at the back, pendant lamps over a teal-felt table with
    /// a wooden rail and "THE BOOTMAN" on the felt, six hollow red cups.
    /// Coordinates: PongVec (x across, y down the table, z above the cup rims) maps to local (x, RimY + z, y).
    /// TEMPORARY ART: primitive geometry plus procedural cup meshes (see ASSET_REQUESTS.md).
    /// </summary>
    public static class RedDoorTavernView
    {
        public const float TableTop = .76f, CupHeight = .30f, CupTopR = .12f, CupBottomR = .085f, BallR = .05f;
        public const float TableNear = -.15f, TableFar = 3.35f, FeltHalfWidth = .98f;
        public static float RimY => TableTop + CupHeight;
        public const string FeltLogoPath = "Art/beerpong-felt-logo"; public const float FeltLogoZ = .95f, RailHeight = .06f;

        public static Vector3 W(PongVec p) => new Vector3((float)p.X, RimY + (float)p.Z, (float)p.Y);

        public sealed class Built
        {
            public Transform Root; public GameObject[] Cups; public List<Light> Lights = new List<Light>();
        }

        public static Built Build(Transform root)
        {
            var b = new Built { Root = root };
            Room(root, b);
            Bar(root);
            Table(root);
            b.Cups = new GameObject[PongGame.Cups.Length];
            for (int i = 0; i < b.Cups.Length; i++)
            {
                var c = PongGame.Cups[i];
                b.Cups[i] = Cup(root, new Vector3((float)c.X, TableTop + .005f, (float)c.Y), i);
            }
            return b;
        }

        // ---------------------------------------------------------------- room

        static void Room(Transform root, Built b)
        {
            const float w = 9.2f, d = 11.5f, h = 3.8f, brickU = 1.0f, brickV = .64f;
            var panel = BeerPongArt.Textured(BeerPongArt.Wood, Mats.Hex("#5a3420"), new Vector2(6, 1), .45f);
            var beam = BeerPongArt.Textured(BeerPongArt.Wood, Mats.Hex("#4a2a1a"), new Vector2(1, 6), .3f);
            var ceiling = Mats.Get("#22170f", .1f);
            var shell = new List<GameObject>();
            shell.Add(Shapes.Box("Floor", root, new Vector3(0, -.05f, 1.6f), new Vector3(w, .1f, d), BeerPongArt.Textured(BeerPongArt.Planks, Mats.Hex("#a8683c"), new Vector2(6, 4), .5f)));
            Shapes.Box("Rug", root, new Vector3(.3f, .006f, 1.6f), new Vector3(4.2f, .012f, 6.2f), BeerPongArt.Textured(BeerPongArt.Rug, Color.white, Vector2.one, .05f));
            shell.Add(Shapes.Box("Ceiling", root, new Vector3(0, 3.85f, 1.6f), new Vector3(w, .1f, d), ceiling));
            for (int i = 0; i < 4; i++) shell.Add(Shapes.Box("Beam", root, new Vector3(0, 3.72f, -1.2f + i * 2.2f), new Vector3(w, .18f, .22f), beam));

            // Brick walls (procedural running bond), dark wood wainscot below
            shell.Add(Shapes.Box("BackWall", root, new Vector3(0, 1.9f, 6.1f), new Vector3(w, h, .2f), BeerPongArt.Textured(BeerPongArt.Brick, Color.white, new Vector2(w / brickU, h / brickV), .08f)));
            var sideBrick = BeerPongArt.Textured(BeerPongArt.Brick, Color.white, new Vector2(d / brickU, h / brickV), .08f);
            shell.Add(Shapes.Box("LeftWall", root, new Vector3(-4.6f, 1.9f, 1.6f), new Vector3(.2f, h, d), sideBrick));
            shell.Add(Shapes.Box("RightWall", root, new Vector3(4.6f, 1.9f, 1.6f), new Vector3(.2f, h, d), sideBrick));
            shell.Add(Shapes.Box("WainscotBack", root, new Vector3(0, .55f, 5.98f), new Vector3(w, 1.1f, .06f), panel));
            shell.Add(Shapes.Box("WainscotLeft", root, new Vector3(-4.47f, .55f, 1.6f), new Vector3(.06f, 1.1f, d), panel));
            shell.Add(Shapes.Box("WainscotRight", root, new Vector3(4.47f, .55f, 1.6f), new Vector3(.06f, 1.1f, d), panel));
            Shapes.Box("ChairRailBack", root, new Vector3(0, 1.12f, 5.95f), new Vector3(w, .06f, .1f), beam);
            foreach (var g in shell) BeerPongArt.NoShadows(g); // the key light shines "through" the room shell

            var door = Shapes.Node("RedDoor", root, new Vector3(1.4f, 0, 5.95f)).transform;
            Shapes.Box("Frame", door, new Vector3(0, 1.2f, 0), new Vector3(1.4f, 2.45f, .1f), Mats.Get("#2b140c", .4f));
            Shapes.Box("Door", door, new Vector3(0, 1.12f, -.05f), new Vector3(1.16f, 2.22f, .06f), Mats.Get("#b0141c", .55f));
            var pane = Mats.Get(new Color(1f, .78f, .45f), .9f, false, true);
            for (int i = 0; i < 6; i++) Shapes.Box("Pane", door, new Vector3((i % 2 == 0 ? -.2f : .2f), 1.95f - (i / 2) * .3f, -.085f), new Vector3(.32f, .24f, .01f), pane);
            Shapes.Ball("Knob", door, new Vector3(.42f, 1.05f, -.11f), Vector3.one * .07f, Mats.Get("#d4b25a", .8f, true));
            Shapes.Box("NeonBack", root, new Vector3(-1.6f, 2.55f, 5.97f), new Vector3(3.5f, 1.25f, .05f), Mats.Get("#1c0d10", .3f));
            Shapes.Text("Neon", root, new Vector3(-1.6f, 2.68f, 5.93f), "RED DOOR", Mats.Hex("#ff5a4e"), .62f, 0, false);
            Shapes.Text("NeonTag", root, new Vector3(-1.6f, 2.16f, 5.93f), "LINE IT UP. LET IT FLY.", Mats.Hex("#f4b7a4"), .17f, 0, false);
            BeerPongArt.Billboard("NeonHalo", root, new Vector3(-1.6f, 2.55f, 5.9f), new Vector2(5.2f, 2.6f), BeerPongArt.SoftDisc, new Color(1f, .18f, .16f, .38f));
            BeerPongArt.Billboard("DoorGlow", root, new Vector3(1.4f, 1.7f, 5.8f), new Vector2(1.6f, 1.5f), BeerPongArt.SoftDisc, new Color(1f, .7f, .35f, .16f));
            b.Lights.Add(PointLight(root, "NeonGlow", new Vector3(-1.6f, 2.6f, 5.3f), new Color(1f, .25f, .22f), 3.4f, 1.3f));

            // Right wall: dartboard, framed picture, red booth
            var dart = Shapes.Node("Dartboard", root, new Vector3(4.47f, 1.75f, 3.6f), new Vector3(0, 0, 90)).transform;
            Shapes.Cyl("Cabinet", dart, new Vector3(0, -.01f, 0), .62f, .04f, Mats.Get("#2a1a12", .4f));
            Shapes.Cyl("Board", dart, new Vector3(0, -.04f, 0), .45f, .03f, Mats.Get("#1d1d1d", .1f));
            Shapes.Cyl("Ring", dart, new Vector3(0, -.05f, 0), .3f, .03f, Mats.Get("#b33b2c", .1f));
            Shapes.Cyl("Bull", dart, new Vector3(0, -.06f, 0), .06f, .03f, Mats.Get("#2f7a3b", .1f));
            Shapes.Box("Picture", root, new Vector3(4.46f, 2.1f, 1.2f), new Vector3(.05f, .7f, .9f), Mats.Get("#3a2a1c", .4f));
            Shapes.Box("PictureArt", root, new Vector3(4.43f, 2.1f, 1.2f), new Vector3(.02f, .56f, .76f), Mats.Get("#8d7a5c", .2f));
            Shapes.Box("BoothSeat", root, new Vector3(3.9f, .45f, 4.9f), new Vector3(1.1f, .2f, 1.6f), Mats.Get("#7a1d22", .45f));
            Shapes.Box("BoothBack", root, new Vector3(4.35f, .95f, 4.9f), new Vector3(.25f, 1.0f, 1.6f), Mats.Get("#7a1d22", .45f));
            Shapes.Box("BoothTable", root, new Vector3(3.1f, .72f, 4.9f), new Vector3(.7f, .05f, 1.1f), Mats.Get("#3b2416", .5f));
            Shapes.Ball("Candle", root, new Vector3(3.1f, .8f, 4.9f), Vector3.one * .08f, Mats.Get(new Color(1f, .75f, .4f), .9f, false, true));

            // Pendant lamps over the table
            float[] zs = { .45f, 1.7f, 2.95f };
            foreach (var z in zs)
            {
                var lamp = Shapes.Node("Pendant", root, new Vector3(0, .5f, z)).transform;
                Shapes.Cyl("Cord", lamp, new Vector3(0, 3.0f, 0), .015f, .7f, Mats.Get("#111111", .2f));
                Shapes.Cyl("Shade", lamp, new Vector3(0, 2.55f, 0), .46f, .16f, Mats.Get("#1f2a26", .6f, true));
                Shapes.Cyl("ShadeTop", lamp, new Vector3(0, 2.66f, 0), .22f, .08f, Mats.Get("#1f2a26", .6f, true));
                Shapes.Ball("Bulb", lamp, new Vector3(0, 2.46f, 0), Vector3.one * .15f, Mats.Get(new Color(1f, .85f, .55f), .9f, false, true));
                BeerPongArt.Billboard("LampHalo", lamp, new Vector3(0, 2.44f, -.02f), new Vector2(1.1f, .9f), BeerPongArt.SoftDisc, new Color(1f, .8f, .5f, .3f));
                BeerPongArt.FlatDecal("LampPool", lamp, new Vector3(0, TableTop + .004f - .5f, 0), new Vector2(1.7f, 1.5f), BeerPongArt.SoftDisc, new Color(1f, .9f, .6f, .1f), -2);
                b.Lights.Add(PointLight(lamp, "LampLight", new Vector3(0, 2.1f, 0), new Color(1f, .86f, .68f), 5f, 1.7f));
            }
        }

        static Light PointLight(Transform p, string n, Vector3 pos, Color c, float range, float intensity)
        {
            var l = Shapes.Node(n, p, pos).AddComponent<Light>();
            l.type = LightType.Point; l.color = c; l.range = range; l.intensity = intensity; l.shadows = LightShadows.None;
            return l;
        }

        static void Bar(Transform root)
        {
            var dark = BeerPongArt.Textured(BeerPongArt.Wood, Mats.Hex("#553020"), new Vector2(1, 5), .5f); var top = BeerPongArt.Textured(BeerPongArt.Wood, Mats.Hex("#96552e"), new Vector2(1, 5), .75f); var brass = Mats.Get("#c9a24a", .8f, true);
            Shapes.Box("BarCounter", root, new Vector3(-3.55f, .53f, 2.1f), new Vector3(.9f, 1.06f, 6.4f), dark);
            Shapes.Box("BarTop", root, new Vector3(-3.5f, 1.09f, 2.1f), new Vector3(1.05f, .06f, 6.5f), top);
            Shapes.Box("FootRail", root, new Vector3(-3.05f, .22f, 2.1f), new Vector3(.04f, .04f, 6.2f), brass);
            for (int i = 0; i < 3; i++)
            {
                var tap = Shapes.Node("Tap", root, new Vector3(-3.65f, 1.12f, 3.4f + i * .3f)).transform;
                Shapes.Cyl("Pipe", tap, new Vector3(0, .2f, 0), .05f, .4f, brass);
                Shapes.Cyl("Handle", tap, new Vector3(.06f, .42f, 0), .04f, .16f, Mats.Get("#1a1a1a", .4f));
            }
            var seat = Mats.Get("#6e1c1c", .5f); var metal = Mats.Get("#2a2a2a", .6f, true);
            for (int i = 0; i < 5; i++)
            {
                float z = -.4f + i * 1.2f;
                Shapes.Cyl("StoolPost", root, new Vector3(-2.75f, .38f, z), .06f, .76f, metal);
                Shapes.Cyl("StoolSeat", root, new Vector3(-2.75f, .8f, z), .44f, .1f, seat);
                Shapes.Cyl("StoolBase", root, new Vector3(-2.75f, .02f, z), .36f, .03f, metal);
            }
            // Back bar shelves with bottles
            var shelf = Mats.Get("#4a2a18", .5f);
            Color[] glass = { Mats.Hex("#7a4b17"), Mats.Hex("#2f5a2c"), Mats.Hex("#c9b98f"), Mats.Hex("#5a1e1e"), Mats.Hex("#a36a1f") };
            var rnd = new System.Random(7);
            for (int s = 0; s < 3; s++)
            {
                float y = 1.45f + s * .5f;
                Shapes.Box("Shelf", root, new Vector3(-4.33f, y, 2.1f), new Vector3(.3f, .04f, 5.6f), shelf);
                for (int k = 0; k < 16; k++)
                {
                    var m = Mats.Get(glass[rnd.Next(glass.Length)], .85f);
                    float z = -.4f + k * .34f + (float)rnd.NextDouble() * .08f, h = .26f + (float)rnd.NextDouble() * .12f;
                    Shapes.Cyl("Bottle", root, new Vector3(-4.33f, y + .02f + h / 2, z), .075f, h, m);
                    Shapes.Cyl("Neck", root, new Vector3(-4.33f, y + .02f + h + .05f, z), .03f, .1f, m);
                }
            }
            Shapes.Box("BarMirror", root, new Vector3(-4.48f, 2.05f, 2.1f), new Vector3(.02f, 1.5f, 5.8f), Mats.Get("#3d4a4f", .95f, true));
        }

        // ---------------------------------------------------------------- table

        static void Table(Transform root)
        {
            float len = TableFar - TableNear, mid = (TableNear + TableFar) / 2;
            var wood = BeerPongArt.Textured(BeerPongArt.Wood, Mats.Hex("#9a5530"), new Vector2(1, 4), .65f); var woodEnd = BeerPongArt.Textured(BeerPongArt.Wood, Mats.Hex("#9a5530"), new Vector2(4, 1), .65f); var woodDark = BeerPongArt.Textured(BeerPongArt.Wood, Mats.Hex("#5a301c"), new Vector2(1, 3), .5f); var brass = Mats.Get("#caa24c", .85f, true);
            var t = Shapes.Node("PongTable", root, Vector3.zero).transform;
            Shapes.Box("Felt", t, new Vector3(0, TableTop - .005f, mid), new Vector3(FeltHalfWidth * 2, .02f, len), BeerPongArt.Textured(BeerPongArt.Felt, Mats.Hex("#0c6670"), new Vector2(5, 9), .04f));
            Shapes.Box("Bed", t, new Vector3(0, TableTop - .07f, mid), new Vector3(FeltHalfWidth * 2 + .3f, .12f, len + .3f), wood);
            Shapes.Box("Apron", t, new Vector3(0, TableTop - .2f, mid), new Vector3(FeltHalfWidth * 2 + .22f, .16f, len + .22f), woodDark);
            // Raised rail around the felt
            float rw = .13f, rh = .07f, x = FeltHalfWidth + rw / 2;
            Shapes.Box("RailL", t, new Vector3(-x, TableTop + rh / 2 - .01f, mid), new Vector3(rw, rh, len + rw * 2), wood);
            Shapes.Box("RailR", t, new Vector3(x, TableTop + rh / 2 - .01f, mid), new Vector3(rw, rh, len + rw * 2), wood);
            Shapes.Box("RailFar", t, new Vector3(0, TableTop + rh / 2 - .01f, TableFar + rw / 2), new Vector3(FeltHalfWidth * 2, rh, rw), woodEnd);
            Shapes.Box("RailNear", t, new Vector3(0, TableTop + rh / 2 - .01f, TableNear - rw / 2), new Vector3(FeltHalfWidth * 2, rh, rw), woodEnd);
            foreach (var cx in new[] { -x, x }) foreach (var cz in new[] { TableNear - rw / 2, TableFar + rw / 2 })
                    Shapes.Box("BrassCorner", t, new Vector3(cx, TableTop + rh / 2, cz), new Vector3(rw + .02f, rh + .02f, rw + .02f), brass);
            foreach (var lx in new[] { -FeltHalfWidth + .05f, FeltHalfWidth - .05f }) foreach (var lz in new[] { TableNear + .15f, mid, TableFar - .15f })
                    Shapes.Box("Leg", t, new Vector3(lx, (TableTop - .28f) / 2, lz), new Vector3(.12f, TableTop - .28f, .12f), woodDark);
            // Felt markings as in the renderings: a cream border line inset from the rail and the Bootman mark mid-table
            var line = Mats.Get(new Color(.86f, .82f, .62f), .1f);
            float inset = .09f, ly = TableTop + .006f, lw = .012f;
            Shapes.Box("BorderL", t, new Vector3(-FeltHalfWidth + inset, ly, mid), new Vector3(lw, .002f, len - inset * 2), line);
            Shapes.Box("BorderR", t, new Vector3(FeltHalfWidth - inset, ly, mid), new Vector3(lw, .002f, len - inset * 2), line);
            Shapes.Box("BorderNear", t, new Vector3(0, ly, TableNear + inset), new Vector3(FeltHalfWidth * 2 - inset * 2, .002f, lw), line);
            Shapes.Box("BorderFar", t, new Vector3(0, ly, TableFar - inset), new Vector3(FeltHalfWidth * 2 - inset * 2, .002f, lw), line);
            var logo = Resources.Load<Texture2D>(FeltLogoPath);
            if (logo != null) BeerPongArt.FlatDecal("FeltLogo", t, new Vector3(0, TableTop + .0075f, FeltLogoZ), new Vector2(1.3f, .65f), logo, new Color(.95f, .9f, .72f, .9f), -1);
            else Shapes.Text("FeltTitle", t, new Vector3(0, TableTop + .008f, FeltLogoZ), "THE BOOTMAN", Mats.Hex("#e8c46a"), .16f);
            foreach (var (d, label) in new[] { (.9144f, "3 ft"), (1.8288f, "6 ft") })
            {
                Shapes.Box("Tick", t, new Vector3(x, TableTop + rh - .005f, d), new Vector3(rw, .004f, .015f), Mats.Get("#f2e6c8", .2f));
                Shapes.Text("TickLabel", t, new Vector3(x + .02f, TableTop + rh, d + .09f), label, Mats.Hex("#f2e6c8"), .06f, -90);
            }
            // Ball rack at Bootman's end, as in the renderings
            var rack = Shapes.Node("BallRack", t, new Vector3(-.62f, TableTop + .01f, TableNear + .18f)).transform;
            Shapes.Box("Tray", rack, new Vector3(0, .02f, 0), new Vector3(.42f, .04f, .2f), woodDark);
            for (int i = 0; i < 4; i++) Shapes.Ball("SpareBall", rack, new Vector3(-.15f + i * .1f, .07f, 0), Vector3.one * BallR * 2, Mats.Get("#f6f3ea", .7f));
        }

        // ---------------------------------------------------------------- cups

        static Mesh _wall, _rim, _base;
        static Material _red, _white;

        public static GameObject Cup(Transform parent, Vector3 basePos, int index)
        {
            if (_wall == null)
            {
                // Outer wall: truncated cone. Normal for a profile step (dr, dy) is (dy, -dr), pointing out of the cup.
                _wall = Lathe(new[] { new Vector2(CupBottomR, 0), new Vector2(CupTopR, CupHeight) }, null, 36);
                var ring = new List<Vector2>(); var ringN = new List<Vector2>();
                for (int i = 0; i <= 10; i++) { float a = i / 10f * Mathf.PI * 2; ring.Add(new Vector2(CupTopR + Mathf.Cos(a) * .009f, CupHeight + Mathf.Sin(a) * .009f)); ringN.Add(new Vector2(Mathf.Cos(a), Mathf.Sin(a))); }
                _rim = Lathe(ring.ToArray(), ringN.ToArray(), 36);
                _base = Lathe(new[] { new Vector2(0, .003f), new Vector2(CupBottomR, .003f) }, new[] { Vector2.up, Vector2.up }, 36);
                _red = new Material(Mats.Get("#cf2630", .6f)) { name = "CupRed" };
                _white = new Material(Mats.Get("#f5efe4", .5f)) { name = "CupRim" };
                foreach (var m in new[] { _red, _white }) { if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0); m.doubleSidedGI = true; }
            }
            var cup = Shapes.Node("Cup" + index, parent, basePos);
            Part(cup.transform, "Wall", _wall, _red); Part(cup.transform, "Rim", _rim, _white); Part(cup.transform, "Base", _base, _red);
            return cup;
        }

        static void Part(Transform p, string n, Mesh mesh, Material m)
        {
            var go = Shapes.Node(n, p, Vector3.zero);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = m; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.TwoSided;
        }

        /// <summary>Surface of revolution around local Y. profile = (radius, height). The cup material renders both
        /// faces, so the inside of the cup is visible and lit.</summary>
        public static Mesh Lathe(Vector2[] profile, Vector2[] normals, int segs)
        {
            int rows = profile.Length, cols = segs + 1;
            var v = new Vector3[rows * cols]; var n = new Vector3[rows * cols]; var tris = new List<int>();
            for (int r = 0; r < rows; r++)
            {
                Vector2 pn;
                if (normals != null) pn = normals[r];
                else { var d = profile[Mathf.Min(r + 1, rows - 1)] - profile[Mathf.Max(r - 1, 0)]; pn = new Vector2(d.y, -d.x).normalized; }
                for (int c = 0; c < cols; c++)
                {
                    float a = c / (float)segs * Mathf.PI * 2, ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                    v[r * cols + c] = new Vector3(profile[r].x * ca, profile[r].y, profile[r].x * sa);
                    n[r * cols + c] = new Vector3(pn.x * ca, pn.y, pn.x * sa).normalized;
                }
            }
            for (int r = 0; r < rows - 1; r++)
                for (int c = 0; c < segs; c++)
                {
                    int i0 = r * cols + c, i1 = i0 + 1, j0 = i0 + cols, j1 = j0 + 1;
                    tris.AddRange(new[] { i0, j0, i1, i1, j0, j1 });
                }
            var mesh = new Mesh { name = "Lathe", vertices = v, normals = n };
            mesh.SetTriangles(tris, 0); mesh.RecalculateBounds();
            return mesh;
        }
    }
}
