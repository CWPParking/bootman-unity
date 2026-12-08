using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Bootman.Game.Art
{
    /// <summary>Turns the engine-free MeshParts into shared Unity meshes and spawns them with materials.</summary>
    public static class ArtMeshes
    {
        sealed class Entry { public string Name, Material; public Mesh Mesh; }
        static readonly Dictionary<string, List<Entry>> Cache = new Dictionary<string, List<Entry>>();

        /// <summary>Spawns one renderer per part under parent. Meshes are built once per key and shared.</summary>
        public static void Spawn(Transform parent, string key, Func<List<MeshPart>> build, Func<string, Material> material)
        {
            if (!Cache.TryGetValue(key, out var entries) || entries.Count == 0 || entries[0].Mesh == null)
            {
                entries = new List<Entry>();
                foreach (var p in build()) entries.Add(new Entry { Name = p.Name, Material = p.Material, Mesh = ToMesh(p, key) });
                Cache[key] = entries;
            }
            foreach (var e in entries)
            {
                var go = new GameObject(e.Name); go.transform.SetParent(parent, false);
                go.AddComponent<MeshFilter>().sharedMesh = e.Mesh;
                go.AddComponent<MeshRenderer>().sharedMaterial = material(e.Material);
            }
        }

        static Mesh ToMesh(MeshPart p, string key)
        {
            var v = new List<Vector3>(p.Verts.Count); var n = new List<Vector3>(p.Verts.Count);
            for (int i = 0; i < p.Verts.Count; i++) { v.Add(new Vector3(p.Verts[i].X, p.Verts[i].Y, p.Verts[i].Z)); n.Add(new Vector3(p.Normals[i].X, p.Normals[i].Y, p.Normals[i].Z)); }
            var m = new Mesh { name = key + "/" + p.Name };
            m.SetVertices(v); m.SetNormals(n); m.SetTriangles(p.Tris, 0); m.RecalculateBounds();
            return m;
        }
    }

    /// <summary>
    /// Materials for the generated art, plus the sky reflection that makes glossy paint read as glossy. The patrol
    /// camera clears to a flat colour and the project has no skybox, so without this a clean black car renders as a
    /// flat black shape. A small generated cubemap (sky, tree line, sun, asphalt) is fed to one scene-wide
    /// reflection probe. FIRST-PASS look: tune in the Editor once screenshots are available.
    /// </summary>
    public static class ArtMaterials
    {
        static readonly Dictionary<string, Material> Cache = new Dictionary<string, Material>();
        static Shader _lit, _coat; static bool _coatSearched;
        static GameObject _probe;

        static Shader Lit => _lit != null ? _lit : (_lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
        static Shader Coat
        {
            get
            {
                if (!_coatSearched) { _coatSearched = true; _coat = Shader.Find("Universal Render Pipeline/Complex Lit"); }
                return _coat != null ? _coat : Lit;
            }
        }

        static Material Make(Shader shader, string name, Color c, float smooth, float metallic)
        {
            var m = new Material(shader) { name = "BootmanArt_" + name, color = c };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smooth);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            return m;
        }

        static void Emit(Material m, Color c)
        {
            if (!m.HasProperty("_EmissionColor")) return;
            m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", c); m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }

        /// <summary>Clean, glossy clear-coated car paint in any colour (the black sedan is 0x07080a).</summary>
        public static Material CarPaint(Color c)
        {
            EnsureEnvironment();
            string key = "paint" + ColorUtility.ToHtmlStringRGB(c);
            if (Cache.TryGetValue(key, out var m) && m != null) return m;
            m = Make(Coat, key, c, .86f, .3f);
            if (m.HasProperty("_ClearCoatMask"))
            {
                m.EnableKeyword("_CLEARCOAT"); if (m.HasProperty("_ClearCoat")) m.SetFloat("_ClearCoat", 1);
                m.SetFloat("_ClearCoatMask", 1); m.SetFloat("_ClearCoatSmoothness", .96f);
            }
            Cache[key] = m; return m;
        }

        /// <summary>Material for a model part key (CarModel / ClampModel material names).</summary>
        public static Material For(string part, Color? paint = null)
        {
            if (part == CarModel.Paint) return CarPaint(paint ?? new Color(.03f, .03f, .04f));
            if (Cache.TryGetValue(part, out var m) && m != null) return m;
            EnsureEnvironment();
            switch (part)
            {
                case CarModel.Glass: m = Make(Lit, part, new Color(.035f, .05f, .065f), .95f, .35f); break;
                case CarModel.Tyre: m = Make(Lit, part, new Color(.06f, .06f, .065f), .2f, 0); break;
                case CarModel.Alloy: m = Make(Lit, part, new Color(.78f, .79f, .81f), .78f, 1); break;
                case CarModel.WheelDark: m = Make(Lit, part, new Color(.09f, .09f, .1f), .4f, .3f); break;
                case CarModel.Chrome: m = Make(Lit, part, new Color(.9f, .9f, .92f), .94f, 1); break;
                case CarModel.Head: m = Make(Lit, part, new Color(.96f, .95f, .9f), .9f, 0); Emit(m, new Color(.45f, .42f, .34f)); break;
                case CarModel.Tail: m = Make(Lit, part, new Color(.62f, .04f, .04f), .85f, 0); Emit(m, new Color(.22f, 0, 0)); break;
                case CarModel.Plate: m = Make(Lit, part, new Color(.95f, .94f, .89f), .35f, 0); break;
                case ClampModel.Yellow: m = Make(Lit, part, new Color(.96f, .72f, .06f), .62f, .1f); break;   // powder-coated safety yellow
                case ClampModel.Rubber: m = Make(Lit, part, new Color(.05f, .05f, .05f), .3f, 0); break;
                case ClampModel.Steel: m = Make(Lit, part, new Color(.74f, .75f, .77f), .8f, 1); break;
                default: m = Make(Lit, part, new Color(.04f, .04f, .045f), .45f, 0); break;                    // black trim
            }
            Cache[part] = m; return m;
        }

        /// <summary>Creates the scene-wide sky reflection once (and again if the scene was reloaded).</summary>
        public static void EnsureEnvironment()
        {
            if (_probe != null) return;
            _probe = new GameObject("BootmanSkyReflection");
            try
            {
                var probe = _probe.AddComponent<ReflectionProbe>();
                probe.mode = ReflectionProbeMode.Custom; probe.customBakedTexture = BuildSky(64);
                probe.size = new Vector3(2000, 1000, 2000); probe.importance = 0; probe.intensity = 1; probe.boxProjection = false;
            }
            catch (Exception e) { Debug.LogWarning("[Bootman] Sky reflection unavailable: " + e.Message); }
        }

        /// <summary>Sky colour seen in direction d (unit): asphalt below, a leafy tree line at the horizon, blue above, warm sun.</summary>
        public static void Sky(float dx, float dy, float dz, out float r, out float g, out float b)
        {
            double az = Math.Atan2(dz, dx);
            double trees = .10 + .05 * Math.Sin(az * 7) + .035 * Math.Sin(az * 19 + 1.3) + .02 * Math.Sin(az * 41 + .4);
            if (dy < -.02) { r = .16f; g = .16f; b = .17f; }
            else if (dy < trees) { float k = (float)(.75 + .25 * Math.Sin(az * 53 + dy * 90)); r = .09f * k; g = .17f * k; b = .06f * k; }
            else
            {
                float t = Math.Min(1, (dy - .08f) / .92f);
                r = 1.25f - .85f * t; g = 1.32f - .62f * t; b = 1.45f - .25f * t;
            }
            // Sun (matches the scene's directional light, Euler(48,-35,0))
            float sd = dx * .384f + dy * .743f + dz * -.548f;
            if (sd > 0) { float s = (float)Math.Pow(sd, 220) * 14 + (float)Math.Pow(sd, 12) * .5f; r += s; g += s * .93f; b += s * .8f; }
        }

        static Cubemap BuildSky(int size)
        {
            var fmt = SystemInfo.SupportsTextureFormat(TextureFormat.RGBAHalf) ? TextureFormat.RGBAHalf : TextureFormat.RGBA32;
            var cube = new Cubemap(size, fmt, true) { name = "BootmanSky", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
            var px = new Color[size * size];
            for (int face = 0; face < 6; face++)
            {
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        float u = (x + .5f) / size * 2 - 1, v = (y + .5f) / size * 2 - 1; Vector3 d;
                        switch (face)
                        {
                            case 0: d = new Vector3(1, -v, -u); break;
                            case 1: d = new Vector3(-1, -v, u); break;
                            case 2: d = new Vector3(u, 1, v); break;
                            case 3: d = new Vector3(u, -1, -v); break;
                            case 4: d = new Vector3(u, -v, 1); break;
                            default: d = new Vector3(-u, -v, -1); break;
                        }
                        d.Normalize(); Sky(d.x, d.y, d.z, out float r, out float g, out float b);
                        if (fmt == TextureFormat.RGBA32) { r = Mathf.Min(r, 1); g = Mathf.Min(g, 1); b = Mathf.Min(b, 1); }
                        px[y * size + x] = new Color(r, g, b, 1);
                    }
                cube.SetPixels(px, (CubemapFace)face);
            }
            cube.Apply(true);
            return cube;
        }
    }
}
