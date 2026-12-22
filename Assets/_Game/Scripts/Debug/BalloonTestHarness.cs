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
            Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9, Key.Digit0, Key.Minus, Key.Equals, Key.Backquote, Key.LeftBracket, Key.RightBracket,
        };
        static readonly string[] StationKeyLabels = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "-", "=", "`", "[", "]" };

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
                    if (c) sb.AppendLine(Status(c));
                if (tube) sb.AppendLine($"Tube tension {tube.Tension01:0.00}  stretch {(tube.StretchRatio - 1f) * 100f:0}%  ({tube.PathLength:0.00} / {tube.maxLength:0.00} m)");
            }

            sb.AppendLine();
            sb.AppendLine("P1 WASD / Space jump / V float partner / LShift brace / B grab / N weapon");
            sb.AppendLine("P2 Arrows / RCtrl jump / I float partner / RShift brace / O grab / P weapon");
            sb.Append("Pad Stick / A jump / X,RB float partner / LT,LB brace / RT,B grab / Y weapon");

            var content = new GUIContent(sb.ToString());
            Vector2 size = _style.CalcSize(content);
            GUI.Box(new Rect(10, 10, size.x + 10, size.y + 6), content, _style);
        }

        static string Status(BalloonCharacter c)
        {
            var inf = c.Inflation;
            var loco = c.Locomotion;
            var obst = c.GetComponent<BalloonObstacles>();
            var ground = c.Ground;
            var sb = new System.Text.StringBuilder();
            sb.Append($"<b>{c.name}</b>  {(c.IsGrounded ? "grounded" : "air")}");
            var wielder = c.GetComponent<BalloonWielder>();
            if (wielder && wielder.Held) sb.Append($"  {wielder.Held.name}{(wielder.CanUseHeld ? "" : " (can't use)")}");
            if (c.Brace && c.Brace.IsBracing) sb.Append("  BRACE");
            sb.Append($"  {(inf ? inf.State.ToString() : "-")}");
            sb.Append($"  air {(inf ? inf.Inflate01 : 0f):0.00}/lent {(inf ? inf.Lent01 : 0f):0.00}");
            sb.Append($"  v {c.body.linearVelocity.magnitude:0.0}");
            sb.Append($"  feet {c.FeetY:0.00} (ground {(ground ? ground.LastGroundY : 0f):0.00})");
            if (inf && inf.State == InflationState.Inflating) sb.Append($"  float→{inf.TargetFeetY:0.00}");
            if (inf) sb.Append($"  lastPeak {inf.LastPeakFeetY:0.00}");
            if (loco && loco.TowFactor < 0.99f) sb.Append($"  HAULING {loco.TowFactor:0.00}");
            if (loco && loco.IsBeingTowed) sb.Append("  TOWED");
            if (loco && loco.IsHanging) sb.Append("  HANGING");
            if (inf && inf.HeadFitLimited) sb.Append("  SQUEEZED");
            if (loco && loco.IsPushing) sb.Append("  PUSHING");
            if (loco && loco.IsBeingPushed) sb.Append("  PUSHED");
            if (obst && obst.IsTouchingWall) sb.Append("  WALL");
            if (obst && obst.IsStepping) sb.Append("  STEP");
            if (!c.IsGrounded && ground && ground.HasCoyote) sb.Append("  COYOTE");
            return sb.ToString();
        }
    }
}
