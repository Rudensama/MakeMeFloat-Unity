using System;
using System.Collections.Generic;
using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Hub of one balloon character. Holds the physics parts, the partner / rope links and the input,
    /// and runs the physics step of every module on this GameObject in a fixed order
    /// (<see cref="BalloonSteps"/>). It has no movement logic of its own: that lives in the modules
    /// (ground, gravity, jump, locomotion, facing, brace, float, grab). Any module can be left off.
    ///
    /// Body = upright capsule (yaw only). Head = sphere on a springy neck joint: pulls hit the head
    /// first, then drag the body. Everything runs from <see cref="SetInput"/> in FixedUpdate, so a
    /// network host can simulate both players.
    /// </summary>
    [DefaultExecutionOrder(-10)]
    [DisallowMultipleComponent]
    public class BalloonCharacter : MonoBehaviour, IBalloonState
    {
        [Header("Parts")]
        public Rigidbody body;
        public Rigidbody head;
        public CapsuleCollider bodyCollider;
        public ConfigurableJoint neck;

        [Header("Links")]
        [Tooltip("Set at runtime by the tube.")]
        public BalloonCharacter partner;
        [Tooltip("Set at runtime by the tube.")]
        public BalloonTube tube;
        [Tooltip("Movement is relative to this transform's yaw. Defaults to Camera.main.")]
        public Transform viewReference;

        // ---- modules (null when not on this GameObject)
        public BalloonGroundSensor Ground { get; private set; }
        public BalloonGravity Gravity { get; private set; }
        public BalloonJump Jump { get; private set; }
        public BalloonLocomotion Locomotion { get; private set; }
        public BalloonFacing Facing { get; private set; }
        public BalloonBrace Brace { get; private set; }
        public BalloonInflation Inflation { get; private set; }
        public BalloonGrab Grab { get; private set; }
        public SphereCollider HeadCollider { get; private set; }

        // ---- input
        BalloonInput _input;
        BalloonButtons _pressed;

        /// <summary>Held input of the latest <see cref="SetInput"/> (presses are read with <see cref="ConsumePress"/>).</summary>
        public BalloonInput Input => _input;

        /// <summary>Feed input. Call every Update (local) or on receive (network). Presses are kept until a module uses them.</summary>
        public void SetInput(BalloonInput input)
        {
            _input = input;
            _input.Move = Vector2.ClampMagnitude(input.Move, 1f);
            if (input.JumpPressed) _pressed |= BalloonButtons.Jump;
            if (input.InflatePartnerPressed) _pressed |= BalloonButtons.FloatPartner;
            if (input.GrabPressed) _pressed |= BalloonButtons.Grab;
            if (input.AttackPressed) _pressed |= BalloonButtons.Attack;
        }

        /// <summary>A press is waiting (doesn't clear it).</summary>
        public bool HasPress(BalloonButtons button) => (_pressed & button) != 0;

        /// <summary>True once per press: clears it.</summary>
        public bool ConsumePress(BalloonButtons button)
        {
            bool down = (_pressed & button) != 0;
            _pressed &= ~button;
            return down;
        }

        // ---- physics step pipeline
        struct Step { public int order; public Action<float> run; }
        readonly List<Step> _steps = new();
        bool _sorted = true;

        /// <summary>Run <paramref name="step"/> every physics step at <paramref name="order"/> (see <see cref="BalloonSteps"/>).</summary>
        public void AddStep(int order, Action<float> step)
        {
            _steps.Add(new Step { order = order, run = step });
            _sorted = false;
        }

        public void RemoveStep(Action<float> step) => _steps.RemoveAll(s => s.run == step);

        void Awake()
        {
            Ground = GetComponent<BalloonGroundSensor>();
            Gravity = GetComponent<BalloonGravity>();
            Jump = GetComponent<BalloonJump>();
            Locomotion = GetComponent<BalloonLocomotion>();
            Facing = GetComponent<BalloonFacing>();
            Brace = GetComponent<BalloonBrace>();
            Inflation = GetComponent<BalloonInflation>();
            Grab = GetComponent<BalloonGrab>();
            HeadCollider = head ? head.GetComponent<SphereCollider>() : null;
        }

        void Start()
        {
            if (!viewReference && Camera.main) viewReference = Camera.main.transform;
        }

        void FixedUpdate()
        {
            if (!_sorted)
            {
                _steps.Sort((a, b) => a.order.CompareTo(b.order)); // List.Sort is unstable, orders are unique
                _sorted = true;
            }
            float dt = Time.fixedDeltaTime;
            for (int i = 0; i < _steps.Count; i++) _steps[i].run(dt);
        }

        // ---- shared state (safe to read without the module)
        public bool IsGrounded => Ground && Ground.IsGrounded;
        public Vector3 GroundVelocity => Ground ? Ground.GroundVelocity : Vector3.zero;
        public bool IsFloating => Inflation && Inflation.IsFloating;
        /// <summary>World direction the player is steering (zero when no input).</summary>
        public Vector3 MoveIntent => Locomotion ? Locomotion.MoveIntent : Vector3.zero;
        /// <summary>Full walking speed (m/s).</summary>
        public float MoveSpeed => Locomotion ? Locomotion.moveSpeed : 1f;
        public Vector3 Position => body.position;
        public Vector3 Velocity => body.linearVelocity;
        public Transform BodyTransform => body.transform;
        public Transform HeadTransform => head.transform;
        /// <summary>Downward acceleration this character feels going up / hovering (positive).</summary>
        public float EffectiveGravity => Gravity ? Gravity.EffectiveGravity : -Physics.gravity.y;

        // ---- geometry
        public float TotalMass => body.mass + head.mass;
        public Vector3 Center => (body.worldCenterOfMass * body.mass + head.worldCenterOfMass * head.mass) / TotalMass;
        /// <summary>Bottom of the (always upright) body.</summary>
        public float FeetY => body.position.y - bodyCollider.height * 0.5f;

        // ---- collider ownership (for probes)
        public bool IsSelf(Rigidbody rb) => rb && (rb == body || rb == head);
        public bool IsPartner(Rigidbody rb) => partner && partner.IsSelf(rb);
        public bool IsRope(Collider c) => tube && tube.IsRope(c);

        internal static Vector3 Flat(Vector3 v, Vector3 fallback)
        {
            v.y = 0f;
            return v.sqrMagnitude > 0.0001f ? v.normalized : fallback;
        }
    }
}
