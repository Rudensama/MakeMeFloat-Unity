using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Drives the head mesh's blendshapes from what the character is doing. Look only: it reads the
    /// gameplay state and never touches physics.
    ///
    /// Shape changes: the puffed "ballon" shape follows how full of air the head is, "squash" fires on
    /// landing and whenever the head is pressed down onto the body (neck compressed).
    /// Expressions (one at a time, highest first): scared on a long fall or dangling from the rope,
    /// panic while the air rushes out after a float, angry while bracing / hauling / shoving, laugh while
    /// lending air to the floating partner, smile on the way up in a jump, glum while being dragged (and,
    /// for Poe, bored when left standing). On top: blinking, and the eyes follow the partner.
    ///
    /// Gus and Poe name some shapes differently, so each slot lists the names it accepts; a missing
    /// shape is simply skipped.
    /// </summary>
    [DefaultExecutionOrder(60)] // after movement and the visual rig
    public class BalloonFace : MonoBehaviour
    {
        public BalloonCharacter character;
        [Tooltip("The head mesh (the one with the blendshapes).")]
        public SkinnedMeshRenderer head;

        [Header("Balloon (being inflated)")]
        [Tooltip("Blendshape weight (0-1) at full inflation.")]
        [Range(0f, 1f)] public float balloonAmount = 1f;

        [Header("Squash")]
        [Tooltip("Landing slower than this (m/s) doesn't squash.")]
        public float squashMinSpeed = 2.5f;
        [Tooltip("Landing at this speed (m/s) squashes fully. A full jump lands at ~7.6.")]
        public float squashFullSpeed = 9f;
        [Tooltip("Time (s) the landing squash takes to spring back.")]
        public float squashRecover = 0.28f;
        [Tooltip("Head pressed this far (m) down onto the body starts to squash...")]
        public float pressStart = 0.05f;
        [Tooltip("...and is fully squashed at this depth (m).")]
        public float pressFull = 0.2f;

        [Header("Expressions")]
        [Tooltip("Falling further than this (m) looks scared. Above a full jump (2.15 m), so normal jumps don't trigger it.")]
        public float scaredFallDistance = 2.6f;
        [Tooltip("Standing still this long (s) looks glum / bored.")]
        public float boredAfter = 8f;
        [Tooltip("Time (s) an expression takes to come on.")]
        public float expressionIn = 0.08f;
        [Tooltip("Time (s) an expression takes to fade.")]
        public float expressionOut = 0.22f;

        [Header("Eyes")]
        [Tooltip("Seconds between blinks (random in this range).")]
        public Vector2 blinkInterval = new Vector2(2.2f, 5.5f);
        public float blinkDuration = 0.14f;
        [Tooltip("How far the eyes turn toward the partner (0 = never).")]
        [Range(0f, 1f)] public float lookAtPartner = 0.8f;

        enum Slot { Balloon, Squash, Blink, Scared, ScaredBrow, Panic, Angry, Laugh, Smile, Glum, EyeUp, EyeDown, EyeToRight, EyeToLeft, Count }

        // Shape names per slot (Gus / Poe spellings). Eye left / right are from the character's own point of view
        // (checked in a front render: "EyeRight" slides the eyes toward the character's right).
        static readonly string[][] Names =
        {
            new[] { "ballon", "balloon" },
            new[] { "squash" },
            new[] { "EyesClos", "EyesClosed" },
            new[] { "scared", "scared1" },
            new[] { "scared1_eyebrow" },
            new[] { "Panic" },
            new[] { "Angry" },
            new[] { "laugh", "Smile.001" },
            new[] { "Smile" },
            new[] { "Sad", "Bored" },
            new[] { "EyeTop" },
            new[] { "EyeDown", "EyeBottom" },
            new[] { "EyeRight" },
            new[] { "EyeLeft" },
        };

        readonly int[] _index = new int[(int)Slot.Count];
        readonly float[] _target = new float[(int)Slot.Count];
        readonly float[] _weight = new float[(int)Slot.Count];
        readonly float[] _applied = new float[(int)Slot.Count];

        float _restNeck;        // head centre above body centre at rest (m), head at scale 1
        float _headRadius;
        float _fallSpeed;       // fastest downward speed in the current air time
        float _airTime;
        float _apexY;
        float _landSquash;      // landing impulse, decays
        float _idleTime;
        float _blinkTimer, _blink;
        bool _blinking;
        float _hangTime;
        bool _popped;
        bool _hasBored;

        /// <summary>Current weight (0-1) of a slot, by shape name of either character (for tests / debug).</summary>
        public float WeightOf(string shapeName)
        {
            for (int s = 0; s < Names.Length; s++)
                foreach (var n in Names[s]) if (n == shapeName) return _weight[s];
            return 0f;
        }

        void Awake()
        {
            if (!character) character = GetComponent<BalloonCharacter>();
            for (int s = 0; s < _index.Length; s++) _index[s] = -1;
            if (!character || !head || !head.sharedMesh) { enabled = false; return; }

            var mesh = head.sharedMesh;
            for (int s = 0; s < _index.Length; s++)
                foreach (var n in Names[s])
                {
                    int i = mesh.GetBlendShapeIndex(n);
                    if (i >= 0) { _index[s] = i; break; }
                }

            _hasBored = mesh.GetBlendShapeIndex("Bored") >= 0;

            var sphere = character.head.GetComponent<SphereCollider>();
            _headRadius = sphere ? sphere.radius : 0.5f;
            _restNeck = character.body.transform.InverseTransformPoint(character.head.position).y;
            _apexY = character.FeetY;
            _blinkTimer = Random.Range(blinkInterval.x, blinkInterval.y);
        }

        // Gameplay state is sampled in the physics step (landings last one step).
        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            var c = character;
            bool floating = c.inflation && c.inflation.IsFloating;
            float vy = c.body.linearVelocity.y - c.GroundVelocity.y;

            if (c.IsGrounded)
            {
                if (_airTime > 0.08f)
                    _landSquash = Mathf.Max(_landSquash, Mathf.InverseLerp(squashMinSpeed, squashFullSpeed, _fallSpeed));
                _airTime = 0f; _fallSpeed = 0f; _apexY = c.FeetY;
            }
            else
            {
                _airTime += dt;
                _fallSpeed = Mathf.Max(_fallSpeed, -vy);
                if (vy >= 0f || floating) _apexY = c.FeetY; // fall distance counts from the top
            }
            _landSquash = Mathf.MoveTowards(_landSquash, 0f, dt / Mathf.Max(0.01f, squashRecover));

            bool busy = c.MoveIntent.sqrMagnitude > 0.01f || !c.IsGrounded || floating || c.IsBeingTowed || c.IsBracing;
            _idleTime = busy ? 0f : _idleTime + dt;

            // --- shape changes ---
            var inf = c.inflation;
            float balloon = inf ? inf.Inflate01 * balloonAmount : 0f;

            // Head pressed down onto the body: the neck is shorter than at rest (landing tuck, partner standing
            // on the head, a ceiling). The rest gap grows with the head, so allow for its current size.
            float scale = c.head.transform.localScale.x;
            float neckNow = c.body.transform.InverseTransformPoint(c.head.position).y;
            float press = _restNeck + _headRadius * (scale - 1f) - neckNow;
            float squash = Mathf.Max(_landSquash, Mathf.InverseLerp(pressStart, pressFull, press));

            // --- one expression at a time, strongest reason first ---
            // Hanging has to last: a jump's launch yanks the rope hard enough to read as "hanging" for a few steps.
            _hangTime = c.IsHanging ? _hangTime + dt : 0f;
            bool scared = _hangTime > 0.15f || (!c.IsGrounded && !floating && _apexY - c.FeetY > scaredFallDistance);
            // The air rushing out: from the pop until the feet are back on the ground.
            if (inf && inf.State == InflationState.Deflating) _popped = true;
            if (c.IsGrounded || (inf && inf.State == InflationState.Inflating)) _popped = false;
            bool panic = _popped;
            bool angry = c.IsBracing || c.IsPushing || (c.TowFactor < 0.9f && c.MoveIntent.sqrMagnitude > 0.01f);
            bool laugh = inf && inf.Lent01 > 0.05f;
            bool smile = c.IsJumpAirborne && vy > 0f;
            // Gus has no bored face (only a sad one), so standing around only shows on Poe.
            bool glum = c.IsBeingTowed || (_hasBored && _idleTime > boredAfter);

            Slot mood = Slot.Count;
            if (squash > 0.5f || (balloon > 0.15f && !panic) || balloon > 0.6f) mood = Slot.Count; // the shape itself is the face
            else if (scared) mood = Slot.Scared;
            else if (panic) mood = Slot.Panic;
            else if (angry) mood = Slot.Angry;
            else if (laugh) mood = Slot.Laugh;
            else if (smile) mood = Slot.Smile;
            else if (glum) mood = Slot.Glum;

            for (int s = (int)Slot.Scared; s <= (int)Slot.Glum; s++) _target[s] = 0f;
            if (mood != Slot.Count) _target[(int)mood] = 1f;
            if (mood == Slot.Scared) _target[(int)Slot.ScaredBrow] = 1f;
            _target[(int)Slot.Balloon] = balloon;
            _target[(int)Slot.Squash] = squash;

            // --- eyes follow the partner (not while the face is squashed, puffed or screaming) ---
            float right = 0f, up = 0f;
            bool eyesFree = balloon < 0.3f && squash < 0.3f && mood != Slot.Scared;
            if (eyesFree && lookAtPartner > 0f && c.partner)
            {
                Vector3 to = c.head.transform.InverseTransformDirection(c.partner.head.position - c.head.position).normalized;
                if (to.z > -0.3f) // not when the partner is behind us
                {
                    right = Mathf.Clamp(to.x / 0.6f, -1f, 1f) * lookAtPartner;
                    up = Mathf.Clamp(to.y / 0.6f, -1f, 1f) * lookAtPartner;
                }
            }
            _target[(int)Slot.EyeToRight] = Mathf.Max(0f, right);
            _target[(int)Slot.EyeToLeft] = Mathf.Max(0f, -right);
            _target[(int)Slot.EyeUp] = Mathf.Max(0f, up);
            _target[(int)Slot.EyeDown] = Mathf.Max(0f, -up);
            _eyesFree = eyesFree;
        }

        bool _eyesFree = true;

        void LateUpdate() => Apply(Time.deltaTime);

        /// <summary>Ease every shape toward its target and write the weights to the mesh.</summary>
        public void Apply(float dt)
        {
            if (dt <= 0f) return;

            // Blink.
            if (_blinking)
            {
                _blink += dt / Mathf.Max(0.02f, blinkDuration);
                if (_blink >= 1f) { _blinking = false; _blinkTimer = Random.Range(blinkInterval.x, blinkInterval.y); }
            }
            else if ((_blinkTimer -= dt) <= 0f)
            {
                if (_eyesFree) { _blinking = true; _blink = 0f; }
                else _blinkTimer = 0.3f;
            }
            float lid = _blinking && _eyesFree ? Mathf.Sin(Mathf.Clamp01(_blink) * Mathf.PI) : 0f; // shut at the middle

            float kIn = 1f - Mathf.Exp(-dt / Mathf.Max(0.005f, expressionIn));
            float kOut = 1f - Mathf.Exp(-dt / Mathf.Max(0.005f, expressionOut));
            for (int s = 0; s < _weight.Length; s++)
            {
                float w;
                if (s == (int)Slot.Blink) w = lid;
                else if (s == (int)Slot.Squash) // hits at once, springs back at its own pace
                    w = _target[s] > _weight[s] ? Mathf.Lerp(_weight[s], _target[s], 1f - Mathf.Exp(-dt / 0.025f)) : _target[s];
                else if (s == (int)Slot.Balloon) w = _target[s]; // already an eased curve
                else w = Mathf.Lerp(_weight[s], _target[s], _target[s] > _weight[s] ? kIn : kOut);
                _weight[s] = w;

                if (_index[s] < 0 || Mathf.Abs(w - _applied[s]) < 0.002f) continue;
                _applied[s] = w;
                head.SetBlendShapeWeight(_index[s], w * 100f);
            }
        }
    }
}
