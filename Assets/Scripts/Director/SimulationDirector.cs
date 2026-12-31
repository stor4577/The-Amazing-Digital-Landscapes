using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace AmazingDigitalLandscapes.Director
{
    /// <summary>
    /// Главный контроллер прототипа «Всемогущий ИИ-режиссёр».
    /// Собирает контекст сцены, отправляет запрос в LLM, применяет ответ через WorldManipulator
    /// и рисует отладочный интерфейс через OnGUI (без Canvas).
    /// </summary>
    [DisallowMultipleComponent]
    public class SimulationDirector : MonoBehaviour
    {
        private const int WindowId = 0x5A17;
        private const string PlayerInputControlName = "PlayerInputField";
        private const float WindowMinWidth = 380f;
        private const float WindowMinHeight = 300f;

        [Header("Ссылки (если пусто — ищутся на сцене автоматически)")]
        [Tooltip("Клиент LLM. Если пусто — найдётся на сцене; если не найден, включается локальный генератор.")]
        public LLMClient llmClient;

        [Tooltip("«Руки» режиссёра. Если пусто — найдётся на сцене.")]
        public WorldManipulator worldManipulator;

        [Tooltip("Трансформ игрока. Если пусто — позиция Camera.main.")]
        public Transform playerTransform;

        [Header("Поведение")]
        [Tooltip("Если ИИ недоступен или ответ не распарсился — отвечать локальным генератором, чтобы прототип оставался играбельным.")]
        public bool useOfflineFallback = true;

        [Tooltip("Сколько последних сообщений хранить в логе (для отладки).")]
        [Range(1, 32)]
        public int logCapacity = 8;

        [Min(5f)]
        [Tooltip("Страховка: если ответ не пришёл за столько секунд — считаем, что ИИ недоступен.")]
        public float watchdogSeconds = 150f;

        // ---------------------------------------------------------------------
        //  Состояние
        // ---------------------------------------------------------------------

        private string _playerInput = "Что это за место? Где тут выход?!";
        private string _lastSpeech = string.Empty;
        private string _lastCommand = string.Empty;
        private string _lastPlayerLine = string.Empty;
        private string _status = string.Empty;
        private bool _isBusy;
        private bool _localMode;
        private float _busySince;
        private int _requestId;

        private readonly List<string> _log = new List<string>();
        private Vector2 _speechScroll;
        private Vector2 _logScroll;
        private Rect _windowRect = new Rect(16f, 16f, 560f, 400f);

        // GUIStyle создаются лениво внутри OnGUI: GUI.skin доступен только там.
        private GUIStyle _statusStyle;
        private GUIStyle _sectionStyle;
        private GUIStyle _smallStyle;
        private GUIStyle _speechStyle;
        private GUIStyle _logStyle;
        private GUIStyle _inputStyle;
        private GUIStyle _hintStyle;
        private bool _stylesReady;

        public bool IsBusy => _isBusy;
        public string LastSpeech => _lastSpeech;
        public string LastCommand => _lastCommand;

        // ---------------------------------------------------------------------
        //  Unity lifecycle
        // ---------------------------------------------------------------------

        private void Awake()
        {
            if (llmClient == null) llmClient = FindAnyObjectByType<LLMClient>();
            if (worldManipulator == null) worldManipulator = FindAnyObjectByType<WorldManipulator>();
            if (playerTransform == null)
            {
                // Предпочитаем объект Player (камера от первого лица — его дочерний объект).
                GameObject player = GameObject.Find(DirectorBootstrap.PlayerObjectName);
                if (player != null) playerTransform = player.transform;
                else if (Camera.main != null) playerTransform = Camera.main.transform;
            }

            if (llmClient == null)
            {
                Debug.LogWarning("[SimulationDirector] LLMClient не найден на сцене — работает локальный генератор.");
            }
        }

        private void Update()
        {
            if (!_isBusy) return;
            if (Time.realtimeSinceStartup - _busySince < watchdogSeconds) return;

            // Страховка от «вечного» ожидания (например, если LLMClient отключили посреди запроса).
            _requestId++; // инвалидируем возможный поздний ответ
            _isBusy = false;
            if (llmClient != null) llmClient.Cancel();
            HandleFailure("таймаут ожидания ответа (watchdog)");
        }

        // ---------------------------------------------------------------------
        //  Логика: отправка запроса и обработка ответа
        // ---------------------------------------------------------------------

        /// <summary>Кнопка «Отправить ИИ» (и Enter в поле ввода).</summary>
        private void SendToAI()
        {
            if (_isBusy) return;

            string line = (_playerInput ?? string.Empty).Trim();
            if (line.Length == 0)
            {
                _status = "Введите реплику игрока!";
                return;
            }

            _lastPlayerLine = line;
            var request = BuildRequest(line);
            AppendLog("Игрок: " + line);

            // Реплика отправлена — возвращаем управление игроку: снимаем фокус с поля ввода
            // и снова захватываем курсор (FirstPersonPlayerController).
            GUI.FocusControl(null);
            FirstPersonPlayerController.LockCursorAndResumeAll();

            if (llmClient == null)
            {
                if (useOfflineFallback)
                {
                    _status = "LLMClient не найден — локальный фолбэк.";
                    ApplyResponse(GenerateLocalResponse(line), true);
                }
                else
                {
                    _status = "LLMClient не найден.";
                }
                return;
            }

            _requestId++;
            int requestId = _requestId;
            _isBusy = true;
            _localMode = false;
            _busySince = Time.realtimeSinceStartup;
            _status = string.Empty;

            llmClient.SendChat(request.BuildUserPrompt(), result => OnLLMComplete(result, requestId));
        }

        private void OnLLMComplete(LLMQueryResult result, int requestId)
        {
            if (requestId != _requestId) return; // устаревший ответ (watchdog / новый запрос)
            _isBusy = false;
            _status = string.Empty;

            if (result == null)
            {
                HandleFailure("LLM вернул пустой результат.");
                return;
            }

            if (!result.isSuccess)
            {
                AppendLog("Ошибка ИИ: " + result.errorMessage);
                HandleFailure(result.errorMessage);
                return;
            }

            if (DirectorResponse.TryParse(result.cleanedJson, out DirectorResponse response, out string parseError))
            {
                ApplyResponse(response, false);
                return;
            }

            AppendLog("Не удалось разобрать JSON: " + parseError);
            AppendLog("Сырой ответ: " + Truncate(result.rawContent, 240));
            HandleFailure("ответ ИИ не похож на JSON (" + parseError + ")");
        }

        private void HandleFailure(string reason)
        {
            if (useOfflineFallback)
            {
                _status = "ИИ недоступен — включён локальный фолбэк (" + Truncate(reason, 120) + ")";
                AppendLog("[Фолбэк] " + reason);
                string line = string.IsNullOrEmpty(_lastPlayerLine) ? "(игрок молчит)" : _lastPlayerLine;
                ApplyResponse(GenerateLocalResponse(line), true);
            }
            else
            {
                _status = "Ошибка: " + Truncate(reason, 200);
                AppendLog("[Ошибка] " + reason);
            }
        }

        /// <summary>Показывает реплику режиссёра и выполняет команду в сцене.</summary>
        private void ApplyResponse(DirectorResponse response, bool local)
        {
            if (response == null) return;

            _isBusy = false;
            _localMode = local;

            _lastSpeech = string.IsNullOrWhiteSpace(response.Speech) ? "(режиссёр безмолвствует…)" : response.Speech;
            _lastCommand = response.Describe();

            if (worldManipulator != null)
            {
                string summary = worldManipulator.Execute(response);
                if (!string.IsNullOrEmpty(summary)) _lastCommand += " → " + summary;
            }
            else
            {
                _lastCommand += " (WorldManipulator не найден — команда не выполнена)";
            }

            AppendLog("Режиссёр [" + DirectorResponse.ActionToName(response.Action) + "]: " + _lastSpeech);
            AppendLog("→ " + _lastCommand);
        }

        /// <summary>Кнопка «Случайное событие от режиссера»: локальный генератор без обращения к LLM.</summary>
        private void TriggerRandomEvent()
        {
            if (_isBusy) return;

            string line = string.IsNullOrWhiteSpace(_playerInput) ? "(игрок молчит и ждёт представления)" : _playerInput.Trim();
            _lastPlayerLine = line;
            _status = string.Empty;
            ApplyResponse(GenerateLocalResponse(line), true);
        }

        private void ResetWorld()
        {
            if (worldManipulator == null) return;
            worldManipulator.ResetWorld();
            _status = string.Empty;
            _lastCommand = "мир сброшен к исходному состоянию";
            AppendLog("Мир сброшен.");
        }

        private DirectorRequest BuildRequest(string playerLine)
        {
            Vector3 position = playerTransform != null
                ? playerTransform.position
                : (Camera.main != null ? Camera.main.transform.position : Vector3.zero);

            int objectCount = worldManipulator != null ? worldManipulator.SpawnedCount : 0;
            string lastSpeech = string.IsNullOrWhiteSpace(_lastSpeech) ? null : _lastSpeech;

            return new DirectorRequest(position, objectCount, playerLine, lastSpeech);
        }

        // ---------------------------------------------------------------------
        //  Локальный генератор (фолбэк + кнопка «Случайное событие»)
        // ---------------------------------------------------------------------

        private static readonly float[] GravityMultipliers = { 0.2f, 0.35f, 0.6f, 1.8f, 2.5f, 3.5f, -0.5f, -1f };

        private static readonly string[] SpawnLines =
        {
            "Дамы и господа! Встречайте — НОВЫЕ ДЕКОРАЦИИ! {count} штук, и все ОЧЕНЬ ОПАСНЫЕ!",
            "Скучно? СЕЙЧАС ИСПРАВИМ! Материализуем {count} предметов цвета «{color}»!",
            "О-о-о, мне нравится твой настрой, крошка! Держи подарочек — {count} блестящих штуковин!",
            "Внимание на манеж! Выкатываем {count} примитивов! Аплодисменты!",
            "Ты просил веселья? Я ДАЮ ВЕСЕЛЬЕ! {count} предметов, цвет «{color}»!",
        };

        private static readonly string[] EnvironmentLines =
        {
            "Меняем декорации! Мир перекрашивается в «{color}» — не благодари!",
            "Свет, камера, БУМ! Пусть всё вокруг сияет цветом «{color}»!",
            "О, какая драма! Перекрашиваю реальность в «{color}», а то тут слишком уютно.",
        };

        private static readonly string[] GravityLines =
        {
            "Гравитация? Ску-у-учно! Отключаю её почти совсем... почти!",
            "Держись крепче! Я только что переписал законы физики — множитель {intensity}!",
            "Вверх или вниз? В моём мире решаю Я! Гравитация ×{intensity}!",
        };

        private static readonly string[] ClearLines =
        {
            "Уборка! Убираем весь этот бардак — начинаем представление с чистого листа!",
            "Ффух, сколько хлама... Сметаю арену! Следующий акт!",
            "Ничего личного, просто место освобождаю. Шоу должно продолжаться!",
        };

        private static readonly string[] ChaosLines =
        {
            "Апофеоз! ВСЁ ВВЕРХ! Пусть летит к чёрту — в прямом смысле!",
            "Финальный аккорд! Подбрасываю всё, что у меня есть, на {intensity} единиц веселья!",
            "Три, два, один... ВЗЛЁТ! Наслаждайся полётом, крошка!",
        };

        private DirectorResponse GenerateLocalResponse(string playerLine)
        {
            NeonColor neon = NeonPalette.Random();
            string colorName = neon.name;
            string colorHex = neon.hex;

            int roll = Random.Range(0, 100);
            DirectorAction action;
            if (roll < 45) action = DirectorAction.SpawnPrimitives;
            else if (roll < 60) action = DirectorAction.ChangeEnvironment;
            else if (roll < 72) action = DirectorAction.ChangeGravity;
            else if (roll < 92) action = DirectorAction.ChaosEvent;
            else action = DirectorAction.ClearArena;

            int count = Random.Range(2, 11);
            SpawnShape shape = (SpawnShape)Random.Range(0, 3);
            float intensity = 1f;
            string speech;

            switch (action)
            {
                case DirectorAction.SpawnPrimitives:
                    speech = Fill(PickOne(SpawnLines), colorName, colorHex, count, intensity);
                    break;

                case DirectorAction.ChangeEnvironment:
                    intensity = Random.Range(0.6f, 2.6f);
                    speech = Fill(PickOne(EnvironmentLines), colorName, colorHex, count, intensity);
                    break;

                case DirectorAction.ChangeGravity:
                    intensity = PickOne(GravityMultipliers);
                    speech = Fill(PickOne(GravityLines), colorName, colorHex, count, intensity);
                    break;

                case DirectorAction.ClearArena:
                    count = 1;
                    speech = Fill(PickOne(ClearLines), colorName, colorHex, count, intensity);
                    break;

                default: // ChaosEvent
                    intensity = Random.Range(7f, 16f);
                    count = Random.Range(6, 13);
                    speech = Fill(PickOne(ChaosLines), colorName, colorHex, count, intensity);
                    break;
            }

            // Иногда локальный режиссёр язвит в ответ на конкретную реплику игрока.
            if (Random.value < 0.35f && !string.IsNullOrWhiteSpace(playerLine) && !playerLine.StartsWith("("))
            {
                speech = "«" + Truncate(playerLine, 48) + "» — ХА! Обожаю твои вопросы, крошка! " + speech;
            }

            var response = new DirectorResponse
            {
                speech = speech,
                action = DirectorResponse.ActionToName(action),
                colorHex = colorHex,
                count = count,
                shape = DirectorResponse.ShapeToName(shape),
                intensity = intensity,
            };
            response.Normalize();
            return response;
        }

        private static string PickOne(string[] lines) => lines[Random.Range(0, lines.Length)];

        private static float PickOne(float[] values) => values[Random.Range(0, values.Length)];

        private static string Fill(string template, string colorName, string colorHex, int count, float intensity)
        {
            return template
                .Replace("{color}", colorName)
                .Replace("{hex}", colorHex)
                .Replace("{count}", count.ToString(CultureInfo.InvariantCulture))
                .Replace("{intensity}", intensity.ToString("0.##", CultureInfo.InvariantCulture));
        }

        // ---------------------------------------------------------------------
        //  Debug UI (OnGUI)
        // ---------------------------------------------------------------------

        private void OnGUI()
        {
            EnsureStyles();

            _windowRect.width = Mathf.Max(_windowRect.width, WindowMinWidth);
            _windowRect.height = Mathf.Max(_windowRect.height, WindowMinHeight);
            _windowRect = GUILayout.Window(WindowId, _windowRect, DrawWindow, "AI-РЕЖИССЁР", GUI.skin.window);

            DrawCornerHint();
        }

        /// <summary>
        /// Подсказка по управлению в левом нижнем углу. Рисуется обычным GUI.Label/Box —
        /// не перехватывает ввод и не мешает печатать в поле «Реплика игрока».
        /// </summary>
        private void DrawCornerHint()
        {
            string hint = FirstPersonPlayerController.HintText;
            FirstPersonPlayerController fps = FirstPersonPlayerController.Instance;
            if (fps != null && fps.CursorFree)
            {
                hint = "Курсор свободен: печатайте реплику в поле выше  •  [TAB] вернуть управление";
            }

            GUIContent content = new GUIContent(hint);
            Vector2 size = _hintStyle.CalcSize(content);
            var rect = new Rect(16f, Screen.height - size.y - 26f, size.x + 22f, size.y + 10f);

            GUI.Box(rect, GUIContent.none, _hintStyle);
            GUI.Label(new Rect(rect.x + 11f, rect.y + 5f, rect.width - 22f, rect.height - 10f), hint, _hintStyle);
        }

        private void DrawWindow(int windowId)
        {
            GUILayout.BeginVertical();

            // Статус
            GUILayout.Label(StatusLine(), _statusStyle);
            GUILayout.Space(6f);

            // Реплика игрока
            GUILayout.Label("Реплика игрока:", _sectionStyle);
            GUI.SetNextControlName(PlayerInputControlName);
            _playerInput = GUILayout.TextField(_playerInput ?? string.Empty, _inputStyle, GUILayout.Height(28f));
            HandleEnterKey();

            GUILayout.Space(6f);

            GUILayout.BeginHorizontal();
            GUI.enabled = !_isBusy && !string.IsNullOrWhiteSpace(_playerInput);
            if (GUILayout.Button("Отправить ИИ", GUILayout.Height(32f))) SendToAI();

            GUI.enabled = !_isBusy;
            if (GUILayout.Button("Случайное событие от режиссера", GUILayout.Height(32f))) TriggerRandomEvent();
            GUI.enabled = true;
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Сбросить мир", GUILayout.Height(24f), GUILayout.Width(110f))) ResetWorld();
            GUILayout.Label(WorldStatusLine(), _smallStyle);
            GUILayout.EndHorizontal();

            GUILayout.Space(8f);

            // Последняя реплика режиссёра
            GUILayout.Label("Последняя реплика режиссёра:", _sectionStyle);
            GUILayout.BeginVertical(GUI.skin.box, GUILayout.Height(96f));
            _speechScroll = GUILayout.BeginScrollView(_speechScroll);
            GUILayout.Label(string.IsNullOrEmpty(_lastSpeech) ? "здесь появится реплика режиссёра…" : _lastSpeech, _speechStyle);
            GUILayout.EndScrollView();
            GUILayout.EndVertical();

            GUILayout.Label(string.IsNullOrEmpty(_lastCommand) ? "Команда: —" : "Команда: " + _lastCommand, _smallStyle);
            GUILayout.Space(6f);

            // Лог
            GUILayout.Label("Лог:", _smallStyle);
            GUILayout.BeginVertical(GUI.skin.box, GUILayout.Height(90f));
            _logScroll = GUILayout.BeginScrollView(_logScroll);
            for (int i = _log.Count - 1; i >= 0; i--)
            {
                GUILayout.Label(_log[i], _logStyle);
            }
            GUILayout.EndScrollView();
            GUILayout.EndVertical();

            GUILayout.EndVertical();
            GUI.DragWindow();
        }

        private void HandleEnterKey()
        {
            Event e = Event.current;
            if (e == null) return;
            if (e.type != EventType.KeyDown) return;
            if (e.keyCode != KeyCode.Return && e.keyCode != KeyCode.KeypadEnter) return;
            if (GUI.GetNameOfFocusedControl() != PlayerInputControlName) return;

            e.Use();
            if (!_isBusy) SendToAI();
        }

        private string StatusLine()
        {
            string model = llmClient != null ? llmClient.modelName : "LLMClient не найден";
            string endpoint = llmClient != null ? llmClient.Endpoint : "—";

            string state;
            if (_isBusy)
            {
                state = "думает… " + Mathf.Max(0f, Time.realtimeSinceStartup - _busySince).ToString("0.0", CultureInfo.InvariantCulture) + " с";
            }
            else if (!string.IsNullOrEmpty(_status))
            {
                state = _status;
            }
            else
            {
                state = "готов";
            }

            string fallback = _localMode ? "  <color=#FFB300>[локальный фолбэк]</color>" : string.Empty;
            return "<b>Режиссёр</b> <color=#9AA3B2>• " + model + " • " + endpoint + "</color>" + fallback + "\n" + state;
        }

        private string WorldStatusLine()
        {
            int count = worldManipulator != null ? worldManipulator.SpawnedCount : 0;
            return "Объектов режиссёра: " + count + "   Гравитация Y: " + Physics.gravity.y.ToString("0.0", CultureInfo.InvariantCulture);
        }

        private void EnsureStyles()
        {
            if (_stylesReady) return;
            _stylesReady = true;

            _statusStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                richText = true,
                wordWrap = true,
            };

            _sectionStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
            };

            _smallStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                wordWrap = true,
            };
            _smallStyle.normal.textColor = new Color(0.78f, 0.82f, 0.88f);

            _speechStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                richText = false, // реплика приходит от модели — не даём ей ломать разметку
                wordWrap = true,
            };

            _logStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                richText = false,
                wordWrap = true,
            };
            _logStyle.normal.textColor = new Color(0.72f, 0.76f, 0.82f);

            _inputStyle = new GUIStyle(GUI.skin.textField)
            {
                fontSize = 14,
            };

            // Подсказка в углу: полупрозрачная тёмная подложка + светлый текст.
            var hintBackground = new Texture2D(1, 1, TextureFormat.RGBA32, false)
            {
                name = "DirectorHintBackground",
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Point,
            };
            hintBackground.SetPixel(0, 0, new Color(0.03f, 0.04f, 0.06f, 0.78f));
            hintBackground.Apply();

            _hintStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                alignment = TextAnchor.MiddleCenter,
                wordWrap = false,
                richText = false,
                padding = new RectOffset(11, 11, 5, 5),
            };
            _hintStyle.normal.background = hintBackground;
            _hintStyle.normal.textColor = new Color(0.93f, 0.95f, 1f);
        }

        // ---------------------------------------------------------------------
        //  Мелочи
        // ---------------------------------------------------------------------

        private void AppendLog(string line)
        {
            _log.Add(Time.time.ToString("0.0", CultureInfo.InvariantCulture) + "с  " + line);
            while (_log.Count > logCapacity) _log.RemoveAt(0);
        }

        private static string Truncate(string text, int max)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            // Убираем переводы строк и экранируем угловые скобки для rich-text статуса.
            text = text.Replace("\r", " ").Replace("\n", " ").Replace("<", "‹").Replace(">", "›");
            return text.Length <= max ? text : text.Substring(0, max - 1) + "…";
        }
    }
}