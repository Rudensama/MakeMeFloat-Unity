using UnityEngine;

namespace MakeMeFloat
{
    // Small contracts between components. A component asks for what it needs through these instead of
    // another component writing into it. Implement one on any component on the character to plug in.
    // Disabled components are ignored.

    /// <summary>Read-only motion and pose of a character, for look-only components (model, effects, camera).</summary>
    public interface IBalloonState
    {
        bool IsGrounded { get; }
        bool IsFloating { get; }
        /// <summary>Body position (physics, not interpolated).</summary>
        Vector3 Position { get; }
        /// <summary>Body velocity (m/s).</summary>
        Vector3 Velocity { get; }
        /// <summary>Velocity of what we stand on (moving platforms).</summary>
        Vector3 GroundVelocity { get; }
        /// <summary>World direction the player is steering (zero when no input).</summary>
        Vector3 MoveIntent { get; }
        /// <summary>Full walking speed (m/s).</summary>
        float MoveSpeed { get; }
        /// <summary>Bottom of the body.</summary>
        float FeetY { get; }
        /// <summary>Centre of mass of body + head.</summary>
        Vector3 Center { get; }
        Transform BodyTransform { get; }
        Transform HeadTransform { get; }
    }

    /// <summary>Wants the body turned to face a point (grab: what it holds). Read by <see cref="BalloonFacing"/>.</summary>
    public interface IFaceTargetSource
    {
        bool TryGetFaceTarget(out Vector3 point);
    }

    /// <summary>Lets the character jump in mid-air (grab: hanging from a bar). Read by <see cref="BalloonJump"/>.</summary>
    public interface IAirJumpSource
    {
        bool AllowsAirJump { get; }
    }

    /// <summary>Scales the character's gravity this step (jump: short hop on release). Read by <see cref="BalloonGravity"/>.</summary>
    public interface IGravityModifier
    {
        float GravityMultiplier { get; }
    }

    /// <summary>Lifts the model's head (m, along the body's up), look only (breathing). Read by <see cref="BalloonVisualRig"/>.</summary>
    public interface IHeadOffsetSource
    {
        float HeadLift { get; }
    }

    [System.Flags]
    public enum Hands { None = 0, Left = 1, Right = 2, Both = 3 }

    /// <summary>Where the hands go (grab: either side of the held spot; weapon: its grip). Read by <see cref="BalloonArmPose"/>.</summary>
    public interface IHandTargetSource
    {
        /// <summary>World hand targets, and which hands are taken (None = both free).</summary>
        Hands GetHandTargets(out Vector3 left, out Vector3 right);
    }

    /// <summary>Where the shoulders are and how long the arms are (from the model). Read by <see cref="BalloonGrab"/>.</summary>
    public interface IArmReachSource
    {
        /// <summary>Point between the shoulders, in the body's local space.</summary>
        Vector3 ShoulderCentreLocal { get; }
        /// <summary>Shoulder-to-palm reach (m). 0 = unknown.</summary>
        float ArmReach { get; }
    }

    /// <summary>A part of the model moved off its normal place, in the body's frame.</summary>
    public struct BodyPose
    {
        public Vector3 Pivot, Shift;
        /// <summary>Carries the part round the pivot / turns the part itself.</summary>
        public Quaternion Swing, Turn;

        /// <summary>Move a world pose along, given where the body is.</summary>
        public void Apply(Vector3 bodyPos, Quaternion bodyRot, ref Vector3 pos, ref Quaternion rot)
        {
            Quaternion inv = Quaternion.Inverse(bodyRot);
            pos = bodyPos + bodyRot * (Pivot + Shift + Swing * (inv * (pos - bodyPos) - Pivot));
            rot = bodyRot * Turn * inv * rot;
        }
    }

    /// <summary>Moves the model's torso, head and legs on top of the movement animation (weapon actions).
    /// Read by <see cref="BalloonVisualRig"/>, <see cref="BalloonRagdoll"/> and <see cref="BalloonWielder"/>.</summary>
    public interface IBodyPoseSource
    {
        BodyPose Torso { get; }
        BodyPose Head { get; }
        /// <summary>Change a leg's pose (hip offset and rotation, body frame). side -1 = left.</summary>
        void PoseLeg(int side, ref Vector3 pos, ref Quaternion rot);
    }

    static class Contracts
    {
        /// <summary>The component is on and active (interfaces on disabled components don't count).</summary>
        public static bool IsOn(object o) => o is Behaviour b && b && b.isActiveAndEnabled;
    }
}
