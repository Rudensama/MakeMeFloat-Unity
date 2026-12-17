using System;
using UnityEngine;

namespace MakeMeFloat
{
    public enum InflationState { Idle, Inflating, Deflating, Cooldown }

    /// <summary>
    /// The float move. It is always triggered by the PARTNER: they pump air through the tube,
    /// this balloon's head swells and it rises fast, easing into the peak. There the air leaks out
    /// on a curve (slow, then rushing): the lift fades with it, so it hangs a moment, then falls.
    /// The giver's head shrinks while the air is "borrowed".
    ///
    /// Float height: the peak is measured from the HIGHER of the two players' grounds
    /// (where each last stood), plus a max jump, plus <see cref="aboveJumpMargin"/>.
    ///   - Same ground: you go a bit higher than a jump.
    ///   - Dangling below a partner on a ledge: you rise past the ledge to the same height above it,
    ///     so you always beat the top player's best jump.
    ///
    /// Trigger: this character's FloatPartner press pumps the PARTNER's inflation.
    /// </summary>
    public class BalloonInflation : BalloonModule
    {
        [Header("Float height")]
        [Tooltip("Feet rise this far above a max jump, measured from the higher player's ground.")]
        public float aboveJumpMargin = 1.05f; // tile levels: jump 2.15 + 1.05 = ~3.2 m (0.8 tile)
        [Tooltip("Never rise more than this from where the float started (stale ground data, deep pits).")]
        public float maxRiseDistance = 11f;

        [Header("Rise (inflating)")]
        public float maxRiseSpeed = 10f;
        [Tooltip("Time to reach full rise speed.")]
        public float riseRampTime = 0.3f;
        [Tooltip("0..1 ramp time -> 0..1 of maxRiseSpeed. Ease-in = quick swell, then whoosh.")]
        public AnimationCurve riseSpeedCurve = new AnimationCurve(
            new Keyframe(0f, 0.15f, 0f, 1.2f), new Keyframe(1f, 1f, 1.2f, 0f));
        [Tooltip("Braking near the cap: the rise eases out into the peak instead of overshooting.")]
        public float arriveDecel = 22f;
        [Tooltip("Start the deflate anyway after this long (heavy partner, ceiling).")]
        public float maxRiseTime = 2f;
        [Tooltip("Gain for chasing the target rise speed.")]
        public float riseResponse = 14f;
        [Tooltip("Max lift acceleration on top of cancelling gravity. Caps how much partner weight you can haul up.")]
        public float maxLiftAccel = 30f;

        [Header("Deflate (at the peak)")]
        [Tooltip("How long the air takes to leak out. Lift fades over the same time, so you hang at the top first.")]
        public float deflateDuration = 0.6f;
        [Tooltip("0..1 time -> 0..1 air lost. Ease-in = slow leak at first, then rushes out.")]
        public AnimationCurve deflateCurve = new AnimationCurve(
            new Keyframe(0f, 0f, 0f, 0f), new Keyframe(0.6f, 0.35f, 1.1f, 1.1f), new Keyframe(1f, 1f, 2.6f, 0f));
        public float cooldown = 0.35f;
        [Tooltip("If you land while still deflating, the rest of the deflate plays this many times faster (smoothly, no snap).")]
        public float groundedDeflateSpeedup = 2f;

        [Header("Head size")]
        public float inflatedHeadScale = 1.4f; // 1.8 read as "too big" on the Gus / Poe models
        public float giverHeadScale = 0.6f;
        [Tooltip("0..1 rise progress -> 0..1 head swell. Ease-out = puffs up fast, then fills out.")]
        public AnimationCurve inflateCurve = new AnimationCurve(
            new Keyframe(0f, 0f, 0f, 3f), new Keyframe(1f, 1f, 0f, 0f));
        [Tooltip("Extra air drag while swollen (0 = none).")]
        public float inflatedDrag = 0f;

        [Header("Fit to space")]
        [Tooltip("The swelling head only grows as big as the space around it (corridors, tunnels, low ceilings), so it never clips into walls.")]
        public bool fitToSpace = true;
        [Tooltip("Gap kept between the head and the walls (m).")]
        public float fitMargin = 0.03f;
        [Tooltip("How fast the head may grow back (scale per second) when the space opens up again.")]
        public float fitRegrowRate = 3f;
        public LayerMask fitMask = ~0;

        /// <summary>State changed (Inflating = float started, Deflating = popped at the peak).</summary>
        public event Action<InflationState> StateChanged;

        InflationState _state = InflationState.Idle;
        public InflationState State
        {
            get => _state;
            private set { if (_state == value) return; _state = value; StateChanged?.Invoke(value); }
        }
        public bool IsFloating => State == InflationState.Inflating || State == InflationState.Deflating;

        /// <summary>0..1, how full of borrowed air this head is.</summary>
        public float Inflate01 { get; private set; }

        /// <summary>0..1, how much air this balloon has lent to its partner right now.</summary>
        public float Lent01 { get; private set; }

        /// <summary>Feet height this float is heading for (valid while inflating).</summary>
        public float TargetFeetY { get; private set; }
        /// <summary>Highest feet height reached by the last float (for tuning/tests).</summary>
        public float LastPeakFeetY { get; private set; }

        BalloonInflation _giver;
        float _timer;
        float _popFrom;
        float _deflateT; // 0..1 progress through the deflate curve
        float _startFeetY;
        float _stall;
        float _baseBodyDrag, _baseHeadDrag;
        Vector3 _baseHeadScale;
        Vector3 _neckBaseAnchor;
        float _neckFactor = 1f;

        int _fitProbeMask;

        protected override void Awake()
        {
            base.Awake();
            _fitProbeMask = BalloonLayers.Probe(fitMask);
        }

        void Start()
        {
            var c = Character;
            _baseHeadScale = c.head.transform.localScale;
            _baseBodyDrag = c.body.linearDamping;
            _baseHeadDrag = c.head.linearDamping;
            if (c.neck) _neckBaseAnchor = c.neck.connectedAnchor;
        }

        protected override void Register(bool on) => Step(on, BalloonSteps.Abilities, PumpPartner);

        /// <summary>Our FloatPartner press inflates the partner.</summary>
        void PumpPartner(float dt)
        {
            var c = Character;
            if (c.ConsumePress(BalloonButtons.FloatPartner) && c.partner && c.partner.Inflation)
                c.partner.Inflation.TryInflate(this);
        }

        static float LastGroundY(BalloonCharacter c) => c.Ground ? c.Ground.LastGroundY : c.FeetY;

        /// <summary>Feet height a float started now would aim for.</summary>
        public float ComputeTargetFeetY()
        {
            var c = Character;
            float groundRef = LastGroundY(c);
            if (c.partner) groundRef = Mathf.Max(groundRef, LastGroundY(c.partner));
            float jump = c.Jump ? c.Jump.jumpHeight : 0f;
            float target = groundRef + jump + aboveJumpMargin;
            return Mathf.Min(target, c.FeetY + maxRiseDistance);
        }

        /// <summary>Called by the partner. Returns false if the pump is refused.</summary>
        public bool TryInflate(BalloonInflation giver)
        {
            if (State != InflationState.Idle) return false;
            if (giver && giver.State == InflationState.Inflating) return false; // can't pump while you're full yourself

            _giver = giver;
            State = InflationState.Inflating;
            _timer = 0f;
            _stall = 0f;
            _startFeetY = Character.FeetY;
            TargetFeetY = ComputeTargetFeetY();
            LastPeakFeetY = _startFeetY;
            return true;
        }

        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            _timer += dt;

            switch (State)
            {
                case InflationState.Inflating:
                    UpdateRise(dt);
                    break;
                case InflationState.Deflating:
                {
                    // Landed (e.g. on a platform above)? Stop lifting, but let the air finish leaking
                    // out on the same curve, just faster - never snap the head back in one frame.
                    bool grounded = Character.IsGrounded;
                    _deflateT += dt / Mathf.Max(0.01f, deflateDuration) * (grounded ? groundedDeflateSpeedup : 1f);
                    float t = Mathf.Clamp01(_deflateT);
                    float lost = deflateCurve.Evaluate(t);
                    Inflate01 = _popFrom * (1f - lost);
                    if (!grounded) ApplyFadingLift(1f - lost);
                    if (t >= 1f) { State = InflationState.Cooldown; _timer = 0f; }
                    break;
                }
                case InflationState.Cooldown:
                    Inflate01 = 0f;
                    if (_timer >= cooldown) State = InflationState.Idle;
                    break;
                default:
                    Inflate01 = 0f;
                    break;
            }

            if (IsFloating) LastPeakFeetY = Mathf.Max(LastPeakFeetY, Character.FeetY);
            if (_giver) _giver.Lent01 = Inflate01;
            if (!IsFloating && State != InflationState.Cooldown) _giver = null;

            ApplyHeadScaleAndDrag();
        }

        void UpdateRise(float dt)
        {
            float feet = Character.FeetY;
            float remaining = TargetFeetY - feet;
            float total = Mathf.Max(0.01f, TargetFeetY - _startFeetY);

            // Slow start → full speed, but brake into the cap so the peak lands on it.
            float ramp = riseSpeedCurve.Evaluate(Mathf.Clamp01(_timer / riseRampTime)) * maxRiseSpeed;
            float arrive = Mathf.Sqrt(2f * arriveDecel * Mathf.Max(0f, remaining));
            ApplyRise(Mathf.Min(ramp, arrive));

            // Head swells with progress (and a little straight away so the pump reads instantly).
            float progress = Mathf.Clamp01(1f - remaining / total);
            float swell = Mathf.Max(progress, Mathf.Clamp01(_timer / riseRampTime) * 0.4f);
            Inflate01 = Mathf.Max(Inflate01, inflateCurve.Evaluate(swell));

            // Stalled (ceiling, too heavy to haul): pop.
            float vy = Character.body.linearVelocity.y;
            _stall = _timer > riseRampTime && vy < 0.25f ? _stall + dt : 0f;

            if (remaining <= 0.03f || _stall > 0.25f || _timer > maxRiseTime) StartDeflate();
        }

        void StartDeflate()
        {
            State = InflationState.Deflating;
            _timer = 0f;
            _popFrom = Mathf.Max(Inflate01, 0.01f);
            _deflateT = 0f;
            // At the cap: whatever little upward speed is left goes, so the peak stays on the cap.
            foreach (var rb in Bodies())
            {
                Vector3 v = rb.linearVelocity;
                if (v.y > 0f) { v.y = 0f; rb.linearVelocity = v; }
            }
        }

        /// <summary>Hold against gravity with the remaining air (1 = hover, 0 = normal fall).</summary>
        void ApplyFadingLift(float air)
        {
            float g = Character.EffectiveGravity * air;
            foreach (var rb in Bodies())
                rb.AddForce(Vector3.up * g, ForceMode.Acceleration);
        }

        void ApplyRise(float targetVy)
        {
            float g = Character.EffectiveGravity; // what's left after the character's own balloon lift
            foreach (var rb in Bodies())
            {
                float vy = rb.linearVelocity.y;
                float a = Mathf.Clamp((targetVy - vy) * riseResponse, -maxLiftAccel, maxLiftAccel);
                rb.AddForce(Vector3.up * (a + g), ForceMode.Acceleration);
            }
        }

        void ApplyHeadScaleAndDrag()
        {
            float own = Mathf.Lerp(1f, inflatedHeadScale, Inflate01);
            float lent = Mathf.Lerp(1f, giverHeadScale, Lent01);
            float factor = own * lent;

            // Fit to space: a swelling head only grows as big as the room around it.
            HeadFitLimited = false;
            if (fitToSpace && factor > 1f)
            {
                float maxFactor = Mathf.Max(1f, AvailableHeadRadius() / Mathf.Max(0.01f, BaseHeadRadius));
                // Tighter space: shrink to fit at once (no clipping). More space: grow back smoothly.
                _fitCap = maxFactor < _fitCap ? maxFactor : Mathf.MoveTowards(_fitCap, maxFactor, fitRegrowRate * Time.fixedDeltaTime);
                if (factor > _fitCap) { factor = _fitCap; HeadFitLimited = true; }
            }
            else _fitCap = inflatedHeadScale;

            Vector3 s = _baseHeadScale * factor;
            var c = Character;
            Transform h = c.head.transform;
            if ((h.localScale - s).sqrMagnitude > 0.000001f) h.localScale = s;

            // The head sits ON the body: joints don't follow a size change, so without this a swelling head grew
            // down into the body (18 cm at 1.4x) and a shrunken one hovered above it. Move the neck point on the
            // body up / down by the change in head radius, so the chin-to-body gap stays what it is at rest.
            if (c.neck && Mathf.Abs(factor - _neckFactor) > 0.0001f)
            {
                _neckFactor = factor;
                c.neck.connectedAnchor = _neckBaseAnchor + Vector3.up * (BaseHeadRadius * (factor - 1f));
            }

            c.body.linearDamping = _baseBodyDrag + inflatedDrag * Inflate01;
            c.head.linearDamping = _baseHeadDrag + inflatedDrag * Inflate01;
        }

        // ------------------------------------------------------------------ fit to space

        float _fitCap = 10f;
        SphereCollider _headCollider;
        readonly RaycastHit[] _fitHits = new RaycastHit[16];

        /// <summary>True while the head is smaller than it wants to be because of tight space.</summary>
        public bool HeadFitLimited { get; private set; }

        float BaseHeadRadius
        {
            get
            {
                if (!_headCollider) _headCollider = Character.head.GetComponent<SphereCollider>();
                return (_headCollider ? _headCollider.radius : 0.5f) * _baseHeadScale.x;
            }
        }

        /// <summary>
        /// Largest head radius that fits here. Sideways: half of the narrowest gap across four
        /// opposite ray pairs (a wall on one side only isn't "tight": physics pushes the head off it
        /// as it grows). Up: the clearance above (the head sits on the neck, it can't move down).
        /// </summary>
        float AvailableHeadRadius()
        {
            Vector3 c = Character.head.transform.position;
            float reach = BaseHeadRadius * Mathf.Max(inflatedHeadScale, 1f) * 2f + 0.5f;
            float best = Clearance(c, Vector3.up, reach);
            for (int i = 0; i < 4; i++)
            {
                Vector3 d = Quaternion.Euler(0f, i * 45f, 0f) * Vector3.forward;
                float gap = Clearance(c, d, reach) + Clearance(c, -d, reach);
                best = Mathf.Min(best, gap * 0.5f);
            }
            return best - fitMargin;
        }

        float Clearance(Vector3 from, Vector3 dir, float reach)
        {
            int n = Physics.RaycastNonAlloc(from, dir, _fitHits, reach, _fitProbeMask, QueryTriggerInteraction.Ignore);
            float best = reach;
            for (int i = 0; i < n; i++)
            {
                var hit = _fitHits[i];
                var rb = hit.collider.attachedRigidbody;
                if (Character.IsSelf(rb) || Character.IsRope(hit.collider)) continue; // ourselves, our rope
                if (rb && !rb.isKinematic) continue;                              // pushable things & the partner
                if (hit.distance < best) best = hit.distance;
            }
            return best;
        }

        Rigidbody[] _bodies;
        Rigidbody[] Bodies() => _bodies ??= new[] { Character.body, Character.head };
    }
}
