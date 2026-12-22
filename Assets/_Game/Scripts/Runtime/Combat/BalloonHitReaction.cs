using System;
using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>A character that gets hit is knocked back (bracing resists). No health: listen to <see cref="WasHit"/> for that.</summary>
    [RequireComponent(typeof(BalloonCharacter))]
    public class BalloonHitReaction : MonoBehaviour, IHittable
    {
        [Tooltip("Upward part of the knock, as a share of the push.")]
        public float lift = 0.45f;
        [Tooltip("Share of the knock that gets through while bracing.")]
        public float bracedShare = 0.3f;
        [Tooltip("Can't be hit again for this long (s).")]
        public float safeTime = 0.4f;

        public event Action<Hit> WasHit;

        BalloonCharacter _c;
        float _safeUntil;

        void Awake() => _c = GetComponent<BalloonCharacter>();

        public void TakeHit(in Hit hit)
        {
            if (Time.fixedTime < _safeUntil) return;
            _safeUntil = Time.fixedTime + safeTime;
            float speed = hit.Knockback * (_c.Brace && _c.Brace.IsBracing ? bracedShare : 1f);
            Vector3 kick = (BalloonCharacter.Flat(hit.Direction, Vector3.zero) + Vector3.up * lift) * speed;
            _c.body.AddForce(kick, ForceMode.VelocityChange);
            _c.head.AddForce(kick, ForceMode.VelocityChange);
            WasHit?.Invoke(hit);
        }
    }
}
