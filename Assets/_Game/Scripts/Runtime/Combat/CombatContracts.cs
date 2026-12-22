using System;
using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>What sort of weapon it is. Who may USE which kind is set on <see cref="BalloonWielder"/>; anyone can carry any.</summary>
    [Flags]
    public enum WeaponKind
    {
        None = 0,
        /// <summary>General purpose tools (pickaxe, hammer): both characters.</summary>
        Tool = 1,
        /// <summary>Sword, shield: Gus.</summary>
        Combat = 2,
        /// <summary>Wand, staff: Poe.</summary>
        Magic = 4,
    }

    /// <summary>One hit landing on something.</summary>
    public struct Hit
    {
        public Vector3 Point;
        /// <summary>Way the target is pushed (unit).</summary>
        public Vector3 Direction;
        public float Damage;
        /// <summary>Speed given to the target (m/s).</summary>
        public float Knockback;
        public WeaponKind Kind;
        /// <summary>Character that dealt it (null = the level).</summary>
        public BalloonCharacter Source;
    }

    /// <summary>Anything that reacts to hits (dummy, enemy, breakable, character). Found on the hit collider or its parents.</summary>
    public interface IHittable
    {
        void TakeHit(in Hit hit);
    }
}
