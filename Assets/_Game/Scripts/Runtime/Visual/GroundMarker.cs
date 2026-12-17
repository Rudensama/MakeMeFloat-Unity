using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Selection-style ring with an arrow, drawn on the surface straight below the character:
    /// shows where they'll land, and the arrow points where the BODY faces.
    /// Lives in the character prefab (no runtime spawning); visual only, no collider.
    /// </summary>
    [RequireComponent(typeof(MeshRenderer))]
    public class GroundMarker : MonoBehaviour
    {
        public BalloonCharacter character;
        public LayerMask mask = ~0;
        public float maxDistance = 40f;
        [Tooltip("Offset off the surface to avoid z-fighting.")]
        public float lift = 0.03f;

        MeshRenderer _renderer;
        int _probeMask;
        readonly RaycastHit[] _hits = new RaycastHit[16];

        void Awake()
        {
            _renderer = GetComponent<MeshRenderer>();
            _probeMask = BalloonLayers.Probe(mask);
        }

        void LateUpdate()
        {
            if (!character || !character.body) return;
            Transform body = character.body.transform; // interpolated, smooth to follow
            int n = Physics.RaycastNonAlloc(body.position, Vector3.down, _hits, maxDistance, _probeMask, QueryTriggerInteraction.Ignore);

            float best = float.MaxValue;
            RaycastHit hit = default;
            for (int i = 0; i < n; i++)
            {
                var h = _hits[i];
                var rb = h.collider.attachedRigidbody;
                if (character.IsSelf(rb) || character.IsRope(h.collider)) continue;
                if (h.distance < best) { best = h.distance; hit = h; }
            }

            bool found = best < float.MaxValue;
            _renderer.enabled = found;
            if (!found) return;

            Vector3 fwd = Vector3.ProjectOnPlane(body.forward, hit.normal);
            if (fwd.sqrMagnitude < 0.0001f) fwd = Vector3.ProjectOnPlane(Vector3.forward, hit.normal);
            transform.SetPositionAndRotation(hit.point + hit.normal * lift, Quaternion.LookRotation(fwd, hit.normal));
        }
    }
}
