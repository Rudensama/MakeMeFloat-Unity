using System;
using System.Collections.Generic;
using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Carries one weapon at a time. The grab button picks up the nearest weapon in reach, and drops the one held
    /// (with no weapon near, the press goes on to <see cref="BalloonGrab"/>). The attack button uses it, if its kind
    /// is in <see cref="canUse"/>; anything else can be carried but only shakes in the hand.
    /// The weapon sits in a pose on the gameplay body; the model's right hand is only posed onto it.
    /// </summary>
    [DefaultExecutionOrder(-6)] // before BalloonGrab (-5): a press near a weapon is ours
    [RequireComponent(typeof(BalloonCharacter))]
    public class BalloonWielder : MonoBehaviour, IHandTargetSource
    {
        [Tooltip("Kinds this character can use. Any kind can be picked up and carried.")]
        public WeaponKind canUse = WeaponKind.Tool;
        [Tooltip("A weapon this close (m) can be picked up.")]
        public float pickUpReach = 1.3f;
        [Tooltip("Dropped weapons are tossed forward at this speed (m/s).")]
        public float tossSpeed = 2f;
        public float refuseTime = 0.35f;
        [Tooltip("An attack pressed this much too early (s) still happens as soon as the weapon is ready.")]
        public float attackBuffer = 0.2f;

        public event Action<Weapon> PickedUp;
        public event Action<Weapon> Dropped;
        /// <summary>Tried to use a weapon that isn't theirs.</summary>
        public event Action<Weapon> Refused;
        /// <summary>The weapon kicked the body: a hit, a block, a cast (m/s, degrees/s).</summary>
        public event Action<BodyOffset> Jolted;

        public static readonly List<BalloonWielder> All = new();

        public BalloonCharacter Character { get; private set; }
        public Weapon Held { get; private set; }
        public bool CanUseHeld => Held && (Held.kind & canUse) != 0;
        public Vector3 ShoulderWorld => Character.body.transform.TransformPoint(ShoulderLocal);
        /// <summary>Every collider of this character, its partner and the rope.</summary>
        public Collider[] PairColliders => _pairColliders ??= PairRoot.GetComponentsInChildren<Collider>(true);

        Collider[] _pairColliders;
        IBodyPoseSource _bodyPose;
        float _refuse, _early;

        Vector3 ShoulderLocal => Character.Grab ? Character.Grab.shoulderLocal : new Vector3(0f, 0.25f, 0f);
        Transform PairRoot
        {
            get { var pair = GetComponentInParent<PairRespawn>(); return pair ? pair.transform : transform; }
        }

        void Awake()
        {
            Character = GetComponent<BalloonCharacter>();
            _bodyPose = GetComponent<IBodyPoseSource>();
        }

        internal void Jolt(BodyOffset speed) => Jolted?.Invoke(speed);

        void OnEnable() => All.Add(this);
        void OnDisable() { Drop(); All.Remove(this); }

        void FixedUpdate()
        {
            var c = Character;
            float dt = Time.fixedDeltaTime;
            bool grabbing = c.Grab && c.Grab.IsHolding;

            if (Held)
            {
                if (c.ConsumePress(BalloonButtons.Grab)) Drop();
            }
            else if (!grabbing && c.IsGrounded && c.HasPress(BalloonButtons.Grab))
            {
                // In the air the press is left for bars and handles.
                var w = Nearest();
                if (w) { c.ConsumePress(BalloonButtons.Grab); PickUp(w); }
            }

            bool pressed = c.ConsumePress(BalloonButtons.Attack);
            _refuse = Mathf.Max(0f, _refuse - dt);
            if (!Held) return;
            if (CanUseHeld)
            {
                _early = pressed ? attackBuffer : _early - dt;
                var action = Held.Action;
                if (action)
                {
                    bool go = _early > 0f && action.IsReady;
                    if (go) _early = 0f;
                    action.Tick(this, go, c.Input.AttackHeld, dt);
                }
            }
            else if (pressed) { _refuse = refuseTime; Refused?.Invoke(Held); }
            PlaceWeapon();
        }

        void LateUpdate() { if (Held) PlaceWeapon(); } // body transform is interpolated here

        Weapon Nearest()
        {
            Weapon best = null;
            float bestD = pickUpReach;
            foreach (var w in Weapon.All)
            {
                if (w.Holder) continue;
                float d = Vector3.Distance(w.Body.worldCenterOfMass, Character.Position);
                if (d < bestD) { best = w; bestD = d; }
            }
            return best;
        }

        public void PickUp(Weapon weapon)
        {
            if (!weapon || weapon.Holder) return;
            Drop();
            Held = weapon;
            _refuse = _early = 0f;
            weapon.PickUp(this);
            PlaceWeapon();
            PickedUp?.Invoke(weapon);
        }

        public void Drop()
        {
            if (!Held) return;
            var w = Held;
            Held = null;
            // Hand poking through a wall: drop it on our side.
            Vector3 centre = Character.Position;
            foreach (var h in Physics.RaycastAll(centre, w.transform.position - centre, Vector3.Distance(centre, w.transform.position) + 0.3f,
                         BalloonLayers.Probe(~0), QueryTriggerInteraction.Ignore))
            {
                if (h.rigidbody && !h.rigidbody.isKinematic) continue;
                w.Place(centre, w.transform.rotation);
                break;
            }
            w.Drop(Character.Velocity + Character.BodyTransform.forward * tossSpeed + Vector3.up * tossSpeed * 0.5f);
            Dropped?.Invoke(w);
        }

        /// <summary>Where the held weapon's grip is now, in world space.</summary>
        public void GetWeaponPose(out Vector3 pos, out Quaternion rot)
        {
            Vector3 hand = Held.carryHand;
            rot = Quaternion.Euler(Held.carryEuler);
            if (Held.Action) Held.Action.Pose(ref hand, ref rot);
            if (_refuse > 0f)
            {
                float k = _refuse / refuseTime;
                rot *= Quaternion.Euler(0f, 0f, Mathf.Sin(k * Mathf.PI * 6f) * 22f * k);
            }
            var body = Character.body.transform;
            pos = body.TransformPoint(ShoulderLocal + hand);
            rot = body.rotation * rot;
            if (Contracts.IsOn(_bodyPose)) _bodyPose.Torso.Apply(body.position, body.rotation, ref pos, ref rot);
        }

        void PlaceWeapon()
        {
            GetWeaponPose(out Vector3 pos, out Quaternion rot);
            Held.Place(pos, rot);
        }

        public Hands GetHandTargets(out Vector3 left, out Vector3 right)
        {
            left = right = default;
            if (!Held) return Hands.None;
            right = Held.transform.position;
            return Hands.Right;
        }
    }
}
