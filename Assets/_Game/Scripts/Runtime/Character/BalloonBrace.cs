using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Brace (hold): dig in where you stand and resist being dragged, e.g. to hold a dangling
    /// partner. A capped spring to an anchor that rides the ground; you can still shuffle slowly.
    /// </summary>
    public class BalloonBrace : BalloonModule
    {
        [Tooltip("Walking speed multiplier while bracing.")]
        [Range(0f, 1f)] public float braceMoveMultiplier = 0.2f;
        public float braceSpring = 140f;
        public float braceDamping = 18f;
        [Tooltip("Max acceleration the brace can apply. Above this you get dragged anyway.")]
        public float braceMaxAccel = 45f;

        public bool IsBracing { get; private set; }
        /// <summary>Multiplier on walking speed (1 when not bracing).</summary>
        public float SpeedMultiplier => IsBracing ? braceMoveMultiplier : 1f;

        Vector3 _anchor;

        protected override void Register(bool on)
        {
            Step(on, BalloonSteps.Brace, Hold);
            if (!on) IsBracing = false;
        }

        void Hold(float dt)
        {
            var c = Character;
            Rigidbody body = c.body;
            bool want = c.Input.BraceHeld && c.IsGrounded;
            if (want && !IsBracing) _anchor = body.position;
            IsBracing = want;
            if (!IsBracing) return;

            // Anchor rides with the ground (moving platforms).
            _anchor += c.GroundVelocity * dt;

            // Shuffle: the anchor follows deliberate input slowly (10% per 50 Hz step, rate independent).
            if (c.Input.Move.sqrMagnitude > 0.01f)
                _anchor = Vector3.Lerp(_anchor, body.position, 1f - Mathf.Pow(0.9f, dt / 0.02f));

            Vector3 offset = _anchor - body.position;
            offset.y = 0f;
            Vector3 v = body.linearVelocity - c.GroundVelocity; v.y = 0f;
            Vector3 a = Vector3.ClampMagnitude(offset * braceSpring - v * braceDamping, braceMaxAccel);
            body.AddForce(a * c.TotalMass, ForceMode.Force);

            // Dragged far anyway: give up the old spot instead of snapping back.
            if (offset.magnitude > 0.6f) _anchor = body.position;
        }
    }
}
