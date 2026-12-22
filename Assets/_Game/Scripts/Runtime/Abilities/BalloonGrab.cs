using System;
using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Grab: press the grab button near a <see cref="GrabPoint"/> to hold it, press again to let go.
    ///
    /// The hold is a real joint on the GAMEPLAY body, at shoulder height, with an arm's-length limit:
    /// the body hangs, swings and pulls through physics. The model's arms are only posed onto the point
    /// (<see cref="BalloonArmPose"/> reads <see cref="GetHandTargets"/>), they carry nothing.
    ///   - Static / kinematic point: jointed to a kinematic anchor placed on the point. A pole also locks
    ///     movement ALONG its axis, so the body can only go round it. Jump lets go and jumps.
    ///   - Point on a loose rigidbody (box): the body is jointed to that rigidbody and drags it; two
    ///     characters on two points carry it together.
    /// Both joints are built into the prefab (free until used); nothing is created at runtime.
    /// Writes into no other component: facing asks it what to face (<see cref="IFaceTargetSource"/>), jump
    /// asks whether a mid-air jump is allowed (<see cref="IAirJumpSource"/>), and the arm length comes from
    /// any <see cref="IArmReachSource"/> (the model).
    /// </summary>
    [DefaultExecutionOrder(-5)] // after every BalloonCharacter step (input, jump), before the visual rig and ragdoll
    [RequireComponent(typeof(BalloonCharacter))]
    public class BalloonGrab : MonoBehaviour, IFaceTargetSource, IAirJumpSource, IHandTargetSource
    {
        [Tooltip("Kinematic body placed on a static grab point; owns staticJoint (-> the character's body).")]
        public Rigidbody anchor;
        [Tooltip("On the anchor, connected to the character's body. Its X axis is laid along a pole.")]
        public ConfigurableJoint staticJoint;
        [Tooltip("On the character's body; connected to a grabbed loose object.")]
        public ConfigurableJoint objectJoint;

        [Tooltip("Where the arms pull from: between the shoulders, in the body's local space. Taken from the model when there is one.")]
        public Vector3 shoulderLocal = new Vector3(0f, 0.25f, 0f);
        [Tooltip("Longest distance from the shoulders to a held point (m): arm's length. Taken from the model when there is one.")]
        public float holdDistance = 0.5f;
        [Tooltip("A point this far from the shoulders (m) can still be grabbed; the hold then tightens to arm's length.")]
        public float grabReach = 0.95f;
        [Tooltip("How fast a far grab tightens to arm's length (m/s).")]
        public float pullInSpeed = 2.5f;
        [Tooltip("Hands sit this far either side of the held spot (m).")]
        public float handSpread = 0.07f;
        [Tooltip("Hanging from a static point with no stick input: swing dies out at this rate (1/s). " +
                 "Steering still pumps the swing; this only stops an endless pendulum.")]
        public float hangDamping = 2f;
        [Tooltip("After jumping off a bar / pole, the character passes through its solid parts for this long (s).")]
        public float jumpOffPassTime = 0.45f;

        public event Action<GrabPoint> Grabbed;
        public event Action<GrabPoint> Released;

        public GrabPoint Held { get; private set; }
        public bool IsHolding => Held;
        /// <summary>The held spot, in world space (valid while holding).</summary>
        public Vector3 HeldPoint => Held ? Held.transform.TransformPoint(_localPoint) : Vector3.zero;
        public Vector3 ShoulderWorld => _c.body.transform.TransformPoint(shoulderLocal);

        /// <summary>Face what is held (the spot as of this physics step).</summary>
        public bool TryGetFaceTarget(out Vector3 point)
        {
            point = _facePoint;
            return Held;
        }

        /// <summary>Hanging from a static point: jump lets go and jumps, even in mid-air.</summary>
        public bool AllowsAirJump => Held && Held.IsStatic;

        Vector3 _localPoint;
        Vector3 _facePoint;
        float _limit;   // shoulders to the SURFACE of what is held
        float _radius;  // its thickness (the joint is to its centre line)
        int _jumpCount;
        ConfigurableJoint _active;
        BalloonCharacter _c;
        IArmReachSource _arms;
        Collider[] _passing;
        float _passTimer;

        void PassThrough(Collider[] parts, bool ignore)
        {
            if (parts == null) return;
            var head = _c.HeadCollider;
            foreach (var p in parts)
            {
                if (!p) continue;
                Physics.IgnoreCollision(_c.bodyCollider, p, ignore);
                if (head) Physics.IgnoreCollision(head, p, ignore);
            }
        }

        void Awake()
        {
            _c = GetComponent<BalloonCharacter>();
            _arms = GetComponent<IArmReachSource>();
        }

        void Start()
        {
            // The model knows where the shoulders are and how long the arms are.
            if (_arms != null && _arms.ArmReach > 0.1f)
            {
                shoulderLocal = _arms.ShoulderCentreLocal;
                holdDistance = _arms.ArmReach * 0.95f;
                if (staticJoint) staticJoint.connectedAnchor = shoulderLocal;
                if (objectJoint) objectJoint.anchor = shoulderLocal;
            }
        }

        void OnDisable() => Release();

        void FixedUpdate()
        {
            if (_passing != null && (_passTimer -= Time.fixedDeltaTime) <= 0f) { PassThrough(_passing, false); _passing = null; }
            if (_c.ConsumePress(BalloonButtons.Grab))
            {
                if (Held) Release(); else TryGrab();
            }
            if (!Held) return;

            if (!Held.isActiveAndEnabled) { Release(); return; }
            // Jump: on a static point it means "let go and jump" (the character allowed the jump in mid-air).
            if (JumpCount != _jumpCount)
            {
                _jumpCount = JumpCount;
                if (Held.IsStatic)
                {
                    if (_passing != null) PassThrough(_passing, false);
                    _passing = Held.solidParts; _passTimer = jumpOffPassTime;
                    PassThrough(_passing, true);
                    Release(); return;
                }
            }
            Vector3 p = HeldPoint;
            // Torn away (respawn, teleport): don't yank the body across the level.
            float far = _limit + _radius + 1.5f;
            if ((ShoulderWorld - p).sqrMagnitude > far * far) { Release(); return; }
            _facePoint = p;

            if (_active == staticJoint)
            {
                // Follow the point (moving platforms). A pole's axis is the anchor's X.
                anchor.MovePosition(p);
                anchor.MoveRotation(Quaternion.FromToRotation(Vector3.right, Held.Axis));
            }
            if (_limit > holdDistance)
            {
                _limit = Mathf.MoveTowards(_limit, holdDistance, pullInSpeed * Time.fixedDeltaTime);
                ApplyLimit();
            }
            if (Held.IsStatic && hangDamping > 0f && !_c.IsGrounded && _c.MoveIntent.sqrMagnitude < 0.01f)
            {
                Vector3 pointVel = Held.body ? Held.body.GetPointVelocity(p) : Vector3.zero;
                _c.body.AddForce((pointVel - _c.body.linearVelocity) * (hangDamping * _c.TotalMass), ForceMode.Force);
            }
        }

        int JumpCount => _c.Jump ? _c.Jump.JumpCount : 0;

        /// <summary>Where the hands go while holding (look only). None when not holding.</summary>
        public Hands GetHandTargets(out Vector3 left, out Vector3 right)
        {
            left = right = default;
            if (!Held) return Hands.None;
            // One hand either side of the held spot: along a pole, else across the body.
            Vector3 bodyRight = _c.body.transform.right;
            Vector3 spread = Held.kind == GrabKind.Pole ? Held.Axis : bodyRight;
            if (Vector3.Dot(spread, bodyRight) < 0f) spread = -spread;
            // Palms on the SURFACE facing the shoulders (a pole: round its axis).
            Vector3 p = HeldPoint;
            Vector3 toShoulder = ShoulderWorld - p;
            if (Held.kind == GrabKind.Pole) toShoulder = Vector3.ProjectOnPlane(toShoulder, Held.Axis);
            if (toShoulder.sqrMagnitude > 1e-6f) p += toShoulder.normalized * _radius;
            left = p - spread * handSpread;
            right = p + spread * handSpread;
            return Hands.Both;
        }

        void TryGrab()
        {
            Vector3 s = ShoulderWorld;
            GrabPoint best = null; float bestD = grabReach; Vector3 bestP = default;
            foreach (var gp in GrabPoint.All)
            {
                if (!gp.HasRoom) continue;
                if (_c.IsSelf(gp.body)) continue;
                Vector3 p = gp.ClosestPoint(s);
                float d = Vector3.Distance(p, s) - gp.Radius; // to its surface
                if (d < bestD) { best = gp; bestD = d; bestP = p; }
            }
            if (!best) return;

            best.Acquire();
            Held = best;
            _localPoint = best.transform.InverseTransformPoint(bestP);
            _limit = Mathf.Max(holdDistance, bestD);
            _radius = best.Radius;
            _jumpCount = JumpCount;

            if (best.IsStatic)
            {
                Quaternion rot = Quaternion.FromToRotation(Vector3.right, best.Axis);
                anchor.position = bestP; anchor.rotation = rot;
                anchor.transform.SetPositionAndRotation(bestP, rot);
                _active = staticJoint;
                // Pole: no sliding along it, so the body can only go round. Handle: a free swing.
                _active.xMotion = best.kind == GrabKind.Pole ? ConfigurableJointMotion.Locked : ConfigurableJointMotion.Limited;
            }
            else
            {
                _active = objectJoint;
                _active.connectedBody = best.body;
                _active.autoConfigureConnectedAnchor = false;
                _active.anchor = shoulderLocal;
                _active.connectedAnchor = best.body.transform.InverseTransformPoint(bestP);
                _active.xMotion = ConfigurableJointMotion.Limited;
            }
            _active.yMotion = _active.zMotion = ConfigurableJointMotion.Limited;
            ApplyLimit();
            Grabbed?.Invoke(best);
        }

        void ApplyLimit() => _active.linearLimit = new SoftJointLimit { limit = _limit + _radius, contactDistance = 0.02f };

        public void Release()
        {
            if (_active)
            {
                _active.xMotion = _active.yMotion = _active.zMotion = ConfigurableJointMotion.Free;
                if (_active == objectJoint) _active.connectedBody = null;
                _active = null;
            }
            var held = Held;
            Held = null;
            if (!held) return;
            held.Release();
            Released?.Invoke(held);
        }
    }
}
