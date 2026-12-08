using System;
using System.Collections.Generic;

namespace Bootman.Game.Art
{
    /// <summary>Engine-free vector so the model generators can be built, measured and rendered outside Unity.
    /// Unity conventions: left-handed, Y up, +Z forward, clockwise front faces.</summary>
    public struct V3
    {
        public float X, Y, Z;
        public V3(float x, float y, float z) { X = x; Y = y; Z = z; }
        public static V3 operator +(V3 a, V3 b) => new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V3 operator -(V3 a, V3 b) => new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static V3 operator *(V3 a, float k) => new V3(a.X * k, a.Y * k, a.Z * k);
        public static float Dot(V3 a, V3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static V3 Cross(V3 a, V3 b) => new V3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public float Length => (float)Math.Sqrt(X * X + Y * Y + Z * Z);
        public V3 Normalized { get { var l = Length; return l < 1e-9f ? new V3(0, 1, 0) : this * (1 / l); } }
        public static V3 Lerp(V3 a, V3 b, float t) => a + (b - a) * t;
    }

    /// <summary>One renderable piece: welded vertices with smoothed normals, one material key.</summary>
    public sealed class MeshPart
    {
        public string Name, Material;
        public readonly List<V3> Verts = new List<V3>(), Normals = new List<V3>();
        public readonly List<int> Tris = new List<int>();
        public V3 Min, Max;
        public int TriangleCount => Tris.Count / 3;
    }

    /// <summary>Triangle-soup builder. Closed primitives orient themselves (outward faces) by signed volume, so a
    /// mirrored or reversed primitive can never end up inside out. Finish() welds and smooths by angle.</summary>
    public sealed class MeshBuilder
    {
        readonly List<V3> _soup = new List<V3>();
        /// <summary>Optional transform applied to every emitted point (used to mirror wheels, place parts).</summary>
        public Func<V3, V3> Transform;

        V3 X(V3 p) => Transform != null ? Transform(p) : p;

        static float SignedVolume(List<V3> t)
        {
            double v = 0;
            for (int i = 0; i < t.Count; i += 3) v += V3.Dot(t[i], V3.Cross(t[i + 1], t[i + 2]));
            return (float)(v / 6);
        }

        void EmitClosed(List<V3> tris)
        {
            // With Unity's clockwise front faces, (b-a)x(c-a) points out of the surface; a closed, outward-facing
            // primitive then has positive signed volume.
            bool flip = SignedVolume(tris) < 0;
            for (int i = 0; i < tris.Count; i += 3)
            {
                _soup.Add(tris[i]); _soup.Add(flip ? tris[i + 2] : tris[i + 1]); _soup.Add(flip ? tris[i + 1] : tris[i + 2]);
            }
        }

        /// <summary>Single flat quad facing the given direction.</summary>
        public void Quad(V3 a, V3 b, V3 c, V3 d, V3 facing)
        {
            a = X(a); b = X(b); c = X(c); d = X(d);
            bool flip = V3.Dot(V3.Cross(b - a, c - a), facing) < 0;
            if (flip) { var t = b; b = d; d = t; }
            _soup.Add(a); _soup.Add(b); _soup.Add(c); _soup.Add(a); _soup.Add(c); _soup.Add(d);
        }

        /// <summary>Skin over a list of rings (all with the same point count), with flat end caps.</summary>
        public void Loft(IList<V3[]> rings, bool loop = false)
        {
            var t = new List<V3>(); int k = rings[0].Length;
            if (loop) { var all = new List<V3[]>(rings) { rings[0] }; rings = all; } // ring-shaped solid: last ring joins the first, no caps
            for (int i = 0; i + 1 < rings.Count; i++)
                for (int j = 0; j < k; j++)
                {
                    V3 a = X(rings[i][j]), b = X(rings[i][(j + 1) % k]), c = X(rings[i + 1][(j + 1) % k]), d = X(rings[i + 1][j]);
                    t.Add(a); t.Add(b); t.Add(c); t.Add(a); t.Add(c); t.Add(d);
                }
            if (!loop) { Cap(t, rings[0], true); Cap(t, rings[rings.Count - 1], false); }
            EmitClosed(t);
        }

        void Cap(List<V3> t, V3[] ring, bool start)
        {
            var c = new V3(); foreach (var p in ring) c += p; c = X(c * (1f / ring.Length));
            for (int j = 0; j < ring.Length; j++)
            {
                V3 a = X(ring[j]), b = X(ring[(j + 1) % ring.Length]);
                if (start) { t.Add(c); t.Add(b); t.Add(a); } else { t.Add(c); t.Add(a); t.Add(b); }
            }
        }

        /// <summary>Box with half extents along three (orthogonal) axes.</summary>
        public void Box(V3 c, V3 ax, V3 ay, V3 az)
        {
            Loft(new[] { new[] { c - ax - ay - az, c + ax - ay - az, c + ax + ay - az, c - ax + ay - az }, new[] { c - ax - ay + az, c + ax - ay + az, c + ax + ay + az, c - ax + ay + az } });
        }
        public void Box(V3 c, float sx, float sy, float sz) => Box(c, new V3(sx / 2, 0, 0), new V3(0, sy / 2, 0), new V3(0, 0, sz / 2));

        /// <summary>Sweeps a closed 2D profile along a path. scale[i] tapers the profile at path point i.</summary>
        public void Sweep(IList<V3> path, IList<float[]> profile, IList<float> scale = null, V3? upHint = null)
        {
            var up = upHint ?? new V3(0, 1, 0); var rings = new List<V3[]>();
            for (int i = 0; i < path.Count; i++)
            {
                var tan = (path[Math.Min(i + 1, path.Count - 1)] - path[Math.Max(i - 1, 0)]).Normalized;
                var side = V3.Cross(up, tan); if (side.Length < 1e-4f) side = V3.Cross(new V3(1, 0, 0), tan);
                side = side.Normalized; var top = V3.Cross(tan, side).Normalized;
                float s = scale != null ? scale[i] : 1; var ring = new V3[profile.Count];
                for (int j = 0; j < profile.Count; j++) ring[j] = path[i] + side * (profile[j][0] * s) + top * (profile[j][1] * s);
                rings.Add(ring);
            }
            Loft(rings);
        }

        /// <summary>Straight bar with a rounded-rectangle section between two points.</summary>
        public void Bar(V3 a, V3 b, float width, float height, float bevel, V3? upHint = null) => Sweep(new[] { a, b }, Profiles.RoundRect(width, height, bevel), null, upHint);

        /// <summary>Flat panel of the given thickness lying on a surface: corners a-b-c-d, lifted along the normal.</summary>
        public void Panel(V3 a, V3 b, V3 c, V3 d, V3 normal, float lift, float thickness)
        {
            V3 lo = normal.Normalized * lift, hi = normal.Normalized * (lift + thickness);
            Loft(new[] { new[] { a + lo, b + lo, c + lo, d + lo }, new[] { a + hi, b + hi, c + hi, d + hi } });
        }

        /// <summary>Solid of revolution about the X axis through centre c. Profile points are (axial offset, radius);
        /// closedProfile joins the last profile point back to the first (a ring such as a tyre) instead of capping.</summary>
        public void LatheX(V3 c, IList<float[]> profile, int segments = 24, bool closedProfile = false)
        {
            var rings = new List<V3[]>();
            foreach (var p in profile)
            {
                var ring = new V3[segments];
                for (int j = 0; j < segments; j++) { double a = j * 2 * Math.PI / segments; ring[j] = c + new V3(p[0], p[1] * (float)Math.Cos(a), p[1] * (float)Math.Sin(a)); }
                rings.Add(ring);
            }
            Loft(rings, closedProfile);
        }

        public MeshPart Finish(string name, string material, float smoothAngleDeg = 50)
        {
            var part = new MeshPart { Name = name, Material = material };
            int n = _soup.Count / 3; var fn = new V3[n];
            var corners = new Dictionary<long, List<int>>();
            for (int f = 0; f < n; f++)
            {
                fn[f] = V3.Cross(_soup[f * 3 + 1] - _soup[f * 3], _soup[f * 3 + 2] - _soup[f * 3]); // length = 2 x area
                for (int k = 0; k < 3; k++)
                {
                    long key = Key(_soup[f * 3 + k]);
                    if (!corners.TryGetValue(key, out var list)) corners[key] = list = new List<int>();
                    list.Add(f);
                }
            }
            float cos = (float)Math.Cos(smoothAngleDeg * Math.PI / 180);
            var weld = new Dictionary<(long, long), int>();
            part.Min = new V3(float.MaxValue, float.MaxValue, float.MaxValue); part.Max = new V3(float.MinValue, float.MinValue, float.MinValue);
            for (int f = 0; f < n; f++)
            {
                if (fn[f].Length < 1e-10f) continue; // degenerate (collapsed cap)
                var nf = fn[f].Normalized;
                for (int k = 0; k < 3; k++)
                {
                    var p = _soup[f * 3 + k]; var sum = new V3();
                    foreach (int g in corners[Key(p)]) if (fn[g].Length > 1e-10f && V3.Dot(fn[g].Normalized, nf) >= cos) sum += fn[g];
                    var nrm = sum.Normalized; var wk = (Key(p), Key(nrm * 100));
                    if (!weld.TryGetValue(wk, out int idx))
                    {
                        idx = part.Verts.Count; weld[wk] = idx; part.Verts.Add(p); part.Normals.Add(nrm);
                        part.Min = new V3(Math.Min(part.Min.X, p.X), Math.Min(part.Min.Y, p.Y), Math.Min(part.Min.Z, p.Z));
                        part.Max = new V3(Math.Max(part.Max.X, p.X), Math.Max(part.Max.Y, p.Y), Math.Max(part.Max.Z, p.Z));
                    }
                    part.Tris.Add(idx);
                }
            }
            _soup.Clear();
            return part;
        }

        static long Key(V3 p)
        {
            long q(float v) => (long)Math.Round(v * 5000) + 1000000; // 0.2 mm grid
            return q(p.X) * 4000000000000L + q(p.Y) * 2000000L + q(p.Z);
        }
    }

    public static class Profiles
    {
        public static List<float[]> RoundRect(float w, float h, float bevel, int steps = 3)
        {
            var pts = new List<float[]>(); float hw = w / 2, hh = h / 2; bevel = Math.Min(bevel, Math.Min(hw, hh));
            for (int c = 0; c < 4; c++)
            {
                float cx = (c == 0 || c == 3 ? 1 : -1) * (hw - bevel), cy = (c < 2 ? 1 : -1) * (hh - bevel);
                for (int s = 0; s <= steps; s++)
                {
                    double a = (c + s / (double)steps) * Math.PI / 2;
                    pts.Add(new[] { cx + bevel * (float)Math.Cos(a), cy + bevel * (float)Math.Sin(a) });
                }
            }
            return pts;
        }

        public static List<float[]> Ellipse(float w, float h, int n = 12)
        {
            var pts = new List<float[]>();
            for (int i = 0; i < n; i++) { double a = i * 2 * Math.PI / n; pts.Add(new[] { w / 2 * (float)Math.Cos(a), h / 2 * (float)Math.Sin(a) }); }
            return pts;
        }

        /// <summary>Catmull-Rom resampling of a control polyline (passes through every control point).</summary>
        public static List<V3> Smooth(IList<V3> p, int perSegment = 5)
        {
            var o = new List<V3>();
            for (int i = 0; i + 1 < p.Count; i++)
            {
                V3 p0 = p[Math.Max(i - 1, 0)], p1 = p[i], p2 = p[i + 1], p3 = p[Math.Min(i + 2, p.Count - 1)];
                for (int s = 0; s < perSegment; s++)
                {
                    float t = s / (float)perSegment, t2 = t * t, t3 = t2 * t;
                    o.Add((p1 * 2 + (p2 - p0) * t + (p0 * 2 - p1 * 5 + p2 * 4 - p3) * t2 + (p1 * 3 - p0 - p2 * 3 + p3) * t3) * .5f);
                }
            }
            o.Add(p[p.Count - 1]);
            return o;
        }
    }
}
