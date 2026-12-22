using System.Collections.Generic;
using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// A weapon that can be picked up. Loose: a normal rigidbody lying in the level. Held: kinematic, placed
    /// in the hand by <see cref="BalloonWielder"/>. What it does is one <see cref="WeaponAction"/> on the same object.
    /// Model rules: the grip is at the origin, local Y runs along the weapon, local Z is the side that hits / blocks.
    /// Loose weapons pass through the characters and the rope (nobody trips over them).
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class Weapon : MonoBehaviour
    {
        public WeaponKind kind = WeaponKind.Tool;
        [Tooltip("Hand position while carried, from the point between the shoulders (body space, m).")]
        public Vector3 carryHand = new Vector3(0.45f, -0.2f, 0.25f);
        [Tooltip("Weapon rotation while carried (body space).")]
        public Vector3 carryEuler = new Vector3(15f, 0f, -35f);
        [Tooltip("Dropped below this height it goes back to where it started.")]
        public float killY = -15f;

        public static readonly List<Weapon> All = new();

        public Rigidbody Body { get; private set; }
        public WeaponAction Action { get; private set; }
        public BalloonWielder Holder { get; private set; }

        Collider[] _colliders;
        Vector3 _homePos;
        Quaternion _homeRot;

        void Awake()
        {
            Body = GetComponent<Rigidbody>();
            Action = GetComponent<WeaponAction>();
            _colliders = GetComponentsInChildren<Collider>();
            _homePos = transform.position;
            _homeRot = transform.rotation;
            foreach (var c in _colliders) c.gameObject.layer = BalloonLayers.Blocker; // gameplay probes don't see it
        }

        void OnEnable() => All.Add(this);

        void OnDisable()
        {
            if (Holder) Holder.Drop();
            All.Remove(this);
        }

        void Start() => PassThroughCharacters();

        void FixedUpdate()
        {
            if (Holder || Body.position.y > killY) return;
            Place(_homePos, _homeRot);
            Body.linearVelocity = Body.angularVelocity = Vector3.zero;
        }

        internal void PickUp(BalloonWielder holder)
        {
            Holder = holder;
            Body.isKinematic = true;
            Body.interpolation = RigidbodyInterpolation.None; // the wielder places it every frame
            foreach (var c in _colliders) c.enabled = false;
        }

        internal void Drop(Vector3 velocity)
        {
            if (Action) Action.Cancel();
            Holder = null;
            foreach (var c in _colliders) if (c) c.enabled = true;
            PassThroughCharacters(); // switching a collider off forgets its ignored pairs
            Body.isKinematic = false;
            Body.interpolation = RigidbodyInterpolation.Interpolate;
            Body.linearVelocity = velocity;
            Body.angularVelocity = Vector3.zero;
        }

        internal void Place(Vector3 pos, Quaternion rot)
        {
            transform.SetPositionAndRotation(pos, rot);
            Body.position = pos;
            Body.rotation = rot;
        }

        void PassThroughCharacters()
        {
            foreach (var w in BalloonWielder.All)
                foreach (var theirs in w.PairColliders)
                    foreach (var mine in _colliders)
                        if (theirs && mine) Physics.IgnoreCollision(mine, theirs, true);
        }
    }
}
