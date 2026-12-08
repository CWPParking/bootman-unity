using Bootman.Domain;
using UnityEngine;

namespace Bootman.Game
{
    /// <summary>
    /// Wheel clamp ("boot") following the reference product: yellow steel U-arm with black rubber tips that grips the
    /// tyre face, a yellow base bar on the ground and a keyed lock on the base. TEMPORARY ART (primitive placeholder).
    /// Local frame: +X points away from the tyre (outward), +Z along the car's forward direction, origin on the ground at the tyre centre line.
    /// </summary>
    public static class ClampView
    {
        public static GameObject Build(Transform parent, float wheelRadius = .33f)
        {
            var root = new GameObject("WheelClamp");
            root.transform.SetParent(parent, false);
            var yellow = Mats.Get("#f3c21b", .45f, false); var black = Mats.Get("#151515", .2f); var steel = Mats.Get("#b9bcc0", .7f, true);
            var t = root.transform; float h = wheelRadius;
            // Base bar on the ground, outside the tyre, running along the car
            Shapes.Box("BaseBar", t, new Vector3(.22f, .06f, 0), new Vector3(.16f, .12f, .72f), yellow);
            Shapes.Box("BaseFoot", t, new Vector3(.08f, .03f, .32f), new Vector3(.34f, .06f, .14f), yellow);
            // Keyed lock housing on the base
            Shapes.Cyl("Lock", t, new Vector3(.31f, .1f, -.18f), .12f, .08f, steel, new Vector3(0, 0, 90));
            Shapes.Cyl("Keyhole", t, new Vector3(.36f, .1f, -.18f), .04f, .02f, black, new Vector3(0, 0, 90));
            // Upright post rising to hub height
            Shapes.Box("Post", t, new Vector3(.22f, h * .55f + .06f, .26f), new Vector3(.12f, h * 1.1f, .12f), yellow);
            // U-arm over the tyre face: two prongs reaching in toward the tyre plus a connecting arc piece
            Shapes.Box("ArmTop", t, new Vector3(.08f, h * 1.25f, .26f), new Vector3(.34f, .09f, .1f), yellow);
            Shapes.Box("ArmFront", t, new Vector3(.08f, h * .9f, .32f), new Vector3(.3f, .08f, .08f), yellow, new Vector3(0, 0, -25));
            Shapes.Box("ArmSweep", t, new Vector3(.22f, h * 1.1f, .05f), new Vector3(.1f, .1f, .5f), yellow, new Vector3(35, 0, 0));
            // Black rubber tips pressing on the tyre
            Shapes.Box("TipUpper", t, new Vector3(-.1f, h * 1.25f, .26f), new Vector3(.1f, .14f, .16f), black);
            Shapes.Box("TipLower", t, new Vector3(-.08f, h * .82f, .34f), new Vector3(.1f, .12f, .14f), black);
            Shapes.Box("TipRear", t, new Vector3(-.06f, .12f, -.3f), new Vector3(.12f, .14f, .14f), black);
            return root;
        }
    }

    /// <summary>Placeholder car: body, cabin, glass, lights and four wheels with driver-side clamp anchors.</summary>
    public class VehicleView : MonoBehaviour
    {
        public int Serial; public string SlotId; public string Type; public CarDims Dims;
        public Transform FrontClampAnchor, RearClampAnchor;
        GameObject _frontClamp, _rearClamp;
        Transform _body;

        public static VehicleView Build(Transform parent, Vehicle v, string slotId)
        {
            var go = new GameObject($"Vehicle_{v.Serial}_{v.Type}");
            go.transform.SetParent(parent, false);
            var view = go.AddComponent<VehicleView>();
            view.Serial = v.Serial; view.SlotId = slotId; view.Type = v.Type; view.Dims = VehicleDims.For(v.Type);
            view.Construct(Mats.Hex(VehicleLooks.ColorHex[v.ColorIndex % VehicleLooks.ColorHex.Length]));
            return view;
        }

        void Construct(Color paint)
        {
            var d = Dims; float L = d.Length, W = d.Width, H = d.Height, r = d.WheelRadius;
            var bodyM = Mats.Get(paint, .7f); var glass = Mats.Get("#1c2733", .9f); var tyre = Mats.Get("#1a1a1a", .1f); var rim = Mats.Get("#c7c9cc", .6f, true);
            _body = Shapes.Node("Body", transform, Vector3.zero).transform;
            float sill = r * .9f, lower = H * .48f;
            Shapes.Box("Lower", _body, new Vector3(0, sill + lower / 2, 0), new Vector3(W, lower, L), bodyM);
            bool pickup = Type == "pickup";
            float cabinL = pickup ? L * .38f : Type == "hatch" ? L * .55f : Type == "suv" ? L * .62f : L * .48f;
            float cabinZ = pickup ? L * .08f : Type == "hatch" || Type == "suv" ? -L * .08f : -L * .04f;
            float cabinH = H - sill - lower;
            Shapes.Box("Cabin", _body, new Vector3(0, sill + lower + cabinH / 2, cabinZ), new Vector3(W * .86f, cabinH, cabinL), bodyM);
            Shapes.Box("Glass", _body, new Vector3(0, sill + lower + cabinH * .48f, cabinZ), new Vector3(W * .88f, cabinH * .7f, cabinL * .92f), glass);
            if (pickup) Shapes.Box("BedFloor", _body, new Vector3(0, sill + lower + .02f, -L * .27f), new Vector3(W * .9f, .05f, L * .4f), Mats.Get("#222222", .2f));
            var light = Mats.Get(new Color(1f, .95f, .8f), .9f); var tail = Mats.Get("#b01818", .6f);
            Shapes.Box("HeadL", _body, new Vector3(-W * .33f, sill + lower * .7f, L / 2), new Vector3(.32f, .12f, .04f), light);
            Shapes.Box("HeadR", _body, new Vector3(W * .33f, sill + lower * .7f, L / 2), new Vector3(.32f, .12f, .04f), light);
            Shapes.Box("TailL", _body, new Vector3(-W * .36f, sill + lower * .7f, -L / 2), new Vector3(.3f, .12f, .04f), tail);
            Shapes.Box("TailR", _body, new Vector3(W * .36f, sill + lower * .7f, -L / 2), new Vector3(.3f, .12f, .04f), tail);
            Shapes.Box("Plate", _body, new Vector3(0, sill + lower * .45f, -L / 2 - .01f), new Vector3(.5f, .14f, .02f), Mats.Get("#f4f1e6", .3f));
            Shapes.Box("MirrorDriver", _body, new Vector3(-W / 2 - .08f, sill + lower + .1f, cabinZ + cabinL / 2 - .1f), new Vector3(.14f, .1f, .16f), bodyM);
            foreach (var front in new[] { true, false })
                foreach (var side in new[] { -1, 1 })
                {
                    var z = (front ? 1 : -1) * d.Wheelbase / 2; var x = side * (W / 2 - .12f);
                    var wheel = Shapes.Node(front ? "WheelFront" : "WheelRear", transform, new Vector3(x, r, z)).transform;
                    Shapes.Cyl("Tyre", wheel, Vector3.zero, r * 2, .24f, tyre, new Vector3(0, 0, 90));
                    Shapes.Cyl("Rim", wheel, new Vector3(side * .125f, 0, 0), r * 1.2f, .02f, rim, new Vector3(0, 0, 90));
                    if (side < 0)
                    {
                        var anchor = Shapes.Node(front ? "FrontClampAnchor" : "RearClampAnchor", transform, new Vector3(x - .12f, 0, z)).transform;
                        anchor.localEulerAngles = new Vector3(0, 180, 0); // local +X points outward (driver side)
                        if (front) FrontClampAnchor = anchor; else RearClampAnchor = anchor;
                    }
                }
            var col = gameObject.AddComponent<BoxCollider>();
            col.center = new Vector3(0, H / 2, 0); col.size = new Vector3(W + .3f, H, L + .2f);
        }

        public void SetClamps(bool front, bool rear)
        {
            if (front && _frontClamp == null) _frontClamp = ClampView.Build(FrontClampAnchor, Dims.WheelRadius);
            if (!front && _frontClamp != null) { Destroy(_frontClamp); _frontClamp = null; }
            if (rear && _rearClamp == null) _rearClamp = ClampView.Build(RearClampAnchor, Dims.WheelRadius);
            if (!rear && _rearClamp != null) { Destroy(_rearClamp); _rearClamp = null; }
        }

        public void Place(P2 p, float headingDeg) { transform.localPosition = Shapes.V(p); transform.localEulerAngles = new Vector3(0, headingDeg, 0); }
    }

    /// <summary>Bootman's work hatchback with the trunk open and a rack showing ready boots (max eight).</summary>
    public class WorkVanView : MonoBehaviour
    {
        readonly GameObject[] _rack = new GameObject[Rules.Capacity];

        public static WorkVanView Build(Transform parent)
        {
            var go = new GameObject("BootmanHatchback");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(FrontLot.VanX, 0, FrontLot.VanZ);
            go.transform.localEulerAngles = new Vector3(0, FrontLot.VanHeading, 0);
            var view = go.AddComponent<WorkVanView>();
            var car = VehicleView.Build(go.transform, new Vehicle { Serial = 0, CaseId = "paid", ColorIndex = 4, Type = "hatch" }, "van");
            Destroy(car.GetComponent<BoxCollider>());
            var d = car.Dims;
            // Open hatch lid and logo decal
            Shapes.Box("OpenHatch", go.transform, new Vector3(0, d.Height + .35f, -d.Length / 2 - .25f), new Vector3(d.Width * .86f, .06f, 1.0f), Mats.Get(Mats.Hex(VehicleLooks.ColorHex[4]), .7f), new Vector3(-55, 0, 0));
            Shapes.Cyl("DoorLogo", go.transform, new Vector3(-d.Width / 2 - .01f, .85f, 0), .55f, .02f, Mats.Get("#2f8f5b", .5f), new Vector3(0, 0, 90));
            Shapes.Text("DoorLogoText", go.transform, new Vector3(-d.Width / 2 - .03f, .85f, 0), "C", Color.white, .5f, -90, false);
            // Trunk rack: 2 rows x 4 clamps, visible from behind
            var rack = Shapes.Node("TrunkRack", go.transform, new Vector3(0, .62f, -d.Length / 2 + .35f)).transform;
            for (int i = 0; i < Rules.Capacity; i++)
            {
                var slot = Shapes.Node("RackSlot" + i, rack, new Vector3(-.6f + (i % 4) * .4f, (i / 4) * .38f, 0), new Vector3(0, 90, 0)).transform;
                slot.localScale = Vector3.one * .62f;
                view._rack[i] = ClampView.Build(slot, .3f);
            }
            return view;
        }

        public void ShowReady(int count) { for (int i = 0; i < _rack.Length; i++) _rack[i].SetActive(i < count); }
    }
}
