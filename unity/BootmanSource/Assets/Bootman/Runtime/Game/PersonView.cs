using UnityEngine;

namespace Bootman.Game
{
    /// <summary>
    /// Procedurally posed humanoid. One builder serves the canonical Bootman (always in uniform) and drivers.
    /// Exactly two arms, two hands and two legs are created; the AssertAnatomy check guards against duplicates.
    /// TEMPORARY ART: this is a primitive stand-in for the final rigged Bootman model requested in ASSET_REQUESTS.md.
    /// </summary>
    public class PersonView : MonoBehaviour
    {
        public enum Look { Bootman, Driver }

        Transform _hips, _torso, _head, _armL, _armR, _foreL, _foreR, _legL, _legR, _shinL, _shinR;
        public Transform HandL { get; private set; }
        public Transform HandR { get; private set; }
        float _walkPhase;
        RiggedBootman _rig;
        public bool UsesRiggedModel => _rig != null;
        public RiggedBootman Rig => _rig;

        // Canonical uniform palette (reference: references/bootman-canonical-character.png)
        static readonly string Navy = "#1d2a4d", Khaki = "#b79d73", KhakiDark = "#9f855d", Skin = "#d79a72", Boot = "#5a3b22", Belt = "#141414", Emblem = "#36b3a0", EmblemRing = "#2a6fb5";

        public static PersonView Build(Transform parent, Look look, Color? shirt = null, Color? pants = null)
        {
            var go = new GameObject(look == Look.Bootman ? "Bootman" : "Driver");
            go.transform.SetParent(parent, false);
            var p = go.AddComponent<PersonView>();
            p.Construct(look, shirt ?? Mats.Hex("#7a4b8c"), pants ?? Mats.Hex("#33415c"));
            if (look == Look.Bootman)
            {
                p.AssertAnatomy();
                // Prefer Chris's rigged Bootman model (Resources/Characters/Bootman_Rigged.fbx); keep primitives as fallback.
                p._rig = RiggedBootman.TryAttach(go.transform);
                if (p._rig != null)
                {
                    foreach (Transform child in go.transform) if (child != p._rig.transform) child.gameObject.SetActive(false);
                    p.HandL = p._rig.HandL; p.HandR = p._rig.HandR;
                }
            }
            return p;
        }

        void Construct(Look look, Color shirtC, Color pantsC)
        {
            bool bm = look == Look.Bootman;
            var skin = Mats.Get(Skin, .3f);
            var shirt = bm ? Mats.Get(Navy, .25f) : Mats.Get(shirtC, .25f);
            var pants = bm ? Mats.Get(Khaki, .15f) : Mats.Get(pantsC, .15f);
            var shoes = bm ? Mats.Get(Boot, .35f) : Mats.Get("#e6e6e6", .2f);

            _hips = Shapes.Node("Hips", transform, new Vector3(0, .95f, 0)).transform;
            Shapes.Box("Pelvis", _hips, new Vector3(0, .02f, 0), new Vector3(.38f, .2f, .22f), pants);
            _torso = Shapes.Node("Torso", _hips, new Vector3(0, .1f, 0)).transform;
            Shapes.Box("Chest", _torso, new Vector3(0, .3f, 0), new Vector3(.44f, .56f, .25f), shirt);
            if (bm)
            {
                Shapes.Box("PoloCollar", _torso, new Vector3(0, .59f, .02f), new Vector3(.24f, .06f, .2f), shirt);
                Shapes.Box("PlacketButtonLine", _torso, new Vector3(0, .5f, .127f), new Vector3(.04f, .14f, .01f), Mats.Get("#16203d", .3f));
                // Blue-green company emblem on the left chest
                Shapes.Cyl("ChestEmblemRing", _torso, new Vector3(.12f, .43f, .128f), .12f, .01f, Mats.Get(EmblemRing, .4f), new Vector3(90, 0, 0));
                Shapes.Cyl("ChestEmblem", _torso, new Vector3(.12f, .43f, .133f), .09f, .01f, Mats.Get(Emblem, .4f), new Vector3(90, 0, 0));
                // Black utility belt with buckle, pouch + yellow tool on the right hip, keys at the front
                Shapes.Box("Belt", _hips, new Vector3(0, .1f, 0), new Vector3(.4f, .07f, .24f), Mats.Get(Belt, .4f));
                Shapes.Box("Buckle", _hips, new Vector3(0, .1f, .122f), new Vector3(.08f, .06f, .01f), Mats.Get("#b8b8b8", .8f, true));
                Shapes.Box("Pouch", _hips, new Vector3(-.23f, .02f, .03f), new Vector3(.08f, .2f, .14f), Mats.Get(Belt, .3f));
                Shapes.Box("HandheldTool", _hips, new Vector3(-.24f, .1f, .07f), new Vector3(.05f, .14f, .05f), Mats.Get("#f3c21b", .5f));
                Shapes.Cyl("KeyRing", _hips, new Vector3(.12f, .03f, .125f), .05f, .01f, Mats.Get("#c0c0c0", .8f, true), new Vector3(90, 0, 0));
                Shapes.Box("KeyA", _hips, new Vector3(.11f, -.02f, .126f), new Vector3(.015f, .06f, .005f), Mats.Get("#c9a640", .8f, true));
                Shapes.Box("KeyB", _hips, new Vector3(.135f, -.025f, .126f), new Vector3(.015f, .06f, .005f), Mats.Get("#c0c0c0", .8f, true));
            }
            // Head
            Shapes.Cyl("Neck", _torso, new Vector3(0, .64f, 0), .12f, .1f, skin);
            _head = Shapes.Node("Head", _torso, new Vector3(0, .8f, 0)).transform;
            Shapes.Ball("Skull", _head, Vector3.zero, new Vector3(.22f, .27f, .24f), skin);
            Shapes.Ball("Nose", _head, new Vector3(0, -.01f, .12f), new Vector3(.04f, .05f, .04f), skin);
            var eye = Mats.Get("#2b1d14", .6f);
            Shapes.Ball("EyeL", _head, new Vector3(-.05f, .03f, .105f), new Vector3(.03f, .03f, .02f), eye);
            Shapes.Ball("EyeR", _head, new Vector3(.05f, .03f, .105f), new Vector3(.03f, .03f, .02f), eye);
            Shapes.Box("Smile", _head, new Vector3(0, -.07f, .108f), new Vector3(.07f, .012f, .01f), Mats.Get("#8a3c2c", .3f));
            Shapes.Box("Brows", _head, new Vector3(0, .075f, .108f), new Vector3(.14f, .015f, .01f), Mats.Get("#3a2618", .3f));
            if (bm)
            {
                // Navy forward-facing cap with the emblem; brim points forward (never backwards)
                Shapes.Ball("CapCrown", _head, new Vector3(0, .085f, -.005f), new Vector3(.24f, .16f, .26f), Mats.Get(Navy, .25f));
                Shapes.Box("CapBrim", _head, new Vector3(0, .07f, .15f), new Vector3(.2f, .02f, .12f), Mats.Get(Navy, .25f), new Vector3(-8, 0, 0));
                Shapes.Cyl("CapEmblem", _head, new Vector3(0, .12f, .118f), .07f, .01f, Mats.Get(Emblem, .4f), new Vector3(75, 0, 0));
                Shapes.Box("Sideburns", _head, new Vector3(0, .02f, -.02f), new Vector3(.225f, .07f, .2f), Mats.Get("#3a2618", .3f));
            }
            else Shapes.Ball("Hair", _head, new Vector3(0, .07f, -.02f), new Vector3(.235f, .18f, .25f), Mats.Get("#2a1e16", .3f));

            // Arms: shoulder pivot -> short polo sleeve + upper arm -> elbow pivot -> forearm -> hand
            Transform Arm(string side, float x, out Transform fore, out Transform hand)
            {
                var shoulder = Shapes.Node("Shoulder" + side, _torso, new Vector3(x, .54f, 0)).transform;
                Shapes.Box("Sleeve", shoulder, new Vector3(0, -.08f, 0), new Vector3(.13f, .18f, .14f), shirt);
                Shapes.Box("UpperArm", shoulder, new Vector3(0, -.2f, 0), new Vector3(.1f, .2f, .1f), skin);
                fore = Shapes.Node("Elbow", shoulder, new Vector3(0, -.3f, 0)).transform;
                Shapes.Box("Forearm", fore, new Vector3(0, -.13f, 0), new Vector3(.09f, .26f, .09f), skin);
                hand = Shapes.Node("Hand" + side, fore, new Vector3(0, -.3f, 0)).transform;
                Shapes.Ball("Palm", hand, Vector3.zero, new Vector3(.09f, .11f, .07f), skin);
                return shoulder;
            }
            _armL = Arm("L", -.27f, out _foreL, out var hl); HandL = hl;
            _armR = Arm("R", .27f, out _foreR, out var hr); HandR = hr;
            if (bm) Shapes.Box("Watch", _foreL, new Vector3(0, -.24f, 0), new Vector3(.105f, .05f, .105f), Mats.Get("#111111", .6f));

            // Legs: hip pivot -> thigh (+cargo pocket) -> knee pivot -> shin -> work boot
            Transform Leg(string side, float x, out Transform shin)
            {
                var hip = Shapes.Node("Hip" + side, _hips, new Vector3(x, -.05f, 0)).transform;
                Shapes.Box("Thigh", hip, new Vector3(0, -.22f, 0), new Vector3(.16f, .44f, .18f), pants);
                if (bm) Shapes.Box("CargoPocket", hip, new Vector3(x > 0 ? .085f : -.085f, -.26f, .01f), new Vector3(.03f, .14f, .13f), Mats.Get(KhakiDark, .15f));
                shin = Shapes.Node("Knee", hip, new Vector3(0, -.45f, 0)).transform;
                Shapes.Box("Shin", shin, new Vector3(0, -.2f, 0), new Vector3(.14f, .42f, .16f), pants);
                Shapes.Box("WorkBoot", shin, new Vector3(0, -.43f, .05f), new Vector3(.14f, .12f, .28f), shoes);
                return hip;
            }
            _legL = Leg("L", -.1f, out _shinL);
            _legR = Leg("R", .1f, out _shinR);
        }

        /// <summary>Bootman's shirt colour from the shop (ShopState.Uniform). No effect on drivers or the fallback figure.</summary>
        public void SetUniform(string colour) { if (_rig != null) _rig.SetUniform(colour); }
        /// <summary>Shirt colour plus worn Santa Patrol costume pieces (see RiggedBootman.SetLook).</summary>
        public void SetLook(string colour, System.Collections.Generic.IEnumerable<string> santaParts) { if (_rig != null) _rig.SetLook(colour, santaParts); }

        /// <summary>Guards the canon rule "exactly two arms and two hands".</summary>
        public void AssertAnatomy()
        {
            int arms = 0, hands = 0, legs = 0;
            foreach (var t in GetComponentsInChildren<Transform>(true))
            {
                if (t.name.StartsWith("Shoulder")) arms++;
                if (t.name == "HandL" || t.name == "HandR") hands++;
                if (t.name == "HipL" || t.name == "HipR") legs++;
            }
            if (arms != 2 || hands != 2 || legs != 2) Debug.LogError($"Bootman anatomy check failed: arms={arms} hands={hands} legs={legs}");
        }

        /// <summary>Applies a pose. walkSpeed in m/s drives the gait; kneel 0..1 drops to one knee; reach 0..1 extends both hands forward.</summary>
        public void Pose(float walkSpeed, float kneel, float reach, float carry, float pickup = 0, float dt = 0)
        {
            _walkPhase += walkSpeed * dt * 5.2f;
            float s = Mathf.Sin(_walkPhase), gait = Mathf.Clamp01(walkSpeed / 1.4f) * (1 - kneel);
            float hipDrop = kneel * .42f + pickup * .25f;
            _hips.localPosition = new Vector3(0, .95f - hipDrop + Mathf.Abs(s) * .03f * gait, 0);
            _torso.localEulerAngles = new Vector3(pickup * 35f + kneel * 8f, 0, 0);
            // Legs: left leg steps forward into the kneel, right knee goes down behind
            _legL.localEulerAngles = new Vector3(-s * 32f * gait - kneel * 85f, 0, 0);
            _shinL.localEulerAngles = new Vector3(Mathf.Max(0, s) * 40f * gait + kneel * 85f, 0, 0);
            _legR.localEulerAngles = new Vector3(s * 32f * gait + kneel * 5f, 0, 0);
            _shinR.localEulerAngles = new Vector3(Mathf.Max(0, -s) * 40f * gait + kneel * 95f, 0, 0);
            // Arms: swing while walking, hold boots at the sides while carrying, reach forward to the tyre when working
            float swing = s * 28f * gait * (1 - carry);
            float armX = -reach * 70f - pickup * 60f - carry * 15f;
            if (_rig != null)
            {
                _rig.Apply(hipDrop - Mathf.Abs(s) * .03f * gait, pickup * 35f + kneel * 8f,
                    -s * 32f * gait - kneel * 85f, Mathf.Max(0, s) * 40f * gait + kneel * 85f,
                    s * 32f * gait + kneel * 5f, Mathf.Max(0, -s) * 40f * gait + kneel * 95f,
                    swing + armX, -swing + armX, carry * 8f, -reach * 25f - carry * 25f, kneel * 15f);
                return;
            }
            _armL.localEulerAngles = new Vector3(swing + armX, 0, carry * -8f);
            _armR.localEulerAngles = new Vector3(-swing + armX, 0, carry * 8f);
            _foreL.localEulerAngles = new Vector3(-reach * 25f - carry * 25f, 0, 0);
            _foreR.localEulerAngles = new Vector3(-reach * 25f - carry * 25f, 0, 0);
            _head.localEulerAngles = new Vector3(kneel * 15f, 0, 0);
        }

        /// <summary>Throwing stance (beer pong). windup 0..1 draws the right arm back as the player pulls;
        /// release 0..1 swings it forward to a shoulder-height follow-through. The left arm balances.</summary>
        public void PoseThrow(float windup, float release)
        {
            windup = Mathf.Clamp01(windup); release = Mathf.Clamp01(release);
            float hipDrop = .04f + windup * .03f, torso = 8f - windup * 6f + release * 14f;
            float ulL = -16f - release * 6f, llL = 10f, ulR = 12f + release * 4f, llR = 8f;
            float uaR = -55f + windup * 80f - release * 45f, faR = -55f * windup - 12f * (1 - windup) + release * 20f;
            float uaL = -30f + windup * 10f, faL = -35f, outL = 14f, outR = 4f;
            if (_rig != null) { _rig.ApplyFull(hipDrop, torso, ulL, llL, ulR, llR, uaL, uaR, outL, outR, faL, faR, 0); return; }
            _hips.localPosition = new Vector3(0, .95f - hipDrop, 0);
            _torso.localEulerAngles = new Vector3(torso, 0, 0);
            _legL.localEulerAngles = new Vector3(ulL, 0, 0); _shinL.localEulerAngles = new Vector3(llL, 0, 0);
            _legR.localEulerAngles = new Vector3(ulR, 0, 0); _shinR.localEulerAngles = new Vector3(llR, 0, 0);
            _armL.localEulerAngles = new Vector3(uaL, 0, -outL); _armR.localEulerAngles = new Vector3(uaR, 0, outR);
            _foreL.localEulerAngles = new Vector3(faL, 0, 0); _foreR.localEulerAngles = new Vector3(faR, 0, 0);
            _head.localEulerAngles = Vector3.zero;
        }

        public void Face(Vector3 dir)
        {
            dir.y = 0; if (dir.sqrMagnitude < 1e-5f) return;
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dir), .25f);
        }
    }
}
