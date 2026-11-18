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

        public const string CoopCamera = SystemDir + "/CoopCamera.prefab";

        // Character proportions: short capsule body, big head.
        const float BodyRadius = 0.32f;
        const float BodyHeight = 1.1f;
        const float HeadRadius = 0.5f;
        const float NeckGap = 0.03f;

        // Neck twist (head yaw relative to body): soft so pulls turn the head, not the body.
        const float NeckTwistSpring = 8f;
        const float NeckTwistDamper = 1f;
        const float NeckTwistLimit = 70f;
        // Neck stretch (along the neck): the head can tuck into the body or the body can hang below
        // the head, up to this far either way, sprung back to rest.
        const float NeckStretchLimit = 0.15f;
        const float NeckStretchSpring = 300f;
        const float NeckStretchDamper = 12f;
        const float NeckRestPreload = 0.05f;

        // Rope: 24 x 0.16 m segments = 3.84 m. The chain itself is the connection.
        // Strength comes from the TGS solver, 100 Hz physics and these iteration counts
        // (tested: a dangling partner stretches the whole rope ~5 mm once settled).
        // Light, like an air tube (see BalloonTube.ropeGravityScale): a heavy rope halves the jump.
        const int RopeSegments = 24;
        const float RopeSegmentLength = 0.16f;
        const float RopeRadius = 0.05f;
        const float RopeSegmentMass = 0.03f;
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
            Build(CoopCamera, overwrite, BuildCamera);

            AssetDatabase.SaveAssets();
        }

        public static GameObject Load(string path) => AssetDatabase.LoadAssetAtPath<GameObject>(path);

        // ------------------------------------------------------------------ plumbing

        static void Build(string path, bool overwrite, System.Func<GameObject> make)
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
            var c = CreateCharacter("Balloon_P1", 0,
                Mat("Balloon_P1_Body", new Color(0.95f, 0.35f, 0.35f), 0.75f),
                Mat("Balloon_P1_Head", new Color(1f, 0.45f, 0.45f), 0.85f));
            return c.gameObject;
        }

        static GameObject BuildBalloonP2()
        {
            var bodyMat = Mat("Balloon_P2_Body", new Color(0.3f, 0.6f, 0.95f), 0.75f);
            var headMat = Mat("Balloon_P2_Head", new Color(0.4f, 0.7f, 1f), 0.85f);
            return Variant(BalloonP1, "Balloon_P2", go =>
            {
                go.GetComponent<LocalBalloonInput>().playerIndex = 1;
                foreach (var r in go.GetComponentsInChildren<Renderer>())
                {
                    if (r.name == "HeadVisual") r.sharedMaterial = headMat;
                    else if (r.name == "BodyVisual") r.sharedMaterial = bodyMat;
                    else if (r.name == "GroundMarker") r.sharedMaterial = MatUnlit("Marker_P2", new Color(0.35f, 0.65f, 1f));
                }
            });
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

        static BalloonCharacter CreateCharacter(string name, int playerIndex, Material bodyMat, Material headMat)
        {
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

            Visual(PrimitiveType.Capsule, bodyGo.transform, Vector3.zero, Quaternion.identity,
                new Vector3(BodyRadius * 2f, BodyHeight * 0.5f, BodyRadius * 2f), bodyMat, "BodyVisual");
            // Body facing: a small dark tab on the chest (turns with the body's yaw only).
            Visual(PrimitiveType.Cube, bodyGo.transform, new Vector3(0f, 0.15f, BodyRadius - 0.02f), Quaternion.identity,
                new Vector3(0.2f, 0.14f, 0.12f), Mat("Balloon_FacingBody", new Color(0.15f, 0.15f, 0.2f), 0.3f), "BodyFacing");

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

            Visual(PrimitiveType.Sphere, headGo.transform, Vector3.zero, Quaternion.identity, Vector3.one * (HeadRadius * 2f), headMat, "HeadVisual");
            // Head facing: a yellow nose (follows the head's own tilt and twist, separate from the body).
            Visual(PrimitiveType.Capsule, headGo.transform, new Vector3(0f, 0.02f, HeadRadius - 0.01f), Quaternion.Euler(90f, 0f, 0f),
                new Vector3(0.13f, 0.11f, 0.13f), Mat("Balloon_FacingHead", new Color(1f, 0.85f, 0.2f), 0.4f), "HeadFacing");

            // Neck: springy and limited. Pulls bend the head first, then drag the body.
            var neck = headGo.AddComponent<ConfigurableJoint>();
            neck.connectedBody = body;
            neck.autoConfigureConnectedAnchor = false;
            neck.anchor = new Vector3(0f, -HeadRadius, 0f);
            neck.connectedAnchor = new Vector3(0f, BodyHeight * 0.5f + NeckGap, 0f);
            // Linear X = along the neck (axis is up): limited and sprung, so landings tuck the head
            // in and a dangling body stretches the neck. Sideways stays locked.
            neck.xMotion = ConfigurableJointMotion.Limited;
            neck.yMotion = neck.zMotion = ConfigurableJointMotion.Locked;
            neck.linearLimit = new SoftJointLimit { limit = NeckStretchLimit, contactDistance = 0.01f };
            neck.xDrive = new JointDrive { positionSpring = NeckStretchSpring, positionDamper = NeckStretchDamper, maximumForce = float.MaxValue };
            // Pre-load so head + rope weight (~5 cm sag) rests at the design height. Joint target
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
            neck.angularYZDrive = new JointDrive { positionSpring = 80f, positionDamper = 5f, maximumForce = float.MaxValue };
            neck.enableCollision = false;
            neck.enablePreprocessing = false;

            // Logic
            var c = root.AddComponent<BalloonCharacter>();
            c.body = body;
            c.airborneMaterial = PhysMat("Balloon_Airborne", 0f, 0f, 0f, PhysicsMaterialCombine.Minimum);
            c.head = head;
            c.bodyCollider = cap;
            c.neck = neck;
            c.inflation = root.AddComponent<BalloonInflation>();
            root.AddComponent<LocalBalloonInput>().playerIndex = playerIndex;

            // Landing marker: ring + arrow on the ground below, arrow = body facing.
            var markerGo = new GameObject("GroundMarker");
            markerGo.transform.SetParent(root.transform, false);
            markerGo.AddComponent<MeshFilter>().sharedMesh = GroundMarkerMesh();
            var mr = markerGo.AddComponent<MeshRenderer>();
            mr.sharedMaterial = MatUnlit("Marker_P1", new Color(1f, 0.35f, 0.35f));
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            markerGo.AddComponent<GroundMarker>().character = c;
            return c;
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

        static void Visual(PrimitiveType type, Transform parent, Vector3 localPos, Quaternion localRot, Vector3 scale, Material mat, string name)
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
            if (pm) return pm;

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
