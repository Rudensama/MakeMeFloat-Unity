using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Walking, camera relative. Pushes the body only (the head follows through the neck, which gives
    /// the wobble). Also the rope interplay that comes out of the forces:
    ///   - hauling: walking against a taut rope slows you to towSpeedMultiplier;
    ///   - towed: idle feet only GRIP (idleGripAccel), so a strong pull turns, then drags you;
    ///   - pushing: walking into the partner shoves them along at haul speed;
    ///   - hanging: a taut rope in mid-air damps the pendulum swing.
    /// </summary>
    public class BalloonLocomotion : BalloonModule
    {
        [Header("Walk")]
        public float moveSpeed = 6.8f; // tile levels: a running full jump clears a 1-tile (4 m) gap
        public float groundAccel = 55f;
        public float airAccel = 30f;
        public float floatAccel = 20f;

        [Header("Towing (rope)")]
        [Tooltip("Your speed while hauling an idle partner behind you.")]
        [Range(0.3f, 1f)] public float towSpeedMultiplier = 0.75f;
        [Tooltip("Horizontal rope pull (N) above which the rope counts as towing. Keep well above the rope just " +
                 "hanging off the head (~4.6 N), or walking forward counts as hauling.")]
        public float towForceThreshold = 10f;
        [Tooltip("Idle grip (m/s²): most braking an idle, non-bracing balloon's feet give. Stronger pulls slide it.")]
        public float idleGripAccel = 9f;

        [Header("Hanging (rope, in the air)")]
        [Tooltip("Horizontal damping (1/s) while hanging from a taut rope (not floating). Stops long pendulum swings.")]
        public float hangingSwingDamping = 2.5f;
        [Tooltip("Rope pull (N) above which an airborne character counts as hanging (rope alone lifted in a jump ~14 N).")]
        public float hangingForceThreshold = 30f;

        /// <summary>World direction the player is steering (zero when no input).</summary>
        public Vector3 MoveIntent { get; private set; }
        /// <summary>Raw input in world space (before walls).</summary>
        public Vector3 InputDirection { get; private set; }
        /// <summary>Direction the body should face this step (move direction, or raw input when a wall cancels it).</summary>
        public Vector3 SteerDirection { get; private set; }
        /// <summary>1 = free, lower = slowed by hauling / pushing the partner.</summary>
        public float TowFactor { get; private set; } = 1f;
        public bool IsBeingTowed { get; private set; }
        public bool IsHanging { get; private set; }
        public bool IsPushing { get; private set; }
        public bool IsBeingPushed { get; private set; }

        Vector3 _moveDir;
        bool _hasInput;
        int _pushFrames;
        Vector3 _pushDir;
        BalloonObstacles _obstacles;

        /// <summary>Called by the partner while they walk into us. Lasts a couple of physics steps.</summary>
        public void ReceivePush(Vector3 dir)
        {
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.0001f) return;
            _pushDir = dir.normalized;
            _pushFrames = 2;
        }

        protected override void Awake()
        {
            base.Awake();
            _obstacles = GetComponent<BalloonObstacles>();
        }

        protected override void Register(bool on)
        {
            Step(on, BalloonSteps.Steer, Steer);
            Step(on, BalloonSteps.Move, Move);
        }

        void Steer(float dt)
        {
            Vector3 input = WorldInput();
            InputDirection = input;
            _moveDir = _obstacles && _obstacles.isActiveAndEnabled ? _obstacles.Resolve(input, Character.IsFloating) : input;
            _hasInput = input.sqrMagnitude > 0.01f;
            SteerDirection = _moveDir.sqrMagnitude > 0.04f ? _moveDir : input;
        }

        Vector3 WorldInput()
        {
            var c = Character;
            Vector2 m = c.Input.Move;
            if (m.sqrMagnitude < 0.0001f) return Vector3.zero;

            Vector3 fwd = Vector3.forward, right = Vector3.right;
            if (c.viewReference)
            {
                fwd = BalloonCharacter.Flat(c.viewReference.forward, Vector3.forward);
                right = BalloonCharacter.Flat(c.viewReference.right, Vector3.right);
            }
            // Side-on levels: left / right only (depth is locked by LevelSettings).
            Vector3 dir = LevelSettings.IsSideOn ? right * m.x : right * m.x + fwd * m.y;
            return Vector3.ClampMagnitude(dir, 1f);
        }

        void Move(float dt)
        {
            var c = Character;
            Rigidbody body = c.body;
            Vector3 moveDir = _moveDir;
            bool hasInput = _hasInput, grounded = c.IsGrounded, floating = c.IsFloating;
            var brace = c.Brace;
            bool bracing = brace && brace.IsBracing;
            var partner = c.partner;

            // Horizontal rope pull on our head (real force from the rope's end joint).
            Vector3 pull = c.tube ? c.tube.PullOn(c) : Vector3.zero;
            pull.y = 0f;
            float pullMag = pull.magnitude;
            bool ropeTaut = pullMag > towForceThreshold;
            Vector3 pullDir = ropeTaut ? pull / pullMag : Vector3.zero;

            // Hauling: walking against the rope slows us down.
            float targetTow = 1f;
            MoveIntent = hasInput && moveDir.sqrMagnitude > 0.01f ? moveDir.normalized : Vector3.zero;
            // Walking the same way as the partner: nobody is being hauled, the rope just trails.
            bool partnerWalksWithUs = partner && Vector3.Dot(partner.MoveIntent, MoveIntent) > 0.5f;
            if (ropeTaut && !partnerWalksWithUs && moveDir.sqrMagnitude > 0.01f)
            {
                float against = -Vector3.Dot(pullDir, moveDir.normalized); // 1 = rope pulls straight back
                if (against > 0f) targetTow = Mathf.Lerp(1f, towSpeedMultiplier, against);
            }

            // Pushing: walking into the partner shoves them along at haul speed.
            IsPushing = _obstacles && _obstacles.PartnerAhead && partner && moveDir.sqrMagnitude > 0.01f;
            if (IsPushing)
            {
                targetTow = Mathf.Min(targetTow, towSpeedMultiplier);
                if (partner.Locomotion) partner.Locomotion.ReceivePush(moveDir);
            }
            TowFactor = Mathf.MoveTowards(TowFactor, targetTow, dt * 2.5f);

            float accel = floating ? floatAccel : grounded ? groundAccel : airAccel;
            float speed = moveSpeed * TowFactor * (brace ? brace.SpeedMultiplier : 1f);

            // Relative to what we stand on, so moving platforms carry us.
            Vector3 vel = body.linearVelocity - c.GroundVelocity;
            Vector3 horiz = new Vector3(vel.x, 0f, vel.z);
            Vector3 target = moveDir * speed;

            IsHanging = false;
            if (!grounded && !floating && c.tube && c.tube.PullOn(c).magnitude > hangingForceThreshold)
            {
                IsHanging = true;
                body.AddForce(-horiz * hangingSwingDamping * c.TotalMass, ForceMode.Force);
            }

            IsBeingTowed = false;
            IsBeingPushed = false;
            if (_pushFrames > 0) _pushFrames--;
            if (!grounded && !hasInput) return; // in the air with no input: keep momentum

            Vector3 change = target - horiz;

            // Idle, not bracing: feet only GRIP. A weak pull just turns the balloon; a strong one slides it.
            bool idleGrip = grounded && !hasInput && !bracing;
            if (idleGrip && ropeTaut && Vector3.Dot(horiz, pullDir) > 0.3f) IsBeingTowed = true;

            // Being pushed while idle: give way instead of braking against the shove.
            if (grounded && _pushFrames > 0 && !hasInput && !bracing)
            {
                float along = Vector3.Dot(change, _pushDir);
                if (along < 0f) { change -= _pushDir * along; IsBeingPushed = true; }
            }

            if (grounded) change = Vector3.ProjectOnPlane(change, c.Ground.GroundNormal);
            Vector3 a = Vector3.ClampMagnitude(change / dt, idleGrip ? idleGripAccel : accel);
            body.AddForce(a * c.TotalMass, ForceMode.Force); // whole character reaches the target speed
        }
    }
}
