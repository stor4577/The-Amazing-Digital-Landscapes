using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace AmazingDigitalLandscapes.Director
{
    /// <summary>
    /// «Руки» режиссёра: выполняет команды из DirectorResponse в сцене.
    /// Создаёт примитивы, перекрашивает окружение, крутит гравитацию, устраивает хаос и чистит арену.
    /// </summary>
    [DisallowMultipleComponent]
    public class WorldManipulator : MonoBehaviour
    {
        [Header("Зона спавна")]
        [Tooltip("Необязательный BoxCollider: если задан, примитивы спавнятся внутри его границ (bounds).")]
        public BoxCollider spawnVolume;

        [Tooltip("Центр зоны спавна, если spawnVolume не задан.")]
        public Vector3 spawnCenter = new Vector3(0f, 3f, 8f);

        [Tooltip("Размер зоны спавна, если spawnVolume не задан.")]
        public Vector3 spawnSize = new Vector3(10f, 3f, 6f);

        [Min(0f)]
        [Tooltip("Минимальная дистанция спавна от игрока/камера, чтобы объекты не появлялись в лицо.")]
        public float minDistanceFromPlayer = 1.5f;

        [Tooltip("Игрок (обычно камера). Если пусто — берётся Camera.main.")]
        public Transform playerTransform;

        [Header("Примитивы")]
        [Min(0.01f)]
        [Tooltip("Масса каждого созданного объекта.")]
        public float objectMass = 1f;

        [Tooltip("Диапазон случайного масштаба (одинаковый по всем осям).")]
        public Vector2 scaleRange = new Vector2(0.8f, 1.5f);

        [Range(0f, 4f)]
        [Tooltip("Яркость свечения материала (0 — без свечения).")]
        public float emissionStrength = 0.6f;

        [Min(1)]
        [Tooltip("Защита от переполнения: больше этого числа объектов режиссёр не создаёт.")]
        public int maxTotalObjects = 120;

        [Header("Окружение")]
        [Tooltip("Directional Light. Если пусто — RenderSettings.sun или первый найденный Directional Light.")]
        public Light directionalLight;

        [Tooltip("Камера, у которой меняется фон. Если пусто — Camera.main.")]
        public Camera targetCamera;

        [Tooltip("Перекрашивать skybox, если он поддерживает _SkyTint (Skybox/Procedural) или _Tint.")]
        public bool tintSkybox = true;

        [Range(0f, 1f)]
        [Tooltip("Насколько сильно подмешивать цвет в ambient light.")]
        public float ambientColorBlend = 0.6f;

        [Tooltip("Если skybox нельзя перекрасить, принудительно включить сплошной цвет фона камеры.")]
        public bool forceSolidColorFallback = true;

        [Header("Гравитация")]
        [Tooltip("Базовая гравитация Земли, на которую умножается intensity.")]
        public float baseGravity = 9.81f;

        [Min(0.1f)]
        [Tooltip("Предел множителя гравитации (по модулю).")]
        public float maxGravityMultiplier = 5f;

        [Header("Хаос")]
        [Range(1, 20)]
        [Tooltip("Сколько объектов создать, если chaos_event вызван на пустой арене.")]
        public int chaosSpawnIfEmpty = 8;

        [Tooltip("Предел силы подбрасывания в chaos_event.")]
        public float maxChaosForce = 30f;

        // ---------------------------------------------------------------------
        //  Состояние
        // ---------------------------------------------------------------------

        private readonly List<GameObject> _spawned = new List<GameObject>();
        private readonly Dictionary<GameObject, Material> _spawnedMaterials = new Dictionary<GameObject, Material>();
        private int _spawnCounter;

        // Исходное состояние сцены — для ResetWorld().
        private Vector3 _initialGravity;
        private Color _initialLightColor = Color.white;
        private float _initialLightIntensity = 1f;
        private Color _initialAmbient = Color.gray;
        private Color _initialCameraBackground;
        private CameraClearFlags _initialClearFlags;
        private Color _initialSkyTint;
        private Color _initialSkyGroundColor;
        private bool _hasSkyTint;
        private bool _initialEnvironmentCaptured;

        // Клон skybox-материала, чтобы не пачкать ассет в сцене.
        private Material _skyboxInstance;
        private Material _originalSkybox;

        /// <summary>Объекты, созданные режиссёром (только их можно удалять через clear_arena).</summary>
        public IReadOnlyList<GameObject> SpawnedObjects
        {
            get
            {
                PruneDestroyed();
                return _spawned;
            }
        }

        public int SpawnedCount
        {
            get
            {
                PruneDestroyed();
                return _spawned.Count;
            }
        }

        public bool HasSpawnedObjects => SpawnedCount > 0;

        private void Awake()
        {
            _initialGravity = Physics.gravity;
            EnsureSceneReferences();     // ищет свет/камеру и снимает исходное окружение
            PrepareSkybox();             // клонирует skybox, чтобы не портить ассет
            CaptureInitialEnvironment(); // пере-захват уже по клону skybox
        }

        // ---------------------------------------------------------------------
        //  Точка входа: выполнение ответа режиссёра
        // ---------------------------------------------------------------------

        /// <summary>Выполняет команду режиссёра. Возвращает краткое описание для UI/лога.</summary>
        public string Execute(DirectorResponse response)
        {
            if (response == null) return "пустой ответ режиссёра";

            // Идемпотентно: на случай, если ответ собрали вручную, без TryParse/Normalize.
            response.Normalize();

            switch (response.Action)
            {
                case DirectorAction.SpawnPrimitives:
                    return SpawnPrimitives(response.Count, response.Shape, response.Color);

                case DirectorAction.ChangeEnvironment:
                    return ChangeEnvironment(response.Color, response.Intensity);

                case DirectorAction.ChangeGravity:
                    return ChangeGravity(response.Intensity);

                case DirectorAction.ClearArena:
                    return ClearArena();

                case DirectorAction.ChaosEvent:
                    return ChaosEvent(response.Intensity);

                default:
                    return string.Empty;
            }
        }

        // ---------------------------------------------------------------------
        //  spawn_primitives
        // ---------------------------------------------------------------------

        /// <summary>Создаёт count примитивов shape цвета color в случайных точках зоны спавна.</summary>
        public string SpawnPrimitives(int count, SpawnShape shape, Color color)
        {
            count = Mathf.Clamp(count, DirectorResponse.MinCount, DirectorResponse.MaxCount);

            PruneDestroyed();
            int allowed = Mathf.Max(0, maxTotalObjects - _spawned.Count);
            int toSpawn = Mathf.Min(count, allowed);

            if (toSpawn <= 0)
            {
                Debug.LogWarning("[WorldManipulator] Достигнут лимит объектов (" + maxTotalObjects + "). Сначала выполните clear_arena.");
                return "не спавню: достигнут лимит " + maxTotalObjects + " объектов";
            }

            if (!TryGetSpawnArea(out Vector3 center, out Vector3 size))
            {
                Debug.LogWarning("[WorldManipulator] Не задана зона спавна (spawnCenter/spawnSize или spawnVolume).");
                return "не спавню: не задана зона спавна";
            }

            PrimitiveType primitive = ToPrimitive(shape);
            for (int i = 0; i < toSpawn; i++)
            {
                Vector3 position = PickSpawnPoint(center, size);
                CreatePrimitiveObject(primitive, position, color, shape, _spawnCounter++);
            }

            return "спавн " + toSpawn + " × " + DirectorResponse.ShapeToName(shape) + ", цвет " + Hex(color);
        }

        private void CreatePrimitiveObject(PrimitiveType primitive, Vector3 position, Color color, SpawnShape shape, int index)
        {
            var go = GameObject.CreatePrimitive(primitive);
            go.name = "AI_" + DirectorResponse.ShapeToName(shape) + "_" + index.ToString("00");
            go.transform.SetPositionAndRotation(position, Random.rotation);
            go.transform.localScale = Vector3.one * Mathf.Max(0.05f, Random.Range(scaleRange.x, scaleRange.y));

            var body = go.AddComponent<Rigidbody>();
            body.mass = objectMass;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.maxAngularVelocity = 30f;

            var material = CreateColorMaterial(color);
            if (material != null)
            {
                var renderer = go.GetComponent<Renderer>();
                if (renderer != null) renderer.sharedMaterial = material;
                _spawnedMaterials[go] = material;
            }

            _spawned.Add(go);
        }

        private Vector3 PickSpawnPoint(Vector3 center, Vector3 size)
        {
            Vector3 point = center;
            for (int attempt = 0; attempt < 12; attempt++)
            {
                point = center + new Vector3(
                    Random.Range(-0.5f, 0.5f) * size.x,
                    Random.Range(-0.5f, 0.5f) * size.y,
                    Random.Range(-0.5f, 0.5f) * size.z);

                if (minDistanceFromPlayer <= 0f || playerTransform == null) break;
                float minSqr = minDistanceFromPlayer * minDistanceFromPlayer;
                if ((point - playerTransform.position).sqrMagnitude >= minSqr) break;
            }
            return point;
        }

        private bool TryGetSpawnArea(out Vector3 center, out Vector3 size)
        {
            if (spawnVolume != null)
            {
                Bounds bounds = spawnVolume.bounds;
                center = bounds.center;
                size = bounds.size;
            }
            else
            {
                center = spawnCenter;
                size = spawnSize;
            }

            return size.x > 0f && size.y > 0f && size.z > 0f;
        }

        private static PrimitiveType ToPrimitive(SpawnShape shape)
        {
            switch (shape)
            {
                case SpawnShape.Sphere: return PrimitiveType.Sphere;
                case SpawnShape.Cylinder: return PrimitiveType.Cylinder;
                default: return PrimitiveType.Cube;
            }
        }

        /// <summary>Свежий материал под цвет: URP Lit (_BaseColor), Built-in Standard (_Color) или что найдётся.</summary>
        private Material CreateColorMaterial(Color color)
        {
            Shader shader = GetLitShader();
            if (shader == null) return null;

            var material = new Material(shader) { name = "AI_Material" };

            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color); // URP
            if (material.HasProperty("_Color")) material.SetColor("_Color", color);          // Built-in
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0.65f);
            if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", 0.65f);

            if (emissionStrength > 0f && material.HasProperty("_EmissionColor"))
            {
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", color * emissionStrength);
            }

            return material;
        }

        private static Shader GetLitShader()
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit"); // URP
            if (shader == null) shader = Shader.Find("HDRP/Lit");          // HDRP
            if (shader == null) shader = Shader.Find("Standard");         // Built-in
            if (shader == null) shader = Shader.Find("Legacy Shaders/Diffuse");
            if (shader == null) shader = Shader.Find("Sprites/Default");

            if (shader == null)
            {
                Debug.LogError("[WorldManipulator] Не найден ни один Lit-шейдер. Проверьте рендер-пайплайн (Built-in / URP).");
            }
            return shader;
        }

        // ---------------------------------------------------------------------
        //  change_environment
        // ---------------------------------------------------------------------

        /// <summary>
        /// Перекрашивает основной Directional Light, фон камеры, skybox и ambient light.
        /// intensity — множитель яркости света (0 — блэкаут, 1 — как в сцене, до 6).
        /// </summary>
        public string ChangeEnvironment(Color color, float intensity)
        {
            EnsureSceneReferences();

            float lightMultiplier = Mathf.Clamp(intensity, 0f, 6f);
            string result;

            if (directionalLight != null)
            {
                directionalLight.color = color;
                directionalLight.intensity = Mathf.Max(0f, _initialLightIntensity * lightMultiplier);
                result = "свет " + Hex(color) + " ×" + F(lightMultiplier);
            }
            else
            {
                Debug.LogWarning("[WorldManipulator] Directional Light не найден — меняется только фон.");
                result = "фон " + Hex(color);
            }

            if (targetCamera != null)
            {
                targetCamera.backgroundColor = color;

                // Если небо не перекрашивается, включаем сплошной фон, чтобы цвет был виден.
                if (forceSolidColorFallback && targetCamera.clearFlags == CameraClearFlags.Skybox && !CanTintSkybox())
                {
                    targetCamera.clearFlags = CameraClearFlags.SolidColor;
                }
            }

            if (tintSkybox && RenderSettings.skybox != null)
            {
                Material sky = RenderSettings.skybox;
                if (sky.HasProperty("_SkyTint"))
                {
                    sky.SetColor("_SkyTint", color);
                    if (sky.HasProperty("_GroundColor")) sky.SetColor("_GroundColor", color * 0.55f);
                }
                else if (sky.HasProperty("_Tint"))
                {
                    sky.SetColor("_Tint", color);
                }
            }

            RenderSettings.ambientLight = Color.Lerp(RenderSettings.ambientLight, color, Mathf.Clamp01(ambientColorBlend));

            return result;
        }

        private bool CanTintSkybox()
        {
            Material sky = RenderSettings.skybox;
            if (sky == null) return false;
            return sky.HasProperty("_SkyTint") || sky.HasProperty("_Tint");
        }

        // ---------------------------------------------------------------------
        //  change_gravity
        // ---------------------------------------------------------------------

        /// <summary>Задаёт Physics.gravity = вниз × baseGravity × multiplier. Отрицательный multiplier переворачивает гравитацию.</summary>
        public string ChangeGravity(float multiplier)
        {
            multiplier = Mathf.Clamp(multiplier, -maxGravityMultiplier, maxGravityMultiplier);
            Physics.gravity = new Vector3(0f, -baseGravity * multiplier, 0f);
            WakeAllBodies();
            return "гравитация ×" + F(multiplier);
        }

        // ---------------------------------------------------------------------
        //  chaos_event
        // ---------------------------------------------------------------------

        /// <summary>
        /// Подбрасывает все созданные объекты вверх с силой intensity.
        /// Если арена пуста, режиссёр сначала создаёт несколько объектов, чтобы было что подбрасывать.
        /// </summary>
        public string ChaosEvent(float intensity)
        {
            float force = Mathf.Clamp(intensity <= 0f ? 8f : intensity, 1f, maxChaosForce);

            PruneDestroyed();
            if (_spawned.Count == 0)
            {
                int n = Mathf.Clamp(chaosSpawnIfEmpty, 1, DirectorResponse.MaxCount);
                SpawnPrimitives(n, SpawnShape.Cube, NeonPalette.RandomColor());
            }

            int launched = 0;
            for (int i = 0; i < _spawned.Count; i++)
            {
                GameObject go = _spawned[i];
                if (go == null) continue;

                Rigidbody body = go.GetComponent<Rigidbody>();
                if (body == null) continue;

                Vector3 direction = (Vector3.up + Random.insideUnitSphere * 0.45f).normalized;
                body.AddForce(direction * (force * body.mass), ForceMode.Impulse);
                body.AddTorque(Random.insideUnitSphere * (force * 0.15f * body.mass), ForceMode.Impulse);
                launched++;
            }

            return launched > 0
                ? "хаос! подброшено " + launched + " объектов, сила ×" + F(force)
                : "хаос! но подбрасывать нечего";
        }

        // ---------------------------------------------------------------------
        //  clear_arena
        // ---------------------------------------------------------------------

        /// <summary>Удаляет только объекты, созданные режиссёром (и их материалы).</summary>
        public string ClearArena()
        {
            int removed = 0;

            for (int i = 0; i < _spawned.Count; i++)
            {
                GameObject go = _spawned[i];
                if (go != null)
                {
                    Destroy(go);
                    removed++;
                }
            }

            foreach (var pair in _spawnedMaterials)
            {
                if (pair.Value != null) Destroy(pair.Value);
            }

            _spawned.Clear();
            _spawnedMaterials.Clear();
            _spawnCounter = 0;

            return removed > 0
                ? "арена очищена: удалено " + removed + " объектов"
                : "арена уже пуста";
        }

        /// <summary>Сбрасывает арену, гравитацию, свет, фон и ambient к состоянию на старте сцены.</summary>
        public void ResetWorld()
        {
            ClearArena();

            Physics.gravity = _initialGravity;
            WakeAllBodies();

            if (directionalLight != null)
            {
                directionalLight.color = _initialLightColor;
                directionalLight.intensity = _initialLightIntensity;
            }

            RenderSettings.ambientLight = _initialAmbient;

            if (targetCamera != null)
            {
                targetCamera.backgroundColor = _initialCameraBackground;
                targetCamera.clearFlags = _initialClearFlags;
            }

            if (_skyboxInstance != null && _hasSkyTint)
            {
                _skyboxInstance.SetColor("_SkyTint", _initialSkyTint);
                if (_skyboxInstance.HasProperty("_GroundColor")) _skyboxInstance.SetColor("_GroundColor", _initialSkyGroundColor);
            }
        }

        // ---------------------------------------------------------------------
        //  Служебное
        // ---------------------------------------------------------------------

        private void EnsureSceneReferences()
        {
            if (directionalLight == null) directionalLight = RenderSettings.sun;

            if (directionalLight == null)
            {
                Light[] lights = FindObjectsByType<Light>(FindObjectsSortMode.None);
                for (int i = 0; i < lights.Length; i++)
                {
                    if (lights[i].type == LightType.Directional)
                    {
                        directionalLight = lights[i];
                        break;
                    }
                }
                if (directionalLight == null && lights.Length > 0) directionalLight = lights[0];
            }

            if (targetCamera == null) targetCamera = Camera.main;
            if (targetCamera == null) targetCamera = FindFirstObjectByType<Camera>();
            if (playerTransform == null && targetCamera != null) playerTransform = targetCamera.transform;

            // Если свет/камера нашлись не сразу (позже Awake), захватываем исходное окружение сейчас.
            if (!_initialEnvironmentCaptured) CaptureInitialEnvironment();
        }

        /// <summary>Клонирует skybox-материал, чтобы перекраска не портила ассет сцены.</summary>
        private void PrepareSkybox()
        {
            Material sky = RenderSettings.skybox;
            if (sky == null) return;

            _originalSkybox = sky;
            _skyboxInstance = new Material(sky) { name = sky.name + " (AI Instance)" };
            RenderSettings.skybox = _skyboxInstance;
        }

        private void CaptureInitialEnvironment()
        {
            _initialEnvironmentCaptured = true;

            if (directionalLight != null)
            {
                _initialLightColor = directionalLight.color;
                _initialLightIntensity = directionalLight.intensity;
            }

            _initialAmbient = RenderSettings.ambientLight;

            if (targetCamera != null)
            {
                _initialCameraBackground = targetCamera.backgroundColor;
                _initialClearFlags = targetCamera.clearFlags;
            }

            Material sky = RenderSettings.skybox;
            if (sky != null && sky.HasProperty("_SkyTint"))
            {
                _hasSkyTint = true;
                _initialSkyTint = sky.GetColor("_SkyTint");
                if (sky.HasProperty("_GroundColor")) _initialSkyGroundColor = sky.GetColor("_GroundColor");
            }
        }

        private void WakeAllBodies()
        {
            Rigidbody[] bodies = FindObjectsByType<Rigidbody>(FindObjectsSortMode.None);
            for (int i = 0; i < bodies.Length; i++)
            {
                if (bodies[i] != null) bodies[i].WakeUp();
            }
        }

        private void PruneDestroyed()
        {
            for (int i = _spawned.Count - 1; i >= 0; i--)
            {
                GameObject go = _spawned[i];
                if (go == null)
                {
                    if (_spawnedMaterials.TryGetValue(go, out Material material) && material != null)
                    {
                        Destroy(material);
                    }
                    _spawned.RemoveAt(i);
                    _spawnedMaterials.Remove(go);
                }
            }
        }

        private static string Hex(Color color) => "#" + ColorUtility.ToHtmlStringRGB(color);

        private static string F(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);

        private void OnDestroy()
        {
            foreach (var pair in _spawnedMaterials)
            {
                if (pair.Value == null) continue;
                if (Application.isPlaying) Destroy(pair.Value);
                else DestroyImmediate(pair.Value);
            }
            _spawnedMaterials.Clear();
            _spawned.Clear();

            if (_skyboxInstance != null)
            {
                if (RenderSettings.skybox == _skyboxInstance) RenderSettings.skybox = _originalSkybox;
                if (Application.isPlaying) Destroy(_skyboxInstance);
                else DestroyImmediate(_skyboxInstance);
                _skyboxInstance = null;
            }
        }
    }
}