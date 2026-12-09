using System.Collections.Generic;
using UnityEngine;

namespace Bootman.Game
{
    /// <summary>
    /// Chris's rigged Bootman (Blender first-pass rig, 52 deform bones, 1.85 m) imported as a Humanoid.
    /// Until authored walk/kneel/install clips exist, the gameplay poses are applied procedurally to the humanoid
    /// bones: every frame each bone returns to its bind rotation, then rotations are added about the character's own
    /// axes (parent to child), so the result does not depend on the exporter's bone axes.
    /// </summary>
    public class RiggedBootman : MonoBehaviour
    {
        public const string ResourcePath = "Characters/Bootman_Rigged";
        public Animator Animator { get; private set; }
        public Transform HandL { get; private set; }
        public Transform HandR { get; private set; }
        public float Height { get; private set; }

        Transform _hips, _spine, _head, _ulL, _llL, _ulR, _llR, _uaL, _uaR, _faL, _faR;
        Vector3 _hipsBindLocal;
        readonly Dictionary<Transform, Quaternion> _bind = new Dictionary<Transform, Quaternion>();

        public static RiggedBootman TryAttach(Transform parent)
        {
            var prefab = Resources.Load<GameObject>(ResourcePath);
            if (prefab == null) { Debug.LogWarning("[Bootman] Rigged model not found at Resources/" + ResourcePath + "; using placeholder."); return null; }
            var go = Instantiate(prefab, parent, false);
            go.name = "BootmanModel";
            var rig = go.AddComponent<RiggedBootman>();
            if (!rig.Init()) { Destroy(go); return null; }
            ApplyUniformMaterial(go);
            return rig;
        }

        public const string AlbedoPath = "Characters/Textures/Bootman_Texture_0";

        /// <summary>
        /// Makes the imported material safe to light. The FBX material arrives with a normal map that is not imported as
        /// a normal map and with glossy defaults, which showed as light-grey blotches on the navy polo and khaki trousers
        /// (specular and sky reflection on scrambled normals). The uniform is matte cloth: force the albedo
        /// (Bootman_Texture_0, the only colour texture), no metal, low smoothness, no highlights or environment
        /// reflections, opaque, and drop the normal/metallic/occlusion maps. Works on instance copies only.
        /// </summary>
        public static void ApplyUniformMaterial(GameObject model)
        {
            var albedo = Resources.Load<Texture2D>(AlbedoPath);
            if (albedo == null) Debug.LogWarning("[Bootman] Uniform texture not found at Resources/" + AlbedoPath + "; keeping the imported texture.");
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.materials;
                foreach (var m in mats)
                {
                    if (m == null) continue;
                    foreach (var tex in new[] { "_BaseMap", "_MainTex" }) if (m.HasProperty(tex) && (albedo != null || m.GetTexture(tex) == null)) m.SetTexture(tex, albedo);
                    foreach (var col in new[] { "_BaseColor", "_Color" }) if (m.HasProperty(col)) m.SetColor(col, Color.white);
                    foreach (var tex in new[] { "_BumpMap", "_MetallicGlossMap", "_SpecGlossMap", "_OcclusionMap", "_ParallaxMap", "_EmissionMap", "_DetailNormalMap", "_DetailAlbedoMap" }) if (m.HasProperty(tex)) m.SetTexture(tex, null);
                    foreach (var kw in new[] { "_NORMALMAP", "_METALLICSPECGLOSSMAP", "_METALLICGLOSSMAP", "_SPECGLOSSMAP", "_OCCLUSIONMAP", "_PARALLAXMAP", "_EMISSION", "_DETAIL_MULX2", "_ALPHATEST_ON", "_SURFACE_TYPE_TRANSPARENT", "_ALPHAPREMULTIPLY_ON", "_ALPHABLEND_ON" }) m.DisableKeyword(kw);
                    void F(string n, float v) { if (m.HasProperty(n)) m.SetFloat(n, v); }
                    F("_Metallic", 0); F("_Smoothness", .08f); F("_Glossiness", .08f); F("_GlossMapScale", .08f); F("_BumpScale", 1); F("_OcclusionStrength", 0);
                    F("_SpecularHighlights", 0); F("_EnvironmentReflections", 0); F("_GlossyReflections", 0);
                    m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF"); m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF"); m.EnableKeyword("_GLOSSYREFLECTIONS_OFF");
                    if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", Color.black);
                    // Opaque, depth-writing (an FBX "alpha" link can otherwise import the body as transparent)
                    F("_Surface", 0); F("_AlphaClip", 0); F("_Mode", 0); F("_ZWrite", 1); F("_SrcBlend", 1); F("_DstBlend", 0);
                    m.SetOverrideTag("RenderType", "Opaque"); m.renderQueue = 2000;
                }
                r.materials = mats;
            }
        }

        string _uniform = "navy", _costume = "";
        /// <summary>Shows the shop's shirt colour ("navy", "forest" or "burgundy"; ShopState.Uniform). The cap and polo
        /// change together; everything else stays canon. Colour variants are recoloured copies of the albedo texture
        /// (Bootman_Texture_0_forest / _burgundy). Unknown or missing colours fall back to navy.</summary>
        public void SetUniform(string colour) => SetLook(colour, null);

        /// <summary>
        /// Shirt colour plus the Santa Patrol costume pieces being worn ("hat", "shoes", "shirt", "pants"; Chris approved
        /// showing them on the lot, 2026-12-09). FIRST-PASS ART: each piece is a red and white repaint of that part of
        /// the same uniform (Bootman_Santa_*.png laid over the albedo), not a new model, so the hat is a red cap with a
        /// white band. With no pieces worn this is exactly the canon uniform.
        /// </summary>
        public void SetLook(string colour, IEnumerable<string> santaParts)
        {
            if (string.IsNullOrEmpty(colour)) colour = "navy";
            var parts = new List<string>();
            if (santaParts != null) foreach (var p in SantaParts) foreach (var q in santaParts) if (p == q && !parts.Contains(p)) parts.Add(p);
            string costume = string.Join("+", parts);
            if (colour == _uniform && costume == _costume) return;
            var tex = colour == "navy" ? null : Resources.Load<Texture2D>(AlbedoPath + "_" + colour);
            if (tex == null) { tex = Resources.Load<Texture2D>(AlbedoPath); colour = "navy"; }
            if (tex == null) return;
            Texture shown = tex;
            if (parts.Count > 0) shown = Composite(colour, tex, parts, costume) ?? tex;
            _uniform = colour; _costume = costume;
            foreach (var r in GetComponentsInChildren<Renderer>(true))
                foreach (var m in r.materials)
                    foreach (var prop in new[] { "_BaseMap", "_MainTex" }) if (m != null && m.HasProperty(prop)) m.SetTexture(prop, shown);
        }
        public string Costume => _costume;

        static readonly string[] SantaParts = { "hat", "shirt", "pants", "shoes" };
        static readonly Dictionary<string, Texture2D> Composites = new Dictionary<string, Texture2D>();

        // Lays the worn pieces over the albedo once per combination and keeps the result. The source textures are not
        // CPU-readable, so each is copied through a render texture first.
        static Texture2D Composite(string colour, Texture2D albedo, List<string> parts, string costume)
        {
            string key = colour + "|" + costume;
            if (Composites.TryGetValue(key, out var done) && done != null) return done;
            try
            {
                int w = albedo.width, h = albedo.height;
                var px = ReadPixels(albedo, w, h);
                foreach (var part in parts)
                {
                    var layer = Resources.Load<Texture2D>("Characters/Textures/Bootman_Santa_" + part);
                    if (layer == null) { Debug.LogWarning("[Bootman] Santa costume layer missing: " + part); continue; }
                    var lp = ReadPixels(layer, w, h);
                    for (int i = 0; i < px.Length; i++)
                    {
                        int a = lp[i].a; if (a == 0) continue;
                        var b = px[i]; var t = lp[i];
                        px[i] = new Color32((byte)((t.r * a + b.r * (255 - a)) / 255), (byte)((t.g * a + b.g * (255 - a)) / 255), (byte)((t.b * a + b.b * (255 - a)) / 255), 255);
                    }
                }
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, true, false) { name = "Bootman_Albedo_" + key, wrapMode = albedo.wrapMode };
                tex.SetPixels32(px); tex.Apply(true, true);
                Composites[key] = tex; return tex;
            }
            catch (System.Exception e) { Debug.LogWarning("[Bootman] Santa costume could not be painted, keeping the uniform: " + e.Message); return null; }
        }

        static Color32[] ReadPixels(Texture src, int w, int h)
        {
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            Graphics.Blit(src, rt); RenderTexture.active = rt;
            var copy = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
            copy.ReadPixels(new Rect(0, 0, w, h), 0, 0); copy.Apply(false);
            RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
            var px = copy.GetPixels32(); Destroy(copy);
            return px;
        }
        public string Uniform => _uniform;

        bool Init()
        {
            Animator = GetComponentInChildren<Animator>();
            if (Animator == null || Animator.avatar == null || !Animator.isHuman)
            { Debug.LogError("[Bootman] Rigged model imported without a Humanoid avatar; check the FBX import settings."); return false; }
            Animator.runtimeAnimatorController = null; // poses are driven in LateUpdate until clips are authored
            Animator.applyRootMotion = false;
            Transform B(HumanBodyBones b) => Animator.GetBoneTransform(b);
            _hips = B(HumanBodyBones.Hips); _spine = B(HumanBodyBones.Spine) ?? _hips; _head = B(HumanBodyBones.Head);
            _ulL = B(HumanBodyBones.LeftUpperLeg); _llL = B(HumanBodyBones.LeftLowerLeg); _ulR = B(HumanBodyBones.RightUpperLeg); _llR = B(HumanBodyBones.RightLowerLeg);
            _uaL = B(HumanBodyBones.LeftUpperArm); _uaR = B(HumanBodyBones.RightUpperArm); _faL = B(HumanBodyBones.LeftLowerArm); _faR = B(HumanBodyBones.RightLowerArm);
            var handL = B(HumanBodyBones.LeftHand); var handR = B(HumanBodyBones.RightHand);
            foreach (var t in new[] { _hips, _spine, _head, _ulL, _llL, _ulR, _llR, _uaL, _uaR, _faL, _faR, handL, handR })
                if (t == null) { Debug.LogError("[Bootman] Humanoid avatar is missing a required bone."); return false; }

            // Face +Z: toes must be ahead of the ankles in the character's space.
            var foot = B(HumanBodyBones.LeftFoot); var toes = B(HumanBodyBones.LeftToes);
            if (toes != null)
            {
                var d = transform.parent.InverseTransformDirection(toes.position - foot.position); d.y = 0;
                if (d.sqrMagnitude > 1e-6f) transform.localRotation = Quaternion.FromToRotation(d.normalized, Vector3.forward) * transform.localRotation;
            }
            // Stand on the ground and measure height from the skinned bounds.
            var renderers = GetComponentsInChildren<Renderer>();
            if (renderers.Length > 0)
            {
                var b = renderers[0].bounds; foreach (var r in renderers) b.Encapsulate(r.bounds);
                Height = b.size.y;
                transform.position += Vector3.up * (transform.parent.position.y - b.min.y);
                foreach (var r in renderers) if (r is SkinnedMeshRenderer smr) smr.updateWhenOffscreen = true;
            }
            foreach (var t in GetComponentsInChildren<Transform>()) _bind[t] = t.localRotation;
            _hipsBindLocal = _hips.localPosition;

            // Hand anchors aligned to the character (not the bone axes) so held props use one convention.
            HandL = MakeAnchor("HandL", handL); HandR = MakeAnchor("HandR", handR);
            return true;
        }

        Transform MakeAnchor(string name, Transform bone)
        {
            var a = new GameObject(name).transform;
            a.SetParent(bone, false); a.position = bone.position; a.rotation = transform.parent.rotation;
            return a;
        }

        public int CountHumanoidArms()
        {
            int n = 0; foreach (var b in new[] { HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm }) if (Animator.GetBoneTransform(b) != null) n++;
            return n;
        }

        float _hipDrop, _torso, _ulLx, _llLx, _ulRx, _llRx, _uaLx, _uaRx, _outL, _outR, _faLx, _faRx, _headX;

        /// <summary>Angles in degrees about the character's right axis (negative = forward), as PersonView computes them.</summary>
        public void Apply(float hipDrop, float torso, float ulL, float llL, float ulR, float llR, float uaL, float uaR, float armOut, float forearm, float head)
        => ApplyFull(hipDrop, torso, ulL, llL, ulR, llR, uaL, uaR, armOut, armOut, forearm, forearm, head);

        /// <summary>Like Apply, with separate left/right arm values (throwing, one-handed reaching).</summary>
        public void ApplyFull(float hipDrop, float torso, float ulL, float llL, float ulR, float llR, float uaL, float uaR, float outL, float outR, float faL, float faR, float head)
        { _hipDrop = hipDrop; _torso = torso; _ulLx = ulL; _llLx = llL; _ulRx = ulR; _llRx = llR; _uaLx = uaL; _uaRx = uaR; _outL = outL; _outR = outR; _faLx = faL; _faRx = faR; _headX = head; }

        void LateUpdate()
        {
            if (_hips == null) return;
            foreach (var kv in _bind) kv.Key.localRotation = kv.Value;
            _hips.localPosition = _hipsBindLocal;
            var root = transform.parent; var right = root.right; var fwd = root.forward;
            _hips.position -= root.up * _hipDrop;
            void Rot(Transform t, float deg, Vector3 axis) { if (Mathf.Abs(deg) > .01f) t.rotation = Quaternion.AngleAxis(deg, axis) * t.rotation; }
            Rot(_spine, _torso, right);
            Rot(_head, _headX, right);
            Rot(_ulL, _ulLx, right); Rot(_llL, _llLx, right);
            Rot(_ulR, _ulRx, right); Rot(_llR, _llRx, right);
            Rot(_uaL, _uaLx, right); Rot(_uaL, _outL, -fwd);
            Rot(_uaR, _uaRx, right); Rot(_uaR, _outR, fwd);
            Rot(_faL, _faLx, right); Rot(_faR, _faRx, right);
        }
    }
}
