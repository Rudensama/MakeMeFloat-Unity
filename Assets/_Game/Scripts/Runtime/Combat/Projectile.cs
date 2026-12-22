using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// A flying ball (fireball, cannonball). Moved by script with a swept test, so it never skips through things.
    /// Bounces off <see cref="HitBlocker"/>s. Lives inactive in its shooter's prefab and is reused.
    /// Passes the rope and the characters of the pair that shot it.
    /// </summary>
    public class Projectile : MonoBehaviour
    {
        public float radius = 0.25f;
        public float damage = 1f;
        public float knockback = 6f;
        public float lifetime = 2.5f;
        [Tooltip("On impact the ball swells to this size and is gone.")]
        public float popScale = 2.2f;
        public float popTime = 0.14f;

        public bool IsFlying => gameObject.activeSelf;
        public BalloonCharacter Owner { get; private set; }

        Vector3 _velocity, _baseScale;
        float _life, _pop;
        WeaponKind _kind;
        Transform _home;
        HitTarget _shooter; // a level cannon: its own balls pass it until they are bounced back
        bool _ready;
        static readonly RaycastHit[] Hits = new RaycastHit[32];

        void Prepare()
        {
            if (_ready) return;
            _ready = true;
            _home = transform.parent;
            _shooter = GetComponentInParent<HitTarget>(true);
            _baseScale = transform.localScale;
        }

        /// <summary>Fly from <paramref name="muzzle"/>. The stretch from <paramref name="from"/> to there is checked first.</summary>
        public void Launch(BalloonCharacter owner, WeaponKind kind, Vector3 from, Vector3 muzzle, Vector3 velocity)
        {
            Prepare();
            Owner = owner;
            _kind = kind;
            _velocity = velocity;
            _life = lifetime;
            _pop = 0f;
            transform.SetParent(null, true);
            transform.localScale = _baseScale;
            transform.position = from;
            gameObject.SetActive(true);
            Move(muzzle - from);
        }

        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            if (_pop > 0f)
            {
                _pop -= dt;
                transform.localScale = _baseScale * Mathf.Lerp(popScale, 1f, _pop / popTime);
                if (_pop <= 0f) Finish();
                return;
            }
            if ((_life -= dt) <= 0f) { Pop(); return; }
            Move(_velocity * dt);
        }

        void Move(Vector3 step)
        {
            Vector3 a = transform.position;
            float dist = step.magnitude;
            if (dist < 1e-5f) return;
            Vector3 dir = step / dist;

            foreach (var b in HitBlocker.All)
            {
                if (SamePair(b.Owner) || !b.Blocks(a, a + step, radius, out Vector3 n)) continue;
                // Straight back at the shooter, not off at an angle: easier to use, reads better.
                _velocity = -_velocity;
                Owner = b.Owner;
                _life = lifetime;
                b.OnBlocked();
                return;
            }

            int count = Physics.SphereCastNonAlloc(a, radius, dir, Hits, dist, BalloonLayers.Probe(~0), QueryTriggerInteraction.Ignore);
            int best = -1;
            for (int i = 0; i < count; i++)
            {
                if (Passes(Hits[i].collider)) continue;
                if (best < 0 || Hits[i].distance < Hits[best].distance) best = i;
            }
            if (best < 0) { transform.position = a + step; return; }

            var h = Hits[best];
            transform.position = a + dir * h.distance;
            Vector3 point = h.distance > 0f ? h.point : a;
            Vector3 push = _velocity.normalized;
            var target = h.collider.GetComponentInParent<IHittable>();
            var rb = h.rigidbody;
            if (target != null)
                target.TakeHit(new Hit { Point = point, Direction = push, Damage = damage, Knockback = knockback, Kind = _kind, Source = Owner });
            else if (rb && !rb.isKinematic)
                rb.AddForceAtPosition(push * (knockback * Mathf.Min(rb.mass, 3f)), point, ForceMode.Impulse);
            Pop();
        }

        bool SamePair(BalloonCharacter c) => c && Owner && (c == Owner || c == Owner.partner);

        bool Passes(Collider c)
        {
            if (c.GetComponentInParent<BalloonTube>()) return true;
            if (!Owner) return _shooter && c.transform.IsChildOf(_shooter.transform);
            var rb = c.attachedRigidbody;
            return Owner.IsSelf(rb) || Owner.IsPartner(rb);
        }

        void Pop() => _pop = popTime;

        void Finish()
        {
            gameObject.SetActive(false);
            if (_home) transform.SetParent(_home, true);
            else Destroy(gameObject); // its shooter is gone
        }
    }
}
