using Bootman.Domain;
using Bootman.Game.Art;
using UnityEngine;

namespace Bootman.Game
{
    /// <summary>
    /// Wheel clamp ("boot") after Chris's product reference: yellow base bar with end blocks on the ground outside the
    /// tyre, two curved yellow arms either side of the tyre ending in black rubber tips, keyed lock on the base.
    /// FIRST-PASS GENERATED ART (procedural mesh from Art/ClampModel, not an artist model).
    /// Local frame: +X points away from the tyre (outward), +Z along the car's forward direction, origin on the ground
    /// at the tyre's outer face under the axle.
    /// </summary>
    public static class ClampView
    {
        public static GameObject Build(Transform parent, float wheelRadius = .33f)
        {
            var root = new GameObject("WheelClamp");
            root.transform.SetParent(parent, false);
            float r = Mathf.Round(wheelRadius * 100) / 100f;
            ArtMeshes.Spawn(root.transform, "clamp:" + r.ToString("0.00"), () => ClampModel.Build(r), k => ArtMaterials.For(k));
            return root;
        }
    }

    /// <summary>Parked car: smooth generated body with glass, lamps and alloy wheels (Art/CarModel, FIRST-PASS GENERATED ART)
    /// in clean glossy paint, with clamp anchors on both driver-side wheels.</summary>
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
            _body = Shapes.Node("Body", transform, Vector3.zero).transform;
            string type = Type;
            ArtMeshes.Spawn(_body, $"car:{type}:{L:0.00}:{W:0.00}:{H:0.00}:{d.Wheelbase:0.00}:{r:0.00}",
                () => CarModel.Build(type, L, W, H, d.Wheelbase, r), k => ArtMaterials.For(k, paint));
            // Clamp anchors sit on the ground at the outer face of each driver-side tyre; local +X points outward.
            foreach (var front in new[] { true, false })
            {
                var anchor = Shapes.Node(front ? "FrontClampAnchor" : "RearClampAnchor", transform,
                    new Vector3(-(W / 2 + CarModel.TyreProud), 0, (front ? 1 : -1) * d.Wheelbase / 2), new Vector3(0, 180, 0)).transform;
                if (front) FrontClampAnchor = anchor; else RearClampAnchor = anchor;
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

        /// <summary>Parks the hatchback at a lot's van spot (Bootman drives it between lots).</summary>
        public void PlaceAt(LotGeometry g)
        {
            transform.localPosition = new Vector3(g.VanX, 0, g.VanZ);
            transform.localEulerAngles = new Vector3(0, g.VanHeading, 0);
        }

        public static WorkVanView Build(Transform parent)
        {
            var go = new GameObject("BootmanHatchback");
            go.transform.SetParent(parent, false);
            var view = go.AddComponent<WorkVanView>();
            view.PlaceAt(LotGeometry.Front);
            var car = VehicleView.Build(go.transform, new Vehicle { Serial = 0, CaseId = "paid", ColorIndex = 4, Type = "hatch" }, "van");
            Destroy(car.GetComponent<BoxCollider>());
            var d = car.Dims;
            // Open hatch lid and logo decal
            Shapes.Box("OpenHatch", go.transform, new Vector3(0, d.Height + .35f, -d.Length / 2 - .25f), new Vector3(d.Width * .86f, .06f, 1.0f), ArtMaterials.CarPaint(Mats.Hex(VehicleLooks.ColorHex[4])), new Vector3(-55, 0, 0));
            Shapes.Cyl("DoorLogo", go.transform, new Vector3(-d.Width / 2 - .01f, .85f, 0), .55f, .02f, Mats.Get("#2f8f5b", .5f), new Vector3(0, 0, 90));
            Shapes.Text("DoorLogoText", go.transform, new Vector3(-d.Width / 2 - .03f, .85f, 0), "C", Color.white, .5f, -90, false);
            // Boot rack on a tray at the open tailgate: 2 rows x 4 clamps, visible from behind and from above
            float trayZ = -d.Length / 2 - .2f;
            Shapes.Box("BootTray", go.transform, new Vector3(0, .52f, trayZ), new Vector3(d.Width * .84f, .05f, .56f), ArtMaterials.For(CarModel.Black));
            var rack = Shapes.Node("TrunkRack", go.transform, new Vector3(0, .55f, trayZ - .05f)).transform;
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
