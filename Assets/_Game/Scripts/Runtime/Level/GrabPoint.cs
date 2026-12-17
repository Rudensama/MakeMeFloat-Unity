using System.Collections.Generic;
using UnityEngine;

namespace MakeMeFloat
{
    public enum GrabKind
    {
        /// <summary>Bar / handle: the character hangs from one point and can swing any way.</summary>
        Handle,
        /// <summary>Pole: grab anywhere along it; the character can only rotate AROUND the pole's axis
        /// (round a standing pole, over and under a lying one). Static / kinematic only.</summary>
        Pole,
    }

    /// <summary>
    /// A place a balloon's hands can grab (see <see cref="BalloonGrab"/>). Put it on level geometry for
    /// platforming (static), on a moving platform (kinematic), or on a box / prop with a Rigidbody for
    /// puzzles: then the character is jointed to that body and drags it around.
    /// The pole axis is this transform's local Y (a Unity cylinder's long axis).
    /// </summary>
    public class GrabPoint : MonoBehaviour
    {
        public GrabKind kind = GrabKind.Handle;
        [Tooltip("Pole only: grabbable span along local Y, in LOCAL units (a Unity cylinder is 2 units tall). 0 = a single point.")]
        public float localLength = 0f;
        [Tooltip("Thickness of the thing held: radius of the bar / pole / knob, in LOCAL units (a Unity cylinder's is 0.5). " +
                 "Hands land on its surface and arm's length is measured from there, so grab props can be as chunky as the art wants.")]
        public float localRadius = 0f;
        [Tooltip("How many characters can hold this point at once.")]
        public int maxGrabbers = 1;
        [Tooltip("Body this point belongs to. Empty = found on the parents; none = fixed in the world.")]
        public Rigidbody body;
        [Tooltip("Solid colliders of the thing being held (a pole's shaft). A character that jumps off passes " +
                 "through them for a moment, so its big head doesn't bonk the bar it was just hanging from.")]
        public Collider[] solidParts;

        public static readonly List<GrabPoint> All = new();
        int _grabbers;

        /// <summary>Fixed in the world or riding a kinematic platform (not a loose physics object).</summary>
        public bool IsStatic => !body || body.isKinematic;
        public Vector3 Axis => transform.up;
        /// <summary>Thickness in world metres.</summary>
        public float Radius { get { Vector3 s = transform.lossyScale; return localRadius * Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.z)); } }
        public bool HasRoom => _grabbers < maxGrabbers;

        void Awake()
        {
            if (!body) body = GetComponentInParent<Rigidbody>();
        }

        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        /// <summary>Nearest grabbable spot to a world position.</summary>
        public Vector3 ClosestPoint(Vector3 world)
        {
            if (kind != GrabKind.Pole || localLength <= 0f) return transform.position;
            Vector3 axis = transform.up;
            float half = localLength * 0.5f * transform.lossyScale.y;
            float t = Mathf.Clamp(Vector3.Dot(world - transform.position, axis), -half, half);
            return transform.position + axis * t;
        }

        public void Acquire() => _grabbers++;
        public void Release() => _grabbers = Mathf.Max(0, _grabbers - 1);

        void OnDrawGizmos()
        {
            Gizmos.color = _grabbers > 0 ? Color.green : new Color(1f, 0.8f, 0.1f);
            if (kind == GrabKind.Pole && localLength > 0f)
            {
                Vector3 h = transform.up * (localLength * 0.5f * transform.lossyScale.y);
                Gizmos.DrawLine(transform.position - h, transform.position + h);
                Gizmos.DrawWireSphere(transform.position - h, 0.05f);
                Gizmos.DrawWireSphere(transform.position + h, 0.05f);
            }
            else Gizmos.DrawWireSphere(transform.position, 0.08f);
        }
    }
}
