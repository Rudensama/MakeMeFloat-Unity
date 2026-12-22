using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using P = MakeMeFloat.EditorTools.BalloonPrefabBuilder;

namespace MakeMeFloat.EditorTools
{
    /// <summary>
    /// Menu: Make Me Float / Build ... Generates test scenes made only of prefab instances
    /// (prefabs are created first if missing). Nothing is instantiated at runtime.
    /// </summary>
    public static class BalloonTestSceneBuilder
    {
        const string SceneDir = P.Root + "/Scenes";

        [MenuItem("Make Me Float/Build Edge-Case Test Scene", priority = 0)]
        public static void BuildEdgeCases() => Build(ViewMode.HighAngle, "BalloonTest_EdgeCases", BuildEdgeCaseStations);

        [MenuItem("Make Me Float/Build High-Angle Test Scene", priority = 1)]
        public static void BuildHighAngle() => Build(ViewMode.HighAngle, "BalloonTest_HighAngle", BuildHighAngleLevel);

        [MenuItem("Make Me Float/Build Side-On Test Scene", priority = 2)]
        public static void BuildSideOn() => Build(ViewMode.SideOn, "BalloonTest_SideOn", BuildSideOnLevel);

        /// <summary>Fills the level and returns the station spawn points (first one is where the pair starts).</summary>
        delegate List<Transform> LevelBuilder(Transform levelRoot);

        static void Build(ViewMode mode, string sceneName, LevelBuilder buildLevel)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            P.Ensure();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Scene-specific config (not reusable, so not prefabs).
            var light = new GameObject("Directional Light").AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            light.shadows = LightShadows.Soft;
            light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.75f, 0.82f, 0.95f);
            RenderSettings.ambientEquatorColor = new Color(0.6f, 0.62f, 0.68f);
            RenderSettings.ambientGroundColor = new Color(0.35f, 0.33f, 0.32f);

            var settings = new GameObject("LevelSettings").AddComponent<LevelSettings>();
            settings.viewMode = mode;

            var level = new GameObject("Level").transform;
            var stations = buildLevel(level);
            Vector3 start = stations.Count > 0 ? stations[0].position : new Vector3(0f, 0.05f, 0f);

            // Prefab instances
            var pairGo = Place(P.BalloonPair, null, start);
            var respawn = pairGo.GetComponent<PairRespawn>();
            var tube = pairGo.GetComponentInChildren<BalloonTube>();

            var camGo = Place(P.CoopCamera, null, start + new Vector3(0f, 11f, -8f));
            camGo.transform.rotation = Quaternion.Euler(mode == ViewMode.SideOn ? 8f : 55f, 0f, 0f);
            if (mode == ViewMode.SideOn) camGo.transform.position = start + new Vector3(0f, 3f, -14f);
            // The camera finds the characters itself at runtime (via PairRespawn): references to
            // objects nested in prefab instances break whenever the prefabs are regenerated.

            var harness = new GameObject("TestHarness").AddComponent<BalloonTestHarness>();
            harness.pair = respawn;
            harness.tube = tube;
            harness.stations = stations.ToArray();

            Directory.CreateDirectory(SceneDir);
            string path = $"{SceneDir}/{sceneName}.unity";
            EditorSceneManager.SaveScene(scene, path);
            Debug.Log($"[Make Me Float] Built {path}. Press Play. Number keys jump between stations, F1 toggles the overlay.");
        }

        // ================================================================== edge-case scene

        const float StationSpacing = 26f;

        static List<Transform> BuildEdgeCaseStations(Transform level)
        {
            var spawns = new List<Transform>();
            int i = 0;
            Transform S(string name) => NewStation(level, name, i++, spawns);

            // 1. Step heights: what a jump clears, what needs a float, what needs teamwork.
            {
                var s = S("1 Steps");
                Pad(s);
                float[] h = { 0.25f, 0.5f, 1f, 1.5f, 2f, 3f, 4f, 5f };
                for (int k = 0; k < h.Length; k++)
                {
                    float x = -7f + k * 2f;
                    Block(P.BlockWall, s, new Vector3(x, h[k] * 0.5f, 2.5f), new Vector3(1.8f, h[k], 3f));
                    Label(s, new Vector3(x, 0f, 0.4f), $"{h[k]}m", 0.8f);
                }
                Title(s, "STEPS  0.25 walk up | 0.5-2 jump | 3 float | 4+ float from partner's higher ground");
            }

            // 2. Slopes: walkable vs. ground-check limit (55) vs. too steep.
            {
                var s = S("2 Slopes");
                Pad(s);
                float[] a = { 15f, 30f, 45f, 55f, 65f };
                for (int k = 0; k < a.Length; k++)
                {
                    float x = -6f + k * 3f;
                    Ramp(P.BlockWall, s, x, -1f, a[k], 5f, 2.5f);
                    Label(s, new Vector3(x, 0f, -2f), $"{a[k]}°", 0.8f);
                }
                Title(s, "SLOPES  ground limit is 55°");
            }

            // 3. Gaps across the void, around the 3.84 m tube length.
            {
                var s = S("3 Gaps");
                Block(P.BlockGround, s, new Vector3(0f, -0.5f, -5f), new Vector3(16f, 1f, 6f));
                float[] g = { 1f, 2f, 3f, 4f, 6f };
                for (int k = 0; k < g.Length; k++)
                {
                    float x = -6f + k * 3f;
                    Block(P.BlockGround, s, new Vector3(x, -0.5f, -2f + g[k] + 2f), new Vector3(2.5f, 1f, 4f));
                    Label(s, new Vector3(x, 0f, -3f), $"{g[k]}m", 0.8f);
                }
                Title(s, "GAPS  1-4 m jump | 6 m float | tube is 3.84 m");
            }

            // 4. Ledge hang: brace at the edge while the partner dangles.
            {
                var s = S("4 Ledge Hang");
                Block(P.BlockGround, s, new Vector3(0f, -0.5f, -4f), new Vector3(16f, 1f, 8f));
                Block(P.BlockGround, s, new Vector3(-4f, -6.5f, 5f), new Vector3(8f, 1f, 8f));
                Label(s, new Vector3(-4f, 0f, -1f), "6 m drop to floor", 0.8f);
                Label(s, new Vector3(4f, 0f, -1f), "open void", 0.8f);
                Title(s, "HANG  one braces (Shift/LT), other walks off. Pull up or float up.");
            }

            // 5. Thin walls (rope over the top, counterweight) and a narrow high beam.
            {
                var s = S("5 Walls & Beam");
                Pad(s);
                Block(P.BlockWall, s, new Vector3(-5f, 1.5f, 2f), new Vector3(0.3f, 3f, 10f));
                Block(P.BlockWall, s, new Vector3(-1f, 2.5f, 2f), new Vector3(0.3f, 5f, 10f));
                Block(P.BlockWall, s, new Vector3(5f, 1.5f, -3.5f), new Vector3(2f, 3f, 1f));
                Block(P.BlockWall, s, new Vector3(5f, 2.85f, 2.5f), new Vector3(0.5f, 0.3f, 11f));
                Label(s, new Vector3(-5f, 0f, -3.8f), "wall 3m", 0.7f);
                Label(s, new Vector3(-1f, 0f, -3.8f), "wall 5m", 0.7f);
                Label(s, new Vector3(5f, 0f, -4.8f), "beam 0.5m @3m", 0.7f);
                Title(s, "WALLS  one each side, rope over top | BEAM balance");
            }

            // 6. Ceilings: floating into a roof, inflated head squished in a tunnel.
            {
                var s = S("6 Ceilings");
                Pad(s);
                Block(P.BlockWall, s, new Vector3(-4.5f, 2.65f, 2f), new Vector3(5f, 0.5f, 6f));
                Block(P.BlockWall, s, new Vector3(0.5f, 3.75f, 2f), new Vector3(4f, 0.5f, 6f));
                Block(P.BlockWall, s, new Vector3(4.1f, 1.2f, 2f), new Vector3(0.2f, 2.4f, 6f));
                Block(P.BlockWall, s, new Vector3(6.9f, 1.2f, 2f), new Vector3(0.2f, 2.4f, 6f));
                Block(P.BlockWall, s, new Vector3(5.5f, 2.65f, 2f), new Vector3(3f, 0.5f, 6f));
                Label(s, new Vector3(-4.5f, 0f, -1.6f), "roof 2.4m", 0.7f);
                Label(s, new Vector3(0.5f, 0f, -1.6f), "roof 3.5m", 0.7f);
                Label(s, new Vector3(5.5f, 0f, -1.6f), "tunnel 2.4m", 0.7f);
                Title(s, "CEILINGS  float into roof | inflate inside tunnel");
            }

            // 7. Narrow spaces: corridor, single doorway, pillar for the tube to wrap.
            {
                var s = S("7 Narrow");
                Pad(s);
                Block(P.BlockWall, s, new Vector3(-5.7f, 1.5f, 2f), new Vector3(0.2f, 3f, 8f));
                Block(P.BlockWall, s, new Vector3(-4.3f, 1.5f, 2f), new Vector3(0.2f, 3f, 8f));
                Block(P.BlockWall, s, new Vector3(0.25f, 1.5f, 2f), new Vector3(4.5f, 3f, 0.3f));
                Block(P.BlockWall, s, new Vector3(5.25f, 1.5f, 2f), new Vector3(3.5f, 3f, 0.3f));
                Block(P.BlockWall, s, new Vector3(3f, 1.5f, -3f), new Vector3(1f, 3f, 1f));
                Label(s, new Vector3(-5f, 0f, -2.6f), "corridor 1.2m", 0.7f);
                Label(s, new Vector3(3f, 0f, 1.2f), "door 1m", 0.7f);
                Label(s, new Vector3(3f, 0f, -4.2f), "pillar", 0.7f);
                Title(s, "NARROW  corridor | door | pillar between you");
            }

            // 8. Moving platforms: ride-along, elevator, spinner.
            {
                var s = S("8 Moving");
                Block(P.BlockGround, s, new Vector3(0f, -0.5f, -5f), new Vector3(16f, 1f, 6f));
                Mover(s, new Vector3(-5f, -0.25f, 0.5f), new Vector3(3f, 0.5f, 3f), new Vector3(0f, 0f, 8f), 6f, 0f);
                Block(P.BlockGround, s, new Vector3(-5f, -0.5f, 12.5f), new Vector3(5f, 1f, 5f));
                Mover(s, new Vector3(1f, -0.25f, -0.5f), new Vector3(3f, 0.5f, 3f), new Vector3(0f, 5f, 0f), 8f, 0f);
                Block(P.BlockWall, s, new Vector3(1f, 4.5f, 3f), new Vector3(3f, 1f, 3f));
                Mover(s, new Vector3(6f, -0.25f, 1.5f), new Vector3(5f, 0.5f, 5f), Vector3.zero, 0f, 40f);
                Label(s, new Vector3(-5f, 0f, -3f), "ferry", 0.8f);
                Label(s, new Vector3(1f, 0f, -3f), "elevator", 0.8f);
                Label(s, new Vector3(6f, 0f, -3f), "spinner", 0.8f);
                Title(s, "MOVING  one on, one off: the tube yanks");
            }

            // 9. Surfaces & props: ice, sticky, push boxes, seesaw.
            {
                var s = S("9 Surfaces");
                Pad(s);
                Block(P.BlockIce, s, new Vector3(-5f, 0.05f, -3f), new Vector3(4f, 0.1f, 8f));
                Ramp(P.BlockIce, s, -5f, 2f, 20f, 5f, 4f);
                Block(P.BlockSticky, s, new Vector3(-0.5f, 0.05f, -3f), new Vector3(3f, 0.1f, 8f));
                Ramp(P.BlockSticky, s, -0.5f, 2f, 35f, 5f, 3f);
                Place(P.PushBox, s, Vector3.zero).transform.SetLocalPositionAndRotation(new Vector3(4f, 0.5f, -5f), Quaternion.identity);
                var heavy = Place(P.PushBoxHeavy, s, Vector3.zero);
                heavy.transform.SetLocalPositionAndRotation(new Vector3(6.5f, 0.75f, -5f), Quaternion.identity);
                heavy.transform.localScale = Vector3.one * 1.5f;
                Place(P.Seesaw, s, Vector3.zero).transform.localPosition = new Vector3(4.5f, 0f, 3f);
                Label(s, new Vector3(-5f, 0f, -7.3f), "ice", 0.8f);
                Label(s, new Vector3(-0.5f, 0f, -7.3f), "sticky", 0.8f);
                Label(s, new Vector3(5.2f, 0f, -6.5f), "2kg / 8kg boxes", 0.7f);
                Label(s, new Vector3(4.5f, 0f, 1.4f), "seesaw", 0.7f);
                Title(s, "SURFACES  ice | sticky | push | seesaw");
            }

            // 10. Climb: stack on partner's head, float from a raised level.
            {
                var s = S("10 Climb");
                Pad(s);
                Block(P.BlockWall, s, new Vector3(0f, 2.25f, 6f), new Vector3(16f, 4.5f, 4f));
                Block(P.BlockWall, s, new Vector3(-5f, 6f, 6.5f), new Vector3(4f, 3f, 3f));
                Block(P.BlockWall, s, new Vector3(5f, 1.25f, 1.5f), new Vector3(3f, 2.5f, 2f));
                Label(s, new Vector3(5f, 0f, 0f), "2.5m: stand on head + jump", 0.6f);
                Label(s, new Vector3(0f, 0f, 3.5f), "4.5m: partner on 2.5m block, float", 0.6f);
                Label(s, new Vector3(-5f, 0f, 3.5f), "7.5m shelf above", 0.6f);
                Title(s, "CLIMB  stack | float | float from height");
            }

            // 11. Poles: wrap the rope, tangle it, slalom, use a pole as an anchor to hang from.
            {
                var s = S("11 Poles");
                Pad(s);
                Pole(s, new Vector3(-5.5f, 0f, -1f), 2.5f);                     // single
                Pole(s, new Vector3(-2.6f, 0f, -1f), 2.5f);                     // gate
                Pole(s, new Vector3(-1.4f, 0f, -1f), 2.5f);
                for (int k = 0; k < 5; k++)                                     // slalom
                    Pole(s, new Vector3(1.5f + k * 1.4f, 0f, -2f + (k % 2) * 0.8f), 2f, 0.3f);
                for (int gx = 0; gx < 3; gx++)                                  // grid / forest
                    for (int gz = 0; gz < 3; gz++)
                        Pole(s, new Vector3(-5.5f + gx * 1.6f, 0f, 3f + gz * 1.6f), 2.5f, 0.35f);
                Pole(s, new Vector3(4f, 0f, 4.5f), 6f, 0.5f);                   // tall
                Block(P.BlockWall, s, new Vector3(4f, 3f, 7.5f), new Vector3(4f, 6f, 1f)); // wall behind tall pole
                Label(s, new Vector3(-5.5f, 0f, -2.4f), "single", 0.7f);
                Label(s, new Vector3(-2f, 0f, -2.4f), "gate 1.2m", 0.7f);
                Label(s, new Vector3(4.3f, 0f, -3.4f), "slalom", 0.7f);
                Label(s, new Vector3(-3.9f, 0f, 1.8f), "forest", 0.7f);
                Label(s, new Vector3(4f, 0f, 2.6f), "tall 6m: wrap + hang", 0.6f);
                Title(s, "POLES  wrap | tangle | slalom | hang");
            }

            // 12. Stairs & clutter: step-up (<= 0.35 m) vs. ledges you must jump.
            {
                var s = S("12 Stairs");
                Pad(s);
                // Stair flight: 7 risers of 0.2 m, 0.4 m treads, then a landing.
                for (int k = 0; k < 7; k++)
                {
                    float h = 0.2f * (k + 1);
                    Block(P.BlockWall, s, new Vector3(-4.5f, h * 0.5f, -1.8f + k * 0.4f), new Vector3(3f, h, 0.4f));
                }
                Block(P.BlockWall, s, new Vector3(-4.5f, 0.7f, 2.6f), new Vector3(3f, 1.4f, 2f));
                // Steeper flight: 0.33 m risers.
                for (int k = 0; k < 4; k++)
                {
                    float h = 0.33f * (k + 1);
                    Block(P.BlockWall, s, new Vector3(-0.5f, h * 0.5f, -1.8f + k * 0.5f), new Vector3(2.5f, h, 0.5f));
                }
                // Bricks lying around (walk over them).
                Block(P.BlockGround, s, new Vector3(3f, 0.06f, -2.5f), new Vector3(0.6f, 0.12f, 0.3f));
                Block(P.BlockGround, s, new Vector3(3.5f, 0.1f, -1.2f), new Vector3(0.5f, 0.2f, 0.5f));
                Block(P.BlockGround, s, new Vector3(2.7f, 0.15f, 0.2f), new Vector3(0.8f, 0.3f, 0.4f));
                // Too high to step: needs a jump.
                Block(P.BlockWall, s, new Vector3(5.5f, 0.225f, 0f), new Vector3(2f, 0.45f, 3f));
                Label(s, new Vector3(-4.5f, 0f, -2.6f), "stairs 0.2m", 0.7f);
                Label(s, new Vector3(-0.5f, 0f, -2.6f), "steep 0.33m", 0.7f);
                Label(s, new Vector3(3f, 0f, -3.4f), "bricks", 0.7f);
                Label(s, new Vector3(5.5f, 0f, -2f), "0.45m: jump", 0.7f);
                Title(s, "STAIRS  step up <= 0.35m | bricks | 0.45m needs a jump");
            }

            // 13. Tile scale (4 m tiles, 4x1x4 ground tiles): 1-tile gap, 1/2/3/4 m ledges.
            {
                var s = S("13 Tiles");
                const float T = 4f;
                // Start area: two rows of ground tiles (z = -6, -2), four columns (x = -6, -2, 2, 6).
                foreach (float x in new[] { -6f, -2f, 2f, 6f })
                    foreach (float z in new[] { -6f, -2f })
                        Block(P.BlockGround, s, new Vector3(x, -0.5f, z), new Vector3(T, 1f, T));
                // Left half: a one-tile gap (row z = 2 missing), landing row at z = 6.
                foreach (float x in new[] { -6f, -2f })
                    Block(P.BlockGround, s, new Vector3(x, -0.5f, 6f), new Vector3(T, 1f, T));
                // Right half: ledges rising in 1 m steps (whole tiles, 4x4 footprint).
                Block(P.BlockWall, s, new Vector3(2f, 0.5f, 2f), new Vector3(T, 1f, T));   // 1 m
                Block(P.BlockWall, s, new Vector3(6f, 1f, 2f), new Vector3(T, 2f, T));     // 2 m
                Block(P.BlockWall, s, new Vector3(2f, 1.5f, 6f), new Vector3(T, 3f, T));   // 3 m
                Block(P.BlockWall, s, new Vector3(6f, 2f, 6f), new Vector3(T, 4f, T));     // 4 m
                Label(s, new Vector3(-4f, 0f, 1.2f), "1 tile gap (4 m): jump", 0.8f);
                Label(s, new Vector3(2f, 1f, 0.6f), "1m", 0.8f);
                Label(s, new Vector3(6f, 2f, 0.6f), "2m jump", 0.8f);
                Label(s, new Vector3(2f, 3f, 4.6f), "3m float", 0.8f);
                Label(s, new Vector3(6f, 4f, 4.6f), "4m float from 1m+", 0.6f);
                Title(s, "TILES  4m tiles | gap = jump | 1-2m = jump | 3m = float");
            }

            // 14. Grab: bars and poles to hang / swing on, boxes to drag, a crate that needs both.
            BuildGrabStation(S("14 Grab"));

            // 15. Combat: weapons on the floor, dummies to hit, a cannon to block.
            BuildCombatStation(S("15 Combat"));

            return spawns;
        }

        static void BuildGrabStation(Transform s)
        {
            Pad(s);
            // Row of handles to jump up to and hop along.
            foreach (float x in new[] { -6.5f, -4.5f, -2.5f })
                Put(P.GrabHandle, s, new Vector3(x, 2.5f, 1f), Quaternion.identity, Vector3.one);
            Label(s, new Vector3(-4.5f, 0f, -0.3f), "handles: jump, grab", 0.7f);
            // A handle you can reach standing.
            Put(P.GrabHandle, s, new Vector3(-6f, 1.1f, -3f), Quaternion.identity, Vector3.one);
            Label(s, new Vector3(-6f, 0f, -4f), "low handle", 0.7f);
            // Standing pole: hold on and go round it.
            Put(P.GrabPole, s, new Vector3(0f, 0f, 0f), Quaternion.identity, new Vector3(0.3f, 1.75f, 0.3f));
            Label(s, new Vector3(0f, 0f, -1.4f), "pole: go round", 0.7f);
            // Lying bar on two posts.
            Put(P.GrabPole, s, new Vector3(3.6f, 2.3f, 1f), Quaternion.Euler(0f, 0f, 90f), new Vector3(0.2f, 1.1f, 0.2f));
            Block(P.BlockWall, s, new Vector3(1.3f, 1.15f, 1f), new Vector3(0.3f, 2.3f, 0.3f));
            Block(P.BlockWall, s, new Vector3(3.7f, 1.15f, 1f), new Vector3(0.3f, 2.3f, 0.3f));
            Label(s, new Vector3(2.5f, 0f, -0.3f), "bar: hang", 0.7f);
            // Loose things.
            Put(P.GrabBox, s, new Vector3(5.5f, 0.7f, -3f), Quaternion.identity, Vector3.one);
            Label(s, new Vector3(5.5f, 0f, -4.8f), "crate: grab, drag", 0.7f);
            Put(P.GrabCrate, s, new Vector3(4.6f, 0.7f, 4.6f), Quaternion.identity, Vector3.one);
            Label(s, new Vector3(4.6f, 0f, 3f), "heavy: both grab", 0.7f);
            Title(s, "GRAB  B / O / RT = grab, again = let go | jump lets go of bars and poles");
        }

        /// <summary>Rebuilds the grab props and re-places the grab station in the open scene.</summary>
        [MenuItem("Make Me Float/Rebuild Grab Props + Station", priority = 21)]
        public static void RebuildGrabStation()
        {
            var level = GameObject.Find("Level");
            var harness = Object.FindAnyObjectByType<BalloonTestHarness>();
            var old = level ? level.transform.Find("14 Grab") : null;
            if (old)
            {
                if (harness && harness.stations != null)
                {
                    var keep = new List<Transform>();
                    foreach (var t in harness.stations) if (t && !t.IsChildOf(old)) keep.Add(t);
                    harness.stations = keep.ToArray();
                }
                Object.DestroyImmediate(old.gameObject);
            }
            P.RebuildGrabPrefabs();
            AddGrabStationToOpenScene();
        }

        /// <summary>Adds the grab station to the scene that is open now (keeps everything else as it is).</summary>
        [MenuItem("Make Me Float/Add Grab Station To Open Scene", priority = 20)]
        public static void AddGrabStationToOpenScene()
        {
            P.Ensure();
            var level = GameObject.Find("Level");
            if (!level) { Debug.LogWarning("[Make Me Float] No 'Level' object in the open scene."); return; }
            if (level.transform.Find("14 Grab")) { Debug.Log("[Make Me Float] Grab station is already there."); return; }
            var harness = Object.FindAnyObjectByType<BalloonTestHarness>();
            var spawns = new List<Transform>(harness && harness.stations != null ? harness.stations : new Transform[0]);
            var s = NewStation(level.transform, "14 Grab", 13, spawns);
            BuildGrabStation(s);
            if (harness) { harness.stations = spawns.ToArray(); EditorUtility.SetDirty(harness); }
            EditorSceneManager.MarkSceneDirty(level.scene);
            EditorSceneManager.SaveScene(level.scene);
        }

        static void BuildCombatStation(Transform s)
        {
            Pad(s);
            void Lay(string prefab, float x, string label)
            {
                Put(prefab, s, new Vector3(x, 0.3f, -3.2f), Quaternion.Euler(90f, 0f, 0f), Vector3.one);
                Label(s, new Vector3(x, 0f, -4f), label, 0.7f);
            }
            Lay(CombatPrefabBuilder.Pickaxe, -6.5f, "pickaxe\nboth");
            Lay(CombatPrefabBuilder.Hammer, -4.3f, "hammer\nboth");
            Lay(CombatPrefabBuilder.Sword, -2f, "sword\nGus");
            Lay(CombatPrefabBuilder.Shield, 0.3f, "shield (hold)\nGus");
            Lay(CombatPrefabBuilder.Wand, 2.6f, "wand: fireball\nPoe");
            Lay(CombatPrefabBuilder.Staff, 4.9f, "staff: bubble\nPoe");
            foreach (float x in new[] { -5.5f, -3f, -0.5f })
                Put(CombatPrefabBuilder.Dummy, s, new Vector3(x, 0f, 2.5f), Quaternion.identity, Vector3.one);
            Put(CombatPrefabBuilder.Cannon, s, new Vector3(5f, 0f, 6f), Quaternion.identity, Vector3.one);
            Label(s, new Vector3(5f, 0f, 4.6f), "cannon: block it", 0.7f);
            Title(s, "COMBAT  B / O / RT = pick up, drop | N / P / Y = use");
        }

        /// <summary>Adds the combat station to the scene that is open now, or re-places it.</summary>
        public static void AddCombatStationToOpenScene()
        {
            const string name = "15 Combat";
            var level = GameObject.Find("Level");
            if (!level) { Debug.LogWarning("[Make Me Float] No 'Level' object in the open scene."); return; }
            var harness = Object.FindAnyObjectByType<BalloonTestHarness>();
            var old = level.transform.Find(name);
            var spawns = new List<Transform>();
            if (harness && harness.stations != null)
                foreach (var t in harness.stations) if (t && !(old && t.IsChildOf(old))) spawns.Add(t);
            if (old) Object.DestroyImmediate(old.gameObject);
            var s = NewStation(level.transform, name, 14, spawns);
            BuildCombatStation(s);
            if (harness) { harness.stations = spawns.ToArray(); EditorUtility.SetDirty(harness); }
            EditorSceneManager.MarkSceneDirty(level.scene);
            EditorSceneManager.SaveScene(level.scene);
        }

        static GameObject Put(string prefabPath, Transform parent, Vector3 localPos, Quaternion localRot, Vector3 scale)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(P.Load(prefabPath), parent);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            go.transform.localScale = scale;
            return go;
        }

        static Transform NewStation(Transform level, string name, int index, List<Transform> spawns)
        {
            var root = new GameObject(name).transform;
            root.SetParent(level, false);
            root.localPosition = new Vector3(index * StationSpacing, 0f, 0f);

            var spawn = new GameObject(name).transform; // harness lists stations by spawn name
            spawn.SetParent(root, false);
            spawn.localPosition = new Vector3(0f, 0.05f, -5f);
            spawns.Add(spawn);
            return root;
        }

        static void Pad(Transform s) => Block(P.BlockGround, s, new Vector3(0f, -0.5f, 0f), new Vector3(16f, 1f, 16f));

        static void Title(Transform s, string text) => Label(s, new Vector3(0f, 0f, -7.3f), text, 1f);

        static void Ramp(string prefab, Transform s, float x, float zStart, float angle, float length, float width)
        {
            const float thickness = 0.5f;
            var rot = Quaternion.Euler(-angle, 0f, 0f);
            Vector3 dir = rot * Vector3.forward;
            Vector3 up = rot * Vector3.up;
            Vector3 center = new Vector3(x, 0f, zStart) + dir * (length * 0.5f) - up * (thickness * 0.5f);
            var go = Block(prefab, s, center, new Vector3(width, thickness, length));
            go.transform.localRotation = rot;

            float h = Mathf.Sin(angle * Mathf.Deg2Rad) * length;
            float zEnd = zStart + Mathf.Cos(angle * Mathf.Deg2Rad) * length;
            Block(prefab, s, new Vector3(x, h * 0.5f, zEnd + 1f), new Vector3(width, h, 2f));
        }

        static void Mover(Transform s, Vector3 localCenter, Vector3 size, Vector3 travel, float period, float spin)
        {
            var go = Block(P.MovingPlatform, s, localCenter, size);
            var mp = go.GetComponent<MovingPlatform>();
            mp.travel = travel;
            mp.period = period;
            mp.spinSpeed = spin;
        }

        // ================================================================== simple scenes

        static List<Transform> BuildHighAngleLevel(Transform p)
        {
            Block(P.BlockGround, p, new Vector3(0f, -0.5f, 0f), new Vector3(16f, 1f, 16f));
            Block(P.BlockWall, p, new Vector3(5f, 0.5f, 3f), new Vector3(3f, 1f, 3f));
            Block(P.BlockWall, p, new Vector3(-5f, 1.5f, 3f), new Vector3(3f, 3f, 3f));
            Block(P.BlockGround, p, new Vector3(0f, -0.5f, 17f), new Vector3(16f, 1f, 12f));
            Block(P.BlockWall, p, new Vector3(0f, 1.75f, 26f), new Vector3(16f, 3.5f, 6f));
            Block(P.BlockWall, p, new Vector3(10f, 2f, 0f), new Vector3(1.5f, 4f, 8f));
            foreach (var x in new[] { -4.5f, -1.5f, 1.5f, 4.5f }) Pole(p, new Vector3(x, 0f, -4f), 2.5f);
            foreach (var x in new[] { -3f, 0f, 3f }) Pole(p, new Vector3(x, 0f, 6f), 3f);
            Pole(p, new Vector3(0f, 0f, 14f), 5f, 0.5f);
            return new List<Transform>();
        }

        static List<Transform> BuildSideOnLevel(Transform p)
        {
            const float depth = 4f;
            Block(P.BlockGround, p, new Vector3(0f, -0.5f, 0f), new Vector3(14f, 1f, depth));
            Block(P.BlockGround, p, new Vector3(13f, -0.5f, 0f), new Vector3(6f, 1f, depth));
            Block(P.BlockWall, p, new Vector3(20f, 1.25f, 0f), new Vector3(8f, 3.5f, depth));
            Block(P.BlockWall, p, new Vector3(33f, 3.5f, 0f), new Vector3(6f, 1f, depth));
            Mover(p, new Vector3(27f, -0.25f, 0f), new Vector3(3f, 0.5f, depth), new Vector3(0f, 3.5f, 0f), 7f, 0f); // lift across the pit
            Block(P.BlockGround, p, new Vector3(40f, -0.5f, 0f), new Vector3(8f, 1f, depth));
            Pole(p, new Vector3(4f, 0f, 0f), 1.5f);      // hop over, rope drapes across
            Pole(p, new Vector3(13f, 0f, 0f), 2.5f);     // float over / hang from
            Pole(p, new Vector3(40f, 0f, 0f), 3.5f, 0.5f);
            return new List<Transform>();
        }

        // ================================================================== placement

        static GameObject Place(string prefabPath, Transform parent, Vector3 worldPos)
        {
            var prefab = P.Load(prefabPath);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.transform.position = worldPos;
            return go;
        }

        static GameObject Block(string prefabPath, Transform parent, Vector3 localCenter, Vector3 size)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(P.Load(prefabPath), parent);
            go.transform.localPosition = localCenter;
            go.transform.localScale = size;
            return go;
        }

        /// <summary>Pole standing on y=0 (local), given height and diameter.</summary>
        static GameObject Pole(Transform parent, Vector3 localBase, float height, float diameter = 0.4f)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(P.Load(P.Pole), parent);
            go.transform.localPosition = localBase;
            go.transform.localScale = new Vector3(diameter, height * 0.5f, diameter);
            return go;
        }

        static void Label(Transform parent, Vector3 localPos, string text, float scale)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(P.Load(P.Sign), parent);
            go.name = $"Sign_{text}";
            go.transform.localPosition = localPos;
            go.transform.localScale = Vector3.one * scale;
            go.GetComponentInChildren<TextMesh>().text = text;
        }
    }
}
