using System.Collections.Generic;
using UnityEngine;

namespace Bootman.Game
{
    /// <summary>
    /// Painted / dot-matrix lettering for world signs (fence distances, the scoreboard). A 5x7 bitmap font rendered to
    /// a small texture on an alpha-blended quad, so unlike TextMesh (whose built-in font shader ignores depth) the
    /// text is hidden by anything in front of it. Upper-case letters, digits and a little punctuation.
    /// </summary>
    public sealed class DotSign
    {
        static readonly Dictionary<char, byte[]> Glyphs = new Dictionary<char, byte[]>
        {
            ['A'] = new byte[] { 14, 17, 17, 31, 17, 17, 17 }, ['B'] = new byte[] { 30, 17, 17, 30, 17, 17, 30 }, ['C'] = new byte[] { 14, 17, 16, 16, 16, 17, 14 },
            ['D'] = new byte[] { 30, 17, 17, 17, 17, 17, 30 }, ['E'] = new byte[] { 31, 16, 16, 30, 16, 16, 31 }, ['F'] = new byte[] { 31, 16, 16, 30, 16, 16, 16 },
            ['G'] = new byte[] { 14, 17, 16, 23, 17, 17, 15 }, ['H'] = new byte[] { 17, 17, 17, 31, 17, 17, 17 }, ['I'] = new byte[] { 14, 4, 4, 4, 4, 4, 14 },
            ['J'] = new byte[] { 7, 2, 2, 2, 2, 18, 12 }, ['K'] = new byte[] { 17, 18, 20, 24, 20, 18, 17 }, ['L'] = new byte[] { 16, 16, 16, 16, 16, 16, 31 },
            ['M'] = new byte[] { 17, 27, 21, 21, 17, 17, 17 }, ['N'] = new byte[] { 17, 25, 21, 19, 17, 17, 17 }, ['O'] = new byte[] { 14, 17, 17, 17, 17, 17, 14 },
            ['P'] = new byte[] { 30, 17, 17, 30, 16, 16, 16 }, ['Q'] = new byte[] { 14, 17, 17, 17, 21, 18, 13 }, ['R'] = new byte[] { 30, 17, 17, 30, 20, 18, 17 },
            ['S'] = new byte[] { 15, 16, 16, 14, 1, 1, 30 }, ['T'] = new byte[] { 31, 4, 4, 4, 4, 4, 4 }, ['U'] = new byte[] { 17, 17, 17, 17, 17, 17, 14 },
            ['V'] = new byte[] { 17, 17, 17, 17, 17, 10, 4 }, ['W'] = new byte[] { 17, 17, 17, 21, 21, 27, 17 }, ['X'] = new byte[] { 17, 17, 10, 4, 10, 17, 17 },
            ['Y'] = new byte[] { 17, 17, 10, 4, 4, 4, 4 }, ['Z'] = new byte[] { 31, 1, 2, 4, 8, 16, 31 },
            ['0'] = new byte[] { 14, 17, 19, 21, 25, 17, 14 }, ['1'] = new byte[] { 4, 12, 4, 4, 4, 4, 14 }, ['2'] = new byte[] { 14, 17, 1, 2, 4, 8, 31 },
            ['3'] = new byte[] { 30, 1, 1, 14, 1, 1, 30 }, ['4'] = new byte[] { 2, 6, 10, 18, 31, 2, 2 }, ['5'] = new byte[] { 31, 16, 30, 1, 1, 17, 14 },
            ['6'] = new byte[] { 6, 8, 16, 30, 17, 17, 14 }, ['7'] = new byte[] { 31, 1, 2, 4, 8, 8, 8 }, ['8'] = new byte[] { 14, 17, 17, 14, 17, 17, 14 },
            ['9'] = new byte[] { 14, 17, 17, 15, 1, 2, 12 },
            ['!'] = new byte[] { 4, 4, 4, 4, 4, 0, 4 }, ['.'] = new byte[] { 0, 0, 0, 0, 0, 0, 4 }, [':'] = new byte[] { 0, 4, 0, 0, 4, 0, 0 }, ['-'] = new byte[] { 0, 0, 0, 31, 0, 0, 0 },
        };

        const int Dot = 6; // texture pixels per font dot
        readonly float _height, _maxWidth; readonly bool _matrix; readonly MeshRenderer _renderer; Texture2D _tex;
        public GameObject Go { get; }
        public string Text { get; private set; }

        /// <summary>Is the font dot (col,row) of this text lit? Used by tests and by the texture builder.</summary>
        public static bool Lit(string text, int col, int row)
        {
            int i = col / 6, c = col % 6;
            if (text == null || i < 0 || i >= text.Length || c == 5 || row < 0 || row > 6) return false;
            return Glyphs.TryGetValue(char.ToUpperInvariant(text[i]), out var g) && (g[row] & (16 >> c)) != 0;
        }

        /// <summary>height = letter height in metres; the sign shrinks to fit maxWidth. matrix = separate round-ish dots
        /// (scoreboard) instead of solid painted strokes. The quad faces -Z before yaw is applied.</summary>
        public DotSign(string name, Transform parent, Vector3 pos, string text, Color color, float height, float maxWidth = 0, float yaw = 0, bool matrix = false, int order = 1)
        {
            _height = height; _maxWidth = maxWidth; _matrix = matrix;
            Go = BeerPongArt.Billboard(name, parent, pos, Vector2.one, Texture2D.whiteTexture, color, order);
            Go.transform.localEulerAngles = new Vector3(0, yaw, 0);
            _renderer = Go.GetComponent<MeshRenderer>();
            Set(text);
        }

        public void Set(string text)
        {
            text = (text ?? "").ToUpperInvariant();
            if (text == Text) return;
            Text = text;
            int cols = Mathf.Max(1, text.Length * 6 - 1), w = cols * Dot, h = 7 * Dot;
            if (_tex != null) Object.Destroy(_tex);
            _tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "DotSign", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color[w * h];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            {
                bool on = Lit(text, x / Dot, 6 - y / Dot);
                if (on && _matrix) { int lx = x % Dot, ly = y % Dot; on = lx > 0 && ly > 0; }
                px[y * w + x] = new Color(1, 1, 1, on ? 1 : 0);
            }
            _tex.SetPixels(px); _tex.Apply(false, false);
            var m = _renderer.sharedMaterial;
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", _tex);
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", _tex);
            float height = _height, width = height * cols / 7f;
            if (_maxWidth > 0 && width > _maxWidth) { height *= _maxWidth / width; width = _maxWidth; }
            Go.transform.localScale = new Vector3(width, height, 1);
        }
    }
}
