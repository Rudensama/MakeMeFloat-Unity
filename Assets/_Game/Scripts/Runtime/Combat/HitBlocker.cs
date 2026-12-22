using System.Collections.Generic;
using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Bounces projectiles while enabled: a shield face (round, blocks from its +Z side) or a bubble (from
    /// outside only, so you can shoot out of it). Never blocks shots from its owner's own pair.
    /// </summary>
    public class HitBlocker : MonoBehaviour
    {
        public enum Shape { Face, Bubble }
        public Shape shape = Shape.Face;
        public float radius = 0.6f;
        /// <summary>Who is blocking; a bounced shot becomes theirs.</summary>
        public BalloonCharacter Owner { get; set; }

        /// <summary>A shot just bounced off.</summary>
        public event System.Action Blocked;
        internal void OnBlocked() => Blocked?.Invoke();

        public static readonly List<HitBlocker> All = new();
        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        /// <summary>Does a ball of radius <paramref name="r"/> moving a → b run into this? Gives the bounce normal.</summary>
        public bool Blocks(Vector3 a, Vector3 b, float r, out Vector3 normal)
        {
            Vector3 centre = transform.position;
            if (shape == Shape.Bubble)
            {
                normal = (b - centre).normalized;
                return (a - centre).magnitude > radius && (b - centre).magnitude <= radius + r && Vector3.Dot(b - a, normal) < 0f;
            }
            normal = transform.forward;
            if (Vector3.Dot(b - a, normal) >= 0f) return false;
            float da = Vector3.Dot(a - centre, normal), db = Vector3.Dot(b - centre, normal);
            if (da < -0.1f || db > r) return false; // came from behind / not there yet
            return Vector3.ProjectOnPlane(b - centre, normal).magnitude <= radius + r;
        }
    }
}
