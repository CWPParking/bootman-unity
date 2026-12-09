using System.Collections.Generic;
using UnityEngine;

namespace Bootman.Game.LotArt
{
    /// <summary>Spawns a LotPlan's primitives under a parent. One child node per group (Ground, Markings, Building...).</summary>
    public static class LotSceneView
    {
        public static bool Has(string area) => LotPlans.For(area) != null;

        public static Transform Build(Transform parent, string area)
        {
            var plan = LotPlans.For(area);
            if (plan == null) return null;
            var root = Shapes.Node(char.ToUpperInvariant(area[0]) + area.Substring(1) + "Lot", parent, Vector3.zero).transform;
            var groups = new Dictionary<string, Transform>();
            foreach (var p in LotSceneBuilder.Build(plan).Items)
            {
                if (!groups.TryGetValue(p.Group, out var g)) groups[p.Group] = g = Shapes.Node(p.Group, root, Vector3.zero).transform;
                var pos = new Vector3(p.X, p.Y, p.Z); var euler = new Vector3(p.Rx, p.Ry, 0);
                switch (p.Kind)
                {
                    case PrimKind.Box: Shapes.Box(p.Name, g, pos, new Vector3(p.Sx, p.Sy, p.Sz), Mats.Get(p.Color, p.Smooth, p.Metallic), euler); break;
                    case PrimKind.Cyl: Shapes.Cyl(p.Name, g, pos, p.Sx, p.Sy, Mats.Get(p.Color, p.Smooth, p.Metallic), euler); break;
                    case PrimKind.Ball: Shapes.Ball(p.Name, g, pos, new Vector3(p.Sx, p.Sy, p.Sz), Mats.Get(p.Color, p.Smooth)); break;
                    case PrimKind.Text: 
                    {
                        var t = Shapes.Text(p.Name, g, pos, p.Text, Mats.Hex(p.Color), p.TextSize, p.Ry, p.Flat);
                        if (!p.Flat && p.Rx != 0) t.transform.localEulerAngles = new Vector3(p.Rx, p.Ry, 0); // leaning sign
                        break;
                    }
                }
            }
            return root;
        }
    }
}
