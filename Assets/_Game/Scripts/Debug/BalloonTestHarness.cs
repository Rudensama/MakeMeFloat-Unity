using UnityEngine;
using UnityEngine.InputSystem;

namespace MakeMeFloat
{
    /// <summary>
    /// Test-scene helper: number keys teleport the pair to stations, Backspace respawns,
    /// F1 toggles a debug overlay with each balloon's state.
    /// </summary>
    public class BalloonTestHarness : MonoBehaviour
    {
        public PairRespawn pair;
        public BalloonTube tube;
        [Tooltip("Station spawn points, in key order 1..9, 0, minus, equals.")]
        public Transform[] stations;
        public bool showOverlay = true;

        static readonly Key[] StationKeys =
        {
            Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5,
            Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9, Key.Digit0, Key.Minus, Key.Equals, Key.Backquote, Key.LeftBracket,
        };
        static readonly string[] StationKeyLabels = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "-", "=", "`", "[" };

        int _current = -1;
        GUIStyle _style;

        void Start()
        {
            // Self-heal references into prefab instances (they break when prefabs are regenerated).
            if (!pair) pair = FindAnyObjectByType<PairRespawn>();
            if (!tube && pair) tube = pair.GetComponentInChildren<BalloonTube>();
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb == null || !pair) return;

            for (int i = 0; i < StationKeys.Length && i < stations.Length; i++)
            {
                if (stations[i] && kb[StationKeys[i]].wasPressedThisFrame)
                {
                    _current = i;
                    pair.TeleportTo(stations[i].position, true);
                }
            }
            if (kb.backspaceKey.wasPressedThisFrame) pair.Respawn();
            if (kb.f1Key.wasPressedThisFrame) showOverlay = !showOverlay;
        }

        void OnGUI()
        {
            if (!showOverlay) return;
            _style ??= new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 13, richText = true };

            var sb = new System.Text.StringBuilder();
            sb.AppendLine("<b>Stations</b>  (number keys, Backspace = respawn, F1 = hide)");
            for (int i = 0; i < stations.Length && i < StationKeys.Length; i++)
            {
                if (!stations[i]) continue;
                string key = StationKeyLabels[i];
                string line = $"{key}  {stations[i].name}";
                sb.AppendLine(i == _current ? $"<color=yellow>{line}</color>" : line);
            }

            if (pair)
            {
                sb.AppendLine();
                foreach (var c in pair.characters)
                {
                    if (!c) continue;
                    var inf = c.inflation;
                    sb.AppendLine($"<b>{c.name}</b>  {(c.IsGrounded ? "grounded" : "air")}" +
                                  $"{(c.IsBracing ? "  BRACE" : "")}  {(inf ? inf.State.ToString() : "-")}" +
                                  $"  air {(inf ? inf.Inflate01 : 0f):0.00}/lent {(inf ? inf.Lent01 : 0f):0.00}" +
                                  $"  v {c.body.linearVelocity.magnitude:0.0}" +
                                  $"  feet {c.FeetY:0.00} (ground {c.LastGroundY:0.00})" +
                                  (inf && inf.State == InflationState.Inflating ? $"  float→{inf.TargetFeetY:0.00}" : "") +
                                  (inf ? $"  lastPeak {inf.LastPeakFeetY:0.00}" : "") +
                                  (c.TowFactor < 0.99f ? $"  HAULING {c.TowFactor:0.00}" : "") +
                                  (c.IsBeingTowed ? "  TOWED" : "") +
                                  (c.IsHanging ? "  HANGING" : "") +
                                  (inf && inf.HeadFitLimited ? "  SQUEEZED" : "") +
                                  (c.IsPushing ? "  PUSHING" : "") +
                                  (c.IsBeingPushed ? "  PUSHED" : "") +
                                  (c.IsTouchingWall ? "  WALL" : "") +
                                  (c.IsStepping ? "  STEP" : "") +
                                  (!c.IsGrounded && c.CanJump ? "  COYOTE" : ""));
                }
                if (tube) sb.AppendLine($"Tube tension {tube.Tension01:0.00}  stretch {(tube.StretchRatio - 1f) * 100f:0}%  ({tube.PathLength:0.00} / {tube.maxLength:0.00} m)");
            }

            sb.AppendLine();
            sb.AppendLine("P1 WASD / Space jump / V float partner / LShift brace");
            sb.AppendLine("P2 Arrows / RCtrl jump / I float partner / RShift brace");
            sb.Append("Pad Stick / A jump / X,RB float partner / LT,LB brace");

            var content = new GUIContent(sb.ToString());
            Vector2 size = _style.CalcSize(content);
            GUI.Box(new Rect(10, 10, size.x + 10, size.y + 6), content, _style);
        }
    }
}
