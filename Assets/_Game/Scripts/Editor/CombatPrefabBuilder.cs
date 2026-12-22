using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using P = MakeMeFloat.EditorTools.BalloonPrefabBuilder;

namespace MakeMeFloat.EditorTools
{
    /// <summary>
    /// Weapons, practice dummy and cannon, and the combat parts on the characters. Shapes are chunky
    /// PLACEHOLDERS from primitives: swap the children for real art, keep the grip at the origin,
    /// Y along the weapon and Z on the side that hits / blocks.
    /// </summary>
    public static class CombatPrefabBuilder
    {
        public const string Dir = P.Root + "/Prefabs/Combat";
        public const string Pickaxe = Dir + "/Weapon_Pickaxe.prefab";
        public const string Hammer = Dir + "/Weapon_Hammer.prefab";
        public const string Sword = Dir + "/Weapon_Sword.prefab";
        public const string Shield = Dir + "/Weapon_Shield.prefab";
        public const string Wand = Dir + "/Weapon_Wand.prefab";
        public const string Staff = Dir + "/Weapon_Staff.prefab";
        public const string Dummy = Dir + "/PracticeDummy.prefab";
        public const string Cannon = Dir + "/PracticeCannon.prefab";

        static Material Wood => P.Mat("Combat_Wood", new Color(0.62f, 0.38f, 0.18f), 0.3f);
        static Material Metal => P.Mat("Combat_Metal", new Color(0.72f, 0.78f, 0.86f), 0.75f);
        static Material Dark => P.Mat("Combat_Dark", new Color(0.24f, 0.24f, 0.32f), 0.5f);
        static Material Gold => P.Mat("Combat_Gold", new Color(1f, 0.78f, 0.2f), 0.7f);
        static Material Red => P.Mat("Combat_Red", new Color(0.9f, 0.27f, 0.25f), 0.5f);
        static Material Purple => P.Mat("Combat_Purple", new Color(0.5f, 0.32f, 0.8f), 0.4f);
        static Material Cloth => P.Mat("Combat_Cloth", new Color(0.93f, 0.82f, 0.6f), 0.1f);
        static Material Fire => P.MatUnlit("Combat_Fire", new Color(1f, 0.5f, 0.12f));
        static Material FireCore => P.MatUnlit("Combat_FireCore", new Color(1f, 0.9f, 0.4f));
        static Material MagicGlow => P.MatUnlit("Combat_MagicGlow", new Color(0.45f, 0.9f, 1f));

        public static void Ensure(bool overwrite = false)
        {
            System.IO.Directory.CreateDirectory(Dir);
            P.Build(Pickaxe, overwrite, BuildPickaxe);
            P.Build(Hammer, overwrite, BuildHammer);
            P.Build(Sword, overwrite, BuildSword);
            P.Build(Shield, overwrite, BuildShield);
            P.Build(Wand, overwrite, BuildWand);
            P.Build(Staff, overwrite, BuildStaff);
            P.Build(Dummy, overwrite, BuildDummy);
            P.Build(Cannon, overwrite, BuildCannon);
            AssetDatabase.SaveAssets();
        }

        // ------------------------------------------------------------------ characters

        /// <summary>Combat parts on a character. Safe to call again.</summary>
        public static void AddCombat(GameObject root, WeaponKind canUse)
        {
            var w = root.GetComponent<BalloonWielder>();
            if (!w) w = root.AddComponent<BalloonWielder>();
            w.canUse = canUse;
            if (!root.GetComponent<BalloonHitReaction>()) root.AddComponent<BalloonHitReaction>();
            if (!root.GetComponent<BalloonActionPose>()) root.AddComponent<BalloonActionPose>();
        }

        /// <summary>Adds the combat parts to the existing character prefabs without rebuilding them.</summary>
        public static void AddCombatToCharacterPrefabs()
        {
            foreach (var (path, use) in new[] { (P.BalloonP1, WeaponKind.Tool | WeaponKind.Combat), (P.BalloonP2, WeaponKind.Tool | WeaponKind.Magic) })
            {
                var root = PrefabUtility.LoadPrefabContents(path);
                AddCombat(root, use);
                PrefabUtility.SaveAsPrefabAsset(root, path);
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        // ------------------------------------------------------------------ how weapons move

        /// <summary>Swings and body motion of every weapon. Overwrites only those on the existing prefabs.</summary>
        [MenuItem("Make Me Float/Reset Weapon Motion (overwrite)", priority = 24)]
        public static void ResetMotion()
        {
            foreach (var path in new[] { Pickaxe, Hammer, Sword, Shield, Wand, Staff })
            {
                var root = PrefabUtility.LoadPrefabContents(path);
                SetMotion(root.GetComponent<WeaponAction>());
                PrefabUtility.SaveAsPrefabAsset(root, path);
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        static BodyOffset Body(float up, float forward, float lean, float twist, float tip, float stance) =>
            new BodyOffset(new Vector3(0f, up, forward), new Vector3(lean, twist, tip), stance);

        /// <summary>Right to left, the body unwinds with it.</summary>
        static MeleeAction.Swing SweepLeft() => new MeleeAction.Swing
        {
            arcAxis = Vector3.up, arc = new Vector2(75f, -50f), roll = -90f, pivot = new Vector3(0.1f, -0.12f, 0.1f),
            windUp = 0.1f, strike = 0.12f, recover = 0.25f,
            windUpBody = Body(0f, -0.06f, -6f, 38f, 0f, 0.15f), strikeBody = Body(0f, 0.15f, 12f, -40f, 0f, 0.32f),
        };

        /// <summary>And back, left to right.</summary>
        static MeleeAction.Swing SweepRight() => new MeleeAction.Swing
        {
            arcAxis = Vector3.up, arc = new Vector2(-60f, 80f), roll = 90f, pivot = new Vector3(0.15f, -0.1f, 0.12f),
            windUp = 0.1f, strike = 0.12f, recover = 0.25f,
            windUpBody = Body(0f, -0.04f, 0f, -42f, 0f, 0.15f), strikeBody = Body(0f, 0.15f, 10f, 38f, 0f, 0.3f),
        };

        /// <summary>Over the right shoulder and down. The body tips left, out of the weapon's way.</summary>
        static MeleeAction.Swing Chop() => new MeleeAction.Swing
        {
            arcAxis = Vector3.right, arc = new Vector2(-105f, 0f), pivot = new Vector3(0.45f, 0f, 0.05f),
            windUp = 0.12f, strike = 0.12f, recover = 0.26f,
            windUpBody = Body(0.02f, -0.07f, -12f, 22f, 8f, 0.15f), strikeBody = Body(0f, 0.14f, 20f, -16f, 0f, 0.3f),
        };

        /// <summary>The finisher: rear up off the floor, then everything comes down with it.</summary>
        static MeleeAction.Swing Slam() => new MeleeAction.Swing
        {
            arcAxis = Vector3.right, arc = new Vector2(-120f, -14f), pivot = new Vector3(0.45f, 0.05f, 0.08f),
            windUp = 0.24f, strike = 0.12f, recover = 0.4f, power = 1.6f,
            windUpBody = Body(0.12f, -0.12f, -22f, 28f, 10f, 0.1f), strikeBody = Body(-0.03f, 0.22f, 32f, -22f, 0f, 0.42f),
        };

        static void SetMotion(WeaponAction action)
        {
            if (action is MeleeAction any) any.hitJolt = Body(0f, -6f, -900f, 0f, 0f, 0f);
            switch (action)
            {
                case MeleeAction m when m.name.StartsWith("Weapon_Hammer"):
                    // Heavy: everything takes longer and goes further.
                    m.swings = new[] { SweepLeft(), SweepRight(), Slam() };
                    foreach (var s in m.swings) { s.windUp *= 1.4f; s.recover *= 1.25f; s.windUpBody *= 1.15f; s.strikeBody *= 1.1f; }
                    m.hitStop = 0.08f;
                    m.comboWindow = 0.5f;
                    break;
                case MeleeAction m when m.name.StartsWith("Weapon_Pickaxe"):
                    m.swings = new[] { Chop(), SweepLeft(), Slam() };
                    break;
                case MeleeAction m:
                    m.swings = new[] { SweepLeft(), SweepRight(), Slam() };
                    m.hitStop = 0.05f;
                    m.damage = 1f; // a dummy lasts until the finisher
                    break;
                case FireballAction f:
                    f.castJolt = Body(0f, -9f, -1100f, 0f, 0f, 0f); // recoil
                    break;
                case ShieldAction s:
                    s.blockJolt = Body(0f, -14f, -1500f, 0f, 0f, 0f);
                    break;
                case BubbleAction b:
                    // Reach up, then plant it.
                    b.windUpBody = Body(0.1f, -0.03f, -16f, 0f, 0f, 0f);
                    b.castBody = Body(-0.05f, 0.05f, 14f, 0f, 0f, 0.34f);
                    b.castJolt = default;
                    break;
            }
            EditorUtility.SetDirty(action);
        }

        // ------------------------------------------------------------------ weapons

        static T NewWeapon<T>(string name, WeaponKind kind, float mass, Vector3 colliderCentre, Vector3 colliderSize) where T : WeaponAction
        {
            var root = new GameObject(name);
            var rb = root.AddComponent<Rigidbody>();
            rb.mass = mass;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            var box = root.AddComponent<BoxCollider>();
            box.center = colliderCentre;
            box.size = colliderSize;
            root.AddComponent<Weapon>().kind = kind;
            return root.AddComponent<T>();
        }

        static void Part(Component root, PrimitiveType type, Vector3 pos, Vector3 euler, Vector3 scale, Material mat, string name) =>
            P.Visual(type, root.transform, pos, Quaternion.Euler(euler), scale, mat, name);

        static GameObject BuildPickaxe()
        {
            var a = NewWeapon<MeleeAction>("Weapon_Pickaxe", WeaponKind.Tool, 0.6f, new Vector3(0f, 0.28f, 0f), new Vector3(0.16f, 1.15f, 0.5f));
            Part(a, PrimitiveType.Cylinder, new Vector3(0f, 0.25f, 0f), Vector3.zero, new Vector3(0.1f, 0.55f, 0.1f), Wood, "Shaft");
            Part(a, PrimitiveType.Cube, new Vector3(0f, 0.74f, 0f), Vector3.zero, new Vector3(0.18f, 0.2f, 0.24f), Dark, "Socket");
            foreach (float z in new[] { -1f, 1f })
            {
                Part(a, PrimitiveType.Cube, new Vector3(0f, 0.72f, z * 0.22f), new Vector3(z * 14f, 0f, 0f), new Vector3(0.13f, 0.14f, 0.28f), Metal, "Arm");
                Part(a, PrimitiveType.Cube, new Vector3(0f, 0.65f, z * 0.41f), new Vector3(z * 28f, 0f, 0f), new Vector3(0.08f, 0.09f, 0.2f), Metal, "Tip");
            }
            a.damage = 1f; a.knockback = 4f;
            a.hitSpan = new Vector2(0.2f, 0.8f); a.hitRadius = 0.28f;
            SetMotion(a);
            return a.gameObject;
        }

        static GameObject BuildHammer()
        {
            var a = NewWeapon<MeleeAction>("Weapon_Hammer", WeaponKind.Tool, 0.9f, new Vector3(0f, 0.28f, 0f), new Vector3(0.34f, 1.2f, 0.5f));
            Part(a, PrimitiveType.Cylinder, new Vector3(0f, 0.22f, 0f), Vector3.zero, new Vector3(0.1f, 0.5f, 0.1f), Wood, "Shaft");
            Part(a, PrimitiveType.Cylinder, new Vector3(0f, 0.72f, 0f), new Vector3(90f, 0f, 0f), new Vector3(0.32f, 0.2f, 0.32f), Metal, "Head");
            foreach (float z in new[] { -0.22f, 0.22f })
                Part(a, PrimitiveType.Cylinder, new Vector3(0f, 0.72f, z), new Vector3(90f, 0f, 0f), new Vector3(0.38f, 0.05f, 0.38f), Red, "Face");
            // Slower than the pickaxe, sends things flying.
            a.damage = 1f; a.knockback = 8f;
            a.hitSpan = new Vector2(0.35f, 0.8f); a.hitRadius = 0.32f;
            SetMotion(a);
            return a.gameObject;
        }

        static GameObject BuildSword()
        {
            var a = NewWeapon<MeleeAction>("Weapon_Sword", WeaponKind.Combat, 0.6f, new Vector3(0f, 0.42f, 0f), new Vector3(0.1f, 1.2f, 0.42f));
            Part(a, PrimitiveType.Cylinder, Vector3.zero, Vector3.zero, new Vector3(0.09f, 0.14f, 0.09f), Red, "Grip");
            Part(a, PrimitiveType.Sphere, new Vector3(0f, -0.17f, 0f), Vector3.zero, Vector3.one * 0.14f, Gold, "Pommel");
            Part(a, PrimitiveType.Cube, new Vector3(0f, 0.16f, 0f), Vector3.zero, new Vector3(0.12f, 0.1f, 0.44f), Gold, "Guard");
            Part(a, PrimitiveType.Cube, new Vector3(0f, 0.55f, 0f), Vector3.zero, new Vector3(0.06f, 0.7f, 0.2f), Metal, "Blade");
            Part(a, PrimitiveType.Cube, new Vector3(0f, 0.9f, 0f), new Vector3(45f, 0f, 0f), new Vector3(0.059f, 0.141f, 0.141f), Metal, "Point");
            a.damage = 1f; a.knockback = 5f;
            a.hitSpan = new Vector2(0.15f, 1f); a.hitRadius = 0.28f;
            SetMotion(a);
            return a.gameObject;
        }

        static GameObject BuildShield()
        {
            var a = NewWeapon<ShieldAction>("Weapon_Shield", WeaponKind.Combat, 0.9f, new Vector3(0f, 0f, 0.1f), new Vector3(0.95f, 0.95f, 0.16f));
            Part(a, PrimitiveType.Cylinder, new Vector3(0f, 0f, 0.1f), new Vector3(90f, 0f, 0f), new Vector3(1.04f, 0.04f, 1.04f), Metal, "Rim");
            Part(a, PrimitiveType.Cylinder, new Vector3(0f, 0f, 0.13f), new Vector3(90f, 0f, 0f), new Vector3(0.86f, 0.035f, 0.86f), Red, "Face");
            Part(a, PrimitiveType.Sphere, new Vector3(0f, 0f, 0.15f), Vector3.zero, new Vector3(0.32f, 0.32f, 0.2f), Gold, "Boss");
            Part(a, PrimitiveType.Cylinder, Vector3.zero, Vector3.zero, new Vector3(0.07f, 0.16f, 0.07f), Wood, "Grip");
            var face = new GameObject("Block");
            face.transform.SetParent(a.transform, false);
            face.transform.localPosition = new Vector3(0f, 0f, 0.15f);
            var b = face.AddComponent<HitBlocker>();
            b.shape = HitBlocker.Shape.Face;
            b.radius = 0.6f;
            b.enabled = false;
            a.blocker = b;
            SetMotion(a);
            var w = a.GetComponent<Weapon>();
            w.carryHand = new Vector3(0.48f, -0.12f, 0.12f);
            w.carryEuler = new Vector3(0f, 80f, 0f); // at the side, face out
            return a.gameObject;
        }

        static GameObject BuildWand()
        {
            var a = NewWeapon<FireballAction>("Weapon_Wand", WeaponKind.Magic, 0.4f, new Vector3(0f, 0.22f, 0f), new Vector3(0.24f, 0.8f, 0.24f));
            Part(a, PrimitiveType.Cylinder, new Vector3(0f, 0.15f, 0f), Vector3.zero, new Vector3(0.08f, 0.3f, 0.08f), Purple, "Stick");
            Part(a, PrimitiveType.Sphere, new Vector3(0f, -0.16f, 0f), Vector3.zero, Vector3.one * 0.13f, Gold, "Pommel");
            Part(a, PrimitiveType.Sphere, new Vector3(0f, 0.5f, 0f), Vector3.zero, Vector3.one * 0.24f, FireCore, "Gem");
            Part(a, PrimitiveType.Cylinder, new Vector3(0f, 0.4f, 0f), Vector3.zero, new Vector3(0.18f, 0.03f, 0.18f), Gold, "Collar");
            a.balls = new Projectile[4];
            for (int i = 0; i < a.balls.Length; i++) a.balls[i] = Ball(a.transform, "Fireball", 0.28f, Fire, FireCore, 1f, 6f);
            SetMotion(a);
            return a.gameObject;
        }

        static GameObject BuildStaff()
        {
            var a = NewWeapon<BubbleAction>("Weapon_Staff", WeaponKind.Magic, 0.6f, new Vector3(0f, 0.3f, 0f), new Vector3(0.34f, 1.55f, 0.34f));
            Part(a, PrimitiveType.Cylinder, new Vector3(0f, 0.15f, 0f), Vector3.zero, new Vector3(0.1f, 0.62f, 0.1f), Wood, "Shaft");
            Part(a, PrimitiveType.Cylinder, new Vector3(0f, 0.74f, 0f), Vector3.zero, new Vector3(0.24f, 0.05f, 0.24f), Gold, "Collar");
            Part(a, PrimitiveType.Sphere, new Vector3(0f, 0.93f, 0f), Vector3.zero, Vector3.one * 0.34f, MagicGlow, "Orb");
            var bubble = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            bubble.name = "Bubble";
            Object.DestroyImmediate(bubble.GetComponent<Collider>());
            bubble.transform.SetParent(a.transform, false);
            var r = bubble.GetComponent<Renderer>();
            r.sharedMaterial = BubbleMaterial();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            var b = bubble.AddComponent<HitBlocker>();
            b.shape = HitBlocker.Shape.Bubble;
            bubble.SetActive(false);
            a.bubble = b;
            a.cooldown = 4.5f; // counted from the cast: up 3 s, then 1.5 s without
            a.castEuler = new Vector3(20f, 0f, 0f);
            a.castHand = new Vector3(0.45f, 0.05f, 0.35f);
            SetMotion(a);
            return a.gameObject;
        }

        static Material BubbleMaterial()
        {
            var m = P.Mat("Combat_Bubble", new Color(0.45f, 0.9f, 1f, 0.25f), 0.95f);
            m.SetFloat("_Surface", 1f); // transparent
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            EditorUtility.SetDirty(m);
            return m;
        }

        static Projectile Ball(Transform parent, string name, float radius, Material outer, Material core, float damage, float knockback)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            P.Visual(PrimitiveType.Sphere, go.transform, Vector3.zero, Quaternion.identity, Vector3.one * (radius * 2f), outer, "Ball");
            if (core) P.Visual(PrimitiveType.Sphere, go.transform, Vector3.up * (radius * 0.45f), Quaternion.identity, Vector3.one * (radius * 1.4f), core, "Core");
            var p = go.AddComponent<Projectile>();
            p.radius = radius;
            p.damage = damage;
            p.knockback = knockback;
            go.SetActive(false);
            return p;
        }

        // ------------------------------------------------------------------ things to fight

        static GameObject BuildDummy()
        {
            var root = new GameObject("PracticeDummy");
            var cap = root.AddComponent<CapsuleCollider>();
            cap.center = new Vector3(0f, 0.9f, 0f); cap.height = 1.8f; cap.radius = 0.38f;
            var v = new GameObject("Visual").transform;
            v.SetParent(root.transform, false);
            P.Visual(PrimitiveType.Cylinder, v, new Vector3(0f, 0.25f, 0f), Quaternion.identity, new Vector3(0.16f, 0.25f, 0.16f), Wood, "Post");
            P.Visual(PrimitiveType.Capsule, v, new Vector3(0f, 0.8f, 0f), Quaternion.identity, new Vector3(0.7f, 0.45f, 0.6f), Cloth, "Sack");
            P.Visual(PrimitiveType.Cylinder, v, new Vector3(0f, 0.75f, 0f), Quaternion.identity, new Vector3(0.74f, 0.05f, 0.64f), Red, "Belt");
            P.Visual(PrimitiveType.Cylinder, v, new Vector3(0f, 1f, 0f), Quaternion.Euler(0f, 0f, 90f), new Vector3(0.13f, 0.65f, 0.13f), Wood, "Arms");
            P.Visual(PrimitiveType.Sphere, v, new Vector3(0f, 1.5f, 0f), Quaternion.identity, Vector3.one * 0.62f, Cloth, "Head");
            foreach (float x in new[] { -0.12f, 0.12f })
                P.Visual(PrimitiveType.Sphere, v, new Vector3(x, 1.55f, -0.28f), Quaternion.identity, Vector3.one * 0.1f, Dark, "Eye");
            root.AddComponent<HitTarget>().visual = v;
            return root;
        }

        static GameObject BuildCannon()
        {
            var root = new GameObject("PracticeCannon");
            var cap = root.AddComponent<CapsuleCollider>();
            cap.center = new Vector3(0f, 0.6f, 0f); cap.height = 1.2f; cap.radius = 0.5f;
            var v = new GameObject("Visual").transform;
            v.SetParent(root.transform, false);
            P.Visual(PrimitiveType.Cylinder, v, new Vector3(0f, 0.15f, 0f), Quaternion.identity, new Vector3(1f, 0.15f, 1f), Wood, "Base");
            var turret = new GameObject("Turret").transform;
            turret.SetParent(v, false);
            turret.localPosition = new Vector3(0f, 0.65f, 0f);
            turret.localRotation = Quaternion.Euler(0f, 180f, 0f);
            P.Visual(PrimitiveType.Sphere, turret, Vector3.zero, Quaternion.identity, Vector3.one * 0.85f, Dark, "Breech");
            P.Visual(PrimitiveType.Cylinder, turret, new Vector3(0f, 0f, 0.45f), Quaternion.Euler(90f, 0f, 0f), new Vector3(0.6f, 0.35f, 0.6f), Dark, "Barrel");
            P.Visual(PrimitiveType.Cylinder, turret, new Vector3(0f, 0f, 0.8f), Quaternion.Euler(90f, 0f, 0f), new Vector3(0.74f, 0.07f, 0.74f), Red, "Lip");
            var muzzle = new GameObject("Muzzle").transform;
            muzzle.SetParent(turret, false);
            muzzle.localPosition = new Vector3(0f, 0f, 0.9f);

            var health = root.AddComponent<HitTarget>();
            health.visual = v;
            health.health = 3f;
            health.getUpAfter = 5f;
            var c = root.AddComponent<PracticeCannon>();
            c.turret = turret;
            c.muzzle = muzzle;
            c.balls = new Projectile[3];
            for (int i = 0; i < c.balls.Length; i++)
            {
                c.balls[i] = Ball(root.transform, "Cannonball", 0.28f, Dark, null, 1f, 7f);
                c.balls[i].lifetime = 3f;
            }
            return root;
        }

        // ------------------------------------------------------------------ menu

        /// <summary>Adds combat to the characters, makes missing combat prefabs and puts the station in the open scene.</summary>
        [MenuItem("Make Me Float/Add Combat Station To Open Scene", priority = 22)]
        public static void AddCombatStation()
        {
            AddCombatToCharacterPrefabs();
            Ensure();
            BalloonTestSceneBuilder.AddCombatStationToOpenScene();
        }

        [MenuItem("Make Me Float/Rebuild Combat Prefabs (overwrite)", priority = 23)]
        public static void Rebuild() => Ensure(true);
    }
}
