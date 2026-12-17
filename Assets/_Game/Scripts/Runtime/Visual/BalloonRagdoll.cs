using System;
using System.Collections.Generic;
using UnityEngine;

namespace MakeMeFloat
{
    // Values are serialized in the prefabs: keep the numbers.
    public enum LimbRole { Arm = 0, Foot = 2, Knot = 3, Forearm = 4 } // Arm = upper arm (shoulder), Foot = leg (hip)

    /// <summary>One limb: a light rigidbody + collider on a sprung joint (arms, knots), or a kinematic leg.</summary>
    [Serializable]
    public class RagdollLimb
    {
        public string name;
        public LimbRole role;
        [Tooltip("-1 = character's left, +1 = right, 0 = centre.")]
        public int side;
        public Transform bone;
        public Rigidbody rb;
        [Tooltip("Empty for kinematic legs.")]
        public ConfigurableJoint joint;
        [Tooltip("Angular spring frequency (Hz). Low = sloppy / bouncy.")]
        public float frequency = 3f;
        [Tooltip("Damping ratio: 1 = no overshoot, 0.1 = boingy.")]
        public float dampingRatio = 0.4f;
        [Tooltip("Gravity felt by this limb. Balloon rubber is light: < 1 keeps arms from hanging limp.")]
        public float gravityScale = 1f;
        [Tooltip("Air drag (1/s). Makes limbs trail when running, falling or floating.")]
        public float airDrag = 0.05f;

        [NonSerialized] public Quaternion startRel;
        [NonSerialized] public Quaternion jointFrame;
        // Legs (kinematic): foot bone + rest scale, hip rest position (body frame), pose this step, leg length.
        [NonSerialized] public Transform foot;
        [NonSerialized] public Vector3 footRestScale;
        [NonSerialized] public float footScale = 1f;
        [NonSerialized] public Vector3 restLocalPos, posePos;
        [NonSerialized] public Quaternion poseRot = Quaternion.identity;
        [NonSerialized] public float legLength = 0.3f;
        // Knots: phase offset so each piece flutters on its own beat.
        [NonSerialized] public float flapSeed;
        // Jointed to the head proxy: anchor at rest head size, and where each float shape moves the surface there.
        [NonSerialized] public bool onHead;
        [NonSerialized] public Vector3 headAnchor;
        [NonSerialized] public Vector3 floatLiftNew, floatLiftOld;

        public bool IsArmPart => role == LimbRole.Arm || role == LimbRole.Forearm;
        public bool IsKinematicLeg => role == LimbRole.Foot && rb && !joint;
    }

    /// <summary>
    /// Physical limbs on the model. LOOK ONLY: the gameplay body/head decide where the character is.
    /// Arms and knots are light rigidbodies on sprung joints hung off KINEMATIC proxies of the model's
    /// Body / Head bones (never off the gameplay rigidbodies), so they lag, flap and bump the world
    /// without pushing the character. Legs are kinematic and posed by <see cref="BalloonGait"/>.
    /// While holding a grab point the arms are IK-posed onto it (<see cref="BalloonGrab.GetHandTargets"/>).
    /// Limbs live on the BalloonLimb layer, which gameplay probes ignore (<see cref="BalloonLayers"/>).
    /// </summary>
    [DefaultExecutionOrder(60)] // after BalloonVisualRig (50) has placed the model + head bone
    [RequireComponent(typeof(BalloonCharacter))]
    public class BalloonRagdoll : MonoBehaviour
    {
        public List<RagdollLimb> limbs = new();
        [Tooltip("Collider fitted to the visible torso (inside the body capsule). Arms collide with it so they can't pass through the body.")]
        public Collider torsoBlocker;
        [Tooltip("KINEMATIC rigidbody in the pose of the model's Body bone (its own object, NOT the bone: the visual rig " +
                 "moves bones every frame). Limbs are jointed to it, never to the gameplay capsule.")]
        public Rigidbody bodyBone;
        [Tooltip("KINEMATIC rigidbody in the pose of the model's Head bone, moved onto the head sphere each physics step.")]
        public Rigidbody headBone;

        [Header("Arms")]
        [Tooltip("Arm swing reference (degrees, capped at 70).")]
        public float legSwing = 100f;
        [Tooltip("Arm counter-swing as a fraction of the swing reference.")]
        public float armSwing = 0.4f;
        [Tooltip("Arms flap up while airborne (degrees).")]
        public float airArmRaise = 50f;
        [Tooltip("Arms rest this far below the model's T-pose (degrees): relaxed, hanging from the shoulder.")]
        public float armRestDrop = 55f;

        [Header("Position springs")]
        [Tooltip("Linear spring frequency (Hz) inside each joint's small position limit.")]
        public float linearFrequency = 9f;
        public float linearDampingRatio = 0.5f;

        [Header("Knot flutter")]
        [Tooltip("Sideways push on the knots (m/s² per m/s of the character's speed), like air rushing past. 0 = off.")]
        public float knotFlapStrength = 24f;
        [Tooltip("Flutter beats per second. Near the knot springs' own speed (5-6.5 Hz) it flaps the most.")]
        public float knotFlapFrequency = 6f;
        [Tooltip("Character speed (m/s) above which the flutter stops growing.")]
        public float knotFlapMaxSpeed = 9f;

        [Header("Sudden kicks")]
        [Tooltip("Body velocity change per physics step (m/s) treated as a kick (jump launch, rope yank, landing).")]
        public float kickThreshold = 2f;
        [Tooltip("Share of a kick the limbs receive instantly, so joints aren't torn apart by it; the rest is cartoon lag.")]
        [Range(0f, 1f)] public float kickInherit = 0.85f;

        [Header("Stability")]
        [Tooltip("A limb further than this from its joint (m) is put straight back on it (last resort).")]
        public float maxLimbStretch = 0.35f;
        [Tooltip("Minimum rotational inertia for knot pieces (kg·m²): keeps the tiny knot chain from blowing up.")]
        public float knotMinInertia = 0.0006f;
        [Tooltip("Max limb speed relative to the character (m/s).")]
        public float maxLimbRelSpeed = 14f;

        /// <summary>Point between the shoulders in the body's local space (read by grab).</summary>
        public Vector3 ShoulderCentreLocal { get; private set; }
        /// <summary>Shoulder-to-palm reach (0 = no arms found).</summary>
        public float ArmReach { get; private set; }

        BalloonCharacter _c;
        BalloonVisualRig _rig;
        BalloonGait _gait;
        BalloonGrab _grab;
        BalloonFace _face;
        bool _ready;
        float _flapTime;
        Vector3 _lastBodyVel;

        // Rest offsets of the kinematic bone proxies from the gameplay body / head.
        Vector3 _bodyBonePos, _headBonePos;
        Quaternion _bodyBoneRot, _headBoneRot;
        float _headRestScale = 1f;
        float _headFactor = 1f, _floatWeight;
        bool _floatLiftReady, _floatOld;
        // Model bone under the Head bone that carries the head knot: counter-scaled so the knot keeps its size.
        Transform _knotRoot;
        Vector3 _knotRootScale;

        // Grab pose (arm IK).
        class ArmChain { public RagdollLimb upper, fore; public Vector3 axisUpper, axisFore; public float a, b; }
        readonly ArmChain[] _arms = new ArmChain[2]; // 0 = left, 1 = right
        float _grabBlend;
        Vector3 _grabLeft, _grabRight;

        void Awake()
        {
            _c = GetComponent<BalloonCharacter>();
            _rig = GetComponent<BalloonVisualRig>();
            _gait = GetComponent<BalloonGait>();
            _grab = GetComponent<BalloonGrab>();
            CaptureProxyOffsets();
            SetupLayers();
            SetupLimbs();
            FindArms();
            FindHeadLimbs();
            _ready = true;
        }

        void CaptureProxyOffsets()
        {
            if (bodyBone)
            {
                var b = _c.body.transform;
                _bodyBonePos = b.InverseTransformPoint(bodyBone.position);
                _bodyBoneRot = Quaternion.Inverse(b.rotation) * bodyBone.rotation;
            }
            if (headBone)
            {
                var h = _c.head.transform;
                _headBonePos = h.InverseTransformPoint(headBone.position);
                _headBoneRot = Quaternion.Inverse(h.rotation) * headBone.rotation;
                _headRestScale = Mathf.Max(1e-4f, h.localScale.x);
            }
        }

        void SetupLayers()
        {
            // The torso blocker can't share the limb layer (limbs ignore each other, the arms must hit it).
            if (torsoBlocker) torsoBlocker.gameObject.layer = BalloonLayers.Blocker;
            int layer = BalloonLayers.Limb;
            if (layer >= 0) Physics.IgnoreLayerCollision(layer, layer, true);
        }

        void SetupLimbs()
        {
            foreach (var l in limbs)
            {
                if (l.IsKinematicLeg)
                {
                    var b = _c.body;
                    l.restLocalPos = Quaternion.Inverse(b.rotation) * (l.rb.position - b.position);
                    l.startRel = Quaternion.Inverse(b.rotation) * l.rb.rotation;
                    l.rb.isKinematic = true;
                    // Leg length = hip height above the body capsule's bottom (the feet rest on the floor).
                    var cap = _c.bodyCollider;
                    float sole = cap ? cap.center.y - cap.height * 0.5f : -0.425f;
                    l.legLength = Mathf.Max(0.1f, l.restLocalPos.y - sole);
                    FindFoot(l);
                    continue;
                }
                if (!l.rb || !l.joint) continue;
                var parent = l.joint.connectedBody;
                l.startRel = Quaternion.Inverse(parent.rotation) * l.rb.rotation;
                Vector3 right = l.joint.axis.normalized;
                Vector3 forward = Vector3.Cross(l.joint.axis, l.joint.secondaryAxis).normalized;
                Vector3 up = Vector3.Cross(forward, right).normalized;
                l.jointFrame = Quaternion.LookRotation(forward, up);
                l.rb.useGravity = false; // own, scaled gravity in FixedUpdate
                l.rb.linearDamping = l.airDrag;
                if (l.role == LimbRole.Knot)
                {
                    l.flapSeed = limbs.IndexOf(l) * 1.7f;
                    // Tiny bodies whose tip had more inertia than their base blew up in PhysX: floor it.
                    l.rb.inertiaTensor = Vector3.Max(l.rb.inertiaTensor, Vector3.one * knotMinInertia);
                    l.rb.inertiaTensorRotation = Quaternion.identity;
                }
            }
            // PhysX blows a light chain up when a segment has less rotational inertia than the piece hanging
            // off it: give every parent at least 1.2x its heaviest child. Acceleration drives, so the look holds.
            for (int pass = 0; pass < 2; pass++)
                foreach (var l in limbs)
                {
                    if (!l.joint || !l.rb) continue;
                    var p = l.joint.connectedBody;
                    if (!p || p.isKinematic) continue;
                    Vector3 ci = l.rb.inertiaTensor;
                    float child = Mathf.Max(ci.x, Mathf.Max(ci.y, ci.z));
                    p.inertiaTensor = Vector3.Max(p.inertiaTensor, Vector3.one * child * 1.2f);
                    p.inertiaTensorRotation = Quaternion.identity;
                }
            foreach (var l in limbs)
            {
                if (!l.joint || !l.rb) continue;
                l.rb.solverIterations = Mathf.Max(l.rb.solverIterations, 30);
                l.rb.solverVelocityIterations = Mathf.Max(l.rb.solverVelocityIterations, 10);
                ApplyDrives(l); // shoulder stays LOOSE so the arm flops from its root
            }
        }

        void FindHeadLimbs()
        {
            foreach (var l in limbs)
            {
                if (!l.joint || !headBone || l.joint.connectedBody != headBone) continue;
                l.onHead = true;
                l.headAnchor = l.joint.connectedAnchor;
                if (_knotRoot || !l.bone || !_rig || !_rig.headBone) continue;
                Transform t = l.bone;
                while (t.parent && t.parent != _rig.headBone) t = t.parent;
                if (t.parent == _rig.headBone) { _knotRoot = t; _knotRootScale = t.localScale; }
            }
        }

        void Start()
        {
            // Limbs never touch their own character or the partner, except: arms are blocked by the torso.
            var others = new List<Collider>(GetComponentsInChildren<Collider>());
            if (_c.partner) others.AddRange(_c.partner.GetComponentsInChildren<Collider>());
            foreach (var l in limbs)
            {
                if (!l.rb) continue;
                foreach (var a in l.rb.GetComponents<Collider>())
                    foreach (var b in others)
                    {
                        if (a == b) continue;
                        bool keep = l.IsArmPart && b == torsoBlocker;
                        Physics.IgnoreCollision(a, b, !keep);
                    }
            }
            // The torso blocker only stops arms: never the gameplay colliders (own or partner's) or the rope.
            if (torsoBlocker)
            {
                if (_c.tube) others.AddRange(_c.tube.GetComponentsInChildren<Collider>());
                foreach (var b in others)
                {
                    if (!b || b == torsoBlocker) continue;
                    var brb = b.attachedRigidbody;
                    bool arm = false;
                    foreach (var l in limbs)
                        if (l.rb && brb == l.rb && l.IsArmPart) { arm = true; break; }
                    if (!arm) Physics.IgnoreCollision(torsoBlocker, b, true);
                }
            }

            // Loose physics objects (boxes, crates): limbs hang off kinematic anchors, so to a box they are
            // unstoppable (an arm touching a 2 kg box launched it at 6 m/s). They pass through loose objects.
            // Note: only objects present at Start are handled (see README, Known limits).
            var mine = new List<Collider>();
            foreach (var l in limbs) if (l.rb) mine.AddRange(l.rb.GetComponents<Collider>());
            if (torsoBlocker) mine.Add(torsoBlocker);
            foreach (var rb in FindObjectsByType<Rigidbody>(FindObjectsInactive.Include))
            {
                if (rb.isKinematic || rb.transform.IsChildOf(transform)) continue;
                if (_c.partner && rb.transform.IsChildOf(_c.partner.transform)) continue;
                foreach (var col in rb.GetComponentsInChildren<Collider>())
                    foreach (var m in mine)
                        if (m && col && m != col) Physics.IgnoreCollision(m, col, true);
            }
        }

        void OnValidate()
        {
            if (!Application.isPlaying) return;
            foreach (var l in limbs) if (l.joint) { ApplyDrives(l); if (l.rb) l.rb.linearDamping = l.airDrag; }
        }

        void ApplyDrives(RagdollLimb l)
        {
            float w = 2f * Mathf.PI * Mathf.Max(0.01f, l.frequency);
            l.joint.rotationDriveMode = RotationDriveMode.Slerp;
            l.joint.slerpDrive = new JointDrive { positionSpring = w * w, positionDamper = 2f * l.dampingRatio * w, maximumForce = float.MaxValue, useAcceleration = true };
            float wl = 2f * Mathf.PI * linearFrequency;
            var lin = new JointDrive { positionSpring = wl * wl, positionDamper = 2f * linearDampingRatio * wl, maximumForce = float.MaxValue, useAcceleration = true };
            l.joint.xDrive = l.joint.yDrive = l.joint.zDrive = lin;
        }

        // ------------------------------------------------------------------ physics step

        void FixedUpdate()
        {
            if (!_ready) return;
            float dt = Time.fixedDeltaTime;
            _flapTime += dt;
            DriveBones();
            SnapIfTeleported();
            LeashLimbs();

            var body = _c.body;
            // A jump sets the body's velocity in one step. Light limbs can't follow that through their
            // joints: hand them most of the kick.
            Vector3 kick = body.linearVelocity - _lastBodyVel;
            if (kick.sqrMagnitude > kickThreshold * kickThreshold)
                foreach (var l in limbs)
                    if (l.rb && !l.rb.isKinematic) l.rb.linearVelocity += kick * kickInherit;
            _lastBodyVel = body.linearVelocity;

            float run = _gait ? _gait.Run : 0f;
            float swing = _gait ? Mathf.Sin(_gait.Phase) : 0f;
            float airBlend = _gait ? _gait.AirBlend : 0f;

            foreach (var l in limbs)
            {
                if (l.IsKinematicLeg)
                {
                    if (_gait) _gait.PoseLeg(l.side, l.legLength, out l.posePos, out l.poseRot, out l.footScale);
                    l.rb.MovePosition(body.position + body.rotation * (l.restLocalPos + l.posePos));
                    l.rb.MoveRotation(body.rotation * l.poseRot * l.startRel);
                    continue;
                }
                if (!l.joint) continue;
                l.rb.AddForce(Physics.gravity * l.gravityScale, ForceMode.Acceleration);
                if (l.role == LimbRole.Knot) FlapKnot(l);
                Quaternion offset = Quaternion.identity; // in the parent's (body's) frame
                if (l.role == LimbRole.Arm)
                {
                    float legFwd = Mathf.Min(legSwing, 70f) * run * swing * (l.side < 0 ? 1f : -1f);
                    float armFwd = -legFwd * armSwing;                 // opposite the same-side leg
                    float raise = airArmRaise * airBlend - armRestDrop;
                    offset = Quaternion.AngleAxis(raise * l.side, Vector3.forward)
                           * Quaternion.AngleAxis(-armFwd * l.side, Vector3.up);
                }
                l.joint.targetRotation = Quaternion.Inverse(l.jointFrame) * (Quaternion.Inverse(offset * l.startRel) * l.startRel) * l.jointFrame;
            }
        }

        /// <summary>Move the kinematic bone proxies (that the limbs hang from) onto the gameplay body / head.</summary>
        void DriveBones()
        {
            // A kinematic body reaches its MovePosition target at the END of the step, by which time the body
            // has moved on: aim at where body / head will be, or every limb anchor trails by speed x dt.
            float dt = Time.fixedDeltaTime;
            Rigidbody b = _c.body, h = _c.head;
            Predict(b, dt, out Vector3 bp, out Quaternion br);
            Predict(h, dt, out Vector3 hp, out Quaternion hr);
            // The head proxy follows the head as the MODEL shows it, so the knot stays on the visible head.
            if (_rig) _rig.MapHead(bp, br, hp, hr, out hp, out hr);
            Drive(bodyBone, bp + br * _bodyBonePos, br * _bodyBoneRot);
            Drive(headBone, hp + hr * Vector3.Scale(_headBonePos, h.transform.localScale), hr * _headBoneRot);
            if (!headBone) return;

            // Head-jointed limbs (Gus's knot) ride the head surface as it inflates / shrinks / changes shape.
            // Joints don't follow a body's scale, so move the anchors instead.
            if (!_floatLiftReady) PrepareFloatLift();
            float f = HeadBoneFactor;
            float w = _face ? _face.FloatWeight : 0f;
            bool old = _face && _face.floatShape == BalloonFace.FloatShape.Old;
            if (Mathf.Abs(f - _headFactor) <= 0.0001f && Mathf.Abs(w - _floatWeight) <= 0.0005f && old == _floatOld) return;
            _headFactor = f; _floatWeight = w; _floatOld = old;
            foreach (var l in limbs)
                if (l.onHead && l.joint)
                    l.joint.connectedAnchor = (l.headAnchor + w * (old ? l.floatLiftOld : l.floatLiftNew)) * f;
        }

        float HeadBoneFactor => _rig ? _rig.HeadBoneFactor : _c.head.transform.localScale.x / _headRestScale;

        /// <summary>Once, at rest: where each float shape moves the head surface under each head-jointed limb.</summary>
        void PrepareFloatLift()
        {
            _floatLiftReady = true;
            _face = GetComponent<BalloonFace>();
            if (!_face) return;
            foreach (var l in limbs)
            {
                if (!l.onHead || !l.joint) continue;
                Vector3 at = headBone.transform.TransformPoint(l.headAnchor);
                l.floatLiftNew = headBone.transform.InverseTransformVector(_face.FloatShapeOffsetNear(at, BalloonFace.FloatShape.New));
                l.floatLiftOld = headBone.transform.InverseTransformVector(_face.FloatShapeOffsetNear(at, BalloonFace.FloatShape.Old));
            }
        }

        static void Predict(Rigidbody rb, float dt, out Vector3 p, out Quaternion r)
        {
            p = rb.position + rb.linearVelocity * dt;
            Vector3 w = rb.angularVelocity;
            float deg = w.magnitude * dt * Mathf.Rad2Deg;
            r = deg > 1e-5f ? Quaternion.AngleAxis(deg, w.normalized) * rb.rotation : rb.rotation;
        }

        static void Drive(Rigidbody bone, Vector3 p, Quaternion r)
        {
            if (!bone) return;
            if ((bone.position - p).sqrMagnitude > 1f)
            {
                // Teleport (respawn): jump there, don't sweep the limbs across the level.
                bone.position = p; bone.rotation = r;
                bone.transform.SetPositionAndRotation(p, r);
            }
            else
            {
                bone.MovePosition(p);
                bone.MoveRotation(r);
            }
        }

        /// <summary>Hard leash: no limb is ever visibly torn off its joint. Parents first (list order).</summary>
        void LeashLimbs()
        {
            float max2 = maxLimbStretch * maxLimbStretch;
            Vector3 bodyVel = _c.body.linearVelocity;
            foreach (var l in limbs)
            {
                if (!l.joint || !l.rb || l.rb.isKinematic) continue;
                l.rb.linearVelocity = bodyVel + Vector3.ClampMagnitude(l.rb.linearVelocity - bodyVel, maxLimbRelSpeed);
                l.rb.angularVelocity = Vector3.ClampMagnitude(l.rb.angularVelocity, 30f);
                var parent = l.joint.connectedBody;
                Vector3 anchor = parent.transform.TransformPoint(l.joint.connectedAnchor);
                if ((l.rb.position - anchor).sqrMagnitude <= max2) continue;
                // Torn off: put it back ON the joint, keeping its rotation (a rest-pose reset looked stiff).
                l.rb.position = anchor;
                l.rb.transform.position = anchor;
                l.rb.linearVelocity = parent.isKinematic ? bodyVel : parent.linearVelocity;
            }
        }

        /// <summary>After a teleport (respawn) put the limbs back on the body at rest.</summary>
        void SnapIfTeleported()
        {
            bool far = false;
            foreach (var l in limbs)
            {
                if (!l.joint) continue;
                Vector3 anchor = l.joint.connectedBody.transform.TransformPoint(l.joint.connectedAnchor);
                if ((l.rb.position - anchor).sqrMagnitude > 1f) { far = true; break; }
            }
            if (!far) return;
            foreach (var l in limbs) // parents first (list order)
            {
                if (!l.joint) continue;
                var parent = l.joint.connectedBody;
                Vector3 p = parent.transform.TransformPoint(l.joint.connectedAnchor);
                Quaternion r = parent.rotation * l.startRel;
                l.rb.position = p; l.rb.rotation = r;
                l.rb.transform.SetPositionAndRotation(p, r);
                l.rb.linearVelocity = parent.linearVelocity;
                l.rb.angularVelocity = Vector3.zero;
            }
        }

        /// <summary>
        /// Air flutter: a sideways push across the travel direction on two beats, growing with the
        /// CHARACTER's speed (the knot's own speed would keep it flapping forever after a stop).
        /// </summary>
        void FlapKnot(RagdollLimb l)
        {
            if (knotFlapStrength <= 0f) return;
            Vector3 v = _c.body.linearVelocity;
            float speed = v.magnitude;
            if (speed < 0.3f) return;
            Vector3 dir = v / speed;
            Vector3 p1 = Vector3.Cross(dir, Mathf.Abs(dir.y) > 0.9f ? Vector3.right : Vector3.up).normalized;
            Vector3 p2 = Vector3.Cross(dir, p1);
            float w = 2f * Mathf.PI * knotFlapFrequency;
            float a = knotFlapStrength * Mathf.Min(speed, knotFlapMaxSpeed);
            l.rb.AddForce((p1 * Mathf.Sin(w * _flapTime + l.flapSeed)
                         + p2 * (0.6f * Mathf.Sin(w * 1.31f * _flapTime + l.flapSeed * 2.3f))) * a, ForceMode.Acceleration);
        }

        static void FindFoot(RagdollLimb l)
        {
            if (!l.bone) return;
            foreach (var t in l.bone.GetComponentsInChildren<Transform>())
                if (t != l.bone && t.name.StartsWith("Foot")) { l.foot = t; l.footRestScale = t.localScale; break; }
        }

        // ------------------------------------------------------------------ rendered frame

        void LateUpdate()
        {
            if (!_ready) return;
            // The visual rig (runs before us) scales the Head bone with the head: undo that for the knot.
            if (_knotRoot) _knotRoot.localScale = _knotRootScale / Mathf.Max(0.01f, HeadBoneFactor);
            var bt = _c.body.transform;
            foreach (var l in limbs)
            {
                // Legs: posed from the (interpolated) body transform, smooth at any frame rate. Others copy their rigidbody.
                if (l.IsKinematicLeg && l.bone)
                    l.bone.SetPositionAndRotation(bt.position + bt.rotation * (l.restLocalPos + l.posePos), bt.rotation * l.poseRot * l.startRel);
                else if (l.bone && l.rb) l.bone.SetPositionAndRotation(l.rb.transform.position, l.rb.transform.rotation);
                if (l.foot && _gait) l.foot.localScale = _gait.FootBoneScale(l.footRestScale, l.footScale);
            }
            PoseGrabArms();
        }

        /// <summary>Holding a grab point: hands on it (eased in and out so the arms do not pop).</summary>
        void PoseGrabArms()
        {
            Vector3 left = default, right = default;
            bool holding = _grab && _grab.GetHandTargets(out left, out right);
            if (holding) { _grabLeft = left; _grabRight = right; } // keep the last spot while letting go
            _grabBlend = Mathf.MoveTowards(_grabBlend, holding ? 1f : 0f, Time.deltaTime / 0.12f);
            if (_grabBlend <= 0.001f) return;
            float k = _grabBlend * _grabBlend * (3f - 2f * _grabBlend);
            PoseArm(_arms[0], _grabLeft, -1f, k);
            PoseArm(_arms[1], _grabRight, 1f, k);
        }

        void FindArms()
        {
            Vector3 sum = Vector3.zero; int n = 0;
            foreach (var u in limbs)
            {
                if (u.role != LimbRole.Arm || !u.bone) continue;
                RagdollLimb f = null;
                foreach (var l in limbs) if (l.role == LimbRole.Forearm && l.side == u.side && l.bone) f = l;
                if (f == null) continue;
                Vector3 dir = f.bone.position - u.bone.position;
                var arm = new ArmChain { upper = u, fore = f, a = dir.magnitude };
                dir /= Mathf.Max(1e-4f, arm.a);
                arm.axisUpper = Quaternion.Inverse(u.bone.rotation) * dir;
                arm.axisFore = Quaternion.Inverse(f.bone.rotation) * dir;
                // Forearm + hand: to the far end of its collider (a bit short of the fingertips = the palm).
                var cap = f.rb ? f.rb.GetComponent<CapsuleCollider>() : null;
                arm.b = cap ? Mathf.Max(arm.a * 0.6f, (cap.center.magnitude + cap.height * 0.5f) * 0.85f) : arm.a;
                _arms[u.side < 0 ? 0 : 1] = arm;
                sum += _c.body.transform.InverseTransformPoint(u.bone.position); n++;
                ArmReach = arm.a + arm.b;
            }
            if (n > 0) ShoulderCentreLocal = sum / n;
        }

        /// <summary>Two-bone reach: shoulder stays where physics put it, elbow bends down and out, palm on the target.</summary>
        void PoseArm(ArmChain arm, Vector3 target, float side, float blend)
        {
            if (arm == null) return;
            Transform ub = arm.upper.bone, fb = arm.fore.bone, bt = _c.body.transform;
            Vector3 s = ub.position;
            Vector3 to = target - s;
            float d = Mathf.Clamp(to.magnitude, 0.05f, arm.a + arm.b - 0.005f);
            Vector3 dir = to.sqrMagnitude > 1e-6f ? to.normalized : bt.forward;
            float cosA = Mathf.Clamp((arm.a * arm.a + d * d - arm.b * arm.b) / (2f * arm.a * d), -1f, 1f);
            float sinA = Mathf.Sqrt(1f - cosA * cosA);
            Vector3 bend = Vector3.ProjectOnPlane(-bt.up + bt.right * (side * 0.6f) - bt.forward * 0.2f, dir);
            bend = bend.sqrMagnitude > 1e-6f ? bend.normalized : Vector3.Cross(dir, bt.forward).normalized;
            Vector3 elbow = s + dir * (arm.a * cosA) + bend * (arm.a * sinA);

            Quaternion ur = Quaternion.FromToRotation(ub.rotation * arm.axisUpper, elbow - s) * ub.rotation;
            ur = Quaternion.Slerp(ub.rotation, ur, blend);
            ub.rotation = ur;
            Vector3 e = s + ur * arm.axisUpper * arm.a;
            Quaternion fr = Quaternion.FromToRotation(fb.rotation * arm.axisFore, target - e) * fb.rotation;
            fb.SetPositionAndRotation(Vector3.Lerp(fb.position, e, blend), Quaternion.Slerp(fb.rotation, fr, blend));
        }
    }
}
