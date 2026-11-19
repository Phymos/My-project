using UnityEngine;
using UnityEditor;

namespace HordeSimulator.Editor
{
    /// <summary>
    /// One-click scene setup for the Horde Simulator prototype.
    /// Creates 3D castle walls, unit spheres, materials, camera, and lighting.
    /// Menu: Horde Simulator > Setup Prototype Scene
    /// </summary>
    public static class SceneSetupWizard
    {
        [MenuItem("Horde Simulator/Setup Prototype Scene")]
        public static void SetupScene()
        {
            // ---- 1. Ensure Materials Folder ----
            if (!AssetDatabase.IsValidFolder("Assets/Materials"))
                AssetDatabase.CreateFolder("Assets", "Materials");
            if (!AssetDatabase.IsValidFolder("Assets/Prefabs"))
                AssetDatabase.CreateFolder("Assets", "Prefabs");

            // ---- 2. Create Unit Material (URP Unlit with DOTS Instancing) ----
            string unitMatPath = "Assets/Materials/UnitMaterial.mat";
            var unlitShader = Shader.Find("Universal Render Pipeline/Unlit");
            if (unlitShader == null)
                unlitShader = Shader.Find("Unlit/Color");

            Material unitMaterial = AssetDatabase.LoadAssetAtPath<Material>(unitMatPath);
            if (unitMaterial == null)
            {
                unitMaterial = new Material(unlitShader);
                AssetDatabase.CreateAsset(unitMaterial, unitMatPath);
            }
            else
            {
                unitMaterial.shader = unlitShader;
            }

            // Glowing cyan color, GPU instancing enabled for Entities Graphics
            unitMaterial.SetColor("_BaseColor", new Color(0.1f, 0.88f, 1f, 1f));
            unitMaterial.enableInstancing = true;
            EditorUtility.SetDirty(unitMaterial);

            // ---- 3. Create Castle Wall Material ----
            string wallMatPath = "Assets/Materials/CastleWall.mat";
            var litShader = Shader.Find("Universal Render Pipeline/Lit");
            if (litShader == null)
                litShader = Shader.Find("Standard");

            Material wallMaterial = AssetDatabase.LoadAssetAtPath<Material>(wallMatPath);
            if (wallMaterial == null)
            {
                wallMaterial = new Material(litShader);
                AssetDatabase.CreateAsset(wallMaterial, wallMatPath);
            }
            wallMaterial.SetColor("_BaseColor", new Color(0.32f, 0.35f, 0.40f, 1f));
            wallMaterial.SetFloat("_Smoothness", 0.2f);
            EditorUtility.SetDirty(wallMaterial);

            // ---- 4. Create Ground Material ----
            string groundMatPath = "Assets/Materials/Ground.mat";
            Material groundMaterial = AssetDatabase.LoadAssetAtPath<Material>(groundMatPath);
            if (groundMaterial == null)
            {
                groundMaterial = new Material(litShader);
                AssetDatabase.CreateAsset(groundMaterial, groundMatPath);
            }
            groundMaterial.SetColor("_BaseColor", new Color(0.12f, 0.14f, 0.17f, 1f));
            groundMaterial.SetFloat("_Smoothness", 0.1f);
            EditorUtility.SetDirty(groundMaterial);

            // ---- 5. Create Unit Prefab (3D Sphere) ----
            string prefabPath = "Assets/Prefabs/UnitPrefab.prefab";
            // Delete old prefab if exists to rebuild cleanly
            AssetDatabase.DeleteAsset(prefabPath);

            var unitGO = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            unitGO.name = "UnitPrefab";
            unitGO.transform.localScale = new Vector3(0.4f, 0.4f, 0.4f);

            var col = unitGO.GetComponent<Collider>();
            if (col != null)
                Object.DestroyImmediate(col);

            var renderer = unitGO.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = unitMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            unitGO.AddComponent<HordeSimulator.ECS.UnitAuthoring>();

            GameObject unitPrefab = PrefabUtility.SaveAsPrefabAsset(unitGO, prefabPath);
            Object.DestroyImmediate(unitGO);
            Debug.Log("[HordeSetup] Created 3D sphere unit prefab at " + prefabPath);

            // ---- 6. Setup Castle (3D Visuals) ----
            var oldCastle = GameObject.Find("Castle");
            if (oldCastle != null)
                Object.DestroyImmediate(oldCastle);

            var castleRoot = new GameObject("Castle");

            // Back wall (X: 20..81 -> center 50.5, width 61 | Z: 75..77 -> center 76.0, thickness 2)
            CreateWallPart(castleRoot.transform, "BackWall",
                new Vector3(50.5f, 2.5f, 76.0f), new Vector3(61f, 5f, 2f), wallMaterial);

            // Left wall (X: 20..22 -> center 21.0, width 2 | Z: 45..77 -> center 61.0, length 32)
            CreateWallPart(castleRoot.transform, "LeftWall",
                new Vector3(21.0f, 2.5f, 61.0f), new Vector3(2f, 5f, 32f), wallMaterial);

            // Right wall (X: 79..81 -> center 80.0, width 2 | Z: 45..77 -> center 61.0, length 32)
            CreateWallPart(castleRoot.transform, "RightWall",
                new Vector3(80.0f, 2.5f, 61.0f), new Vector3(2f, 5f, 32f), wallMaterial);

            // 4 Corner Towers
            CreateWallPart(castleRoot.transform, "Tower_BackLeft",
                new Vector3(21.0f, 4.0f, 76.0f), new Vector3(4f, 8f, 4f), wallMaterial);
            CreateWallPart(castleRoot.transform, "Tower_BackRight",
                new Vector3(80.0f, 4.0f, 76.0f), new Vector3(4f, 8f, 4f), wallMaterial);
            CreateWallPart(castleRoot.transform, "Tower_FrontLeft",
                new Vector3(21.0f, 3.5f, 45.0f), new Vector3(3.5f, 7f, 3.5f), wallMaterial);
            CreateWallPart(castleRoot.transform, "Tower_FrontRight",
                new Vector3(80.0f, 3.5f, 45.0f), new Vector3(3.5f, 7f, 3.5f), wallMaterial);

            // Citadel / Castle Keep in back center
            CreateWallPart(castleRoot.transform, "Citadel_Keep",
                new Vector3(50.5f, 4.5f, 82.0f), new Vector3(18f, 9f, 11f), wallMaterial);

            // Citadel Roof
            CreateWallPart(castleRoot.transform, "Keep_Roof",
                new Vector3(50.5f, 9.5f, 82.0f), new Vector3(14f, 2f, 8f), wallMaterial);

            // ---- 7. Setup Ground Plane ----
            var existingGround = GameObject.Find("Ground");
            if (existingGround == null)
            {
                existingGround = GameObject.CreatePrimitive(PrimitiveType.Plane);
                existingGround.name = "Ground";
            }
            existingGround.transform.position = new Vector3(50f, -0.01f, 50f);
            existingGround.transform.localScale = new Vector3(15f, 1f, 15f); // 150x150 units
            existingGround.GetComponent<MeshRenderer>().sharedMaterial = groundMaterial;

            // ---- 8. Setup Lighting ----
            var sun = GameObject.Find("Directional Light");
            if (sun == null)
            {
                var lightGO = new GameObject("Directional Light");
                var light = lightGO.AddComponent<Light>();
                light.type = LightType.Directional;
                sun = lightGO;
            }
            sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            var lightComp = sun.GetComponent<Light>();
            if (lightComp != null)
            {
                lightComp.color = new Color(1f, 0.96f, 0.90f);
                lightComp.intensity = 1.3f;
                lightComp.shadows = LightShadows.Soft;
            }

            // ---- 9. Setup Camera ----
            var cam = Camera.main;
            if (cam != null)
            {
                cam.transform.position = new Vector3(50f, 65f, 5f);
                cam.transform.rotation = Quaternion.Euler(48f, 0f, 0f);

                if (cam.GetComponent<PerformanceHUD>() == null)
                    cam.gameObject.AddComponent<PerformanceHUD>();
            }

            // ---- 10. Setup SubScene ----
            var existingSubScene = Object.FindAnyObjectByType<Unity.Scenes.SubScene>();
            if (existingSubScene != null)
            {
                var spawnAuth = Object.FindAnyObjectByType<HordeSimulator.ECS.SpawnSettingsAuthoring>();
                if (spawnAuth != null)
                {
                    spawnAuth.unitPrefab = unitPrefab;
                    EditorUtility.SetDirty(spawnAuth);
                }

                var gridAuth = Object.FindAnyObjectByType<HordeSimulator.ECS.GridSettingsAuthoring>();
                if (gridAuth != null)
                {
                    gridAuth.targetCell = new Vector2Int(50, 74);
                    EditorUtility.SetDirty(gridAuth);
                }
            }
            else
            {
                string subScenePath = "Assets/Scenes/HordeSubScene.unity";
                var subSceneGO = new GameObject("HordeSubScene");
                var subScene = subSceneGO.AddComponent<Unity.Scenes.SubScene>();

                var subSceneAsset = UnityEditor.SceneManagement.EditorSceneManager.NewScene(
                    UnityEditor.SceneManagement.NewSceneSetup.EmptyScene,
                    UnityEditor.SceneManagement.NewSceneMode.Additive);
                subSceneAsset.name = "HordeSubScene";

                UnityEditor.SceneManagement.EditorSceneManager.SetActiveScene(subSceneAsset);

                // Grid Settings
                var gridSettingsGO = new GameObject("GridSettings");
                var gridAuth = gridSettingsGO.AddComponent<HordeSimulator.ECS.GridSettingsAuthoring>();
                gridAuth.gridWidth = 100;
                gridAuth.gridHeight = 100;
                gridAuth.cellSize = 1f;
                gridAuth.targetCell = new Vector2Int(50, 80);

                // Flow Field
                var flowFieldGO = new GameObject("FlowField");
                flowFieldGO.AddComponent<HordeSimulator.ECS.FlowFieldAuthoring>();

                // Spawn Settings
                var spawnGO = new GameObject("SpawnSettings");
                var spawnAuth = spawnGO.AddComponent<HordeSimulator.ECS.SpawnSettingsAuthoring>();
                spawnAuth.unitCount = 10000;
                spawnAuth.spawnAreaMin = new Vector3(20f, 0f, 2f);
                spawnAuth.spawnAreaMax = new Vector3(80f, 0f, 18f);
                spawnAuth.unitPrefab = unitPrefab;

                UnityEditor.SceneManagement.EditorSceneManager.SaveScene(subSceneAsset, subScenePath);

                var sceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(subScenePath);
                var mainScene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(0);
                UnityEditor.SceneManagement.EditorSceneManager.SetActiveScene(mainScene);
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(subSceneGO, mainScene);

                var so = new SerializedObject(subScene);
                var sceneProp = so.FindProperty("_SceneAsset");
                sceneProp.objectReferenceValue = sceneAsset;
                so.ApplyModifiedProperties();
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log("[HordeSetup] ✅ Prototype scene visual upgrade complete! 3D Castle, lighting, and unit spheres ready.");
        }

        private static GameObject CreateWallPart(Transform parent, string name, Vector3 pos, Vector3 scale, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.localScale = scale;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }
    }
}
