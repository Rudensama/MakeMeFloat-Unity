namespace MakeMeFloat
{
    /// <summary>
    /// Order of the work done each physics step on one character (lower runs first).
    /// Modules register with <see cref="BalloonCharacter.AddStep"/>. Leave gaps for new modules.
    /// </summary>
    public static class BalloonSteps
    {
        public const int JumpState = 100;  // jump flags, jump-cut, rope assists (before gravity)
        public const int Gravity = 110;    // platformer gravity + terminal speed
        public const int Ground = 200;     // ground probe, coyote time, contact material
        public const int Steer = 300;      // input -> move direction (walls, steps)
        public const int Facing = 400;     // turn the body
        public const int Move = 500;       // walk / tow / push
        public const int Brace = 600;
        public const int Jump = 700;       // launch
        public const int Abilities = 1000; // float partner, etc.
    }
}
