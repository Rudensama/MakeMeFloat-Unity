using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Chest breathing, look only: swells the body mesh's "Belly" blendshape and lifts the head a little on each
    /// breath in. Slow and shallow at rest; running and jumping build up effort, which makes it faster and deeper,
    /// then it calms down. Holds its breath while puffed up as a balloon.
    /// Reads motion through <see cref="IBalloonState"/>; the head lift goes to the visual rig as an
    /// <see cref="IHeadOffsetSource"/>.
    /// </summary>
    [DefaultExecutionOrder(45)] // before the visual rig places the head (50)
    public class BalloonBreathing : MonoBehaviour, IHeadOffsetSource
    {
        [Tooltip("The body mesh (the one with the \"Belly\" blendshape).")]
        public SkinnedMeshRenderer body;
        public string bellyShape = "Belly";

        [Tooltip("Breaths per second at rest / when out of breath.")]
        public Vector2 rate = new Vector2(0.3f, 0.9f);
        [Tooltip("How far (m) the belly swells on a calm breath in. The shape's own size is measured, so Gus and Poe match.")]
        public float bellyDepth = 0.015f;
        [Tooltip("How far (m) the head rises on a calm breath in.")]
        public float headLift = 0.008f;
        [Tooltip("Breath size when out of breath, times the calm one.")]
        public float effortDepth = 1.7f;
        [Tooltip("Seconds of running to get fully out of breath.")]
        public float effortBuild = 3f;
        [Tooltip("Seconds to get the breath back.")]
        public float effortRecover = 4f;
        [Tooltip("Part of the cycle spent breathing in (the rest is the slower breath out).")]
        [Range(0.2f, 0.8f)] public float inhaleShare = 0.4f;

        IBalloonState _state;
        BalloonInflation _inflation;
        float _lift;
        int _belly = -1;
        float _bellyMax = 1f;   // largest vertex move (m) of the belly shape at full weight
        float _phase, _effort;

        /// <summary>0 = calm, 1 = out of breath.</summary>
        public float Effort => _effort;
        /// <summary>Head rise (m) of the current breath.</summary>
        public float HeadLift => _lift;

        void Awake()
        {
            _state = GetComponent<IBalloonState>();
            _inflation = GetComponent<BalloonInflation>();
            if (!body)
                foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>())
                    if (smr.name.EndsWith("_Body")) { body = smr; break; }
            var mesh = body ? body.sharedMesh : null;
            if (mesh) _belly = mesh.GetBlendShapeIndex(bellyShape);
            if (_belly >= 0)
            {
                var d = new Vector3[mesh.vertexCount];
                mesh.GetBlendShapeFrameVertices(_belly, mesh.GetBlendShapeFrameCount(_belly) - 1, d, null, null);
                float max = 0f;
                foreach (var v in d) max = Mathf.Max(max, v.magnitude);
                _bellyMax = Mathf.Max(1e-4f, max * body.transform.lossyScale.x);
            }
            _phase = Random.value; // the two characters don't breathe in step
            if (_state == null) enabled = false;
        }

        void LateUpdate() => Tick(Time.deltaTime);

        /// <summary>Advance the breath by <paramref name="dt"/> seconds and write the belly shape and head lift.</summary>
        public void Tick(float dt)
        {
            if (dt <= 0f) return;
            var c = _state;

            // Effort: running fills it (by speed), being in the air counts as running, standing drains it.
            Vector3 v = c.Velocity - c.GroundVelocity; v.y = 0f;
            float work = c.IsGrounded ? Mathf.Clamp01(v.magnitude / Mathf.Max(0.1f, c.MoveSpeed)) : 1f;
            if (c.IsFloating) work = 0f;
            _effort = work > _effort
                ? Mathf.MoveTowards(_effort, work, dt / Mathf.Max(0.1f, effortBuild))
                : Mathf.MoveTowards(_effort, work, dt / Mathf.Max(0.1f, effortRecover));

            _phase = Mathf.Repeat(_phase + dt * Mathf.Lerp(rate.x, rate.y, _effort), 1f);
            float b = _phase < inhaleShare
                ? Mathf.SmoothStep(0f, 1f, _phase / inhaleShare)
                : 1f - Mathf.SmoothStep(0f, 1f, (_phase - inhaleShare) / (1f - inhaleShare));
            float held = _inflation ? 1f - _inflation.Inflate01 : 1f; // puffed up: holding its breath
            b *= Mathf.Lerp(1f, effortDepth, _effort) * held;

            if (_belly >= 0) body.SetBlendShapeWeight(_belly, Mathf.Clamp01(b * bellyDepth / _bellyMax) * 100f);
            _lift = b * headLift;
        }

        void OnDisable()
        {
            if (_belly >= 0 && body) body.SetBlendShapeWeight(_belly, 0f);
            _lift = 0f;
        }
    }
}
