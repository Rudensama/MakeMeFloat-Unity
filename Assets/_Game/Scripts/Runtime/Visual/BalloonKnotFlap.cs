using System.Collections.Generic;
using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Air flutter on the ragdoll's knot pieces: a sideways push across the travel direction on two beats,
    /// growing with the CHARACTER's speed (the knot's own speed would keep it flapping forever after a stop).
    /// Look only. Needs <see cref="BalloonRagdoll"/> (its Knot limbs).
    /// </summary>
    [DefaultExecutionOrder(61)] // same physics step as the ragdoll (60), after it
    [RequireComponent(typeof(BalloonRagdoll))]
    public class BalloonKnotFlap : MonoBehaviour
    {
        [Tooltip("Sideways push on the knots (m/s² per m/s of the character's speed), like air rushing past. 0 = off.")]
        public float knotFlapStrength = 24f;
        [Tooltip("Flutter beats per second. Near the knot springs' own speed (5-6.5 Hz) it flaps the most.")]
        public float knotFlapFrequency = 6f;
        [Tooltip("Character speed (m/s) above which the flutter stops growing.")]
        public float knotFlapMaxSpeed = 9f;

        struct Knot { public Rigidbody rb; public float seed; }

        readonly List<Knot> _knots = new();
        BalloonRagdoll _ragdoll;
        IBalloonState _state;
        float _time;

        void Awake()
        {
            _ragdoll = GetComponent<BalloonRagdoll>();
            _state = GetComponent<IBalloonState>();
            if (_state == null) { enabled = false; return; }
            var limbs = _ragdoll.limbs;
            for (int i = 0; i < limbs.Count; i++)
            {
                var l = limbs[i];
                // Each piece flutters on its own beat.
                if (l.role == LimbRole.Knot && l.rb && l.joint) _knots.Add(new Knot { rb = l.rb, seed = i * 1.7f });
            }
        }

        void FixedUpdate()
        {
            if (!_ragdoll.isActiveAndEnabled) return; // the limbs are still while the ragdoll is off
            _time += Time.fixedDeltaTime;
            if (knotFlapStrength <= 0f) return;
            Vector3 v = _state.Velocity;
            float speed = v.magnitude;
            if (speed < 0.3f) return;
            Vector3 dir = v / speed;
            Vector3 p1 = Vector3.Cross(dir, Mathf.Abs(dir.y) > 0.9f ? Vector3.right : Vector3.up).normalized;
            Vector3 p2 = Vector3.Cross(dir, p1);
            float w = 2f * Mathf.PI * knotFlapFrequency;
            float a = knotFlapStrength * Mathf.Min(speed, knotFlapMaxSpeed);
            foreach (var k in _knots)
                k.rb.AddForce((p1 * Mathf.Sin(w * _time + k.seed)
                             + p2 * (0.6f * Mathf.Sin(w * 1.31f * _time + k.seed * 2.3f))) * a, ForceMode.Acceleration);
        }
    }
}
