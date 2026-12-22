using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>Slow cannon that turns to the nearest character and shoots: something to block. Knock it down and it rests.</summary>
    public class PracticeCannon : MonoBehaviour
    {
        public Projectile[] balls;
        public Transform muzzle;
        [Tooltip("Turned (yaw) toward the character.")]
        public Transform turret;
        public float interval = 2.5f;
        public float range = 9f;
        public float speed = 8f;
        [Tooltip("Turning speed (deg/s).")]
        public float turnSpeed = 90f;

        HitTarget _health;
        float _timer;

        void Awake() => _health = GetComponent<HitTarget>();

        void FixedUpdate()
        {
            if (_health && _health.IsDown) { _timer = 0f; return; }
            BalloonWielder best = null;
            float bestD = range;
            foreach (var w in BalloonWielder.All)
            {
                float d = Vector3.Distance(w.Character.Position, transform.position);
                if (d < bestD) { best = w; bestD = d; }
            }
            if (!best) { _timer = 0f; return; }

            Vector3 to = best.Character.Position - turret.position; to.y = 0f;
            if (to.sqrMagnitude < 0.01f) return;
            Quaternion want = Quaternion.LookRotation(Quaternion.Inverse(turret.parent.rotation) * to); // local: the hit wobble still shows
            turret.localRotation = Quaternion.RotateTowards(turret.localRotation, want, turnSpeed * Time.fixedDeltaTime);
            if ((_timer += Time.fixedDeltaTime) < interval || Vector3.Angle(turret.forward, to) > 10f) return;
            foreach (var b in balls)
            {
                if (!b || b.IsFlying) continue;
                _timer = 0f;
                Vector3 aim = best.Character.Position - muzzle.position;
                b.Launch(null, WeaponKind.None, turret.position, muzzle.position, aim.normalized * speed);
                return;
            }
        }
    }
}
