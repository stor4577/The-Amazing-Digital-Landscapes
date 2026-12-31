using UnityEngine;
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
using UnityEngine.InputSystem;
#endif

namespace AmazingDigitalLandscapes.Director
{
    /// <summary>
    /// First-person контроллер для демо-сцены «Удивительных Цифровых Ландшафтов».
    ///
    /// Управление:
    ///   WASD / стрелки — движение, LeftShift — бег, Space — прыжок, мышь — обзор.
    ///   Tab или Escape — освободить курсор и поставить движение/камеру на паузу,
    ///   чтобы можно было печатать в поле «Реплика игрока» у режиссёра.
    ///   Tab ещё раз (или отправка реплики ИИ) — снова захватить курсор и вернуть управление.
    ///
    /// Гравитация читается из Physics.gravity каждый кадр, поэтому «изменение гравитации»
    /// от ИИ-режиссёра (WorldManipulator.SetGravity) сразу влияет на игрока: и на падение,
    /// и на высоту прыжка.
    ///
    /// ВАЖНО: компонент требует CharacterController ([RequireComponent]) и не дружит
    /// с Rigidbody — при добавлении контроллера удалите Rigidbody/CapsuleCollider у Player.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    [DisallowMultipleComponent]
    public class FirstPersonPlayerController : MonoBehaviour
    {
        /// <summary>Строка-подсказка в углу экрана (её рисует SimulationDirector).</summary>
        public const string HintText = "[WASD] Движение  |  [Space] Прыжок  |  [TAB] Курсор / Чат с Режиссером";

        [Header("Движение")]
        [Tooltip("Скорость ходьбы, м/с.")]
        public float walkSpeed = 4.5f;

        [Tooltip("Скорость бега с зажатым LeftShift, м/с.")]
        public float sprintSpeed = 8f;

        [Tooltip("Ускорение/торможение в горизонтальной плоскости, м/с².")]
        public float acceleration = 18f;

        [Tooltip("Доля управления в воздухе (0..1).")]
        [Range(0f, 1f)]
        public float airControl = 0.35f;

        [Tooltip("Множитель к Physics.gravity. 1 — «честная» гравитация сцены, 2 — чуть тяжелее, как в шутерах.")]
        [Min(0f)]
        public float gravityScale = 2f;

        [Tooltip("Высота прыжка в метрах (при текущей гравитации сцены).")]
        [Min(0f)]
        public float jumpHeight = 1.1f;

        [Tooltip("Койот-тайм: сколько секунд после схода с края ещё можно прыгнуть.")]
        [Min(0f)]
        public float coyoteTime = 0.12f;

        [Tooltip("Скорость «прилипания» к земле, чтобы не отрываться на стыках.")]
        public float groundStickSpeed = 2f;

        [Tooltip("Ограничение скорости падения, м/с.")]
        public float maxFallSpeed = 60f;

        [Header("Камера")]
        [Tooltip("Камера от первого лица (Main Camera). Если пусто — берётся Camera.main.")]
        public Camera viewCamera;

        [Tooltip("Высота глаз над основанием игрока, м.")]
        public float eyeHeight = 1.6f;

        [Tooltip("Чувствительность мыши (градусы на единицу оси Mouse X/Y).")]
        public float mouseSensitivity = 2f;

        [Tooltip("Предел наклона камеры вверх/вниз, градусы.")]
        [Range(10f, 89f)]
        public float maxPitch = 85f;

        [Tooltip("Инверсия вертикальной оси мыши.")]
        public bool invertY = false;

        [Header("Курсор")]
        [Tooltip("Клавиша, которая захватывает/освобождает курсор (вторая — всегда Escape).")]
        public KeyCode toggleControlKey = KeyCode.Tab;

        [Tooltip("Захватить курсор сразу при старте сцены.")]
        public bool lockCursorOnStart = true;

        /// <summary>Последний активный контроллер (для подсказки и возврата управления из SimulationDirector).</summary>
        public static FirstPersonPlayerController Instance { get; private set; }

        /// <summary>true, когда курсор свободен (идёт ввод в чат с режиссёром) и движение/камера на паузе.</summary>
        public bool CursorFree { get; private set; }

        private CharacterController _controller;
        private float _yaw;
        private float _pitch;
        private float _verticalVelocity;
        private float _groundGrace;
        private Vector3 _horizontalVelocity;

        // ---------------------------------------------------------------------
        //  Unity lifecycle
        // ---------------------------------------------------------------------

        private void Awake()
        {
            _controller = GetComponent<CharacterController>();
            Instance = this;

            if (viewCamera == null) viewCamera = Camera.main;

            _yaw = transform.eulerAngles.y;
            _pitch = 0f;

            // По умолчанию курсор захвачен: игрок сразу управляет камерой.
            if (lockCursorOnStart) SetCursorLocked(true);
            else CursorFree = true;
        }

        private void Start()
        {
            PlaceCameraAtEyeHeight();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void OnDisable()
        {
            // Сцена выгружена/компонент выключен — не оставляем курсор захваченным.
            if (!CursorFree) SetCursorLocked(false);
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f || _controller == null || !_controller.enabled) return;

            bool typing = IsTypingInGui();
            if (!typing) HandleToggleKey();

            Vector3 gravity = Physics.gravity * gravityScale;

            bool paused = CursorFree || typing;
            if (!paused)
            {
                HandleLook();
                Move(dt, gravity, true);
            }
            else
            {
                // Ввод в чат/свободный курсор: горизонтальное управление и обзор стоят,
                // но гравитация продолжает работать — игрок не «зависает» в воздухе.
                _horizontalVelocity = Vector3.MoveTowards(_horizontalVelocity, Vector3.zero, acceleration * 4f * dt);
                Move(dt, gravity, false);
            }
        }

        // ---------------------------------------------------------------------
        //  Публичное API (для SimulationDirector / бутстрапа)
        // ---------------------------------------------------------------------

        /// <summary>Захватить курсор и вернуть управление игроку (вызывается после отправки реплики ИИ).</summary>
        public void LockCursorAndResume()
        {
            SetCursorLocked(true);
        }

        /// <summary>Освободить курсор и поставить движение/камеру на паузу (для ввода в чат).</summary>
        public void FreeCursorAndPause()
        {
            SetCursorLocked(false);
        }

        /// <summary>Вернуть управление игроку во всех контроллерах сцены.</summary>
        public static void LockCursorAndResumeAll()
        {
            FirstPersonPlayerController[] controllers = FindObjectsByType<FirstPersonPlayerController>();
            for (int i = 0; i < controllers.Length; i++)
            {
                if (controllers[i] != null) controllers[i].LockCursorAndResume();
            }
        }

        /// <summary>Освободить курсор во всех контроллерах сцены (например, при паузе игры).</summary>
        public static void FreeCursorAndPauseAll()
        {
            FirstPersonPlayerController[] controllers = FindObjectsByType<FirstPersonPlayerController>();
            for (int i = 0; i < controllers.Length; i++)
            {
                if (controllers[i] != null) controllers[i].FreeCursorAndPause();
            }
        }

        /// <summary>Выставить камеру на высоту глаз (вызывается бутстрапом/сборщиком сцены при настройке Player).</summary>
        public void PlaceCameraAtEyeHeight()
        {
            Camera cam = ResolveCamera();
            if (cam == null) return;

            Transform camTransform = cam.transform;
            if (camTransform.parent != transform)
            {
                // Камера не привязана к игроку — привязываем (runtime-сцена без meta-файлов).
                camTransform.SetParent(transform, false);
            }
            camTransform.localPosition = new Vector3(0f, eyeHeight, 0f);
            camTransform.localRotation = Quaternion.Euler(_pitch, 0f, 0f);
        }

        // ---------------------------------------------------------------------
        //  Движение и гравитация
        // ---------------------------------------------------------------------

        private void Move(float dt, Vector3 gravity, bool allowInput)
        {
            bool grounded = _controller.isGrounded;

            if (grounded)
            {
                if (_verticalVelocity < 0f) _verticalVelocity = -groundStickSpeed;
                _groundGrace = coyoteTime;
            }
            else
            {
                _groundGrace -= dt;
            }

            Vector3 desired = Vector3.zero;
            bool wantJump = false;

            if (allowInput)
            {
                Vector3 input = ReadMoveInput();
                if (input.sqrMagnitude > 0f)
                {
                    Vector3 direction = transform.right * input.x + transform.forward * input.z;
                    float speed = FirstPersonInput.Held(KeyCode.LeftShift) ? sprintSpeed : walkSpeed;
                    desired = direction.normalized * speed;
                }
                wantJump = FirstPersonInput.Pressed(KeyCode.Space);
            }

            float accel = grounded ? acceleration : acceleration * airControl;
            _horizontalVelocity = Vector3.MoveTowards(_horizontalVelocity, desired, accel * dt);

            // Прыжок: скорость считается от ТЕКУЩЕЙ гравитации (AI мог её изменить),
            // поэтому высота прыжка остаётся примерно постоянной.
            if (wantJump && _groundGrace > 0f)
            {
                float g = Mathf.Max(1f, Mathf.Abs(gravity.y));
                _verticalVelocity = Mathf.Sqrt(2f * jumpHeight * g);
                _groundGrace = 0f;
            }

            _verticalVelocity += gravity.y * dt;
            if (_verticalVelocity < -maxFallSpeed) _verticalVelocity = -maxFallSpeed;

            Vector3 motion = new Vector3(_horizontalVelocity.x, _verticalVelocity, _horizontalVelocity.z) * dt;
            _controller.Move(motion);
        }

        private static Vector3 ReadMoveInput()
        {
            Vector3 input = Vector3.zero;
            if (FirstPersonInput.Held(KeyCode.W) || FirstPersonInput.Held(KeyCode.UpArrow)) input.z += 1f;
            if (FirstPersonInput.Held(KeyCode.S) || FirstPersonInput.Held(KeyCode.DownArrow)) input.z -= 1f;
            if (FirstPersonInput.Held(KeyCode.D) || FirstPersonInput.Held(KeyCode.RightArrow)) input.x += 1f;
            if (FirstPersonInput.Held(KeyCode.A) || FirstPersonInput.Held(KeyCode.LeftArrow)) input.x -= 1f;
            return input;
        }

        // ---------------------------------------------------------------------
        //  Обзор мышью
        // ---------------------------------------------------------------------

        private void HandleLook()
        {
            Vector2 mouse = FirstPersonInput.MouseDelta;
            float mouseX = mouse.x * mouseSensitivity;
            float mouseY = mouse.y * mouseSensitivity * (invertY ? 1f : -1f);
            if (Mathf.Approximately(mouseX, 0f) && Mathf.Approximately(mouseY, 0f)) return;

            _yaw += mouseX;
            _pitch = Mathf.Clamp(_pitch + mouseY, -maxPitch, maxPitch);
            ApplyLook();
        }

        private void ApplyLook()
        {
            transform.rotation = Quaternion.Euler(0f, _yaw, 0f);

            Camera cam = ResolveCamera();
            if (cam == null) return;

            Transform camTransform = cam.transform;
            if (camTransform.parent == transform)
            {
                camTransform.localPosition = new Vector3(0f, eyeHeight, 0f);
                camTransform.localRotation = Quaternion.Euler(_pitch, 0f, 0f);
            }
            else
            {
                camTransform.rotation = transform.rotation * Quaternion.Euler(_pitch, 0f, 0f);
            }
        }

        private Camera ResolveCamera()
        {
            if (viewCamera != null) return viewCamera;
            viewCamera = Camera.main;
            return viewCamera;
        }

        // ---------------------------------------------------------------------
        //  Курсор
        // ---------------------------------------------------------------------

        private void HandleToggleKey()
        {
            if (FirstPersonInput.Pressed(toggleControlKey) || FirstPersonInput.Pressed(KeyCode.Escape))
            {
                SetCursorLocked(CursorFree); // если курсор свободен — захватываем, иначе освобождаем
            }
        }

        private void SetCursorLocked(bool locked)
        {
            CursorFree = !locked;

            if (locked)
            {
                Cursor.lockMode = CursorLockMode.Locked;
                Cursor.visible = false;
                // После возврата управления не «прыгаем» камерой из-за накопленной дельты мыши.
                _yaw = transform.eulerAngles.y;
                ApplyLook();
            }
            else
            {
                Cursor.lockMode = CursorLockMode.None;
                Cursor.visible = true;
            }
        }

        /// <summary>Идёт ли сейчас ввод в IMGUI-поле (текстовое поле режиссёра).</summary>
        private static bool IsTypingInGui()
        {
            // GUIUtility.keyboardControl != 0 означает, что фокус клавиатуры у контрола IMGUI
            // (у нас это поле «Реплика игрока»). Тогда не перехватываем Tab/Escape и не двигаем игрока.
            return GUIUtility.keyboardControl != 0;
        }
    }

    /// <summary>
    /// Тонкая обёртка над вводом: работает и со старым Input Manager (UnityEngine.Input),
    /// и с новым Input System, если в Player Settings выбран только он
    /// (Active Input Handling = Input System Package (New)).
    /// </summary>
    internal static class FirstPersonInput
    {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
        private static Key ToKey(KeyCode code)
        {
            switch (code)
            {
                case KeyCode.W: return Key.W;
                case KeyCode.A: return Key.A;
                case KeyCode.S: return Key.S;
                case KeyCode.D: return Key.D;
                case KeyCode.UpArrow: return Key.UpArrow;
                case KeyCode.DownArrow: return Key.DownArrow;
                case KeyCode.LeftArrow: return Key.LeftArrow;
                case KeyCode.RightArrow: return Key.RightArrow;
                case KeyCode.Space: return Key.Space;
                case KeyCode.LeftShift: return Key.LeftShift;
                case KeyCode.Tab: return Key.Tab;
                case KeyCode.Escape: return Key.Escape;
                default: return Key.None;
            }
        }

        public static bool Held(KeyCode code)
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null) return false;
            Key key = ToKey(code);
            return key != Key.None && keyboard[key].isPressed;
        }

        public static bool Pressed(KeyCode code)
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null) return false;
            Key key = ToKey(code);
            return key != Key.None && keyboard[key].wasPressedThisFrame;
        }

        /// <summary>Смещение мыши за кадр в «единицах оси» старого Input Manager.</summary>
        public static Vector2 MouseDelta
        {
            get
            {
                Mouse mouse = Mouse.current;
                return mouse != null ? mouse.delta.ReadValue() * 0.1f : Vector2.zero;
            }
        }
#else
        public static bool Held(KeyCode code)
        {
            return Input.GetKey(code);
        }

        public static bool Pressed(KeyCode code)
        {
            return Input.GetKeyDown(code);
        }

        /// <summary>Смещение мыши за кадр в «единицах оси» (Mouse X / Mouse Y).</summary>
        public static Vector2 MouseDelta
        {
            get { return new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")); }
        }
#endif
    }
}