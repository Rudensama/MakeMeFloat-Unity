using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Platformer gravity: scaled on the way up, heavier on the way down, v² air resistance into a
    /// terminal fall speed. No air damping (keeps jumps snappy). The float shapes its own descent,
    /// so nothing extra is added while floating. Other components scale it through
    /// <see cref="IGravityModifier"/> (the jump's short hop).
    /// </summary>
    public class BalloonGravity : BalloonModule
    {
        [Tooltip("Multiple of world gravity felt going up. Same jump height, faster rise, short apex.")]
        [Range(0.1f, 4f)] public float gravityScale = 3.2f;
        [Tooltip("Extra gravity while falling (not floating). >1 = comes down faster than it went up.")]
        public float fallGravityMultiplier = 1.5f;
        [Tooltip("Terminal fall speed (m/s), reached through v² air resistance (no hard cap). 0 = no limit.")]
        public float maxFallSpeed = 8f;
        [Tooltip("Air damping on the body. 0 = none (platformer).")]
        public float airDamping = 0f;
        [Tooltip("Small head damping so the head trails and wobbles a little.")]
        public float headAirDamping = 0.3f;

        /// <summary>Downward acceleration felt going up / hovering (positive).</summary>
        public float EffectiveGravity => -Physics.gravity.y * gravityScale;

        Rigidbody[] _bodies;
        IGravityModifier[] _modifiers;

        protected override void Awake()
        {
            base.Awake();
            _modifiers = GetComponents<IGravityModifier>();
            Character.body.linearDamping = airDamping;
            Character.head.linearDamping = headAirDamping;
            _bodies = new[] { Character.body, Character.head };
        }

        protected override void Register(bool on) => Step(on, BalloonSteps.Gravity, Apply);

        void Apply(float dt)
        {
            var c = Character;
            bool floating = c.IsFloating;

            // Fall multiplier only while airborne: on the ground the solver leaves a tiny negative
            // vertical speed, and heavier gravity there would press us into the floor.
            float scale = gravityScale;
            if (!floating && !c.IsGrounded && c.body.linearVelocity.y < 0f) scale *= fallGravityMultiplier;
            foreach (var m in _modifiers) // e.g. short hop when jump is released early
                if (Contracts.IsOn(m)) scale *= m.GravityMultiplier;

            Vector3 extra = Physics.gravity * (scale - 1f);
            c.body.AddForce(extra, ForceMode.Acceleration);
            c.head.AddForce(extra, ForceMode.Acceleration);

            if (maxFallSpeed <= 0f || floating || c.IsGrounded) return;
            foreach (var rb in _bodies)
            {
                Vector3 v = rb.linearVelocity;
                if (v.y >= 0f) continue;
                // Air resistance ~ v²: the fall keeps accelerating, easing into the terminal speed.
                float k = v.y / maxFallSpeed;
                rb.AddForce(Vector3.up * (-Physics.gravity.y * scale * k * k), ForceMode.Acceleration);
                if (v.y < -maxFallSpeed) { v.y = -maxFallSpeed; rb.linearVelocity = v; } // safety (rope yanks)
            }
        }
    }
}
