using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>Shield: hold attack to raise it in front; shots that hit its face bounce back.</summary>
    public class ShieldAction : WeaponAction
    {
        public HitBlocker blocker;
        [Tooltip("Hand position while raised, from the point between the shoulders.")]
        public Vector3 raisedHand = new Vector3(0.12f, 0f, 0.45f);
        public Vector3 raisedEuler = Vector3.zero;
        [Tooltip("Time to raise or lower (s).")]
        public float raiseTime = 0.1f;

        [Header("Body")]
        [Tooltip("Dug in behind the raised shield.")]
        public BodyOffset raisedBody = new BodyOffset(new Vector3(0f, 0f, 0.06f), new Vector3(9f, 0f, 0f), 0.3f);
        [Tooltip("Kick the body gets from a blocked shot (m/s, degrees/s).")]
        public BodyOffset blockJolt = new BodyOffset(new Vector3(0f, 0f, -14f), new Vector3(-1500f, 0f, 0f));

        public bool IsRaised => blocker && blocker.enabled;

        float _raise;
        BalloonWielder _user;

        protected override void Awake()
        {
            base.Awake();
            Cancel();
            if (blocker) blocker.Blocked += OnBlocked;
        }

        void OnBlocked() { if (_user) _user.Jolt(blockJolt); }

        public override BodyOffset Body => raisedBody * _raise;

        public override void Tick(BalloonWielder user, bool pressed, bool held, float dt)
        {
            _raise = Mathf.MoveTowards(_raise, held ? 1f : 0f, dt / raiseTime);
            _user = user;
            if (!blocker) return;
            blocker.Owner = user.Character;
            blocker.enabled = held && _raise > 0.6f;
        }

        public override void Cancel()
        {
            _raise = 0f;
            _user = null;
            if (blocker) blocker.enabled = false;
        }

        public override void Pose(ref Vector3 hand, ref Quaternion rot)
        {
            float k = Mathf.SmoothStep(0f, 1f, _raise);
            hand = Vector3.Lerp(hand, raisedHand, k);
            rot = Quaternion.Slerp(rot, Quaternion.Euler(raisedEuler), k);
        }
    }
}
