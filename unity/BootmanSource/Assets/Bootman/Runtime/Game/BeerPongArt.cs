using System;
using System.Collections.Generic;
using UnityEngine;

namespace Bootman.Game
{
    /// <summary>
    /// Procedural surfaces for the Red Door Tavern: brick, wood grain and felt textures generated in code (no imported
    /// assets, so nothing depends on texture import settings), plus soft alpha "decals" (ball shadow, lamp and neon
    /// glow, landing ring, pull-back band, felt logo) drawn with the always-included Sprites/Default shader.
    /// Also the booth upholstery and the framed painting used as tavern dressing.
    /// TEMPORARY ART: stands in for authored tavern materials (see ASSET_REQUESTS.md).
    /// </summary>
    public static class BeerPongArt
    {
        static readonly Dictionary<string, Texture2D> Tex = new Dictionary<string, Texture2D>();
        static readonly Dictionary<string, Material> Mat = new Dictionary<string, Material>();
        static Shader _decal;

        // ---------------------------------------------------------------- noise helpers

        static float Hash(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + seed * 362437);
                h = (h ^ (h >> 13)) * 1274126177u; h ^= h >> 16;
                return (h & 0xffffff) / (float)0x1000000;
            }
        }

        /// <summary>Tileable value noise (period px, py cells).</summary>
        static float Noise(float x, float y, int px, int py, int seed)
        {
            int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y); float fx = x - x0, fy = y - y0;
            fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
            int W(int v, int p) => ((v % p) + p) % p;
            float a = Hash(W(x0, px), W(y0, py), seed), b = Hash(W(x0 + 1, px), W(y0, py), seed);
            float c = Hash(W(x0, px), W(y0 + 1, py), seed), d = Hash(W(x0 + 1, px), W(y0 + 1, py), seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        static Texture2D Make(string key, int w, int h, bool repeat, Func<int, int, Color> pixel)
        {
            if (Tex.TryGetValue(key, out var t) && t != null) return t;
            t = new Texture2D(w, h, TextureFormat.RGBA32, true) { name = "BeerPong_" + key, wrapMode = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            var px = new Color[w * h];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) px[y * w + x] = pixel(x, y);
            t.SetPixels(px); t.Apply(true, true);
            Tex[key] = t; return t;
        }

        // ---------------------------------------------------------------- textures

        /// <summary>Running-bond brick, 4 bricks by 8 courses per tile (one tile is about 1.0 m by 0.64 m).</summary>
        public static Texture2D Brick => Make("brick", 256, 256, true, (x, y) =>
        {
            const int bw = 64, bh = 32, mortar = 3;
            int row = y / bh, ox = (row % 2) * (bw / 2), col = ((x + ox) / bw) % 4, lx = (x + ox) % bw, ly = y % bh;
            float grain = Noise(x / 6f, y / 6f, 43, 43, 3) * .5f + Noise(x / 2f, y / 2f, 128, 128, 5) * .5f;
            if (lx < mortar || ly < mortar) { float m = .23f + grain * .06f; return new Color(m * 1.05f, m * .92f, m * .85f, 1); }
            float tone = Hash(col, row, 11), edge = Mathf.Clamp01(Mathf.Min(Mathf.Min(lx - mortar, bw - lx), Mathf.Min(ly - mortar, bh - ly)) / 5f);
            var c = Color.Lerp(new Color(.42f, .17f, .12f), new Color(.62f, .28f, .19f), tone);
            if (Hash(col, row, 23) > .86f) c = Color.Lerp(c, new Color(.30f, .16f, .13f), .7f); // the odd dark, over-fired brick
            c *= .82f + grain * .28f; c *= .8f + edge * .2f; c.a = 1; return c;
        });

        /// <summary>Wood grain running along V. Neutral mid-brown; tint it through the material colour.</summary>
        public static Texture2D Wood => Make("wood", 256, 256, true, (x, y) =>
        {
            float warp = Noise(x / 40f, y / 90f, 6, 3, 7) * 3.2f;
            float rings = Mathf.Sin((x / 256f * 14 + warp) * Mathf.PI * 2) * .5f + .5f;
            float fibre = Noise(x / 1.5f, y / 26f, 170, 10, 9);
            float v = .62f + rings * .2f + fibre * .22f;
            return new Color(v, v * .96f, v * .9f, 1);
        });

        /// <summary>Floor boards: grain plus dark seams every quarter tile across U and staggered butt joints.</summary>
        public static Texture2D Planks => Make("planks", 256, 256, true, (x, y) =>
        {
            int board = x / 64; float tone = .8f + Hash(board, 0, 31) * .3f;
            float fibre = Noise(x / 2f, y / 30f, 128, 9, 13), streak = Noise(x / 9f, y / 70f, 28, 4, 17);
            float v = (.55f + fibre * .25f + streak * .2f) * tone;
            int joint = (int)(Hash(board, 1, 37) * 256);
            if (x % 64 < 2 || Mathf.Abs(y - joint) < 1) v *= .35f;
            return new Color(v, v * .95f, v * .88f, 1);
        });

        /// <summary>Short-pile felt: fine speckle with slight large-scale wear. Tint through the material colour.</summary>
        public static Texture2D Felt => Make("felt", 256, 256, true, (x, y) =>
        {
            float fine = Hash(x, y, 41), mid = Noise(x / 3f, y / 3f, 85, 85, 43), wear = Noise(x / 48f, y / 48f, 5, 5, 47);
            float v = .78f + fine * .12f + mid * .1f + wear * .08f;
            return new Color(v, v, v, 1);
        });

        /// <summary>Woven rug: border bands and a diamond field.</summary>
        public static Texture2D Rug => Make("rug", 256, 256, false, (x, y) =>
        {
            float u = x / 255f, v = y / 255f, edge = Mathf.Min(Mathf.Min(u, 1 - u), Mathf.Min(v, 1 - v));
            Color red = new Color(.42f, .1f, .1f), gold = new Color(.72f, .55f, .28f), navy = new Color(.1f, .13f, .22f), c;
            if (edge < .03f) c = navy; else if (edge < .06f) c = gold; else if (edge < .12f) c = navy; else if (edge < .14f) c = gold;
            else
            {
                float du = Mathf.Abs(Mathf.Repeat(u * 8, 1) - .5f), dv = Mathf.Abs(Mathf.Repeat(v * 12, 1) - .5f), dia = du + dv;
                c = dia < .16f ? gold : dia < .3f ? navy : red;
                float cu = Mathf.Abs(u - .5f) * 2.2f, cv = Mathf.Abs(v - .5f) * 3f;
                if (cu + cv < .5f) c = cu + cv < .38f ? (cu + cv < .2f ? gold : navy) : gold;
            }
            c *= .85f + Hash(x, y, 53) * .25f; c.a = 1; return c;
        });

        /// <summary>Mown outfield grass: alternating light/dark bands along V with fine blade noise.</summary>
        public static Texture2D Grass => Make("grass", 256, 256, true, (x, y) =>
        {
            float band = (y / 64) % 2 == 0 ? 1f : .86f, blade = Hash(x, y, 61) * .16f + Noise(x / 5f, y / 5f, 51, 51, 63) * .14f;
            float v = (.74f + blade) * band;
            return new Color(v * .82f, v, v * .7f, 1);
        });

        /// <summary>Infield dirt / warning track.</summary>
        public static Texture2D Dirt => Make("dirt", 128, 128, true, (x, y) =>
        {
            float v = .78f + Hash(x, y, 67) * .12f + Noise(x / 7f, y / 7f, 18, 18, 69) * .14f;
            return new Color(v, v * .96f, v * .9f, 1);
        });

        /// <summary>Distant crowd in the bleachers: rows of small coloured specks.</summary>
        public static Texture2D Crowd => Make("crowd", 256, 128, true, (x, y) =>
        {
            int cx = x / 4, cy = y / 8; float pick = Hash(cx, cy, 71);
            Color c = pick < .25f ? new Color(.92f, .88f, .8f) : pick < .45f ? new Color(.25f, .42f, .68f) : pick < .62f ? new Color(.85f, .3f, .25f) : pick < .8f ? new Color(.95f, .8f, .35f) : new Color(.3f, .34f, .42f);
            bool head = y % 8 >= 4 && x % 4 < 3;
            var o = Color.Lerp(new Color(.2f, .24f, .3f), c, head ? 1 : .55f); o.a = 1; return o;
        });

        /// <summary>Dusk sky: warm horizon (V = 0) to deep blue (V = 1), opaque.</summary>
        public static Texture2D Sky => Make("sky", 4, 128, false, (x, y) =>
        {
            float v = y / 127f; var c = Color.Lerp(new Color(.86f, .54f, .38f), new Color(.09f, .18f, .34f), Mathf.Pow(v, .6f)); c.a = 1; return c;
        });

        /// <summary>Sunset sky for the ballpark: golden horizon (low V) through pink to soft blue, with streaky
        /// clouds lit from below. Meant for a very wide quad, so the cloud noise is stretched sideways.</summary>
        public static Texture2D Sunset => Make("sunset", 256, 256, false, (x, y) =>
        {
            float v = y / 255f;
            Color gold = new Color(1f, .8f, .5f), peach = new Color(.97f, .63f, .5f), mauve = new Color(.66f, .6f, .8f), blue = new Color(.4f, .5f, .76f);
            Color c = v < .16f ? gold : v < .32f ? Color.Lerp(gold, peach, (v - .16f) / .16f) : v < .6f ? Color.Lerp(peach, mauve, (v - .32f) / .28f) : Color.Lerp(mauve, blue, (v - .6f) / .4f);
            float n = Noise(x / 16f, y / 9f, 16, 29, 91) * .6f + Noise(x / 7f, y / 4f, 37, 64, 93) * .4f;
            float cloud = Mathf.SmoothStep(.44f, .6f, n) * Mathf.SmoothStep(.17f, .3f, v) * (1 - Mathf.SmoothStep(.9f, 1f, v));
            float under = Noise(x / 16f, (y - 5) / 9f, 16, 29, 91) * .6f + Noise(x / 7f, (y - 5) / 4f, 37, 64, 93) * .4f; // brighter where the cloud's underside faces the sun
            var cc = Color.Lerp(new Color(1f, .74f, .56f), new Color(.5f, .46f, .62f), Mathf.Clamp01((n - under) * 9f + .45f + v * .35f));
            c = Color.Lerp(c, cc, cloud * .85f); c.a = 1; return c;
        });

        /// <summary>Diamond-tufted upholstery (booth leather): pillowed diamonds with dark seams and a button at each
        /// crossing, two diamonds per tile each way. Tint through the material colour.</summary>
        public static Texture2D Tufted => Make("tufted", 128, 128, true, (x, y) =>
        {
            float u = x / 128f, v = y / 128f, a = Mathf.Repeat((u + v) * 2, 1), b = Mathf.Repeat((u - v) * 2, 1);
            float da = Mathf.Min(a, 1 - a), db = Mathf.Min(b, 1 - b), seam = Mathf.Min(da, db);
            float s = .58f + .42f * Mathf.SmoothStep(0, .3f, seam) + Hash(x, y, 97) * .05f;
            if (da * da + db * db < .006f) s = .34f; // button
            return new Color(s, s, s, 1);
        });

        /// <summary>Small sepia painting for a picture frame: a gabled brick building with a red door under a warm sky.</summary>
        public static Texture2D Painting => Make("painting", 128, 128, false, (x, y) =>
        {
            float u = x / 127f, v = y / 127f, au = Mathf.Abs(u - .5f);
            Color c = Color.Lerp(new Color(.78f, .62f, .42f), new Color(.5f, .4f, .32f), v); // sky, lighter at the horizon
            if (v < .2f) c = new Color(.26f, .19f, .13f); // street
            else if (au < .27f && v < .6f)
            {
                c = (y / 5) % 2 == 0 ? new Color(.44f, .27f, .19f) : new Color(.4f, .24f, .17f); // brick courses
                if (au < .05f && v < .4f) c = new Color(.62f, .13f, .11f); // the red door
                else if (au > .1f && au < .2f && ((v > .26f && v < .36f) || (v > .44f && v < .54f))) c = new Color(.9f, .74f, .45f); // lit windows
            }
            else if (v >= .6f && v < .8f && au < (.8f - v) / .2f * .31f) c = new Color(.25f, .17f, .13f); // gable roof
            float edge = Mathf.Min(Mathf.Min(u, 1 - u), Mathf.Min(v, 1 - v));
            c *= (.78f + Mathf.Clamp01(edge * 5) * .22f) * (.94f + Hash(x, y, 101) * .1f); c.a = 1; return c;
        });

        /// <summary>White radial falloff in alpha (blob shadow, glow).</summary>
        public static Texture2D SoftDisc => Make("disc", 64, 64, false, (x, y) =>
        {
            float d = new Vector2(x - 31.5f, y - 31.5f).magnitude / 31.5f, a = Mathf.Clamp01(1 - d);
            return new Color(1, 1, 1, a * a * (3 - 2 * a));
        });

        /// <summary>Solid ring with a soft outer halo (landing marker, launch ring).</summary>
        public static Texture2D Ring => Make("ring", 128, 128, false, (x, y) =>
        {
            float d = new Vector2(x - 63.5f, y - 63.5f).magnitude / 63.5f;
            float core = Mathf.Clamp01(1 - Mathf.Abs(d - .78f) / .07f), halo = Mathf.Clamp01(1 - Mathf.Abs(d - .78f) / .22f);
            return new Color(1, 1, 1, Mathf.Clamp01(core + halo * halo * .45f));
        });

        /// <summary>Dashed outline left on the felt where a cup has been cleared.</summary>
        public static Texture2D DashRing => Make("dash", 128, 128, false, (x, y) =>
        {
            var p = new Vector2(x - 63.5f, y - 63.5f); float d = p.magnitude / 63.5f, ang = Mathf.Atan2(p.y, p.x) / (Mathf.PI * 2) + .5f;
            float core = Mathf.Clamp01(1 - Mathf.Abs(d - .86f) / .06f);
            return new Color(1, 1, 1, Mathf.Repeat(ang * 14, 1) < .6f ? core : 0);
        });

        /// <summary>Pull-back band: fades toward the far (V = 1) end, with tick marks across it.</summary>
        public static Texture2D Band => Make("band", 32, 128, false, (x, y) =>
        {
            float u = Mathf.Abs(x - 15.5f) / 15.5f, v = y / 127f;
            float a = Mathf.Clamp01((1 - u) * 3f) * Mathf.Lerp(.75f, .12f, v);
            if (Mathf.Repeat(v * 8, 1) < .12f && u < .55f) a = Mathf.Min(1, a + .45f);
            return new Color(1, 1, 1, a);
        });

        // ---------------------------------------------------------------- materials

        /// <summary>Lit material with a tiled procedural texture. One material per (texture, tint, tiling).</summary>
        public static Material Textured(Texture2D tex, Color tint, Vector2 tiling, float smooth = .2f)
        {
            string key = tex.name + ColorUtility.ToHtmlStringRGB(tint) + tiling.x.ToString("0.00") + "x" + tiling.y.ToString("0.00") + smooth.ToString("0.00");
            if (Mat.TryGetValue(key, out var m) && m != null) return m;
            m = new Material(Mats.Get(tint, smooth)) { name = "BeerPong_" + key };
            if (m.HasProperty("_BaseMap")) { m.SetTexture("_BaseMap", tex); m.SetTextureScale("_BaseMap", tiling); }
            if (m.HasProperty("_MainTex")) { m.SetTexture("_MainTex", tex); m.SetTextureScale("_MainTex", tiling); }
            Mat[key] = m; return m;
        }

        static Shader DecalShader => _decal != null ? _decal : (_decal = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent") ?? Shader.Find("UI/Default"));

        /// <summary>Unlit alpha-blended material (own instance, so its colour can be animated).</summary>
        public static Material DecalMaterial(Texture tex, Color tint)
        {
            var m = new Material(DecalShader) { name = "BeerPong_Decal" };
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            if (m.HasProperty("_Color")) m.SetColor("_Color", tint);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", tint);
            m.renderQueue = 3000;
            return m;
        }

        /// <summary>Flat alpha-blended quad lying on the XZ plane (facing up), size in metres. Its long side (V) runs along +Z.</summary>
        public static GameObject FlatDecal(string name, Transform parent, Vector3 pos, Vector2 size, Texture tex, Color tint, int order = 0)
        {
            var go = Quad(name, parent, pos, new Vector3(90, 0, 0), size, tex, tint, order);
            return go;
        }

        /// <summary>Upright alpha-blended quad facing -Z (toward the thrower's end of the room).</summary>
        public static GameObject Billboard(string name, Transform parent, Vector3 pos, Vector2 size, Texture tex, Color tint, int order = 0)
            => Quad(name, parent, pos, Vector3.zero, size, tex, tint, order);

        static GameObject Quad(string name, Transform parent, Vector3 pos, Vector3 euler, Vector2 size, Texture tex, Color tint, int order)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad); go.name = name;
            UnityEngine.Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false); go.transform.localPosition = pos; go.transform.localEulerAngles = euler; go.transform.localScale = new Vector3(size.x, size.y, 1);
            var r = go.GetComponent<MeshRenderer>(); r.sharedMaterial = DecalMaterial(tex, tint);
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false; r.sortingOrder = order;
            return go;
        }

        public static void SetTint(GameObject decal, Color c)
        {
            var m = decal.GetComponent<MeshRenderer>().sharedMaterial;
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        }

        public static void NoShadows(GameObject go)
        {
            foreach (var r in go.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
    }
}
