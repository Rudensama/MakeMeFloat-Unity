using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>Staff: a magic bubble round the caster for a while. Shots bounce off it; the partner can hide inside.</summary>
    public class BubbleAction : CastAction
    {
        [Tooltip("Bubble object (1 m wide sphere with a HitBlocker), off until cast.")]
        public HitBlocker bubble;
        public float duration = 3f;
        public float radius = 1.7f;

        public bool IsUp => _left > 0f;

        float _left, _size;
        BalloonWielder _user;

        protected override void Awake()
        {
            base.Awake();
            End();
        }

        protected override void Cast(BalloonWielder user)
        {
            _user = user;
            _left = duration;
            _size = 0.1f;
            bubble.Owner = user.Character;
            bubble.gameObject.SetActive(true);
            Follow();
        }

        public override void Tick(BalloonWielder user, bool pressed, bool held, float dt)
        {
            base.Tick(user, pressed, held, dt);
            if (_left <= 0f) return;
            _left -= dt;
            if (_left <= 0f) { End(); return; }
            _size = Mathf.MoveTowards(_size, _left < 0.15f ? 0.1f : 1f, dt / 0.15f);
            Follow();
        }

        void LateUpdate() { if (_left > 0f) Follow(); }

        void Follow()
        {
            bubble.radius = radius * _size;
            var t = bubble.transform;
            t.SetPositionAndRotation(_user.Character.BodyTransform.position + Vector3.up * 0.35f, Quaternion.identity);
            t.localScale = Vector3.one * (bubble.radius * 2f);
        }

        void End()
        {
            _left = 0f;
            if (bubble) bubble.gameObject.SetActive(false);
        }

        public override void Cancel()
        {
            base.Cancel();
            End();
        }
    }
}
