using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AmazingDigitalLandscapes.Director.Editor
{
    /// <summary>
    /// Сборка демо-сцены прототипа «Всемогущий ИИ-режиссёр» без ручной возни в инспекторе.
    /// Меню: Tools ▸ Digital Landscapes.
    ///
    /// Скрипт лежит в папке Editor и компилируется только в редакторе Unity.
    /// Все поиски объектов используют актуальные API Unity 6+: FindAnyObjectByType / FindObjectsByType без sortMode.
    /// </summary>
    public static class DirectorSceneBuilder
    {
        public const string SceneFolder = "Assets/Scenes";
        public const string ScenePath = SceneFolder + "/DirectorDemo.unity";

        private const string MenuRoot = "Tools/Digital Landscapes/";

        // ---------------------------------------------------------------------
        //  Пункты меню
        // ---------------------------------------------------------------------

        /// <summary>Открывает демо-сцену, а если её ещё нет — создаёт.</summary>
        [MenuItem(MenuRoot + "Открыть демо-сцену", false, 0)]
        public static void OpenDemoScene()
        {
            if (!File.Exists(ScenePath))
            {
                CreateDemoScene();
                return;
            }

            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
        }

        /// <summary>
        /// Пересоздаёт демо-сцену с нуля: камера, свет, пол, зона спавна, игрок и объект Director
        /// с запечёнными компонентами LLMClient / WorldManipulator / SimulationDirector.
        /// Примитивы создаются через GameObject.CreatePrimitive, поэтому материалы соответствуют активному пайплайну.
        /// </summary>
        [MenuItem(MenuRoot + "Создать демо-сцену", false, 1)]
        public static void CreateDemoScene()
        {
            EnsureSceneFolder();

            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            EnsureDefaultSkybox();

            Camera camera = CreateCamera();
            Light light = CreateDirectionalLight();

            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ground.name = "Ground";
            ground.transform.position = new Vector3(0f, -0.5f, 0f);
            ground.transform.localScale = new Vector3(40f, 1f, 40f);

            GameObject spawnObject = new GameObject(SpawnVolumeObjectName);
            spawnObject.transform.position = new Vector3(0f, 3.5f, 9f);
            BoxCollider spawnVolume = spawnObject.AddComponent<BoxCollider>();
            spawnVolume.isTrigger = true;
            spawnVolume.size = new Vector3(12f, 6f, 8f);

            GameObject playerObject = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            playerObject.name = PlayerObjectName;
            playerObject.tag = "Player";
            playerObject.transform.position = new Vector3(0f, 1f, -5.5f);
            Rigidbody playerBody = playerObject.AddComponent<Rigidbody>();
            playerBody.mass = 70f;

            GameObject directorObject = new GameObject(DirectorObjectName);
            LLMClient llmClient = directorObject.AddComponent<LLMClient>();
            WorldManipulator world = directorObject.AddComponent<WorldManipulator>();
            SimulationDirector director = directorObject.AddComponent<SimulationDirector>();

            WireReferences(world, director, llmClient, spawnVolume, playerObject.transform, light, camera);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AddSceneToBuildSettings();
            AssetDatabase.SaveAssets();

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Selection.activeGameObject = GameObject.Find(DirectorObjectName);

            Debug.Log("[DirectorSceneBuilder] Демо-сцена создана: " + ScenePath + "\n" +
                      "Play → окно «AI-РЕЖИССЁР». Модель настраивается в инспекторе LLMClient (apiUrl / modelName / apiKey).");
        }

        /// <summary>
        /// Добавляет (или чинит) режиссёра в текущей открытой сцене: создаёт недостающие
        /// Main Camera / Directional Light / Ground / SpawnVolume / Player и связывает ссылки.
        /// </summary>
        [MenuItem(MenuRoot + "Добавить режиссёра в текущую сцену", false, 2)]
        public static void AddDirectorToCurrentScene()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (string.IsNullOrEmpty(scene.path))
            {
                Debug.LogWarning("[DirectorSceneBuilder] Сцена ещё не сохранена — сохраните её (Ctrl+S), чтобы не потерять изменения.");
            }

            Camera camera = Camera.main;
            if (camera == null) camera = Object.FindAnyObjectByType<Camera>();
            if (camera == null) camera = CreateCamera();

            Light light = RenderSettings.sun;
            if (light == null) light = FindDirectionalLight();
            if (light == null) light = CreateDirectionalLight();

            EnsureDefaultSkybox();

            GameObject ground = GameObject.Find(GroundObjectName);
            if (ground == null)
            {
                ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
                ground.name = GroundObjectName;
                ground.transform.position = new Vector3(0f, -0.5f, 0f);
                ground.transform.localScale = new Vector3(40f, 1f, 40f);
            }

            GameObject spawnObject = GameObject.Find(SpawnVolumeObjectName);
            if (spawnObject == null)
            {
                spawnObject = new GameObject(SpawnVolumeObjectName);
                spawnObject.transform.position = new Vector3(0f, 3.5f, 9f);
            }
            BoxCollider spawnVolume = spawnObject.GetComponent<BoxCollider>();
            if (spawnVolume == null)
            {
                spawnVolume = spawnObject.AddComponent<BoxCollider>();
                spawnVolume.isTrigger = true;
                spawnVolume.size = new Vector3(12f, 6f, 8f);
            }

            GameObject playerObject = GameObject.Find(PlayerObjectName);
            if (playerObject == null)
            {
                playerObject = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                playerObject.name = PlayerObjectName;
                playerObject.tag = "Player";
                playerObject.transform.position = new Vector3(0f, 1f, -5.5f);
            }
            if (playerObject.GetComponent<Rigidbody>() == null)
            {
                Rigidbody body = playerObject.AddComponent<Rigidbody>();
                body.mass = 70f;
            }

            GameObject directorObject = GameObject.Find(DirectorObjectName);
            if (directorObject == null) directorObject = new GameObject(DirectorObjectName);

            LLMClient llmClient = directorObject.GetComponent<LLMClient>();
            if (llmClient == null) llmClient = directorObject.AddComponent<LLMClient>();

            WorldManipulator world = directorObject.GetComponent<WorldManipulator>();
            if (world == null) world = directorObject.AddComponent<WorldManipulator>();

            SimulationDirector director = directorObject.GetComponent<SimulationDirector>();
            if (director == null) director = directorObject.AddComponent<SimulationDirector>();

            WireReferences(world, director, llmClient, spawnVolume, playerObject.transform, light, camera);

            EditorSceneManager.MarkSceneDirty(scene);
            Selection.activeGameObject = directorObject;

            Debug.Log("[DirectorSceneBuilder] Режиссёр добавлен и связан в сцене '" + scene.name + "'.");
        }

        /// <summary>Проверяет текущую сцену и пишет в консоль, чего не хватает для запуска прототипа.</summary>
        [MenuItem(MenuRoot + "Проверить сцену", false, 3)]
        public static void ValidateCurrentScene()
        {
            SimulationDirector director = Object.FindAnyObjectByType<SimulationDirector>();
            if (director == null)
            {
                Debug.LogWarning("[DirectorSceneBuilder] В сцене нет SimulationDirector. Выполните «Добавить режиссёра в текущую сцену».");
                return;
            }

            LLMClient llm = director.llmClient != null ? director.llmClient : Object.FindAnyObjectByType<LLMClient>();
            WorldManipulator world = director.worldManipulator != null ? director.worldManipulator : Object.FindAnyObjectByType<WorldManipulator>();

            if (director.llmClient == null) Debug.LogWarning("[DirectorSceneBuilder] SimulationDirector.llmClient не назначен.");
            if (director.worldManipulator == null) Debug.LogWarning("[DirectorSceneBuilder] SimulationDirector.worldManipulator не назначен.");
            if (llm == null) Debug.LogWarning("[DirectorSceneBuilder] На сцене нет LLMClient.");
            if (world == null) Debug.LogWarning("[DirectorSceneBuilder] На сцене нет WorldManipulator.");

            if (world != null)
            {
                if (world.spawnVolume == null && (world.spawnSize.x <= 0f || world.spawnSize.y <= 0f || world.spawnSize.z <= 0f))
                {
                    Debug.LogWarning("[DirectorSceneBuilder] Не задана зона спавна (spawnVolume / spawnSize).");
                }
                if (world.directionalLight == null && RenderSettings.sun == null && FindDirectionalLight() == null)
                {
                    Debug.LogWarning("[DirectorSceneBuilder] На сцене нет Directional Light.");
                }
            }

            if (Camera.main == null) Debug.LogWarning("[DirectorSceneBuilder] На сцене нет камеры с тегом MainCamera.");
            if (llm != null && string.IsNullOrWhiteSpace(llm.apiUrl)) Debug.LogWarning("[DirectorSceneBuilder] У LLMClient пустой apiUrl.");

            Debug.Log("[DirectorSceneBuilder] Проверка сцены завершена: " + SceneManager.GetActiveScene().name);
        }

        // ---------------------------------------------------------------------
        //  Сборка объектов
        // ---------------------------------------------------------------------

        private const string DirectorObjectName = "Director";
        private const string PlayerObjectName = "Player";
        private const string SpawnVolumeObjectName = "SpawnVolume";
        private const string GroundObjectName = "Ground";

        private static void WireReferences(WorldManipulator world, SimulationDirector director, LLMClient llmClient,
            BoxCollider spawnVolume, Transform player, Light light, Camera camera)
        {
            world.spawnVolume = spawnVolume;
            world.playerTransform = player;
            world.directionalLight = light;
            world.targetCamera = camera;

            director.llmClient = llmClient;
            director.worldManipulator = world;
            director.playerTransform = player;
        }

        private static Camera CreateCamera()
        {
            var go = new GameObject("Main Camera") { tag = "MainCamera" };
            go.transform.position = new Vector3(0f, 3.2f, -9f);
            go.transform.rotation = Quaternion.Euler(8f, 0f, 0f);

            Camera camera = go.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.backgroundColor = new Color(0.19f, 0.30f, 0.48f, 1f);
            camera.fieldOfView = 60f;
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 1000f;

            go.AddComponent<AudioListener>();
            return camera;
        }

        private static Light CreateDirectionalLight()
        {
            var go = new GameObject("Directional Light");
            go.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            Light light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = new Color(1f, 0.96f, 0.88f, 1f);
            light.intensity = 1.2f;
            light.shadows = LightShadows.Soft;

            RenderSettings.sun = light;
            return light;
        }

        private static Light FindDirectionalLight()
        {
            Light[] lights = Object.FindObjectsByType<Light>();
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i].type == LightType.Directional) return lights[i];
            }
            return null;
        }

        private static void EnsureDefaultSkybox()
        {
            if (RenderSettings.skybox != null) return;
            Material skybox = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Skybox.mat");
            if (skybox != null) RenderSettings.skybox = skybox;
        }

        private static void EnsureSceneFolder()
        {
            if (!AssetDatabase.IsValidFolder(SceneFolder))
            {
                AssetDatabase.CreateFolder("Assets", "Scenes");
            }
        }

        private static void AddSceneToBuildSettings()
        {
            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            for (int i = 0; i < scenes.Count; i++)
            {
                if (scenes[i].path == ScenePath)
                {
                    scenes[i].enabled = true;
                    EditorBuildSettings.scenes = scenes.ToArray();
                    return;
                }
            }

            scenes.Add(new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }
    }
}