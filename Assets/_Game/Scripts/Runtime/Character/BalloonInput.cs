using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// One frame of player intent. Kept as a plain struct so the same data can come from
    /// local devices now and from a network client later (host simulates, client sends this).
    /// </summary>
    public struct BalloonInput
    {
        /// <summary>Stick / WASD, x = right, y = forward (camera relative).</summary>
        public Vector2 Move;

        /// <summary>Edge-triggered: true on the frame the button went down.</summary>
        public bool JumpPressed;

        /// <summary>Held: jump button is down. Releasing early while rising cuts the jump short.</summary>
        public bool JumpHeld;

        /// <summary>Edge-triggered: pump air into the PARTNER (they float, you shrink).</summary>
        public bool InflatePartnerPressed;

        /// <summary>Held: dig in and resist being dragged (lets you hold a dangling partner).</summary>
        public bool BraceHeld;

        /// <summary>Edge-triggered: grab the nearest grab point in reach, or let go of the one held.</summary>
        public bool GrabPressed;

        /// <summary>Edge-triggered: use the held weapon.</summary>
        public bool AttackPressed;

        /// <summary>Held: attack button is down (a shield stays up).</summary>
        public bool AttackHeld;
    }

    /// <summary>Edge-triggered buttons, kept by <see cref="BalloonCharacter"/> until a module consumes them.</summary>
    [System.Flags]
    public enum BalloonButtons
    {
        None = 0,
        Jump = 1,
        FloatPartner = 2,
        Grab = 4,
        Attack = 8,
    }
}
