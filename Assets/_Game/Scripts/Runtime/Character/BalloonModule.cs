using System;
using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Base for character modules. A module adds its work to the character's physics step in
    /// <see cref="Register"/>; disabling the component takes it out again.
    /// </summary>
    [RequireComponent(typeof(BalloonCharacter))]
    public abstract class BalloonModule : MonoBehaviour
    {
        public BalloonCharacter Character { get; private set; }

        protected virtual void Awake() => Character = GetComponent<BalloonCharacter>();

        void OnEnable()
        {
            if (!Character) Character = GetComponent<BalloonCharacter>();
            Register(true);
        }

        void OnDisable() => Register(false);

        /// <summary>Call <see cref="Step"/> for each piece of per-step work.</summary>
        protected abstract void Register(bool on);

        protected void Step(bool on, int order, Action<float> run)
        {
            if (on) Character.AddStep(order, run);
            else Character.RemoveStep(run);
        }
    }
}
