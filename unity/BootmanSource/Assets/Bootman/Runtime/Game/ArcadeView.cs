using Bootman.Domain;
using UnityEngine;

namespace Bootman.Game
{
    /// <summary>
    /// The three small town sets for the arcade games, built from primitives and the procedural BeerPongArt textures
    /// (temporary art): the playground with its eight hiding spots, the dog park with Buddy and the green catch lane,
    /// and the Ballpark BBQ contest table. Everything is laid out in local metres with the player looking down +Z.
    /// </summary>
    public static class ArcadeView
    {
        public const float FetchRange = 4f, BuddyZ = 7f;

        /// <summary>Hiding spots, left to right in two rows (far row first). Index = ArcadeQuest spot number.</summary>
        public static readonly Vector3[] SpotPos =
        {
            new Vector3(-5f, 0, 7f), new Vector3(-1.8f, 0, 8.5f), new Vector3(1.8f, 0, 8.5f), new Vector3(5f, 0, 7f),
            new Vector3(-5.5f, 0, 3.2f), new Vector3(-2f, 0, 4.2f), new Vector3(2f, 0, 4.2f), new Vector3(5.5f, 0, 3.2f),
        };
        public static readonly string[] SpotName = { "Slide", "Swings", "Playhouse", "Big tree", "Bush", "Sandbox", "Tunnel", "Bench" };

        public sealed class Built
        {
            // hide
            public GameObject[] Rings, Kids; public TextMesh[] Labels;
            // fetch
            public Transform Buddy, BuddyHead, Tail; public Transform[] Legs; public Transform Ball; public GameObject Zone, BallShadow;
            // hotdog
            public Transform HotDog; public GameObject[] Plates; public TextMesh Tally;
        }

        /// <summary>Buddy's sideways position for a meter value (0..1). The catch lane is the middle FetchWindow.</summary>
        public static float MeterX(double meter) => ((float)meter - .5f) * 2f * FetchRange;

        public static Built Build(Transform root, string id)
        {
            var b = new Built();
            Backdrop(root, id);
            if (id == "hide") Playground(root, b);
            else if (id == "fetch") DogPark(root, b);
            else Bbq(root, b);
            return b;
        }

        static void Backdrop(Transform root, string id)
        {
            var sky = BeerPongArt.Billboard("Sky", root, new Vector3(0, 28, 60), new Vector2(260, 90), BeerPongArt.Sky, Color.white, -5);
            BeerPongArt.NoShadows(sky);
            bool grass = id != "hotdog";
            var ground = grass ? BeerPongArt.Textured(BeerPongArt.Grass, Mats.Hex("#6fae52"), new Vector2(18, 18), .05f)
                               : BeerPongArt.Textured(BeerPongArt.Planks, Mats.Hex("#b08a5e"), new Vector2(10, 10), .15f);
            Shapes.Box("Ground", root, new Vector3(0, -.05f, 14), new Vector3(90, .1f, 70), ground);
            // A low hedge / fence line and a few trees close the horizon so the sky billboard has an edge to sit behind.
            var hedge = Mats.Get("#3f7d3c", .05f);
            Shapes.Box("Hedge", root, new Vector3(0, .6f, 15), new Vector3(60, 1.2f, 1.2f), hedge);
            var trunk = Mats.Get("#6a4a2c", .1f); var leaf = Mats.Get("#3c8a45", .05f); var leaf2 = Mats.Get("#4f9d4d", .05f);
            for (int i = 0; i < 9; i++)
            {
                float x = -24 + i * 6 + (i % 2) * 1.3f, z = 17.5f + (i % 3) * 1.4f, h = 3.2f + (i % 4) * .6f;
                Shapes.Cyl("Trunk", root, new Vector3(x, h / 2, z), .45f, h, trunk);
                Shapes.Ball("Crown", root, new Vector3(x, h + 1.1f, z), new Vector3(4.2f, 3.6f, 4.2f), i % 2 == 0 ? leaf : leaf2);
            }
        }

        // ------------------------------------------------------------------ hide and seek

        static void Playground(Transform root, Built b)
        {
            var red = Mats.Get("#d8473a", .45f); var blue = Mats.Get("#2f73c9", .45f); var yellow = Mats.Get("#f2c53d", .45f);
            var steel = Mats.Get("#9aa4ad", .6f, true); var wood = BeerPongArt.Textured(BeerPongArt.Wood, Mats.Hex("#c99a62"), Vector2.one, .2f);
            var sand = Mats.Get("#e6d3a1", .05f); var leaf = Mats.Get("#3c8a45", .05f); var trunk = Mats.Get("#6a4a2c", .1f);
            Shapes.Box("PlayPad", root, new Vector3(0, .01f, 5.8f), new Vector3(15, .02f, 9.5f), BeerPongArt.Textured(BeerPongArt.Dirt, Mats.Hex("#c9a877"), new Vector2(6, 4), .05f));

            // 0 slide
            var p = Shapes.Node("Slide", root, SpotPos[0] + new Vector3(0, 0, .9f)).transform;
            Shapes.Box("Tower", p, new Vector3(-.7f, .9f, 0), new Vector3(.9f, 1.8f, .9f), blue);
            Shapes.Box("Chute", p, new Vector3(.55f, .85f, 0), new Vector3(2.3f, .08f, .7f), yellow, new Vector3(0, 0, -36));
            Shapes.Box("Roof", p, new Vector3(-.7f, 2.05f, 0), new Vector3(1.1f, .12f, 1.1f), red);
            // 1 swings
            p = Shapes.Node("Swings", root, SpotPos[1] + new Vector3(0, 0, .9f)).transform;
            Shapes.Cyl("Bar", p, new Vector3(0, 2.2f, 0), .1f, 2.8f, steel, new Vector3(0, 0, 90));
            foreach (float x in new[] { -1.4f, 1.4f }) { Shapes.Cyl("LegA", p, new Vector3(x, 1.1f, .35f), .09f, 2.3f, steel, new Vector3(18, 0, 0)); Shapes.Cyl("LegB", p, new Vector3(x, 1.1f, -.35f), .09f, 2.3f, steel, new Vector3(-18, 0, 0)); }
            foreach (float x in new[] { -.55f, .55f }) { Shapes.Cyl("Chain", p, new Vector3(x, 1.35f, 0), .03f, 1.7f, steel); Shapes.Box("Seat", p, new Vector3(x, .5f, 0), new Vector3(.5f, .05f, .22f), red); }
            // 2 playhouse
            p = Shapes.Node("Playhouse", root, SpotPos[2] + new Vector3(0, 0, .9f)).transform;
            Shapes.Box("Walls", p, new Vector3(0, .75f, 0), new Vector3(1.6f, 1.5f, 1.3f), wood);
            Shapes.Box("RoofL", p, new Vector3(-.45f, 1.75f, 0), new Vector3(1.2f, .1f, 1.5f), red, new Vector3(0, 0, 32));
            Shapes.Box("RoofR", p, new Vector3(.45f, 1.75f, 0), new Vector3(1.2f, .1f, 1.5f), red, new Vector3(0, 0, -32));
            Shapes.Box("Door", p, new Vector3(0, .5f, -.66f), new Vector3(.5f, 1f, .03f), blue);
            // 3 big tree
            p = Shapes.Node("BigTree", root, SpotPos[3] + new Vector3(0, 0, .9f)).transform;
            Shapes.Cyl("Trunk", p, new Vector3(0, 1.3f, 0), .7f, 2.6f, trunk);
            Shapes.Ball("Crown", p, new Vector3(0, 3.3f, 0), new Vector3(3.4f, 2.8f, 3.4f), leaf);
            // 4 bush
            p = Shapes.Node("Bush", root, SpotPos[4] + new Vector3(0, 0, .8f)).transform;
            Shapes.Ball("A", p, new Vector3(-.4f, .5f, 0), new Vector3(1.3f, 1.1f, 1.1f), leaf);
            Shapes.Ball("B", p, new Vector3(.45f, .6f, .1f), new Vector3(1.4f, 1.3f, 1.2f), Mats.Get("#4f9d4d", .05f));
            // 5 sandbox
            p = Shapes.Node("Sandbox", root, SpotPos[5] + new Vector3(0, 0, .9f)).transform;
            Shapes.Box("Sand", p, new Vector3(0, .12f, 0), new Vector3(1.9f, .2f, 1.5f), sand);
            Shapes.Box("EdgeF", p, new Vector3(0, .16f, -.8f), new Vector3(2.1f, .3f, .12f), wood); Shapes.Box("EdgeB", p, new Vector3(0, .16f, .8f), new Vector3(2.1f, .3f, .12f), wood);
            Shapes.Box("EdgeL", p, new Vector3(-1f, .16f, 0), new Vector3(.12f, .3f, 1.6f), wood); Shapes.Box("EdgeR", p, new Vector3(1f, .16f, 0), new Vector3(.12f, .3f, 1.6f), wood);
            Shapes.Cyl("Bucket", p, new Vector3(.5f, .38f, .2f), .3f, .32f, red);
            // 6 tunnel
            p = Shapes.Node("Tunnel", root, SpotPos[6] + new Vector3(0, 0, .9f)).transform;
            Shapes.Cyl("Tube", p, new Vector3(0, .55f, 0), 1.1f, 2f, yellow, new Vector3(0, 0, 90));
            Shapes.Cyl("MouthL", p, new Vector3(-1.01f, .55f, 0), .85f, .02f, Mats.Get("#2a2620", .05f), new Vector3(0, 0, 90));
            Shapes.Cyl("MouthR", p, new Vector3(1.01f, .55f, 0), .85f, .02f, Mats.Get("#2a2620", .05f), new Vector3(0, 0, 90));
            // 7 bench
            p = Shapes.Node("Bench", root, SpotPos[7] + new Vector3(0, 0, .8f)).transform;
            Shapes.Box("Seat", p, new Vector3(0, .45f, 0), new Vector3(1.8f, .08f, .5f), wood); Shapes.Box("Back", p, new Vector3(0, .85f, .24f), new Vector3(1.8f, .5f, .08f), wood);
            foreach (float x in new[] { -.75f, .75f }) Shapes.Box("Leg", p, new Vector3(x, .22f, 0), new Vector3(.08f, .45f, .45f), steel);

            b.Rings = new GameObject[ArcadeQuest.Spots]; b.Kids = new GameObject[ArcadeQuest.Spots]; b.Labels = new TextMesh[ArcadeQuest.Spots];
            string[] shirts = { "#e8593f", "#3f8fe8", "#f2b632", "#7ac74f", "#b06fd8", "#ef7fb0", "#39b8b0", "#f08a3c" };
            for (int i = 0; i < ArcadeQuest.Spots; i++)
            {
                var at = SpotPos[i];
                b.Rings[i] = BeerPongArt.FlatDecal("SpotRing" + i, root, at + new Vector3(0, .04f, -.5f), Vector2.one * 1.7f, BeerPongArt.DashRing, new Color(1f, .86f, .4f, .95f), 2);
                b.Labels[i] = Shapes.Text("SpotLabel" + i, root, at + new Vector3(0, .05f, -.5f), (i + 1).ToString(), Mats.Hex("#fff3cf"), 5.5f).GetComponent<TextMesh>();
                var kid = Shapes.Node("Kid" + i, root, at + new Vector3(0, 0, -.5f));
                Shapes.Prim(PrimitiveType.Capsule, "Body", kid.transform, new Vector3(0, .42f, 0), new Vector3(.36f, .3f, .3f), Mats.Get(shirts[i], .2f));
                Shapes.Box("Legs", kid.transform, new Vector3(0, .12f, 0), new Vector3(.28f, .26f, .2f), Mats.Get("#3d4a66", .2f));
                Shapes.Ball("Head", kid.transform, new Vector3(0, .86f, 0), Vector3.one * .3f, Mats.Get(i % 2 == 0 ? "#e9b98c" : "#a9744c", .3f));
                Shapes.Ball("Hair", kid.transform, new Vector3(0, .95f, .03f), new Vector3(.31f, .2f, .31f), Mats.Get(i % 3 == 0 ? "#3a2a1c" : i % 3 == 1 ? "#d9a441" : "#7b3f22", .2f));
                foreach (float x in new[] { -.26f, .26f }) Shapes.Cyl("Arm", kid.transform, new Vector3(x, .7f, 0), .08f, .4f, Mats.Get(shirts[i], .2f), new Vector3(0, 0, x < 0 ? -28 : 28));
                kid.SetActive(false); b.Kids[i] = kid;
            }
        }

        // ------------------------------------------------------------------ fetch

        static void DogPark(Transform root, Built b)
        {
            // The green catch lane is exactly the meter's green zone: Buddy catches while he is inside it.
            float half = (float)ArcadeQuest.FetchWindow * 2f * FetchRange;
            b.Zone = BeerPongArt.FlatDecal("CatchLane", root, new Vector3(0, .03f, BuddyZ), new Vector2(half * 2, 3.2f), BeerPongArt.Band, new Color(.55f, 1f, .5f, .5f), 1);
            foreach (float x in new[] { -half, half }) Shapes.Box("LanePost", root, new Vector3(x, .45f, BuddyZ + 1.7f), new Vector3(.12f, .9f, .12f), Mats.Get("#f4f1e6", .3f));
            var rail = Mats.Get("#f4f1e6", .3f);
            Shapes.Box("Rail", root, new Vector3(0, .8f, 11.5f), new Vector3(26, .1f, .1f), rail); Shapes.Box("Rail2", root, new Vector3(0, .4f, 11.5f), new Vector3(26, .1f, .1f), rail);
            for (int i = 0; i < 14; i++) Shapes.Box("Post", root, new Vector3(-13 + i * 2, .5f, 11.5f), new Vector3(.12f, 1f, .12f), rail);

            var fur = Mats.Get("#d9a04a", .15f); var dark = Mats.Get("#8a5a22", .15f);
            b.Buddy = Shapes.Node("Buddy", root, new Vector3(0, 0, BuddyZ)).transform;
            Shapes.Box("Body", b.Buddy, new Vector3(0, .46f, 0), new Vector3(.3f, .32f, .8f), fur);
            b.BuddyHead = Shapes.Node("Head", b.Buddy, new Vector3(0, .72f, .46f)).transform;
            Shapes.Box("Skull", b.BuddyHead, Vector3.zero, new Vector3(.28f, .27f, .3f), fur);
            Shapes.Box("Snout", b.BuddyHead, new Vector3(0, -.05f, .22f), new Vector3(.16f, .13f, .18f), Mats.Get("#efd3a0", .15f));
            Shapes.Ball("Nose", b.BuddyHead, new Vector3(0, -.01f, .32f), Vector3.one * .07f, Mats.Get("#22201e", .5f));
            foreach (float x in new[] { -.13f, .13f }) Shapes.Box("Ear", b.BuddyHead, new Vector3(x, .08f, -.06f), new Vector3(.07f, .2f, .14f), dark, new Vector3(0, 0, x < 0 ? 14 : -14));
            Shapes.Box("Collar", b.Buddy, new Vector3(0, .58f, .34f), new Vector3(.31f, .06f, .08f), Mats.Get("#d8473a", .4f));
            b.Tail = Shapes.Node("TailPivot", b.Buddy, new Vector3(0, .58f, -.4f)).transform;
            Shapes.Box("Tail", b.Tail, new Vector3(0, .14f, -.04f), new Vector3(.07f, .3f, .07f), fur);
            b.Legs = new Transform[4];
            for (int i = 0; i < 4; i++)
            {
                var hip = Shapes.Node("Hip" + i, b.Buddy, new Vector3(i % 2 == 0 ? -.11f : .11f, .32f, i < 2 ? .3f : -.3f)).transform;
                Shapes.Box("Leg", hip, new Vector3(0, -.16f, 0), new Vector3(.09f, .32f, .1f), fur);
                b.Legs[i] = hip;
            }
            b.Ball = Shapes.Ball("TennisBall", root, Vector3.zero, Vector3.one * .16f, Mats.Get("#d7f23a", .3f)).transform;
            b.BallShadow = BeerPongArt.FlatDecal("BallShadow", root, Vector3.zero, Vector2.one * .4f, BeerPongArt.SoftDisc, new Color(0, .08f, .02f, .5f), 2);
        }

        // ------------------------------------------------------------------ hot dog showdown

        public const float TableTop = .84f;

        static void Bbq(Transform root, Built b)
        {
            var cloth = Mats.Get("#c8392f", .2f); var white = Mats.Get("#f6f2e8", .4f); var steel = Mats.Get("#59616a", .6f, true);
            Shapes.Box("Table", root, new Vector3(0, TableTop - .04f, 0), new Vector3(2.6f, .08f, .95f), cloth);
            Shapes.Box("Skirt", root, new Vector3(0, TableTop - .34f, -.47f), new Vector3(2.6f, .6f, .02f), white);
            for (int i = 0; i < 6; i++) Shapes.Box("Stripe", root, new Vector3(-1.08f + i * .43f, TableTop - .34f, -.485f), new Vector3(.2f, .6f, .01f), cloth);
            foreach (float x in new[] { -1.2f, 1.2f }) foreach (float z in new[] { -.4f, .4f }) Shapes.Box("Leg", root, new Vector3(x, (TableTop - .08f) / 2, z), new Vector3(.07f, TableTop - .08f, .07f), steel);
            Shapes.Cyl("Plate", root, new Vector3(0, TableTop + .012f, -.12f), .5f, .024f, white);

            // The hot dog shrinks from its right end as it is eaten: the pivot sits at the left end.
            b.HotDog = Shapes.Node("HotDog", root, new Vector3(-.2f, TableTop + .075f, -.12f)).transform;
            Shapes.Cyl("Bun", b.HotDog, new Vector3(.2f, 0, 0), .12f, .36f, Mats.Get("#e0a95a", .2f), new Vector3(0, 0, 90));
            Shapes.Cyl("Sausage", b.HotDog, new Vector3(.2f, .035f, 0), .075f, .4f, Mats.Get("#b5442e", .45f), new Vector3(0, 0, 90));
            Shapes.Cyl("Mustard", b.HotDog, new Vector3(.2f, .072f, 0), .02f, .34f, Mats.Get("#f2c53d", .4f), new Vector3(0, 0, 90));

            b.Plates = new GameObject[21];
            for (int i = 0; i < b.Plates.Length; i++)
            {
                b.Plates[i] = Shapes.Cyl("EmptyPlate" + i, root, new Vector3(.62f + (i / 7) * .3f, TableTop + .012f + (i % 7) * .026f, .1f - (i / 7) * .06f), .27f, .022f, white);
                b.Plates[i].SetActive(false);
            }
            Shapes.Cyl("Cup", root, new Vector3(-.85f, TableTop + .09f, .05f), .1f, .18f, Mats.Get("#2f73c9", .4f));
            Shapes.Cyl("Ketchup", root, new Vector3(-.62f, TableTop + .09f, .12f), .06f, .18f, cloth);

            // Stall behind the contestant: brick back wall, striped awning, grill and the sign.
            Shapes.Box("BackWall", root, new Vector3(0, 1.7f, 3.4f), new Vector3(9, 3.4f, .3f), BeerPongArt.Textured(BeerPongArt.Brick, Mats.Hex("#a8553d"), new Vector2(5, 2), .1f));
            Shapes.Box("SignBoard", root, new Vector3(0, 2.75f, 3.2f), new Vector3(5.4f, .95f, .08f), Mats.Get("#1d2a30", .3f));
            Shapes.Text("Sign", root, new Vector3(0, 2.88f, 3.14f), "BALLPARK BBQ", Mats.Hex("#f6cd5a"), 4.4f, 0, false);
            b.Tally = Shapes.Text("Tally", root, new Vector3(0, 2.5f, 3.14f), "GRILL MASTER'S RECORD: 5", Mats.Hex("#f7f1e1"), 1.9f, 0, false).GetComponent<TextMesh>();
            for (int i = 0; i < 9; i++) Shapes.Box("Awning", root, new Vector3(-4 + i, 3.45f, 2.7f), new Vector3(1f, .08f, 1.6f), i % 2 == 0 ? cloth : white, new Vector3(-14, 0, 0));
            Shapes.Box("Grill", root, new Vector3(2.7f, .55f, 2.4f), new Vector3(1.3f, 1.1f, .8f), Mats.Get("#22262a", .5f, true));
            Shapes.Box("GrillLid", root, new Vector3(2.7f, 1.3f, 2.7f), new Vector3(1.3f, .7f, .08f), Mats.Get("#2c3136", .5f, true), new Vector3(-20, 0, 0));
            string[] flags = { "#f2c53d", "#2f73c9", "#d8473a", "#f6f2e8" };
            for (int i = 0; i < 14; i++) Shapes.Box("Flag", root, new Vector3(-3.9f + i * .6f, 3.1f - Mathf.Sin(i / 13f * Mathf.PI) * .25f, 2.2f), new Vector3(.3f, .34f, .02f), Mats.Get(flags[i % 4], .3f), new Vector3(0, 0, 45));
        }
    }
}
