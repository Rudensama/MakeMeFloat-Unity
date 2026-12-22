using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Drives a skinned character model (Gus / Poe) from the physics balloon: the model root follows
    /// the body rigidbody (position + yaw), the Head bone follows the head rigidbody (tilt, twist,
    /// neck stretch and inflation scale). Arms, fingers, feet and knots stay free for animation.
    /// Offsets are captured from the prefab's rest layout, so any model orientation works.
    /// Reads the character through <see cref="IBalloonState"/>; any <see cref="IHeadOffsetSource"/>
    /// (breathing) can lift the model's head.
    /// </summary>
    [DefaultExecutionOrder(50)] // after movement, before the hose (100) and camera
    public class BalloonVisualRig : MonoBehaviour
    {
        [Tooltip("The model instance (child of the character root, not of a rigidbody).")]
        public Transform model;
        [Tooltip("Head bone inside the model's armature.")]
        public Transform headBone;

        [Header("Head follow (look only: the physics head is untouched)")]
        [Tooltip("How much of the physics head's lag behind the body (slide + lean on the neck) the model shows. " +
                 "1 = raw physics. Lower = the same motion, smaller: the body still goes first (tummy out), the head " +
                 "still trails and catches up, it just doesn't lurch off the body.")]
        [Range(0f, 1f)] public float headSwayGain = 0.6f;
        [Tooltip("How much of the physics head's turn relative to the body the model shows. 1 = raw physics " +
                 "(the body turns first, the head follows).")]
        [Range(0f, 1f)] public float headTurnGain = 1f;

        [Header("Dragged look (look only)")]
        [Tooltip("While the player walks, the head sits this far BEHIND the body at full speed (m): the tummy leads, " +
                 "the body drags the head, the head drags the hose. Only while the player is steering: a balloon that " +
                 "is being towed by the rope does not get it (there the head leads).")]
        public float headTrail = 0.2f;
        [Tooltip("...and tips back by this much (degrees), like something pulled along by its neck.")]
        public float headTrailLean = 8f;
        [Tooltip("Time (s) for the head to fall behind on a start and to catch up on a stop.")]
        public float headTrailTime = 0.15f;

        Vector3 _modelPos, _headPos;
        Quaternion _modelRot, _headRot;
        Vector3 _headBoneScale;
        float _headRestScale = 1f;
        BalloonFace _face;
        IBalloonState _state;
        IHeadOffsetSource[] _headOffsets = new IHeadOffsetSource[0];
        IBodyPoseSource _bodyPose;
        bool _ready;

        /// <summary>Head bone scale now relative to rest: the physics head's size change, less whatever the
        /// float blendshape already adds (so the puffed model stays the size of the physics head).</summary>
        public float HeadBoneFactor =>
            _state.HeadTransform.localScale.x / _headRestScale / (_face ? Mathf.Max(0.01f, _face.HeadShapeGrowth) : 1f);
        Vector3 _restHeadPos;                              // physics head in the body's frame, at rest
        Quaternion _restHeadRot = Quaternion.identity;
        Vector3 _trail;                                    // world, horizontal: where the dragged head sits now

        // Advanced in the physics step (after the character has read its input, before the ragdoll reads the
        // head pose), so limb anchors, hose and rendered head all use the same value.
        void FixedUpdate()
        {
            if (!_ready) return;
            Vector3 v = _state.Velocity - _state.GroundVelocity; v.y = 0f;
            float run = Mathf.Clamp01(v.magnitude / Mathf.Max(0.1f, _state.MoveSpeed));
            Vector3 target = -_state.MoveIntent * (run * headTrail);
            _trail = Vector3.Lerp(_trail, target, 1f - Mathf.Exp(-Time.fixedDeltaTime / Mathf.Max(0.01f, headTrailTime)));
        }

        /// <summary>Where the model shows the head this frame (pose of the physics head after the gains).</summary>
        public Vector3 VisualHeadPosition { get; private set; }
        public Quaternion VisualHeadRotation { get; private set; } = Quaternion.identity;

        /// <summary>A point given in the physics head's local space, on the head as the model shows it (hose end, knot).</summary>
        public Vector3 VisualHeadPoint(Vector3 headLocal) =>
            VisualHeadPosition + VisualHeadRotation * Vector3.Scale(headLocal, _state.HeadTransform.localScale);

        /// <summary>
        /// Physics head pose -> the pose the model shows. Sideways slide and lean are scaled by headSwayGain, the
        /// turn by headTurnGain, then the dragged-behind offset is added; height (neck squash / stretch) passes
        /// through unchanged. The same call serves the physics step (limb anchors) and the rendered frame.
        /// </summary>
        public void MapHead(Vector3 bodyPos, Quaternion bodyRot, Vector3 headPos, Quaternion headRot, out Vector3 pos, out Quaternion rot)
        {
            pos = headPos; rot = headRot;
            if (!_ready) return;
            Quaternion inv = Quaternion.Inverse(bodyRot);
            Vector3 d = inv * (headPos - bodyPos) - _restHeadPos;
            d.x *= headSwayGain; d.z *= headSwayGain;
            foreach (var o in _headOffsets) if (Contracts.IsOn(o)) d.y += o.HeadLift;
            pos = bodyPos + bodyRot * (_restHeadPos + d);

            // Head rotation relative to its rest pose on the body, split into turn (about the body's up) and lean.
            Quaternion q = inv * headRot * Quaternion.Inverse(_restHeadRot);
            if (q.w < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
            float m = Mathf.Sqrt(q.y * q.y + q.w * q.w);
            Quaternion turn = m > 1e-5f ? new Quaternion(0f, q.y / m, 0f, q.w / m) : Quaternion.identity;
            Quaternion lean = q * Quaternion.Inverse(turn);
            rot = bodyRot * Quaternion.Slerp(Quaternion.identity, lean, headSwayGain)
                          * Quaternion.Slerp(Quaternion.identity, turn, headTurnGain) * _restHeadRot;

            // Dragged behind the body: slide back, top of the head tipped back.
            float t = _trail.magnitude;
            if (t >= 1e-4f)
            {
                pos += _trail;
                if (headTrail > 1e-4f && headTrailLean > 0f)
                    rot = Quaternion.AngleAxis(t / headTrail * headTrailLean, Vector3.Cross(Vector3.up, _trail / t)) * rot;
            }
            if (Contracts.IsOn(_bodyPose)) _bodyPose.Head.Apply(bodyPos, bodyRot, ref pos, ref rot);
        }

        void Awake()
        {
            _state = GetComponent<IBalloonState>();
            _headOffsets = GetComponents<IHeadOffsetSource>();
            _bodyPose = GetComponent<IBodyPoseSource>();
            if (_state == null || !model) return;
            _face = GetComponent<BalloonFace>();
            Transform body = _state.BodyTransform, head = _state.HeadTransform;
            // Rest offsets (prefab layout: model standing on the feet, head bone at the head centre).
            _modelPos = body.InverseTransformPoint(model.position);
            _modelRot = Quaternion.Inverse(body.rotation) * model.rotation;
            if (headBone)
            {
                _headPos = head.InverseTransformPoint(headBone.position);
                _headRot = Quaternion.Inverse(head.rotation) * headBone.rotation;
                _headBoneScale = headBone.localScale;
                _headRestScale = Mathf.Max(1e-4f, head.localScale.x);
            }
            _restHeadPos = Quaternion.Inverse(body.rotation) * (head.position - body.position);
            _restHeadRot = Quaternion.Inverse(body.rotation) * head.rotation;
            VisualHeadPosition = head.position;
            VisualHeadRotation = head.rotation;
            _ready = true;
        }

        void LateUpdate()
        {
            if (!_ready) return;
            Transform body = _state.BodyTransform, head = _state.HeadTransform;
            Vector3 mp = body.TransformPoint(_modelPos);
            Quaternion mr = body.rotation * _modelRot;
            if (Contracts.IsOn(_bodyPose)) _bodyPose.Torso.Apply(body.position, body.rotation, ref mp, ref mr);
            model.SetPositionAndRotation(mp, mr);
            MapHead(body.position, body.rotation, head.position, head.rotation, out Vector3 hp, out Quaternion hr);
            VisualHeadPosition = hp;
            VisualHeadRotation = hr;
            if (headBone)
            {
                headBone.SetPositionAndRotation(hp + hr * Vector3.Scale(_headPos, head.localScale), hr * _headRot);
                headBone.localScale = _headBoneScale * HeadBoneFactor;
            }
        }
    }
}
