using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace AmazingDigitalLandscapes.Director
{
    /// <summary>Команды, которые режиссёр может выполнить в сцене.</summary>
    public enum DirectorAction
    {
        /// <summary>Команда не распознана или отсутствует: выполняется только реплика.</summary>
        None = 0,

        /// <summary>Заспавнить count примитивов shape в случайных точках зоны спавна.</summary>
        SpawnPrimitives = 1,

        /// <summary>Перекрасить основной свет, небо и фон камеры в colorHex.</summary>
        ChangeEnvironment = 2,

        /// <summary>Задать множитель гравитации intensity.</summary>
        ChangeGravity = 3,

        /// <summary>Удалить все объекты, созданные режиссёром.</summary>
        ClearArena = 4,

        /// <summary>Подбросить все созданные объекты вверх с силой intensity.</summary>
        ChaosEvent = 5,
    }

    /// <summary>Тип примитива для спавна.</summary>
    public enum SpawnShape
    {
        Cube = 0,
        Sphere = 1,
        Cylinder = 2,
    }

    /// <summary>
    /// Позиция в JSON-совместимом виде: JsonUtility надёжно сериализует вложенные
    /// [Serializable]-структуры, в отличие от Vector3 в дженерик-контейнерах.
    /// </summary>
    [Serializable]
    public struct Vector3Data
    {
        public float x;
        public float y;
        public float z;

        public Vector3Data(float x, float y, float z)
        {
            this.x = x;
            this.y = y;
            this.z = z;
        }

        public Vector3Data(Vector3 v) : this(v.x, v.y, v.z) { }

        public Vector3 ToVector3() => new Vector3(x, y, z);

        public static Vector3Data From(Vector3 v) => new Vector3Data(v.x, v.y, v.z);
    }

    /// <summary>
    /// Контекст мира, который уходит модели вместе с репликой игрока.
    /// Собирается в SimulationDirector перед каждым запросом.
    /// </summary>
    [Serializable]
    public class DirectorRequest
    {
        /// <summary>Позиция игрока в мире.</summary>
        public Vector3Data playerPosition;

        /// <summary>Сколько объектов режиссёр уже создал в сцене.</summary>
        public int currentObjectCount;

        /// <summary>Последняя реплика игрока — именно на неё отвечает режиссёр.</summary>
        public string lastPlayerLine;

        /// <summary>Необязательно: последняя реплика режиссёра, чтобы сохранять образ шоумена.</summary>
        public string lastDirectorSpeech;

        public DirectorRequest() { }

        public DirectorRequest(Vector3 playerPosition, int currentObjectCount, string lastPlayerLine, string lastDirectorSpeech = null)
        {
            this.playerPosition = Vector3Data.From(playerPosition);
            this.currentObjectCount = currentObjectCount;
            this.lastPlayerLine = lastPlayerLine ?? string.Empty;
            this.lastDirectorSpeech = lastDirectorSpeech ?? string.Empty;
        }

        /// <summary>Компактный JSON контекста мира (без реплики игрока).</summary>
        public string BuildContextJson()
        {
            var sb = new StringBuilder(160);
            sb.Append("{\"playerPosition\":{");
            sb.Append("\"x\":").Append(F(playerPosition.x));
            sb.Append(",\"y\":").Append(F(playerPosition.y));
            sb.Append(",\"z\":").Append(F(playerPosition.z));
            sb.Append("},\"currentObjectCount\":").Append(Mathf.Max(0, currentObjectCount));

            if (!string.IsNullOrWhiteSpace(lastDirectorSpeech))
            {
                sb.Append(",\"lastDirectorSpeech\":\"").Append(EscapeJsonString(lastDirectorSpeech.Trim())).Append('"');
            }

            sb.Append('}');
            return sb.ToString();
        }

        /// <summary>Готовый user-промпт: контекст мира + реплика игрока + напоминание о формате ответа.</summary>
        public string BuildUserPrompt()
        {
            var sb = new StringBuilder(512);
            sb.AppendLine("WORLD CONTEXT (JSON):");
            sb.AppendLine(BuildContextJson());
            sb.AppendLine();
            sb.AppendLine("PLAYER LINE:");
            sb.AppendLine(string.IsNullOrWhiteSpace(lastPlayerLine) ? "(игрок молчит и ждёт представления)" : lastPlayerLine.Trim());
            sb.AppendLine();
            sb.AppendLine("Reply with ONE JSON object only — no markdown, no extra text. Use exactly this shape:");
            sb.AppendLine("{\"speech\":\"...\",\"action\":\"spawn_primitives\",\"colorHex\":\"#FF2E88\",\"count\":5,\"shape\":\"cube\",\"intensity\":1}");
            return sb.ToString();
        }

        public string ToJson() => JsonUtility.ToJson(this, true);

        private static string F(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);

        private static string EscapeJsonString(string value)
        {
            var sb = new StringBuilder(value.Length + 8);
            foreach (char c in value)
            {
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ') sb.Append(' ');
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// Ответ режиссёра. Строгий JSON-контракт, который требует systemPrompt:
    /// speech, action, colorHex, count, shape, intensity.
    /// </summary>
    [Serializable]
    public class DirectorResponse
    {
        public const int MinCount = 1;
        public const int MaxCount = 20;
        public const int DefaultCount = 5;
        public const string DefaultColorHex = "#00E5FF";
        public const float DefaultIntensity = 1f;

        /// <summary>Эксцентричная реплика шоумена для отображения в UI.</summary>
        public string speech;

        /// <summary>Имя команды: spawn_primitives / change_environment / change_gravity / clear_arena / chaos_event.</summary>
        public string action;

        /// <summary>Цвет окружения или объектов в формате #RRGGBB.</summary>
        public string colorHex;

        /// <summary>Количество объектов для спавна, 1..20.</summary>
        public int count;

        /// <summary>Тип примитива: cube / sphere / cylinder.</summary>
        public string shape;

        /// <summary>Сила/множитель: гравитация, физика, яркость света (зависит от action).</summary>
        public float intensity;

        // Производные поля — заполняются в Normalize(), JsonUtility их не трогает.
        [NonSerialized] private DirectorAction _action = DirectorAction.None;
        [NonSerialized] private SpawnShape _shape = SpawnShape.Cube;
        [NonSerialized] private Color _color = Color.magenta;

        public DirectorAction Action => _action;
        public SpawnShape Shape => _shape;
        public Color Color => _color;
        public string Speech => speech ?? string.Empty;
        public int Count => count;
        public float Intensity => intensity;
        public bool HasAction => _action != DirectorAction.None;

        /// <summary>
        /// Нормализует «сырые» значения: канонизирует строки, зажимает числа, подставляет дефолты.
        /// hadCount / hadIntensity=false означают, что модель вообще не прислала это поле —
        /// тогда ставится дефолт, а не ноль (ноль для гравитации — это валидная невесомость).
        /// </summary>
        public void Normalize(bool hadCount = true, bool hadIntensity = true)
        {
            speech = (speech ?? string.Empty).Trim();

            _action = ParseAction(action);
            action = ActionToName(_action);

            _shape = ParseShape(shape);
            shape = ShapeToName(_shape);

            colorHex = NormalizeHex(colorHex);
            _color = ParseColor(colorHex);

            count = hadCount ? Mathf.Clamp(count, MinCount, MaxCount) : DefaultCount;

            if (!hadIntensity || float.IsNaN(intensity) || float.IsInfinity(intensity))
            {
                intensity = DefaultIntensity;
            }
            intensity = Mathf.Clamp(intensity, -100f, 100f);
        }

        /// <summary>
        /// Разбирает ответ модели (уже очищенный LLMClient-ом) и нормализует поля.
        /// Возвращает false и текст ошибки, если из ответа нельзя извлечь ни реплику, ни команду.
        /// </summary>
        public static bool TryParse(string json, out DirectorResponse response, out string error)
        {
            response = null;
            error = null;

            if (string.IsNullOrWhiteSpace(json))
            {
                error = "пустой ответ модели";
                return false;
            }

            // Какие числовые поля модель реально прислала (и прислала числом):
            // если поля нет или в нём не число — подставим дефолт, а не ноль
            // (ноль для гравитации — это валидная невесомость, а не «забыли поле»).
            bool hadCount = TryExtractNumber(json, "count", out _);
            bool hadIntensity = TryExtractNumber(json, "intensity", out _);

            DirectorResponse parsed = null;
            try
            {
                parsed = JsonUtility.FromJson<DirectorResponse>(json);
            }
            catch (Exception e)
            {
                // JsonUtility падает на несовпадении типов ("count": "много") — пробуем мягкий разбор.
                Debug.LogWarning("[DirectorData] JsonUtility не смог разобрать ответ (" + e.GetType().Name + ": " + e.Message + "). Пробую мягкий разбор.");
            }

            if (parsed != null)
            {
                parsed.Normalize(hadCount, hadIntensity);

                // JsonUtility «проглатывает» ключи с другим регистром (Speech/Action) —
                // если ничего не распознали, пробуем мягкий регистронезависимый разбор.
                if (!parsed.HasAction && string.IsNullOrEmpty(parsed.Speech))
                {
                    var tolerant = TryParseTolerant(json);
                    if (tolerant != null)
                    {
                        tolerant.Normalize(hadCount, hadIntensity);
                        if (tolerant.HasAction || !string.IsNullOrEmpty(tolerant.Speech)) parsed = tolerant;
                    }
                }
            }
            else
            {
                parsed = TryParseTolerant(json);
                if (parsed != null) parsed.Normalize(hadCount, hadIntensity);
            }

            if (parsed == null || (!parsed.HasAction && string.IsNullOrEmpty(parsed.Speech)))
            {
                error = "в ответе нет ни реплики speech, ни известной команды action";
                return false;
            }

            response = parsed;
            return true;
        }

        public string ToJson() => JsonUtility.ToJson(this, true);

        /// <summary>Короткое человекочитаемое описание команды для UI и лога.</summary>
        public string Describe()
        {
            switch (_action)
            {
                case DirectorAction.SpawnPrimitives:
                    return "спавн " + count + " × " + shape + ", цвет " + colorHex;
                case DirectorAction.ChangeEnvironment:
                    return "окружение " + colorHex + ", свет ×" + F(intensity);
                case DirectorAction.ChangeGravity:
                    return "гравитация ×" + F(intensity);
                case DirectorAction.ClearArena:
                    return "очистка арены";
                case DirectorAction.ChaosEvent:
                    return "хаос-ивент, сила " + F(intensity);
                default:
                    return "без команды (только реплика)";
            }
        }

        // ---------------------------------------------------------------------
        //  Разбор и нормализация значений
        // ---------------------------------------------------------------------

        public static DirectorAction ParseAction(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return DirectorAction.None;

            string key = raw.Trim().ToLowerInvariant().Replace('-', '_').Replace(' ', '_');
            switch (key)
            {
                case "spawn_primitives":
                case "spawn_primitives_command":
                case "spawnprimitives":
                case "spawn":
                    return DirectorAction.SpawnPrimitives;

                case "change_environment":
                case "changeenvironment":
                case "change_env":
                case "environment":
                    return DirectorAction.ChangeEnvironment;

                case "change_gravity":
                case "changegravity":
                case "gravity":
                    return DirectorAction.ChangeGravity;

                case "clear_arena":
                case "cleararena":
                case "reset_arena":
                case "clear":
                    return DirectorAction.ClearArena;

                case "chaos_event":
                case "chaosevent":
                case "chaos":
                    return DirectorAction.ChaosEvent;

                default:
                    return DirectorAction.None;
            }
        }

        public static string ActionToName(DirectorAction action)
        {
            switch (action)
            {
                case DirectorAction.SpawnPrimitives: return "spawn_primitives";
                case DirectorAction.ChangeEnvironment: return "change_environment";
                case DirectorAction.ChangeGravity: return "change_gravity";
                case DirectorAction.ClearArena: return "clear_arena";
                case DirectorAction.ChaosEvent: return "chaos_event";
                default: return "none";
            }
        }

        public static SpawnShape ParseShape(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return SpawnShape.Cube;

            string key = raw.Trim().ToLowerInvariant();
            switch (key)
            {
                case "sphere":
                case "ball":
                case "orb":
                case "globe":
                    return SpawnShape.Sphere;

                case "cylinder":
                case "cyl":
                case "tube":
                case "pillar":
                    return SpawnShape.Cylinder;

                default:
                    return SpawnShape.Cube;
            }
        }

        public static string ShapeToName(SpawnShape shape)
        {
            switch (shape)
            {
                case SpawnShape.Sphere: return "sphere";
                case SpawnShape.Cylinder: return "cylinder";
                default: return "cube";
            }
        }

        /// <summary>Приводит HEX к каноническому виду #RRGGBB (принимает #RGB, RRGGBB, 0xRRGGBB, #RRGGBBAA).</summary>
        public static string NormalizeHex(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return DefaultColorHex;

            string s = raw.Trim();
            if (s.StartsWith("#")) s = s.Substring(1);
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s.Substring(2);
            s = s.Trim();

            if (s.Length == 3 && IsHex(s))
            {
                s = string.Concat(s[0], s[0], s[1], s[1], s[2], s[2]);
            }
            if (s.Length == 8 && IsHex(s)) s = s.Substring(0, 6); // альфа-канал отбрасываем

            if (s.Length != 6 || !IsHex(s)) return DefaultColorHex;
            return "#" + s.ToUpperInvariant();
        }

        public static Color ParseColor(string hex)
        {
            if (ColorUtility.TryParseHtmlString(hex, out Color color) && color.a > 0.001f)
            {
                color.a = 1f;
                return color;
            }
            return new Color(0f, 0.898f, 1f, 1f); // запасной #00E5FF
        }

        private static bool IsHex(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            foreach (char c in s)
            {
                bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!ok) return false;
            }
            return true;
        }

        private static string ExtractString(string json, string field)
        {
            var match = Regex.Match(json, "\"" + field + "\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!match.Success) return null;
            try { return Regex.Unescape(match.Groups[1].Value); }
            catch (Exception) { return match.Groups[1].Value; }
        }

        private static bool TryExtractNumber(string json, string field, out float value)
        {
            value = 0f;
            var match = Regex.Match(json, "\"" + field + "\"\\s*:\\s*(-?\\d+(?:\\.\\d+)?(?:[eE][+-]?\\d+)?)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!match.Success) return false;
            return float.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>Мягкий разбор по одному полю: спасает, когда JsonUtility споткнулся о тип одного значения.</summary>
        private static DirectorResponse TryParseTolerant(string json)
        {
            var r = new DirectorResponse();
            bool any = false;
            string s;

            if ((s = ExtractString(json, "speech")) != null) { r.speech = s; any = true; }
            if ((s = ExtractString(json, "action")) != null) { r.action = s; any = true; }
            if ((s = ExtractString(json, "colorHex")) != null) { r.colorHex = s; any = true; }
            if ((s = ExtractString(json, "shape")) != null) { r.shape = s; any = true; }

            if (TryExtractNumber(json, "count", out float countValue)) { r.count = Mathf.RoundToInt(countValue); any = true; }
            if (TryExtractNumber(json, "intensity", out float intensityValue)) { r.intensity = intensityValue; any = true; }

            return any ? r : null;
        }

        private static string F(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);
    }

    /// <summary>Неоновая палитра для локального генератора и хаос-ивентов.</summary>
    public readonly struct NeonColor
    {
        public readonly string name;
        public readonly string hex;
        public readonly Color color;

        public NeonColor(string name, string hex)
        {
            this.name = name;
            this.hex = hex;
            this.color = DirectorResponse.ParseColor(hex);
        }
    }

    public static class NeonPalette
    {
        private static readonly NeonColor[] Palette =
        {
            new NeonColor("неоново-розовый", "#FF2E88"),
            new NeonColor("электрический голубой", "#00E5FF"),
            new NeonColor("кислотный лайм", "#B6FF00"),
            new NeonColor("цирковой жёлтый", "#FFC400"),
            new NeonColor("ультрафиолет", "#7C4DFF"),
            new NeonColor("раскалённый оранжевый", "#FF6A00"),
            new NeonColor("мятный неон", "#00FF9D"),
            new NeonColor("алый", "#FF1744"),
        };

        public static NeonColor Random() => Palette[UnityEngine.Random.Range(0, Palette.Length)];

        public static string RandomHex() => Random().hex;

        public static Color RandomColor() => Random().color;
    }
}