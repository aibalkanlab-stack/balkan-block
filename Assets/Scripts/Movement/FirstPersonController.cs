using System;
using BalkanBlock.Audio;
using BalkanBlock.Combat;
using BalkanBlock.Core;
using BalkanBlock.Effects;
using BalkanBlock.World;
using UnityEngine;
using UnityEngine.InputSystem;

namespace BalkanBlock.Movement
{
    [RequireComponent(typeof(CharacterController))]
    [DisallowMultipleComponent]
    public sealed class FirstPersonController : MonoBehaviour
    {
        [Header("Kapacitet")]
        [SerializeField] private float standingHeight = 1.8f;
        [SerializeField] private float standingRadius = 0.38f;
        [SerializeField] private float standingEyeHeight = 1.64f;
        [SerializeField] private float crouchingHeight = 1.25f;
        [SerializeField] private float crouchingEyeHeight = 1.08f;
        [SerializeField] private float mouseScale = 0.0038f;

        [Header("Kretanje")]
        public MovementSettings BaseMovement = new MovementSettings();
        public bool AutoJump = true;

        public CharacterController Controller { get; private set; }
        public Camera ViewCamera { get; private set; }
        public Health Health { get; private set; }
        public WeaponController Weapon { get; private set; }
        public GrenadeModel Grenades { get; private set; }
        public MovementModel Movement { get; private set; }
        public bool AuthorityDriven { get; set; }
        public bool ControlEnabled { get; private set; }
        public bool IsCursorLocked => Cursor.lockState == CursorLockMode.Locked;
        public bool NeedsCursorCapture => ControlEnabled && IsAlive && !IsCursorLocked;
        public bool InputCaptured => ControlEnabled && IsAlive && IsCursorLocked;
        public bool SuppressFireThisFrame => suppressFireThisFrame;
        public MovementInput CurrentInput => lastInput;
        public Vector2 LookAngles => new Vector2(yaw, pitch);
        public bool IsAlive => Health == null || Health.IsAlive;
        public bool IsGrounded => Movement != null && Movement.State.Grounded;
        public bool IsSliding => Movement != null && Movement.State.Sliding;
        public float HorizontalSpeed => Movement?.HorizontalSpeed ?? 0f;
        public float EyeHeight => crouching || (Movement != null && Movement.State.Sliding) ? crouchingEyeHeight : standingEyeHeight;

        public event Action Jumped;
        public event Action Landed;
        public event Action Footstep;

        private SettingsModel settings;
        private SoundBank sounds;
        private ClassDefinition classDefinition;
        private VoxelWorld world;
        private GrenadeSystem grenadeSystem;
        private float yaw;
        private float pitch;
        private readonly RecoilSpring recoilPitchSpring = new RecoilSpring();
        private readonly RecoilSpring recoilYawSpring = new RecoilSpring();
        private readonly MovementFeedbackModel movementFeedback = new MovementFeedbackModel();
        private Collider headCollider;
        private bool crouching;
        private MovementInput lastInput;
        private bool queuedGrenade;
        private bool queuedJump;
        private float shakeTimer;
        private float shakeDuration;
        private float shakeStrength;
        private bool queuedSlide;
        private bool skipLookThisFrame;
        private bool suppressFireThisFrame;

        private void Awake()
        {
            Controller = GetComponent<CharacterController>();
            Health = GetComponent<Health>();
            Weapon = GetComponent<WeaponController>();
            Controller.height = standingHeight;
            Controller.radius = standingRadius;
            Controller.center = new Vector3(0f, standingHeight * 0.5f, 0f);
            Controller.stepOffset = 0.38f;
            Controller.slopeLimit = 52f;
            Controller.skinWidth = 0.04f;
            Controller.minMoveDistance = 0f;
            gameObject.layer = 2;
        }

        public void Configure(SettingsModel model, SoundBank soundBank, ClassDefinition selectedClass, VoxelWorld arena, GrenadeSystem grenades)
        {
            settings = model;
            sounds = soundBank;
            classDefinition = selectedClass;
            world = arena;
            grenadeSystem = grenades;
            Grenades = new GrenadeModel(Balance.Frag);
            MovementSettings scaled = ScaleMovement(BaseMovement, classDefinition);
            Movement = new MovementModel(scaled);
            ViewCamera = GetComponentInChildren<Camera>(true);
            if (ViewCamera == null)
            {
                GameObject cameraObject = new GameObject("PlayerCamera");
                cameraObject.transform.SetParent(transform, false);
                ViewCamera = cameraObject.AddComponent<Camera>();
            }

            ViewCamera.nearClipPlane = 0.045f;
            ViewCamera.farClipPlane = 260f;
            ViewCamera.clearFlags = CameraClearFlags.Skybox;
            ViewCamera.cullingMask = ~0;
            ViewCamera.fieldOfView = settings.FieldOfView;
            ViewCamera.enabled = false;
            AudioListener listener = ViewCamera.GetComponent<AudioListener>();
            if (listener == null)
            {
                listener = ViewCamera.gameObject.AddComponent<AudioListener>();
            }

            listener.enabled = false;

            if (headCollider == null)
            {
                GameObject headObject = new GameObject("HeadCollider");
                headObject.transform.SetParent(transform, false);
                headObject.layer = 2;
                SphereCollider sphere = headObject.AddComponent<SphereCollider>();
                sphere.radius = 0.24f;
                headCollider = sphere;
            }

            headCollider.transform.localPosition = new Vector3(0f, EyeHeight, 0f);
            Health.CombatantId = "player";
            Health.DisplayName = "Ti";
            Health.Configure(classDefinition.MaxHealth, false, headCollider);
            Health.HeadCollider.enabled = true;
        }

        public void ResetRespawnPresentation()
        {
            recoilPitchSpring.Reset();
            recoilYawSpring.Reset();
            movementFeedback.Reset();
            crouching = false;
            lastInput = MovementInput.Empty;
            queuedGrenade = false;
            queuedJump = false;
            queuedSlide = false;
            skipLookThisFrame = false;
            Movement.Reset(Vector3.zero, true);
            Controller.height = standingHeight;
            Controller.radius = standingRadius;
            Controller.center = new Vector3(0f, standingHeight * 0.5f, 0f);
            if (headCollider != null)
            {
                headCollider.transform.localPosition = new Vector3(0f, EyeHeight, 0f);
            }

            if (ViewCamera != null)
            {
                ViewCamera.transform.localPosition = new Vector3(0f, EyeHeight, 0f);
                ViewCamera.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
            }

            Weapon?.ResetPresentation();
        }

        public void Respawn(SpawnPoint spawn)
        {
            ResetRespawnPresentation();
            Controller.enabled = false;
            gameObject.SetActive(true);
            transform.position = spawn.Position;
            transform.rotation = Quaternion.Euler(0f, spawn.Yaw, 0f);
            Controller.enabled = true;
            Physics.SyncTransforms();
            yaw = spawn.Yaw;
            pitch = 0f;
            Grenades?.Reset();
            Health.ResetHealth();
            Health.GrantSpawnProtection(2.2f);
            Weapon?.RefillAll();
            if (Weapon != null)
            {
                Weapon.enabled = true;
            }

            ViewCamera.enabled = true;
            ViewCamera.GetComponent<AudioListener>().enabled = true;
            ControlEnabled = true;
            if (Application.platform != RuntimePlatform.WebGLPlayer)
            {
                RequestCursorLock();
            }
        }

        public void SetControlEnabled(bool enabled)
        {
            ControlEnabled = enabled && IsAlive;
            if (!ControlEnabled && Weapon != null)
            {
                Weapon.enabled = false;
            }
            else if (ControlEnabled && Weapon != null)
            {
                Weapon.enabled = true;
            }

            if (!ControlEnabled)
            {
                queuedGrenade = false;
                queuedJump = false;
                queuedSlide = false;
                skipLookThisFrame = false;
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
        }

        public void RequestCursorLock()
        {
            if (!ControlEnabled || !IsAlive)
            {
                return;
            }

            skipLookThisFrame = true;
            suppressFireThisFrame = true;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        public void AddShake(float strength, float duration = 0.16f)
        {
            if (settings != null && settings.ReduceMotion)
            {
                return;
            }

            shakeStrength = Mathf.Max(shakeStrength, strength);
            shakeDuration = Mathf.Max(shakeDuration, duration);
            shakeTimer = Mathf.Max(shakeTimer, duration);
        }

        public void AddRecoil(float vertical, float horizontal)
        {
            float scale = settings != null && settings.ReduceMotion ? 0.35f : 1f;
            recoilPitchSpring.Impulse(vertical * scale);
            recoilYawSpring.Impulse(horizontal * scale);
        }

        public void ApplySettings(SettingsModel model)
        {
            settings = model;
        }

        private void Update()
        {
            if (!ControlEnabled || !IsAlive || ViewCamera == null)
            {
                return;
            }

            CaptureOneShotInput();
            Mouse mouse = Mouse.current;
            if (NeedsCursorCapture && mouse != null && mouse.leftButton.wasPressedThisFrame)
            {
                RequestCursorLock();
            }

            bool skipLook = skipLookThisFrame;
            skipLookThisFrame = false;
            float turnDelta = !skipLook && IsCursorLocked ? UpdateLook() : 0f;
            UpdateCamera(Time.deltaTime, turnDelta);

            if (world != null && !world.Contains(transform.position))
            {
                Health.TakeDamage(new DamageInfo(null, 9999f, transform.position, Vector3.down, false, "fall"));
            }
        }

        private void LateUpdate()
        {
            suppressFireThisFrame = false;
        }

        private void FixedUpdate()
        {
            if (!ControlEnabled || !IsAlive || Movement == null || Controller == null || !Controller.enabled)
            {
                return;
            }

            Keyboard keyboard = Keyboard.current;
            Grenades?.Tick(Time.fixedDeltaTime);
            bool grenadePressed = queuedGrenade;
            bool jumpPressed = queuedJump;
            bool slidePressed = queuedSlide;
            queuedGrenade = false;
            queuedJump = false;
            queuedSlide = false;
            MovementInput input = MovementInput.Empty;
            if (keyboard != null)
            {
                if (!AuthorityDriven && grenadePressed)
                {
                    TryThrowGrenade();
                }

                input.Move = Vector2.zero;
                if (keyboard.wKey.isPressed) input.Move.y += 1f;
                if (keyboard.sKey.isPressed) input.Move.y -= 1f;
                if (keyboard.dKey.isPressed) input.Move.x += 1f;
                if (keyboard.aKey.isPressed) input.Move.x -= 1f;
                input.Sprint = keyboard.leftShiftKey.isPressed;
                input.Crouch = keyboard.leftAltKey.isPressed;
                input.JumpPressed = jumpPressed;
                input.JumpHeld = AutoJump && keyboard.spaceKey.isPressed;
                input.SlidePressed = slidePressed;
            }
            else
            {
                input.JumpPressed = jumpPressed;
                input.SlidePressed = slidePressed;
            }

            crouching = input.Crouch && !Movement.State.Sliding;
            input.Aiming = Weapon != null && Weapon.IsAiming;
            UpdateCapsule();
            lastInput = input;
            Movement.Tick(Time.fixedDeltaTime, input, transform.forward, transform.right);
            if (Movement.State.Grounded)
            {
                Movement.State.Velocity.y = -1.8f;
            }

            float verticalBeforeCollision = Movement.State.Velocity.y;
            Controller.Move(Movement.State.Velocity * Time.fixedDeltaTime);
            bool grounded = (Controller.collisionFlags & CollisionFlags.Below) != 0 && verticalBeforeCollision <= 0.2f;
            Movement.SetGrounded(grounded, verticalBeforeCollision);

            if (Movement.State.JustJumped)
            {
                sounds?.Play(SoundId.Jump, 0.65f);
                Jumped?.Invoke();
            }

            if (Movement.State.LandedThisTick)
            {
                movementFeedback.Land(Movement.State.LandingSpeed);
                if (Movement.State.LandingSpeed > 2.5f)
                {
                    sounds?.Play(SoundId.Land, Mathf.Clamp01(Movement.State.LandingSpeed / 12f));
                    Landed?.Invoke();
                }
            }
        }

        public bool TryThrowGrenade()
        {
            if (AuthorityDriven || Grenades == null || grenadeSystem == null || !Grenades.TryThrow())
            {
                return false;
            }

            Vector3 direction = ViewCamera.transform.forward;
            Vector3 position = ViewCamera.transform.position + direction * 0.65f;
            Vector3 velocity = direction * Balance.Frag.ThrowSpeed + Vector3.up * 3.8f + Movement.State.Velocity * 0.25f;
            return grenadeSystem.Throw(Health, position, velocity);
        }

        public void ApplyNetworkCorrection(Vector3 position, Vector3 velocity, float authoritativeYaw, float authoritativePitch)
        {
            if (Movement == null)
            {
                return;
            }

            Vector3 target = position + velocity * 0.05f;
            float error = Vector3.Distance(transform.position, target);
            if (error > 2.5f || error < 0.0001f)
            {
                if (error > 2.5f)
                {
                    transform.position = target;
                    Movement.Reset(velocity, true);
                    movementFeedback.Reset();
                    yaw = authoritativeYaw;
                    pitch = authoritativePitch;
                }
            }
            else
            {
                transform.position = Vector3.Lerp(transform.position, target, 0.32f);
                Movement.State.Velocity = Vector3.Lerp(Movement.State.Velocity, velocity, 0.45f);
            }
        }

        private void CaptureOneShotInput()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return;
            }

            if (!AuthorityDriven && keyboard.gKey.wasPressedThisFrame)
            {
                queuedGrenade = true;
            }

            if (keyboard.spaceKey.wasPressedThisFrame)
            {
                queuedJump = true;
            }

            if (keyboard.leftCtrlKey.wasPressedThisFrame || keyboard.cKey.wasPressedThisFrame)
            {
                queuedSlide = true;
            }
        }

        private float UpdateLook()
        {
            Mouse mouse = Mouse.current;
            if (mouse == null)
            {
                return 0f;
            }

            float sensitivity = Mathf.Pow(Mathf.Max(0.01f, settings.Sensitivity), 1.35f);
            Vector2 delta = mouse.delta.ReadValue() * mouseScale * sensitivity;
            yaw += delta.x;
            pitch += settings.InvertY ? delta.y : -delta.y;
            pitch = Mathf.Clamp(pitch, -87f, 87f);
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            return delta.x * Mathf.Deg2Rad;
        }

        private void UpdateCamera(float deltaTime, float turnDelta)
        {
            recoilPitchSpring.Tick(deltaTime);
            recoilYawSpring.Tick(deltaTime);
            bool sprinting = Weapon != null && Weapon.IsSprinting;
            movementFeedback.Tick(deltaTime, HorizontalSpeed, lastInput.Move.x, turnDelta,
                Movement.State.Grounded, sprinting, Movement.State.Sliding,
                Weapon != null && Weapon.IsAiming, crouching, settings.ReduceMotion);

            float shake = 0f;
            if (shakeTimer > 0f)
            {
                shakeTimer = Mathf.Max(0f, shakeTimer - deltaTime);
                float falloff = shakeDuration > 0f ? shakeTimer / shakeDuration : 0f;
                shake = shakeStrength * falloff * falloff;
                if (shakeTimer <= 0f)
                {
                    shakeStrength = 0f;
                    shakeDuration = 0f;
                }
            }

            float shakeX = (Mathf.PerlinNoise(Time.unscaledTime * 38f, 0.31f) - 0.5f) * 2f * shake;
            float shakeY = (Mathf.PerlinNoise(0.73f, Time.unscaledTime * 42f) - 0.5f) * 2f * shake;
            float eyeLocalY = EyeHeight;
            ViewCamera.transform.localPosition = new Vector3(
                movementFeedback.BobX + shakeX * 0.12f,
                eyeLocalY + movementFeedback.VerticalOffset + shakeY * 0.12f,
                0f);
            ViewCamera.transform.localRotation = Quaternion.Euler(
                pitch - recoilPitchSpring.Value * Mathf.Rad2Deg + movementFeedback.PitchOffset + shakeY * 1.6f,
                recoilYawSpring.Value * Mathf.Rad2Deg + shakeX * 1.6f,
                movementFeedback.Roll);

            float targetFov = settings.FieldOfView + movementFeedback.FovModifier
                + (Weapon != null ? Weapon.FovModifier : 0f);
            ViewCamera.fieldOfView = Mathf.Lerp(ViewCamera.fieldOfView, targetFov, 1f - Mathf.Exp(-12f * deltaTime));

            if (movementFeedback.StepTriggered && IsGrounded)
            {
                ImpactMaterial surface = DetectGroundMaterial();
                sounds?.Play(FootstepSounds.For(surface), Mathf.Lerp(0.25f, 0.5f, Mathf.Clamp01(HorizontalSpeed / 10f)));
                Footstep?.Invoke();
            }
        }

        private ImpactMaterial DetectGroundMaterial()
        {
            Vector3 origin = transform.position + Vector3.up * Mathf.Max(0.15f, Controller.height * 0.5f - Controller.skinWidth);
            if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 2.2f, ~0, QueryTriggerInteraction.Ignore))
            {
                return hit.collider.GetComponentInParent<ImpactSurface>()?.Surface ?? ImpactMaterial.Default;
            }

            return ImpactMaterial.Default;
        }

        private void UpdateCapsule()
        {
            if (headCollider != null)
            {
                headCollider.transform.localPosition = new Vector3(0f, EyeHeight, 0f);
            }

            float targetHeight = crouching || Movement.State.Sliding ? crouchingHeight : standingHeight;
            if (Mathf.Abs(Controller.height - targetHeight) > 0.01f)
            {
                Controller.height = Mathf.Lerp(Controller.height, targetHeight, 0.25f);
                Controller.center = new Vector3(0f, Controller.height * 0.5f, 0f);
            }
        }

        private static MovementSettings ScaleMovement(MovementSettings source, ClassDefinition selectedClass)
        {
            return new MovementSettings
            {
                WalkSpeed = source.WalkSpeed * selectedClass.MoveSpeedMultiplier,
                SprintSpeed = source.SprintSpeed * selectedClass.MoveSpeedMultiplier,
                CrouchSpeed = source.CrouchSpeed * selectedClass.MoveSpeedMultiplier,
                GroundAcceleration = source.GroundAcceleration,
                GroundFriction = source.GroundFriction,
                AirAcceleration = source.AirAcceleration,
                MaxAirAccelerationSpeed = source.MaxAirAccelerationSpeed,
                Gravity = source.Gravity,
                JumpSpeed = source.JumpSpeed * selectedClass.JumpMultiplier,
                SlideSpeed = source.SlideSpeed * selectedClass.MoveSpeedMultiplier,
                SlideDuration = source.SlideDuration,
                SlideCooldown = source.SlideCooldown,
                TerminalSpeed = source.TerminalSpeed,
                SlideJumpBoost = source.SlideJumpBoost,
                MaxHorizontalSpeed = source.MaxHorizontalSpeed
            };
        }

        private void OnDestroy()
        {
            ControlEnabled = false;
        }
    }
}
