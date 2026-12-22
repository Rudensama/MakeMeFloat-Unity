using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// The one thing a weapon does. Derive from this for a new weapon: <see cref="Tick"/> runs every physics
    /// step while a character who can use it holds it, <see cref="Pose"/> moves it in the hand.
    /// </summary>
    [RequireComponent(typeof(Weapon))]
    public abstract class WeaponAction : MonoBehaviour
    {
        protected Weapon Weapon { get; private set; }

        protected virtual void Awake() => Weapon = GetComponent<Weapon>();

        /// <summary>Can start now. A press that comes a little early waits for this.</summary>
        public virtual bool IsReady => true;

        /// <param name="pressed">Attack was pressed (only sent when <see cref="IsReady"/>).</param>
        /// <param name="held">Attack is down.</param>
        public abstract void Tick(BalloonWielder user, bool pressed, bool held, float dt);

        /// <summary>Change the carried pose (hand from the point between the shoulders, body space).</summary>
        public virtual void Pose(ref Vector3 hand, ref Quaternion rot) { }

        /// <summary>What the whole body should do now, on top of its movement. <see cref="BalloonActionPose"/> springs to it.</summary>
        public virtual BodyOffset Body => default;

        /// <summary>Dropped: stop at once.</summary>
        public virtual void Cancel() { }
    }
}
