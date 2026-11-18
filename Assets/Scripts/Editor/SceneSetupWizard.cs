using UnityEngine;
using UnityEditor;

namespace HordeSimulator.Editor
{
    /// <summary>
    /// One-click scene setup for the Horde Simulator prototype.
    /// Creates all necessary GameObjects, SubScene, prefab, and material.
    /// Menu: Horde Simulator > Setup Prototype Scene
    /// </summary>
    public static class SceneSetupWizard
    {
        [MenuItem("Horde Simulator/Setup Prototype Scene")]
        public static void SetupScene()
        {
            // ---- 1. Create UnitGlow Material ----
            var shader = Shader.Find("HordeSimulator/UnitGlow");
            Material unitMaterial;

            string matPath = "Assets/Materials/UnitGlow.mat";
            unitMaterial = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (unitMaterial == null)
            {
                if (shader != null)
                {
                    unitMaterial = new Material(shader);
                    unitMaterial.SetColor("_Color", new Color(0.2f, 0.9f, 1f, 1f));
                    unitMaterial.SetFloat("_GlowIntensity", 1.5f);
                    unitMaterial.SetFloat("_Size", 0.15f);
                }
                else
                {
                    // Fallback: use URP unlit
                    unitMaterial = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                    unitMaterial.color = new Color(0.2f, 0.9f, 1f, 1f);
                    Debug.LogWarning("[HordeSetup] UnitGlow shader not found, using URP Unlit fallback.");
                }

                // Ensure directory exists
                if (!AssetDatabase.IsValidFolder("Assets/Materials"))
                    AssetDatabase.CreateFolder("Assets", "Materials");

                AssetDatabase.CreateAsset(unitMaterial, matPath);
            }

            // ---- 2. Create Unit Prefab ----
            string prefabPath = "Assets/Prefabs/UnitPrefab.prefab";
            GameObject unitPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);

            if (unitPrefab == null)
            {
                var unitGO = GameObject.CreatePrimitive(PrimitiveType.Quad);
                unitGO.name = "UnitPrefab";
                unitGO.transform.localScale = new Vector3(0.3f, 0.3f, 0.3f);
                unitGO.transform.rotation = Quaternion.Euler(90f, 0f, 0f); // Flat on XZ plane

                // Remove collider (not needed for units)
                var collider = unitGO.GetComponent<Collider>();
                if (collider != null)
                    Object.DestroyImmediate(collider);

                // Set material
                var renderer = unitGO.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = unitMaterial;

                // Add UnitAuthoring
                unitGO.AddComponent<HordeSimulator.ECS.UnitAuthoring>();

                // Ensure directory exists
                if (!AssetDatabase.IsValidFolder("Assets/Prefabs"))
                    AssetDatabase.CreateFolder("Assets", "Prefabs");

                unitPrefab = PrefabUtility.SaveAsPrefabAsset(unitGO, prefabPath);
                Object.DestroyImmediate(unitGO);

                Debug.Log("[HordeSetup] Created unit prefab at " + prefabPath);
            }

            // ---- 3. Create SubScene ----
            // Check if SubScene already exists
            var existingSubScene = Object.FindAnyObjectByType<Unity.Scenes.SubScene>();
            if (existingSubScene != null)
            {
                Debug.Log("[HordeSetup] SubScene already exists. Skipping SubScene creation. " +
                          "Delete it and re-run if you want a fresh setup.");
            }
            else
            {
                // Create a new scene asset for the SubScene
                string subScenePath = "Assets/Scenes/HordeSubScene.unity";

                var subSceneGO = new GameObject("HordeSubScene");

                // Create the sub scene
                var subScene = subSceneGO.AddComponent<Unity.Scenes.SubScene>();

                // Create a new scene for the SubScene content
                var subSceneAsset = UnityEditor.SceneManagement.EditorSceneManager.NewScene(
                    UnityEditor.SceneManagement.NewSceneSetup.EmptyScene,
                    UnityEditor.SceneManagement.NewSceneMode.Additive);
                subSceneAsset.name = "HordeSubScene";

                // Create authoring objects IN the sub scene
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
                spawnAuth.spawnAreaMax = new Vector3(80f, 0f, 20f);
                spawnAuth.unitPrefab = unitPrefab;

                // Save the sub scene
                UnityEditor.SceneManagement.EditorSceneManager.SaveScene(subSceneAsset, subScenePath);

                // Set the SubScene reference
                var sceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(subScenePath);
                // We need to switch back to the main scene and set the reference
                var mainScene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(0);
                UnityEditor.SceneManagement.EditorSceneManager.SetActiveScene(mainScene);

                // Move the SubScene GO to the main scene
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(subSceneGO, mainScene);

                // Set the scene asset via SerializedObject
                var so = new SerializedObject(subScene);
                var sceneProp = so.FindProperty("_SceneAsset");
                sceneProp.objectReferenceValue = sceneAsset;
                so.ApplyModifiedProperties();

                Debug.Log("[HordeSetup] Created SubScene with Grid, FlowField, and Spawn settings.");
            }

            // ---- 4. Setup Main Scene objects ----

            // Camera setup
            var cam = Camera.main;
            if (cam != null)
            {
                if (cam.GetComponent<CameraSetup>() == null)
                    cam.gameObject.AddComponent<CameraSetup>();
                if (cam.GetComponent<PerformanceHUD>() == null)
                    cam.gameObject.AddComponent<PerformanceHUD>();
            }

            // Debug view
            if (Object.FindAnyObjectByType<FlowFieldDebugView>() == null)
            {
                var debugGO = new GameObject("FlowFieldDebug");
                debugGO.AddComponent<FlowFieldDebugView>();
            }

            // Ground plane
            var existingGround = GameObject.Find("Ground");
            if (existingGround == null)
            {
                var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
                ground.name = "Ground";
                ground.transform.position = new Vector3(50f, 0f, 50f);
                ground.transform.localScale = new Vector3(10f, 1f, 10f);

                var groundRenderer = ground.GetComponent<MeshRenderer>();
                var groundMat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                groundMat.color = new Color(0.15f, 0.15f, 0.2f, 1f);

                if (!AssetDatabase.IsValidFolder("Assets/Materials"))
                    AssetDatabase.CreateFolder("Assets", "Materials");

                AssetDatabase.CreateAsset(groundMat, "Assets/Materials/Ground.mat");
                groundRenderer.sharedMaterial = groundMat;
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log("[HordeSetup] ✅ Prototype scene setup complete! Press Play to test.");
        }
    }
}
