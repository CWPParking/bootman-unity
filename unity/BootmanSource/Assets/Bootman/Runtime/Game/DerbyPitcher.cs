using UnityEngine;

namespace Bootman.Game
{
    /// <summary>
    /// The derby pitcher: a right-hander built from primitives so every joint can be driven directly from the pitch
    /// clock. Stages: set (hands together at the chest), windup (front knee lifts, body turns, the arm goes back),
    /// release (stride, the arm comes over the top), follow-through (bent over, arm across the body), then back to
    /// set. After contact he turns and watches the ball. The ball belongs in Hand until the release.
    /// Local +Z is toward home plate. TEMPORARY ART (primitive figure in a grey road uniform with a navy cap).
    /// </summary>
    public sealed class DerbyPitcher
    {
        public Transform Root { get; }
        /// <summary>Throwing hand: where the ball is held and released.</summary>
        public Transform Hand { get; }
        readonly Transform _hips, _torso, _head, _shoulderR, _elbowR, _shoulderL, _elbowL, _hipL, _kneeL, _hipR, _kneeR;
        float _armR = -40, _elbR = -80, _armL = -40, _elbL = -85, _knee, _turn, _lean, _stride, _yaw, _sweep;

        public DerbyPitcher(Transform parent, Vector3 pos, float scale = 1.12f)
        {
            Root = Shapes.Node("Pitcher", parent, pos, new Vector3(0, 180, 0)).transform; Root.localScale = Vector3.one * scale;
            var jersey = Mats.Get("#d9dce0", .2f); var pants = Mats.Get("#c8ccd1", .2f); var navy = Mats.Get("#16233f", .2f); var skin = Mats.Get("#c98f64", .3f); var glove = Mats.Get("#6b3f22", .3f);
            _hips = Shapes.Node("Hips", Root, new Vector3(0, .95f, 0)).transform;
            Shapes.Box("Pelvis", _hips, new Vector3(0, 0, 0), new Vector3(.36f, .2f, .22f), pants);
            Shapes.Box("Belt", _hips, new Vector3(0, .1f, 0), new Vector3(.37f, .05f, .23f), navy);
            _torso = Shapes.Node("Torso", _hips, new Vector3(0, .1f, 0)).transform;
            Shapes.Box("Chest", _torso, new Vector3(0, .3f, 0), new Vector3(.42f, .56f, .24f), jersey);
            new DotSign("JerseyName", _torso, new Vector3(0, .42f, .125f), "BOOTMAN", Mats.Hex("#16233f"), .1f, .4f, 180, false, 4);
            _head = Shapes.Node("Head", _torso, new Vector3(0, .7f, 0)).transform;
            Shapes.Ball("Skull", _head, Vector3.zero, Vector3.one * .23f, skin);
            Shapes.Ball("Cap", _head, new Vector3(0, .05f, 0), new Vector3(.245f, .17f, .245f), navy);
            Shapes.Box("Bill", _head, new Vector3(0, .05f, .14f), new Vector3(.2f, .025f, .14f), navy);
            _shoulderR = Arm("R", .26f, jersey, skin, out _elbowR, out var hand); Hand = hand;
            // oversized so the batter can pick the ball up in his hand from 60 feet
            _held = Shapes.Ball("HeldBall", hand, new Vector3(0, -.07f, 0), Vector3.one * .13f, Mats.Get(new Color(1f, 1f, .97f), .2f, false, true));
            _shoulderL = Arm("L", -.26f, jersey, skin, out _elbowL, out var gloveHand);
            Shapes.Ball("Glove", gloveHand, Vector3.zero, new Vector3(.17f, .2f, .12f), glove);
            _hipL = Leg("L", -.11f, pants, navy, out _kneeL); _hipR = Leg("R", .11f, pants, navy, out _kneeR);
        }

        readonly GameObject _held;
        public void ShowBall(bool on) { if (_held.activeSelf != on) _held.SetActive(on); }

        // In his own space he faces +Z, so his right side is local +X.
        Transform Arm(string side, float x, Material sleeve, Material skin, out Transform elbow, out Transform hand)
        {
            var sh = Shapes.Node("Shoulder" + side, _torso, new Vector3(x, .52f, 0)).transform;
            Shapes.Cyl("Upper", sh, new Vector3(0, -.15f, 0), .1f, .3f, sleeve);
            elbow = Shapes.Node("Elbow" + side, sh, new Vector3(0, -.3f, 0)).transform;
            Shapes.Cyl("Fore", elbow, new Vector3(0, -.14f, 0), .08f, .28f, skin);
            hand = Shapes.Node("Hand" + side, elbow, new Vector3(0, -.32f, 0)).transform;
            Shapes.Ball("Fist", hand, Vector3.zero, Vector3.one * .09f, skin);
            return sh;
        }

        Transform Leg(string side, float x, Material pants, Material shoe, out Transform knee)
        {
            var hip = Shapes.Node("Hip" + side, _hips, new Vector3(x, -.08f, 0)).transform;
            Shapes.Cyl("Thigh", hip, new Vector3(0, -.21f, 0), .15f, .42f, pants);
            knee = Shapes.Node("Knee" + side, hip, new Vector3(0, -.42f, 0)).transform;
            Shapes.Cyl("Shin", knee, new Vector3(0, -.2f, 0), .12f, .4f, pants);
            Shapes.Box("Shoe", knee, new Vector3(0, -.42f, .06f), new Vector3(.11f, .08f, .26f), shoe);
            return hip;
        }

        /// <summary>windup 0..1 through the windup; throwPhase 0..1 from just before the release (0.4 = the instant the
        /// ball leaves) to the end of the follow-through, or below 0 when not throwing; watchYaw = degrees to turn
        /// toward a batted ball (0 = facing home). snap applies the pose at once (used while throwing).</summary>
        public void Pose(float windup, float throwPhase, float watchYaw, bool watching, float dt)
        {
            float armR, elbR, armL, elbL, knee, turn, lean, stride; bool snap = false;
            if (watching) { armR = -8; elbR = -12; armL = -8; elbL = -30; knee = 0; turn = 0; lean = -6; stride = 0; }
            else if (throwPhase >= 0)
            {
                snap = true; float t = throwPhase;
                // arm: from cocked high behind the head (150), over the top to the release point (250, forward and up), down across the body (335)
                armR = t < .4f ? Mathf.Lerp(150, 250, t / .4f) : Mathf.Lerp(250, 335, Mathf.SmoothStep(0, 1, (t - .4f) / .6f));
                elbR = t < .4f ? Mathf.Lerp(40, -8, t / .4f) : Mathf.Lerp(-8, -35, (t - .4f) / .6f);
                armL = Mathf.Lerp(-95, 25, Mathf.Clamp01(t / .5f)); elbL = Mathf.Lerp(-12, -100, Mathf.Clamp01(t / .3f));
                knee = 0; turn = Mathf.Lerp(70, -25, Mathf.Clamp01(t / .5f)); lean = Mathf.Lerp(4, 46, Mathf.SmoothStep(0, 1, t)); stride = Mathf.Lerp(.5f, 1, Mathf.Clamp01(t / .3f));
            }
            else
            {
                float w = Mathf.Clamp01(windup), lift = Mathf.Sin(w * Mathf.PI * .85f); // still lifted at the top of the windup, dropping into the stride
                armR = Mathf.Lerp(-40, 150, Mathf.SmoothStep(0, 1, Mathf.Clamp01((w - .15f) / .6f))); elbR = Mathf.Lerp(-80, 40, Mathf.SmoothStep(0, 1, Mathf.Clamp01((w - .15f) / .6f))); // forearm carries on upward, ball above the head
                armL = Mathf.Lerp(-40, -80, Mathf.SmoothStep(0, 1, Mathf.Clamp01((w - .15f) / .6f))); elbL = Mathf.Lerp(-85, -12, w); // glove reaches out toward the plate at chest height
                knee = lift; turn = Mathf.Lerp(0, 70, Mathf.SmoothStep(0, 1, Mathf.Clamp01(w / .5f))); lean = -4 * lift; stride = Mathf.Clamp01((w - .75f) / .25f) * .5f;
                snap = w > 0;
            }
            float k = snap ? 1 : 1 - Mathf.Exp(-dt * 9);
            _sweep = Mathf.Lerp(_sweep, throwPhase > .4f ? Mathf.SmoothStep(0, 1, (throwPhase - .4f) / .6f) : 0, k);
            _armR = Mathf.Lerp(_armR, armR, k); _elbR = Mathf.Lerp(_elbR, elbR, k); _armL = Mathf.Lerp(_armL, armL, k); _elbL = Mathf.Lerp(_elbL, elbL, k);
            _knee = Mathf.Lerp(_knee, knee, k); _turn = Mathf.Lerp(_turn, turn, k); _lean = Mathf.Lerp(_lean, lean, k); _stride = Mathf.Lerp(_stride, stride, k);
            _yaw = Mathf.Lerp(_yaw, watching ? watchYaw : 0, 1 - Mathf.Exp(-dt * 6));

            Root.localRotation = Quaternion.Euler(0, 180 + _yaw, 0);
            _hips.localPosition = new Vector3(0, .95f - _stride * .16f, _stride * .55f);
            _hips.localRotation = Quaternion.Euler(0, _turn, 0); // glove-side shoulder comes round to point at the plate
            _torso.localRotation = Quaternion.Euler(_lean, 0, 0);
            _head.localRotation = Quaternion.Euler(watching ? -22 : -_lean * .6f, -_turn * .8f, 0);
            _shoulderR.localRotation = Quaternion.Euler(_armR, 0, -8 - 38 * _sweep) /* follow-through sweeps across to the glove-side hip */; _elbowR.localRotation = Quaternion.Euler(_elbR, 0, 0);
            _shoulderL.localRotation = Quaternion.Euler(_armL, 0, Mathf.Lerp(8, -62, Mathf.Clamp01(_turn / 70f))) /* glove arm swings out to the side of the turned body, i.e. at the plate */; _elbowL.localRotation = Quaternion.Euler(_elbL, 0, 0);
            // front (left) leg: knee lift in the windup, then reaching out into the stride; back leg drives and trails
            _hipL.localRotation = Quaternion.Euler(-_knee * 85 - _stride * 38, 0, 0); _kneeL.localRotation = Quaternion.Euler(_knee * 95 + _stride * 18, 0, 0);
            _hipR.localRotation = Quaternion.Euler(_stride * 34, 0, 0); _kneeR.localRotation = Quaternion.Euler(_stride * 20, 0, 0);
        }
    }
}
