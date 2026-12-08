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
    /// Dressing from the same renderings: double red door with brass handles and sconces, neon tube frame, tufted booth
    /// pair, background patrons (see <see cref="BuildPatrons"/>), barrel, plants, and a ball tray hung off the near rail.
    /// TEMPORARY ART: this is still temporary procedural art, primitive geometry plus procedural cup meshes and
    /// code-generated textures, standing in for authored tavern models (see ASSET_REQUESTS.md).
    /// </summary>
    public static class RedDoorTavernView
    {
        // Geometry comes from the rules (PongTuning) so the art, the physics and the preview can never disagree.
        static readonly PongTuning T = PongTuning.Standard();
        public const float TableTop = .76f;
        public static readonly float CupHeight = (float)T.CupHeight, CupTopR = (float)T.CupTopRadius, CupBottomR = (float)T.CupBottomRadius, BallR = (float)T.BallRadius;
        public static readonly float TableNear = (float)T.TableNear, TableFar = (float)T.TableFar, FeltHalfWidth = (float)T.TableHalfWidth, RailHeight = (float)T.RailHeight;
        public static float RimY => TableTop + CupHeight;
        public const string FeltLogoPath = "Art/beerpong-felt-logo"; public const float FeltLogoZ = .95f;

        /// <summary>Rules space (x across, y down the table, z above the felt) to tavern space.</summary>
        public static Vector3 W(PongVec p) => new Vector3((float)p.X, TableTop + (float)p.Z, (float)p.Y);

        public sealed class Built
        {
            public Transform Root; public GameObject[] Cups; public List<Light> Lights = new List<Light>();
            /// <summary>Root transform of each background patron (animate localPosition to make them bob or cheer).</summary>
            public List<Transform> Patrons = new List<Transform>();
        }

        // Ball tray: hangs off the outside of the near rail, left of Bootman, so nothing stands on the felt.
        const float TrayW = .40f, TrayD = .22f, TrayX = -.86f;
        static readonly float TrayZ = TableNear - .15f - TrayD / 2;
        /// <summary>Where a hand picks up a ball: a point just above the balls in the tray ("BallRack"), in tavern space.</summary>
        public static readonly Vector3 BallTray = new Vector3(TrayX, TableTop + .08f, TrayZ);

        public static Built Build(Transform root)
        {
            var b = new Built { Root = root };
            Room(root, b);
            Bar(root);
            Table(root);
            b.Patrons = BuildPatrons(root);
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

            Door(root);
            Shapes.Box("NeonBack", root, new Vector3(-1.6f, 2.55f, 5.97f), new Vector3(3.5f, 1.25f, .05f), Mats.Get("#1c0d10", .3f));
            Shapes.Text("Neon", root, new Vector3(-1.6f, 2.68f, 5.93f), "RED DOOR", Mats.Hex("#ff5a4e"), .62f, 0, false);
            Shapes.Text("NeonTag", root, new Vector3(-1.6f, 2.16f, 5.93f), "LINE IT UP. LET IT FLY.", Mats.Hex("#f4b7a4"), .17f, 0, false);
            BeerPongArt.Billboard("NeonHalo", root, new Vector3(-1.6f, 2.55f, 5.9f), new Vector2(5.2f, 2.6f), BeerPongArt.SoftDisc, new Color(1f, .18f, .16f, .38f));
            BeerPongArt.Billboard("DoorGlow", root, new Vector3(1.4f, 1.7f, 5.8f), new Vector2(1.6f, 1.5f), BeerPongArt.SoftDisc, new Color(1f, .7f, .35f, .16f));
            b.Lights.Add(PointLight(root, "NeonGlow", new Vector3(-1.6f, 2.6f, 5.3f), new Color(1f, .25f, .22f), 3.4f, 1.3f));
            // Neon tubing: an underline below the lettering and a frame around the sign board
            var tube = Mats.Get(new Color(1f, .36f, .3f), .9f, false, true);
            Shapes.Box("NeonUnderline", root, new Vector3(-1.6f, 2.38f, 5.93f), new Vector3(2.3f, .03f, .03f), tube);
            foreach (var ty in new[] { 2.0f, 3.1f }) Shapes.Box("NeonTube", root, new Vector3(-1.6f, ty, 5.93f), new Vector3(3.33f, .03f, .03f), tube);
            foreach (var tx in new[] { -3.25f, .05f }) Shapes.Box("NeonTube", root, new Vector3(tx, 2.55f, 5.93f), new Vector3(.03f, 1.1f, .03f), tube);
            // The only two extra real lights: short-range warm fills at the door and over the lounge corner. Ranges stop
            // short of the pong table so its own lighting is unchanged.
            b.Lights.Add(PointLight(root, "DoorSconceLight", new Vector3(1.4f, 1.9f, 5.35f), new Color(1f, .74f, .46f), 2.0f, 1.4f));
            b.Lights.Add(PointLight(root, "LoungeLight", new Vector3(2.8f, 2.1f, 3.5f), new Color(1f, .8f, .56f), 2.5f, 1.3f));

            // Right wall: dartboard, framed picture, red booth pair
            var dart = Shapes.Node("Dartboard", root, new Vector3(4.47f, 1.75f, 3.6f), new Vector3(0, 0, 90)).transform;
            Shapes.Cyl("Cabinet", dart, new Vector3(0, -.01f, 0), .62f, .04f, Mats.Get("#2a1a12", .4f));
            Shapes.Cyl("Board", dart, new Vector3(0, -.04f, 0), .45f, .03f, Mats.Get("#1d1d1d", .1f));
            Shapes.Cyl("Ring", dart, new Vector3(0, -.05f, 0), .3f, .03f, Mats.Get("#b33b2c", .1f));
            Shapes.Cyl("Bull", dart, new Vector3(0, -.06f, 0), .06f, .03f, Mats.Get("#2f7a3b", .1f));
            Shapes.Box("Picture", root, new Vector3(4.46f, 2.1f, 1.2f), new Vector3(.05f, .7f, .9f), Mats.Get("#3a2a1c", .4f));
            Shapes.Box("PictureArt", root, new Vector3(4.43f, 2.1f, 1.2f), new Vector3(.02f, .56f, .76f), Mats.Get("#8d7a5c", .2f));
            Booth(root);
            Dressing(root);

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

        /// <summary>Double red door on the back wall: two panelled leaves with lit panes, brass pull handles and kick
        /// plates, a dark frame with a header, and a lantern sconce either side.</summary>
        static void Door(Transform root)
        {
            var door = Shapes.Node("RedDoor", root, new Vector3(1.4f, 0, 5.95f)).transform; // local -Z faces the room
            var frame = Mats.Get("#2b140c", .4f); var red = Mats.Get("#b0141c", .55f); var redDark = Mats.Get("#8a0f17", .5f); var brass = Mats.Get("#d4b25a", .8f, true);
            var pane = Mats.Get(new Color(1f, .76f, .44f), .9f, false, true);
            Shapes.Box("Frame", door, new Vector3(0, 1.26f, -.02f), new Vector3(1.74f, 2.52f, .14f), frame);
            Shapes.Box("Header", door, new Vector3(0, 2.57f, -.04f), new Vector3(1.92f, .12f, .2f), frame);
            foreach (var sx in new[] { -1f, 1f })
            {
                float lx = sx * .375f;
                Shapes.Box("Leaf", door, new Vector3(lx, 1.17f, -.105f), new Vector3(.74f, 2.3f, .05f), red);
                for (int i = 0; i < 4; i++) Shapes.Box("Pane", door, new Vector3(lx + (i % 2 == 0 ? -.15f : .15f), 1.9f - (i / 2) * .37f, -.132f), new Vector3(.24f, .31f, .01f), pane);
                Shapes.Box("Panel", door, new Vector3(lx, .68f, -.133f), new Vector3(.54f, .72f, .012f), redDark);
                Shapes.Box("KickPlate", door, new Vector3(lx, .12f, -.133f), new Vector3(.66f, .16f, .008f), brass);
                Shapes.Box("HandlePlate", door, new Vector3(sx * .075f, 1.12f, -.133f), new Vector3(.06f, .42f, .008f), brass);
                Shapes.Cyl("Handle", door, new Vector3(sx * .075f, 1.12f, -.17f), .03f, .32f, brass);

                var sc = Shapes.Node("Sconce", door, new Vector3(sx * 1.08f, 1.8f, .05f)).transform; // on the brick face
                var iron = Mats.Get("#1a1512", .5f, true);
                BeerPongArt.Billboard("WallGlow", sc, new Vector3(0, 0, -.006f), new Vector2(1.3f, 1.6f), BeerPongArt.SoftDisc, new Color(1f, .62f, .3f, .22f), -1);
                Shapes.Box("Plate", sc, new Vector3(0, 0, -.012f), new Vector3(.1f, .28f, .024f), iron);
                Shapes.Box("Arm", sc, new Vector3(0, .1f, -.09f), new Vector3(.03f, .03f, .16f), iron);
                Shapes.Cyl("Cap", sc, new Vector3(0, .1f, -.17f), .16f, .03f, iron);
                Shapes.Cyl("Glass", sc, new Vector3(0, 0, -.17f), .11f, .18f, pane);
                Shapes.Cyl("Base", sc, new Vector3(0, -.1f, -.17f), .13f, .02f, iron);
                BeerPongArt.Billboard("SconceHalo", sc, new Vector3(0, 0, -.27f), new Vector2(.8f, .8f), BeerPongArt.SoftDisc, new Color(1f, .78f, .42f, .34f));
            }
            BeerPongArt.NoShadows(door.gameObject);
        }

        /// <summary>Booth pair in the back right corner: two tufted benches facing each other across a table with a candle.
        /// Bench backs are kept low (1.1 m) so seated patrons show over the near one.</summary>
        static void Booth(Transform root)
        {
            var booth = Shapes.Node("Booth", root, new Vector3(BoothX, 0, 4.85f)).transform;
            var leather = BeerPongArt.Textured(BeerPongArt.Tufted, Mats.Hex("#8a2026"), new Vector2(4, 2), .5f);
            var roll = Mats.Get("#74191f", .55f); var wood = BeerPongArt.Textured(BeerPongArt.Wood, Mats.Hex("#4a2a1a"), new Vector2(1, 2), .45f);
            foreach (var s in new[] { -1f, 1f }) // -1: bench nearer the camera (faces +Z), +1: bench against the back wall
            {
                Shapes.Box("BenchBase", booth, new Vector3(0, .16f, s * .74f), new Vector3(1.1f, .32f, .6f), wood);
                Shapes.Box("BenchSeat", booth, new Vector3(0, .41f, s * .72f), new Vector3(1.06f, .18f, .52f), leather);
                Shapes.Box("BenchBack", booth, new Vector3(0, .71f, s * 1.0f), new Vector3(1.1f, .78f, .16f), leather);
                Shapes.Cyl("BenchRoll", booth, new Vector3(0, 1.1f, s * 1.0f), .2f, 1.1f, roll, new Vector3(0, 0, 90));
            }
            Shapes.Box("BoothTable", booth, new Vector3(-.05f, .74f, 0), new Vector3(.86f, .05f, .64f), BeerPongArt.Textured(BeerPongArt.Wood, Mats.Hex("#6a3d22"), new Vector2(1, 1), .6f));
            Shapes.Cyl("BoothTablePost", booth, new Vector3(-.05f, .36f, 0), .1f, .72f, Mats.Get("#2a2a2a", .6f, true));
            Shapes.Box("BoothTableFoot", booth, new Vector3(-.05f, .015f, 0), new Vector3(.42f, .03f, .42f), Mats.Get("#2a2a2a", .6f, true));
            Candle(booth, new Vector3(-.05f, .765f, 0));
            BeerPongArt.NoShadows(booth.gameObject);
        }

        /// <summary>Table candle in a glass holder with a fake glow; pos is the table surface.</summary>
        static void Candle(Transform p, Vector3 pos)
        {
            Shapes.Cyl("CandleGlass", p, pos + new Vector3(0, .05f, 0), .08f, .1f, Mats.Get(new Color(.85f, .5f, .2f), .9f, false, true));
            Shapes.Ball("Candle", p, pos + new Vector3(0, .1f, 0), Vector3.one * .05f, Mats.Get(new Color(1f, .9f, .6f), .9f, false, true));
            BeerPongArt.Billboard("CandleHalo", p, pos + new Vector3(0, .1f, -.05f), new Vector2(.6f, .6f), BeerPongArt.SoftDisc, new Color(1f, .72f, .36f, .32f));
        }

        /// <summary>Decorative hanging lamp with a fake glow and no Light component. pos is the shade.</summary>
        static void DecoPendant(Transform root, Vector3 pos, float shadeD, string shadeHex)
        {
            var lamp = Shapes.Node("DecoPendant", root, pos).transform; float cord = 3.8f - pos.y;
            Shapes.Cyl("Cord", lamp, new Vector3(0, cord / 2, 0), .012f, cord, Mats.Get("#111111", .2f));
            Shapes.Cyl("Shade", lamp, Vector3.zero, shadeD, .13f, Mats.Get(shadeHex, .6f, true));
            Shapes.Ball("Bulb", lamp, new Vector3(0, -.08f, 0), Vector3.one * .11f, Mats.Get(new Color(1f, .85f, .55f), .9f, false, true));
            BeerPongArt.Billboard("LampHalo", lamp, new Vector3(0, -.1f, -.02f), new Vector2(.85f, .7f), BeerPongArt.SoftDisc, new Color(1f, .8f, .5f, .26f));
            BeerPongArt.NoShadows(lamp.gameObject);
        }

        /// <summary>Background dressing outside the play volume: lamps over the bar and lounge, a high table, a barrel by
        /// the door, a plant on the bar, ivy and a framed picture on the back wall.</summary>
        static void Dressing(Transform root)
        {
            foreach (var z in new[] { .3f, 2.1f, 3.9f }) DecoPendant(root, new Vector3(-3.35f, 2.55f, z), .34f, "#8a6a2c");
            DecoPendant(root, new Vector3(HighTable.x, 2.4f, HighTable.z), .4f, "#1f2a26");
            DecoPendant(root, new Vector3(BoothX - .05f, 2.15f, 4.85f), .36f, "#1f2a26");

            var ht = Shapes.Node("HighTable", root, HighTable).transform; var metal = Mats.Get("#2a2a2a", .6f, true);
            Shapes.Cyl("Top", ht, new Vector3(0, 1.05f, 0), .62f, .04f, BeerPongArt.Textured(BeerPongArt.Wood, Mats.Hex("#6a3d22"), new Vector2(1, 1), .6f));
            Shapes.Cyl("Post", ht, new Vector3(0, .52f, 0), .07f, 1.02f, metal);
            Shapes.Cyl("Foot", ht, new Vector3(0, .015f, 0), .42f, .03f, metal);
            var amber = Mats.Get("#b8862e", .8f);
            Shapes.Cyl("Glass", ht, new Vector3(-.16f, 1.14f, -.06f), .07f, .14f, amber);
            Shapes.Cyl("Glass", ht, new Vector3(.12f, 1.14f, .14f), .07f, .14f, amber);
            Candle(ht, new Vector3(.05f, 1.07f, -.1f));
            BeerPongArt.NoShadows(ht.gameObject);

            var barrel = Shapes.Node("Barrel", root, new Vector3(4.1f, 0, 5.45f)).transform;
            var stave = BeerPongArt.Textured(BeerPongArt.Wood, Mats.Hex("#7a4a2a"), new Vector2(3, 1), .35f); var hoop = Mats.Get("#2b2622", .6f, true);
            Shapes.Cyl("Body", barrel, new Vector3(0, .45f, 0), .56f, .9f, stave);
            Shapes.Cyl("Belly", barrel, new Vector3(0, .45f, 0), .64f, .46f, stave);
            foreach (var hy in new[] { .1f, .8f }) Shapes.Cyl("Hoop", barrel, new Vector3(0, hy, 0), .58f, .04f, hoop);
            foreach (var hy in new[] { .24f, .66f }) Shapes.Cyl("Hoop", barrel, new Vector3(0, hy, 0), .655f, .04f, hoop);
            BeerPongArt.NoShadows(barrel.gameObject);

            Color[] green = { Mats.Hex("#2f5a2c"), Mats.Hex("#3d6b34"), Mats.Hex("#27492a") };
            var plant = Shapes.Node("BarPlant", root, new Vector3(-3.55f, 1.12f, 4.95f)).transform; // on the far end of the bar top
            Shapes.Cyl("Pot", plant, new Vector3(0, .11f, 0), .24f, .22f, Mats.Get("#7a4630", .3f));
            Vector4[] leaves = { new Vector4(0, .34f, 0, .3f), new Vector4(-.13f, .46f, .05f, .24f), new Vector4(.14f, .5f, -.04f, .26f), new Vector4(.02f, .64f, .08f, .22f), new Vector4(-.05f, .78f, -.05f, .16f) };
            for (int i = 0; i < leaves.Length; i++) Shapes.Ball("Leaf", plant, new Vector3(leaves[i].x, leaves[i].y, leaves[i].z), Vector3.one * leaves[i].w, Mats.Get(green[i % 3], .3f));
            BeerPongArt.NoShadows(plant.gameObject);

            var ivy = Shapes.Node("Ivy", root, new Vector3(2.9f, 0, 5.95f)).transform; // trailing down the brick right of the door
            Vector4[] trail = { new Vector4(-.1f, 3.5f, 0, .5f), new Vector4(.25f, 3.42f, 0, .42f), new Vector4(-.2f, 3.15f, 0, .4f), new Vector4(.12f, 3.0f, 0, .36f), new Vector4(-.14f, 2.75f, 0, .3f), new Vector4(.02f, 2.5f, 0, .26f), new Vector4(-.08f, 2.28f, 0, .2f) };
            for (int i = 0; i < trail.Length; i++) Shapes.Ball("IvyClump", ivy, new Vector3(trail[i].x, trail[i].y, 0), new Vector3(trail[i].w, trail[i].w, .16f), Mats.Get(green[i % 3], .3f));
            BeerPongArt.NoShadows(ivy.gameObject);

            // Framed picture on the back wall above the booth
            BeerPongArt.NoShadows(Shapes.Box("BackPicture", root, new Vector3(3.75f, 2.2f, 5.98f), new Vector3(.96f, .76f, .05f), Mats.Get("#3a2a1c", .4f)));
            BeerPongArt.NoShadows(Shapes.Prim(PrimitiveType.Quad, "BackPictureArt", root, new Vector3(3.75f, 2.2f, 5.95f), new Vector3(.82f, .62f, 1), BeerPongArt.Textured(BeerPongArt.Painting, Color.white, Vector2.one, .15f)));
        }

        // ---------------------------------------------------------------- patrons

        static readonly Vector3 HighTable = new Vector3(2.5f, 0, 2.6f);
        const float BoothX = 3.0f;   // far enough left to sit inside the gameplay camera's frame
        const float StoolSeatTop = .85f, BoothSeatTop = .5f;

        /// <summary>Seven stylised background patrons (primitives only, muted and darkened, no shadows): two on bar
        /// stools, two in the booth, three standing round the high table on the right. Returns each patron's root
        /// transform; the root is a plain parent node, so its localPosition can be animated (bob, cheer).</summary>
        public static List<Transform> BuildPatrons(Transform root)
        {
            var list = new List<Transform>();
            var all = Shapes.Node("Patrons", root, Vector3.zero).transform;
            // name, position (floor point), yaw (0 faces +Z), seat-top height (0 = standing), look index, holds a glass
            list.Add(Patron(all, "PatronStoolA", new Vector3(-2.75f, 0, 3.2f), 60, StoolSeatTop, 0, true));
            list.Add(Patron(all, "PatronStoolB", new Vector3(-2.75f, 0, 4.4f), 150, StoolSeatTop, 1, false));
            list.Add(Patron(all, "PatronBoothA", new Vector3(BoothX - .23f, 0, 4.15f), 0, BoothSeatTop, 2, false));
            list.Add(Patron(all, "PatronBoothB", new Vector3(BoothX + .17f, 0, 5.55f), 180, BoothSeatTop, 3, true));
            list.Add(Patron(all, "PatronStandA", new Vector3(1.95f, 0, 2.4f), 70, 0, 4, true));
            list.Add(Patron(all, "PatronStandB", new Vector3(3.07f, 0, 2.35f), -100, 0, 5, false));
            list.Add(Patron(all, "PatronStandC", new Vector3(2.37f, 0, 3.2f), 172, 0, 6, true));
            for (int i = 4; i < 7; i++) // blob shadows stay on the floor when a patron hops
                BeerPongArt.FlatDecal("PatronShadow", all, new Vector3(list[i].localPosition.x, .02f, list[i].localPosition.z), new Vector2(.75f, .75f), BeerPongArt.SoftDisc, new Color(0, 0, 0, .38f), -3);
            return list;
        }

        static readonly string[] PatronShirt = { "#5b6b7a", "#7a5a48", "#5d6e52", "#8a7f6a", "#4a4458", "#6b3b3b", "#44606a" };
        static readonly string[] PatronPants = { "#2e3138", "#3a332c", "#2a2f3a" };
        static readonly string[] PatronSkin = { "#c49a7a", "#8d6748", "#d7b08f", "#6b4a34" };
        static readonly string[] PatronHair = { "#1e1611", "#3a2718", "#6a5a48", "#141414", "#4a2a1c" };

        static Material PatronMat(string hex) { var c = Mats.Hex(hex) * .72f; c.a = 1; return Mats.Get(c, .2f); }

        static Transform Patron(Transform parent, string name, Vector3 pos, float yaw, float seatTop, int look, bool glass)
        {
            float s = .95f + (look % 3) * .04f; bool seated = seatTop > 0;
            var p = Shapes.Node(name, parent, pos, new Vector3(0, yaw, 0)).transform; p.localScale = Vector3.one * s;
            Material shirt = PatronMat(PatronShirt[look % PatronShirt.Length]), pants = PatronMat(PatronPants[look % PatronPants.Length]), skin = PatronMat(PatronSkin[look % PatronSkin.Length]), hair = PatronMat(PatronHair[look % PatronHair.Length]);
            float hip = seated ? seatTop / s : .82f; // local height of the hips; the figure faces local +Z
            if (seated)
            {
                float shin = Mathf.Min(hip, .5f);
                Shapes.Box("Thighs", p, new Vector3(0, hip + .06f, .2f), new Vector3(.34f, .15f, .44f), pants);
                Shapes.Box("Shins", p, new Vector3(0, hip + .02f - shin / 2, .36f), new Vector3(.32f, shin, .14f), pants);
            }
            else foreach (var lx in new[] { -.1f, .1f }) Shapes.Cyl("Leg", p, new Vector3(lx, .41f, 0), .15f, .82f, pants);
            Shapes.Prim(PrimitiveType.Capsule, "Torso", p, new Vector3(0, hip + .3f, 0), new Vector3(.4f, .31f, .25f), shirt);
            Shapes.Ball("Head", p, new Vector3(0, hip + .75f, .01f), Vector3.one * .25f, skin);
            var eye = Mats.Get("#1a1410", .3f);
            foreach (var ex in new[] { -.045f, .045f }) Shapes.Ball("Eye", p, new Vector3(ex, hip + .77f, .118f), Vector3.one * .03f, eye);
            Shapes.Box("Mouth", p, new Vector3(0, hip + .7f, .118f), new Vector3(.06f, .012f, .02f), eye);
            Shapes.Ball("Hair", p, new Vector3(0, hip + .8f, -.02f), new Vector3(.265f, .2f, .265f), hair);
            Shapes.Prim(PrimitiveType.Capsule, "ArmL", p, new Vector3(-.25f, hip + .32f, 0), new Vector3(.1f, .27f, .1f), shirt, new Vector3(0, 0, -7));
            if (glass)
            {
                // Forearm raised forward: the arm's lower end points along (0, -.5, .866) from the shoulder
                // Upper arm hangs close to the body, forearm bent up in front of the chest with the glass
                var shoulder = new Vector3(.25f, hip + .54f, 0); var down = new Vector3(0, -.97f, .24f); var elbow = shoulder + down * .26f; var fore = new Vector3(-.2f, .45f, .87f).normalized;
                Shapes.Prim(PrimitiveType.Capsule, "ArmR", p, shoulder + down * .13f, new Vector3(.1f, .15f, .1f), shirt, new Vector3(-14, 0, 0));
                var f = Shapes.Prim(PrimitiveType.Capsule, "ForearmR", p, elbow + fore * .11f, new Vector3(.085f, .13f, .085f), shirt);
                f.transform.localRotation = Quaternion.FromToRotation(Vector3.up, fore);
                Shapes.Ball("HandR", p, elbow + fore * .25f, Vector3.one * .095f, skin);
                Shapes.Cyl("Glass", p, elbow + fore * .27f + new Vector3(0, .06f, 0), .07f, .12f, Mats.Get("#8a6522", .8f));
            }
            else
            {
                Shapes.Prim(PrimitiveType.Capsule, "ArmR", p, new Vector3(.25f, hip + .32f, 0), new Vector3(.1f, .27f, .1f), shirt, new Vector3(0, 0, 7));
                Shapes.Ball("HandR", p, new Vector3(.285f, hip + .04f, 0), Vector3.one * .095f, skin);
            }
            Shapes.Ball("HandL", p, new Vector3(-.285f, hip + .04f, 0), Vector3.one * .095f, skin);
            BeerPongArt.NoShadows(p.gameObject);
            return p;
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
            float rw = .13f, rh = RailHeight + .01f, x = FeltHalfWidth + rw / 2;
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
            // Brass accents: studs along both side rails, a plate on the near rail, a trim line under the bed
            for (int i = 0; i < 7; i++) foreach (var sx in new[] { -1f, 1f })
                    Shapes.Ball("BrassStud", t, new Vector3(sx * (x - .035f), TableTop + rh - .01f, TableNear + .25f + i * (len - .5f) / 6), new Vector3(.03f, .012f, .03f), brass);
            Shapes.Box("BrassTrim", t, new Vector3(FeltHalfWidth + .152f, TableTop - .122f, mid), new Vector3(.006f, .014f, len + .3f), brass);
            Shapes.Box("BrassTrim", t, new Vector3(0, TableTop - .122f, TableNear - .152f), new Vector3(FeltHalfWidth * 2 + .3f, .014f, .006f), brass);
            // Ball tray as in the renderings: a shallow wooden tray with a brass lip, hung off the outside of the near
            // rail on Bootman's left (off the felt, clear of the throwing lane). See BallTray for the pick-up point.
            var rack = Shapes.Node("BallRack", t, new Vector3(TrayX, TableTop, TrayZ)).transform;
            const float wall = .015f, floorTop = -.03f, lipY = .03f;
            Shapes.Box("Tray", rack, new Vector3(0, floorTop - wall / 2, 0), new Vector3(TrayW, wall, TrayD), woodDark);
            foreach (var sz in new[] { -1f, 1f })
            {
                Shapes.Box("TraySide", rack, new Vector3(0, (floorTop - wall + lipY) / 2, sz * (TrayD - wall) / 2), new Vector3(TrayW, lipY - floorTop + wall, wall), woodEnd);
                Shapes.Box("TrayLip", rack, new Vector3(0, lipY + .004f, sz * (TrayD - wall) / 2), new Vector3(TrayW + .012f, .008f, wall + .01f), brass);
                Shapes.Box("TraySide", rack, new Vector3(sz * (TrayW - wall) / 2, (floorTop - wall + lipY) / 2, 0), new Vector3(wall, lipY - floorTop + wall, TrayD - wall * 2), wood);
                Shapes.Box("TrayLip", rack, new Vector3(sz * (TrayW - wall) / 2, lipY + .004f, 0), new Vector3(wall + .01f, .008f, TrayD + .012f), brass);
            }
            var ballMat = Mats.Get("#f6f3ea", .7f);
            for (int i = 0; i < 8; i++) Shapes.Ball("SpareBall", rack, new Vector3((i % 4 - 1.5f) * .088f, floorTop + BallR, (i / 4 == 0 ? -1 : 1) * .046f), Vector3.one * BallR * 2, ballMat);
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
                for (int i = 0; i <= 10; i++) { float a = i / 10f * Mathf.PI * 2; ring.Add(new Vector2(CupTopR + Mathf.Cos(a) * .007f, CupHeight - .004f + Mathf.Sin(a) * .007f)); ringN.Add(new Vector2(Mathf.Cos(a), Mathf.Sin(a))); }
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
