using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>Base for magic weapons: press = thrust the weapon forward, then cast its one spell; then a cooldown.</summary>
    public abstract class CastAction : WeaponAction
    {
        [Tooltip("Time (s) between casts.")]
        public float cooldown = 0.6f;
        [Tooltip("Press to spell (s).")]
        public float castTime = 0.1f;
        public float recoverTime = 0.2f;
        [Tooltip("Hand position at the cast, from the point between the shoulders.")]
        public Vector3 castHand = new Vector3(0.28f, 0f, 0.45f);
        public Vector3 castEuler = new Vector3(75f, 0f, 0f);

        [Header("Body")]
        public BodyOffset windUpBody = new BodyOffset(new Vector3(0f, 0.03f, -0.1f), new Vector3(-14f, 30f, 0f), 0.15f);
        public BodyOffset castBody = new BodyOffset(new Vector3(0f, 0f, 0.14f), new Vector3(14f, -28f, 0f), 0.3f);
        [Tooltip("Kick the body gets as the spell goes off (m/s, degrees/s).")]
        public BodyOffset castJolt;

        public override bool IsReady => _t < 0f && Time.fixedTime >= _readyAt;

        float _t = -1f, _readyAt; // a time, so it also recharges lying on the floor
        bool _cast;

        public override void Tick(BalloonWielder user, bool pressed, bool held, float dt)
        {
            if (_t < 0f)
            {
                if (!pressed || !IsReady) return;
                _t = 0f;
                _cast = false;
            }
            _t += dt;
            if (!_cast && _t >= castTime)
            {
                _cast = true;
                _readyAt = Time.fixedTime + cooldown;
                Cast(user);
                user.Jolt(castJolt);
            }
            if (_t > castTime + recoverTime) _t = -1f;
        }

        protected abstract void Cast(BalloonWielder user);

        public override void Cancel() => _t = -1f;

        public override BodyOffset Body => _t < 0f ? default : _t < castTime ? windUpBody : _t < castTime + recoverTime * 0.7f ? castBody : default;

        public override void Pose(ref Vector3 hand, ref Quaternion rot)
        {
            if (_t < 0f) return;
            float k = _t < castTime ? _t / castTime : 1f - (_t - castTime) / recoverTime;
            k = Mathf.SmoothStep(0f, 1f, k);
            hand = Vector3.Lerp(hand, castHand, k);
            rot = Quaternion.Slerp(rot, Quaternion.Euler(castEuler), k);
        }
    }
}
