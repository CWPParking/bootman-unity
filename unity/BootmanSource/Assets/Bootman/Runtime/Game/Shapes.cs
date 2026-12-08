using System.Collections.Generic;
using Bootman.Domain;
using UnityEngine;

namespace Bootman.Game
{
    /// <summary>Material cache. Uses URP Lit when the project runs URP, otherwise the built-in Standard shader.
    /// TEMPORARY ART: every mesh built from these helpers is a labelled placeholder (see ASSET_REQUESTS.md).</summary>
    public static class Mats
    {
        static readonly Dictionary<string, Material> Cache = new Dictionary<string, Material>();
        static Shader _lit, _unlit;

        static Shader Lit => _lit != null ? _lit : (_lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
        static Shader Unlit => _unlit != null ? _unlit : (_unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color"));

        public static Color Hex(int rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);
        public static Color Hex(string html) { ColorUtility.TryParseHtmlString(html, out var c); return c; }

        public static Material Get(Color c, float smooth = .25f, bool metallic = false, bool unlit = false)
        {
            var key = ColorUtility.ToHtmlStringRGBA(c) + smooth.ToString("0.00") + metallic + unlit;
            if (Cache.TryGetValue(key, out var m) && m != null) return m;
            m = new Material(unlit ? Unlit : Lit) { name = "Bootman_" + key, color = c };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smooth);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic ? .8f : 0f);
            Cache[key] = m; return m;
        }

        public static Material Get(string html, float smooth = .25f, bool metallic = false) => Get(Hex(html), smooth, metallic);
    }

    public static class Shapes
    {
        public static GameObject Node(string name, Transform parent, Vector3 pos, Vector3 euler = default)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false); go.transform.localPosition = pos; go.transform.localEulerAngles = euler;
            return go;
        }

        public static GameObject Prim(PrimitiveType t, string name, Transform parent, Vector3 pos, Vector3 scale, Material m, Vector3 euler = default, bool keepCollider = false)
        {
            var go = GameObject.CreatePrimitive(t); go.name = name;
            if (!keepCollider) Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos; go.transform.localEulerAngles = euler; go.transform.localScale = scale;
            var r = go.GetComponent<Renderer>(); r.sharedMaterial = m;
            return go;
        }

        public static GameObject Box(string n, Transform p, Vector3 pos, Vector3 size, Material m, Vector3 euler = default) => Prim(PrimitiveType.Cube, n, p, pos, size, m, euler);
        public static GameObject Ball(string n, Transform p, Vector3 pos, Vector3 size, Material m) => Prim(PrimitiveType.Sphere, n, p, pos, size, m);
        /// <summary>Cylinder with its axis along local Y; diameter d, length len.</summary>
        public static GameObject Cyl(string n, Transform p, Vector3 pos, float d, float len, Material m, Vector3 euler = default) => Prim(PrimitiveType.Cylinder, n, p, pos, new Vector3(d, len / 2, d), m, euler);

        static Font _font;
        public static Font Font
        {
            get
            {
                if (_font != null) return _font;
                _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                if (_font == null) _font = Resources.GetBuiltinResource<Font>("Arial.ttf");
                return _font;
            }
        }

        /// <summary>Text painted flat on the ground (or upright when flat=false).</summary>
        public static GameObject Text(string n, Transform p, Vector3 pos, string text, Color c, float size, float yaw = 0, bool flat = true)
        {
            var go = Node(n, p, pos, flat ? new Vector3(90, yaw, 0) : new Vector3(0, yaw, 0));
            var tm = go.AddComponent<TextMesh>();
            tm.text = text; tm.font = Font; tm.fontSize = 64; tm.characterSize = size / 10f; tm.anchor = TextAnchor.MiddleCenter; tm.alignment = TextAlignment.Center; tm.color = c; tm.fontStyle = FontStyle.Bold;
            go.GetComponent<MeshRenderer>().sharedMaterial = Font.material;
            return go;
        }

        public static Vector3 V(P2 p, float y = 0) => new Vector3(p.X, y, p.Z);
    }
}
