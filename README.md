# The Amazing Digital Landscapes — прототип «Всемогущий ИИ-режиссёр»

Базовый играбельный прототип «ИИ-режиссёра» в духе эксцентричного шоумена Кейна из *The Amazing Digital Circus*:
игрок пишет реплику → LLM отвечает театральной фразой и **одной командой** (`spawn_primitives`, `change_environment`,
`change_gravity`, `clear_arena`, `chaos_event`) → мир в сцене меняется прямо на глазах.

- Unity **2022.3 LTS** / **Unity 6**, Built-in Render Pipeline или URP.
- Без платных ассетов и сторонних библиотек: `UnityWebRequest` + `JsonUtility`, стандартный `Rigidbody`/`Light`/`Camera`.
- Работает с любым **OpenAI-совместимым** endpoint: облачные API (OpenAI, OpenRouter, …) и локальные серверы
  (LM Studio, Ollama, llama.cpp server, vLLM, …).

## Состав

| Файл | Назначение |
|---|---|
| `Assets/Scripts/Director/DirectorData.cs` | Модели запроса/ответа, enum-ы команд, нормализация и разбор ответа модели, неоновая палитра. |
| `Assets/Scripts/Director/LLMClient.cs` | Асинхронный клиент `chat/completions`, дефолтный system prompt «Кейна», `JsonResponseCleaner` — очистка ответа модели. |
| `Assets/Scripts/Director/WorldManipulator.cs` | «Руки» режиссёра: спавн примитивов, окружение, гравитация, хаос, очистка арены. |
| `Assets/Scripts/Director/SimulationDirector.cs` | Главный контроллер: контекст сцены, запрос к LLM, применение ответа, Debug UI на `OnGUI`. |
| `Assets/Scripts/Director/FirstPersonPlayerController.cs` | Управление от первого лица для `Player`: WASD/стрелки, Shift — бег, Space — прыжок, мышь — обзор, Tab/Escape — курсор/чат. Гравитация берётся из `Physics.gravity`. |
| `Assets/Scripts/Director/DirectorMaterials.cs` | Материалы под активный пайплайн: URP Lit (запасные — HDRP Lit / Standard / Legacy Diffuse) + процедурная шахматная текстура пола. |
| `Assets/Scripts/Director/DirectorBootstrap.cs` | Запуск демо-сцены: добавляет компоненты режиссёра на маркер `Director`, настраивает `Player` (CharacterController + FPS-контроллер, камера-ребёнок) и материал пола. Сцена не зависит от GUID скриптов. |
| `Assets/Scripts/Director/Editor/DirectorSceneBuilder.cs` | Редакторское меню `Tools ▸ Digital Landscapes`: сборка/починка демо-сцены, проверка сцены. |
| `Assets/Scenes/DirectorDemo.unity` | Готовая демо-сцена: Main Camera, Directional Light, пол, зона спавна, игрок, маркер `Director`. |

Скрипты лежат в namespace `AmazingDigitalLandscapes.Director`, редакторский сборщик — в `AmazingDigitalLandscapes.Director.Editor` (папка `Editor`, компилируется только в редакторе).

## Быстрый старт

### Вариант А — готовая сцена (ничего собирать не нужно)

1. Откройте сцену `Assets/Scenes/DirectorDemo.unity` (или `Tools ▸ Digital Landscapes ▸ Открыть демо-сцену`).
2. Убедитесь, что запущен LLM-сервер, и при необходимости поправьте `apiUrl` / `modelName` / `apiKey` в `LLMClient`
   (см. таблицу ниже). Без сервера тоже можно: кнопка «Случайное событие от режиссера» работает локально.
3. Нажмите **Play**. Компоненты режиссёра добавятся на объект `Director` автоматически (`DirectorBootstrap`),
   `Player` получит `CharacterController` + `FirstPersonPlayerController`, а `Main Camera` станет его дочерней
   камерой на высоте глаз (1.6 м). Слева появится окно «AI-РЕЖИССЁР»: введите реплику → **Enter** или «Отправить ИИ».

   Управление в Play: **WASD** / стрелки — движение, **LeftShift** — бег, **Space** — прыжок, мышь — обзор.
   **Tab** (или **Escape**) освобождает курсор и ставит движение/камеру на паузу, чтобы печатать в поле реплики;
   **Tab** ещё раз или отправка реплики (**Enter**) снова захватывают курсор. Подсказка висит в левом нижнем углу.

> Сцена намеренно не ссылается на скрипты по GUID (только встроенные компоненты Unity), поэтому открывается
> в любом проекте без «Missing Script». В edit-режиме у `Director` пусто — компоненты добавляет бутстрап при Play.
> Если нужны компоненты, запечённые в сцену в edit-режиме (и материалы активного пайплайна), выполните
> `Tools ▸ Digital Landscapes ▸ Создать демо-сцену` — сцена пересоздастся с готовыми компонентами.

### Вариант Б — собрать сцену в редакторе

1. `Tools ▸ Digital Landscapes ▸ Создать демо-сцену` — создаётся `Assets/Scenes/DirectorDemo.unity` с запечёнными
   `LLMClient` / `WorldManipulator` / `SimulationDirector` и корректными материалами твоего рендер-пайплайна.
2. `Tools ▸ Digital Landscapes ▸ Добавить режиссёра в текущую сцену` — то же для любой открытой сцены
   (создаст недостающие камеру/свет/пол/`SpawnVolume`/`Player`, на `Player` повесит `CharacterController` +
   `FirstPersonPlayerController`, сделает камеру дочерней и свяжет ссылки).
3. `Tools ▸ Digital Landscapes ▸ Проверить сцену` — подскажет, чего не хватает для запуска.
4. Настройте модель в `LLMClient` и нажмите **Play**.

### Вариант В — вручную (как раньше)

1. Создайте пустой объект `Director` и повесьте на него **SimulationDirector**, **LLMClient** и **WorldManipulator**
   (можно тремя отдельными объектами — `SimulationDirector` сам найдёт соседей на сцене).
2. Убедитесь, что на сцене есть **Main Camera** и **Directional Light**. При желании создайте `BoxCollider` (Is Trigger)
   и перетащите его в поле `spawnVolume` у `WorldManipulator`.
3. По умолчанию `LLMClient` уже настроен на локальный **Ollama**: `http://localhost:11434/v1/chat/completions`,
   `modelName = qwen2.5:7b`, `apiKey = ollama` (`ollama pull qwen2.5:7b` и `ollama serve`). Для LM Studio поменяйте
   `apiUrl`/`modelName`, для облака — `https://api.openai.com/v1/chat/completions` и свой ключ.
4. Нажмите Play и введите реплику в окне «AI-РЕЖИССЁР».

## Что в демо-сцене

| Объект | Компоненты | Роль |
|---|---|---|
| `Main Camera` | Camera, AudioListener, тег MainCamera; **дочерний объект `Player`** (локальная позиция (0, 1.6, 0)) | Камера от первого лица; её фон перекрашивает `change_environment`. |
| `Directional Light` | Light (Directional, мягкие тени), `RenderSettings.sun` | Основной свет; цвет/яркость меняет `change_environment`. |
| `Ground` | Cube 40×1×40 с BoxCollider + материал `Director_Ground_Checker` | Пол: на него падают и «прыгают» объекты. Материал — URP Lit (запасной `Standard`) с процедурной шахматкой (клетка 1 м, тайлинг 20). |
| `SpawnVolume` | BoxCollider (Is Trigger, 12×6×8) в точке (0, 3.5, 9) | Зона спавна для `spawn_primitives`. |
| `Player` | CharacterController (1.8 × 0.3) + `FirstPersonPlayerController`, тег Player | Игрок от первого лица: позиция для контекста и `minDistanceFromPlayer`. `Rigidbody`/`CapsuleCollider` не нужны и удаляются. |
| `Director` | пустой маркер (в edit-режиме) | На него `DirectorBootstrap` при Play добавляет `LLMClient` + `WorldManipulator` + `SimulationDirector`. |

## Подключение модели

| Сервер | `apiUrl` | `modelName` | `apiKey` |
|---|---|---|---|
| **Ollama (значения по умолчанию в `LLMClient`)** | `http://localhost:11434/v1/chat/completions` | `qwen2.5:7b` | `ollama` |
| LM Studio (Local Server) | `http://localhost:1234/v1/chat/completions` | имя загруженной модели | любой, напр. `local` |
| Ollama (другая модель) | `http://localhost:11434/v1/chat/completions` | напр. `llama3.1` | любой, напр. `local` |
| llama.cpp server | `http://localhost:8080/v1/chat/completions` | имя модели | пусто / любой |
| OpenAI | `https://api.openai.com/v1/chat/completions` | напр. `gpt-4o-mini` | `sk-...` |
| OpenRouter | `https://openrouter.ai/api/v1/chat/completions` | напр. `meta-llama/llama-3.1-8b-instruct` | ключ |

`apiUrl` можно указывать и базой (`http://localhost:1234` или `http://localhost:1234/v1`) — путь `/v1/chat/completions`
допишется автоматически (`LLMClient.ResolveEndpoint`).

## Контракт ответа модели

System prompt (зашит в `LLMClient.DefaultSystemPrompt`) требует **один JSON-объект без markdown**:

```json
{"speech":"Дамы и господа! Встречайте — НОВЫЕ ДЕКОРАЦИИ!","action":"spawn_primitives","colorHex":"#FF2E88","count":6,"shape":"cube","intensity":1}
```

| Поле | Тип | Смысл |
|---|---|---|
| `speech` | string | Реплика шоумена для UI (на языке игрока). |
| `action` | string | `spawn_primitives` / `change_environment` / `change_gravity` / `clear_arena` / `chaos_event` (неизвестное → только реплика). |
| `colorHex` | string | Цвет `#RRGGBB` для объектов или окружения (принимаются также `#RGB`, `RRGGBB`, `0xRRGGBB`, `#RRGGBBAA`). |
| `count` | int | Количество объектов для спавна, 1–20 (зажимается). |
| `shape` | string | `cube` / `sphere` / `cylinder` (синонимы `box`/`ball`/`cyl` и т.п. тоже понимаются). |
| `intensity` | float | См. семантику по командам ниже. |

Семантика `intensity`:

| Команда | Что делает | Роль `intensity` |
|---|---|---|
| `spawn_primitives` | `count` примитивов `shape` цвета `colorHex` в случайных точках зоны спавна, с `Rigidbody`. | не используется. |
| `change_environment` | Цвет Directional Light, фон камеры, skybox (`_SkyTint`) и ambient light. | множитель яркости света (0 — блэкаут, 1 — как в сцене, до 6). |
| `change_gravity` | `Physics.gravity = (0, -9.81 × intensity, 0)`. | множитель гравитации: `0.2` — Луна, `1` — Земля, `2.5` — тяжесть, `-1` — гравитация вверх (зажим ±5). |
| `clear_arena` | Удаляет **только** объекты, созданные режиссёром (и их материалы). | не используется. |
| `chaos_event` | Подбрасывает все созданные объекты вверх + случайный спин. На пустой арене сначала создаёт несколько объектов. | сила импульса (по умолчанию 8, зажим 1–30). |

## Как устроен пайплайн

```
SimulationDirector.SendToAI()
  └─ DirectorRequest.BuildUserPrompt()        // контекст: позиция игрока, число объектов, реплика, прошлый спич
      └─ LLMClient.SendChat()                 // UnityWebRequest POST → /v1/chat/completions
          └─ JsonResponseCleaner.Clean()      // срезает ```json, болтовню, умные кавычки, висячие запятые,
              └─ DirectorResponse.TryParse()  // JsonUtility + мягкий regex-разбор, нормализация полей
                  └─ WorldManipulator.Execute() // выполнение команды + возврат строки для UI
```

Надёжность:

- `LLMClient` чистит ответ от markdown-обёрток, текста до/после, «умных» кавычек, висячих запятых, сырых переводов строк
  внутри строк и чисел-строк (`"count": "5"`).
- `DirectorResponse.TryParse` сначала пробует `JsonUtility`, а при несовпадении типов или регистре ключей — мягкий
  разбор по полям; отсутствующие поля получают дефолты (`count=5`, `intensity=1`, `#00E5FF`, `cube`).
- Если LLM недоступен или ответ не распарсился, `SimulationDirector` (при `useOfflineFallback = true`) отвечает
  локальным генератором — прототип остаётся играбельным, в статусе горит пометка «[локальный фолбэк]».

## Настройки в инспекторе

- **LLMClient**: `apiUrl`, `apiKey`, `modelName` (дефолты — локальный Ollama: `http://localhost:11434/v1/chat/completions`,
  `qwen2.5:7b`, `ollama`), `temperature` (0.8–1.0 для хаоса), `maxTokens` (300–500 хватает),
  `timeoutSeconds`, `systemPrompt` (можно переписать под свой тон).
- **FirstPersonPlayerController** (на `Player`): `walkSpeed` (4.5), `sprintSpeed` (8), `acceleration`, `airControl`,
  `gravityScale` (множитель к `Physics.gravity`), `jumpHeight` (1.1 м), `coyoteTime`, `maxFallSpeed`, `eyeHeight` (1.6 м),
  `mouseSensitivity`, `maxPitch`, `invertY`, `toggleControlKey` (Tab; Escape работает всегда), `lockCursorOnStart`.
- **WorldManipulator**: зона спавна (`spawnVolume` или `spawnCenter`/`spawnSize`), `minDistanceFromPlayer`,
  `objectMass`, `scaleRange`, `emissionStrength`, `maxTotalObjects`, `directionalLight`/`targetCamera`,
  `tintSkybox`, `forceSolidColorFallback`, `baseGravity`, `maxGravityMultiplier`, `chaosSpawnIfEmpty`, `maxChaosForce`.
- **SimulationDirector**: ссылки `llmClient`/`worldManipulator` (могут быть пустыми), `playerTransform`,
  `useOfflineFallback`, `logCapacity`, `watchdogSeconds`.

Debug UI: статус (модель/endpoint/«думает…»), поле реплики, «Отправить ИИ» (Enter тоже работает),
«Случайное событие от режиссера», «Сбросить мир», последняя реплика режиссёра, выполненная команда и лог.
В левом нижнем углу — подсказка по управлению: `[WASD] Движение | [Space] Прыжок | [TAB] Курсор / Чат с Режиссером`
(когда курсор свободен, подсказка меняется на «печатайте реплику / [TAB] вернуть управление»).

Материалы и рендер-пайплайн:

- `DirectorMaterials.LitShader` выбирает шейдер активного пайплайна: `Universal Render Pipeline/Lit` →
  `HDRP/Lit` → `Standard` → `Legacy Shaders/Diffuse` → `Sprites/Default`. В URP `Standard` не используется,
  поэтому объекты режиссёра и пол не фиолетовые.
- Материал пола `Director_Ground_Checker` (URP Lit / Standard) + текстура `Director_Ground_Checker.png` создаются
  в `Assets/Materials` при сборке сцены через меню; в GUID-безопасной сцене `DirectorBootstrap` делает то же самое
  в рантайме (процедурная текстура 256×256, тайлинг 20 → клетка 1 м).

## Как расширять

- **Новая команда**: добавьте значение в `DirectorAction`, кейс в `ParseAction`/`ActionToName`/`Describe`
  (`DirectorData.cs`), метод в `WorldManipulator.Execute` и упоминание в system prompt.
- **Свой UI**: `SimulationDirector` отдаёт наружу `IsBusy`, `LastSpeech`, `LastCommand`; можно заменить `OnGUI`
  на Canvas/UI Toolkit, оставив методы `SendToAI`/`ApplyResponse` (сделайте их `public` при необходимости).
- **События**: для интеграции со звуком/эффектами удобно добавить `event Action<DirectorResponse> ResponseApplied`
  в `SimulationDirector` и дергать его из `ApplyResponse`.
- **Сборка билда**: если шейдеры вырезаются, добавьте `Universal Render Pipeline/Lit` (или `Standard`) в
  *Project Settings → Graphics → Always Included Shaders* — `Shader.Find` в рантайме ищет только включённые шейдеры.

## Troubleshooting

| Симптом | Причина / решение |
|---|---|
| `HTTP 404` | Неверный `apiUrl` (нужен путь `/v1/chat/completions`) или не запущен сервер. |
| `HTTP 401/403` | Неверный `apiKey` (для локальных серверов подойдёт любой). |
| `HTTP 400` / `model not found` | Неверный `modelName` — сверьте с `GET /v1/models` сервера. |
| `Модель ответила не JSON-объектом` | Слишком маленькая модель или `maxTokens` мал — увеличьте `maxTokens`, снизьте `temperature` до 0.6–0.8. |
| Ответ обрезан на середине | Не хватило `maxTokens` — увеличьте (например, 600). |
| В окне `[локальный фолбэк]` | LLM недоступен/ответ не распарсился — подробности в логе окна и в консоли Unity. |
| Примитивы серые/без свечения | Не нашёлся Lit-шейдер (см. «Сборка билда» выше) или `emissionStrength = 0`. |
| Цвет фона не меняется | У камеры `clearFlags = Skybox`, а skybox без `_SkyTint`: включите `forceSolidColorFallback` или поставьте Skybox/Procedural. |
| Пол розовый/фиолетовый (magenta) | В URP встроенный `Standard`/`Default-Material` не поддерживается. Решение уже встроено: `DirectorSceneBuilder` создаёт `Assets/Materials/Director_Ground_Checker.mat` (URP Lit) с шахматкой, а `DirectorBootstrap` подменяет материал пола в рантайме. Вручную — `Tools ▸ Digital Landscapes ▸ Добавить режиссёра в текущую сцену`. |
| Примитивы режиссёра серые/магента | Убедитесь, что в билд включён шейдер: *Project Settings → Graphics → Always Included Shaders* → `Universal Render Pipeline/Lit` (или `Standard`). `Shader.Find` в рантайме видит только включённые шейдеры. |
| `WASD` не двигает игрока, мышь не вращает камеру | Курсор свободен (после Tab/Escape) — нажмите **Tab**, чтобы вернуть управление. Также проверьте *Project Settings → Player → Active Input Handling*: контроллер поддерживает и старый Input Manager, и новый Input System. |
| Не получается печатать в поле реплики | Сначала нажмите **Tab** (или **Escape**) — курсор освободится и движение встанет на паузу. После **Enter** курсор снова захватывается автоматически. |
| У `Player` нет `CharacterController` / камера не дочерняя | `Tools ▸ Digital Landscapes ▸ Проверить сцену` подскажет, чего не хватает; `Добавить режиссёра в текущую сцену` починит. |
| У `Director` в инспекторе пусто | Так и задумано для GUID-безопасной сцены: компоненты добавляет `DirectorBootstrap` при Play. Для edit-режима — `Tools ▸ Digital Landscapes ▸ Создать демо-сцену`. |

## Правила API проекта (Unity 6+)

- Не использовать `FindFirstObjectByType<T>()` / `FindObjectOfType<T>()` — вместо них `FindAnyObjectByType<T>()`.
- Не использовать `FindObjectsByType<T>(FindObjectsSortMode)` / `FindObjectsOfType<T>(true)` — вместо них `FindObjectsByType<T>()` без аргументов.
- Правило закреплено в `.editorconfig` (`CS0618 = error`), чтобы новые скрипты не тянули устаревшие API.

## Ограничения прототипа

- В `clear_arena` и `chaos_event` учитываются только объекты, созданные `WorldManipulator` (ручные объекты сцены не трогаются).
- `change_gravity` меняет глобальную `Physics.gravity` — это влияет на все `Rigidbody` в сцене и на `FirstPersonPlayerController`
  (он читает `Physics.gravity` каждый кадр, поэтому и падение, и высота прыжка следуют за «настроением» режиссёра).
- `JsonUtility` не умеет `Dictionary` — все DTO на массивах и простых полях; для сложных схем можно заменить на Newtonsoft.Json.
- Локальный генератор — простая замена LLM для офлайна и кнопки «Случайное событие», а не полноценная модель.