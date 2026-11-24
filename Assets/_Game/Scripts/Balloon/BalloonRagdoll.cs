using System;
using System.Collections.Generic;
using UnityEngine;

namespace MakeMeFloat
{
    public enum LimbRole { Arm, Hand, Foot, Knot, Forearm } // Arm = upper arm (shoulder), Foot = leg (hip)

    /// <summary>One physically simulated bone: a light rigidbody + collider on a limited, sprung joint.</summary>
    [Serializable]
    public class RagdollLimb
    {
        public string name;
        public LimbRole role;
        [Tooltip("-1 = character's left, +1 = right, 0 = centre.")]
        public int side;
        public Transform bone;
        public Rigidbody rb;
        public ConfigurableJoint joint;
        [Tooltip("Angular spring frequency (Hz). Low = sloppy / bouncy.")]
        public float frequency = 3f;
        [Tooltip("Damping ratio: 1 = no overshoot, 0.1 = boingy.")]
        public float dampingRatio = 0.4f;
        [Tooltip("Gravity felt by this limb. Balloon rubber is light: < 1 keeps arms from hanging limp.")]
        public float gravityScale = 1f;
        [Tooltip("Air drag (1/s). High on hands so they trail and flap behind when running, falling or floating.")]
        public float airDrag = 0.05f;

        [NonSerialized] public Quaternion startRel;
        [NonSerialized] public Quaternion jointFrame;
        /// <summary>Drive scale so the spring moves the limb AND what hangs off it (arm + hand) at the set frequency.</summary>
        [NonSerialized] public float chainScale = 1f;
        /// <summary>Legs: the foot bone (scaled up at the top of each swing) and its rest scale.</summary>
        [NonSerialized] public Transform foot;
        [NonSerialized] public Vector3 footRestScale;
        [NonSerialized] public float footScale = 1f;
        /// <summary>Kinematic legs: hip rest position in the body's frame, and this frame's pose offsets (body frame).</summary>
        [NonSerialized] public Vector3 restLocalPos, posePos;
        [NonSerialized] public Quaternion poseRot = Quaternion.identity;
        /// <summary>Kinematic legs: hip (leg root) height above the sole at rest = effective leg length.</summary>
        [NonSerialized] public float legLength = 0.3f;
        /// <summary>Knots: phase offset so each piece flutters on its own beat.</summary>
        [NonSerialized] public float flapSeed;
        /// <summary>Jointed to the head proxy: its anchor at rest head size (scaled as the head inflates).</summary>
        [NonSerialized] public bool onHead;
        [NonSerialized] public Vector3 headAnchor;
    }

    /// <summary>
    /// Active ragdoll for the character's limbs. The gameplay body/head stay in charge of where the
    /// character is; arms, hands, feet and the knot are light physics bodies on limited, sprung joints
    /// that collide with the world and lag/bounce behind it. Legs swing cartoon-style with run speed,
    /// arms counter-swing and flap up in the air, fingers jiggle (no colliders), knots boing.
    /// The limbs sit on their own layer, which the gameplay casts ignore.
    /// </summary>
    [DefaultExecutionOrder(60)] // after BalloonVisualRig (50) has placed the model + head bone
    public class BalloonRagdoll : MonoBehaviour
    {
        public BalloonCharacter character;
        public List<RagdollLimb> limbs = new();
        [Tooltip("Collider fitted to the visible torso (inside the body capsule). Arms collide with it so they can't pass through the body.")]
        public Collider torsoBlocker;
        [Tooltip("KINEMATIC rigidbody in the pose of the model's Body bone (its own object, NOT the bone: the visual rig " +
                 "moves bones every frame). Limbs are jointed to it, never to the gameplay capsule; it is moved onto " +
                 "the capsule in the physics step only. The model stays visual only.")]
        public Rigidbody bodyBone;
        [Tooltip("KINEMATIC rigidbody in the pose of the model's Head bone, moved onto the head sphere in the physics " +
                 "step and scaled with the head (inflation).")]
        public Rigidbody headBone;
        [Tooltip("Finger bones (Index/Middle/Thumb), spring-jiggled in code, no colliders.")]
        public Transform[] fingers;

        [Header("Gait")]
        [Tooltip("Distance the body travels while one foot is planted, at full run speed (m). " +
                 "Cadence = moveSpeed / (2 x this): longer steps = slower legs.")]
        public float stepLength = 1f;
        [Tooltip("Share of the foot's travel the hip (leg root) follows: 0.5 = the hip slides half way toward the foot.")]
        [Range(0f, 0.9f)] public float hipFollow = 0.5f;
        [Tooltip("Max the hip drops to keep a planted foot on the ground at the ends of the stride (m).")]
        public float maxHipDrop = 0.15f;
        [Tooltip("How high each foot lifts while it swings forward (m).")]
        public float strideLift = 0.16f;
        [Tooltip("Cartoon flick on top of the stride: kick back at toe-off, reach forward before landing (degrees).")]
        public float swingFlick = 45f;
        [Tooltip("Arm swing reference (degrees, capped at 70 for the arms).")]
        public float legSwing = 100f;
        [Tooltip("Legs turn outward a little while swinging forward (degrees).")]
        public float legSplay = 12f;
        [Tooltip("...and step out sideways this far (m).")]
        public float splayReach = 0.03f;
        [Tooltip("Foot swells by this much while it's in the air (0.45 = 145% long).")]
        public float footPeakScale = 0.45f;
        [Tooltip("Width/height growth relative to length growth (foot bone sits at the heel, length = bone Y).")]
        public float footWidthBoost = 1.3f;
        [Tooltip("Arm counter-swing (shoulder) as a fraction of the leg swing.")]
        public float armSwing = 0.4f;
        [Tooltip("Arms flap up while airborne (degrees).")]
        public float airArmRaise = 50f;
        [Tooltip("Arms rest this far below the model's T-pose (degrees): relaxed, hanging from the shoulder.")]
        public float armRestDrop = 55f;
        [Tooltip("Feet trail back while airborne (degrees).")]
        public float airLegTrail = 25f;

        [Header("Position springs")]
        [Tooltip("Linear spring frequency (Hz) inside each joint's small position limit.")]
        public float linearFrequency = 9f;
        public float linearDampingRatio = 0.5f;

        [Header("Fingers")]
        public float fingerFrequency = 5f;
        public float fingerDampingRatio = 0.3f;
        public float fingerMaxAngle = 28f;

        [Header("Knot flutter")]
        [Tooltip("Knots flap in the air rushing past them, like a real balloon's knot: sideways push (m/s² per m/s of " +
                 "the character's speed). 0 = off. Nothing happens when the character stands still. (The knots are too small " +
                 "and light for walking alone to shake them: without this they sat still, 1-3 deg at a run.)")]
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

        float _phase;
        float _run;

        /// <summary>Gait phase (radians). A foot plants each time it passes a multiple of pi: left on even, right on odd.</summary>
        public float GaitPhase => _phase;
        /// <summary>0..1, how fast the legs are running (0 standing or airborne, 1 full speed).</summary>
        public float GaitRun => _run;
        float _flapTime;

        // ---- grab pose (set by BalloonGrab every frame; look only, the hold itself is a joint on the body)
        [System.NonSerialized] public bool grabActive;
        [System.NonSerialized] public Vector3 grabLeft, grabRight;
        /// <summary>Point between the shoulders in the body's local space, and shoulder-to-palm reach (0 = no arms found).</summary>
        public Vector3 ShoulderCentreLocal { get; private set; }
        public float ArmReach { get; private set; }
        class ArmChain { public RagdollLimb upper, fore; public Vector3 axisUpper, axisFore; public float a, b; }
        readonly ArmChain[] _arms = new ArmChain[2]; // 0 = left, 1 = right
        float _grabBlend;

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
                sum += character.body.transform.InverseTransformPoint(u.bone.position); n++;
                ArmReach = arm.a + arm.b;
            }
            if (n > 0) ShoulderCentreLocal = sum / n;
        }

        /// <summary>Two-bone reach: shoulder stays where physics put it, elbow bends down and out, palm on the target.</summary>
        void PoseArm(ArmChain arm, Vector3 target, float side, float blend)
        {
            if (arm == null) return;
            Transform ub = arm.upper.bone, fb = arm.fore.bone, bt = character.body.transform;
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
        float _airBlend;
        bool _ready;
        Vector3 _lastBodyVel;

        struct FingerState { public Transform bone; public Quaternion restLocal, rot; public Vector3 angVel; }
        FingerState[] _fingers;

        public static int LimbLayer => LayerMask.NameToLayer("BalloonLimb");
        /// <summary>Built-in "Ignore Raycast" layer: collides normally, stripped from every gameplay probe mask.</summary>
        public const int BlockerLayer = 2;

        // Rest offsets of the kinematic model bones from the gameplay body / head (prefab layout).
        Vector3 _bodyBonePos, _headBonePos;
        Quaternion _bodyBoneRot, _headBoneRot;
        float _headRestScale = 1f;
        BalloonVisualRig _rig;
        float _headFactor = 1f;
        // Model bone directly under the Head bone that carries the head knot (KnotBase): counter-scaled so the
        // knot keeps its own size while the head changes size, and only its place on the surface moves.
        Transform _knotRoot;
        Vector3 _knotRootScale;

        void Awake()
        {
            if (!character) character = GetComponent<BalloonCharacter>();
            _rig = GetComponent<BalloonVisualRig>();
            if (bodyBone)
            {
                var b = character.body.transform;
                _bodyBonePos = b.InverseTransformPoint(bodyBone.position);
                _bodyBoneRot = Quaternion.Inverse(b.rotation) * bodyBone.rotation;
            }
            if (headBone)
            {
                var h = character.head.transform;
                _headBonePos = h.InverseTransformPoint(headBone.position);
                _headBoneRot = Quaternion.Inverse(h.rotation) * headBone.rotation;
                _headRestScale = Mathf.Max(1e-4f, h.localScale.x);
            }
            int layer = LimbLayer;
            if (layer >= 0)
            {
                // Gameplay probes never see limbs (no standing on your own arm, no "wall" in your hand).
                int strip = ~(1 << layer);
                // The torso blocker is model-only too: on the Default layer the movement probes took it for an
                // obstacle (step-up "is there room on top?" found it and refused stairs). It can't share the limb
                // layer (limbs ignore each other, the arms must hit it), so it lives on Ignore Raycast.
                if (torsoBlocker)
                {
                    torsoBlocker.gameObject.layer = BlockerLayer;
                    strip &= ~(1 << BlockerLayer);
                }
                character.groundMask &= strip;
                if (character.inflation) character.inflation.fitMask &= strip;
                var marker = GetComponentInChildren<GroundMarker>();
                if (marker) marker.mask &= strip;
                Physics.IgnoreLayerCollision(layer, layer, true);
            }

            foreach (var l in limbs)
            {
                if (l.role == LimbRole.Foot && l.rb && !l.joint)
                {
                    // Kinematic leg: posed directly from the body every frame.
                    var b = character.body;
                    l.restLocalPos = Quaternion.Inverse(b.rotation) * (l.rb.position - b.position);
                    l.startRel = Quaternion.Inverse(b.rotation) * l.rb.rotation;
                    l.rb.isKinematic = true;
                    // Leg length = hip height above the body capsule's bottom (the feet rest on the floor).
                    var bodyCap = b.GetComponent<CapsuleCollider>();
                    float sole = bodyCap ? bodyCap.center.y - bodyCap.height * 0.5f : -0.425f;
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
                    // Tiny bodies (15-20 g) whose TIP had more rotational inertia than its base: PhysX blew the chain up
                    // (1500 rad/s "crazy shaking") whenever the springy neck whipped the head. A floor on the inertia +
                    // more solver work keeps it stable; the knot's springs are acceleration drives, so the snappy look
                    // doesn't change.
                    l.rb.inertiaTensor = Vector3.Max(l.rb.inertiaTensor, Vector3.one * knotMinInertia);
                    l.rb.inertiaTensorRotation = Quaternion.identity;
                }
                if (l.role == LimbRole.Foot) FindFoot(l);
            }
            // Solver stability for these very light chains (15-100 g). PhysX blows a chain up when a segment has
            // less rotational inertia than the piece hanging off it (the upper arm had 1/5 of its forearm's):
            // give every parent at least 1.2x its heaviest child, and more solver work. The drives are
            // acceleration drives, so the look (spring speeds) doesn't change.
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
                if (l.joint && l.rb)
                {
                    l.rb.solverIterations = Mathf.Max(l.rb.solverIterations, 30);
                    l.rb.solverVelocityIterations = Mathf.Max(l.rb.solverVelocityIterations, 10);
                }

            // No stiffness boost: the shoulder must stay LOOSE so the arm flops from its root
            // (a boosted shoulder held a T-pose and only the next joint bent — scarecrow arms).
            foreach (var l in limbs)
            {
                if (!l.joint) continue;
                l.chainScale = 1f;
                ApplyDrives(l);
            }

            if (fingers != null)
            {
                _fingers = new FingerState[fingers.Length];
                for (int i = 0; i < fingers.Length; i++)
                    _fingers[i] = new FingerState { bone = fingers[i], restLocal = fingers[i] ? fingers[i].localRotation : Quaternion.identity, rot = fingers[i] ? fingers[i].rotation : Quaternion.identity };
            }
            FindArms();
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
            _ready = true;
        }

        void Start()
        {
            // Limbs never touch their own character or the partner (gameplay colliders and limbs alike),
            // except: the whole arm is blocked by the torso so it can't swing through the body.
            var others = new List<Collider>(GetComponentsInChildren<Collider>());
            if (character.partner) others.AddRange(character.partner.GetComponentsInChildren<Collider>());
            foreach (var l in limbs)
            {
                if (!l.rb) continue;
                bool blockedByTorso = l.role == LimbRole.Arm || l.role == LimbRole.Forearm || l.role == LimbRole.Hand;
                foreach (var a in l.rb.GetComponents<Collider>())
                    foreach (var b in others)
                    {
                        if (a == b) continue;
                        bool keep = blockedByTorso && b == torsoBlocker;
                        Physics.IgnoreCollision(a, b, !keep);
                    }
            }
            // The torso blocker rides on the kinematic Body bone, inside the capsule: it must never touch the
            // gameplay colliders (own or partner's) or the rope — it exists only to stop the arms.
            if (torsoBlocker)
            {
                var tube = FindAnyObjectByType<BalloonTube>();
                if (tube) others.AddRange(tube.GetComponentsInChildren<Collider>());
                foreach (var b in others)
                {
                    if (!b || b == torsoBlocker) continue;
                    var brb = b.attachedRigidbody;
                    bool arm = false;
                    foreach (var l in limbs)
                        if (l.rb && brb == l.rb && (l.role == LimbRole.Arm || l.role == LimbRole.Forearm || l.role == LimbRole.Hand)) { arm = true; break; }
                    if (!arm) Physics.IgnoreCollision(torsoBlocker, b, true);
                }
            }

            // Loose physics objects (boxes, crates): the limbs hang off kinematic anchors and the legs ARE
            // kinematic, so to a box they are unstoppable. An arm merely touching a 2 kg box launched it at 6 m/s,
            // and two characters carrying a crate blew it across the level. The limbs are look-only: they pass
            // through loose objects (the gameplay capsule / head still push them) and only touch the static world.
            var mine = new List<Collider>();
            foreach (var l in limbs) if (l.rb) mine.AddRange(l.rb.GetComponents<Collider>());
            if (torsoBlocker) mine.Add(torsoBlocker);
            foreach (var rb in FindObjectsByType<Rigidbody>(FindObjectsInactive.Include))
            {
                if (rb.isKinematic || rb.transform.IsChildOf(transform)) continue;
                if (character.partner && rb.transform.IsChildOf(character.partner.transform)) continue;
                foreach (var c in rb.GetComponentsInChildren<Collider>())
                    foreach (var m in mine)
                        if (m && c && m != c) Physics.IgnoreCollision(m, c, true);
            }
        }

        [Tooltip("A limb further than this from its joint (m) is put straight back on it: a hard turn or " +
                 "reversal can fling light limbs off their joints for a moment, which reads as a broken mesh.")]
        public float maxLimbStretch = 0.35f;   // last resort only: normal flapping never gets near it
        [Tooltip("Minimum rotational inertia for knot pieces (kg·m²): keeps the tiny knot chain from blowing up.")]
        public float knotMinInertia = 0.0006f;
        [Tooltip("Max limb speed relative to the character (m/s).")]
        public float maxLimbRelSpeed = 14f;

        /// <summary>Hard leash: no limb is ever visibly torn off its joint. Parents first (list order).</summary>
        void LeashLimbs()
        {
            float max2 = maxLimbStretch * maxLimbStretch;
            Vector3 bodyVel = character.body.linearVelocity;
            foreach (var l in limbs)
            {
                if (!l.joint || !l.rb || l.rb.isKinematic) continue;
                // Speed cap relative to the character: plenty for flapping, too little to be flung off in one step.
                l.rb.linearVelocity = bodyVel + Vector3.ClampMagnitude(l.rb.linearVelocity - bodyVel, maxLimbRelSpeed);
                l.rb.angularVelocity = Vector3.ClampMagnitude(l.rb.angularVelocity, 30f);
                var parent = l.joint.connectedBody;
                Vector3 anchor = parent.transform.TransformPoint(l.joint.connectedAnchor);
                if ((l.rb.position - anchor).sqrMagnitude <= max2) continue;
                // Torn off: put it back ON the joint, moving with its parent. Keep its current rotation (resetting
                // to the rest pose made arms look stiff). (Clamping to the stretch radius instead left limbs stuck
                // there: the joint's pull-back velocity got wiped.)
                l.rb.position = anchor;
                l.rb.transform.position = anchor;
                l.rb.linearVelocity = parent.isKinematic ? bodyVel : parent.linearVelocity;
            }
        }

        /// <summary>Move the kinematic model bones (that the limbs hang from) onto the gameplay body / head.</summary>
        void DriveBones()
        {
            // A kinematic body reaches its MovePosition target at the END of the physics step, by which time the
            // body / head have moved on by one step: aiming at where they are NOW left every limb anchor trailing
            // by speed x dt (7 cm at a run, 11 cm at a jump launch, shoulders popping on every speed change).
            // Aim at where they will be instead.
            float dt = Time.fixedDeltaTime;
            Rigidbody b = character.body, h = character.head;
            Predict(b, dt, out Vector3 bp, out Quaternion br);
            Predict(h, dt, out Vector3 hp, out Quaternion hr);
            // The head anchor follows the head as the MODEL shows it, so the knot stays on the visible head.
            if (_rig) _rig.MapHead(bp, br, hp, hr, out hp, out hr);
            Drive(bodyBone, bp + br * _bodyBonePos, br * _bodyBoneRot);
            Drive(headBone, hp + hr * Vector3.Scale(_headBonePos, h.transform.localScale), hr * _headBoneRot);
            // The head inflates / shrinks: whatever is jointed to it (Gus's knot) rides out and in with its surface.
            // A joint does NOT follow its connected body's transform scale (scaling the proxy left the knot hanging
            // in the air over a shrunken head and buried in a swollen one), so move the joint's anchor instead.
            float f = HeadFactor;
            if (headBone && Mathf.Abs(f - _headFactor) > 0.0001f)
            {
                _headFactor = f;
                foreach (var l in limbs)
                    if (l.onHead && l.joint) l.joint.connectedAnchor = l.headAnchor * f;
            }
        }

        /// <summary>Head size now relative to its rest size (inflated > 1, lending air < 1).</summary>
        float HeadFactor => character.head.transform.localScale.x / _headRestScale;

        /// <summary>Pose a rigidbody will have after this physics step at its current velocities.</summary>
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
                // Teleport (respawn, station keys): jump there, don't sweep the limbs across the level.
                bone.position = p; bone.rotation = r;
                bone.transform.SetPositionAndRotation(p, r);
            }
            else
            {
                bone.MovePosition(p);
                bone.MoveRotation(r);
            }
        }

        static void FindFoot(RagdollLimb l)
        {
            if (!l.bone) return;
            foreach (var t in l.bone.GetComponentsInChildren<Transform>())
                if (t != l.bone && t.name.StartsWith("Foot")) { l.foot = t; l.footRestScale = t.localScale; break; }
        }

        void OnValidate()
        {
            if (!Application.isPlaying) return;
            foreach (var l in limbs) if (l.joint) { ApplyDrives(l); if (l.rb) l.rb.linearDamping = l.airDrag; }
        }

        static float InertiaAbout(Rigidbody rb, Vector3 pivot)
        {
            Vector3 it = rb.inertiaTensor;
            return Mathf.Max(it.x, Mathf.Max(it.y, it.z)) + rb.mass * (rb.worldCenterOfMass - pivot).sqrMagnitude;
        }

        void ApplyDrives(RagdollLimb l)
        {
            float w = 2f * Mathf.PI * Mathf.Max(0.01f, l.frequency);
            float k = l.chainScale;
            l.joint.rotationDriveMode = RotationDriveMode.Slerp;
            l.joint.slerpDrive = new JointDrive { positionSpring = w * w * k, positionDamper = 2f * l.dampingRatio * w * k, maximumForce = float.MaxValue, useAcceleration = true };
            float wl = 2f * Mathf.PI * linearFrequency;
            var lin = new JointDrive { positionSpring = wl * wl, positionDamper = 2f * linearDampingRatio * wl, maximumForce = float.MaxValue, useAcceleration = true };
            l.joint.xDrive = l.joint.yDrive = l.joint.zDrive = lin;
        }

        void FixedUpdate()
        {
            if (!_ready) return;
            float dt = Time.fixedDeltaTime;
            _flapTime += dt;
            DriveBones();
            SnapIfTeleported();
            LeashLimbs();

            var body = character.body;
            // A jump sets the body's velocity in one step (0 -> ~10 m/s). Light limbs can't be dragged
            // along by their joints that fast: they'd stretch off and snap back. Hand them most of the kick.
            Vector3 kick = body.linearVelocity - _lastBodyVel;
            if (kick.sqrMagnitude > kickThreshold * kickThreshold)
                foreach (var l in limbs)
                    if (l.rb && !l.rb.isKinematic) l.rb.linearVelocity += kick * kickInherit;
            _lastBodyVel = body.linearVelocity;

            Vector3 v = body.linearVelocity - character.GroundVelocity; v.y = 0f;
            Vector3 fwd = body.transform.forward; fwd.y = 0f;
            float speed = v.magnitude;
            bool floating = character.inflation && character.inflation.IsFloating;
            bool air = !character.IsGrounded;
            _airBlend = Mathf.MoveTowards(_airBlend, air ? 1f : 0f, dt * 6f);

            float run = Mathf.Clamp01(speed / Mathf.Max(0.1f, character.moveSpeed)) * (1f - _airBlend);
            _run = run;
            // Constant cadence; step length scales with speed (PoseLeg), so a planted foot moves back
            // exactly as fast as the body moves forward — no sliding. Eases to a stop at a standstill.
            float cadence = character.moveSpeed / (2f * Mathf.Max(0.1f, stepLength));
            _phase += cadence * 2f * Mathf.PI * dt * Mathf.Clamp01(run * 6f);
            if (run < 0.02f) _phase = Mathf.MoveTowards(_phase, Mathf.Round(_phase / Mathf.PI) * Mathf.PI, dt * 6f); // settle feet together
            float s = Mathf.Sin(_phase);

            foreach (var l in limbs)
            {
                if (l.role == LimbRole.Foot && l.rb && !l.joint)
                {
                    // Kinematic leg: exact pose, no spring. Colliders follow via MovePosition/MoveRotation.
                    PoseLeg(l, run, floating);
                    var b = character.body;
                    l.rb.MovePosition(b.position + b.rotation * (l.restLocalPos + l.posePos));
                    l.rb.MoveRotation(b.rotation * l.poseRot * l.startRel);
                    continue;
                }
                if (!l.joint) continue;
                l.rb.AddForce(Physics.gravity * l.gravityScale, ForceMode.Acceleration);
                if (l.role == LimbRole.Knot) FlapKnot(l);
                Quaternion offset = Quaternion.identity; // in the parent's (body's) frame
                switch (l.role)
                {
                    case LimbRole.Foot: // legacy jointed leg (prefabs built before legs went kinematic)
                    {
                        PoseLeg(l, run, floating);
                        offset = l.poseRot;
                        SetTargetPosition(l, l.posePos);
                        break;
                    }
                    case LimbRole.Arm:
                    {
                        float legFwd = Mathf.Min(legSwing, 70f) * run * s * (l.side < 0 ? 1f : -1f);
                        float armFwd = -legFwd * armSwing;                 // opposite the same-side leg
                        float raise = airArmRaise * _airBlend - armRestDrop;
                        offset = Quaternion.AngleAxis(raise * l.side, Vector3.forward)
                               * Quaternion.AngleAxis(-armFwd * l.side, Vector3.up);
                        break;
                    }
                }
                SetTarget(l, offset * l.startRel);
            }
        }

        /// <summary>
        /// Air flutter: a sideways push across the direction the knot is travelling, alternating on two beats
        /// (so it doesn't look like a metronome) and growing with the character's speed through the air.
        /// </summary>
        void FlapKnot(RagdollLimb l)
        {
            if (knotFlapStrength <= 0f) return;
            // The CHARACTER's speed through the air, not the knot's own: a flapping knot is itself moving, so
            // driving the flutter from its own speed kept it flapping forever after the character stopped.
            Vector3 v = character.body.linearVelocity;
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

        /// <summary>Cartoon gait for one leg: fills poseRot / posePos (body frame) and footScale.</summary>
        void PoseLeg(RagdollLimb l, float run, bool floating)
        {
            // Each leg runs its own cycle (left/right half a cycle apart): first half STANCE, second half SWING.
            float ph = _phase + (l.side < 0 ? 0f : Mathf.PI);
            float p = Mathf.Repeat(ph / (2f * Mathf.PI), 1f);
            float S = stepLength * run;          // foot travel relative to the body this stance
            float L = l.legLength;
            float footZ, footY, flick = 0f, airborne = 0f;
            if (p < 0.5f)
            {
                // Stance: foot PLANTED — slides back under the body exactly as fast as the body moves forward.
                float u = p / 0.5f;
                footZ = S * (0.5f - u);
                footY = 0f;
            }
            else
            {
                // Swing: foot lifts and arcs forward (eased), with a cartoon flick: kick back at toe-off,
                // reach forward just before landing.
                float u = (p - 0.5f) / 0.5f;
                float e = u * u * (3f - 2f * u);
                footZ = S * (e - 0.5f);
                airborne = Mathf.Sin(Mathf.PI * u);
                footY = strideLift * run * airborne;
                flick = -swingFlick * run * Mathf.Sin(2f * Mathf.PI * u);
            }

            // Hip follows the foot part of the way, and drops so the (rigid) leg still reaches a planted foot.
            float hz = hipFollow * footZ;
            float dz = Mathf.Clamp(footZ - hz, -0.95f * L, 0.95f * L);
            float hy = Mathf.Clamp(footY + Mathf.Sqrt(L * L - dz * dz) - L, -maxHipDrop, strideLift);
            float pitch = Mathf.Atan2(dz, Mathf.Max(0.01f, L + hy - footY)) * Mathf.Rad2Deg + flick;

            float trail = -airLegTrail * _airBlend * (floating ? 0.5f : 1f);
            float splay = legSplay * run * airborne;
            // Forward swing = rotation about the body's -X (feet hang below their pivot).
            l.poseRot = Quaternion.AngleAxis(splay * l.side, Vector3.forward)
                      * Quaternion.AngleAxis(-(pitch + trail), Vector3.right);
            l.posePos = new Vector3(splayReach * run * airborne * l.side, hy, hz);
            // Foot swells while it's in the air, back to normal as it lands.
            l.footScale = 1f + footPeakScale * run * airborne;
        }

        /// <summary>Drive toward a rotation expressed relative to the connected body.</summary>
        static void SetTarget(RagdollLimb l, Quaternion desiredRel)
        {
            l.joint.targetRotation = Quaternion.Inverse(l.jointFrame) * (Quaternion.Inverse(desiredRel) * l.startRel) * l.jointFrame;
        }

        /// <summary>Drive the joint's position to an offset given in the connected body's frame.</summary>
        static void SetTargetPosition(RagdollLimb l, Vector3 offsetInParent)
        {
            Vector3 limbLocal = Quaternion.Inverse(l.startRel) * offsetInParent;
            Vector3 jointSpace = Quaternion.Inverse(l.jointFrame) * limbLocal;
            l.joint.targetPosition = -jointSpace; // joint targets are inverted
        }

        /// <summary>After a teleport (respawn, station keys) put the limbs back on the body at rest.</summary>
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
            // Parents first (list order is parent-before-child).
            foreach (var l in limbs)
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

        void LateUpdate()
        {
            if (!_ready) return;
            // The visual rig (runs before us) scales the Head bone with the head: undo that for the knot.
            if (_knotRoot) _knotRoot.localScale = _knotRootScale / Mathf.Max(0.01f, HeadFactor);
            foreach (var l in limbs)
            {
                if (l.role == LimbRole.Foot && l.bone && !l.joint)
                {
                    // Pose the bone from the (interpolated) body transform: smooth at any frame rate.
                    var bt = character.body.transform;
                    l.bone.SetPositionAndRotation(bt.position + bt.rotation * (l.restLocalPos + l.posePos), bt.rotation * l.poseRot * l.startRel);
                }
                else if (l.bone && l.rb) l.bone.SetPositionAndRotation(l.rb.transform.position, l.rb.transform.rotation);
                if (l.foot)
                {
                    // The foot bone hangs DOWN from the (invisible) hip to the floating shoe: never scale along
                    // the bone (Y) or the shoe would be pushed away into the floor. Swell across it only:
                    // X = width (extra fattening), Z = shoe length.
                    float grow = l.footScale - 1f, wide = 1f + grow * footWidthBoost;
                    l.foot.localScale = Vector3.Scale(l.footRestScale, new Vector3(wide, 1f, l.footScale));
                }
            }
            // Holding a grab point: hands on it (eased in and out so the arms do not pop).
            _grabBlend = Mathf.MoveTowards(_grabBlend, grabActive ? 1f : 0f, Time.deltaTime / 0.12f);
            if (_grabBlend > 0.001f)
            {
                float k = _grabBlend * _grabBlend * (3f - 2f * _grabBlend);
                PoseArm(_arms[0], grabLeft, -1f, k);
                PoseArm(_arms[1], grabRight, 1f, k);
            }
            JiggleFingers(Time.deltaTime);
        }

        void JiggleFingers(float dt)
        {
            if (_fingers == null || dt <= 0f) return;
            dt = Mathf.Min(dt, 0.05f);
            float w = 2f * Mathf.PI * fingerFrequency, k = w * w, c = 2f * fingerDampingRatio * w;
            for (int i = 0; i < _fingers.Length; i++)
            {
                ref var f = ref _fingers[i];
                if (!f.bone) continue;
                Quaternion target = f.bone.parent.rotation * f.restLocal;
                Quaternion delta = target * Quaternion.Inverse(f.rot);
                delta.ToAngleAxis(out float ang, out Vector3 axis);
                if (ang > 180f) ang -= 360f;
                if (float.IsNaN(axis.x) || float.IsInfinity(axis.x)) axis = Vector3.zero;
                Vector3 acc = axis * (ang * Mathf.Deg2Rad * k) - f.angVel * c;
                f.angVel += acc * dt;
                float spin = f.angVel.magnitude * dt * Mathf.Rad2Deg;
                if (spin > 1e-4f) f.rot = Quaternion.AngleAxis(spin, f.angVel.normalized) * f.rot;
                // Limit: never further than fingerMaxAngle from the hand's rest pose.
                float off = Quaternion.Angle(target, f.rot);
                if (off > fingerMaxAngle)
                {
                    f.rot = Quaternion.Slerp(target, f.rot, fingerMaxAngle / off);
                    f.angVel *= 0.5f;
                }
                f.bone.rotation = f.rot;
            }
        }
    }
}
