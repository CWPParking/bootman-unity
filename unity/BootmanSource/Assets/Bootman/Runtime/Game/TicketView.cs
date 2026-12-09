using Bootman.Domain;
using Bootman.Game.Ui;
using UnityEngine;

namespace Bootman.Game
{
    /// <summary>
    /// A found scratch ticket lying in the lot. The ticket itself is small, so it hovers at knee height over a gold ring
    /// of dashes that pulses on the asphalt: the ring is what reads from the lot overview, and being dashes it does not
    /// hide bay paint. FIRST-PASS ART: primitives.
    /// </summary>
    public static class TicketView
    {
        public static GameObject Build(Transform parent, TicketDrop drop)
        {
            var root = Shapes.Node("ScratchTicket", parent, new Vector3(drop.X, 0, drop.Z));
            var tap = root.AddComponent<BoxCollider>(); tap.center = new Vector3(0, .7f, 0); tap.size = new Vector3(1.6f, 1.4f, 1.6f); // comfortable tap target
            root.AddComponent<TicketMarker>().DropId = drop.Id;

            var gold = Mats.Get(Hud.Gold, .6f, true); var glow = Mats.Get(new Color(1f, .86f, .35f), .2f, false, true);
            // The ticket: gold card, red header band, silver scratch panel, perforated stub
            var card = Shapes.Node("Card", root.transform, new Vector3(0, .75f, 0), new Vector3(-55, 0, 0)).transform;
            Shapes.Box("Paper", card, Vector3.zero, new Vector3(.78f, .44f, .03f), gold);
            Shapes.Box("Band", card, new Vector3(-.08f, .15f, -.018f), new Vector3(.58f, .09f, .01f), Mats.Get("#d8312b", .3f));
            Shapes.Box("Foil", card, new Vector3(-.08f, -.05f, -.018f), new Vector3(.5f, .22f, .01f), Mats.Get("#c9ced3", .8f, true));
            for (int i = 0; i < 5; i++) Shapes.Box("Perforation", card, new Vector3(.27f, -.16f + i * .08f, -.018f), new Vector3(.015f, .04f, .01f), Mats.Get("#12303d", .2f));
            Shapes.Box("Back", card, new Vector3(0, 0, .018f), new Vector3(.74f, .4f, .01f), Mats.Get("#fff8e6", .2f));

            // Ground ring of dashes and a small sparkle above the card
            var ring = Shapes.Node("Ring", root.transform, new Vector3(0, .02f, 0)).transform;
            const int dashes = 14; const float radius = .95f;
            for (int i = 0; i < dashes; i++)
            {
                float a = i * 360f / dashes, r = a * Mathf.Deg2Rad;
                Shapes.Box("Dash", ring, new Vector3(Mathf.Sin(r) * radius, 0, Mathf.Cos(r) * radius), new Vector3(.26f, .012f, .09f), glow, new Vector3(0, a + 90, 0));
            }
            var spark = Shapes.Ball("Sparkle", root.transform, new Vector3(0, 1.35f, 0), Vector3.one * .16f, glow).transform;

            var pulse = root.AddComponent<TicketPulse>(); pulse.Card = card; pulse.Ring = ring; pulse.Spark = spark; pulse.Phase = drop.Id * .37f;
            return root;
        }
    }

    /// <summary>Bobs and turns the ticket and breathes the ring. With reduced motion on, everything holds still at full size.</summary>
    public class TicketPulse : MonoBehaviour
    {
        public Transform Card, Ring, Spark; public float Phase;

        void Update()
        {
            if (Card == null || Ring == null) return;
            if (GameSettings.ReducedMotion)
            {
                Card.localPosition = new Vector3(0, .75f, 0); Card.localEulerAngles = new Vector3(-55, 0, 0);
                Ring.localScale = Vector3.one * 1.15f; if (Spark != null) Spark.localScale = Vector3.one * .16f;
                return;
            }
            float t = Time.unscaledTime + Phase;
            Card.localPosition = new Vector3(0, .75f + Mathf.Sin(t * 2.2f) * .08f, 0);
            Card.localEulerAngles = new Vector3(-55, Mathf.Sin(t * 1.3f) * 25f, 0);
            float k = .5f + .5f * Mathf.Sin(t * 3.2f);
            Ring.localScale = Vector3.one * Mathf.Lerp(.9f, 1.35f, k); Ring.localEulerAngles = new Vector3(0, t * 25f, 0);
            if (Spark != null) Spark.localScale = Vector3.one * Mathf.Lerp(.08f, .22f, 1 - k);
        }
    }
}
