using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>A push on the body's pose: slide, turn and feet apart.</summary>
    [System.Serializable]
    public struct BodyOffset
    {
        [Tooltip("Right, up, forward (m).")]
        public Vector3 shift;
        [Tooltip("Lean forward, twist right, tip left (degrees).")]
        public Vector3 turn;
        [Tooltip("Feet apart, left foot in front (m). The hips sink to keep both feet on the floor.")]
        public float stance;

        public BodyOffset(Vector3 shift, Vector3 turn, float stance = 0f) { this.shift = shift; this.turn = turn; this.stance = stance; }

        public static BodyOffset operator +(BodyOffset a, BodyOffset b) => new(a.shift + b.shift, a.turn + b.turn, a.stance + b.stance);
        public static BodyOffset operator -(BodyOffset a, BodyOffset b) => new(a.shift - b.shift, a.turn - b.turn, a.stance - b.stance);
        public static BodyOffset operator *(BodyOffset a, float k) => new(a.shift * k, a.turn * k, a.stance * k);
    }

    /// <summary>
    /// Whole-body motion for weapon actions: the torso springs to the pose the action asks for
    /// (<see cref="WeaponAction.Body"/>), the heavy head swings after it, the feet step apart. Added on top of the
    /// movement animation; the gameplay body and head don't move. The held weapon rides along
    /// (<see cref="BalloonWielder"/>), so a swing hits where you see it.
    /// </summary>
    [DefaultExecutionOrder(40)] // after the wielder has run the action (-6), before the visual rig (50) and ragdoll (60)
    [RequireComponent(typeof(BalloonWielder))]
    public class BalloonActionPose : MonoBehaviour, IBodyPoseSource
    {
        [Tooltip("Size of all of it. 0 = off, 1 = as set on the weapons.")]
        [Range(0f, 1.5f)] public float strength = 1f;
        [Header("Springs: frequency (Hz) = snappy, damping 1 = no wobble")]
        public float torsoFrequency = 7f;
        public float torsoDamping = 0.6f;
        [Tooltip("The head follows the torso later and wobbles more.")]
        public float headFrequency = 4.5f;
        public float headDamping = 0.45f;
        [Tooltip("Share of the torso's turn the head takes: keeps the face toward the target.")]
        [Range(0f, 1f)] public float headTurnShare = 0.5f;
        [Header("Model")]
        [Tooltip("The torso turns round this point (hips), body space.")]
        public Vector3 hips = new Vector3(0f, -0.1f, 0f);
        public float legLength = 0.32f;

        BalloonWielder _wielder;
        BalloonGait _gait;
        IBalloonState _state;
        BodyOffset _torso, _torsoSpeed, _head, _headSpeed;
        float _planted = 1f;

        void Awake()
        {
            _wielder = GetComponent<BalloonWielder>();
            _gait = GetComponent<BalloonGait>();
            _state = GetComponent<IBalloonState>();
        }

        void OnEnable() => _wielder.Jolted += Jolt;

        void OnDisable()
        {
            _wielder.Jolted -= Jolt;
            _torso = _torsoSpeed = _head = _headSpeed = default;
        }

        /// <summary>Kick the torso: speeds in m/s and degrees/s.</summary>
        void Jolt(BodyOffset speed) => _torsoSpeed += speed * strength;

        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            var action = _wielder.CanUseHeld ? _wielder.Held.Action : null;
            BodyOffset want = action ? action.Body * strength : default;
            Spring(ref _torso, ref _torsoSpeed, want, torsoFrequency, torsoDamping, dt);
            Spring(ref _head, ref _headSpeed, _torso, headFrequency, headDamping, dt);
            // Running or in the air the legs belong to the gait.
            float still = (_gait ? 1f - _gait.Run : 1f) * (_state.IsGrounded ? 1f : 0f);
            _planted = Mathf.MoveTowards(_planted, still, dt * 8f);
        }

        static void Spring(ref BodyOffset x, ref BodyOffset v, BodyOffset target, float frequency, float damping, float dt)
        {
            float w = 2f * Mathf.PI * frequency;
            v += ((target - x) * (w * w) - v * (2f * damping * w)) * dt;
            x += v * dt;
        }

        // ------------------------------------------------------------------ IBodyPoseSource

        public BodyPose Torso => Pose(_torso, 1f);
        public BodyPose Head => Pose(_head, headTurnShare);

        BodyPose Pose(BodyOffset o, float turnShare)
        {
            Vector3 shift = o.shift;
            shift.y += (HipDrop(-1) + HipDrop(1)) * 0.5f;
            return new BodyPose { Pivot = hips, Shift = shift, Swing = Quaternion.Euler(o.turn), Turn = Quaternion.Euler(o.turn * turnShare) };
        }

        /// <summary>How far ahead of its hip a planted foot is.</summary>
        float FootAhead(int side) =>
            Mathf.Clamp(_torso.stance * (side < 0 ? 0.7f : -0.3f) - _torso.shift.z, -0.8f * legLength, 0.8f * legLength) * _planted;

        float HipDrop(int side)
        {
            float z = FootAhead(side);
            return Mathf.Sqrt(legLength * legLength - z * z) - legLength;
        }

        public void PoseLeg(int side, ref Vector3 pos, ref Quaternion rot)
        {
            float z = FootAhead(side);
            pos += new Vector3(_torso.shift.x, Mathf.Max(0f, _torso.shift.y) + HipDrop(side), _torso.shift.z);
            rot = Quaternion.AngleAxis(-Mathf.Asin(z / legLength) * Mathf.Rad2Deg, Vector3.right) * rot;
        }
    }
}
