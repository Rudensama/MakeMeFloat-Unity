using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Layers of model-only colliders (ragdoll limbs, torso blocker). Every gameplay probe strips them,
    /// so a character never stands on its own arm or treats its hand as a wall.
    /// </summary>
    public static class BalloonLayers
    {
        public const string LimbLayerName = "BalloonLimb";
        /// <summary>Built-in "Ignore Raycast": the torso blocker (collides with arms, never probed).</summary>
        public const int Blocker = 2;

        public static int Limb => LayerMask.NameToLayer(LimbLayerName);

        /// <summary><paramref name="mask"/> without the model-only layers.</summary>
        public static int Probe(LayerMask mask)
        {
            int strip = 1 << Blocker;
            int limb = Limb;
            if (limb >= 0) strip |= 1 << limb;
            return mask & ~strip;
        }
    }
}
