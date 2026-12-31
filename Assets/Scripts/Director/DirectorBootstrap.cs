using UnityEngine;

namespace AmazingDigitalLandscapes.Director
{
    /// <summary>
    /// Демо-сцена в репозитории (Assets/Scenes/DirectorDemo.unity) намеренно не ссылается на скрипты по GUID —
    /// только на встроенные компоненты Unity и пустой объект-маркер "Director".
    /// При запуске (Play) этот класс добавляет на маркер компоненты режиссёра и связывает их с объектами сцены.
    /// Так сцену можно коммитить без .meta-файлов и без «Missing Script» в любом проекте.
    ///
    /// Здесь же при запуске:
    ///   • Player получает CharacterController + FirstPersonPlayerController, а Main Camera становится
    ///     его дочерней камерой на высоте глаз (~1.6 м);
    ///   • пол Ground получает материал под активный пайплайн (URP Lit с запасным Standard) и
    ///     процедурную шахматную текстуру — без фиолетовых «пропущенных шейдеров»;
    ///   • LLMClient получает дефолты локального Ollama (localhost:11434, модель qwen2.5:7b).
    ///
    /// Если сцена уже собрана редактором (Tools ▸ Digital Landscapes ▸ Создать демо-сцену),
    /// компоненты на месте — бутстрап ничего не дублирует (все шаги идемпотентны).
    /// </summary>
    public static class DirectorBootstrap
    {
        public const string DirectorObjectName = "Director";
        public const string PlayerObjectName = "Player";
        public const string GroundObjectName = "Ground";
        public const string SpawnVolumeObjectName = "SpawnVolume";
        public const string CameraObjectName = "Main Camera";

        public const float EyeHeight = 1.6f;
        public const float PlayerHeight = 1.8f;
        public const float PlayerRadius = 0.3f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            GameObject directorObject = GameObject.Find(DirectorObjectName);
            if (directorObject == null) return; // это не демо-сцена — не вмешиваемся

            EnsureGroundMaterial();
            EnsurePlayerRig();

            // Сцена уже содержит готового режиссёра (собрана редактором) — компоненты на месте.
            if (Object.FindAnyObjectByType<SimulationDirector>() != null) return;

            LLMClient llmClient = directorObject.GetComponent<LLMClient>();
            if (llmClient == null) llmClient = directorObject.AddComponent<LLMClient>();

            WorldManipulator world = directorObject.GetComponent<WorldManipulator>();
            if (world == null) world = directorObject.AddComponent<WorldManipulator>();

            SimulationDirector director = directorObject.GetComponent<SimulationDirector>();
            if (director == null) director = directorObject.AddComponent<SimulationDirector>();

            Camera camera = Camera.main;
            if (camera == null) camera = Object.FindAnyObjectByType<Camera>();

            Light light = RenderSettings.sun;
            if (light == null) light = FindDirectionalLight();

            GameObject playerObject = GameObject.Find(PlayerObjectName);
            Transform player = playerObject != null
                ? playerObject.transform
                : (camera != null ? camera.transform : null);

            BoxCollider spawnVolume = null;
            GameObject spawnObject = GameObject.Find(SpawnVolumeObjectName);
            if (spawnObject != null) spawnVolume = spawnObject.GetComponent<BoxCollider>();

            world.spawnVolume = spawnVolume;
            world.playerTransform = player;
            world.directionalLight = light;
            world.targetCamera = camera;

            director.llmClient = llmClient;
            director.worldManipulator = world;
            director.playerTransform = player;

            Debug.Log("[DirectorBootstrap] Компоненты режиссёра добавлены на объект '" + DirectorObjectName + "' при запуске сцены. " +
                      "Чтобы запечь их в сцену в edit-режиме: Tools ▸ Digital Landscapes ▸ Создать демо-сцену.");
        }

        // ---------------------------------------------------------------------
        //  Игрок: CharacterController + FirstPersonPlayerController + камера-ребёнок
        // ---------------------------------------------------------------------

        /// <summary>
        /// Идемпотентно превращает объект Player в first-person персонажа:
        /// убирает Rigidbody/CapsuleCollider, добавляет CharacterController и FirstPersonPlayerController,
        /// а Main Camera делает дочерней камерой на высоте глаз.
        /// </summary>
        public static void EnsurePlayerRig()
        {
            GameObject playerObject = GameObject.Find(PlayerObjectName);
            if (playerObject == null) return;

            // CharacterController — сам коллайдер; Rigidbody с ним конфликтует (физика против контроллера).
            Rigidbody body = playerObject.GetComponent<Rigidbody>();
            if (body != null) Object.Destroy(body);

            CapsuleCollider capsule = playerObject.GetComponent<CapsuleCollider>();
            if (capsule != null) Object.Destroy(capsule);

            CharacterController controller = playerObject.GetComponent<CharacterController>();
            if (controller == null) controller = playerObject.AddComponent<CharacterController>();
            ConfigureCharacterController(controller);

            FirstPersonPlayerController fps = playerObject.GetComponent<FirstPersonPlayerController>();
            if (fps == null) fps = playerObject.AddComponent<FirstPersonPlayerController>();

            Camera camera = Camera.main;
            if (camera == null) camera = Object.FindAnyObjectByType<Camera>();

            if (camera != null)
            {
                fps.viewCamera = camera;
                fps.eyeHeight = EyeHeight;
                fps.PlaceCameraAtEyeHeight();
            }
        }

        public static void ConfigureCharacterController(CharacterController controller)
        {
            if (controller == null) return;

            controller.height = PlayerHeight;
            controller.radius = PlayerRadius;
            controller.center = new Vector3(0f, PlayerHeight * 0.5f, 0f);
            controller.stepOffset = 0.3f;
            controller.slopeLimit = 45f;
            controller.skinWidth = 0.02f;
            controller.minMoveDistance = 0f;
        }

        // ---------------------------------------------------------------------
        //  Пол: URP Lit (+ запасной Standard) и шахматная текстура
        // ---------------------------------------------------------------------

        /// <summary>Даёт полу Ground материал активного пайплайна с шахматкой вместо «фиолетового» Standard.</summary>
        public static void EnsureGroundMaterial()
        {
            GameObject groundObject = GameObject.Find(GroundObjectName);
            if (groundObject == null) return;

            Renderer renderer = groundObject.GetComponent<Renderer>();
            if (renderer == null) return;

            Material current = renderer.sharedMaterial;
            if (current != null && current.name == DirectorMaterials.GroundMaterialName) return;

            Shader lit = DirectorMaterials.LitShader;
            if (lit == null) return;

            // В URP материал Built-in Standard рисуется фиолетовым — создаём НОВЫЙ материал активного
            // пайплайна (URP Lit, запасной вариант — Standard) и не трогаем исходный ассет сцены.
            Texture2D checker = DirectorMaterials.CreateCheckerTexture();
            Material material = DirectorMaterials.CreateCheckerMaterial(checker);
            if (material == null) return;

            renderer.sharedMaterial = material;

            Debug.Log("[DirectorBootstrap] Пол '" + GroundObjectName + "' переведён на шейдер '" + lit.name +
                      "' с процедурной шахматной текстурой (URP/Built-in).");
        }

        // ---------------------------------------------------------------------
        //  Прочее
        // ---------------------------------------------------------------------

        private static Light FindDirectionalLight()
        {
            Light[] lights = Object.FindObjectsByType<Light>();
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i].type == LightType.Directional) return lights[i];
            }
            return lights.Length > 0 ? lights[0] : null;
        }
    }
}