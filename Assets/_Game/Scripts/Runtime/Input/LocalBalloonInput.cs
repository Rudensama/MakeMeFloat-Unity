using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MakeMeFloat
{
    /// <summary>
    /// Reads one player's devices and feeds <see cref="BalloonCharacter.SetInput"/>.
    /// Split keyboard + gamepads:
    ///   P1: WASD move, Space jump, V float partner, Left Shift brace, B grab / let go, N use weapon
    ///   P2: Arrows move, Right Ctrl jump, I float partner, Right Shift brace, O grab / let go, P use weapon
    ///   Gamepad: left stick / d-pad move, South (A/Cross) jump, West (X/Square) or RB float partner,
    ///            LT or LB brace, RT or East (B/Circle) grab / let go, North (Y/Triangle) use weapon.
    /// Gamepads: two pads -> one each. One pad -> goes to <see cref="singlePadPlayer"/>.
    /// Keyboard halves always stay active for both players.
    /// </summary>
    [RequireComponent(typeof(BalloonCharacter))]
    public class LocalBalloonInput : MonoBehaviour
    {
        [Range(0, 1)] public int playerIndex;
        [Tooltip("When only one gamepad is connected, which player gets it (0 = P1, 1 = P2).")]
        [Range(0, 1)] public int singlePadPlayer = 1;

        BalloonCharacter _character;
        InputActionMap _map;
        InputAction _move, _jump, _inflate, _brace, _grab, _attack;

        void Awake()
        {
            _character = GetComponent<BalloonCharacter>();
        }

        void OnEnable()
        {
            if (_map == null) BuildActions();
            InputSystem.onDeviceChange += OnDeviceChange;
            AssignDevices();
            _map.Enable();
        }

        void OnDisable()
        {
            InputSystem.onDeviceChange -= OnDeviceChange;
            _map.Disable();
        }

        void OnDestroy() => _map?.Dispose();

        void Update()
        {
            _character.SetInput(new BalloonInput
            {
                Move = _move.ReadValue<Vector2>(),
                JumpPressed = _jump.WasPressedThisFrame(),
                JumpHeld = _jump.IsPressed(),
                InflatePartnerPressed = _inflate.WasPressedThisFrame(),
                BraceHeld = _brace.IsPressed(),
                GrabPressed = _grab.WasPressedThisFrame(),
                AttackPressed = _attack.WasPressedThisFrame(),
                AttackHeld = _attack.IsPressed(),
            });
        }

        void BuildActions()
        {
            bool p1 = playerIndex == 0;
            _map = new InputActionMap(p1 ? "Player1" : "Player2");

            _move = _map.AddAction("Move", InputActionType.Value, expectedControlLayout: "Vector2");
            _move.AddCompositeBinding("2DVector")
                .With("Up", p1 ? "<Keyboard>/w" : "<Keyboard>/upArrow")
                .With("Down", p1 ? "<Keyboard>/s" : "<Keyboard>/downArrow")
                .With("Left", p1 ? "<Keyboard>/a" : "<Keyboard>/leftArrow")
                .With("Right", p1 ? "<Keyboard>/d" : "<Keyboard>/rightArrow");
            _move.AddBinding("<Gamepad>/leftStick");
            _move.AddBinding("<Gamepad>/dpad");

            _jump = _map.AddAction("Jump", InputActionType.Button);
            _jump.AddBinding(p1 ? "<Keyboard>/space" : "<Keyboard>/rightCtrl");
            _jump.AddBinding("<Gamepad>/buttonSouth");

            _inflate = _map.AddAction("FloatPartner", InputActionType.Button);
            _inflate.AddBinding(p1 ? "<Keyboard>/v" : "<Keyboard>/i");
            _inflate.AddBinding("<Gamepad>/buttonWest");
            _inflate.AddBinding("<Gamepad>/rightShoulder");

            _brace = _map.AddAction("Brace", InputActionType.Button);
            _brace.AddBinding(p1 ? "<Keyboard>/leftShift" : "<Keyboard>/rightShift");
            _brace.AddBinding("<Gamepad>/leftTrigger");
            _brace.AddBinding("<Gamepad>/leftShoulder");

            _grab = _map.AddAction("Grab", InputActionType.Button);
            _grab.AddBinding(p1 ? "<Keyboard>/b" : "<Keyboard>/o");
            _grab.AddBinding("<Gamepad>/rightTrigger");
            _grab.AddBinding("<Gamepad>/buttonEast");

            _attack = _map.AddAction("Attack", InputActionType.Button);
            _attack.AddBinding(p1 ? "<Keyboard>/n" : "<Keyboard>/p");
            _attack.AddBinding("<Gamepad>/buttonNorth");
        }

        void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (device is Gamepad && (change == InputDeviceChange.Added || change == InputDeviceChange.Removed
                || change == InputDeviceChange.Reconnected || change == InputDeviceChange.Disconnected))
                AssignDevices();
        }

        void AssignDevices()
        {
            var pads = Gamepad.all.OrderBy(g => g.deviceId).ToList();
            Gamepad mine = null;
            if (pads.Count >= 2) mine = pads[playerIndex];
            else if (pads.Count == 1 && playerIndex == singlePadPlayer) mine = pads[0];

            var devices = new System.Collections.Generic.List<InputDevice>();
            if (Keyboard.current != null) devices.Add(Keyboard.current);
            if (mine != null) devices.Add(mine);

            bool wasEnabled = _map.enabled;
            if (wasEnabled) _map.Disable();
            _map.devices = devices.ToArray();
            if (wasEnabled) _map.Enable();
        }
    }
}
