using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// The physical rope tying the two heads together: a chain of capsule rigidbodies linked by
    /// rigid joints, head A → segments → head B (built into the BalloonPair prefab by the editor tool).
    /// This chain IS the connection: there is no hidden distance limit or extra force. Pulls travel
    /// through the joints, the rope wraps poles and edges, and far segments collide with each other
    /// so the rope tangles if the players don't coordinate. Each link's length grows with the real
    /// tension in it, so the rope stretches under load (and stays stretched while e.g. a partner
    /// dangles from it).
    ///
    /// Drawing is done by <see cref="HoseRenderer"/> (a 3D hose mesh along <see cref="Points"/>).
    /// </summary>
    public class BalloonTube : MonoBehaviour
    {
        public BalloonCharacter a;
        public BalloonCharacter b;

        [Header("Rope (filled by BalloonPrefabBuilder)")]
        [Tooltip("Segments in order from A's head to B's head.")]
        public Rigidbody[] segments;
        [Tooltip("Rest length of the whole chain.")]
        public float maxLength = 3.84f;
        [Tooltip("Where the rope is tied, in head local space (head radius is 0.5 at scale 1).")]
        public Vector3 headBackAnchor = new Vector3(0f, 0.045f, -0.504f); // back of the 0.504 m head (set by BalloonPrefabBuilder)

        [Header("Balloon tube")]
        [Tooltip("Multiple of world gravity the rope falls with. The characters use 3.2 (4.8 falling); the rope is twice " +
                 "that so it reads as the heavy thing they drag. At 1 it was still 2.7 m up in the air when a jumping " +
                 "character had already landed. How hard the rope pulls on the heads is segment mass x this " +
                 "(BalloonPrefabBuilder.RopeSegmentMass): raising that load also needs the neck preload and " +
                 "BalloonCharacter.towForceThreshold / hangingForceThreshold raised to match.")]
        [Range(0.5f, 10f)] public float ropeGravityScale = 6.4f;
        [Tooltip("Air damping on each segment. Higher = swings settle faster.")]
        public float ropeLinearDamping = 1.5f;
        [Tooltip("Spin damping on each segment. Higher = less whipping/coiling.")]
        public float ropeAngularDamping = 3f;
        [Tooltip("Multiplies each segment's rotational inertia. Thin light segments have a tiny fraction of a head's inertia, " +
                 "which makes the solver blow through the bend limits; this makes them hold (mass/strength unchanged). " +
                 "Scales against segment mass: 320 at 9.4 g gives the same inertia as the earlier 100 at 30 g.")]
        public float ropeInertiaScale = 320f;

        [Header("Stretch (elastic links)")]
        [Tooltip("Link tension (N) that would stretch a link by 100%. Lower = stretchier. " +
                 "Each link is a rigid joint whose rest length grows with the real force in it.")]
        public float stretchStiffness = 385f;
        [Tooltip("Longest a link may get (1.5 = +50%).")]
        [Range(1f, 2f)] public float maxStretch = 1.5f;
        [Tooltip("Time constant (s) for stretching/recovering. Acts as damping: no yo-yo bounce. " +
                 "Keep >= 0.4: at 0.12 a rope jammed against its bend limits (players standing face to face) " +
                 "re-lengthened faster than it could settle and thrashed forever, shaking both heads.")]
        public float stretchResponse = 0.4f;

        [Header("Self collision")]
        [Tooltip("Segments closer than this many links never collide with each other (avoids jamming).")]
        public int selfCollisionSkip = 3;

        ConfigurableJoint _endA, _endB;
        Vector3[] _points;

        /// <summary>Current length along the rope (head → segment centres → head).</summary>
        public float PathLength { get; private set; }
        /// <summary>Current length / rest length. 1 = unstretched, 1.2 = 20% stretched.</summary>
        public float StretchRatio => PathLength / Mathf.Max(0.01f, maxLength);

        // Elastic links: per segment, its "start" joint (to the previous segment or head A) and, for
        // the last one, its "end" joint (to head B). Link scale = current length / rest length.
        ConfigurableJoint[] _startJoints;
        CapsuleCollider[] _caps;
        float[] _linkScale;
        float _linkRest;

        void SetupStretch()
        {
            int n = segments.Length;
            _startJoints = new ConfigurableJoint[n];
            _caps = new CapsuleCollider[n];
            _linkScale = new float[n];
            _linkRest = maxLength / n;
            for (int i = 0; i < n; i++)
            {
                _caps[i] = segments[i].GetComponent<CapsuleCollider>();
                _linkScale[i] = 1f;
                Rigidbody prev = i == 0 ? a.head : segments[i - 1];
                foreach (var j in segments[i].GetComponents<ConfigurableJoint>())
                    if (j.connectedBody == prev) _startJoints[i] = j;
            }
        }

        /// <summary>
        /// Lengthen each link toward 1 + tension/stiffness using the force its joints carried last
        /// step, smoothed by stretchResponse. The joints stay rigid, so the rope stays strong; it
        /// just gets longer under load, and stays that way while the load lasts.
        /// </summary>
        void UpdateStretch(float dt)
        {
            if (_startJoints == null || !_endB) return;
            int n = segments.Length;
            float k = 1f - Mathf.Exp(-dt / Mathf.Max(0.001f, stretchResponse));
            for (int i = 0; i < n; i++)
            {
                // Only the PULL along the link counts. The joint's whole force also holds bend limits, shear and
                // compression: counting those made a folded, slack rope lengthen itself, bend harder and thrash forever.
                float fStart = Tension(_startJoints[i], segments[i], -1f);
                float fEnd = i < n - 1 ? Tension(_startJoints[i + 1], segments[i + 1], -1f) : Tension(_endB, segments[n - 1], 1f);
                float tension = 0.5f * (fStart + fEnd);
                float target = Mathf.Clamp(1f + tension / Mathf.Max(1f, stretchStiffness), 1f, maxStretch);
                _linkScale[i] = Mathf.Lerp(_linkScale[i], target, k);
            }
            // Re-place the joint anchors at each segment's (stretched) ends.
            for (int i = 0; i < n; i++)
            {
                float half = _linkScale[i] * _linkRest * 0.5f;
                var j = _startJoints[i];
                if (j)
                {
                    j.anchor = new Vector3(0f, 0f, -half);
                    if (i > 0) j.connectedAnchor = new Vector3(0f, 0f, _linkScale[i - 1] * _linkRest * 0.5f);
                }
                if (_caps[i]) _caps[i].height = _linkScale[i] * _linkRest + _caps[i].radius;
            }
            _endB.anchor = new Vector3(0f, 0f, _linkScale[n - 1] * _linkRest * 0.5f);
        }

        /// <summary>
        /// Tensile force (N, never negative) a joint carries along its segment. currentForce is what the joint
        /// applies to the segment: a taut rope pulls a segment's start toward -Z and its end toward +Z.
        /// </summary>
        static float Tension(ConfigurableJoint j, Rigidbody seg, float towardSign)
        {
            if (!j) return 0f;
            return Mathf.Max(0f, Vector3.Dot(j.currentForce, seg.rotation * Vector3.forward) * towardSign);
        }

        void Awake()
        {
            _points = new Vector3[(segments?.Length ?? 0) + 2];

            RebaseJointLimits();

            // The joints that tie the rope to each head (they carry the whole pull on that head).
            if (segments != null && segments.Length > 0)
            {
                foreach (var s in segments)
                {
                    s.linearDamping = ropeLinearDamping;
                    s.angularDamping = ropeAngularDamping;
                    s.inertiaTensor *= ropeInertiaScale;
                }
                foreach (var j in segments[0].GetComponents<ConfigurableJoint>())
                    if (a && j.connectedBody == a.head) _endA = j;
                foreach (var j in segments[segments.Length - 1].GetComponents<ConfigurableJoint>())
                    if (b && j.connectedBody == b.head) _endB = j;
                if (a && b) SetupStretch();
            }
        }

        /// <summary>
        /// Joint bend limits are measured from the relative pose the joint saw when it was set up,
        /// and the rope starts curved. Re-anchor every rope joint against a STRAIGHT pose so the
        /// limits mean "bend away from straight": segment-to-segment = aligned with the previous
        /// segment; head joints = sticking straight out of the back of the head.
        /// </summary>
        void RebaseJointLimits()
        {
            if (segments == null || !a || !b) return;
            foreach (var seg in segments)
            {
                foreach (var j in seg.GetComponents<ConfigurableJoint>())
                {
                    var other = j.connectedBody;
                    if (!other) continue;
                    Quaternion straight;
                    if (other == a.head) straight = Quaternion.LookRotation(-a.head.transform.forward, a.head.transform.up);
                    else if (other == b.head) straight = Quaternion.LookRotation(b.head.transform.forward, b.head.transform.up);
                    else straight = other.transform.rotation;

                    Quaternion saved = seg.transform.rotation;
                    seg.transform.rotation = straight;
                    Physics.SyncTransforms();
                    j.connectedBody = null;   // reconnecting re-captures the reference pose
                    j.connectedBody = other;
                    seg.transform.rotation = saved;
                    Physics.SyncTransforms();
                }
            }
        }

        /// <summary>
        /// Rope TENSION pulling on this character: the end joint's force magnitude, directed along
        /// the rope a little way out from the head (the first segment is locked straight out of the
        /// head, so its own direction doesn't show where the rope goes). Use for towing/hanging.
        /// </summary>
        public Vector3 PullOn(BalloonCharacter c)
        {
            ConfigurableJoint j; Rigidbody seg;
            int look = Mathf.Min(2, segments.Length - 1);
            if (c == a) { j = _endA; seg = segments[look]; }
            else if (c == b) { j = _endB; seg = segments[segments.Length - 1 - look]; }
            else return Vector3.zero;
            if (!j) return Vector3.zero;

            Vector3 anchor = c.head.transform.TransformPoint(headBackAnchor);
            return (seg.position - anchor).normalized * j.currentForce.magnitude;
        }

        /// <summary>
        /// The actual force (world space) the rope-to-head joint applies to the head right now,
        /// including the shear from the locked end (e.g. the weight of rope sticking out of the head).
        /// Joint.currentForce is what the joint applies to its own body (the segment), so the head
        /// gets the negative. Use for vertical load (jump assist), not for pull direction.
        /// </summary>
        public Vector3 ForceOnHead(BalloonCharacter c)
        {
            ConfigurableJoint j = c == a ? _endA : c == b ? _endB : null;
            return j ? -j.currentForce : Vector3.zero;
        }

        void Start()
        {
            if (!a || !b) { enabled = false; return; }
            a.partner = b;
            b.partner = a;
            a.tube = b.tube = this;

            // The rope passes through its own characters' colliders: it is tied to their heads, and
            // snagging on bodies while walking feels bad. It still hits the world, props and itself.
            var charCols = new System.Collections.Generic.List<Collider>();
            charCols.AddRange(a.GetComponentsInChildren<Collider>());
            charCols.AddRange(b.GetComponentsInChildren<Collider>());
            foreach (var seg in segments)
            {
                var sc = seg.GetComponent<Collider>();
                foreach (var cc in charCols) Physics.IgnoreCollision(sc, cc, true);
            }

            // Near neighbours overlap when the rope bends sharply; letting them collide jams the
            // chain and pumps energy into it. Far segments still collide, so the rope can tangle.
            for (int i = 0; i < segments.Length; i++)
                for (int j = i + 1; j < segments.Length && j - i < selfCollisionSkip; j++)
                    Physics.IgnoreCollision(segments[i].GetComponent<Collider>(), segments[j].GetComponent<Collider>(), true);
        }

        void FixedUpdate()
        {
            if (segments == null) return;
            // Platformer gravity, added the same way the characters add theirs.
            Vector3 extraGravity = Physics.gravity * (ropeGravityScale - 1f);
            foreach (var s in segments) s.AddForce(extraGravity, ForceMode.Acceleration);
            UpdateStretch(Time.fixedDeltaTime);
            KeepEndOnHead(_endA, a, ref _headScaleA);
            KeepEndOnHead(_endB, b, ref _headScaleB);
            UpdatePoints();
        }

        float _headScaleA = 1f, _headScaleB = 1f;

        /// <summary>
        /// The head changes size when it inflates / lends air, and a joint's anchor doesn't follow that by itself:
        /// re-place the rope's end on the back of the head at its current size.
        /// </summary>
        void KeepEndOnHead(ConfigurableJoint j, BalloonCharacter c, ref float lastScale)
        {
            if (!j || !c) return;
            float s = c.head.transform.localScale.x;
            if (Mathf.Abs(s - lastScale) < 0.0001f) return;
            lastScale = s;
            j.connectedAnchor = headBackAnchor * s; // the joint keeps its anchor in unscaled metres
        }

        void LateUpdate() => UpdatePoints(); // interpolated poses, for drawing

        /// <summary>
        /// Rope centreline: A's head anchor, every segment centre, B's head anchor. Also refreshes
        /// PathLength. Runs every physics step (gameplay reads StretchRatio) and every frame (drawing).
        /// </summary>
        void UpdatePoints()
        {
            if (!a || !b || segments == null || _points == null) return;
            int n = segments.Length, count = n + 2;
            _points[0] = a.head.transform.TransformPoint(headBackAnchor);
            for (int i = 0; i < n; i++) _points[i + 1] = segments[i].transform.position;
            _points[n + 1] = b.head.transform.TransformPoint(headBackAnchor);

            float path = 0f;
            for (int i = 0; i < count - 1; i++) path += Vector3.Distance(_points[i], _points[i + 1]);
            PathLength = path;
        }

        /// <summary>Rope centreline points (head anchor, segment centres, head anchor). Read-only.</summary>
        public Vector3[] Points => _points;

        /// <summary>True if the collider belongs to this rope (characters must not stand on it).</summary>
        public bool IsRope(Collider c) => c && c.transform.parent == transform;

        /// <summary>0 = slack, 1 = straight and taut (measured along the rope, so wrapping counts).</summary>
        public float Tension01
        {
            get
            {
                if (!a || !b) return 0f;
                float straight = Vector3.Distance(a.head.transform.TransformPoint(headBackAnchor), b.head.transform.TransformPoint(headBackAnchor));
                // Taut when the heads are as far apart as the rope allows along its current path.
                return Mathf.InverseLerp(0.85f, 1f, straight / Mathf.Max(0.01f, PathLength));
            }
        }
    }
}
