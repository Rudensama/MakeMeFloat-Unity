using UnityEngine;

namespace MakeMeFloat
{
    public enum ViewMode { HighAngle, SideOn }

    /// <summary>
    /// Per-level camera/movement mode. One per scene.
    /// SideOn locks both balloons to a single depth lane (z = laneZ) and maps input to left/right only.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class LevelSettings : MonoBehaviour
    {
        public static LevelSettings Current { get; private set; }
        /// <summary>The current level is side-on (input is left / right only).</summary>
        public static bool IsSideOn => Current && Current.viewMode == ViewMode.SideOn;

        public ViewMode viewMode = ViewMode.HighAngle;
        [Tooltip("Side-on only: the depth all balloons are locked to.")]
        public float laneZ;

        void Awake() => Current = this;
        void OnDestroy() { if (Current == this) Current = null; }

        void Start()
        {
            if (viewMode != ViewMode.SideOn) return;
            foreach (var c in FindObjectsByType<BalloonCharacter>())
                LockToLane(c);
        }

        void LockToLane(BalloonCharacter c)
        {
            foreach (var rb in new[] { c.body, c.head })
            {
                Vector3 p = rb.position;
                p.z = laneZ;
                rb.position = p;
                rb.transform.position = p;
                // Freeze depth, keeping the body's own tilt lock (it must stay upright).
                rb.constraints |= RigidbodyConstraints.FreezePositionZ;
            }
        }
    }
}
