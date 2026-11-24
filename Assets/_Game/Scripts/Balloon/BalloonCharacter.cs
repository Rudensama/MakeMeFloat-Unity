using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Balloon character: an always-upright capsule body (tilt frozen, yaw only) and a big sphere
    /// head on a springy neck joint. External pulls (the rope) hit the head first, the head tilts
    /// toward the pull, and only then does the body get dragged along.
    ///
    /// Platformer feel: no air damping, quick acceleration, heavier gravity on the way down.
    /// Jump launch speed is solved from <see cref="jumpHeight"/> under that gravity, so the
    /// float (see <see cref="BalloonInflation"/>) can guarantee it always beats a max jump.
    ///
    /// All simulation happens in FixedUpdate from <see cref="BalloonInput"/>, so the same code can
    /// run on the host for both players once networking is added.
    /// </summary>
    [DefaultExecutionOrder(-10)]
    public class BalloonCharacter : MonoBehaviour
    {
        [Header("Parts (filled by BalloonFactory)")]
        public Rigidbody body;
        public Rigidbody head;
        public CapsuleCollider bodyCollider;
        public ConfigurableJoint neck;
        public BalloonInflation inflation;
        [Tooltip("Swapped onto body and head while airborne (zero friction) so walls don't eat jumps.")]
        public PhysicsMaterial airborneMaterial;

        [Header("Links")]
        public BalloonCharacter partner;
        [Tooltip("Set at runtime by the tube. Rope segments are ignored by the ground check.")]
        public BalloonTube tube;
        [Tooltip("Movement is relative to this transform's yaw. Defaults to Camera.main.")]
        public Transform viewReference;

        [Header("Gravity (platformer)")]
        [Tooltip("Multiple of world gravity felt going up. Platformers use 2-3x: same jump height, " +
                 "faster rise and a short apex instead of a floaty hang.")]
        [Range(0.1f, 4f)] public float gravityScale = 3.2f;
        [Tooltip("Extra gravity while falling (not floating). >1 = snappy platformer landings: comes down faster than it went up.")]
        public float fallGravityMultiplier = 1.5f;
        [Tooltip("Terminal fall speed (m/s). Air resistance grows with speed (v²), so falls keep accelerating " +
                 "and ease into this speed rather than hitting a hard cap. 0 = no limit.")]
        public float maxFallSpeed = 8f;
        [Tooltip("Air damping on the body. 0 = none (platformer).")]
        public float airDamping = 0f;
        [Tooltip("Small head damping so the head trails and wobbles a little.")]
        public float headAirDamping = 0.3f;

        [Header("Walk")]
        public float moveSpeed = 6.8f; // tile levels: a running full jump clears a 1-tile (4 m) gap
        public float groundAccel = 55f;
        public float airAccel = 30f;
        public float floatAccel = 20f;

        [Header("Jump")]
        [Tooltip("Max jump: how high the feet rise above take-off. Launch speed is solved from this.")]
        public float jumpHeight = 2.15f; // tile levels: clears a 0.5-tile (2 m) ledge
        [Tooltip("Multiplier on the solved jump height. Leave at 1: the rope's drag on a jump is cancelled by jumpIgnoresRopeWeight instead.")]
        public float jumpRopeCompensation = 1f;
        [Tooltip("While rising from your own jump, cancel the rope's downward pull on your head, so jump height doesn't depend on " +
                 "how the rope happens to lie (it varied 1.4-1.7 m). Only while the partner is on the ground: a dangling partner's weight still counts.")]
        public bool jumpIgnoresRopeWeight = true;
        [Tooltip("Most downward rope pull (N) the jump assist will cancel.")]
        public float jumpRopeAssistMax = 200f;
        [Tooltip("While airborne from your own jump, cancel the rope's SIDEWAYS drag on your head while the rope is slack " +
                 "(on the ground friction resists it; in the air it would drag you toward the rope's side).")]
        public bool jumpIgnoresRopeSideDrag = true;
        [Tooltip("Rope stretch ratio up to which side drag is fully cancelled...")]
        public float sideDragSlackStretch = 1.05f;
        [Tooltip("...fading out by this stretch ratio: a taut rope still yanks you (can't jump past its reach).")]
        public float sideDragTautStretch = 1.15f;
        [Tooltip("Coyote time: you can still jump this long after walking off an edge.")]
        public float coyoteTime = 0.12f;
        [Tooltip("Jump buffer: a press this long before landing still jumps on touchdown.")]
        public float jumpBufferTime = 0.15f;
        [Tooltip("After a jump, ignore 'grounded' for this long so the ground check can't re-arm coyote time (no double jumps).")]
        public float jumpGroundLockout = 0.15f;
        [Tooltip("Variable jump height: gravity multiplier while still rising after the jump button is released. " +
                 "Higher = shorter hop on a quick tap. Holding the button gives the full jumpHeight.")]
        public float jumpCutGravityMultiplier = 1.5f;

        [Header("Towing (dragging your partner with the rope)")]
        [Tooltip("Your speed while hauling an idle partner behind you.")]
        [Range(0.3f, 1f)] public float towSpeedMultiplier = 0.75f;
        [Tooltip("Horizontal rope pull (N) above which the rope counts as towing. Must stay well above the pull of the " +
                 "rope just hanging off the head (4.6 N), or walking forward counts as hauling and slows you down.")]
        public float towForceThreshold = 10f;
        [Tooltip("Idle grip (m/s²): the most braking an idle, non-bracing balloon's feet can give. Pulls/shoves stronger " +
                 "than this (times its mass) slide it along; weaker ones only turn it. Bracing grips much harder.")]
        public float idleGripAccel = 9f;
        [Tooltip("Extra yaw damping (1/s) while not steering.")]
        public float idleTurnDamping = 3f;
        [Tooltip("Not steering: how strongly the last facing is kept (yaw accel per radian; steering uses turnStrength). " +
                 "Soft on purpose: the rope can turn you a bit while it drags you.")]
        public float idleFacingStrength = 30f;
        [Tooltip("Horizontal damping (1/s) while hanging from a taut rope in the air (not floating). " +
                 "Stops a dangling partner swinging like a long pendulum; normal jumps are unaffected.")]
        public float hangingSwingDamping = 2.5f;
        [Tooltip("Rope pull (N) above which an airborne character counts as hanging. Above the weight of the whole rope " +
                 "lifted in a jump (~14 N), far below a dangling partner (60-90 N).")]
        public float hangingForceThreshold = 30f;

        [Header("Facing (body tilt is frozen on the rigidbody; only the head tilts)")]
        [Tooltip("Steering stiffness (yaw acceleration per radian of error). Also what holds the body's facing against pulls.")]
        public float turnStrength = 150f;
        public float turnDamping = 16f;
        [Tooltip("Multiplies the body's turning inertia: outside pushes/pulls (partner, rope, neck) barely turn it, " +
                 "while your own steering is unaffected (it works in acceleration).")]
        public float bodyYawInertiaScale = 10f;

        [Header("Brace (hold to resist being dragged)")]
        [Range(0f, 1f)] public float braceMoveMultiplier = 0.2f;
        public float braceSpring = 140f;
        public float braceDamping = 18f;
        [Tooltip("Max acceleration the brace can apply. Above this you get dragged anyway.")]
        public float braceMaxAccel = 45f;

        [Header("Ground check")]
        public LayerMask groundMask = ~0;
        public float groundCheckExtra = 0.15f;
        [Tooltip("Steeper than this is a wall, not ground.")]
        public float maxGroundAngle = 55f;

        [Header("Walls")]
        [Tooltip("How far ahead of the body/head to look for a wall in the move direction.")]
        public float wallCheckDistance = 0.1f;

        [Header("Steps (stairs, bricks, curbs)")]
        [Tooltip("Walking into a ledge up to this high steps you up onto it, like a slope. Higher needs a jump.")]
        public float maxStepHeight = 0.35f;
        [Tooltip("How far ahead of the body to look for a step.")]
        public float stepCheckDistance = 0.3f;
        [Tooltip("Clears the step by this much (m).")]
        public float stepClearance = 0.04f;

        // --- runtime state ---
        BalloonInput _input;
        float _jumpBufferTimer;
        float _coyoteTimer;
        float _jumpLockoutTimer;
        bool _jumpRising;   // in the up-phase of our own jump (variable height applies only here)
        bool _jumpAirborne; // in the air because of our own jump (until we land)
        Rigidbody[] _bodyAndHead;
        bool _partnerAhead;   // our move direction is pressing into the partner this step
        int _pushFrames;      // >0 while the partner is pushing us (set by their ReceivePush)
        Vector3 _pushDir;
        bool _inflateQueued;
        bool _braceActive;
        SphereCollider _headCollider;
        readonly RaycastHit[] _castHits = new RaycastHit[16];
        Vector3 _braceAnchor;
        Vector3 _desiredFacing = Vector3.forward;
        float _towFactor = 1f;
        bool _groundMaterialsCached, _airMaterialOn;
        PhysicsMaterial _bodyGroundMaterial, _headGroundMaterial;

        Collider _groundCollider;
        Vector3 _groundPoint;
        Collider _cachedPlatformCollider;
        MovingPlatform _cachedPlatform;

        public bool IsGrounded { get; private set; }
        /// <summary>Rising in our own jump (not a float).</summary>
        public bool IsJumpRising => _jumpRising;
        /// <summary>Airborne from our own jump.</summary>
        public bool IsJumpAirborne => _jumpAirborne;
        /// <summary>World direction the player is steering (zero when no input).</summary>
        public Vector3 MoveIntent { get; private set; }
        public Vector3 GroundNormal { get; private set; } = Vector3.up;
        /// <summary>Velocity of whatever we stand on (moving platform, seesaw, partner's head...).</summary>
        public Vector3 GroundVelocity { get; private set; }
        public bool IsBracing => _braceActive;
        public float TotalMass => body.mass + head.mass;
        public Vector3 Center => (body.worldCenterOfMass * body.mass + head.worldCenterOfMass * head.mass) / TotalMass;

        /// <summary>Bottom of the (always upright) body.</summary>
        public float FeetY => body.position.y - bodyCollider.height * 0.5f;
        /// <summary>Feet height the last time we stood on something.</summary>
        public float LastGroundY { get; private set; }
        /// <summary>Downward acceleration this character feels going up / hovering (positive number).</summary>
        public float EffectiveGravity => -Physics.gravity.y * gravityScale;
        /// <summary>Launch speed that reaches exactly <see cref="jumpHeight"/>.</summary>
        public float JumpVelocity { get; private set; }
        /// <summary>1 = free, lower = slowed by hauling the partner.</summary>
        public float TowFactor => _towFactor;
        /// <summary>True while the rope is dragging us and we are letting it (not bracing).</summary>
        public bool IsBeingTowed { get; private set; }
        /// <summary>Airborne and held up by a taut rope (swing is damped).</summary>
        public bool IsHanging { get; private set; }
        /// <summary>We are walking into the partner and shoving them along.</summary>
        public bool IsPushing { get; private set; }
        /// <summary>The partner is shoving us and we are letting them (idle, not bracing).</summary>
        public bool IsBeingPushed { get; private set; }

        /// <summary>Called by the partner while they walk into us. Lasts a couple of physics steps.</summary>
        public void ReceivePush(Vector3 dir)
        {
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.0001f) return;
            _pushDir = dir.normalized;
            _pushFrames = 2;
        }
        /// <summary>True while our input is pushing against a wall (input is redirected along it).</summary>
        public bool IsTouchingWall { get; private set; }
        /// <summary>Horizontal normal of the wall we're sliding on (valid while IsTouchingWall).</summary>
        public Vector3 WallNormal { get; private set; }
        /// <summary>The facing the body steers toward (last move direction).</summary>
        public Vector3 DesiredFacing => _desiredFacing;
        /// <summary>Can jump right now (grounded, or within coyote time).</summary>
        public bool CanJump => _coyoteTimer > 0f;

        /// <summary>Feed input. Call every Update (local) or on receive (network).</summary>
        public void SetInput(BalloonInput input)
        {
            _input.Move = Vector2.ClampMagnitude(input.Move, 1f);
            _input.BraceHeld = input.BraceHeld;
            _input.JumpHeld = input.JumpHeld;
            if (input.JumpPressed) _jumpBufferTimer = jumpBufferTime;
            if (input.InflatePartnerPressed) _inflateQueued = true;
            if (input.GrabPressed) _grabQueued = true;
        }

        bool _grabQueued;
        /// <summary>Grab button pressed since the last call (read by <see cref="BalloonGrab"/> in the physics step).</summary>
        public bool TakeGrabPress() { bool g = _grabQueued; _grabQueued = false; return g; }
        /// <summary>Set by BalloonGrab while hanging on a static grab point: jump works in mid-air (it lets go and jumps).</summary>
        public bool AllowAirJump { get; set; }
        /// <summary>Counts jumps actually performed (BalloonGrab lets go when it changes).</summary>
        public int JumpCount { get; private set; }
        /// <summary>Set by BalloonGrab while holding: the body turns to face this world point instead of the move direction.</summary>
        public Vector3? FaceTarget { get; set; }
        bool _facingTarget;

        void Awake()
        {
            if (!inflation) inflation = GetComponent<BalloonInflation>();
            _headCollider = head.GetComponent<SphereCollider>();
            body.linearDamping = airDamping;
            head.linearDamping = headAirDamping;
            body.inertiaTensor *= bodyYawInertiaScale; // only yaw is free on the body
            JumpVelocity = SolveLaunchSpeed(jumpHeight * jumpRopeCompensation);
            LastGroundY = FeetY;
        }

        void Start()
        {
            if (!viewReference && Camera.main) viewReference = Camera.main.transform;
            _desiredFacing = Flat(body.transform.forward, Vector3.forward);
        }

        void OnValidate()
        {
            if (Application.isPlaying && body) JumpVelocity = SolveLaunchSpeed(jumpHeight * jumpRopeCompensation);
        }

        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;

            bool floating = inflation && inflation.IsFloating;

            // Platformer gravity: scaled on the way up, heavier on the way down (not while floating,
            // the float shapes its own descent).
            float scale = gravityScale;
            // Only while actually airborne: standing on the ground the solver leaves a tiny negative
            // vertical speed, and heavier "fall" gravity there would just press us into the floor
            // (big friction, sluggish towing and pushing).
            if (!floating && !IsGrounded && body.linearVelocity.y < 0f) scale *= fallGravityMultiplier;

            // Variable jump height: let go of jump while still rising -> heavier gravity -> short hop.
            // Only for our own jump, so floats, platforms and rope yanks aren't affected.
            if (_jumpRising)
            {
                if (floating || body.linearVelocity.y <= 0f) _jumpRising = false;
                else if (!_input.JumpHeld) scale *= jumpCutGravityMultiplier;
            }

            // Consistent jumps: during our own jump's rise, the rope's downward drag on the head
            // (which depends on how the rope happens to lie) is cancelled. Not when the partner is
            // hanging off us: then their weight is real load we should feel.
            // Jumping together counts too: the rope's weight is shared, not a hanging partner.
            if (_jumpRising && jumpIgnoresRopeWeight && tube && (!partner || partner.IsGrounded || partner.IsJumpRising))
            {
                Vector3 load = tube.ForceOnHead(this);
                if (load.y < 0f) head.AddForce(Vector3.up * Mathf.Min(-load.y, jumpRopeAssistMax), ForceMode.Force);
            }

            // Same jump, sideways: a slack rope shouldn't drag us toward its side in mid-air.
            // Fades out as the rope goes taut, so the partner's real pull still applies.
            if (_jumpAirborne)
            {
                if ((IsGrounded && _jumpLockoutTimer <= 0f) || floating) _jumpAirborne = false;
                else if (jumpIgnoresRopeSideDrag && tube && (!partner || partner.IsGrounded || partner.IsJumpAirborne))
                {
                    float slack = 1f - Mathf.InverseLerp(sideDragSlackStretch, sideDragTautStretch, tube.StretchRatio);
                    Vector3 side = tube.ForceOnHead(this); side.y = 0f;
                    if (slack > 0f) head.AddForce(-side * slack, ForceMode.Force);
                }
            }
            Vector3 extra = Physics.gravity * (scale - 1f);
            body.AddForce(extra, ForceMode.Acceleration);
            head.AddForce(extra, ForceMode.Acceleration);

            // Balloon terminal velocity: free falls top out at a gentle speed (not while floating,
            // the float shapes its own descent).
            if (maxFallSpeed > 0f && !floating && !IsGrounded)
                foreach (var rb in _bodyAndHead ??= new[] { body, head })
                {
                    Vector3 v = rb.linearVelocity;
                    if (v.y >= 0f) continue;
                    // Air resistance ~ v²: the fall keeps accelerating, easing into the terminal
                    // speed instead of hitting a hard ceiling right after the apex.
                    float k = v.y / maxFallSpeed;
                    rb.AddForce(Vector3.up * (-Physics.gravity.y * scale * k * k), ForceMode.Acceleration);
                    if (v.y < -maxFallSpeed) { v.y = -maxFallSpeed; rb.linearVelocity = v; } // safety (rope yanks)
                }

            CheckGround(dt);
            ApplyContactMaterial();

            // Input direction, then redirected along any wall we're pushing into: never push into a
            // wall (that friction is what glued you to it), slide along its surface instead.
            Vector3 input = GetWorldMoveDirection();
            // A low ledge ahead (stair, brick) is stepped onto instead of being treated as a wall.
            bool stepping = !floating && TryStepUp(input);
            Vector3 moveDir = stepping ? input : SlideAlongWalls(input);
            bool hasInput = input.sqrMagnitude > 0.01f;

            ApplyBalance(moveDir.sqrMagnitude > 0.04f ? moveDir : input, dt);
            ApplyMovement(moveDir, hasInput, floating, dt);
            ApplyBrace();
            ApplyJump(dt, floating);

            if (_inflateQueued)
            {
                _inflateQueued = false;
                if (partner && partner.inflation && inflation)
                    partner.inflation.TryInflate(inflation);
            }
        }

        /// <summary>Airborne: frictionless body and head, so running into a wall mid-jump slides
        /// up/down its face instead of the impact's friction eating the jump.</summary>
        void ApplyContactMaterial()
        {
            if (!airborneMaterial) return;
            if (!_groundMaterialsCached)
            {
                _groundMaterialsCached = true;
                _bodyGroundMaterial = bodyCollider.sharedMaterial;
                _headGroundMaterial = _headCollider ? _headCollider.sharedMaterial : null;
            }
            bool air = !IsGrounded;
            if (air == _airMaterialOn) return;
            _airMaterialOn = air;
            bodyCollider.sharedMaterial = air ? airborneMaterial : _bodyGroundMaterial;
            if (_headCollider) _headCollider.sharedMaterial = air ? airborneMaterial : _headGroundMaterial;
        }

        void CheckGround(float dt)
        {
            Transform bt = body.transform;
            float radius = bodyCollider.radius * 0.9f;
            float halfHeight = bodyCollider.height * 0.5f;
            Vector3 origin = bt.TransformPoint(bodyCollider.center);
            float castDist = halfHeight - radius + groundCheckExtra;

            IsGrounded = false;
            GroundNormal = Vector3.up;

            // Cast straight down in world space.
            var hits = Physics.SphereCastAll(origin, radius, Vector3.down, castDist, groundMask, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            foreach (var h in hits)
            {
                if (h.distance <= 0f) continue; // overlapping at start (usually our own colliders)
                var rb = h.collider.attachedRigidbody;
                if (rb == body || rb == head) continue;
                if (tube && tube.IsRope(h.collider)) continue;
                if (Vector3.Angle(h.normal, Vector3.up) > maxGroundAngle) continue;
                if (h.distance < best)
                {
                    best = h.distance;
                    IsGrounded = true;
                    GroundNormal = h.normal;
                    _groundCollider = h.collider;
                    _groundPoint = h.point;
                }
            }

            // Just jumped: the floor is still within reach of the cast for a few frames. Don't count
            // it, or coyote time re-arms and you get a double jump.
            if (_jumpLockoutTimer > 0f)
            {
                _jumpLockoutTimer -= dt;
                IsGrounded = false;
            }

            GroundVelocity = IsGrounded ? SampleGroundVelocity() : Vector3.zero;
            if (IsGrounded)
            {
                _coyoteTimer = coyoteTime;
                LastGroundY = FeetY;
            }
            else if (_coyoteTimer > 0f) _coyoteTimer -= dt;
        }

        /// <summary>
        /// Remove the part of the move that pushes into a wall (non-walkable surface), keeping the
        /// part along it. Pressing straight into a wall then does nothing, so you slide down it;
        /// pressing into an angled wall moves you along its face. Two passes handle corners.
        /// Dynamic bodies (boxes, the partner) are not walls: you can still push them.
        /// </summary>
        Vector3 SlideAlongWalls(Vector3 move)
        {
            IsTouchingWall = false;
            _partnerAhead = false;
            for (int pass = 0; pass < 2; pass++)
            {
                if (move.sqrMagnitude < 0.0001f) break;
                bool wall = FindWall(move.normalized, out Vector3 n, out bool partnerHit);
                if (pass == 0) _partnerAhead = partnerHit;
                if (!wall) break;
                float into = Vector3.Dot(move, n);
                if (into >= 0f) break;
                move -= n * into;
                IsTouchingWall = true;
                WallNormal = n;
            }
            return move;
        }

        /// <param name="partnerHit">Also reports whether the partner's body/head is right ahead.</param>
        /// <summary>True while climbing a step (stair, brick).</summary>
        public bool IsStepping { get; private set; }
        /// <summary>Height of the last step taken (m), for tuning/tests.</summary>
        public float LastStepHeight { get; private set; }
        readonly Collider[] _stepOverlap = new Collider[16];

        /// <summary>
        /// Step-up: if a low face (stair riser, brick) blocks the feet in the move direction, and its
        /// top is walkable, at most maxStepHeight up, with room for the body on it, give the body
        /// just enough upward speed to clear it while forward motion carries us on. Returns true
        /// while stepping (the face then doesn't count as a wall).
        /// </summary>
        bool TryStepUp(Vector3 move)
        {
            IsStepping = false;
            if (move.sqrMagnitude < 0.01f || !(IsGrounded || _coyoteTimer > 0f)) return false;
            if (body.linearVelocity.y > 1.5f) return false; // already rising (jumping / stepping)

            Vector3 dir = new Vector3(move.x, 0f, move.z).normalized;
            float feet = FeetY;
            Vector3 c = body.position;
            float r = bodyCollider.radius;

            // 1) A face right in front of the feet.
            const float probeR = 0.05f;
            Vector3 low = new Vector3(c.x, feet + probeR + 0.02f, c.z);
            int n = Physics.SphereCastNonAlloc(low, probeR, dir, _castHits, r + stepCheckDistance, groundMask, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue; RaycastHit face = default;
            for (int i = 0; i < n; i++)
            {
                var h = _castHits[i];
                if (h.distance <= 0f || !IsStepSurface(h.collider)) continue;
                if (Vector3.Angle(h.normal, Vector3.up) <= maxGroundAngle) continue; // that's a slope, walkable anyway
                if (h.distance < best) { best = h.distance; face = h; }
            }
            if (best == float.MaxValue) return false;

            // 2) Its top: look down just past the face.
            Vector3 topProbe = face.point + dir * 0.06f;
            topProbe.y = feet + maxStepHeight + 0.05f;
            n = Physics.RaycastNonAlloc(topProbe, Vector3.down, _castHits, maxStepHeight + 0.05f, groundMask, QueryTriggerInteraction.Ignore);
            float topY = float.MinValue; bool walkable = false;
            for (int i = 0; i < n; i++)
            {
                var h = _castHits[i];
                if (!IsStepSurface(h.collider)) continue;
                if (h.point.y > topY) { topY = h.point.y; walkable = Vector3.Angle(h.normal, Vector3.up) <= maxGroundAngle; }
            }
            float height = topY - feet;
            if (!walkable || height < 0.02f || height > maxStepHeight) return false;

            // 3) Room for the body on top (not stepping into a wall or under a low ceiling).
            float half = bodyCollider.height * 0.5f - r;
            Vector3 onTop = new Vector3(c.x, topY + stepClearance + bodyCollider.height * 0.5f, c.z) + dir * (best + 0.05f);
            int o = Physics.OverlapCapsuleNonAlloc(onTop + Vector3.up * half, onTop - Vector3.up * half, r * 0.9f, _stepOverlap, groundMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < o; i++)
                if (IsStepSurface(_stepOverlap[i])) return false;

            // 4) Step: enough upward speed to clear the top under our gravity.
            float need = Mathf.Sqrt(2f * EffectiveGravity * (height + stepClearance));
            foreach (var rb in new[] { body, head })
            {
                Vector3 v = rb.linearVelocity;
                if (v.y < need) { v.y = need; rb.linearVelocity = v; }
            }
            IsStepping = true;
            LastStepHeight = height;
            return true;
        }

        bool IsStepSurface(Collider col)
        {
            var rb = col.attachedRigidbody;
            if (rb == body || rb == head) return false;
            if (partner && (rb == partner.body || rb == partner.head)) return false;
            if (tube && tube.IsRope(col)) return false;
            return true; // boxes count too: you can step onto a low crate
        }

        bool FindWall(Vector3 dir, out Vector3 normal, out bool partnerHit)
        {
            normal = Vector3.zero;
            partnerHit = false;
            float best = float.MaxValue;

            // Body capsule (upright), shrunk a little so the cast starts clear of the wall.
            float r = bodyCollider.radius * 0.95f;
            float half = Mathf.Max(0f, bodyCollider.height * 0.5f - bodyCollider.radius);
            Vector3 c = body.transform.TransformPoint(bodyCollider.center);
            int n = Physics.CapsuleCastNonAlloc(c + Vector3.up * half, c - Vector3.up * half, r, dir, _castHits,
                wallCheckDistance + bodyCollider.radius * 0.05f, groundMask, QueryTriggerInteraction.Ignore);
            ConsiderWallHits(n, ref best, ref normal, ref partnerHit);

            // Head sphere: it's wider than the body, so it usually touches the wall first.
            if (_headCollider)
            {
                float hr = _headCollider.radius * head.transform.lossyScale.x;
                n = Physics.SphereCastNonAlloc(head.transform.TransformPoint(_headCollider.center), hr * 0.95f, dir, _castHits,
                    wallCheckDistance + hr * 0.05f, groundMask, QueryTriggerInteraction.Ignore);
                ConsiderWallHits(n, ref best, ref normal, ref partnerHit);
            }
            return best < float.MaxValue;
        }

        void ConsiderWallHits(int count, ref float best, ref Vector3 normal, ref bool partnerHit)
        {
            for (int i = 0; i < count; i++)
            {
                var h = _castHits[i];
                if (h.distance <= 0f) continue; // started overlapping (own colliders)
                var rb = h.collider.attachedRigidbody;
                if (rb == body || rb == head) continue;
                if (partner && (rb == partner.body || rb == partner.head)) { partnerHit = true; continue; }
                if (rb && !rb.isKinematic) continue; // pushable things aren't walls
                if (tube && tube.IsRope(h.collider)) continue;
                if (Vector3.Angle(h.normal, Vector3.up) <= maxGroundAngle) continue; // walkable slope
                Vector3 flat = new Vector3(h.normal.x, 0f, h.normal.z);
                if (flat.sqrMagnitude < 0.0001f) continue;
                if (h.distance < best) { best = h.distance; normal = flat.normalized; }
            }
        }

        Vector3 SampleGroundVelocity()
        {
            if (_groundCollider != _cachedPlatformCollider)
            {
                _cachedPlatformCollider = _groundCollider;
                _cachedPlatform = _groundCollider.GetComponentInParent<MovingPlatform>();
            }
            if (_cachedPlatform) return _cachedPlatform.GetPointVelocity(_groundPoint);

            var rb = _groundCollider.attachedRigidbody;
            if (rb && !rb.isKinematic) return rb.GetPointVelocity(_groundPoint);
            return Vector3.zero;
        }

        Vector3 GetWorldMoveDirection()
        {
            Vector2 m = _input.Move;
            if (m.sqrMagnitude < 0.0001f) return Vector3.zero;

            Vector3 fwd = Vector3.forward, right = Vector3.right;
            if (viewReference)
            {
                fwd = Flat(viewReference.forward, Vector3.forward);
                // Side-on camera looks horizontally: "up" on the stick would be into the screen,
                // which LevelSettings freezes anyway. Use the camera's own right for x.
                right = Flat(viewReference.right, Vector3.right);
            }

            Vector3 dir = right * m.x + fwd * m.y;
            if (LevelSettings.Current && LevelSettings.Current.viewMode == ViewMode.SideOn)
                dir = right * m.x;

            return Vector3.ClampMagnitude(dir, 1f);
        }

        void ApplyBalance(Vector3 moveDir, float dt)
        {
            Vector3 angVel = body.angularVelocity;

            // Holding something: face it, whichever way we walk (drag a box backwards, circle a pole looking at it).
            if (FaceTarget.HasValue)
            {
                Vector3 to = FaceTarget.Value - body.position; to.y = 0f;
                if (to.sqrMagnitude > 0.01f)
                {
                    Vector3 want = to.normalized;
                    // How fast the target direction itself is turning (running round a pole: ~6 rad/s). Damping
                    // against THAT, not against zero, or the body lags far behind and stops facing the pole.
                    float rate = _facingTarget ? Vector3.SignedAngle(_desiredFacing, want, Vector3.up) * Mathf.Deg2Rad / dt : 0f;
                    rate = Mathf.Clamp(rate, -15f, 15f);
                    _facingTarget = true;
                    _desiredFacing = want;
                    Vector3 f0 = Flat(body.transform.forward, _desiredFacing);
                    float e = Vector3.SignedAngle(f0, _desiredFacing, Vector3.up) * Mathf.Deg2Rad;
                    body.AddTorque(Vector3.up * (e * turnStrength - (angVel.y - rate) * turnDamping), ForceMode.Acceleration);
                    return;
                }
            }
            _facingTarget = false;

            // Not steering: a SOFT facing spring that keeps the direction we last walked. Soft on purpose: when the
            // rope drags us, its pull can turn us a bit (no stiff hold that blocks dragging at some angles).
            if (moveDir.sqrMagnitude <= 0.01f)
            {
                float k = idleFacingStrength;
                Vector3 cur = Flat(body.transform.forward, _desiredFacing);
                float err = Vector3.SignedAngle(cur, _desiredFacing, Vector3.up) * Mathf.Deg2Rad;
                float c = 2f * 0.8f * Mathf.Sqrt(k) + idleTurnDamping;
                body.AddTorque(Vector3.up * (err * k - angVel.y * c), ForceMode.Acceleration);
                return;
            }

            // Steering: turn toward the move direction.
            _desiredFacing = moveDir.normalized;
            Vector3 fwd = Flat(body.transform.forward, _desiredFacing);
            float yawErr = Vector3.SignedAngle(fwd, _desiredFacing, Vector3.up) * Mathf.Deg2Rad;
            float yawTorque = yawErr * turnStrength - angVel.y * turnDamping;
            body.AddTorque(Vector3.up * yawTorque, ForceMode.Acceleration);
        }

        /// <param name="moveDir">Desired move (already redirected along walls; may be ~0 when
        /// pushing straight into one).</param>
        /// <param name="hasInput">The player is holding a direction (even if a wall cancels it).</param>
        void ApplyMovement(Vector3 moveDir, bool hasInput, bool floating, float dt)
        {
            // Horizontal rope pull on our head (real force from the rope's end joint).
            Vector3 pull = tube ? tube.PullOn(this) : Vector3.zero;
            pull.y = 0f;
            float pullMag = pull.magnitude;
            bool ropeTaut = pullMag > towForceThreshold;
            Vector3 pullDir = ropeTaut ? pull / pullMag : Vector3.zero;

            // Hauling: walking against the rope slows us to towSpeedMultiplier.
            float targetTow = 1f;
            MoveIntent = hasInput && moveDir.sqrMagnitude > 0.01f ? moveDir.normalized : Vector3.zero;
            // Walking the same way as the partner: nobody is being hauled, the rope just trails.
            bool partnerWalksWithUs = partner && Vector3.Dot(partner.MoveIntent, MoveIntent) > 0.5f;
            if (ropeTaut && !partnerWalksWithUs && moveDir.sqrMagnitude > 0.01f)
            {
                float against = -Vector3.Dot(pullDir, moveDir.normalized); // 1 = rope pulls straight back
                if (against > 0f) targetTow = Mathf.Lerp(1f, towSpeedMultiplier, against);
            }

            // Pushing: walking into the partner shoves them along at the same haul speed as towing.
            IsPushing = _partnerAhead && partner && moveDir.sqrMagnitude > 0.01f;
            if (IsPushing)
            {
                targetTow = Mathf.Min(targetTow, towSpeedMultiplier);
                partner.ReceivePush(moveDir);
            }
            _towFactor = Mathf.MoveTowards(_towFactor, targetTow, dt * 2.5f);

            float accel = floating ? floatAccel : IsGrounded ? groundAccel : airAccel;
            float speed = moveSpeed * _towFactor * (_braceActive ? braceMoveMultiplier : 1f);

            // Move relative to what we stand on so moving platforms carry us.
            Vector3 vel = body.linearVelocity - GroundVelocity;
            Vector3 horiz = new Vector3(vel.x, 0f, vel.z);
            Vector3 target = moveDir * speed;

            // Hanging from a taut rope in mid-air: damp the pendulum swing (horizontal only).
            IsHanging = false;
            if (!IsGrounded && !floating && tube && tube.PullOn(this).magnitude > hangingForceThreshold)
            {
                IsHanging = true;
                body.AddForce(-horiz * hangingSwingDamping * TotalMass, ForceMode.Force);
            }

            // In the air with no input, keep momentum.
            IsBeingTowed = false;
            IsBeingPushed = false;
            if (_pushFrames > 0) _pushFrames--;
            if (!IsGrounded && !hasInput) return;

            Vector3 change = target - horiz;

            // Idle and not bracing: the feet only GRIP (like friction), they don't drive. A rope pull weaker than
            // the grip just turns the balloon (it pulls the back of the head); a stronger one slides it along.
            // Nothing special-cases towing: turn first, then drag, comes out of the forces.
            bool idleGrip = IsGrounded && !hasInput && !_braceActive;
            if (idleGrip && ropeTaut && Vector3.Dot(horiz, pullDir) > 0.3f) IsBeingTowed = true;

            // Being pushed: same idea. An idle, non-bracing balloon gives way instead of braking
            // against the shove. Bracing or walking back turns it into a shoving match.
            if (IsGrounded && _pushFrames > 0 && !hasInput && !_braceActive)
            {
                float along = Vector3.Dot(change, _pushDir);
                if (along < 0f) { change -= _pushDir * along; IsBeingPushed = true; }
            }

            if (IsGrounded) change = Vector3.ProjectOnPlane(change, GroundNormal);
            Vector3 a = Vector3.ClampMagnitude(change / dt, idleGrip ? idleGripAccel : accel);

            // Push the body only: the head follows through the neck, which gives the wobble.
            // Scale by total mass so the character as a whole reaches the target speed.
            body.AddForce(a * TotalMass, ForceMode.Force);
        }

        void ApplyBrace()
        {
            bool want = _input.BraceHeld && IsGrounded;
            if (want && !_braceActive) _braceAnchor = body.position;
            _braceActive = want;
            if (!_braceActive) return;

            // Anchor rides with the ground (moving platforms).
            _braceAnchor += GroundVelocity * Time.fixedDeltaTime;

            // Let the player shuffle while bracing: anchor follows deliberate input slowly.
            // (10% per 50 Hz step, expressed so it doesn't depend on the physics rate.)
            if (_input.Move.sqrMagnitude > 0.01f)
                _braceAnchor = Vector3.Lerp(_braceAnchor, body.position, 1f - Mathf.Pow(0.9f, Time.fixedDeltaTime / 0.02f));

            Vector3 offset = _braceAnchor - body.position;
            offset.y = 0f;
            Vector3 v = body.linearVelocity - GroundVelocity; v.y = 0f;
            Vector3 a = offset * braceSpring - v * braceDamping;
            a = Vector3.ClampMagnitude(a, braceMaxAccel);
            body.AddForce(a * TotalMass, ForceMode.Force);

            // If something drags us far anyway, give up the old spot instead of snapping back.
            if (offset.magnitude > 0.6f) _braceAnchor = body.position;
        }

        void ApplyJump(float dt, bool floating)
        {
            // Buffer: a press stays "wanted" for jumpBufferTime. Coyote: CheckGround keeps
            // _coyoteTimer topped up while grounded and lets it run out after leaving the ground.
            bool wanted = _jumpBufferTimer > 0f;
            if (wanted) _jumpBufferTimer -= dt;

            if (!wanted || floating || (_coyoteTimer <= 0f && !AllowAirJump)) return;
            JumpCount++;

            _jumpBufferTimer = 0f;
            _coyoteTimer = 0f;
            _jumpLockoutTimer = jumpGroundLockout;
            _jumpRising = true;
            _jumpAirborne = true;

            foreach (var rb in new[] { body, head })
            {
                Vector3 v = rb.linearVelocity;
                v.y = Mathf.Max(v.y, 0f) + JumpVelocity;
                rb.linearVelocity = v;
            }
        }

        /// <summary>
        /// Rise height for a launch speed under our gravity and the body's damping, stepped the way
        /// PhysX does (integrate, then damp). Used to solve the jump and by the float's guarantee.
        /// </summary>
        public float SimulateRise(float launchSpeed)
        {
            float dt = Time.fixedDeltaTime, g = EffectiveGravity, damp = 1f / (1f + airDamping * dt);
            float v = launchSpeed, y = 0f;
            for (int i = 0; i < 2000 && v > 0f; i++)
            {
                v = (v - g * dt) * damp;
                if (v > 0f) y += v * dt;
            }
            return y;
        }

        float SolveLaunchSpeed(float height)
        {
            float lo = 0f, hi = 40f;
            for (int i = 0; i < 40; i++)
            {
                float mid = (lo + hi) * 0.5f;
                if (SimulateRise(mid) < height) lo = mid; else hi = mid;
            }
            return (lo + hi) * 0.5f;
        }

        static Vector3 Flat(Vector3 v, Vector3 fallback)
        {
            v.y = 0f;
            return v.sqrMagnitude > 0.0001f ? v.normalized : fallback;
        }
    }
}
