using System;
using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>Something with health to fight: rocks when hit, falls flat at zero, gets back up after a while (practice dummy, cannon).</summary>
    public class HitTarget : MonoBehaviour, IHittable
    {
        public float health = 3f;
        [Tooltip("Seconds lying down before it stands up again with full health. 0 = stays down.")]
        public float getUpAfter = 2.5f;
        [Tooltip("Tilted by hits; pivot at its foot.")]
        public Transform visual;

        public event Action<Hit> WasHit;
        public event Action<Hit> Defeated;

        public float Health { get; private set; }
        public bool IsDown { get; private set; }

        Collider[] _solid;
        Vector3 _axis = Vector3.right; // world tilt axis
        Quaternion _rest;
        float _angle, _speed, _downTime;

        void Awake()
        {
            Health = health;
            _solid = GetComponentsInChildren<Collider>();
            if (visual) _rest = visual.localRotation;
        }

        public void TakeHit(in Hit hit)
        {
            if (IsDown) return;
            Health -= hit.Damage;
            Vector3 dir = hit.Direction; dir.y = 0f;
            if (dir.sqrMagnitude > 0.001f) _axis = Vector3.Cross(Vector3.up, dir.normalized);
            _speed += 500f;
            WasHit?.Invoke(hit);
            if (Health > 0f) return;
            IsDown = true;
            _downTime = 0f;
            foreach (var c in _solid) c.enabled = false;
            Defeated?.Invoke(hit);
        }

        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            if (IsDown && getUpAfter > 0f && (_downTime += dt) >= getUpAfter)
            {
                IsDown = false;
                Health = health;
                foreach (var c in _solid) c.enabled = true;
            }
            // Springy tilt: back upright, or down flat.
            float target = IsDown ? 85f : 0f;
            _speed += ((target - _angle) * 220f - _speed * 9f) * dt;
            _angle += _speed * dt;
            if (_angle > 88f) { _angle = 88f; _speed *= -0.3f; } // bump on the floor
            if (visual)
                visual.rotation = Quaternion.AngleAxis(_angle, _axis) * (visual.parent ? visual.parent.rotation : Quaternion.identity) * _rest;
        }
    }
}
