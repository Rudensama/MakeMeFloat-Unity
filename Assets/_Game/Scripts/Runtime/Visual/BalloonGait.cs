using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Cartoon walk cycle clock and leg poses. Look only. Planted-foot gait: each leg spends half a
    /// cycle in stance (foot fixed on the ground, sliding back at body speed) and half in swing
    /// (lift, arc forward, flick). Cadence is constant; step length scales with speed.
    /// Read by <see cref="BalloonRagdoll"/> (legs), <see cref="BalloonArmPose"/> (arm swing) and
    /// <see cref="BalloonFootDust"/> (footfalls). Reads motion through <see cref="IBalloonState"/>.
    /// </summary>
    [DefaultExecutionOrder(55)] // after the visual rig (50), before the ragdoll (60) and dust (70)
    public class BalloonGait : MonoBehaviour
    {
        [Tooltip("Distance the body travels while one foot is planted, at full run speed (m). " +
                 "Cadence = moveSpeed / (2 x this): longer steps = slower legs.")]
        public float stepLength = 1f;
        [Tooltip("Share of the foot's travel the hip (leg root) follows: 0.5 = half way toward the foot.")]
        [Range(0f, 0.9f)] public float hipFollow = 0.5f;
        [Tooltip("Max the hip drops to keep a planted foot on the ground at the ends of the stride (m).")]
        public float maxHipDrop = 0.15f;
        [Tooltip("How high each foot lifts while it swings forward (m).")]
        public float strideLift = 0.16f;
        [Tooltip("Cartoon flick: kick back at toe-off, reach forward before landing (degrees).")]
        public float swingFlick = 45f;
        [Tooltip("Legs turn outward a little while swinging forward (degrees).")]
        public float legSplay = 12f;
        [Tooltip("...and step out sideways this far (m).")]
        public float splayReach = 0.03f;
        [Tooltip("Foot swells by this much while it's in the air (0.45 = 145% long).")]
        public float footPeakScale = 0.45f;
        [Tooltip("Width/height growth relative to length growth (foot bone sits at the heel, length = bone Y).")]
        public float footWidthBoost = 1.3f;
        [Tooltip("Feet trail back while airborne (degrees).")]
        public float airLegTrail = 25f;

        /// <summary>Gait phase (radians). A foot plants each time it passes a multiple of pi: left on even, right on odd.</summary>
        public float Phase { get; private set; }
        /// <summary>0..1, how fast the legs are running (0 standing or airborne).</summary>
        public float Run { get; private set; }
        /// <summary>0..1, eased "in the air" amount.</summary>
        public float AirBlend { get; private set; }
        /// <summary>Index of the current half-cycle: changes on every footfall (even = left foot).</summary>
        public int StepIndex => Mathf.FloorToInt(Phase / Mathf.PI);

        IBalloonState _c;

        void Awake()
        {
            _c = GetComponent<IBalloonState>();
            if (_c == null) enabled = false;
        }

        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            Vector3 v = _c.Velocity - _c.GroundVelocity; v.y = 0f;
            AirBlend = Mathf.MoveTowards(AirBlend, _c.IsGrounded ? 0f : 1f, dt * 6f);

            float moveSpeed = Mathf.Max(0.1f, _c.MoveSpeed);
            Run = Mathf.Clamp01(v.magnitude / moveSpeed) * (1f - AirBlend);
            // Constant cadence; step length scales with speed (PoseLeg), so a planted foot moves back
            // exactly as fast as the body moves forward. Eases to a stop at a standstill.
            float cadence = _c.MoveSpeed / (2f * Mathf.Max(0.1f, stepLength));
            float phase = Phase + cadence * 2f * Mathf.PI * dt * Mathf.Clamp01(Run * 6f);
            if (Run < 0.02f) phase = Mathf.MoveTowards(phase, Mathf.Round(phase / Mathf.PI) * Mathf.PI, dt * 6f); // feet together
            Phase = phase;
        }

        /// <summary>
        /// Pose of one leg this step, in the body's frame: hip offset, rotation, and foot length scale.
        /// <paramref name="side"/> -1 = left, +1 = right. <paramref name="legLength"/> = hip height above the sole.
        /// </summary>
        public void PoseLeg(int side, float legLength, out Vector3 pos, out Quaternion rot, out float footScale)
        {
            float run = Run;
            // Each leg runs its own cycle (half a cycle apart): first half STANCE, second half SWING.
            float ph = Phase + (side < 0 ? 0f : Mathf.PI);
            float p = Mathf.Repeat(ph / (2f * Mathf.PI), 1f);
            float S = stepLength * run;          // foot travel relative to the body this stance
            float L = legLength;
            float footZ, footY, flick = 0f, airborne = 0f;
            if (p < 0.5f)
            {
                // Stance: foot planted, slides back under the body as fast as the body moves forward.
                float u = p / 0.5f;
                footZ = S * (0.5f - u);
                footY = 0f;
            }
            else
            {
                // Swing: lift and arc forward (eased), kick back at toe-off, reach forward before landing.
                float u = (p - 0.5f) / 0.5f;
                float e = u * u * (3f - 2f * u);
                footZ = S * (e - 0.5f);
                airborne = Mathf.Sin(Mathf.PI * u);
                footY = strideLift * run * airborne;
                flick = -swingFlick * run * Mathf.Sin(2f * Mathf.PI * u);
            }

            // Hip follows the foot part of the way, and drops so the (rigid) leg still reaches a planted foot.
            float hz = hipFollow * footZ;
            float dz = Mathf.Clamp(footZ - hz, -0.95f * L, 0.95f * L);
            float hy = Mathf.Clamp(footY + Mathf.Sqrt(L * L - dz * dz) - L, -maxHipDrop, strideLift);
            float pitch = Mathf.Atan2(dz, Mathf.Max(0.01f, L + hy - footY)) * Mathf.Rad2Deg + flick;

            float trail = -airLegTrail * AirBlend * (_c.IsFloating ? 0.5f : 1f);
            float splay = legSplay * run * airborne;
            // Forward swing = rotation about the body's -X (feet hang below their pivot).
            rot = Quaternion.AngleAxis(splay * side, Vector3.forward) * Quaternion.AngleAxis(-(pitch + trail), Vector3.right);
            pos = new Vector3(splayReach * run * airborne * side, hy, hz);
            footScale = 1f + footPeakScale * run * airborne; // swells in the air, back to normal on landing
        }

        /// <summary>Foot bone scale for a length scale: across the bone only (never along it, or the shoe sinks into the floor).</summary>
        public Vector3 FootBoneScale(Vector3 restScale, float footScale)
        {
            float wide = 1f + (footScale - 1f) * footWidthBoost;
            return Vector3.Scale(restScale, new Vector3(wide, 1f, footScale));
        }
    }
}
