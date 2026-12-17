using System;
using System.Collections.Generic;
using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Lives on the BalloonPair prefab root. If either balloon falls below killY, both go back to the
    /// current checkpoint (initially where the pair was placed), keeping their relative layout
    /// (rope segments included).
    /// </summary>
    public class PairRespawn : MonoBehaviour
    {
        public BalloonCharacter[] characters;
        public float killY = -15f;

        /// <summary>The pair was moved back to the checkpoint (or teleported).</summary>
        public event Action Respawned;

        readonly List<(Rigidbody rb, Vector3 offset, Quaternion rot)> _layout = new();
        Vector3 _checkpoint;

        public Vector3 Checkpoint => _checkpoint;

        void Start()
        {
            _checkpoint = transform.position;
            foreach (var c in characters)
            {
                if (!c) continue;
                // Body, head and the ragdoll limbs.
                foreach (var rb in c.GetComponentsInChildren<Rigidbody>())
                    _layout.Add((rb, rb.position - _checkpoint, rb.rotation));
            }
            // Rope segments teleport with the pair, back to their original layout.
            foreach (var tube in GetComponentsInChildren<BalloonTube>())
                if (tube.segments != null)
                    foreach (var seg in tube.segments)
                        if (seg) _layout.Add((seg, seg.position - _checkpoint, seg.rotation));
        }

        void FixedUpdate()
        {
            foreach (var c in characters)
            {
                if (c && c.Center.y < killY) { Respawn(); return; }
            }
        }

        public void Respawn() => TeleportTo(_checkpoint, false);

        /// <summary>Move the pair (pair-root position = point between their feet).</summary>
        public void TeleportTo(Vector3 position, bool setCheckpoint)
        {
            if (setCheckpoint) _checkpoint = position;
            foreach (var (rb, offset, rot) in _layout)
            {
                Vector3 p = position + offset;
                rb.position = p;
                rb.rotation = rot;
                rb.transform.SetPositionAndRotation(p, rot);
                if (rb.isKinematic) continue; // kinematic limb anchors have no velocity to clear (Unity warns)
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
            Physics.SyncTransforms();
            Respawned?.Invoke();
        }
    }
}
