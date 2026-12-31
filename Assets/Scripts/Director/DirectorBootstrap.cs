using UnityEngine;

namespace AmazingDigitalLandscapes.Director
{
    /// <summary>
    /// Демо-сцена в репозитории (Assets/Scenes/DirectorDemo.unity) намеренно не ссылается на скрипты по GUID —
    /// только на встроенные компоненты Unity и пустой объект-маркер "Director".
    /// При запуске (Play) этот класс добавляет на маркер компоненты режиссёра и связывает их с объектами сцены.
    /// Так сцену можно коммитить без .meta-файлов и без «Missing Script» в любом проекте.
    ///
    /// Если сцена уже собрана редактором (Tools ▸ Digital Landscapes ▸ Создать демо-сцену),
    /// компоненты на месте — бутстрап ничего не делает.
    /// </summary>
    public static class DirectorBootstrap
    {
        public const string DirectorObjectName = "Director";
        public const string PlayerObjectName = "Player";
        public const string SpawnVolumeObjectName = "SpawnVolume";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            // Сцена уже содержит готового режиссёра — не вмешиваемся.
            if (Object.FindAnyObjectByType<SimulationDirector>() != null) return;

            GameObject directorObject = GameObject.Find(DirectorObjectName);
            if (directorObject == null) return; // это не демо-сцена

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