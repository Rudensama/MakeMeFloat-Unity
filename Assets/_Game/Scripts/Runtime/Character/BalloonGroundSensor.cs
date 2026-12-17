using System;
using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Ground probe: grounded state, ground normal / velocity (moving platforms ride along),
    /// coyote time, and the frictionless airborne material swap. Its mask is shared by every
    /// movement probe (walls, steps).
    /// </summary>
    public class BalloonGroundSensor : BalloonModule
    {
        public LayerMask groundMask = ~0;
        public float groundCheckExtra = 0.15f;
        [Tooltip("Steeper than this is a wall, not ground.")]
        public float maxGroundAngle = 55f;
        [Tooltip("Coyote time: you can still jump this long after walking off an edge.")]
        public float coyoteTime = 0.12f;
        [Tooltip("Swapped onto body and head while airborne (zero friction) so walls don't eat jumps.")]
        public PhysicsMaterial airborneMaterial;

        /// <summary>Touched down. Argument: fall speed at impact (m/s, positive).</summary>
        public event Action<float> Landed;

        public bool IsGrounded { get; private set; }
        public Vector3 GroundNormal { get; private set; } = Vector3.up;
        /// <summary>Velocity of whatever we stand on (moving platform, seesaw, partner's head...).</summary>
        public Vector3 GroundVelocity { get; private set; }
        /// <summary>Feet height the last time we stood on something.</summary>
        public float LastGroundY { get; private set; }
        /// <summary>Grounded, or within coyote time of it.</summary>
        public bool HasCoyote => _coyoteTimer > 0f;
        /// <summary>Ground is being ignored (just jumped).</summary>
        public bool IsSuppressed => _suppressTimer > 0f;
        /// <summary>Gameplay probe mask (model-only layers removed).</summary>
        public int ProbeMask { get; private set; }

        float _coyoteTimer, _suppressTimer, _fallSpeed;
        Collider _groundCollider, _cachedPlatformCollider;
        Vector3 _groundPoint;
        MovingPlatform _cachedPlatform;
        bool _materialsCached, _airMaterialOn;
        PhysicsMaterial _bodyGroundMaterial, _headGroundMaterial;

        /// <summary>Ignore the ground for <paramref name="seconds"/> (a fresh jump must not re-arm coyote time).</summary>
        public void SuppressFor(float seconds) => _suppressTimer = seconds;
        /// <summary>Use up coyote time (a jump took it).</summary>
        public void ConsumeCoyote() => _coyoteTimer = 0f;

        protected override void Awake()
        {
            base.Awake();
            ProbeMask = BalloonLayers.Probe(groundMask);
            LastGroundY = Character.FeetY;
        }

        void OnValidate() => ProbeMask = BalloonLayers.Probe(groundMask);

        protected override void Register(bool on) => Step(on, BalloonSteps.Ground, Sense);

        void Sense(float dt)
        {
            var c = Character;
            bool was = IsGrounded;
            float vy = c.body.linearVelocity.y;
            Probe(dt);
            ApplyContactMaterial();

            if (!IsGrounded) _fallSpeed = Mathf.Max(_fallSpeed, -vy);
            else if (!was) { Landed?.Invoke(_fallSpeed); _fallSpeed = 0f; }
        }

        void Probe(float dt)
        {
            var c = Character;
            var col = c.bodyCollider;
            float radius = col.radius * 0.9f;
            float halfHeight = col.height * 0.5f;
            Vector3 origin = c.body.transform.TransformPoint(col.center);
            float castDist = halfHeight - radius + groundCheckExtra;

            IsGrounded = false;
            GroundNormal = Vector3.up;

            var hits = Physics.SphereCastAll(origin, radius, Vector3.down, castDist, ProbeMask, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            foreach (var h in hits)
            {
                if (h.distance <= 0f) continue; // overlapping at start (usually our own colliders)
                if (c.IsSelf(h.collider.attachedRigidbody) || c.IsRope(h.collider)) continue;
                if (Vector3.Angle(h.normal, Vector3.up) > maxGroundAngle) continue;
                if (h.distance < best)
                {
                    best = h.distance;
                    IsGrounded = true;
                    GroundNormal = h.normal;
                    _groundCollider = h.collider;
                    _groundPoint = h.point;
                }
            }

            // Just jumped: the floor is still within reach for a few steps. Don't count it, or coyote
            // time re-arms and you get a double jump.
            if (_suppressTimer > 0f)
            {
                _suppressTimer -= dt;
                IsGrounded = false;
            }

            GroundVelocity = IsGrounded ? SampleGroundVelocity() : Vector3.zero;
            if (IsGrounded)
            {
                _coyoteTimer = coyoteTime;
                LastGroundY = c.FeetY;
            }
            else if (_coyoteTimer > 0f) _coyoteTimer -= dt;
        }

        /// <summary>Airborne: frictionless body and head, so running into a wall mid-jump slides along it.</summary>
        void ApplyContactMaterial()
        {
            if (!airborneMaterial) return;
            var c = Character;
            if (!_materialsCached)
            {
                _materialsCached = true;
                _bodyGroundMaterial = c.bodyCollider.sharedMaterial;
                _headGroundMaterial = c.HeadCollider ? c.HeadCollider.sharedMaterial : null;
            }
            bool air = !IsGrounded;
            if (air == _airMaterialOn) return;
            _airMaterialOn = air;
            c.bodyCollider.sharedMaterial = air ? airborneMaterial : _bodyGroundMaterial;
            if (c.HeadCollider) c.HeadCollider.sharedMaterial = air ? airborneMaterial : _headGroundMaterial;
        }

        Vector3 SampleGroundVelocity()
        {
            if (_groundCollider != _cachedPlatformCollider)
            {
                _cachedPlatformCollider = _groundCollider;
                _cachedPlatform = _groundCollider.GetComponentInParent<MovingPlatform>();
            }
            if (_cachedPlatform) return _cachedPlatform.GetPointVelocity(_groundPoint);

            var rb = _groundCollider.attachedRigidbody;
            if (rb && !rb.isKinematic) return rb.GetPointVelocity(_groundPoint);
            return Vector3.zero;
        }
    }
}
