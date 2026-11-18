using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Follows the midpoint of both balloons and pulls back as they separate.
    /// High-angle (default) or side-on, taken from <see cref="LevelSettings"/>.
    /// </summary>
    public class CoopCameraRig : MonoBehaviour
    {
        public BalloonCharacter[] targets;

        [Header("High angle")]
        public float highPitch = 55f;
        public float highYaw = 0f;
        public float highDistance = 13f;

        [Header("Side on")]
        public float sidePitch = 8f;
        public float sideDistance = 14f;

        [Header("Framing")]
        public float distancePerMeterApart = 0.6f;
        public Vector3 lookOffset = new Vector3(0f, 1f, 0f);
        public float smoothTime = 0.25f;

        Vector3 _vel;

        void Start()
        {
            ResolveTargets();
            Snap();
        }

        /// <summary>
        /// Finds the characters at runtime. Scene references to objects nested inside prefab
        /// instances break when the prefabs are regenerated, so never rely on them alone.
        /// </summary>
        void ResolveTargets()
        {
            if (AllValid()) return;
            var pair = FindAnyObjectByType<PairRespawn>();
            if (pair && pair.characters != null && pair.characters.Length > 0) targets = pair.characters;
            if (!AllValid()) targets = FindObjectsByType<BalloonCharacter>();
        }

        bool AllValid()
        {
            if (targets == null || targets.Length == 0) return false;
            foreach (var t in targets) if (!t) return false;
            return true;
        }

        void LateUpdate()
        {
            if (!AllValid()) ResolveTargets();
            if (targets == null || targets.Length == 0) return;
            GetGoal(out var pos, out var rot);
            if (!IsFinite(pos)) return; // no valid targets this frame

            // SmoothDamp divides by deltaTime when it arrives, so a zero-length frame (pause,
            // timescale 0, editor stepping) would turn the velocity into NaN. Skip those frames.
            float dt = Time.deltaTime;
            if (dt > 1e-5f)
                transform.position = Vector3.SmoothDamp(transform.position, pos, ref _vel, smoothTime, Mathf.Infinity, dt);
            transform.rotation = rot;

            if (!IsFinite(transform.position) || !IsFinite(_vel)) Snap(); // recover, never render NaN
        }

        static bool IsFinite(Vector3 v) =>
            !(float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) ||
              float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z));

        public void Snap()
        {
            if (targets == null || targets.Length == 0) return;
            GetGoal(out var pos, out var rot);
            _vel = Vector3.zero;
            if (!IsFinite(pos)) return;
            transform.SetPositionAndRotation(pos, rot);
        }

        void GetGoal(out Vector3 pos, out Quaternion rot)
        {
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            foreach (var t in targets)
            {
                if (!t) continue;
                Vector3 c = t.Center;
                min = Vector3.Min(min, c);
                max = Vector3.Max(max, c);
            }
            Vector3 focus = (min + max) * 0.5f + lookOffset;
            float spread = (max - min).magnitude;

            bool side = LevelSettings.Current && LevelSettings.Current.viewMode == ViewMode.SideOn;
            float pitch = side ? sidePitch : highPitch;
            float yaw = side ? 0f : highYaw;
            float dist = (side ? sideDistance : highDistance) + spread * distancePerMeterApart;

            rot = Quaternion.Euler(pitch, yaw, 0f);
            pos = focus - rot * Vector3.forward * dist;
        }
    }
}
