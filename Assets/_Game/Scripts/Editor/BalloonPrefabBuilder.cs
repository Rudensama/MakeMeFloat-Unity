using System.IO;
using UnityEditor;
using UnityEngine;

namespace MakeMeFloat.EditorTools
{
    /// <summary>
    /// Generates every prefab and material the test scenes use. Nothing is spawned at runtime:
    /// scenes contain prefab instances only.
    ///
    /// Prefabs are created when missing. "Rebuild All Prefabs" overwrites them (GUIDs are kept,
    /// so scenes stay linked, but hand edits to the prefabs are lost).
    /// </summary>
    public static class BalloonPrefabBuilder
    {
        public const string Root = "Assets/_Game";
        public const string MatDir = Root + "/Materials";
        public const string MeshDir = Root + "/Meshes";
        public const string CharDir = Root + "/Prefabs/Characters";
        public const string LevelDir = Root + "/Prefabs/Level";
        public const string SystemDir = Root + "/Prefabs/System";

        public const string BalloonP1 = CharDir + "/Balloon_P1.prefab";
        public const string BalloonP2 = CharDir + "/Balloon_P2.prefab";
        public const string BalloonPair = CharDir + "/BalloonPair.prefab";

        public const string BlockGround = LevelDir + "/Block_Ground.prefab";
        public const string BlockWall = LevelDir + "/Block_Wall.prefab";
        public const string BlockIce = LevelDir + "/Block_Ice.prefab";
        public const string BlockSticky = LevelDir + "/Block_Sticky.prefab";
        public const string MovingPlatform = LevelDir + "/MovingPlatform.prefab";
        public const string PushBox = LevelDir + "/PushBox.prefab";
        public const string PushBoxHeavy = LevelDir + "/PushBox_Heavy.prefab";
        public const string Seesaw = LevelDir + "/Seesaw.prefab";
        public const string Sign = LevelDir + "/Sign.prefab";
        public const string Pole = LevelDir + "/Pole.prefab";
        public const string GrabHandle = LevelDir + "/GrabHandle.prefab";
        public const string GrabPole = LevelDir + "/GrabPole.prefab";
        public const string GrabBox = LevelDir + "/GrabBox.prefab";
        public const string GrabCrate = LevelDir + "/GrabCrate_Heavy.prefab";

        public const string CoopCamera = SystemDir + "/CoopCamera.prefab";

        // Character proportions: short capsule body, big head.
        // Matched to the Gus / Poe art: feet to torso top 0.85 m, art head radius 0.56 m (centre 1.42 m).
        // HeadScale shrinks the head (physics sphere + art Head bone) while keeping it on the neck.
        const float BodyRadius = 0.32f;
        const float BodyHeight = 0.85f;
        const float ArtHeadRadius = 0.56f;
        const float HeadScale = 0.9f;
        const float HeadRadius = ArtHeadRadius * HeadScale;
        const float NeckGap = 0.01f;

        public const string ArtDir = Root + "/Art/Characters";
        public const string GusModel = ArtDir + "/Gus.fbx";
        public const string PoeModel = ArtDir + "/Poe.fbx";

        // Neck twist (head yaw relative to body): soft so pulls turn the head, not the body.
        const float NeckTwistSpring = 14f;
        const float NeckTwistDamper = 1.6f;
        const float NeckTwistLimit = 70f;
        // Neck stretch (along the neck): the head can tuck into the body or the body can hang below
        // the head, up to this far either way, sprung back to rest.
        // Very loose on purpose: the body goes first and drags the head behind it, and the head may clip into
        // the body (user's call). Measured against the first 0.15 m / 5 Hz 0.8 / stretch 300-14 / tilt 140-10:
        // head trails 35 cm at a run (was 3), swings 39 cm past on a stop (was 17), settles in 0.9 s.
        // Jump height unchanged. 0.4 m / 2 Hz 0.6 / 120-7 / tilt 55-5 was tried: the head never settled (3 s+).
        const float NeckStretchLimit = 0.35f;
        // Vertical is the softest axis (user asked for more bob): 150 / 10 moved the head 26 cm in a jump, this 35 cm.
        const float NeckStretchSpring = 100f;
        // Balloons are springy but super light: they lose motion almost at once. So the neck and limbs stay
        // DAMPED (the no-damping rule is only for the gameplay body's jump/fall feel).
        const float NeckStretchDamper = 7.5f;
        // (head weight 12.6 N + hanging rope ~6.5 N) / NeckStretchSpring.
        const float NeckRestPreload = 0.19f;
        // Neck sway (head lags the body sideways / forward-back). 2.5 Hz 0.65 with tilt 70-6 "looked weird" (user):
        // the head hung 35 cm behind at a run and the idle rope pulled it up to 25 cm off the body.
        const float NeckSwayFrequency = 3.2f;
        const float NeckSwayDamping = 0.7f;
        // Neck tilt (head leaning on the neck).
        const float NeckTiltSpring = 90f;
        const float NeckTiltDamper = 7f;
        // Limb spin damping (1/s): shaken arms / knots lose their spin fast, like light rubber in air.
        const float BalloonLimbSpinDamping = 3f; // knots: 8 held them still (1-3 deg at a run); they flap at 3
        // Arms lose motion through their joint springs (relative to the body), not by dragging on the air.
        const float BalloonArmSpinDamping = 3f;

        // Rope: 24 x 0.16 m segments = 3.84 m. The chain itself is the connection.
        // Strength comes from the TGS solver, 100 Hz physics and these iteration counts
        // (tested: a dangling partner stretches the whole rope ~5 mm once settled).
        // Small mass, big gravity: the rope falls at 6.4x (BalloonTube.ropeGravityScale), so its WEIGHT on the heads
        // is mass x 6.4 (5.8 N hanging off each head at rest). The neck preload and the tow / hanging thresholds
        // are set against that load. More mass makes a taut rope vibrate and a heavy rope halves the jump.
        const int RopeSegments = 24;
        const float RopeSegmentLength = 0.16f;
        const float RopeRadius = 0.05f;
        const float RopeSegmentMass = 0.0094f;
        const int RopeSolverIterations = 40;
        const int RopeSolverVelocityIterations = 10;
        // Max bend per rope joint (degrees). 45 still lets it wrap poles ~0.4 m wide and up.
        const float RopeBendLimit = 45f;

        [MenuItem("Make Me Float/Rebuild All Prefabs (overwrite)")]
        public static void RebuildAll()
        {
            if (!EditorUtility.DisplayDialog("Rebuild prefabs",
                    "Overwrite every generated prefab under Assets/_Game/Prefabs? Hand edits to them will be lost.",
                    "Rebuild", "Cancel")) return;
            Ensure(true);
        }

        /// <summary>Create any missing prefabs. With overwrite, regenerate all of them.</summary>
        public static void Ensure(bool overwrite = false)
        {
            foreach (var d in new[] { MatDir, CharDir, LevelDir, SystemDir }) Directory.CreateDirectory(d);

            // Order matters: bases before variants, characters before the pair.
            Build(BalloonP1, overwrite, BuildBalloonP1);
            Build(BalloonP2, overwrite, BuildBalloonP2);
            Build(BalloonPair, overwrite, BuildPair);

            Build(BlockGround, overwrite, () => BuildBlock("Block_Ground", Mat("Level_Ground", new Color(0.72f, 0.74f, 0.7f), 0.1f), null));
            Build(BlockWall, overwrite, () => Variant(BlockGround, "Block_Wall", go =>
                go.GetComponent<Renderer>().sharedMaterial = Mat("Level_Wall", new Color(0.55f, 0.6f, 0.72f), 0.1f)));
            Build(BlockIce, overwrite, () => Variant(BlockGround, "Block_Ice", go =>
            {
                go.GetComponent<Renderer>().sharedMaterial = Mat("Level_Ice", new Color(0.7f, 0.9f, 1f), 0.95f);
                go.GetComponent<Collider>().sharedMaterial = PhysMat("Ice", 0.02f, 0.02f, 0f, PhysicsMaterialCombine.Minimum);
            }));
            Build(BlockSticky, overwrite, () => Variant(BlockGround, "Block_Sticky", go =>
            {
                go.GetComponent<Renderer>().sharedMaterial = Mat("Level_Sticky", new Color(0.85f, 0.6f, 0.25f), 0.2f);
                go.GetComponent<Collider>().sharedMaterial = PhysMat("Sticky", 1.5f, 1.5f, 0f, PhysicsMaterialCombine.Maximum);
            }));
            Build(MovingPlatform, overwrite, () => Variant(BlockWall, "MovingPlatform", go =>
            {
                go.GetComponent<Renderer>().sharedMaterial = Mat("Level_Moving", new Color(0.4f, 0.8f, 0.55f), 0.3f);
                var rb = go.AddComponent<Rigidbody>();
                rb.isKinematic = true;
                rb.interpolation = RigidbodyInterpolation.Interpolate;
                go.AddComponent<MakeMeFloat.MovingPlatform>();
                go.isStatic = false;
            }));
            Build(PushBox, overwrite, () => BuildPushBox("PushBox", 2f, new Color(0.9f, 0.75f, 0.45f)));
            Build(PushBoxHeavy, overwrite, () => Variant(PushBox, "PushBox_Heavy", go =>
            {
                go.GetComponent<Rigidbody>().mass = 8f;
                go.GetComponent<Renderer>().sharedMaterial = Mat("Level_BoxHeavy", new Color(0.5f, 0.38f, 0.28f), 0.2f);
            }));
            Build(Seesaw, overwrite, BuildSeesaw);
            Build(Sign, overwrite, BuildSign);
            Build(Pole, overwrite, BuildPole);
            Build(GrabHandle, overwrite, BuildGrabHandle);
            Build(GrabPole, overwrite, BuildGrabPole);
            Build(GrabBox, overwrite, BuildGrabBox);
            // Heavy crate: one balloon delivers ~62 N of pull (its own feet rub off the rest), two ~124 N. 20 kg at
            // 0.45 static friction needs 88 N to start (one can't, two can), 0.3 sliding = 59 N to keep going.
            Build(GrabCrate, overwrite, BuildGrabCrate);
            Build(CoopCamera, overwrite, BuildCamera);
            CombatPrefabBuilder.Ensure(overwrite);

            AssetDatabase.SaveAssets();
        }

        public static GameObject Load(string path) => AssetDatabase.LoadAssetAtPath<GameObject>(path);

        // ------------------------------------------------------------------ plumbing

        internal static void Build(string path, bool overwrite, System.Func<GameObject> make)
        {
            if (!overwrite && Load(path)) return;
            var go = make();
            PrefabUtility.SaveAsPrefabAsset(go, path);
            Object.DestroyImmediate(go);
        }

        static GameObject Variant(string basePath, string name, System.Action<GameObject> modify)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(Load(basePath));
            go.name = name;
            modify(go);
            return go; // saving a prefab instance root creates a variant
        }

        // ------------------------------------------------------------------ characters

        static GameObject BuildBalloonP1()
        {
            // P1 = Gus.
            var c = CreateCharacter("Balloon_P1", 0,
                Mat("Balloon_P1_Body", new Color(0.95f, 0.35f, 0.35f), 0.75f),
                Mat("Balloon_P1_Head", new Color(1f, 0.45f, 0.45f), 0.85f),
                GusModel, CharacterSkin("Gus", new Color(1f, 0.55f, 0.5f)), MatUnlit("Marker_P1", new Color(1f, 0.35f, 0.35f)));
            return c.gameObject;
        }

        static GameObject BuildBalloonP2()
        {
            // P2 = Poe. Built directly (not a variant of P1) because it carries a different model.
            var c = CreateCharacter("Balloon_P2", 1,
                Mat("Balloon_P2_Body", new Color(0.3f, 0.6f, 0.95f), 0.75f),
                Mat("Balloon_P2_Head", new Color(0.4f, 0.7f, 1f), 0.85f),
                PoeModel, CharacterSkin("Poe", new Color(0.5f, 0.72f, 1f)), MatUnlit("Marker_P2", new Color(0.35f, 0.65f, 1f)));
            return c.gameObject;
        }

        /// <summary>
        /// Skin material for a character model. Uses Art/Characters/Textures/T_{name}_BaseColor.png
        /// when it exists (the source textures weren't available at export), else a flat tint.
        /// </summary>
        static Material CharacterSkin(string name, Color tint)
        {
            var mat = Mat($"M_{name}_Skin", tint, 0.6f);
            UseBalloonShader(mat, false);
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{ArtDir}/Textures/T_{name}_BaseColor.png");
            if (tex && mat.GetTexture("_BaseMap") != tex)
            {
                mat.SetTexture("_BaseMap", tex);
                mat.SetColor("_BaseColor", Color.white);
                EditorUtility.SetDirty(mat);
            }
            return mat;
        }

        /// <summary>
        /// Puts a character material on the balloon shader (glossy rubber look).
        /// Eyes use it too, as plain glossy black. Safe to call again.
        /// </summary>
        public static void UseBalloonShader(Material mat, bool eye)
        {
            var shader = Shader.Find("MakeMeFloat/Balloon");
            if (!shader || !mat) return;
            Color baseColor = mat.HasProperty("_BaseColor") ? mat.GetColor("_BaseColor") : Color.white;
            Texture baseMap = mat.HasProperty("_BaseMap") ? mat.GetTexture("_BaseMap") : null;
            if (mat.shader != shader) mat.shader = shader;
            mat.SetColor("_BaseColor", baseColor);
            mat.SetTexture("_BaseMap", baseMap);
            mat.SetFloat("_Smoothness", eye ? 0.92f : 0.82f);
            mat.SetFloat("_RimStrength", eye ? 0f : 0.35f);
            mat.SetFloat("_Translucency", eye ? 0f : 0.3f);
            mat.SetFloat("_StretchTint", eye ? 0f : 0.45f);
            EditorUtility.SetDirty(mat);
        }

        static Material EyeMaterial()
        {
            var mat = Mat("M_Balloon_Eye", new Color(0.08f, 0.08f, 0.1f), 0.9f);
            UseBalloonShader(mat, true);
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{ArtDir}/Textures/T_Balloon_Eye.png");
            if (tex && mat.GetTexture("_BaseMap") != tex)
            {
                mat.SetTexture("_BaseMap", tex);
                mat.SetColor("_BaseColor", Color.white);
                EditorUtility.SetDirty(mat);
            }
            return mat;
        }

        /// <summary>Nests the character model prefab under the root and hooks up BalloonVisualRig.</summary>
        static bool AttachModel(GameObject root, BalloonCharacter c, string modelPath, Material skin)
        {
            // Collider fitting reads the mesh vertices: the model must be Read/Write enabled.
            if (AssetImporter.GetAtPath(modelPath) is ModelImporter mi && !mi.isReadable)
            {
                mi.isReadable = true;
                mi.SaveAndReimport();
            }
            var modelAsset = Load(modelPath);
            if (!modelAsset) return false;
            var model = (GameObject)PrefabUtility.InstantiatePrefab(modelAsset, root.transform);
            model.name = "Model";
            model.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity); // feet on the ground, facing +Z
            var eye = EyeMaterial();
            foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                var mats = smr.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                    mats[i] = mats[i] && mats[i].name.Contains("Eye") ? eye : skin;
                smr.sharedMaterials = mats;
                smr.updateWhenOffscreen = true; // bones are moved by script; keep bounds honest
            }
            var anim = model.GetComponent<Animator>();
            if (anim) anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            Transform headBone = null;
            foreach (var t in model.GetComponentsInChildren<Transform>())
                if (t.name == "Head") { headBone = t; break; }
            if (headBone)
            {
                // Head bone sits at the art head centre: shrink it, then drop it so the chin stays on the neck
                // (lines up with the physics head). Done before BuildRagdoll so head knots fit the scaled mesh.
                headBone.localScale *= HeadScale;
                headBone.position += model.transform.up * (HeadRadius - ArtHeadRadius);
            }
            var rig = root.AddComponent<BalloonVisualRig>();
            rig.model = model.transform;
            rig.headBone = headBone;
            // Face: the head mesh's blendshapes (balloon puff, landing squash, expressions).
            var face = root.AddComponent<BalloonFace>();
            face.character = c;
            foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>())
                if (smr.name.EndsWith("_Head")) face.head = smr;
            // Eyes: lids, blinks, gaze (same head mesh).
            var eyes = root.AddComponent<BalloonEyes>();
            eyes.head = face.head;
            // Poe's lids come down further at the same weight: a lighter resting lid, or Poe reads gloomy.
            if (eyes.head && eyes.head.name.StartsWith("Poe")) eyes.restLid = 0.25f;
            // Breathing: belly swell + small head rise, faster after running.
            var breath = root.AddComponent<BalloonBreathing>();
            foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>())
                if (smr.name.EndsWith("_Body")) breath.body = smr;
            // Skin: tells the balloon shader how full of air the head is (paler when inflated).
            var skinFx = root.AddComponent<BalloonSkin>();
            skinFx.character = c;
            skinFx.head = face.head;
            root.AddComponent<BalloonGait>(); // walk cycle for the legs, arm swing and foot dust
            BuildRagdoll(root, c, model.transform);
            return true;
        }

        // ------------------------------------------------------------------ active ragdoll limbs

        static Transform FindBone(Transform model, string name)
        {
            foreach (var t in model.GetComponentsInChildren<Transform>()) if (t.name == name) return t;
            return null;
        }

        /// <summary>
        /// Capsule fitted (in <paramref name="frame"/>'s space) around the rest-pose vertices whose
        /// strongest weight is one of <paramref name="boneNames"/>.
        /// </summary>
        static CapsuleCollider FitCapsule(GameObject go, Transform frame, Transform model, string[] boneNames, float radiusScale)
        {
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = -min;
            int count = 0;
            foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                var mesh = smr.sharedMesh;
                var bones = smr.bones;
                var bind = mesh.bindposes;
                var weights = mesh.boneWeights;
                var verts = mesh.vertices;
                var wanted = new bool[bones.Length];
                for (int b = 0; b < bones.Length; b++)
                    wanted[b] = bones[b] && System.Array.IndexOf(boneNames, bones[b].name) >= 0;
                for (int i = 0; i < verts.Length; i++)
                {
                    int bi = weights[i].boneIndex0; // strongest influence
                    if (!wanted[bi]) continue;
                    Vector3 world = bones[bi].localToWorldMatrix.MultiplyPoint3x4(bind[bi].MultiplyPoint3x4(verts[i]));
                    Vector3 p = frame.InverseTransformPoint(world);
                    min = Vector3.Min(min, p); max = Vector3.Max(max, p); count++;
                }
            }
            var cap = go.AddComponent<CapsuleCollider>();
            if (count == 0) { cap.radius = 0.05f; cap.height = 0.1f; return cap; }
            Vector3 size = max - min;
            int dir = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
            float a = size[(dir + 1) % 3], b2 = size[(dir + 2) % 3];
            cap.direction = dir;
            cap.center = (min + max) * 0.5f;
            cap.radius = Mathf.Max(0.02f, (a + b2) * 0.25f * radiusScale);
            cap.height = Mathf.Max(cap.radius * 2f, size[dir]);
            return cap;
        }

        struct LimbSpec
        {
            public string bone, parent; public LimbRole role; public int side;
            public float mass, freq, damping;
            public string[] collide; public float radiusScale;
            public Vector3 twistAxisWorld; // primary joint axis (world, rest pose)
            public float twistLow, twistHigh, swingY, swingZ, linearLimit;
        }

        static void BuildRagdoll(GameObject root, BalloonCharacter c, Transform model)
        {
            int layer = BalloonLayers.Limb;
            var specs = new System.Collections.Generic.List<LimbSpec>();
            foreach (var (s, sign) in new[] { ("L", -1), ("R", 1) })
            {
                // Simple connected arm from the rig: Shoulder (static, on the body) -> UpperArm (pivot at the
                // arm root = shoulder joint) -> Forearm (elbow, halfway; includes the hand).
                Transform upper = FindBone(model, $"UpperArm.{s}"), fore = FindBone(model, $"Forearm.{s}");
                Vector3 armDir = upper && fore ? (fore.position - upper.position).normalized : Vector3.right * sign;
                // Balloon arms: inflated, so they hold their relaxed pose and spring back QUICKLY (fast spring, damped
                // in the joint). A slow spring + heavy air drag pinned both arms straight back at a run and let them
                // whip on jumps. Shoulder still the loosest joint: the whole arm moves from its root.
                specs.Add(new LimbSpec { bone = $"UpperArm.{s}", parent = "body", role = LimbRole.Arm, side = sign, mass = 0.1f,
                    freq = 3f, damping = 0.6f, collide = new[] { $"UpperArm.{s}" }, radiusScale = 0.9f,
                    twistAxisWorld = armDir, twistLow = -40f, twistHigh = 40f, swingY = 95f, swingZ = 95f, linearLimit = 0.04f });
                // Elbow: forearm + hand swing as one piece and lag/flap behind the upper arm.
                specs.Add(new LimbSpec { bone = $"Forearm.{s}", parent = $"UpperArm.{s}", role = LimbRole.Forearm, side = sign, mass = 0.06f,
                    freq = 4.5f, damping = 0.55f, collide = new[] { $"Forearm.{s}" }, radiusScale = 0.85f,
                    twistAxisWorld = armDir, twistLow = -20f, twistHigh = 20f, swingY = 60f, swingZ = 60f, linearLimit = 0.03f });
                // Leg: pivots at the hip inside the body; carries the foot (collider fitted to the foot).
                specs.Add(new LimbSpec { bone = $"Leg.{s}", parent = "body", role = LimbRole.Foot, side = sign, mass = 0.06f,
                    // Kinematic (see below): freq / limits here are unused.
                    freq = 16f, damping = 0.45f, collide = new[] { $"Foot.{s}" }, radiusScale = 0.8f,
                    twistAxisWorld = Vector3.right, twistLow = -150f, twistHigh = 150f, swingY = 15f, swingZ = 50f, linearLimit = 0.38f });
            }
            // Knot: Gus's sits on his head, Poe's on his rear. Low damping = boing.
            Transform knot = FindBone(model, "Knot"), knotEnd = FindBone(model, "Knot_End");
            if (knot && knotEnd)
            {
                bool onHead = false; // Gus's knot hangs off the head (via KnotBase), Poe's off the pelvis
                for (var p = knot.parent; p; p = p.parent) if (p.name == "Head") { onHead = true; break; }
                Vector3 kDir = (knotEnd.position - knot.position).normalized;
                specs.Add(new LimbSpec { bone = "Knot", parent = onHead ? "head" : "body", role = LimbRole.Knot, mass = 0.02f,
                    freq = 5f, damping = 0.12f, collide = new[] { "Knot" }, radiusScale = 0.9f,
                    twistAxisWorld = kDir, twistLow = -25f, twistHigh = 25f, swingY = 50f, swingZ = 50f, linearLimit = 0.03f });
                specs.Add(new LimbSpec { bone = "Knot_End", parent = "Knot", role = LimbRole.Knot, mass = 0.015f,
                    freq = 6.5f, damping = 0.1f, collide = new[] { "Knot_End" }, radiusScale = 0.8f,
                    twistAxisWorld = kDir, twistLow = -30f, twistHigh = 30f, swingY = 60f, swingZ = 60f, linearLimit = 0.03f });
            }

            var container = new GameObject("Ragdoll").transform;
            container.SetParent(root.transform, false);
            var ragdoll = root.AddComponent<BalloonRagdoll>();
            root.AddComponent<BalloonArmPose>();  // hands on a held grab point
            root.AddComponent<BalloonKnotFlap>(); // knots flutter in the wind

            // The model is VISUAL ONLY. Like a physics asset with kinematic torso/head bodies: KINEMATIC rigidbodies
            // in the pose of the model's Body and Head bones (BalloonRagdoll moves them onto the capsule / sphere
            // every physics step), and only the limbs simulate, jointed to those — never to the gameplay capsule /
            // sphere. They are SEPARATE objects in the Ragdoll container, not the bones themselves: the visual rig
            // moves/rescales the bones every rendered frame (interpolated), which jerked the joints (knot shaking,
            // arms tripping the leash).
            Rigidbody KinematicBone(string boneName)
            {
                var b = FindBone(model, boneName);
                var g = new GameObject("Phys_" + boneName);
                g.transform.SetParent(container, false);
                g.transform.SetPositionAndRotation(b.position, b.rotation);
                g.transform.localScale = b.lossyScale;   // head bone is scaled (HeadScale): joint anchors match the art
                var arb = g.AddComponent<Rigidbody>();
                arb.isKinematic = true;
                arb.useGravity = false;
                arb.interpolation = RigidbodyInterpolation.None;
                return arb;
            }
            ragdoll.bodyBone = KinematicBone("Body");
            ragdoll.headBone = KinematicBone("Head");

            // Torso blocker: fitted to the visible torso, inside the body capsule, on the kinematic Body proxy (not
            // the gameplay body), so arms bumping it can't push the character. Only arms collide with it.
            var blockerGo = new GameObject("TorsoBlocker");
            blockerGo.layer = BalloonLayers.Blocker; // never seen by the movement probes (see BalloonLayers)
            blockerGo.transform.SetPositionAndRotation(c.body.position, c.body.rotation); // fit in the body's frame...
            blockerGo.transform.SetParent(ragdoll.bodyBone.transform, true);              // ...but ride on the bone
            var fit = FitCapsule(blockerGo, blockerGo.transform, model, new[] { "Body" }, 1f);
            var capC = c.bodyCollider;
            float maxR = capC.radius - 0.02f;
            fit.radius = Mathf.Min(fit.radius, maxR);
            fit.height = Mathf.Min(fit.height, capC.height - 0.04f);
            fit.center = new Vector3(0f, Mathf.Clamp(fit.center.y, -capC.height * 0.5f + fit.radius, capC.height * 0.5f - fit.radius), 0f);
            fit.sharedMaterial = PhysMat("Balloon_Limb", 0f, 0f, 0.2f, PhysicsMaterialCombine.Minimum);
            ragdoll.torsoBlocker = fit;
            var made = new System.Collections.Generic.Dictionary<string, Rigidbody>();
            // Slippery balloon rubber: limbs bump and bounce off things but never snag a jump on a ledge lip.
            var limbPhys = PhysMat("Balloon_Limb", 0f, 0f, 0.2f, PhysicsMaterialCombine.Minimum);

            foreach (var sp in specs)
            {
                var bone = FindBone(model, sp.bone);
                if (!bone) continue;
                var go = new GameObject("RB_" + sp.bone);
                go.transform.SetParent(container, false);
                go.transform.SetPositionAndRotation(bone.position, bone.rotation);
                if (layer >= 0) go.layer = layer;

                var rb = go.AddComponent<Rigidbody>();
                rb.mass = sp.mass;
                rb.linearDamping = 0.05f;
                // Balloon rubber is super light: shaken parts lose their spin almost at once.
                rb.angularDamping = sp.role == LimbRole.Foot ? 0.05f : sp.role == LimbRole.Knot ? BalloonLimbSpinDamping : BalloonArmSpinDamping;
                rb.interpolation = RigidbodyInterpolation.Interpolate;
                rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
                // Arm/hand chains get extra solver work so the wrist limit holds while the arm pumps.
                bool armChain = sp.role == LimbRole.Arm;
                rb.solverIterations = armChain ? 24 : 12;
                rb.solverVelocityIterations = armChain ? 8 : 4;
                rb.maxAngularVelocity = 40f;

                var cap = FitCapsule(go, go.transform, model, sp.collide, sp.radiusScale);
                cap.sharedMaterial = limbPhys;
                if (sp.role == LimbRole.Arm && cap.direction == 1)
                {
                    // Trim the shoulder end: the arm root sits inside the torso, so a full-length collider
                    // would always overlap the torso blocker. Starting 14 cm out lets the body block the arm.
                    const float trim = 0.14f;
                    float start = cap.center.y - cap.height * 0.5f, end = cap.center.y + cap.height * 0.5f;
                    start = Mathf.Max(start, trim);
                    cap.radius = Mathf.Min(cap.radius, (end - start) * 0.5f); // keep the capsule inside [start, end]
                    cap.height = Mathf.Max(cap.radius * 2f, end - start);
                    cap.center = new Vector3(cap.center.x, (start + end) * 0.5f, cap.center.z);
                }
                if (sp.role == LimbRole.Foot)
                {
                    // Clear of the floor at rest (the body capsule stands on the ground, not the feet),
                    // so feet only bump into steps and walls instead of being shoved by the ground.
                    cap.height *= 0.75f;
                    cap.center += go.transform.InverseTransformDirection(Vector3.up) * 0.07f;
                    // Legs are KINEMATIC: BalloonRagdoll sets their pose directly every frame (exact cartoon
                    // gait, no spring lag). No joint — a kinematic limb jointed to the body would drag the body.
                    rb.isKinematic = true;
                    rb.interpolation = RigidbodyInterpolation.None; // pose is written straight to the bone in LateUpdate
                    made[sp.bone] = rb;
                    ragdoll.limbs.Add(new RagdollLimb { name = sp.bone, role = sp.role, side = sp.side, bone = bone, rb = rb });
                    continue;
                }

                Rigidbody parent = sp.parent == "body" ? ragdoll.bodyBone : sp.parent == "head" ? ragdoll.headBone : made[sp.parent];
                var j = go.AddComponent<ConfigurableJoint>();
                j.connectedBody = parent;
                j.autoConfigureConnectedAnchor = false;
                j.anchor = Vector3.zero;
                j.connectedAnchor = parent.transform.InverseTransformPoint(go.transform.position);
                Vector3 axis = go.transform.InverseTransformDirection(sp.twistAxisWorld).normalized;
                Vector3 secondary = go.transform.InverseTransformDirection(Vector3.up);
                if (Mathf.Abs(Vector3.Dot(axis, secondary.normalized)) > 0.95f) secondary = go.transform.InverseTransformDirection(Vector3.forward);
                j.axis = axis;
                j.secondaryAxis = secondary;
                // Knots: small, sprung positional play (squash & stretch at the joint), hard limited.
                // Arms: plain ball joints (position LOCKED). The sliding play on these light, off-centre bodies
                // turned fast body turns (12 rad/s yaw) into 2000+ rad/s blow-ups that tore the arms off.
                bool armJoint = sp.role == LimbRole.Arm || sp.role == LimbRole.Forearm;
                j.xMotion = j.yMotion = j.zMotion = armJoint ? ConfigurableJointMotion.Locked : ConfigurableJointMotion.Limited;
                j.linearLimit = new SoftJointLimit { limit = sp.linearLimit, contactDistance = 0.01f };
                // Rotation: knots keep their limits (they're tuned); arms, hands and feet swing freely,
                // held only by their springs (user: "no limit except knot").
                j.angularXMotion = j.angularYMotion = j.angularZMotion =
                    sp.role == LimbRole.Knot ? ConfigurableJointMotion.Limited : ConfigurableJointMotion.Free;
                j.lowAngularXLimit = new SoftJointLimit { limit = sp.twistLow };
                j.highAngularXLimit = new SoftJointLimit { limit = sp.twistHigh };
                j.angularYLimit = new SoftJointLimit { limit = sp.swingY };
                j.angularZLimit = new SoftJointLimit { limit = sp.swingZ };
                // Upper arms are jointed to the body, whose torso blocker must still push them: a joint with
                // enableCollision off would silently disable that contact. (Other body colliders are ignored
                // per collider pair in BalloonRagdoll.Start.)
                j.enableCollision = sp.role == LimbRole.Arm;
                j.enablePreprocessing = false;
                // Body/head parents are kinematic bones (infinite mass), so this only matters limb-to-limb:
                // the parent limb counts as heavier so a hand can't yank its arm around.
                // (connectedMassScale scales the parent's INVERSE mass, so < 1 = heavier parent.)
                j.connectedMassScale = sp.parent == "body" || sp.parent == "head" ? 1f : 0.25f;
                made[sp.bone] = rb;

                ragdoll.limbs.Add(new RagdollLimb { name = sp.bone, role = sp.role, side = sp.side, bone = bone, rb = rb, joint = j,
                    frequency = sp.freq, dampingRatio = sp.damping,
                    // Balloon-light arms float; hands carry some weight so they flap behind; knots stay perky.
                    // Arms feel real weight so they hang and swing from the shoulder; knots stay perky.
                    gravityScale = sp.role switch { LimbRole.Foot => 1f, LimbRole.Knot => 0.3f, _ => 0.7f },
                    // Air drag: balloon rubber loses motion fast. The arm trails back from the shoulder, the hand
                    // flaps at the wrist, knots settle quickly instead of shaking.
                    // Arms: only a little, so they trail slightly at a run / fall instead of being pinned behind.
                    airDrag = sp.role switch { LimbRole.Arm => 2.5f, LimbRole.Forearm => 3.5f, LimbRole.Knot => 6f, _ => 0.05f } });
            }

        }

        static GameObject BuildPair()
        {
            var root = new GameObject("BalloonPair");

            var a = (GameObject)PrefabUtility.InstantiatePrefab(Load(BalloonP1), root.transform);
            a.name = "Balloon A (P1)";
            a.transform.localPosition = new Vector3(-0.9f, 0f, 0f);
            var b = (GameObject)PrefabUtility.InstantiatePrefab(Load(BalloonP2), root.transform);
            b.name = "Balloon B (P2)";
            b.transform.localPosition = new Vector3(0.9f, 0f, 0f);

            var tubeGo = new GameObject("Tube");
            tubeGo.transform.SetParent(root.transform, false);
            var tube = tubeGo.AddComponent<BalloonTube>();
            // Drawn as a 3D striped plastic hose (thicker than the thin collision segments).
            tubeGo.AddComponent<MeshFilter>();
            var hoseMr = tubeGo.AddComponent<MeshRenderer>();
            hoseMr.sharedMaterial = HoseMaterial();
            tubeGo.AddComponent<HoseRenderer>();
            tube.a = a.GetComponent<BalloonCharacter>();
            tube.b = b.GetComponent<BalloonCharacter>();
            tube.maxLength = RopeSegments * RopeSegmentLength;
            tube.headBackAnchor = new Vector3(0f, 0.05f * HeadScale, -HeadRadius);
            BuildRope(tube);

            var respawn = root.AddComponent<PairRespawn>();
            respawn.characters = new[] { tube.a, tube.b };
            return root;
        }

        /// <summary>
        /// Chain of capsule rigidbodies from A's head-back anchor to B's. The first and last segments
        /// stick straight out of the backs of the heads (the head joints allow no bend), and the rest
        /// lie on a horizontal arc behind the pair, so the rope starts at full length with no joint
        /// error and every bend inside its limit.
        /// </summary>
        static void BuildRope(BalloonTube tube)
        {
            Transform headA = tube.a.head.transform, headB = tube.b.head.transform;
            Vector3 pA = headA.position + headA.rotation * tube.headBackAnchor;
            Vector3 pB = headB.position + headB.rotation * tube.headBackAnchor;
            float segLen = tube.maxLength / RopeSegments;
            Vector3 pA1 = pA - headA.forward * segLen;   // straight out of A's back
            Vector3 pB1 = pB - headB.forward * segLen;   // straight out of B's back
            var arc = ArcPoints(pA1, pB1, tube.maxLength - 2f * segLen, RopeSegments - 2);
            var pts = new Vector3[RopeSegments + 1];
            pts[0] = pA;
            for (int k = 0; k < arc.Length; k++) pts[k + 1] = arc[k];
            pts[RopeSegments] = pB;
            var ropePhys = PhysMat("Balloon_Rope", 0.6f, 0.5f, 0f, PhysicsMaterialCombine.Average);

            var segs = new Rigidbody[RopeSegments];
            for (int i = 0; i < RopeSegments; i++)
            {
                var go = new GameObject($"Seg_{i:00}");
                go.transform.SetParent(tube.transform, false);
                go.transform.SetPositionAndRotation((pts[i] + pts[i + 1]) * 0.5f,
                    Quaternion.LookRotation(pts[i + 1] - pts[i], Vector3.up));

                var rb = go.AddComponent<Rigidbody>();
                rb.mass = RopeSegmentMass;
                rb.linearDamping = 0.3f;
                rb.angularDamping = 0.6f;
                rb.interpolation = RigidbodyInterpolation.Interpolate;
                rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
                rb.solverIterations = RopeSolverIterations;
                rb.solverVelocityIterations = RopeSolverVelocityIterations;
                rb.maxDepenetrationVelocity = 3f;
                rb.maxAngularVelocity = 40f;

                var cap = go.AddComponent<CapsuleCollider>();
                cap.direction = 2; // along local Z, the rope direction
                cap.radius = RopeRadius;
                cap.height = segLen + RopeRadius; // slight overlap so the rope has no gaps
                cap.sharedMaterial = ropePhys;

                // Link to previous segment (or A's head) at this segment's start.
                Rigidbody prev = i == 0 ? tube.a.head : segs[i - 1];
                RopeJoint(go, prev, new Vector3(0f, 0f, -segLen * 0.5f), pts[i], lockBend: i == 0);
                segs[i] = rb;
            }
            // Last segment also ties to B's head at its end.
            RopeJoint(segs[RopeSegments - 1].gameObject, tube.b.head, new Vector3(0f, 0f, segLen * 0.5f), pts[RopeSegments], lockBend: true);
            tube.segments = segs;
        }

        /// <summary>
        /// Rope link. Primary axis = the segment's length (local Z), so angular X is TWIST around the
        /// rope (always free) and Y/Z are BEND: limited between segments, locked where the rope
        /// meets a head. Limits are measured from "straight"; BalloonTube rebases them at startup.
        /// </summary>
        static ConfigurableJoint RopeJoint(GameObject go, Rigidbody connected, Vector3 localAnchor, Vector3 worldPoint, bool lockBend)
        {
            var j = go.AddComponent<ConfigurableJoint>();
            j.connectedBody = connected;
            j.autoConfigureConnectedAnchor = false;
            j.anchor = localAnchor;
            j.connectedAnchor = connected.transform.InverseTransformPoint(worldPoint);
            j.axis = Vector3.forward;
            j.secondaryAxis = Vector3.up;
            // Rigid link (stays strong). Stretch comes from BalloonTube lengthening links under tension.
            j.xMotion = j.yMotion = j.zMotion = ConfigurableJointMotion.Locked;
            j.angularXMotion = ConfigurableJointMotion.Free; // twist
            var bend = lockBend ? ConfigurableJointMotion.Locked : ConfigurableJointMotion.Limited;
            j.angularYMotion = j.angularZMotion = bend;
            j.angularYLimit = new SoftJointLimit { limit = RopeBendLimit };
            j.angularZLimit = new SoftJointLimit { limit = RopeBendLimit };
            j.enableCollision = false;
            j.enablePreprocessing = false;
            return j;
        }

        /// <summary>
        /// N+1 points on a horizontal circular arc from a to b (bulging toward -Z), with N equal chords
        /// whose total is <paramref name="length"/>.
        /// </summary>
        static Vector3[] ArcPoints(Vector3 a, Vector3 b, float length, int n)
        {
            Vector3 mid = (a + b) * 0.5f;
            float half = Vector3.Distance(a, b) * 0.5f;
            Vector3 xAxis = (b - a).normalized;
            Vector3 bulge = Vector3.Cross(Vector3.up, xAxis); // -Z when a→b is +X
            if (Vector3.Dot(bulge, Vector3.back) < 0f) bulge = -bulge;

            // Solve total chord length(theta) = length by bisection. Ratio grows with theta.
            float lo = 1e-4f, hi = 2f * Mathf.PI - 1e-3f;
            for (int it = 0; it < 60; it++)
            {
                float th = (lo + hi) * 0.5f;
                float total = n * 2f * half * Mathf.Sin(th / (2f * n)) / Mathf.Sin(th * 0.5f);
                if (total < length) lo = th; else hi = th;
            }
            float theta = (lo + hi) * 0.5f;
            float r = half / Mathf.Sin(theta * 0.5f);
            Vector3 center = mid - bulge * (r * Mathf.Cos(theta * 0.5f));

            var pts = new Vector3[n + 1];
            for (int k = 0; k <= n; k++)
            {
                float phi = -theta * 0.5f + theta * k / n;
                pts[k] = center + xAxis * (r * Mathf.Sin(phi)) + bulge * (r * Mathf.Cos(phi));
            }
            pts[0] = a; pts[n] = b; // exact ends
            return pts;
        }

        static BalloonCharacter CreateCharacter(string name, int playerIndex, Material bodyMat, Material headMat,
            string modelPath, Material skin, Material markerMat)
        {
            bool hasModel = Load(modelPath); // primitives only as a fallback when the art is missing
            var bodyPhys = PhysMat("Balloon_Body", 0.8f, 0.6f, 0f, PhysicsMaterialCombine.Average);
            var headPhys = PhysMat("Balloon_Head", 0.4f, 0.3f, 0.35f, PhysicsMaterialCombine.Average);

            var root = new GameObject(name);

            // Body
            var bodyGo = new GameObject("Body");
            bodyGo.transform.SetParent(root.transform, false);
            bodyGo.transform.localPosition = new Vector3(0f, BodyHeight * 0.5f, 0f);
            var body = bodyGo.AddComponent<Rigidbody>();
            body.mass = 1.5f;
            body.linearDamping = 0.1f;
            body.angularDamping = 1f;
            SetupRigidbody(body);
            var cap = bodyGo.AddComponent<CapsuleCollider>();
            cap.radius = BodyRadius;
            cap.height = BodyHeight;
            cap.sharedMaterial = bodyPhys;

            // Body never tips over: only yaw is free. Pulls tilt the head (neck joint) instead.
            body.constraints = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;

            if (!hasModel)
            {
                Visual(PrimitiveType.Capsule, bodyGo.transform, Vector3.zero, Quaternion.identity,
                    new Vector3(BodyRadius * 2f, BodyHeight * 0.5f, BodyRadius * 2f), bodyMat, "BodyVisual");
                // Body facing: a small dark tab on the chest (turns with the body's yaw only).
                Visual(PrimitiveType.Cube, bodyGo.transform, new Vector3(0f, 0.15f, BodyRadius - 0.02f), Quaternion.identity,
                    new Vector3(0.2f, 0.14f, 0.12f), Mat("Balloon_FacingBody", new Color(0.15f, 0.15f, 0.2f), 0.3f), "BodyFacing");
            }

            // Head
            var headGo = new GameObject("Head");
            headGo.transform.SetParent(root.transform, false);
            headGo.transform.localPosition = new Vector3(0f, BodyHeight + NeckGap + HeadRadius, 0f);
            var head = headGo.AddComponent<Rigidbody>();
            head.mass = 0.4f;
            head.linearDamping = 0.2f;
            head.angularDamping = 2f;
            SetupRigidbody(head);
            var sph = headGo.AddComponent<SphereCollider>();
            sph.radius = HeadRadius;
            sph.sharedMaterial = headPhys;

            if (!hasModel)
            {
                Visual(PrimitiveType.Sphere, headGo.transform, Vector3.zero, Quaternion.identity, Vector3.one * (HeadRadius * 2f), headMat, "HeadVisual");
                // Head facing: a yellow nose (follows the head's own tilt and twist, separate from the body).
                Visual(PrimitiveType.Capsule, headGo.transform, new Vector3(0f, 0.02f, HeadRadius - 0.01f), Quaternion.Euler(90f, 0f, 0f),
                    new Vector3(0.13f, 0.11f, 0.13f), Mat("Balloon_FacingHead", new Color(1f, 0.85f, 0.2f), 0.4f), "HeadFacing");
            }

            // Neck: springy and limited. Pulls bend the head first, then drag the body.
            var neck = headGo.AddComponent<ConfigurableJoint>();
            neck.connectedBody = body;
            neck.autoConfigureConnectedAnchor = false;
            neck.anchor = new Vector3(0f, -HeadRadius, 0f);
            neck.connectedAnchor = new Vector3(0f, BodyHeight * 0.5f + NeckGap, 0f);
            // Linear X = along the neck (axis is up): limited and sprung, so landings tuck the head
            // in and a dangling body stretches the neck.
            // Linear Y/Z = sideways (forward/back, left/right): a soft limited sway, so the BODY moves first
            // (tummy out) and the head lags a little behind, then catches up. Acceleration drives: the lag is
            // the same whatever the head's mass (~35 cm at a full-speed start). Shares the 35 cm linear limit.
            neck.xMotion = neck.yMotion = neck.zMotion = ConfigurableJointMotion.Limited;
            neck.linearLimit = new SoftJointLimit { limit = NeckStretchLimit, contactDistance = 0.01f };
            neck.xDrive = new JointDrive { positionSpring = NeckStretchSpring, positionDamper = NeckStretchDamper, maximumForce = float.MaxValue };
            float sw = 2f * Mathf.PI * NeckSwayFrequency;
            neck.yDrive = neck.zDrive = new JointDrive { positionSpring = sw * sw, positionDamper = 2f * NeckSwayDamping * sw,
                                                         maximumForce = float.MaxValue, useAcceleration = true };
            // Pre-load so head + rope weight (~19 cm sag) rests at the design height. Joint target
            // positions are inverted, so negative = head up.
            neck.targetPosition = new Vector3(-NeckRestPreload, 0f, 0f);
            // Primary axis = up, so angular X is the head's TWIST (yaw relative to the body) and
            // Y/Z are its TILT. Separate drives: twist is soft (pulls turn the head easily without
            // dragging the body round), tilt keeps its strength (carries the rope, leans into pulls).
            neck.axis = Vector3.up;
            neck.secondaryAxis = Vector3.forward;
            neck.angularXMotion = neck.angularYMotion = neck.angularZMotion = ConfigurableJointMotion.Limited;
            neck.lowAngularXLimit = new SoftJointLimit { limit = -NeckTwistLimit };
            neck.highAngularXLimit = new SoftJointLimit { limit = NeckTwistLimit };
            neck.angularYLimit = new SoftJointLimit { limit = 40f };
            neck.angularZLimit = new SoftJointLimit { limit = 40f };
            neck.rotationDriveMode = RotationDriveMode.XYAndZ;
            neck.angularXDrive = new JointDrive { positionSpring = NeckTwistSpring, positionDamper = NeckTwistDamper, maximumForce = float.MaxValue };
            // Tilt: carries the rope (~5° rest tilt); towing leans the head ~20° toward the pull.
            neck.angularYZDrive = new JointDrive { positionSpring = NeckTiltSpring, positionDamper = NeckTiltDamper, maximumForce = float.MaxValue };
            neck.enableCollision = false;
            neck.enablePreprocessing = false;

            // Logic: the hub + one component per feature (see README, "Character").
            var c = root.AddComponent<BalloonCharacter>();
            c.body = body;
            c.head = head;
            c.bodyCollider = cap;
            c.neck = neck;
            root.AddComponent<BalloonGroundSensor>().airborneMaterial = PhysMat("Balloon_Airborne", 0f, 0f, 0f, PhysicsMaterialCombine.Minimum);
            root.AddComponent<BalloonGravity>();
            root.AddComponent<BalloonJump>();
            root.AddComponent<BalloonObstacles>();
            root.AddComponent<BalloonLocomotion>();
            root.AddComponent<BalloonFacing>();
            root.AddComponent<BalloonBrace>();
            root.AddComponent<BalloonInflation>();
            root.AddComponent<LocalBalloonInput>().playerIndex = playerIndex;

            // Landing marker: ring + arrow on the ground below, arrow = body facing.
            var markerGo = new GameObject("GroundMarker");
            markerGo.transform.SetParent(root.transform, false);
            markerGo.AddComponent<MeshFilter>().sharedMesh = GroundMarkerMesh();
            var mr = markerGo.AddComponent<MeshRenderer>();
            mr.sharedMaterial = markerMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            markerGo.AddComponent<GroundMarker>().character = c;

            if (hasModel) AttachModel(root, c, modelPath, skin);
            AddGrab(root, c);
            AddFootDust(root, c);
            CombatPrefabBuilder.AddCombat(root, WeaponKind.Tool | (playerIndex == 0 ? WeaponKind.Combat : WeaponKind.Magic));
            return c;
        }

        /// <summary>
        /// Cartoon foot dust: a particle system on the character root (it never emits by itself;
        /// BalloonFootDust tells it where). Chunky little balls that pop up and shrink away, drawn as
        /// sphere meshes so they match the balloon art. Safe to call again on an existing prefab.
        /// </summary>
        public static BalloonFootDust AddFootDust(GameObject root, BalloonCharacter c)
        {
            var old = root.transform.Find("FootDust");
            if (old) Object.DestroyImmediate(old.gameObject);
            var go = new GameObject("FootDust");
            go.transform.SetParent(root.transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.loop = false;
            main.playOnAwake = false;
            main.duration = 1f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.32f, 0.5f);
            // Puff diameter in metres (the built-in sphere is not 1 m across: sizes are divided by its real width).
            // Big on purpose: the landing ring is a cloud round the feet. Puffs a third this size read as
            // "too subtle" (user); this size was "cute".
            var sphere = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
            float perMetre = 1f / Mathf.Max(0.01f, sphere.bounds.size.x);
            main.startSize = new ParticleSystem.MinMaxCurve(0.32f * perMetre, 0.6f * perMetre);
            main.startSpeed = 0f; // BalloonFootDust gives each puff its velocity
            main.startColor = Color.white;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = 0f;
            main.maxParticles = 80;

            var emission = ps.emission; emission.enabled = false;
            var shape = ps.shape; shape.enabled = false;

            // Puffs lose their speed quickly: they pop out, then hang and shrink.
            var limit = ps.limitVelocityOverLifetime;
            limit.enabled = true;
            limit.drag = 4f;
            limit.multiplyDragByParticleSize = false;
            limit.multiplyDragByParticleVelocity = false;

            // Pop up fast, shrink to nothing.
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.35f), new Keyframe(0.22f, 1f), new Keyframe(1f, 0f)));

            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Mesh;
            r.mesh = sphere;
            r.alignment = ParticleSystemRenderSpace.World;
            // Matte warm white that glows a little, so puffs stay bright on their shaded side (plain Lit read as grey).
            var dustColor = new Color(1f, 0.98f, 0.93f);
            var dustMat = Mat("FX_Dust", dustColor, 0.05f);
            dustMat.SetColor("_BaseColor", dustColor);
            dustMat.EnableKeyword("_EMISSION");
            dustMat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            dustMat.SetColor("_EmissionColor", dustColor * 0.5f);
            EditorUtility.SetDirty(dustMat);
            r.sharedMaterial = dustMat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;

            var fx = root.GetComponent<BalloonFootDust>();
            if (!fx) fx = root.AddComponent<BalloonFootDust>();
            fx.character = c;
            fx.dust = ps;
            return fx;
        }

        /// <summary>Flat ring (radius ~0.5) with an arrow in front (+Z), facing up. Saved as an asset.</summary>
        static Mesh GroundMarkerMesh()
        {
            Directory.CreateDirectory(MeshDir);
            string path = MeshDir + "/GroundMarker.asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            bool isNew = !mesh;
            if (isNew) mesh = new Mesh { name = "GroundMarker" };
            mesh.Clear();

            const int seg = 48;
            const float inner = 0.4f, outer = 0.5f;
            var verts = new System.Collections.Generic.List<Vector3>();
            var tris = new System.Collections.Generic.List<int>();
            void Tri(int a, int b, int c2)
            {
                // Keep every face pointing up (front face = clockwise seen from above).
                Vector3 n = Vector3.Cross(verts[b] - verts[a], verts[c2] - verts[a]);
                if (n.y >= 0f) { tris.Add(a); tris.Add(b); tris.Add(c2); }
                else { tris.Add(a); tris.Add(c2); tris.Add(b); }
            }
            for (int i = 0; i < seg; i++)
            {
                float a = i * Mathf.PI * 2f / seg;
                var d = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                verts.Add(d * inner);
                verts.Add(d * outer);
            }
            for (int i = 0; i < seg; i++)
            {
                int i0 = i * 2, o0 = i * 2 + 1, i1 = ((i + 1) % seg) * 2, o1 = i1 + 1;
                Tri(i0, o0, o1);
                Tri(i0, o1, i1);
            }
            // Arrow in front of the ring.
            int b0 = verts.Count;
            verts.Add(new Vector3(-0.17f, 0f, outer + 0.04f));
            verts.Add(new Vector3(0.17f, 0f, outer + 0.04f));
            verts.Add(new Vector3(0f, 0f, outer + 0.34f));
            Tri(b0, b0 + 1, b0 + 2);

            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            var normals = new Vector3[verts.Count];
            for (int i = 0; i < normals.Length; i++) normals[i] = Vector3.up;
            mesh.normals = normals;
            mesh.RecalculateBounds();

            if (isNew) AssetDatabase.CreateAsset(mesh, path);
            else EditorUtility.SetDirty(mesh);
            return mesh;
        }

        static void SetupRigidbody(Rigidbody rb)
        {
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            rb.solverIterations = 12;
            rb.solverVelocityIterations = 4;
            rb.maxAngularVelocity = 20f;
        }

        internal static void Visual(PrimitiveType type, Transform parent, Vector3 localPos, Quaternion localRot, Vector3 scale, Material mat, string name)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.SetLocalPositionAndRotation(localPos, localRot);
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
        }

        // ------------------------------------------------------------------ level pieces

        static GameObject BuildBlock(string name, Material mat, PhysicsMaterial phys)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            if (phys) go.GetComponent<Collider>().sharedMaterial = phys;
            go.isStatic = true;
            return go;
        }

        static GameObject BuildPushBox(string name, float mass, Color color)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.GetComponent<Renderer>().sharedMaterial = Mat("Level_Box", color, 0.2f);
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = mass;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            return go;
        }

        static GameObject BuildSeesaw()
        {
            var root = new GameObject("Seesaw");

            var pivot = GameObject.CreatePrimitive(PrimitiveType.Cube);
            pivot.name = "Pivot";
            pivot.transform.SetParent(root.transform, false);
            pivot.transform.localPosition = new Vector3(0f, 0.35f, 0f);
            pivot.transform.localScale = new Vector3(0.3f, 0.7f, 1.2f);
            pivot.GetComponent<Renderer>().sharedMaterial = Mat("Level_Wall", new Color(0.55f, 0.6f, 0.72f), 0.1f);
            pivot.isStatic = true;

            var plank = GameObject.CreatePrimitive(PrimitiveType.Cube);
            plank.name = "Plank";
            plank.transform.SetParent(root.transform, false);
            plank.transform.localPosition = new Vector3(0f, 0.85f, 0f);
            plank.transform.localScale = new Vector3(6f, 0.25f, 1.6f);
            plank.GetComponent<Renderer>().sharedMaterial = Mat("Level_Box", new Color(0.9f, 0.75f, 0.45f), 0.2f);
            var rb = plank.AddComponent<Rigidbody>();
            rb.mass = 3f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            var hinge = plank.AddComponent<HingeJoint>();
            hinge.anchor = Vector3.zero;
            hinge.axis = Vector3.forward;
            hinge.useLimits = true;
            hinge.limits = new JointLimits { min = -22f, max = 22f };
            return root;
        }

        /// <summary>Unit pole: 1 m wide, 2 m tall, pivot at the base. Scale it per placement.</summary>
        static GameObject BuildPole()
        {
            var root = new GameObject("Pole") { isStatic = true };
            var cyl = GameObject.CreatePrimitive(PrimitiveType.Cylinder); // has a CapsuleCollider
            cyl.name = "Shaft";
            cyl.transform.SetParent(root.transform, false);
            cyl.transform.localPosition = new Vector3(0f, 1f, 0f);
            cyl.GetComponent<Renderer>().sharedMaterial = Mat("Level_Pole", new Color(0.85f, 0.45f, 0.55f), 0.3f);
            cyl.GetComponent<Collider>().sharedMaterial = PhysMat("Pole", 0.5f, 0.4f, 0f, PhysicsMaterialCombine.Average);
            cyl.isStatic = true;
            return root;
        }

        // ------------------------------------------------------------------ grab

        /// <summary>
        /// Grab parts on a character (see BalloonGrab): a kinematic anchor that owns the joint used for static
        /// grab points, and a second joint on the body for loose objects. Both are completely free until a grab.
        /// </summary>
        public static void AddGrab(GameObject root, BalloonCharacter c)
        {
            if (root.GetComponent<BalloonGrab>()) return;
            var shoulder = new Vector3(0f, 0.25f, 0f);

            var anchorGo = new GameObject("GrabAnchor");
            anchorGo.transform.SetParent(root.transform, false);
            anchorGo.transform.position = c.body.transform.TransformPoint(shoulder);
            var arb = anchorGo.AddComponent<Rigidbody>();
            arb.isKinematic = true;
            arb.useGravity = false;
            var sj = anchorGo.AddComponent<ConfigurableJoint>();
            sj.connectedBody = c.body;
            sj.autoConfigureConnectedAnchor = false;
            sj.anchor = Vector3.zero;
            sj.connectedAnchor = shoulder;
            sj.axis = Vector3.right;          // laid along a pole when one is grabbed
            sj.secondaryAxis = Vector3.up;
            sj.enablePreprocessing = false;

            var oj = c.body.gameObject.AddComponent<ConfigurableJoint>();
            oj.autoConfigureConnectedAnchor = false;
            oj.anchor = shoulder;
            oj.enableCollision = true;         // the body still bumps the box it is holding
            oj.enablePreprocessing = false;

            var g = root.AddComponent<BalloonGrab>();
            g.anchor = arb;
            g.staticJoint = sj;
            g.objectJoint = oj;
            g.shoulderLocal = shoulder;
        }

        /// <summary>Adds the grab parts to the existing character prefabs without rebuilding them.</summary>
        public static void AddGrabToCharacterPrefabs()
        {
            foreach (var path in new[] { BalloonP1, BalloonP2 })
            {
                var root = PrefabUtility.LoadPrefabContents(path);
                AddGrab(root, root.GetComponent<BalloonCharacter>());
                PrefabUtility.SaveAsPrefabAsset(root, path);
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        static Material GrabMat() => Mat("Level_Grab", new Color(1f, 0.82f, 0.15f), 0.6f);
        static Material GrabAccent() => Mat("Level_GrabAccent", new Color(0.95f, 0.3f, 0.25f), 0.6f);

        /// <summary>Rebuilds only the grab props (their look changes often). Scene instances must be re-placed.</summary>
        public static void RebuildGrabPrefabs()
        {
            Build(GrabHandle, true, BuildGrabHandle);
            Build(GrabPole, true, BuildGrabPole);
            Build(GrabBox, true, BuildGrabBox);
            Build(GrabCrate, true, BuildGrabCrate);
            AssetDatabase.SaveAssets();
        }

        // The props below are PLACEHOLDER shapes built from primitives: big and chunky on purpose (stylised, not
        // real-world scale). Swap the "Visual" children for real art; the GrabPoint (with its localRadius) is all
        // the gameplay needs.

        /// <summary>Chunky bar with ball ends, 0.9 m long along X. No collider: only hands touch it.</summary>
        static GameObject BuildGrabHandle()
        {
            var root = new GameObject("GrabHandle");
            Visual(PrimitiveType.Cylinder, root.transform, Vector3.zero, Quaternion.Euler(0f, 0f, 90f), new Vector3(0.16f, 0.45f, 0.16f), GrabMat(), "Bar");
            foreach (float x in new[] { -0.45f, 0.45f })
                Visual(PrimitiveType.Sphere, root.transform, new Vector3(x, 0f, 0f), Quaternion.identity, Vector3.one * 0.32f, GrabAccent(), "Ball");
            var gp = root.AddComponent<GrabPoint>();
            gp.kind = GrabKind.Handle;
            gp.localRadius = 0.08f;
            return root;
        }

        /// <summary>Unit striped pole (1 m wide, 2 m tall, pivot at the base; scale per placement) you can grab anywhere along.</summary>
        static GameObject BuildGrabPole()
        {
            var root = BuildPole();
            root.name = "GrabPole";
            root.isStatic = false;
            var mat = Mat("Level_GrabPole", Color.white, 0.6f);
            var stripes = HoseStripeTexture();
            if (mat.GetTexture("_BaseMap") != stripes)
            {
                mat.SetTexture("_BaseMap", stripes);
                mat.SetTextureScale("_BaseMap", new Vector2(1f, 6f));
                mat.SetColor("_BaseColor", new Color(1f, 0.9f, 0.55f));
                EditorUtility.SetDirty(mat);
            }
            root.GetComponentInChildren<Renderer>().sharedMaterial = mat;
            // Slippery: the head is 1 m wide and the arms 0.6 m, so a balloon holding the pole has its head against
            // it. With normal friction the head rubbed its way round (a lap took 4x longer); letting the head pass
            // through instead let the hose drag it 25 cm into the pole.
            root.GetComponentInChildren<Collider>().sharedMaterial = PhysMat("GrabPole", 0f, 0f, 0f, PhysicsMaterialCombine.Minimum);
            var grab = new GameObject("Grab");
            grab.transform.SetParent(root.transform, false);
            grab.transform.localPosition = new Vector3(0f, 1f, 0f);
            var gp = grab.AddComponent<GrabPoint>();
            gp.kind = GrabKind.Pole;
            gp.localLength = 2f;
            gp.localRadius = 0.5f;
            gp.solidParts = root.GetComponentsInChildren<Collider>();
            return root;
        }

        /// <summary>Big light crate (1.4 m): recessed panels inside a chunky frame, a U-handle on every side.</summary>
        static GameObject BuildGrabBox()
        {
            var size = Vector3.one * 1.4f;
            var root = CrateBody("GrabBox", size, 3f, 0.18f,
                Mat("Level_CrateWood", new Color(0.95f, 0.7f, 0.35f), 0.3f), Mat("Level_CrateFrame", new Color(0.6f, 0.36f, 0.16f), 0.3f));
            var rb = root.GetComponent<Rigidbody>();
            foreach (var d in new[] { Vector3.right, Vector3.left, Vector3.forward, Vector3.back })
                UHandle(root.transform, Vector3.Scale(d, size * 0.5f) + Vector3.up * 0.05f, d, rb);
            return root;
        }

        /// <summary>
        /// Big heavy crate (2.4 m long) with metal bands and two handles on each long side, for two.
        /// One balloon delivers ~62 N of pull (its own feet rub off the rest), two ~124 N. 20 kg at 0.45 static
        /// friction needs 88 N to start (one can't, two can), 0.3 sliding = 59 N to keep going.
        /// </summary>
        static GameObject BuildGrabCrate()
        {
            var size = new Vector3(2.4f, 1.4f, 1.4f);
            var metal = Mat("Level_CrateMetal", new Color(0.4f, 0.47f, 0.58f), 0.7f);
            var root = CrateBody("GrabCrate_Heavy", size, 20f, 0.2f, Mat("Level_CrateDark", new Color(0.36f, 0.3f, 0.42f), 0.3f), metal);
            root.GetComponent<Collider>().sharedMaterial = PhysMat("Crate", 0.45f, 0.3f, 0f, PhysicsMaterialCombine.Minimum);
            foreach (float x in new[] { -0.55f, 0.55f })
                Visual(PrimitiveType.Cube, root.transform, new Vector3(x, 0f, 0f), Quaternion.identity, new Vector3(0.22f, size.y + 0.04f, size.z + 0.04f), metal, "Band");
            // Handles in PAIRS on the long sides, not one on each end: on opposite ends the two balloons would be
            // ~4.1 m apart and facing each other, further than the 3.84 m hose reaches. Side by side it trails slack.
            var rb = root.GetComponent<Rigidbody>();
            foreach (var d in new[] { Vector3.forward, Vector3.back })
                foreach (float x in new[] { -0.65f, 0.65f })
                    UHandle(root.transform, new Vector3(x, 0.05f, d.z * size.z * 0.5f), d, rb);
            return root;
        }

        /// <summary>Loose box: one BoxCollider, inner panel block, twelve frame beams along its edges.</summary>
        static GameObject CrateBody(string name, Vector3 size, float mass, float beam, Material panel, Material frame)
        {
            var root = new GameObject(name);
            var rb = root.AddComponent<Rigidbody>();
            rb.mass = mass;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            root.AddComponent<BoxCollider>().size = size;
            Visual(PrimitiveType.Cube, root.transform, Vector3.zero, Quaternion.identity, size - Vector3.one * 0.1f, panel, "Visual");
            Vector3 h = size * 0.5f - Vector3.one * (beam * 0.5f);
            foreach (float a in new[] { -1f, 1f })
                foreach (float b in new[] { -1f, 1f })
                {
                    Visual(PrimitiveType.Cube, root.transform, new Vector3(0f, a * h.y, b * h.z), Quaternion.identity, new Vector3(size.x, beam, beam), frame, "Beam");
                    Visual(PrimitiveType.Cube, root.transform, new Vector3(a * h.x, 0f, b * h.z), Quaternion.identity, new Vector3(beam, size.y, beam), frame, "Beam");
                    Visual(PrimitiveType.Cube, root.transform, new Vector3(a * h.x, b * h.y, 0f), Quaternion.identity, new Vector3(beam, beam, size.z), frame, "Beam");
                }
            return root;
        }

        /// <summary>Chunky U-shaped handle sticking out of a face: the bar (0.6 m) is the grab point.</summary>
        static void UHandle(Transform parent, Vector3 facePoint, Vector3 outDir, Rigidbody rb)
        {
            const float stick = 0.24f;
            var grab = new GameObject("Grab");
            grab.transform.SetParent(parent, false);
            grab.transform.localPosition = facePoint + outDir * stick;
            grab.transform.localRotation = Quaternion.LookRotation(outDir, Vector3.up); // local Z = out, X = along the bar
            Visual(PrimitiveType.Cylinder, grab.transform, Vector3.zero, Quaternion.Euler(0f, 0f, 90f), new Vector3(0.14f, 0.3f, 0.14f), GrabMat(), "Bar");
            foreach (float x in new[] { -0.25f, 0.25f })
                Visual(PrimitiveType.Cylinder, grab.transform, new Vector3(x, 0f, -stick * 0.5f), Quaternion.Euler(90f, 0f, 0f), new Vector3(0.11f, stick * 0.5f, 0.11f), GrabAccent(), "Arm");
            var gp = grab.AddComponent<GrabPoint>();
            gp.kind = GrabKind.Handle;
            gp.localRadius = 0.07f;
            gp.body = rb;
        }

        static GameObject BuildSign()
        {
            var root = new GameObject("Sign");
            var text = new GameObject("Text");
            text.transform.SetParent(root.transform, false);
            text.transform.localPosition = new Vector3(0f, 0.02f, 0f);
            text.transform.localRotation = Quaternion.Euler(90f, 0f, 0f); // lying flat, readable from above
            var tm = text.AddComponent<TextMesh>();
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            tm.font = font;
            tm.fontSize = 64;
            tm.characterSize = 0.06f;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = new Color(0.15f, 0.15f, 0.2f);
            tm.text = "Sign";
            text.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            return root;
        }

        static GameObject BuildCamera()
        {
            var go = new GameObject("CoopCamera") { tag = "MainCamera" };
            var cam = go.AddComponent<Camera>();
            cam.fieldOfView = 45f;
            cam.farClipPlane = 300f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.62f, 0.78f, 0.95f);
            go.AddComponent<AudioListener>();
            go.AddComponent<CoopCameraRig>();
            return go;
        }

        // ------------------------------------------------------------------ assets

        public static Material Mat(string name, Color color, float smoothness)
        {
            string path = $"{MatDir}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat) return mat;

            Directory.CreateDirectory(MatDir);
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (!shader) shader = Shader.Find("Standard");
            mat = new Material(shader);
            mat.SetColor("_BaseColor", color);
            mat.color = color;
            mat.SetFloat("_Smoothness", smoothness);
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        public const string TexDir = Root + "/Textures";

        /// <summary>
        /// Light plastic-hose material: glossy Lit with a stripe-band texture (bands run around the
        /// hose; V goes along it). The texture is generated once into Assets/_Game/Textures.
        /// </summary>
        public static Material HoseMaterial()
        {
            string matPath = $"{MatDir}/Balloon_Hose.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat) return mat;

            var tex = HoseStripeTexture();
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (!shader) shader = Shader.Find("Standard");
            mat = new Material(shader);
            mat.SetTexture("_BaseMap", tex);
            mat.mainTexture = tex;
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_Smoothness", 0.7f); // shiny plastic
            mat.SetFloat("_Metallic", 0f);
            Directory.CreateDirectory(MatDir);
            AssetDatabase.CreateAsset(mat, matPath);
            return mat;
        }

        static Texture2D HoseStripeTexture()
        {
            string path = $"{TexDir}/HoseStripes.png";
            var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (existing) return existing;

            Directory.CreateDirectory(TexDir);
            // One stripe period: light cream body, narrower soft-orange band.
            var body = new Color(1f, 0.96f, 0.82f);
            var band = new Color(1f, 0.72f, 0.42f);
            var tex = new Texture2D(4, 32, TextureFormat.RGBA32, false);
            for (int y = 0; y < 32; y++)
                for (int x = 0; x < 4; x++)
                    tex.SetPixel(x, y, y >= 22 && y < 30 ? band : body);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            imp.wrapMode = TextureWrapMode.Repeat;
            imp.filterMode = FilterMode.Bilinear;
            imp.mipmapEnabled = true;
            imp.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>Unlit, shadowless colour (markers/UI-ish things that should read clearly).</summary>
        public static Material MatUnlit(string name, Color color)
        {
            string path = $"{MatDir}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat) return mat;

            Directory.CreateDirectory(MatDir);
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (!shader) shader = Shader.Find("Unlit/Color");
            mat = new Material(shader);
            mat.SetColor("_BaseColor", color);
            mat.color = color;
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        public static PhysicsMaterial PhysMat(string name, float staticF, float dynamicF, float bounce, PhysicsMaterialCombine frictionCombine)
        {
            string path = $"{MatDir}/{name}.physicMaterial";
            var pm = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(path);
            if (pm)
            {
                // Keep existing assets in sync with the values here (the builder is the source of truth).
                if (pm.staticFriction != staticF || pm.dynamicFriction != dynamicF || pm.bounciness != bounce || pm.frictionCombine != frictionCombine)
                {
                    pm.staticFriction = staticF; pm.dynamicFriction = dynamicF; pm.bounciness = bounce; pm.frictionCombine = frictionCombine;
                    EditorUtility.SetDirty(pm);
                }
                return pm;
            }

            Directory.CreateDirectory(MatDir);
            pm = new PhysicsMaterial(name)
            {
                staticFriction = staticF,
                dynamicFriction = dynamicF,
                bounciness = bounce,
                frictionCombine = frictionCombine,
                bounceCombine = PhysicsMaterialCombine.Maximum,
            };
            AssetDatabase.CreateAsset(pm, path);
            return pm;
        }
    }
}
