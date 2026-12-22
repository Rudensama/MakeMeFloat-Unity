using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>Wand: throws a fireball the way the character faces. The balls are built into the prefab and reused.</summary>
    public class FireballAction : CastAction
    {
        public Projectile[] balls;
        [Tooltip("Where the ball leaves the weapon, along its local Y (m).")]
        public float tip = 0.6f;
        public float speed = 13f;

        protected override void Cast(BalloonWielder user)
        {
            Projectile ball = null;
            foreach (var b in balls) if (b && !b.IsFlying) { ball = b; break; }
            if (!ball) return;
            user.GetWeaponPose(out Vector3 grip, out Quaternion rot);
            Vector3 dir = user.Character.BodyTransform.forward;
            // Start at the chest and sweep to the tip, so a wall right in front is hit and not skipped.
            Vector3 from = user.ShoulderWorld;
            Vector3 to = grip + rot * Vector3.up * tip;
            ball.Launch(user.Character, Weapon.kind, from, to, dir * speed);
        }
    }
}
