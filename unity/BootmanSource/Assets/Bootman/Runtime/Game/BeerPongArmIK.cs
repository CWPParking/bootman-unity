using UnityEngine;

namespace Bootman.Game
{
    /// <summary>
    /// Two-bone reach for Bootman's right arm on the humanoid rig: after RiggedBootman has applied the frame's pose,
    /// the upper arm and forearm are turned so the wrist meets a world-space target (the ball he is holding). Works
    /// on world rotations only, so it does not depend on the exporter's bone axes. A target out of reach leaves the
    /// arm straight toward it. Until an authored throw clip exists this is what puts the ball in his hand.
    /// </summary>
    [DefaultExecutionOrder(200)]
    public class BeerPongArmIK : MonoBehaviour
    {
        public Vector3 Target; public float Weight;
        Transform _upper, _lower, _hand, _root;

        public Transform Hand => _hand;

        public static BeerPongArmIK Attach(RiggedBootman rig)
        {
            if (rig == null || rig.Animator == null) return null;
            var a = rig.Animator;
            Transform u = a.GetBoneTransform(HumanBodyBones.RightUpperArm), l = a.GetBoneTransform(HumanBodyBones.RightLowerArm), h = a.GetBoneTransform(HumanBodyBones.RightHand);
            if (u == null || l == null || h == null) return null;
            var ik = rig.gameObject.AddComponent<BeerPongArmIK>();
            ik._upper = u; ik._lower = l; ik._hand = h; ik._root = rig.transform.parent != null ? rig.transform.parent : rig.transform;
            return ik;
        }

        void LateUpdate()
        {
            if (_upper == null || Weight <= 0) return;
            Quaternion upper0 = _upper.rotation, lower0 = _lower.rotation;
            Vector3 a = _upper.position, b = _lower.position, c = _hand.position;
            float lab = (b - a).magnitude, lcb = (c - b).magnitude;
            float lat = Mathf.Clamp((Target - a).magnitude, Mathf.Abs(lab - lcb) + .01f, lab + lcb - .005f);
            // Bend plane: keep the current one; if the arm is straight, bend the elbow down and out to his right.
            var axis = Vector3.Cross(c - a, b - a);
            if (axis.sqrMagnitude < 1e-6f) axis = Vector3.Cross(c - a, Vector3.down + _root.right * .6f);
            axis.Normalize();
            float ang0 = Vector3.Angle(c - a, b - a), bend0 = Vector3.Angle(a - b, c - b);
            float ang1 = Mathf.Acos(Mathf.Clamp((lab * lab + lat * lat - lcb * lcb) / (2 * lab * lat), -1, 1)) * Mathf.Rad2Deg;
            float bend1 = Mathf.Acos(Mathf.Clamp((lab * lab + lcb * lcb - lat * lat) / (2 * lab * lcb), -1, 1)) * Mathf.Rad2Deg;
            _upper.rotation = Quaternion.AngleAxis(ang1 - ang0, axis) * _upper.rotation;
            _lower.rotation = Quaternion.AngleAxis(bend1 - bend0, axis) * _lower.rotation;
            _upper.rotation = Quaternion.FromToRotation(_hand.position - a, Target - a) * _upper.rotation;
            if (Weight < 1)
            {
                var u1 = _upper.rotation; var l1 = _lower.rotation;
                _upper.rotation = Quaternion.Slerp(upper0, u1, Weight); _lower.rotation = Quaternion.Slerp(lower0, Quaternion.Slerp(lower0, l1, Weight), 1);
            }
        }
    }
}
