using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Walls and steps for the move direction. Walls: the part of the move that pushes into a
    /// non-walkable surface is removed, so you slide along it instead of sticking. Steps: a low
    /// ledge (stair, brick, curb) is stepped onto like a slope. Loose rigidbodies and the partner
    /// are never walls (you push them). Used by <see cref="BalloonLocomotion"/>.
    /// </summary>
    public class BalloonObstacles : BalloonModule
    {
        [Header("Walls")]
        [Tooltip("How far ahead of the body/head to look for a wall in the move direction.")]
        public float wallCheckDistance = 0.1f;

        [Header("Steps")]
        [Tooltip("Walking into a ledge up to this high steps up onto it. Higher needs a jump.")]
        public float maxStepHeight = 0.35f;
        [Tooltip("How far ahead of the body to look for a step.")]
        public float stepCheckDistance = 0.3f;
        [Tooltip("Clears the step by this much (m).")]
        public float stepClearance = 0.04f;

        /// <summary>Input is pushing against a wall (and is redirected along it).</summary>
        public bool IsTouchingWall { get; private set; }
        /// <summary>Horizontal normal of that wall.</summary>
        public Vector3 WallNormal { get; private set; }
        /// <summary>The partner's body or head is right ahead in the move direction.</summary>
        public bool PartnerAhead { get; private set; }
        /// <summary>Climbing a step this physics step.</summary>
        public bool IsStepping { get; private set; }
        /// <summary>Height of the last step taken (m).</summary>
        public float LastStepHeight { get; private set; }

        readonly RaycastHit[] _castHits = new RaycastHit[16];
        readonly Collider[] _stepOverlap = new Collider[16];
        Rigidbody[] _bodies;

        protected override void Awake()
        {
            base.Awake();
            _bodies = new[] { Character.body, Character.head };
        }

        protected override void Register(bool on) { } // called by BalloonLocomotion

        int Mask => Character.Ground ? Character.Ground.ProbeMask : BalloonLayers.Probe(~0);
        float MaxGroundAngle => Character.Ground ? Character.Ground.maxGroundAngle : 55f;

        /// <summary>Input direction -> move direction: steps up a low ledge, else slides along walls.</summary>
        public Vector3 Resolve(Vector3 input, bool floating)
        {
            bool stepping = !floating && TryStepUp(input);
            return stepping ? input : SlideAlongWalls(input);
        }

        /// <summary>Remove the part of the move that pushes into a wall. Two passes handle corners.</summary>
        Vector3 SlideAlongWalls(Vector3 move)
        {
            IsTouchingWall = false;
            PartnerAhead = false;
            for (int pass = 0; pass < 2; pass++)
            {
                if (move.sqrMagnitude < 0.0001f) break;
                bool wall = FindWall(move.normalized, out Vector3 n, out bool partnerHit);
                if (pass == 0) PartnerAhead = partnerHit;
                if (!wall) break;
                float into = Vector3.Dot(move, n);
                if (into >= 0f) break;
                move -= n * into;
                IsTouchingWall = true;
                WallNormal = n;
            }
            return move;
        }

        /// <summary>
        /// A low face blocks the feet, its top is walkable, at most maxStepHeight up, with room for the
        /// body: give just enough upward speed to clear it. Returns true while stepping.
        /// </summary>
        bool TryStepUp(Vector3 move)
        {
            var c = Character;
            IsStepping = false;
            bool onGround = c.IsGrounded || (c.Ground && c.Ground.HasCoyote);
            if (move.sqrMagnitude < 0.01f || !onGround) return false;
            if (c.body.linearVelocity.y > 1.5f) return false; // already rising (jumping / stepping)

            int mask = Mask;
            float maxAngle = MaxGroundAngle;
            var col = c.bodyCollider;
            Vector3 dir = new Vector3(move.x, 0f, move.z).normalized;
            float feet = c.FeetY;
            Vector3 center = c.body.position;
            float r = col.radius;

            // 1) A face right in front of the feet.
            const float probeR = 0.05f;
            Vector3 low = new Vector3(center.x, feet + probeR + 0.02f, center.z);
            int n = Physics.SphereCastNonAlloc(low, probeR, dir, _castHits, r + stepCheckDistance, mask, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue; RaycastHit face = default;
            for (int i = 0; i < n; i++)
            {
                var h = _castHits[i];
                if (h.distance <= 0f || !IsStepSurface(h.collider)) continue;
                if (Vector3.Angle(h.normal, Vector3.up) <= maxAngle) continue; // a slope, walkable anyway
                if (h.distance < best) { best = h.distance; face = h; }
            }
            if (best == float.MaxValue) return false;

            // 2) Its top: look down just past the face.
            Vector3 topProbe = face.point + dir * 0.06f;
            topProbe.y = feet + maxStepHeight + 0.05f;
            n = Physics.RaycastNonAlloc(topProbe, Vector3.down, _castHits, maxStepHeight + 0.05f, mask, QueryTriggerInteraction.Ignore);
            float topY = float.MinValue; bool walkable = false;
            for (int i = 0; i < n; i++)
            {
                var h = _castHits[i];
                if (!IsStepSurface(h.collider)) continue;
                if (h.point.y > topY) { topY = h.point.y; walkable = Vector3.Angle(h.normal, Vector3.up) <= maxAngle; }
            }
            float height = topY - feet;
            if (!walkable || height < 0.02f || height > maxStepHeight) return false;

            // 3) Room for the body on top (no wall or low ceiling there).
            float half = col.height * 0.5f - r;
            Vector3 onTop = new Vector3(center.x, topY + stepClearance + col.height * 0.5f, center.z) + dir * (best + 0.05f);
            int o = Physics.OverlapCapsuleNonAlloc(onTop + Vector3.up * half, onTop - Vector3.up * half, r * 0.9f, _stepOverlap, mask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < o; i++)
                if (IsStepSurface(_stepOverlap[i])) return false;

            // 4) Step: enough upward speed to clear the top under our gravity.
            float need = Mathf.Sqrt(2f * c.EffectiveGravity * (height + stepClearance));
            foreach (var rb in _bodies)
            {
                Vector3 v = rb.linearVelocity;
                if (v.y < need) { v.y = need; rb.linearVelocity = v; }
            }
            IsStepping = true;
            LastStepHeight = height;
            return true;
        }

        bool IsStepSurface(Collider col)
        {
            var rb = col.attachedRigidbody;
            var c = Character;
            return !c.IsSelf(rb) && !c.IsPartner(rb) && !c.IsRope(col); // boxes count: you can step onto a low crate
        }

        bool FindWall(Vector3 dir, out Vector3 normal, out bool partnerHit)
        {
            var c = Character;
            var col = c.bodyCollider;
            int mask = Mask;
            normal = Vector3.zero;
            partnerHit = false;
            float best = float.MaxValue;

            // Body capsule (upright), shrunk a little so the cast starts clear of the wall.
            float r = col.radius * 0.95f;
            float half = Mathf.Max(0f, col.height * 0.5f - col.radius);
            Vector3 center = c.body.transform.TransformPoint(col.center);
            int n = Physics.CapsuleCastNonAlloc(center + Vector3.up * half, center - Vector3.up * half, r, dir, _castHits,
                wallCheckDistance + col.radius * 0.05f, mask, QueryTriggerInteraction.Ignore);
            ConsiderWallHits(n, ref best, ref normal, ref partnerHit);

            // Head sphere: wider than the body, so it usually touches the wall first.
            var hc = c.HeadCollider;
            if (hc)
            {
                float hr = hc.radius * c.head.transform.lossyScale.x;
                n = Physics.SphereCastNonAlloc(c.head.transform.TransformPoint(hc.center), hr * 0.95f, dir, _castHits,
                    wallCheckDistance + hr * 0.05f, mask, QueryTriggerInteraction.Ignore);
                ConsiderWallHits(n, ref best, ref normal, ref partnerHit);
            }
            return best < float.MaxValue;
        }

        void ConsiderWallHits(int count, ref float best, ref Vector3 normal, ref bool partnerHit)
        {
            var c = Character;
            float maxAngle = MaxGroundAngle;
            for (int i = 0; i < count; i++)
            {
                var h = _castHits[i];
                if (h.distance <= 0f) continue; // started overlapping (own colliders)
                var rb = h.collider.attachedRigidbody;
                if (c.IsSelf(rb)) continue;
                if (c.IsPartner(rb)) { partnerHit = true; continue; }
                if (rb && !rb.isKinematic) continue; // pushable things aren't walls
                if (c.IsRope(h.collider)) continue;
                if (Vector3.Angle(h.normal, Vector3.up) <= maxAngle) continue; // walkable slope
                Vector3 flat = new Vector3(h.normal.x, 0f, h.normal.z);
                if (flat.sqrMagnitude < 0.0001f) continue;
                if (h.distance < best) { best = h.distance; normal = flat.normalized; }
            }
        }
    }
}
