using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Turns the body (yaw only; tilt is frozen on the rigidbody, only the head tilts). Steering
    /// turns toward the move direction; idle keeps the last facing with a soft spring, so the rope
    /// can still turn you while it drags you. A face target from any <see cref="IFaceTargetSource"/>
    /// (grab: what it holds) wins over both.
    /// </summary>
    public class BalloonFacing : BalloonModule
    {
        [Tooltip("Steering stiffness (yaw acceleration per radian of error).")]
        public float turnStrength = 150f;
        public float turnDamping = 16f;
        [Tooltip("Multiplies the body's turning inertia: outside pushes barely turn it; steering is unaffected (acceleration).")]
        public float bodyYawInertiaScale = 10f;
        [Tooltip("Not steering: how strongly the last facing is kept (yaw accel per radian). Soft on purpose.")]
        public float idleFacingStrength = 30f;
        [Tooltip("Extra yaw damping (1/s) while not steering.")]
        public float idleTurnDamping = 3f;

        /// <summary>The facing the body steers toward.</summary>
        public Vector3 DesiredFacing => _desiredFacing;

        Vector3 _desiredFacing = Vector3.forward;
        bool _facingTarget;
        IFaceTargetSource[] _targets = new IFaceTargetSource[0];

        /// <summary>The point to face this step, if any source has one (whichever way the body walks).</summary>
        public bool TryGetFaceTarget(out Vector3 point)
        {
            foreach (var s in _targets)
                if (Contracts.IsOn(s) && s.TryGetFaceTarget(out point)) return true;
            point = default;
            return false;
        }

        /// <summary>Snap the wanted facing (after a teleport, cutscene...).</summary>
        public void SetDesiredFacing(Vector3 dir) => _desiredFacing = BalloonCharacter.Flat(dir, _desiredFacing);

        protected override void Awake()
        {
            base.Awake();
            _targets = GetComponents<IFaceTargetSource>();
            Character.body.inertiaTensor *= bodyYawInertiaScale; // only yaw is free on the body
        }

        void Start() => _desiredFacing = BalloonCharacter.Flat(Character.body.transform.forward, Vector3.forward);

        protected override void Register(bool on) => Step(on, BalloonSteps.Facing, Turn);

        void Turn(float dt)
        {
            var c = Character;
            Rigidbody body = c.body;
            Vector3 moveDir = c.Locomotion ? c.Locomotion.SteerDirection : Vector3.zero;
            Vector3 angVel = body.angularVelocity;

            // Holding something: face it.
            if (TryGetFaceTarget(out Vector3 target))
            {
                Vector3 to = target - body.position; to.y = 0f;
                if (to.sqrMagnitude > 0.01f)
                {
                    Vector3 want = to.normalized;
                    // Damp against how fast the target direction turns (running round a pole), not against zero.
                    float rate = _facingTarget ? Vector3.SignedAngle(_desiredFacing, want, Vector3.up) * Mathf.Deg2Rad / dt : 0f;
                    rate = Mathf.Clamp(rate, -15f, 15f);
                    _facingTarget = true;
                    _desiredFacing = want;
                    Vector3 f0 = BalloonCharacter.Flat(body.transform.forward, _desiredFacing);
                    float e = Vector3.SignedAngle(f0, _desiredFacing, Vector3.up) * Mathf.Deg2Rad;
                    body.AddTorque(Vector3.up * (e * turnStrength - (angVel.y - rate) * turnDamping), ForceMode.Acceleration);
                    return;
                }
            }
            _facingTarget = false;

            // Not steering: soft spring toward the last facing.
            if (moveDir.sqrMagnitude <= 0.01f)
            {
                float k = idleFacingStrength;
                Vector3 cur = BalloonCharacter.Flat(body.transform.forward, _desiredFacing);
                float err = Vector3.SignedAngle(cur, _desiredFacing, Vector3.up) * Mathf.Deg2Rad;
                float damping = 2f * 0.8f * Mathf.Sqrt(k) + idleTurnDamping;
                body.AddTorque(Vector3.up * (err * k - angVel.y * damping), ForceMode.Acceleration);
                return;
            }

            // Steering: turn toward the move direction.
            _desiredFacing = moveDir.normalized;
            Vector3 fwd = BalloonCharacter.Flat(body.transform.forward, _desiredFacing);
            float yawErr = Vector3.SignedAngle(fwd, _desiredFacing, Vector3.up) * Mathf.Deg2Rad;
            body.AddTorque(Vector3.up * (yawErr * turnStrength - angVel.y * turnDamping), ForceMode.Acceleration);
        }
    }
}
