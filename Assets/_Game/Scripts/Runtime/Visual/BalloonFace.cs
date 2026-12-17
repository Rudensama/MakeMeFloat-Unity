using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Drives the head mesh's blendshapes from what the character is doing. Look only: it reads the
    /// gameplay state and never touches physics.
    ///
    /// Shape changes: the puffed float shape ("ballon_new" or "ballon_old", see floatShape) follows how full of
    /// air the head is, and the visual rig shrinks the head bone by what the shape adds; "squash" fires on
    /// landing and whenever the head is pressed down onto the body (neck compressed).
    /// Expressions (one at a time, highest first): scared on a long fall or dangling from the rope,
    /// panic while the air rushes out after a float, angry while bracing / hauling / shoving, laugh while
    /// lending air to the floating partner, smile on the way up in a jump, glum while being dragged (and,
    /// for Poe, bored when left standing). On top: relaxed half-lowered lids (wide open only when scared, in
    /// panic, jumping or watching something), blinking, and eyes that look around on their own: mostly ahead,
    /// sometimes at the partner or a random spot, with quick eye jumps (saccades) and tiny jitter.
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

        public enum FloatShape { New, Old }

        [Header("Balloon (being inflated)")]
        [Tooltip("Which of the head's two float blendshapes to use: ballon_new (round) or ballon_old (lopsided puff).")]
        public FloatShape floatShape = FloatShape.New;
        [Tooltip("Blendshape weight (0-1) at full inflation.")]
        [Range(0f, 1f)] public float balloonAmount = 1f;
        [Tooltip("The float shape itself makes the head bigger. Shrink the visual head bone by the same amount, so " +
                 "the model stays the size of the physics head (which already grows by BalloonInflation.inflatedHeadScale).")]
        public bool keepHeadSize = true;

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
        [Tooltip("Standing still this long (s) looks bored (Poe only: Gus has no bored shape).")]
        public float boredAfter = 12f;
        [Tooltip("How strong the bored face gets from standing around (0-1). Being dragged along always shows it fully.")]
        [Range(0f, 1f)] public float boredStrength = 0.5f;
        [Tooltip("Time (s) an expression takes to come on.")]
        public float expressionIn = 0.08f;
        [Tooltip("Time (s) an expression takes to fade.")]
        public float expressionOut = 0.22f;

        [Header("Eyelids")]
        [Tooltip("Resting lid (0 = wide open, 1 = shut). Relaxed, a bit closed: wide-open eyes are kept for " +
                 "scared, panic, jumping and watching the partner float.")]
        [Range(0f, 1f)] public float restLid = 0.45f;
        [Tooltip("Lid while interested (watching the partner float, a glance that caught the eye).")]
        [Range(0f, 1f)] public float alertLid = 0.12f;
        [Tooltip("Seconds between blinks (random in this range).")]
        public Vector2 blinkInterval = new Vector2(2.2f, 5.5f);
        public float blinkDuration = 0.14f;

        [Header("Gaze (eyes look around on their own)")]
        [Tooltip("Strongest eye-look blendshape weight. Higher slides the eyeball out from under the lid.")]
        [Range(0f, 1f)] public float lookRange = 0.45f;
        [Tooltip("Seconds the eyes rest straight ahead before looking somewhere (random in this range).")]
        public Vector2 aheadHold = new Vector2(1.2f, 3.5f);
        [Tooltip("Chance that the next look goes to the partner (when in front).")]
        [Range(0f, 1f)] public float partnerGlance = 0.3f;
        [Tooltip("Chance that the next look is a glance at nothing in particular (halved while moving).")]
        [Range(0f, 1f)] public float randomGlance = 0.3f;
        [Tooltip("Chance that a look opens the lids wide for a moment (something caught the eye).")]
        [Range(0f, 1f)] public float perkChance = 0.25f;
        [Tooltip("Time constant (s) of an eye jump. Eyes snap, they don't drift.")]
        public float saccadeTime = 0.03f;
        [Tooltip("Tiny random eye jitter while holding a look (fraction of the look range).")]
        public float microSaccade = 0.05f;
        [Tooltip("Chance of a blink with a big eye jump.")]
        [Range(0f, 1f)] public float blinkOnShift = 0.35f;

        enum Slot { Balloon, Squash, Blink, Scared, ScaredBrow, Panic, Angry, Laugh, Smile, Glum, EyeUp, EyeDown, EyeToRight, EyeToLeft, Count }

        // Shape names per slot (Gus / Poe spellings). Eye left / right are from the character's own point of view
        // (checked in a front render: "EyeRight" slides the eyes toward the character's right).
        // The Balloon slot's names come from floatShape (see BalloonNames).
        static readonly string[][] Names =
        {
            null,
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
        float _shapeGrowth = 1f; // head size with the float shape at full weight / without it

        static string[] FloatNames(FloatShape shape) =>
            shape == FloatShape.Old ? new[] { "ballon_old", "ballon", "balloon" } : new[] { "ballon_new", "ballon", "balloon" };

        string[] SlotNames(int s) => s == (int)Slot.Balloon ? FloatNames(floatShape) : Names[s];

        /// <summary>Weight (0-1) the float shape has right now.</summary>
        public float FloatWeight => enabled && _index[(int)Slot.Balloon] >= 0 ? _target[(int)Slot.Balloon] : 0f;

        /// <summary>World offset (shape at full weight) that a float shape gives the head surface nearest to
        /// <paramref name="worldPoint"/>. Uses the current pose, so call it at rest. Zero if the shape is missing.</summary>
        public Vector3 FloatShapeOffsetNear(Vector3 worldPoint, FloatShape shape)
        {
            var mesh = head ? head.sharedMesh : null;
            var rig = GetComponent<BalloonVisualRig>();
            if (!mesh || !mesh.isReadable || !rig || !rig.headBone) return Vector3.zero;
            int s = -1;
            foreach (var n in FloatNames(shape)) if ((s = mesh.GetBlendShapeIndex(n)) >= 0) break;
            int hb = System.Array.IndexOf(head.bones, rig.headBone);
            if (s < 0 || hb < 0) return Vector3.zero;

            // Only vertices that ride the head bone (not the knot's own bones).
            Matrix4x4 m = rig.headBone.localToWorldMatrix * mesh.bindposes[hb];
            Vector3 p = m.inverse.MultiplyPoint3x4(worldPoint);
            var v = mesh.vertices; var w = mesh.boneWeights;
            var d = new Vector3[v.Length];
            mesh.GetBlendShapeFrameVertices(s, mesh.GetBlendShapeFrameCount(s) - 1, d, null, null);
            int best = -1; float bestSq = float.MaxValue;
            for (int i = 0; i < v.Length; i++)
            {
                if (w.Length == v.Length && (w[i].boneIndex0 != hb || w[i].weight0 < 0.99f)) continue;
                float sq = (v[i] - p).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; best = i; }
            }
            return best < 0 ? Vector3.zero : m.MultiplyVector(d[best]);
        }

        /// <summary>Current weight (0-1) of a slot, by shape name of either character (for tests / debug).</summary>
        public float WeightOf(string shapeName)
        {
            for (int s = 0; s < Names.Length; s++)
                foreach (var n in SlotNames(s)) if (n == shapeName) return _weight[s];
            return 0f;
        }

        /// <summary>How much bigger the float shape makes the head right now (1 = no change). The visual rig
        /// divides the head bone's scale by this when keepHeadSize is on.</summary>
        public float HeadShapeGrowth =>
            keepHeadSize && enabled ? 1f + (_shapeGrowth - 1f) * _target[(int)Slot.Balloon] : 1f;

        /// <summary>Head size with a blendshape fully on, relative to the bare mesh (mean of the 3 bounding-box axes).</summary>
        static float ShapeGrowth(Mesh mesh, int shape)
        {
            if (shape < 0 || !mesh.isReadable) return 1f;
            var v = mesh.vertices;
            var d = new Vector3[v.Length];
            mesh.GetBlendShapeFrameVertices(shape, mesh.GetBlendShapeFrameCount(shape) - 1, d, null, null);
            Bounds a = new Bounds(v[0], Vector3.zero), b = new Bounds(v[0] + d[0], Vector3.zero);
            for (int i = 1; i < v.Length; i++) { a.Encapsulate(v[i]); b.Encapsulate(v[i] + d[i]); }
            Vector3 sa = a.size, sb = b.size;
            return (sb.x / Mathf.Max(1e-4f, sa.x) + sb.y / Mathf.Max(1e-4f, sa.y) + sb.z / Mathf.Max(1e-4f, sa.z)) / 3f;
        }

        FloatShape _resolvedShape;

        /// <summary>Find the float blendshape for the chosen floatShape (also when it is switched while playing).</summary>
        void ResolveFloatShape()
        {
            int s = (int)Slot.Balloon, old = _index[s];
            if (old >= 0) head.SetBlendShapeWeight(old, 0f); // switching: clear the shape we stop using
            _index[s] = -1;
            foreach (var n in SlotNames(s))
            {
                int i = head.sharedMesh.GetBlendShapeIndex(n);
                if (i >= 0) { _index[s] = i; break; }
            }
            _applied[s] = 0f;
            _shapeGrowth = ShapeGrowth(head.sharedMesh, _index[s]);
            _resolvedShape = floatShape;
        }

        void Awake()
        {
            if (!character) character = GetComponent<BalloonCharacter>();
            for (int s = 0; s < _index.Length; s++) _index[s] = -1;
            if (!character || !head || !head.sharedMesh) { enabled = false; return; }

            var mesh = head.sharedMesh;
            for (int s = 0; s < _index.Length; s++)
                foreach (var n in SlotNames(s))
                {
                    int i = mesh.GetBlendShapeIndex(n);
                    if (i >= 0) { _index[s] = i; break; }
                }

            _hasBored = mesh.GetBlendShapeIndex("Bored") >= 0;
            ResolveFloatShape();

            var sphere = character.head.GetComponent<SphereCollider>();
            _headRadius = sphere ? sphere.radius : 0.5f;
            _restNeck = character.body.transform.InverseTransformPoint(character.head.position).y;
            _apexY = character.FeetY;
            _blinkTimer = Random.Range(blinkInterval.x, blinkInterval.y);
            _lid = restLid;
            _gazeTimer = Random.Range(0.2f, aheadHold.x); // the two characters don't start their looks in step
        }

        // Gameplay state is sampled in the physics step (landings last one step).
        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            if (floatShape != _resolvedShape) ResolveFloatShape();
            var c = character;
            var loco = c.Locomotion;
            bool floating = c.IsFloating;
            bool towed = loco && loco.IsBeingTowed;
            bool bracing = c.Brace && c.Brace.IsBracing;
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

            bool busy = c.MoveIntent.sqrMagnitude > 0.01f || !c.IsGrounded || floating || towed || bracing;
            _idleTime = busy ? 0f : _idleTime + dt;

            // --- shape changes ---
            var inf = c.Inflation;
            float balloon = inf ? inf.Inflate01 * balloonAmount : 0f;

            // Head pressed down onto the body: the neck is shorter than at rest (landing tuck, partner standing
            // on the head, a ceiling). The rest gap grows with the head, so allow for its current size.
            float scale = c.head.transform.localScale.x;
            float neckNow = c.body.transform.InverseTransformPoint(c.head.position).y;
            float press = _restNeck + _headRadius * (scale - 1f) - neckNow;
            float squash = Mathf.Max(_landSquash, Mathf.InverseLerp(pressStart, pressFull, press));

            // --- one expression at a time, strongest reason first ---
            // Hanging has to last: a jump's launch yanks the rope hard enough to read as "hanging" for a few steps.
            _hangTime = loco && loco.IsHanging ? _hangTime + dt : 0f;
            bool scared = _hangTime > 0.15f || (!c.IsGrounded && !floating && _apexY - c.FeetY > scaredFallDistance);
            // The air rushing out: from the pop until the feet are back on the ground.
            if (inf && inf.State == InflationState.Deflating) _popped = true;
            if (c.IsGrounded || (inf && inf.State == InflationState.Inflating)) _popped = false;
            bool panic = _popped;
            bool angry = bracing || (loco && (loco.IsPushing || (loco.TowFactor < 0.9f && loco.MoveIntent.sqrMagnitude > 0.01f)));
            bool laugh = inf && inf.Lent01 > 0.05f;
            bool smile = c.Jump && c.Jump.IsAirborne && vy > 0f;
            // Gus has no bored face (only a sad one), so standing around only shows on Poe.
            bool glum = towed || (_hasBored && _idleTime > boredAfter);

            Slot mood = Slot.Count;
            if (squash > 0.5f || (balloon > 0.15f && !panic) || balloon > 0.6f) mood = Slot.Count; // the shape itself is the face
            else if (scared) mood = Slot.Scared;
            else if (panic) mood = Slot.Panic;
            else if (angry) mood = Slot.Angry;
            else if (laugh) mood = Slot.Laugh;
            else if (smile) mood = Slot.Smile;
            else if (glum) mood = Slot.Glum;

            for (int s = (int)Slot.Scared; s <= (int)Slot.Glum; s++) _target[s] = 0f;
            if (mood != Slot.Count) _target[(int)mood] = mood == Slot.Glum && !towed ? boredStrength : 1f;
            if (mood == Slot.Scared) _target[(int)Slot.ScaredBrow] = 1f;
            _target[(int)Slot.Balloon] = balloon;
            _target[(int)Slot.Squash] = squash;

            // --- eyes (not while the face is squashed, puffed or screaming: those shapes are the whole face) ---
            _eyesFree = balloon < 0.3f && squash < 0.3f && mood != Slot.Scared;
            // Lids by mood; -1 = relaxed (rest lid, or alert while something has the eye's attention).
            switch (mood)
            {
                case Slot.Panic: case Slot.Laugh: _moodLid = 0f; break;
                case Slot.Smile: _moodLid = alertLid; break;
                case Slot.Angry: _moodLid = restLid * 0.7f; break;
                case Slot.Glum: _moodLid = _hasBored ? 0f : Mathf.Min(1f, restLid + 0.12f); break; // Poe's bored shape has its own lids
                default: _moodLid = -1f; break;
            }
            if (!_eyesFree) _moodLid = 0f;
            // Something worth watching: the partner up in the air, or pulling us along.
            _watchPartner = c.partner && (c.partner.IsFloating || towed);
            _moving = c.MoveIntent.sqrMagnitude > 0.01f;
        }

        bool _eyesFree = true;
        float _moodLid = -1f, _lid;
        bool _watchPartner, _moving;

        // Gaze, in eye-look units: x = toward the character's right, y = up, each -1..1 (x lookRange = shape weight).
        enum Gaze { Ahead, Partner, Glance }
        Gaze _gazeKind;
        Vector2 _gaze, _gazeGoal, _jitter;
        float _gazeTimer, _jitterTimer, _perk;

        void LateUpdate() => Apply(Time.deltaTime);

        void StartBlink()
        {
            if (_blinking || !_eyesFree) return;
            _blinking = true; _blink = 0f;
        }

        /// <summary>Where the partner's head is, in eye-look units (false when behind us).</summary>
        bool PartnerGaze(out Vector2 at)
        {
            at = Vector2.zero;
            if (!character.partner) return false;
            Vector3 to = character.head.transform.InverseTransformDirection(character.partner.head.position - character.head.position).normalized;
            if (to.z < -0.2f) return false;
            at = new Vector2(Mathf.Clamp(to.x / 0.6f, -1f, 1f), Mathf.Clamp(to.y / 0.6f, -1f, 1f));
            return true;
        }

        /// <summary>Choose the next thing to look at, and how long to hold it.</summary>
        void PickGaze(bool partnerVisible, Vector2 partner)
        {
            Vector2 old = _gazeGoal;
            float r = Random.value;
            float pPartner = partnerVisible ? partnerGlance : 0f;
            float pGlance = _moving ? randomGlance * 0.5f : randomGlance;
            if (r < pPartner)
            {
                _gazeKind = Gaze.Partner; _gazeGoal = partner;
                _gazeTimer = Random.Range(0.8f, 2f);
            }
            else if (r < pPartner + pGlance)
            {
                _gazeKind = Gaze.Glance;
                _gazeGoal = new Vector2(Random.Range(0.45f, 1f) * (Random.value < 0.5f ? -1f : 1f), Random.Range(-0.6f, 0.7f));
                _gazeTimer = Random.Range(0.5f, 1.4f);
            }
            else
            {
                _gazeKind = Gaze.Ahead; // where we're going: a touch down while walking
                _gazeGoal = new Vector2(Random.Range(-0.15f, 0.15f), _moving ? Random.Range(-0.35f, -0.1f) : Random.Range(-0.1f, 0.15f));
                _gazeTimer = Random.Range(aheadHold.x, aheadHold.y);
            }
            if ((_gazeGoal - old).magnitude > 0.6f && Random.value < blinkOnShift) StartBlink();
            if (_gazeKind != Gaze.Ahead && Random.value < perkChance) _perk = _gazeTimer * 0.8f;
        }

        void UpdateGaze(float dt)
        {
            bool partnerVisible = PartnerGaze(out Vector2 partner);
            if (!_eyesFree) { _gazeGoal = Vector2.zero; _gazeKind = Gaze.Ahead; _gazeTimer = 0.3f; }
            else if (_watchPartner && partnerVisible) { _gazeKind = Gaze.Partner; _gazeGoal = partner; _gazeTimer = 0.4f; }
            else if ((_gazeTimer -= dt) <= 0f) PickGaze(partnerVisible, partner);
            else if (_gazeKind == Gaze.Partner) _gazeGoal = partner; // keep tracking while holding the look
            if (_gazeKind == Gaze.Partner && !partnerVisible) _gazeTimer = 0f; // they went behind us

            if ((_jitterTimer -= dt) <= 0f)
            {
                _jitter = Random.insideUnitCircle * microSaccade;
                _jitterTimer = Random.Range(0.25f, 0.7f);
            }
            Vector2 goal = _eyesFree ? _gazeGoal + _jitter : Vector2.zero;
            goal = Vector2.ClampMagnitude(goal, 1.2f);
            _gaze = Vector2.Lerp(_gaze, goal, 1f - Mathf.Exp(-dt / Mathf.Max(0.005f, saccadeTime)));

            float right = Mathf.Clamp(_gaze.x, -1f, 1f) * lookRange, up = Mathf.Clamp(_gaze.y, -1f, 1f) * lookRange;
            _target[(int)Slot.EyeToRight] = Mathf.Max(0f, right);
            _target[(int)Slot.EyeToLeft] = Mathf.Max(0f, -right);
            _target[(int)Slot.EyeUp] = Mathf.Max(0f, up);
            _target[(int)Slot.EyeDown] = Mathf.Max(0f, -up);
        }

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
                if (_eyesFree) StartBlink();
                else _blinkTimer = 0.3f;
            }
            float blink = _blinking && _eyesFree ? Mathf.Sin(Mathf.Clamp01(_blink) * Mathf.PI) : 0f; // shut at the middle

            UpdateGaze(dt);

            // Lid level: the mood's, else relaxed (or alert while watching something), eased; blinks close from there.
            _perk = Mathf.Max(0f, _perk - dt);
            float lidGoal = _moodLid >= 0f ? _moodLid : (_watchPartner || _perk > 0f ? alertLid : restLid);
            _lid = Mathf.Lerp(_lid, lidGoal, 1f - Mathf.Exp(-dt / (lidGoal < _lid ? 0.06f : 0.18f))); // opens fast, settles slower
            float lid = Mathf.Max(_lid, blink);

            float kIn = 1f - Mathf.Exp(-dt / Mathf.Max(0.005f, expressionIn));
            float kOut = 1f - Mathf.Exp(-dt / Mathf.Max(0.005f, expressionOut));
            for (int s = 0; s < _weight.Length; s++)
            {
                float w;
                if (s == (int)Slot.Blink) w = lid;
                else if (s >= (int)Slot.EyeUp) w = _target[s]; // eye jumps are already eased (saccades)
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
