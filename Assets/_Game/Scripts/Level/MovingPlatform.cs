using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Kinematic platform: eases back and forth along <see cref="travel"/> and/or spins around Y.
    /// Characters standing on it ask <see cref="GetPointVelocity"/> so they ride along instead of sliding off.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class MovingPlatform : MonoBehaviour
    {
        [Tooltip("World-space offset of the far end of the path.")]
        public Vector3 travel = new Vector3(0f, 0f, 6f);
        [Tooltip("Seconds for a full there-and-back. 0 = no translation.")]
        public float period = 6f;
        [Tooltip("Degrees per second around world Y. 0 = no spin.")]
        public float spinSpeed;
        [Range(0f, 1f)] public float phase;

        Rigidbody _rb;
        Vector3 _start;
        Vector3 _velocity;
        Vector3 _angularVelocity;

        void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _rb.isKinematic = true;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
            _start = _rb.position;
        }

        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;

            Vector3 target = _start;
            if (period > 0f)
            {
                float t = (Time.fixedTime / period + phase) * Mathf.PI * 2f;
                target = _start + travel * (0.5f - 0.5f * Mathf.Cos(t));
            }
            _velocity = (target - _rb.position) / dt;
            _rb.MovePosition(target);

            _angularVelocity = Vector3.up * (spinSpeed * Mathf.Deg2Rad);
            if (spinSpeed != 0f)
                _rb.MoveRotation(Quaternion.Euler(0f, spinSpeed * dt, 0f) * _rb.rotation);
        }

        public Vector3 GetPointVelocity(Vector3 worldPoint)
        {
            return _velocity + Vector3.Cross(_angularVelocity, worldPoint - _rb.position);
        }

        void OnDrawGizmosSelected()
        {
            Vector3 from = Application.isPlaying ? _start : transform.position;
            Gizmos.color = Color.cyan;
            Gizmos.DrawLine(from, from + travel);
            Gizmos.DrawWireCube(from + travel, transform.lossyScale);
        }
    }
}
