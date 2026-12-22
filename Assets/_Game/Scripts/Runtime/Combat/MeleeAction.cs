using System.Collections.Generic;
using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Swings (pickaxe, hammer, sword) as a combo: each press does the next of <see cref="swings"/>, the last one is
    /// the finisher; wait too long and it starts over. A swing winds up, strikes along an arc, follows through and
    /// recovers. Hits everything the arc passes, once.
    /// </summary>
    public class MeleeAction : WeaponAction
    {
        [System.Serializable]
        public class Swing
        {
            [Tooltip("Axis the swing turns round, body space. Right = chop down, up = slash across.")]
            public Vector3 arcAxis = Vector3.right;
            [Tooltip("Start and end angle round the axis (0 = weapon points forward). The body's turn comes on top.")]
            public Vector2 arc = new Vector2(-100f, 30f);
            [Tooltip("Roll round the weapon's length, so its hitting side leads.")]
            public float roll;
            [Tooltip("Centre of the arc, from the point between the shoulders.")]
            public Vector3 pivot = new Vector3(0.32f, 0f, 0.05f);
            [Tooltip("Hand distance from the pivot (m).")]
            public float handReach = 0.42f;
            public float windUp = 0.12f, strike = 0.12f, recover = 0.25f;
            [Tooltip("Times the weapon's damage and knockback.")]
            public float power = 1f;
            public BodyOffset windUpBody, strikeBody;
        }

        [Header("Hit")]
        public float damage = 1f;
        [Tooltip("Speed given to what is hit (m/s).")]
        public float knockback = 5f;
        [Tooltip("Part of the weapon that hits, along its local Y (from, to).")]
        public Vector2 hitSpan = new Vector2(0.2f, 0.9f);
        [Tooltip("Thickness of the hit (m). Generous on purpose.")]
        public float hitRadius = 0.25f;
        [Tooltip("The swing sticks this long (s) when it hits something.")]
        public float hitStop = 0.06f;
        [Tooltip("Kick the body gets from a hit (m/s, degrees/s).")]
        public BodyOffset hitJolt = new BodyOffset(new Vector3(0f, 0f, -6f), new Vector3(-900f, 0f, 0f));

        [Header("Combo")]
        public Swing[] swings = { new Swing() };
        [Tooltip("After a swing the next press still continues the combo for this long (s).")]
        public float comboWindow = 0.4f;

        /// <summary>A swing is under way.</summary>
        public bool IsSwinging => _t >= 0f;
        /// <summary>The swing under way, or the last one (0 = first).</summary>
        public int Stage { get; private set; }

        // From the strike on, a press lines up the next swing.
        public override bool IsReady => _t < 0f || (_t >= S.windUp && !_next);

        const float FollowThrough = 0.4f; // share of the recovery spent at the end of the arc; then the next swing may start

        Swing S => swings[Stage];
        float _t = -1f, _freeze, _idle = float.MaxValue;
        bool _next;
        Vector3 _hand, _fromHand;
        Quaternion _rot = Quaternion.identity, _fromRot = Quaternion.identity;
        readonly HashSet<Object> _done = new();
        static readonly Collider[] Found = new Collider[32];

        public override void Tick(BalloonWielder user, bool pressed, bool held, float dt)
        {
            if (_t < 0f)
            {
                _idle += dt;
                if (!pressed) return;
                Begin(_idle <= comboWindow ? Stage + 1 : 0);
            }
            else if (pressed) _next = true;

            if (_freeze > 0f) { _freeze -= dt; return; }
            _t += dt;
            float struck = S.windUp + S.strike;
            if (_t >= S.windUp && _t <= struck) Strike(user);
            if (_next && _t >= struck + S.recover * FollowThrough) Begin(Stage + 1);
            else if (_t > struck + S.recover) { _t = -1f; _idle = 0f; }
        }

        void Begin(int stage)
        {
            Stage = stage % swings.Length;
            _t = _freeze = 0f;
            _next = false;
            _done.Clear();
            _fromHand = _hand; // wind up from wherever the last swing left the weapon
            _fromRot = _rot;
        }

        public override void Cancel()
        {
            _t = -1f;
            _freeze = 0f;
            _next = false;
            _idle = float.MaxValue;
            Stage = 0;
        }

        public override BodyOffset Body
        {
            get
            {
                if (_t < 0f) return default;
                if (_t < S.windUp) return S.windUpBody;
                return _t < S.windUp + S.strike + S.recover * FollowThrough ? S.strikeBody : default;
            }
        }

        public override void Pose(ref Vector3 hand, ref Quaternion rot)
        {
            if (_t >= 0f)
            {
                var s = S;
                float after = (_t - s.windUp - s.strike) / s.recover;
                // Speeds up into the hit, then coasts a little past the end.
                float k = Mathf.Pow(Mathf.Clamp01((_t - s.windUp) / s.strike), 1.6f)
                        + 0.12f * Mathf.SmoothStep(0f, 1f, after / FollowThrough);
                Quaternion turn = Quaternion.AngleAxis(Mathf.LerpUnclamped(s.arc.x, s.arc.y, k), s.arcAxis.normalized);
                Vector3 swingHand = s.pivot + turn * Vector3.forward * s.handReach;
                Quaternion swingRot = turn * Quaternion.AngleAxis(s.roll, Vector3.forward) * Quaternion.Euler(90f, 0f, 0f);
                if (_t < s.windUp)
                {
                    float w = Mathf.SmoothStep(0f, 1f, _t / s.windUp);
                    hand = Vector3.Lerp(_fromHand, swingHand, w);
                    rot = Quaternion.Slerp(_fromRot, swingRot, w);
                }
                else
                {
                    float back = Mathf.SmoothStep(0f, 1f, (after - FollowThrough) / (1f - FollowThrough));
                    hand = Vector3.Lerp(swingHand, hand, back);
                    rot = Quaternion.Slerp(swingRot, rot, back);
                }
            }
            _hand = hand;
            _rot = rot;
        }

        void Strike(BalloonWielder user)
        {
            user.GetWeaponPose(out Vector3 grip, out Quaternion rot);
            Vector3 along = rot * Vector3.up;
            int n = Physics.OverlapCapsuleNonAlloc(grip + along * hitSpan.x, grip + along * hitSpan.y, hitRadius, Found,
                BalloonLayers.Probe(~0), QueryTriggerInteraction.Ignore);
            var me = user.Character;
            float push = knockback * S.power;
            for (int i = 0; i < n; i++)
            {
                var col = Found[i];
                var rb = col.attachedRigidbody;
                if (me.IsSelf(rb) || me.IsPartner(rb) || me.IsRope(col)) continue;
                var target = col.GetComponentInParent<IHittable>();
                bool loose = rb && !rb.isKinematic;
                if (target == null && !loose) continue;
                if (!_done.Add(target != null ? (Object)(target as Component) : rb)) continue;

                Vector3 dir = BalloonCharacter.Flat(col.bounds.center - me.Position, me.BodyTransform.forward);
                Vector3 point = col.bounds.ClosestPoint(grip + along * hitSpan.y);
                if (target != null)
                    target.TakeHit(new Hit { Point = point, Direction = dir, Damage = damage * S.power, Knockback = push, Kind = Weapon.kind, Source = me });
                else // a box: shove it, heavy ones less
                    rb.AddForceAtPosition((dir + Vector3.up * 0.3f) * (push * Mathf.Min(rb.mass, 3f)), point, ForceMode.Impulse);
                if (_freeze <= 0f) user.Jolt(hitJolt * S.power);
                _freeze = hitStop * S.power;
            }
        }
    }
}
