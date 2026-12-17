using System;
using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Jump: buffered press, coyote time (from the ground sensor), variable height (release early =
    /// short hop). Launch speed is solved from <see cref="jumpHeight"/> under the character's gravity,
    /// so the float can promise it always beats a max jump. While rising, the rope's pull on the
    /// head is cancelled so jump height doesn't depend on how the rope lies.
    /// Mid-air jumps are allowed by any <see cref="IAirJumpSource"/> (grab on a bar); the jump-cut is
    /// handed to <see cref="BalloonGravity"/> as an <see cref="IGravityModifier"/>.
    /// </summary>
    public class BalloonJump : BalloonModule, IGravityModifier
    {
        [Tooltip("Max jump: how high the feet rise above take-off. Launch speed is solved from this.")]
        public float jumpHeight = 2.15f; // tile levels: clears a 0.5-tile (2 m) ledge
        [Tooltip("Multiplier on the solved jump height. Leave at 1 (the rope's drag is cancelled by jumpIgnoresRopeWeight).")]
        public float jumpRopeCompensation = 1f;
        [Tooltip("Jump buffer: a press this long before landing still jumps on touchdown.")]
        public float jumpBufferTime = 0.15f;
        [Tooltip("After a jump, ignore the ground this long so coyote time can't re-arm (no double jumps).")]
        public float jumpGroundLockout = 0.15f;
        [Tooltip("Gravity multiplier while still rising after the button is released (short hop on a tap).")]
        public float jumpCutGravityMultiplier = 1.5f;

        [Header("Rope assist")]
        [Tooltip("While rising, cancel the rope's downward pull on the head (only while the partner isn't hanging off us).")]
        public bool jumpIgnoresRopeWeight = true;
        [Tooltip("Most downward rope pull (N) the assist cancels.")]
        public float jumpRopeAssistMax = 200f;
        [Tooltip("While airborne from a jump, cancel the slack rope's sideways drag on the head.")]
        public bool jumpIgnoresRopeSideDrag = true;
        [Tooltip("Rope stretch ratio up to which side drag is fully cancelled...")]
        public float sideDragSlackStretch = 1.05f;
        [Tooltip("...fading out by this stretch ratio: a taut rope still yanks you.")]
        public float sideDragTautStretch = 1.15f;

        /// <summary>A jump was launched.</summary>
        public event Action Jumped;

        /// <summary>Launch speed that reaches exactly <see cref="jumpHeight"/>.</summary>
        public float JumpVelocity { get; private set; }
        /// <summary>Rising in our own jump (not a float).</summary>
        public bool IsRising { get; private set; }
        /// <summary>Airborne from our own jump (until landing).</summary>
        public bool IsAirborne { get; private set; }
        /// <summary>Jumps performed so far.</summary>
        public int JumpCount { get; private set; }
        /// <summary>Gravity multiplier this step (jump-cut: short hop when the button is released early).</summary>
        public float GravityMultiplier { get; private set; } = 1f;
        /// <summary>Something on the character allows a jump in mid-air right now.</summary>
        public bool AirJumpAllowed
        {
            get
            {
                foreach (var s in _airJump) if (Contracts.IsOn(s) && s.AllowsAirJump) return true;
                return false;
            }
        }
        /// <summary>Can jump right now.</summary>
        public bool CanJump => AirJumpAllowed || (Character.Ground && Character.Ground.HasCoyote);

        float IGravityModifier.GravityMultiplier => GravityMultiplier;

        float _bufferTimer;
        Rigidbody[] _bodies;
        IAirJumpSource[] _airJump = new IAirJumpSource[0];

        protected override void Awake()
        {
            base.Awake();
            _airJump = GetComponents<IAirJumpSource>();
            _bodies = new[] { Character.body, Character.head };
            JumpVelocity = SolveLaunchSpeed(jumpHeight * jumpRopeCompensation);
        }

        void OnValidate()
        {
            if (Application.isPlaying && Character) JumpVelocity = SolveLaunchSpeed(jumpHeight * jumpRopeCompensation);
        }

        protected override void Register(bool on)
        {
            Step(on, BalloonSteps.JumpState, UpdateState);
            Step(on, BalloonSteps.Jump, Launch);
        }

        /// <summary>Before gravity: jump-cut, and the rope assists while in our own jump.</summary>
        void UpdateState(float dt)
        {
            var c = Character;
            bool floating = c.IsFloating;
            var partner = c.partner;
            GravityMultiplier = 1f;

            if (IsRising)
            {
                if (floating || c.body.linearVelocity.y <= 0f) IsRising = false;
                else if (!c.Input.JumpHeld) GravityMultiplier = jumpCutGravityMultiplier;
            }

            // Jumping together counts too: the rope's weight is shared, not a hanging partner.
            if (IsRising && jumpIgnoresRopeWeight && c.tube && (!partner || partner.IsGrounded || (partner.Jump && partner.Jump.IsRising)))
            {
                Vector3 load = c.tube.ForceOnHead(c);
                if (load.y < 0f) c.head.AddForce(Vector3.up * Mathf.Min(-load.y, jumpRopeAssistMax), ForceMode.Force);
            }

            if (!IsAirborne) return;
            bool suppressed = c.Ground && c.Ground.IsSuppressed;
            if ((c.IsGrounded && !suppressed) || floating) IsAirborne = false;
            else if (jumpIgnoresRopeSideDrag && c.tube && (!partner || partner.IsGrounded || (partner.Jump && partner.Jump.IsAirborne)))
            {
                float slack = 1f - Mathf.InverseLerp(sideDragSlackStretch, sideDragTautStretch, c.tube.StretchRatio);
                Vector3 side = c.tube.ForceOnHead(c); side.y = 0f;
                if (slack > 0f) c.head.AddForce(-side * slack, ForceMode.Force);
            }
        }

        void Launch(float dt)
        {
            var c = Character;
            if (c.ConsumePress(BalloonButtons.Jump)) _bufferTimer = jumpBufferTime;
            bool wanted = _bufferTimer > 0f;
            if (wanted) _bufferTimer -= dt;
            if (!wanted || c.IsFloating || !CanJump) return;

            JumpCount++;
            _bufferTimer = 0f;
            if (c.Ground)
            {
                c.Ground.ConsumeCoyote();
                c.Ground.SuppressFor(jumpGroundLockout);
            }
            IsRising = true;
            IsAirborne = true;

            foreach (var rb in _bodies)
            {
                Vector3 v = rb.linearVelocity;
                v.y = Mathf.Max(v.y, 0f) + JumpVelocity;
                rb.linearVelocity = v;
            }
            Jumped?.Invoke();
        }

        /// <summary>Rise height for a launch speed under our gravity and damping, stepped like PhysX.</summary>
        public float SimulateRise(float launchSpeed)
        {
            var gravity = GetComponent<BalloonGravity>(); // also before Awake (OnValidate, solve)
            float g = gravity ? gravity.EffectiveGravity : -Physics.gravity.y;
            float airDamping = gravity ? gravity.airDamping : 0f;
            float dt = Time.fixedDeltaTime, damp = 1f / (1f + airDamping * dt);
            float v = launchSpeed, y = 0f;
            for (int i = 0; i < 2000 && v > 0f; i++)
            {
                v = (v - g * dt) * damp;
                if (v > 0f) y += v * dt;
            }
            return y;
        }

        float SolveLaunchSpeed(float height)
        {
            float lo = 0f, hi = 40f;
            for (int i = 0; i < 40; i++)
            {
                float mid = (lo + hi) * 0.5f;
                if (SimulateRise(mid) < height) lo = mid; else hi = mid;
            }
            return (lo + hi) * 0.5f;
        }
    }
}
