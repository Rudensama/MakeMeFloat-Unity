using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Puts the model's hands on what the character holds: a two-bone reach over the ragdoll arms, eased in
    /// and out so the arms don't pop. Look only. Hand targets come from any <see cref="IHandTargetSource"/>
    /// (grab, held weapon). Also tells grab where the shoulders are and how long the arms are (<see cref="IArmReachSource"/>).
    /// Needs <see cref="BalloonRagdoll"/> (its Arm + Forearm limbs).
    /// </summary>
    [DefaultExecutionOrder(62)] // rendered frame: after the ragdoll (60) has copied the limbs onto the bones
    [RequireComponent(typeof(BalloonRagdoll))]
    public class BalloonArmPose : MonoBehaviour, IArmReachSource
    {
        [Tooltip("Time (s) the hands take to go onto a held spot and back.")]
        public float blendTime = 0.12f;

        /// <summary>Point between the shoulders in the body's local space.</summary>
        public Vector3 ShoulderCentreLocal { get; private set; }
        /// <summary>Shoulder-to-palm reach (0 = no arms found).</summary>
        public float ArmReach { get; private set; }

        class ArmChain { public Transform upper, fore; public Vector3 axisUpper, axisFore; public float a, b; }
        readonly ArmChain[] _arms = new ArmChain[2]; // 0 = left, 1 = right
        IBalloonState _state;
        IHandTargetSource[] _sources = new IHandTargetSource[0];
        BalloonRagdoll _ragdoll;
        float _blendLeft, _blendRight;
        Vector3 _left, _right;

        void Awake()
        {
            _state = GetComponent<IBalloonState>();
            _sources = GetComponents<IHandTargetSource>();
            _ragdoll = GetComponent<BalloonRagdoll>();
            if (_state == null) { enabled = false; return; }
            FindArms();
        }

        void FindArms()
        {
            var limbs = _ragdoll.limbs;
            Vector3 sum = Vector3.zero; int n = 0;
            foreach (var u in limbs)
            {
                if (u.role != LimbRole.Arm || !u.bone) continue;
                RagdollLimb f = null;
                foreach (var l in limbs) if (l.role == LimbRole.Forearm && l.side == u.side && l.bone) f = l;
                if (f == null) continue;
                Vector3 dir = f.bone.position - u.bone.position;
                var arm = new ArmChain { upper = u.bone, fore = f.bone, a = dir.magnitude };
                dir /= Mathf.Max(1e-4f, arm.a);
                arm.axisUpper = Quaternion.Inverse(u.bone.rotation) * dir;
                arm.axisFore = Quaternion.Inverse(f.bone.rotation) * dir;
                // Forearm + hand: to the far end of its collider (a bit short of the fingertips = the palm).
                var cap = f.rb ? f.rb.GetComponent<CapsuleCollider>() : null;
                arm.b = cap ? Mathf.Max(arm.a * 0.6f, (cap.center.magnitude + cap.height * 0.5f) * 0.85f) : arm.a;
                _arms[u.side < 0 ? 0 : 1] = arm;
                sum += _state.BodyTransform.InverseTransformPoint(u.bone.position); n++;
                ArmReach = arm.a + arm.b;
            }
            if (n > 0) ShoulderCentreLocal = sum / n;
        }

        Hands GetTargets(out Vector3 left, out Vector3 right)
        {
            foreach (var s in _sources)
            {
                if (!Contracts.IsOn(s)) continue;
                var hands = s.GetHandTargets(out left, out right);
                if (hands != Hands.None) return hands;
            }
            left = right = default;
            return Hands.None;
        }

        void LateUpdate()
        {
            if (!_ragdoll.isActiveAndEnabled) return; // nothing copies the limbs onto the bones: leave them be
            var hands = GetTargets(out Vector3 left, out Vector3 right);
            // A free hand keeps its last spot while it eases back.
            if ((hands & Hands.Left) != 0) _left = left;
            if ((hands & Hands.Right) != 0) _right = right;
            BlendArm(_arms[0], _left, -1f, (hands & Hands.Left) != 0, ref _blendLeft);
            BlendArm(_arms[1], _right, 1f, (hands & Hands.Right) != 0, ref _blendRight);
        }

        void BlendArm(ArmChain arm, Vector3 target, float side, bool holding, ref float blend)
        {
            blend = Mathf.MoveTowards(blend, holding ? 1f : 0f, Time.deltaTime / Mathf.Max(0.001f, blendTime));
            if (blend > 0.001f) PoseArm(arm, target, side, blend * blend * (3f - 2f * blend));
        }

        /// <summary>Two-bone reach: shoulder stays where physics put it, elbow bends down and out, palm on the target.</summary>
        void PoseArm(ArmChain arm, Vector3 target, float side, float blend)
        {
            if (arm == null) return;
            Transform ub = arm.upper, fb = arm.fore, bt = _state.BodyTransform;
            Vector3 s = ub.position;
            Vector3 to = target - s;
            float d = Mathf.Clamp(to.magnitude, 0.05f, arm.a + arm.b - 0.005f);
            Vector3 dir = to.sqrMagnitude > 1e-6f ? to.normalized : bt.forward;
            float cosA = Mathf.Clamp((arm.a * arm.a + d * d - arm.b * arm.b) / (2f * arm.a * d), -1f, 1f);
            float sinA = Mathf.Sqrt(1f - cosA * cosA);
            Vector3 bend = Vector3.ProjectOnPlane(-bt.up + bt.right * (side * 0.6f) - bt.forward * 0.2f, dir);
            bend = bend.sqrMagnitude > 1e-6f ? bend.normalized : Vector3.Cross(dir, bt.forward).normalized;
            Vector3 elbow = s + dir * (arm.a * cosA) + bend * (arm.a * sinA);

            Quaternion ur = Quaternion.FromToRotation(ub.rotation * arm.axisUpper, elbow - s) * ub.rotation;
            ur = Quaternion.Slerp(ub.rotation, ur, blend);
            ub.rotation = ur;
            Vector3 e = s + ur * arm.axisUpper * arm.a;
            Quaternion fr = Quaternion.FromToRotation(fb.rotation * arm.axisFore, target - e) * fb.rotation;
            fb.SetPositionAndRotation(Vector3.Lerp(fb.position, e, blend), Quaternion.Slerp(fb.rotation, fr, blend));
        }
    }
}
