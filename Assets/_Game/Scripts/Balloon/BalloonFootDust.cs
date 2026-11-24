using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Cartoon dust at the feet: a couple of puffs each time a foot plants while walking, a small ring
    /// when jumping off and a bigger one on landing. Look only. The particle system is a child of the
    /// character prefab (built by BalloonPrefabBuilder); this script only tells it where to emit.
    /// </summary>
    [DefaultExecutionOrder(70)] // after the ragdoll has advanced the gait
    public class BalloonFootDust : MonoBehaviour
    {
        public BalloonCharacter character;
        [Tooltip("Gives the foot-plant timing. Without it puffs are spaced by distance walked.")]
        public BalloonRagdoll ragdoll;
        public ParticleSystem dust;

        [Header("Walking")]
        [Tooltip("Puffs per footstep at full speed.")]
        public int stepPuffs = 3;
        [Tooltip("Slower than this share of full speed: no dust.")]
        [Range(0f, 1f)] public float minRun = 0.25f;
        [Tooltip("Feet are this far left / right of the body centre (m).")]
        public float footSpread = 0.17f;
        [Tooltip("How fast step puffs drift back and up (m/s).")]
        public float stepKick = 1.1f;
        [Tooltip("Size of step puffs at full speed, as a multiple of the particle system's start size.")]
        public float stepSize = 1f;

        [Header("Jump and landing")]
        public int jumpPuffs = 5;
        public int landPuffs = 9;
        [Tooltip("Landing slower than this (m/s) makes no ring.")]
        public float landMinSpeed = 3f;
        [Tooltip("How fast ring puffs spread outward (m/s).")]
        public float ringSpeed = 2.4f;

        int _lastStep;
        int _lastJumpCount;
        float _airTime, _fallSpeed, _walked;

        void Awake()
        {
            if (!character) character = GetComponent<BalloonCharacter>();
            if (!ragdoll) ragdoll = GetComponent<BalloonRagdoll>();
            if (!character || !dust) { enabled = false; return; }
            _lastStep = StepIndex();
        }

        int StepIndex() => ragdoll ? Mathf.FloorToInt(ragdoll.GaitPhase / Mathf.PI) : 0;

        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            var c = character;
            Vector3 v = c.body.linearVelocity - c.GroundVelocity;
            Vector3 flat = new Vector3(v.x, 0f, v.z);
            float run = Mathf.Clamp01(flat.magnitude / Mathf.Max(0.1f, c.moveSpeed));
            Vector3 feet = c.body.position; feet.y = c.FeetY + 0.05f;

            // Jump off: a small ring where we stood.
            if (c.JumpCount != _lastJumpCount)
            {
                _lastJumpCount = c.JumpCount;
                if (_airTime < 0.2f) Ring(feet, jumpPuffs, 0.7f);
            }

            // Landing: a ring that grows with the impact.
            if (c.IsGrounded)
            {
                if (_airTime > 0.1f && _fallSpeed > landMinSpeed)
                    Ring(feet, landPuffs, Mathf.Lerp(0.7f, 1.2f, Mathf.InverseLerp(landMinSpeed, 8f, _fallSpeed)));
                _airTime = 0f; _fallSpeed = 0f;
            }
            else
            {
                _airTime += dt;
                _fallSpeed = Mathf.Max(_fallSpeed, -v.y);
            }

            // Footsteps.
            int step = StepIndex();
            bool planted;
            float side;
            if (ragdoll)
            {
                planted = step != _lastStep;
                side = (step & 1) == 0 ? -1f : 1f; // left foot plants on even half-turns
            }
            else
            {
                _walked += flat.magnitude * dt;
                planted = _walked > 0.6f;
                if (planted) { _walked = 0f; step = _lastStep + 1; }
                side = (step & 1) == 0 ? -1f : 1f;
            }
            _lastStep = step;
            if (!planted || !c.IsGrounded || run < minRun) return;

            Vector3 dir = flat / Mathf.Max(0.01f, flat.magnitude);
            Vector3 right = Vector3.Cross(Vector3.up, dir);
            Vector3 foot = feet + right * (side * footSpread);
            int n = Mathf.Max(1, Mathf.RoundToInt(stepPuffs * run));
            for (int i = 0; i < n; i++)
            {
                Vector3 vel = -dir * (stepKick * Random.Range(0.4f, 1f)) + right * Random.Range(-0.6f, 0.6f)
                            + Vector3.up * (stepKick * Random.Range(0.5f, 1f));
                Puff(foot + right * Random.Range(-0.08f, 0.08f), vel, stepSize * Mathf.Lerp(0.7f, 1f, run));
            }
        }

        void Ring(Vector3 centre, int count, float size)
        {
            float start = Random.value * 360f;
            for (int i = 0; i < count; i++)
            {
                Vector3 d = Quaternion.AngleAxis(start + i * 360f / count, Vector3.up) * Vector3.forward;
                Puff(centre + d * 0.22f, d * (ringSpeed * Random.Range(0.75f, 1.1f)) + Vector3.up * 0.5f, size);
            }
        }

        void Puff(Vector3 position, Vector3 velocity, float sizeScale)
        {
            var p = new ParticleSystem.EmitParams { position = position, velocity = velocity };
            var main = dust.main;
            p.startSize = main.startSize.Evaluate(Random.value, Random.value) * sizeScale;
            dust.Emit(p, 1);
        }
    }
}
