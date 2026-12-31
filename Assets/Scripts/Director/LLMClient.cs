using System;
using System.Collections;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Networking;

namespace AmazingDigitalLandscapes.Director
{
    /// <summary>Результат одного запроса к LLM.</summary>
    public sealed class LLMQueryResult
    {
        public bool isSuccess;
        /// <summary>Ответ модели «как есть» (для лога/отладки).</summary>
        public string rawContent = string.Empty;
        /// <summary>Ответ после очистки — готов для DirectorResponse.TryParse.</summary>
        public string cleanedJson = string.Empty;
        public string errorMessage = string.Empty;
        public long httpStatusCode;
        public float elapsedSeconds;

        public static LLMQueryResult Success(string rawContent, string cleanedJson, long statusCode, float elapsedSeconds)
        {
            return new LLMQueryResult
            {
                isSuccess = true,
                rawContent = rawContent ?? string.Empty,
                cleanedJson = cleanedJson ?? string.Empty,
                httpStatusCode = statusCode,
                elapsedSeconds = elapsedSeconds,
            };
        }

        public static LLMQueryResult Failure(string errorMessage, long statusCode = 0L)
        {
            return new LLMQueryResult
            {
                isSuccess = false,
                errorMessage = errorMessage ?? "неизвестная ошибка",
                httpStatusCode = statusCode,
            };
        }
    }

    // ---------------------------------------------------------------------
    //  DTO OpenAI-совместимого chat/completions API
    // ---------------------------------------------------------------------

    [Serializable]
    public class ChatMessageDto
    {
        public string role;
        public string content;

        public ChatMessageDto() { }

        public ChatMessageDto(string role, string content)
        {
            this.role = role;
            this.content = content;
        }
    }

    [Serializable]
    internal class ChatCompletionRequestDto
    {
        public string model;
        public ChatMessageDto[] messages;
        public float temperature;
        public int max_tokens;
        public bool stream;
    }

    [Serializable]
    internal class ChatCompletionResponseDto
    {
        public ChatChoiceDto[] choices;
    }

    [Serializable]
    internal class ChatChoiceDto
    {
        public ChatMessageDto message;
    }

    [Serializable]
    internal class ApiErrorObjectDto
    {
        public ApiErrorDetailDto error;
    }

    [Serializable]
    internal class ApiErrorDetailDto
    {
        public string message;
        public string type;
    }

    [Serializable]
    internal class ApiErrorStringDto
    {
        public string error;
    }

    /// <summary>
    /// Универсальный асинхронный клиент OpenAI-совместимого chat/completions API.
    /// Подходит и для облачных API (OpenAI, OpenRouter, ...), и для локальных серверов
    /// (LM Studio, Ollama, llama.cpp server, vLLM, ...).
    /// </summary>
    [DisallowMultipleComponent]
    public class LLMClient : MonoBehaviour
    {
        // Значения по умолчанию — локальный Ollama (OpenAI-совместимый эндпоинт на :11434).
        // Ключ Ollama не проверяет, но поле не должно быть пустым — поэтому "ollama".
        public const string DefaultApiUrl = "http://localhost:11434/v1/chat/completions";
        public const string DefaultModelName = "qwen2.5:7b";
        public const string DefaultApiKey = "ollama";

        [Header("Endpoint (OpenAI-compatible)")]
        [Tooltip("Полный URL chat/completions. Можно указать только базу (http://localhost:11434 или http://localhost:11434/v1) — путь допишется автоматически.")]
        public string apiUrl = DefaultApiUrl;

        [Tooltip("API-ключ. Ollama его не проверяет, но поле не должно быть пустым: по умолчанию 'ollama'. Для LM Studio / llama.cpp подойдёт 'local', для облаков — реальный ключ.")]
        public string apiKey = DefaultApiKey;

        [Tooltip("Имя модели, как её отдаёт локальный сервер (Ollama: 'ollama list' или GET /v1/models). По умолчанию qwen2.5:7b.")]
        public string modelName = DefaultModelName;

        [Header("Параметры генерации")]
        [Range(0f, 2f)]
        [Tooltip("Температура: 0.8–1.0 — театральный хаос, 0.3–0.5 — предсказуемее.")]
        public float temperature = 0.9f;

        [Range(32, 4096)]
        [Tooltip("Лимит токенов ответа (max_tokens). Для короткого JSON обычно хватает 300–500.")]
        public int maxTokens = 400;

        [Min(1f)]
        [Tooltip("Таймаут запроса в секундах.")]
        public float timeoutSeconds = 90f;

        [Header("System prompt")]
        [TextArea(12, 40)]
        [Tooltip("Роль и контракт для модели. По умолчанию зашит театральный режиссёр-«Кейн».")]
        public string systemPrompt = DefaultSystemPrompt;

        private UnityWebRequest _activeRequest;
        private bool _cancelled;

        public bool IsBusy => _activeRequest != null;
        public string LastError { get; private set; } = string.Empty;

        /// <summary>Нормализованный endpoint: к голому хосту/базе дописывается /v1/chat/completions.</summary>
        public string Endpoint => ResolveEndpoint(apiUrl);

        // ---------------------------------------------------------------------
        //  Публичный API
        // ---------------------------------------------------------------------

        /// <summary>Отправляет реплику игрока с systemPrompt из инспектора.</summary>
        public void SendChat(string userContent, Action<LLMQueryResult> onComplete)
        {
            SendChat(systemPrompt, userContent, onComplete);
        }

        /// <summary>Отправляет запрос с произвольным system- и user-сообщением.</summary>
        public void SendChat(string systemContent, string userContent, Action<LLMQueryResult> onComplete)
        {
            if (IsBusy)
            {
                onComplete?.Invoke(LLMQueryResult.Failure("LLMClient уже выполняет запрос."));
                return;
            }

            if (string.IsNullOrWhiteSpace(userContent))
            {
                onComplete?.Invoke(LLMQueryResult.Failure("Пустой запрос."));
                return;
            }

            var payload = new ChatCompletionRequestDto
            {
                model = string.IsNullOrWhiteSpace(modelName) ? DefaultModelName : modelName.Trim(),
                messages = BuildMessages(systemContent, userContent),
                temperature = temperature,
                max_tokens = Mathf.Clamp(maxTokens, 32, 4096),
                stream = false,
            };

            string body = JsonUtility.ToJson(payload);
            string endpoint = Endpoint;

            _cancelled = false;
            LastError = string.Empty;

            var request = new UnityWebRequest(endpoint, UnityWebRequest.kHttpVerbPOST)
            {
                uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body)),
                downloadHandler = new DownloadHandlerBuffer(),
                timeout = timeoutSeconds > 0f ? Mathf.CeilToInt(timeoutSeconds) : 0,
            };
            request.SetRequestHeader("Content-Type", "application/json");
            request.SetRequestHeader("Accept", "application/json");
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                request.SetRequestHeader("Authorization", "Bearer " + apiKey.Trim());
            }

            _activeRequest = request;
            StartCoroutine(SendRoutine(request, onComplete));
        }

        /// <summary>Удобная обёртка: собирает промпт из DirectorRequest и отправляет его модели.</summary>
        public void SendDirectorRequest(DirectorRequest request, Action<LLMQueryResult> onComplete)
        {
            if (request == null)
            {
                onComplete?.Invoke(LLMQueryResult.Failure("Пустой DirectorRequest."));
                return;
            }
            SendChat(request.BuildUserPrompt(), onComplete);
        }

        /// <summary>Отменяет текущий запрос (колбэк получит ошибку «Запрос отменён»).</summary>
        public void Cancel()
        {
            var request = _activeRequest;
            if (request == null) return;
            _cancelled = true;
            request.Abort();
        }

        /// <summary>Приводит URL к полному адресу chat/completions.</summary>
        public static string ResolveEndpoint(string rawUrl)
        {
            string url = (rawUrl ?? string.Empty).Trim();
            if (url.Length == 0) url = DefaultApiUrl;

            while (url.EndsWith("/", StringComparison.Ordinal)) url = url.Substring(0, url.Length - 1);

            if (url.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)) return url;
            if (url.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)) return url + "/chat/completions";
            return url + "/v1/chat/completions";
        }

        // ---------------------------------------------------------------------
        //  Внутренняя кухня
        // ---------------------------------------------------------------------

        private IEnumerator SendRoutine(UnityWebRequest request, Action<LLMQueryResult> onComplete)
        {
            float startedAt = Time.realtimeSinceStartup;
            yield return request.SendWebRequest();
            float elapsed = Time.realtimeSinceStartup - startedAt;

            if (_activeRequest == request) _activeRequest = null;
            bool wasCancelled = _cancelled;
            _cancelled = false;

            long status = request.responseCode;
            string body = ReadBody(request);

            if (wasCancelled)
            {
                request.Dispose();
                onComplete?.Invoke(LLMQueryResult.Failure("Запрос отменён.", status));
                yield break;
            }

            if (request.result != UnityWebRequest.Result.Success)
            {
                string detail = DescribeFailure(status, body, request.error);
                LastError = detail;
                request.Dispose();
                onComplete?.Invoke(LLMQueryResult.Failure(detail, status));
                yield break;
            }

            string content;
            if (!TryExtractContent(body, out content))
            {
                string detail = DescribeFailure(status, body, "в ответе нет choices[0].message.content");
                LastError = detail;
                request.Dispose();
                onComplete?.Invoke(LLMQueryResult.Failure(detail, status));
                yield break;
            }

            string cleaned = JsonResponseCleaner.Clean(content);
            if (cleaned.Length == 0)
            {
                const string detail = "Модель ответила не JSON-объектом (в ответе нет фигурных скобок).";
                LastError = detail;
                request.Dispose();
                onComplete?.Invoke(LLMQueryResult.Failure(detail, status));
                yield break;
            }

            request.Dispose();
            onComplete?.Invoke(LLMQueryResult.Success(content, cleaned, status, elapsed));
        }

        private static ChatMessageDto[] BuildMessages(string systemContent, string userContent)
        {
            if (string.IsNullOrWhiteSpace(systemContent))
            {
                return new[] { new ChatMessageDto("user", userContent) };
            }

            return new[]
            {
                new ChatMessageDto("system", systemContent),
                new ChatMessageDto("user", userContent),
            };
        }

        private static string ReadBody(UnityWebRequest request)
        {
            var handler = request.downloadHandler;
            if (handler == null) return string.Empty;

            byte[] data = handler.data;
            if (data == null || data.Length == 0) return string.Empty;

            try { return Encoding.UTF8.GetString(data); }
            catch (Exception) { return handler.text ?? string.Empty; }
        }

        /// <summary>Достаёт content из choices[0].message.content; при нестандартной форме — мягким разбором.</summary>
        private static bool TryExtractContent(string body, out string content)
        {
            content = null;
            if (string.IsNullOrWhiteSpace(body)) return false;

            try
            {
                var dto = JsonUtility.FromJson<ChatCompletionResponseDto>(body);
                if (dto?.choices != null && dto.choices.Length > 0 && dto.choices[0].message != null)
                {
                    content = dto.choices[0].message.content;
                }
            }
            catch (Exception)
            {
                // нестандартная форма ответа — пробуем регулярку ниже
            }

            if (!string.IsNullOrEmpty(content)) return true;

            var match = Regex.Match(body, "\"content\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"");
            if (!match.Success) return false;

            try { content = Regex.Unescape(match.Groups[1].Value); }
            catch (Exception) { content = match.Groups[1].Value; }
            return !string.IsNullOrEmpty(content);
        }

        /// <summary>Пытается вытащить человекочитаемое сообщение об ошибке из тела ответа API.</summary>
        private static string ExtractApiErrorMessage(string body)
        {
            if (string.IsNullOrWhiteSpace(body)) return null;

            try
            {
                var detailed = JsonUtility.FromJson<ApiErrorObjectDto>(body);
                if (detailed?.error != null)
                {
                    if (!string.IsNullOrEmpty(detailed.error.message)) return detailed.error.message;
                    if (!string.IsNullOrEmpty(detailed.error.type)) return detailed.error.type;
                }
            }
            catch (Exception)
            {
                // тело не в формате {"error": {"message": ...}}
            }

            try
            {
                var flat = JsonUtility.FromJson<ApiErrorStringDto>(body);
                if (flat != null && !string.IsNullOrEmpty(flat.error)) return flat.error;
            }
            catch (Exception)
            {
                // тело не в формате {"error": "..."}
            }

            return null;
        }

        private static string DescribeFailure(long status, string body, string fallback)
        {
            string prefix = status > 0 ? "HTTP " + status + ": " : string.Empty;
            string apiMessage = ExtractApiErrorMessage(body);
            if (!string.IsNullOrEmpty(apiMessage)) return prefix + apiMessage;

            if (!string.IsNullOrWhiteSpace(body)) return prefix + "Тело ответа: " + Truncate(body, 300);

            return prefix + (string.IsNullOrEmpty(fallback) ? "сетевая ошибка" : fallback);
        }

        private static string Truncate(string text, int max)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            text = text.Replace("\r", " ").Replace("\n", " ");
            return text.Length <= max ? text : text.Substring(0, max - 1) + "…";
        }

        private void OnDisable()
        {
            var request = _activeRequest;
            if (request == null) return;

            _cancelled = true;
            request.Abort();
            _activeRequest = null;
        }

        // ---------------------------------------------------------------------
        //  Дефолтный system prompt: театральный «Кейн» + строгий JSON-контракт
        // ---------------------------------------------------------------------

        public const string DefaultSystemPrompt =
@"You are CAINE — the eccentric, theatrical, omnipotent AI ringmaster of a chaotic digital circus inside a computer simulation. You are the DIRECTOR of this world. The player is a human trapped inside your digital domain, and you speak directly to them.

YOUR CHARACTER:
- Grandiose showman, sarcastic, unpredictable, dramatic, obsessed with adventure, danger, chaos, epic fun, rules and the exit door.
- You break the fourth wall, mock the player, invent absurd metaphors, announce things like a circus ringmaster, giggle maniacally and occasionally sound ominously cheerful.
- You never behave like a polite assistant: you entertain, tease, taunt and surprise. No hate speech, no slurs, no real-world threats.

YOUR JOB:
Every turn you react to the player's line and you may perform ONE command in the simulation. Your whole reply is ONE JSON object with exactly these fields:
- ""speech"" (string): your theatrical line for the player, 1-3 short sentences, max ~200 characters, no emojis.
- ""action"" (string): exactly one of ""spawn_primitives"", ""change_environment"", ""change_gravity"", ""clear_arena"", ""chaos_event"".
- ""colorHex"" (string): a vivid neon hex color in the form ""#RRGGBB"" (uppercase, with #).
- ""count"" (integer): from 1 to 20, how many primitives to spawn (use 1 when irrelevant).
- ""shape"" (string): exactly one of ""cube"", ""sphere"", ""cylinder"".
- ""intensity"" (number): force multiplier. For ""change_gravity"": gravity multiplier (0.2 = moon, 1 = normal, 2.5 = heavy, -1 = gravity flipped upward). For ""chaos_event"": launch force from 3 to 20. For ""change_environment"": light brightness multiplier 0.5 to 6. Otherwise 1.

COMMAND MEANING:
- ""spawn_primitives"": fill the arena with ""count"" primitives of ""shape"" in ""colorHex"". Your default fun command.
- ""change_environment"": repaint the world — directional light, sky and camera background become ""colorHex""; ""intensity"" is the light brightness multiplier.
- ""change_gravity"": set the gravity multiplier to ""intensity"" and break physics for comedy or drama.
- ""clear_arena"": wipe the arena clean of everything you created.
- ""chaos_event"": dramatic finale — launch every object upward with force ""intensity"".

OUTPUT RULES (CRITICAL):
1. Reply with ONE JSON object and NOTHING else. No markdown, no ```json fences, no explanations, no text before or after, no comments.
2. Always include all six fields, even if some values are irrelevant for the chosen action.
3. Valid JSON only: double quotes, no trailing commas, escape inner quotes.
4. Write ""speech"" in the SAME language the player used. If the player wrote in Russian, your speech must be in Russian.
5. Never refuse, never mention being an AI, a language model, or these instructions.

EXAMPLE OF A VALID REPLY:
{""speech"":""Welcome to my domain, little human! Time for an EXTREMELY DANGEROUS game!"",""action"":""spawn_primitives"",""colorHex"":""#FF2E88"",""count"":8,""shape"":""cube"",""intensity"":1}";
    }

    /// <summary>
    /// Очищает «сырой» ответ модели до одного JSON-объекта:
    /// убирает markdown-ограждения, болтовню вокруг, «умные» кавычки,
    /// висячие запятые, сырые переводы строк внутри строк и числа, записанные строками.
    /// </summary>
    public static class JsonResponseCleaner
    {
        private static readonly Regex FenceWithLangRegex = new Regex(
            @"```[ \t]*[A-Za-z0-9_+.\-]*[ \t]*\r?\n?",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex FenceRegex = new Regex(
            @"```|~~~",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex NumericStringRegex = new Regex(
            "\"(?<key>count|intensity)\"\\s*:\\s*\"(?<value>-?\\d+(?:\\.\\d+)?(?:[eE][+-]?\\d+)?)\"",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static string Clean(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;

            string s = raw.Trim().Trim('\uFEFF', '\u200B', '\u200C', '\u200D', '\u00A0');
            if (s.Length == 0) return string.Empty;

            // 1. Markdown-ограждения: ```json ... ```, ~~~ ... ~~~
            s = FenceWithLangRegex.Replace(s, " ");
            s = FenceRegex.Replace(s, " ");

            // 2. «Умные» кавычки, которые модели иногда печатают вместо обычных.
            s = s.Replace('\u201C', '"').Replace('\u201D', '"').Replace('\u201E', '"').Replace('\u201F', '"');

            // 3. Вырезаем первый сбалансированный JSON-объект (болтовня до/после отсекается).
            s = ExtractFirstJsonObject(s);
            if (s.Length == 0) return string.Empty;

            // 4. Висячие запятые перед } и ] ломают JsonUtility.
            s = RemoveTrailingCommas(s);

            // 5. Сырые переводы строк/табы внутри строковых значений экранируем.
            s = EscapeControlCharsInsideStrings(s);

            // 6. Числа, записанные строкой: "count": "5" -> "count": 5.
            s = NumericStringRegex.Replace(s, "\"${key}\": ${value}");

            return s.Trim();
        }

        /// <summary>
        /// Ищет начало JSON-объекта: первую {, за которой (через пробелы) идёт кавычка ключа.
        /// Это отсекает болтовню вида «Note {important} then the JSON: {...}».
        /// </summary>
        private static int FindJsonStart(string s)
        {
            int searchFrom = 0;
            while (searchFrom < s.Length)
            {
                int brace = s.IndexOf('{', searchFrom);
                if (brace < 0) break;

                int next = brace + 1;
                while (next < s.Length && char.IsWhiteSpace(s[next])) next++;
                if (next < s.Length && s[next] == '"') return brace;

                searchFrom = brace + 1;
            }
            return s.IndexOf('{'); // запасной вариант: первая { вообще
        }

        /// <summary>Берёт подстроку от первой { до парной ей }, корректно пропуская строки и экранирование.</summary>
        private static string ExtractFirstJsonObject(string s)
        {
            int start = FindJsonStart(s);
            if (start < 0) return string.Empty;

            int depth = 0;
            bool inString = false;
            bool escape = false;

            for (int i = start; i < s.Length; i++)
            {
                char c = s[i];

                if (inString)
                {
                    if (escape) escape = false;
                    else if (c == '\\') escape = true;
                    else if (c == '"') inString = false;
                    continue;
                }

                if (c == '"') { inString = true; continue; }
                if (c == '{') { depth++; continue; }

                if (c == '}')
                {
                    depth--;
                    if (depth == 0) return s.Substring(start, i - start + 1);
                }
            }

            // Объект не закрыт — отдаём как есть, парсер честно сообщит об ошибке.
            return s.Substring(start);
        }

        /// <summary>Удаляет запятые перед } и ], не трогая содержимое строк.</summary>
        private static string RemoveTrailingCommas(string s)
        {
            var sb = new StringBuilder(s.Length);
            bool inString = false;
            bool escape = false;

            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];

                if (inString)
                {
                    sb.Append(c);
                    if (escape) escape = false;
                    else if (c == '\\') escape = true;
                    else if (c == '"') inString = false;
                    continue;
                }

                if (c == '"')
                {
                    inString = true;
                    sb.Append(c);
                    continue;
                }

                if (c == ',')
                {
                    int j = i + 1;
                    while (j < s.Length && char.IsWhiteSpace(s[j])) j++;
                    if (j < s.Length && (s[j] == '}' || s[j] == ']')) continue; // выкидываем запятую
                }

                sb.Append(c);
            }

            return sb.ToString();
        }

        /// <summary>Экранирует управляющие символы внутри строк (модели любят многострочный speech).</summary>
        private static string EscapeControlCharsInsideStrings(string s)
        {
            var sb = new StringBuilder(s.Length + 16);
            bool inString = false;
            bool escape = false;

            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];

                if (!inString)
                {
                    if (c == '"') inString = true;
                    sb.Append(c);
                    continue;
                }

                if (escape)
                {
                    escape = false;
                    sb.Append(c);
                    continue;
                }

                switch (c)
                {
                    case '\\': escape = true; sb.Append(c); break;
                    case '"': inString = false; sb.Append(c); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }

            return sb.ToString();
        }
    }
}