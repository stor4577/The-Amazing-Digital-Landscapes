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
    ///
    /// Материалы: пол Ground получает материал активного пайплайна (URP Lit, запасной — Standard)
    /// с процедурной шахматной текстурой, запечённой в Assets/Materials. Поэтому в URP ничего
    /// не остаётся фиолетовым, а арена выглядит «цирковой».
    /// </summary>
    public static class DirectorSceneBuilder
    {
        public const string SceneFolder = "Assets/Scenes";
        public const string ScenePath = SceneFolder + "/DirectorDemo.unity";
        public const string MaterialFolder = "Assets/Materials";
        public const string GroundMaterialPath = MaterialFolder + "/Director_Ground_Checker.mat";
        public const string GroundTexturePath = MaterialFolder + "/Director_Ground_Checker.png";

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
        /// Пересоздаёт демо-сцену с нуля: камера (дочерняя камера игрока от первого лица), свет, пол
        /// с шахматкой, зона спавна, Player с CharacterController + FirstPersonPlayerController и объект
        /// Director с запечёнными компонентами LLMClient / WorldManipulator / SimulationDirector.
        /// LLMClient получает дефолты локального Ollama: http://localhost:11434, модель qwen2.5:7b, ключ "ollama".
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

            Material groundMaterial = EnsureGroundMaterialAsset();

            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ground.name = GroundObjectName;
            ground.transform.position = new Vector3(0f, -0.5f, 0f);
            ground.transform.localScale = new Vector3(40f, 1f, 40f);
            if (groundMaterial != null)
            {
                Renderer groundRenderer = ground.GetComponent<Renderer>();
                if (groundRenderer != null) groundRenderer.sharedMaterial = groundMaterial;
            }

            GameObject spawnObject = new GameObject(SpawnVolumeObjectName);
            spawnObject.transform.position = new Vector3(0f, 3.5f, 9f);
            BoxCollider spawnVolume = spawnObject.AddComponent<BoxCollider>();
            spawnVolume.isTrigger = true;
            spawnVolume.size = new Vector3(12f, 6f, 8f);

            GameObject playerObject = CreatePlayer(camera);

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
                      "Play → окно «AI-РЕЖИССЁР». WASD — ходьба, Space — прыжок, Tab — курсор/чат, Enter — отправить реплику. " +
                      "Модель по умолчанию: Ollama (localhost:11434, qwen2.5:7b).");
        }

        /// <summary>
        /// Добавляет (или чинит) режиссёра в текущей открытой сцене: создаёт недостающие
        /// Main Camera / Directional Light / Ground / SpawnVolume / Player, настраивает first-person
        /// управление и шахматный пол, связывает ссылки.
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
            ApplyGroundMaterial(ground);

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
                playerObject = CreatePlayer(camera);
            }
            else
            {
                SetupPlayerRig(playerObject, camera);
            }

            GameObject directorObject = GameObject.Find(DirectorObjectName);
            if (directorObject == null) directorObject = new GameObject(DirectorObjectName);

            LLMClient llmClient = directorObject.GetComponent<LLMClient>();
            if (llmClient == null) llmClient = directorObject.AddComponent<LLMClient>(); // дефолты = Ollama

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

            Camera mainCamera = Camera.main;
            if (mainCamera == null) Debug.LogWarning("[DirectorSceneBuilder] На сцене нет камеры с тегом MainCamera.");

            GameObject playerObject = GameObject.Find(PlayerObjectName);
            if (playerObject == null)
            {
                Debug.LogWarning("[DirectorSceneBuilder] На сцене нет объекта Player — выполните «Добавить режиссёра в текущую сцену».");
            }
            else
            {
                if (playerObject.GetComponent<CharacterController>() == null)
                {
                    Debug.LogWarning("[DirectorSceneBuilder] У Player нет CharacterController (нужен FirstPersonPlayerController).");
                }
                if (playerObject.GetComponent<FirstPersonPlayerController>() == null)
                {
                    Debug.LogWarning("[DirectorSceneBuilder] У Player нет FirstPersonPlayerController — не будет управления от первого лица.");
                }
                if (playerObject.GetComponent<Rigidbody>() != null)
                {
                    Debug.LogWarning("[DirectorSceneBuilder] У Player остался Rigidbody — он конфликтует с CharacterController, удалите его.");
                }
                if (mainCamera != null && mainCamera.transform.parent != playerObject.transform)
                {
                    Debug.LogWarning("[DirectorSceneBuilder] Main Camera не привязана к Player — выполните «Добавить режиссёра в текущую сцену».");
                }
            }

            GameObject groundObject = GameObject.Find(GroundObjectName);
            if (groundObject != null)
            {
                Renderer groundRenderer = groundObject.GetComponent<Renderer>();
                if (groundRenderer != null && groundRenderer.sharedMaterial != null &&
                    DirectorMaterials.IsUniversalRenderPipeline &&
                    DirectorMaterials.IsBuiltInShader(groundRenderer.sharedMaterial.shader))
                {
                    Debug.LogWarning("[DirectorSceneBuilder] Материал пола — Built-in шейдер ('" + groundRenderer.sharedMaterial.shader.name +
                                     "'). В URP он будет фиолетовым: выполните «Добавить режиссёра в текущую сцену».");
                }
            }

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
            go.transform.position = new Vector3(0f, 1.6f, -5.5f);

            Camera camera = go.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.backgroundColor = new Color(0.19f, 0.30f, 0.48f, 1f);
            camera.fieldOfView = 60f;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 1000f;

            go.AddComponent<AudioListener>();
            return camera;
        }

        /// <summary>
        /// Создаёт Player: пустой объект с CharacterController + FirstPersonPlayerController,
        /// а Main Camera делает его дочерней камерой на высоте глаз (~1.6 м).
        /// </summary>
        private static GameObject CreatePlayer(Camera camera)
        {
            var playerObject = new GameObject(PlayerObjectName) { tag = "Player" };
            playerObject.transform.position = new Vector3(0f, 0f, -5.5f); // ноги на земле (верх пола y = 0)
            SetupPlayerRig(playerObject, camera);
            return playerObject;
        }

        private static void SetupPlayerRig(GameObject playerObject, Camera camera)
        {
            // CharacterController сам является коллайдером; Rigidbody и CapsuleCollider с ним конфликтуют.
            Rigidbody body = playerObject.GetComponent<Rigidbody>();
            if (body != null) Object.DestroyImmediate(body);

            CapsuleCollider capsule = playerObject.GetComponent<CapsuleCollider>();
            if (capsule != null) Object.DestroyImmediate(capsule);

            // Вид от первого лица: тело игрока не рисуем.
            Renderer bodyRenderer = playerObject.GetComponent<Renderer>();
            if (bodyRenderer != null) bodyRenderer.enabled = false;

            CharacterController controller = playerObject.GetComponent<CharacterController>();
            if (controller == null) controller = playerObject.AddComponent<CharacterController>();
            DirectorBootstrap.ConfigureCharacterController(controller);

            FirstPersonPlayerController fps = playerObject.GetComponent<FirstPersonPlayerController>();
            if (fps == null) fps = playerObject.AddComponent<FirstPersonPlayerController>();
            fps.viewCamera = camera;
            fps.eyeHeight = DirectorBootstrap.EyeHeight;

            if (camera != null)
            {
                camera.transform.SetParent(playerObject.transform, false);
                camera.transform.localPosition = new Vector3(0f, DirectorBootstrap.EyeHeight, 0f);
                camera.transform.localRotation = Quaternion.identity;
            }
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

        // ---------------------------------------------------------------------
        //  Материал пола (URP Lit / Standard + шахматная текстура)
        // ---------------------------------------------------------------------

        /// <summary>Назначает полу материал активного пайплайна с шахматкой.</summary>
        private static void ApplyGroundMaterial(GameObject ground)
        {
            if (ground == null) return;
            Renderer renderer = ground.GetComponent<Renderer>();
            if (renderer == null) return;

            Material current = renderer.sharedMaterial;
            if (current != null && current.name == DirectorMaterials.GroundMaterialName &&
                current.shader == DirectorMaterials.LitShader)
            {
                return; // уже наш материал — не пересоздаём
            }

            Material material = EnsureGroundMaterialAsset();
            if (material == null) return;
            renderer.sharedMaterial = material;
        }

        /// <summary>
        /// Создаёт (или обновляет) ассеты: Assets/Materials/Director_Ground_Checker.png (шахматка)
        /// и Assets/Materials/Director_Ground_Checker.mat (URP Lit, запасной — Standard).
        /// </summary>
        private static Material EnsureGroundMaterialAsset()
        {
            Shader lit = DirectorMaterials.LitShader;
            if (lit == null) return null;

            EnsureFolder(MaterialFolder);

            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(GroundTexturePath);
            if (texture == null)
            {
                Texture2D generated = DirectorMaterials.CreateCheckerTexture();
                File.WriteAllBytes(GroundTexturePath, generated.EncodeToPNG());
                Object.DestroyImmediate(generated);
                AssetDatabase.ImportAsset(GroundTexturePath, ImportAssetOptions.ForceUpdate);

                TextureImporter importer = AssetImporter.GetAtPath(GroundTexturePath) as TextureImporter;
                if (importer != null)
                {
                    importer.wrapMode = TextureWrapMode.Repeat;
                    importer.filterMode = FilterMode.Bilinear;
                    importer.anisoLevel = 8;
                    importer.mipmapEnabled = true;
                    importer.SaveAndReimport();
                }

                texture = AssetDatabase.LoadAssetAtPath<Texture2D>(GroundTexturePath);
            }

            Material material = AssetDatabase.LoadAssetAtPath<Material>(GroundMaterialPath);
            if (material == null)
            {
                material = new Material(lit) { name = DirectorMaterials.GroundMaterialName };
                AssetDatabase.CreateAsset(material, GroundMaterialPath);
            }
            else if (material.shader != lit)
            {
                // Проект переключили на другой пайплайн (Built-in ↔ URP) — обновляем шейдер ассета.
                material.shader = lit;
            }

            DirectorMaterials.ConfigureCheckerMaterial(material, texture);
            EditorUtility.SetDirty(material);
            return material;
        }

        // ---------------------------------------------------------------------
        //  Служебное
        // ---------------------------------------------------------------------

        private static void EnsureDefaultSkybox()
        {
            if (RenderSettings.skybox != null) return;
            Material skybox = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Skybox.mat");
            if (skybox != null) RenderSettings.skybox = skybox;
        }

        private static void EnsureSceneFolder()
        {
            EnsureFolder(SceneFolder);
        }

        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;

            string normalized = folder.Replace('\\', '/').TrimEnd('/');
            int slash = normalized.LastIndexOf('/');
            if (slash <= 0) return;

            string parent = normalized.Substring(0, slash);
            string leaf = normalized.Substring(slash + 1);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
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