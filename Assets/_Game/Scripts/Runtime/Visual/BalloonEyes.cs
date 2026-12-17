using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Eyes on the head mesh: relaxed half-lowered lids (wide open only when scared, in panic, jumping or
    /// watching something), blinking, and eyes that look around on their own: mostly ahead, sometimes at
    /// the partner or a random spot, with quick eye jumps (saccades) and tiny jitter. Look only.
    /// Takes the mood from <see cref="BalloonFace"/> when there is one (lids by mood, eyes still while the
    /// face is squashed, puffed or scared); without it the eyes just idle.
    /// </summary>
    [DefaultExecutionOrder(61)] // after the face (60) has picked this step's mood
    public class BalloonEyes : MonoBehaviour
    {
        [Tooltip("The head mesh (the one with the eye blendshapes).")]
        public SkinnedMeshRenderer head;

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

        enum Slot { Blink, EyeUp, EyeDown, EyeToRight, EyeToLeft, Count }

        // Shape names per slot (Gus / Poe spellings). Left / right are from the character's own point of view
        // (checked in a front render: "EyeRight" slides the eyes toward the character's right).
        static readonly string[][] Names =
        {
            new[] { "EyesClos", "EyesClosed" },
            new[] { "EyeTop" },
            new[] { "EyeDown", "EyeBottom" },
            new[] { "EyeRight" },
            new[] { "EyeLeft" },
        };

        readonly int[] _index = new int[(int)Slot.Count];
        readonly float[] _weight = new float[(int)Slot.Count];
        readonly float[] _applied = new float[(int)Slot.Count];

        BalloonCharacter _c;
        BalloonFace _face;
        bool _hasBored;

        bool _eyesFree = true;
        float _moodLid = -1f, _lid;
        bool _watchPartner, _moving;
        float _blinkTimer, _blink;
        bool _blinking;

        // Gaze, in eye-look units: x = toward the character's right, y = up, each -1..1 (x lookRange = shape weight).
        enum Gaze { Ahead, Partner, Glance }
        Gaze _gazeKind;
        Vector2 _gaze, _gazeGoal, _jitter;
        float _gazeTimer, _jitterTimer, _perk;

        /// <summary>Current weight (0-1) of an eye shape, by shape name of either character (for tests / debug).</summary>
        public float WeightOf(string shapeName)
        {
            for (int s = 0; s < Names.Length; s++)
                foreach (var n in Names[s]) if (n == shapeName) return _weight[s];
            return 0f;
        }

        void Awake()
        {
            _c = GetComponent<BalloonCharacter>();
            _face = GetComponent<BalloonFace>();
            for (int s = 0; s < _index.Length; s++) _index[s] = -1;
            if (!_c || !head || !head.sharedMesh) { enabled = false; return; }

            var mesh = head.sharedMesh;
            for (int s = 0; s < _index.Length; s++)
                foreach (var n in Names[s])
                {
                    int i = mesh.GetBlendShapeIndex(n);
                    if (i >= 0) { _index[s] = i; break; }
                }
            _hasBored = mesh.GetBlendShapeIndex("Bored") >= 0;
            _blinkTimer = Random.Range(blinkInterval.x, blinkInterval.y);
            _lid = restLid;
            _gazeTimer = Random.Range(0.2f, aheadHold.x); // the two characters don't start their looks in step
        }

        // Sampled in the physics step, right after the face has picked its mood.
        void FixedUpdate()
        {
            bool faceOn = _face && _face.isActiveAndEnabled;
            var mood = faceOn ? _face.Mood : BalloonFace.Expression.None;
            // Not while the face is squashed, puffed or screaming: those shapes are the whole face.
            _eyesFree = !faceOn || _face.EyesFree;
            // Lids by mood; -1 = relaxed (rest lid, or alert while something has the eye's attention).
            switch (mood)
            {
                case BalloonFace.Expression.Panic: case BalloonFace.Expression.Laugh: _moodLid = 0f; break;
                case BalloonFace.Expression.Smile: _moodLid = alertLid; break;
                case BalloonFace.Expression.Angry: _moodLid = restLid * 0.7f; break;
                case BalloonFace.Expression.Glum: _moodLid = _hasBored ? 0f : Mathf.Min(1f, restLid + 0.12f); break; // Poe's bored shape has its own lids
                default: _moodLid = -1f; break;
            }
            if (!_eyesFree) _moodLid = 0f;
            // Something worth watching: the partner up in the air, or pulling us along.
            bool towed = _c.Locomotion && _c.Locomotion.IsBeingTowed;
            _watchPartner = _c.partner && (_c.partner.IsFloating || towed);
            _moving = _c.MoveIntent.sqrMagnitude > 0.01f;
        }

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
            if (!_c.partner) return false;
            Vector3 to = _c.head.transform.InverseTransformDirection(_c.partner.head.position - _c.head.position).normalized;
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
        }

        /// <summary>Advance blink, gaze and lids, and write the eye shapes to the mesh.</summary>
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

            float right = Mathf.Clamp(_gaze.x, -1f, 1f) * lookRange, up = Mathf.Clamp(_gaze.y, -1f, 1f) * lookRange;
            _weight[(int)Slot.Blink] = Mathf.Max(_lid, blink);
            _weight[(int)Slot.EyeToRight] = Mathf.Max(0f, right);
            _weight[(int)Slot.EyeToLeft] = Mathf.Max(0f, -right);
            _weight[(int)Slot.EyeUp] = Mathf.Max(0f, up);
            _weight[(int)Slot.EyeDown] = Mathf.Max(0f, -up);

            for (int s = 0; s < _weight.Length; s++)
            {
                float w = _weight[s];
                if (_index[s] < 0 || Mathf.Abs(w - _applied[s]) < 0.002f) continue;
                _applied[s] = w;
                head.SetBlendShapeWeight(_index[s], w * 100f);
            }
        }
    }
}
