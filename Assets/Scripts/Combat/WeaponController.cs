using System;
using System.Collections.Generic;
using BalkanBlock.Audio;
using BalkanBlock.Core;
using BalkanBlock.Effects;
using BalkanBlock.Movement;
using UnityEngine;
using UnityEngine.InputSystem;
using Random = UnityEngine.Random;

namespace BalkanBlock.Combat
{
    [RequireComponent(typeof(Health))]
    [DisallowMultipleComponent]
    public sealed class WeaponController : MonoBehaviour
    {
        public event Action<WeaponDefinition, int, int, bool> AmmoChanged;
        public event Action<DamageInfo> HitConfirmed;
        public event Action<WeaponDefinition, Vector3, Vector3, bool, bool> Fired;
        public event Action<WeaponDefinition> ReloadCompleted;

        public bool AuthorityDriven { get; set; }
        public bool IsAiming { get; private set; }
        public bool IsSprinting => player != null && player.Movement != null && player.CurrentInput.Sprint
            && player.IsGrounded && !player.IsSliding
            && player.HorizontalSpeed > player.Movement.Settings.WalkSpeed * 0.8f;
        public float FovModifier => adsBlend * -15f;
        public float VisualKick => recoilSpring.Value;
        public float CrosshairBloom => shotBloom;
        public float CurrentSpread
        {
            get
            {
                if (models.Count == 0)
                {
                    return 0f;
                }

                WeaponDefinition definition = models[currentIndex].Definition;
                float movementSpread = player != null && player.IsSliding ? 1.75f
                    : player != null && player.HorizontalSpeed > 8f ? 1.35f : 1f;
                float spread = Mathf.Lerp(definition.HipSpread, definition.AdsSpread, adsBlend) * movementSpread;
                return spread;
            }
        }
        public WeaponDefinition CurrentWeapon => models.Count == 0 ? null : models[currentIndex].Definition;
        public int CurrentIndex => currentIndex;
        public int CurrentAmmo => models.Count == 0 ? 0 : models[currentIndex].AmmoInMagazine;
        public int CurrentReserve => models.Count == 0 ? 0 : models[currentIndex].ReserveAmmo;
        public bool IsReloading => models.Count > 0 && models[currentIndex].IsReloading;
        public bool IsSwitchingWeapon => switchTimer > 0f;
        public float CurrentReloadRemaining => models.Count == 0 ? 0f : models[currentIndex].ReloadRemaining;
        public bool NeedsAmmo
        {
            get
            {
                foreach (WeaponModel model in models)
                {
                    if (model.ReserveAmmo < model.Definition.StartingReserve * 2)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        private readonly List<WeaponModel> models = new List<WeaponModel>();
        private readonly List<Transform> modelRoots = new List<Transform>();
        private readonly List<Transform> muzzles = new List<Transform>();
        private readonly RaycastHit[] raycastBuffer = new RaycastHit[32];
        private readonly RecoilSpring recoilSpring = new RecoilSpring();
        private Camera viewCamera;
        private FirstPersonController player;
        private Health ownerHealth;
        private SoundBank sounds;
        private EffectsSystem effects;
        private SettingsModel settings;
        private int currentIndex;
        private Transform weaponSocket;
        private Transform muzzle;
        private Light muzzleLight;
        private float shotBloom;
        private float adsBlend;
        private float swayX;
        private float swayY;
        private Material darkMetal;
        private Material metal;
        private Material wood;
        private Material accent;
        private WeaponDefinition lastNotifiedWeapon;
        private int lastNotifiedAmmo;
        private int lastNotifiedReserve;
        private bool lastNotifiedReloading;
        private bool hasNotifiedAmmo;
        private const float SwitchDuration = 0.28f;
        private float switchTimer;

        private void Awake()
        {
            ownerHealth = GetComponent<Health>();
            player = GetComponent<FirstPersonController>();
        }

        public void Initialize(Camera camera, SoundBank soundBank, EffectsSystem effectSystem, SettingsModel model)
        {
            viewCamera = camera;
            if (player == null)
            {
                player = GetComponent<FirstPersonController>();
            }

            sounds = soundBank;
            effects = effectSystem;
            settings = model;
            CreateMaterials();
            CreateModels();
            SwitchWeapon(0, false);
        }

        public void ApplySettings(SettingsModel model)
        {
            settings = model;
        }

        private void Update()
        {
            if (!isActiveAndEnabled || viewCamera == null || ownerHealth == null || !ownerHealth.IsAlive)
            {
                return;
            }

            Mouse mouse = Mouse.current;
            Keyboard keyboard = Keyboard.current;
            WeaponModel current = models[currentIndex];
            bool acceptsInput = player == null || player.InputCaptured;
            bool wasReloading = current.IsReloading;
            foreach (WeaponModel model in models)
            {
                model.Tick(Time.deltaTime);
            }

            if (wasReloading && !current.IsReloading)
            {
                sounds?.Play(SoundId.ReloadDone, 0.62f);
                ReloadCompleted?.Invoke(current.Definition);
            }

            IsAiming = CanAim(mouse != null && mouse.rightButton.isPressed, current.IsReloading,
                IsSprinting, player != null && player.IsSliding);
            adsBlend = Mathf.Lerp(adsBlend, IsAiming ? 1f : 0f, 1f - Mathf.Exp(-14f * Time.deltaTime));
            shotBloom = Mathf.Lerp(shotBloom, 0f, 1f - Mathf.Exp(-9f * Time.deltaTime));
            if (acceptsInput && !AuthorityDriven && keyboard != null)
            {
                if (keyboard.digit1Key.wasPressedThisFrame) SwitchWeapon(0);
                if (keyboard.digit2Key.wasPressedThisFrame) SwitchWeapon(1);
                if (keyboard.digit3Key.wasPressedThisFrame) SwitchWeapon(2);
                if (keyboard.rKey.wasPressedThisFrame) Reload();
            }

            if (acceptsInput && !AuthorityDriven && !(player?.SuppressFireThisFrame ?? false))
            {
                bool wantsFire = mouse != null && mouse.leftButton.isPressed;
                bool firePressed = mouse != null && mouse.leftButton.wasPressedThisFrame;
                if (current.Definition.Automatic ? wantsFire : firePressed)
                {
                    Fire();
                }
            }

            UpdateWeaponPose(Time.deltaTime, mouse);
            NotifyAmmo();
        }

        public static bool CanAim(bool wantsAim, bool reloading, bool sprinting, bool sliding)
        {
            return wantsAim && !reloading && !sprinting && !sliding;
        }

        public void SwitchWeapon(int index, bool playSound = true)
        {
            if (models.Count == 0 || index < 0 || index >= models.Count || index == currentIndex && modelRoots[index].gameObject.activeSelf)
            {
                return;
            }

            for (int i = 0; i < modelRoots.Count; i++)
            {
                modelRoots[i].gameObject.SetActive(i == index);
            }

            currentIndex = index;
            muzzle = muzzles[index];
            IsAiming = false;
            adsBlend = 0f;
            recoilSpring.Reset();
            shotBloom = 0f;
            if (muzzleLight != null)
            {
                muzzleLight.intensity = 0f;
            }

            if (playSound)
            {
                switchTimer = SwitchDuration;
                sounds?.Play(SoundId.Click, 0.7f);
            }

            NotifyAmmo();
        }

        public void Reload()
        {
            WeaponModel current = models[currentIndex];
            if (current.StartReload())
            {
                sounds?.Play(SoundId.Reload, 0.8f);
                NotifyAmmo();
            }
        }

        public void RefillAll()
        {
            foreach (WeaponModel model in models)
            {
                model.Refill();
            }

            NotifyAmmo();
        }

        public void AddAmmo(int amount)
        {
            models[currentIndex].AddReserve(amount);
            NotifyAmmo();
        }

        public void AddReserveAll(int amount)
        {
            foreach (WeaponModel model in models)
            {
                model.AddReserve(amount);
            }

            NotifyAmmo();
        }

        public void ApplyAuthorityState(int weaponIndex, int ammo, int reserve, float reloadRemaining)
        {
            if (models.Count == 0)
            {
                return;
            }

            int target = Mathf.Clamp(weaponIndex, 0, models.Count - 1);
            bool changed = target != currentIndex;
            for (int i = 0; i < modelRoots.Count; i++)
            {
                modelRoots[i].gameObject.SetActive(i == target);
            }

            currentIndex = target;
            if (changed)
            {
                switchTimer = SwitchDuration * 0.75f;
                IsAiming = false;
                adsBlend = 0f;
            }

            muzzle = muzzles[target];
            models[target].ApplyAuthorityState(ammo, reserve, reloadRemaining);
            NotifyAmmo();
        }

        public void ResetPresentation()
        {
            IsAiming = false;
            adsBlend = 0f;
            recoilSpring.Reset();
            shotBloom = 0f;
            swayX = 0f;
            swayY = 0f;
            switchTimer = 0f;
            if (muzzleLight != null)
            {
                muzzleLight.intensity = 0f;
            }

            if (weaponSocket != null)
            {
                WeaponDefinition definition = models[currentIndex].Definition;
                Vector3 hip = definition.Id == "dalekovid"
                    ? new Vector3(0.30f, -0.27f, 0.50f)
                    : definition.Id == "domaca"
                        ? new Vector3(0.29f, -0.27f, 0.44f)
                        : new Vector3(0.27f, -0.24f, 0.46f);
                weaponSocket.localPosition = hip;
                weaponSocket.localRotation = Quaternion.identity;
            }
        }

        public void ApplyVisualKick(WeaponDefinition definition)
        {
            if (definition == null)
            {
                return;
            }

            float motion = settings != null && settings.ReduceMotion ? 0.3f : 1f;
            recoilSpring.Impulse(definition.VisualRecoil * motion);
            shotBloom = Mathf.Min(1.5f, shotBloom + (definition.Pellets > 1 ? 1.1f : 0.7f));
            if (muzzleLight != null)
            {
                muzzleLight.intensity = definition.Pellets > 1 ? 4.2f : 2.8f;
            }
        }

        private void Fire()
        {
            WeaponModel model = models[currentIndex];
            if (!model.TryFire())
            {
                if (!model.IsReloading && model.AmmoInMagazine <= 0)
                {
                    sounds?.Play(SoundId.Empty, 0.55f);
                    Reload();
                }

                return;
            }

            WeaponDefinition definition = model.Definition;
            float spread = CurrentSpread;
            bool anyHit = false;
            bool anyHeadshot = false;
            bool hasImpactSound = false;
            SoundId impactSound = SoundId.ImpactStone;
            Vector3 impactPosition = Vector3.zero;
            Vector3 firstEnd = viewCamera.transform.position + viewCamera.transform.forward * definition.Range;
            for (int pellet = 0; pellet < Mathf.Max(1, definition.Pellets); pellet++)
            {
                Vector3 direction = viewCamera.transform.forward;
                direction += viewCamera.transform.right * Random.Range(-spread, spread);
                direction += viewCamera.transform.up * Random.Range(-spread, spread);
                direction.Normalize();

                int hitCount = Physics.RaycastNonAlloc(viewCamera.transform.position, direction, raycastBuffer, definition.Range, ~0, QueryTriggerInteraction.Ignore);
                RaycastHit? validHit = null;
                float nearestDistance = float.PositiveInfinity;
                for (int i = 0; i < hitCount; i++)
                {
                    RaycastHit hit = raycastBuffer[i];
                    Health health = hit.collider.GetComponentInParent<Health>();
                    if ((health == ownerHealth || hit.collider.transform.IsChildOf(ownerHealth.transform)) || hit.distance >= nearestDistance)
                    {
                        continue;
                    }

                    nearestDistance = hit.distance;
                    validHit = hit;
                }

                Vector3 end = validHit.HasValue ? validHit.Value.point : viewCamera.transform.position + direction * definition.Range;
                if (pellet == 0)
                {
                    firstEnd = end;
                }

                effects?.SpawnTracer(muzzle.position, end);
                if (validHit.HasValue)
                {
                    RaycastHit hit = validHit.Value;
                    Health target = hit.collider.GetComponentInParent<Health>();
                    if (target != null && target.IsAlive)
                    {
                        bool headshot = target.WasHeadshot(hit.collider);
                        float damage = WeaponModel.CalculateDamage(definition, headshot);
                        DamageInfo info = new DamageInfo(ownerHealth, damage, hit.point, direction, headshot, definition.Id);
                        target.TakeDamage(info);
                        HitConfirmed?.Invoke(info);
                        anyHit = true;
                        anyHeadshot |= headshot;
                    }

                    ImpactMaterial impactMaterial = target != null
                        ? ImpactMaterial.Flesh
                        : hit.collider.GetComponentInParent<ImpactSurface>()?.Surface ?? ImpactMaterial.Default;
                    effects?.SpawnImpact(hit.point, hit.normal, impactMaterial);
                    if (!hasImpactSound)
                    {
                        hasImpactSound = true;
                        impactSound = ImpactSounds.For(impactMaterial);
                        impactPosition = hit.point;
                    }
                }
            }

            PlayWeaponSound(definition.Id);
            effects?.SpawnMuzzle(muzzle.position, viewCamera.transform.forward);
            effects?.SpawnShell(muzzle.position, viewCamera.transform.right);
            sounds?.Play(SoundId.Shell, 0.12f);
            player.AddRecoil(definition.RecoilPitch * Mathf.Lerp(1f, 0.72f, adsBlend), Random.Range(-definition.RecoilYaw, definition.RecoilYaw));
            ApplyVisualKick(definition);
            if (hasImpactSound)
            {
                sounds?.PlayAt(impactSound, impactPosition, 0.42f);
            }

            if (anyHit)
            {
                sounds?.Play(anyHeadshot ? SoundId.Headshot : SoundId.Hit, anyHeadshot ? 0.62f : 0.35f);
            }

            Fired?.Invoke(definition, viewCamera.transform.position, firstEnd, anyHit, anyHeadshot);
            NotifyAmmo();
        }

        private void UpdateWeaponPose(float deltaTime, Mouse mouse)
        {
            if (weaponSocket == null)
            {
                return;
            }

            Vector2 mouseDelta = mouse != null ? mouse.delta.ReadValue() : Vector2.zero;
            swayX = Mathf.Lerp(swayX, Mathf.Clamp(-mouseDelta.x * 0.00008f, -0.025f, 0.025f), 1f - Mathf.Exp(-10f * deltaTime));
            swayY = Mathf.Lerp(swayY, Mathf.Clamp(-mouseDelta.y * 0.00008f, -0.025f, 0.025f), 1f - Mathf.Exp(-10f * deltaTime));
            recoilSpring.Tick(deltaTime);
            float recoilKick = recoilSpring.Value;
            switchTimer = Mathf.Max(0f, switchTimer - deltaTime);
            float switchProgress = switchTimer > 0f ? 1f - switchTimer / SwitchDuration : 1f;
            float switchCurve = switchTimer > 0f ? Mathf.Sin(switchProgress * Mathf.PI) : 0f;
            if (muzzleLight != null)
            {
                muzzleLight.intensity = Mathf.Lerp(muzzleLight.intensity, 0f, 1f - Mathf.Exp(-32f * deltaTime));
            }

            WeaponModel current = models[currentIndex];
            float reloadProgress = current.IsReloading ? 1f - current.ReloadRemaining / Mathf.Max(0.01f, current.Definition.ReloadDuration) : 0f;
            float reloadCurve = current.IsReloading ? Mathf.Sin(reloadProgress * Mathf.PI) : 0f;
            float reloadTwist = current.IsReloading ? Mathf.Sin(reloadProgress * Mathf.PI * 2f) : 0f;
            Vector3 hip = new Vector3(0.27f, -0.24f, 0.46f);
            Vector3 ads = new Vector3(0f, -0.155f, 0.34f);
            if (current.Definition.Id == "dalekovid")
            {
                hip = new Vector3(0.30f, -0.27f, 0.50f);
                ads = new Vector3(0f, -0.17f, 0.39f);
            }
            else if (current.Definition.Id == "domaca")
            {
                hip = new Vector3(0.29f, -0.27f, 0.44f);
                ads = new Vector3(0f, -0.175f, 0.35f);
            }

            Vector3 target = Vector3.Lerp(hip, ads, adsBlend);
            float swayScale = settings.ReduceMotion ? 0f : 1f;
            target.x += swayX * swayScale + recoilKick * 0.16f;
            target.y += swayY * swayScale + recoilKick * 0.10f - reloadCurve * 0.18f - switchCurve * 0.24f;
            target.z -= recoilKick * 1.25f;
            weaponSocket.localPosition = Vector3.Lerp(weaponSocket.localPosition, target, 1f - Mathf.Exp(-22f * deltaTime));
            Quaternion targetRotation = Quaternion.Euler(
                recoilKick * 10.5f,
                recoilKick * 1.8f,
                reloadCurve * 0.72f + reloadTwist * 0.18f + switchCurve * 0.5f);
            weaponSocket.localRotation = Quaternion.Slerp(
                weaponSocket.localRotation,
                targetRotation,
                1f - Mathf.Exp(-26f * deltaTime));
        }

        private void NotifyAmmo()
        {
            if (models.Count == 0)
            {
                return;
            }

            WeaponModel model = models[currentIndex];
            if (hasNotifiedAmmo && lastNotifiedWeapon == model.Definition && lastNotifiedAmmo == model.AmmoInMagazine
                && lastNotifiedReserve == model.ReserveAmmo && lastNotifiedReloading == model.IsReloading)
            {
                return;
            }

            hasNotifiedAmmo = true;
            lastNotifiedWeapon = model.Definition;
            lastNotifiedAmmo = model.AmmoInMagazine;
            lastNotifiedReserve = model.ReserveAmmo;
            lastNotifiedReloading = model.IsReloading;
            AmmoChanged?.Invoke(model.Definition, model.AmmoInMagazine, model.ReserveAmmo, model.IsReloading);
        }

        private void PlayWeaponSound(string id)
        {
            SoundId sound = id switch
            {
                "domaca" => SoundId.Shotgun,
                "dalekovid" => SoundId.Sniper,
                _ => SoundId.Rifle
            };
            sounds?.Play(sound, 0.9f);
        }

        private void CreateMaterials()
        {
            darkMetal = MakeMaterial(new Color(0.08f, 0.10f, 0.12f), 0.55f);
            metal = MakeMaterial(new Color(0.28f, 0.32f, 0.34f), 0.65f);
            wood = MakeMaterial(new Color(0.40f, 0.22f, 0.10f), 0.08f);
            accent = MakeMaterial(new Color(0.91f, 0.55f, 0.08f), 0.25f);
        }

        private void CreateModels()
        {
            weaponSocket = new GameObject("WeaponSocket").transform;
            weaponSocket.SetParent(viewCamera.transform, false);
            weaponSocket.localPosition = new Vector3(0.27f, -0.24f, 0.46f);
            weaponSocket.localScale = Vector3.one;
            GameObject muzzleLightObject = new GameObject("MuzzleLight");
            muzzleLightObject.transform.SetParent(weaponSocket, false);
            muzzleLightObject.transform.localPosition = new Vector3(0f, 0.02f, 0.76f);
            muzzleLight = muzzleLightObject.AddComponent<Light>();
            muzzleLight.type = LightType.Point;
            muzzleLight.color = new Color(1f, 0.58f, 0.18f);
            muzzleLight.intensity = 0f;
            muzzleLight.range = 3.2f;
            muzzleLight.shadows = LightShadows.None;
            muzzleLight.renderMode = LightRenderMode.Auto;

            foreach (WeaponDefinition definition in Balance.Weapons)
            {
                Transform root = new GameObject(definition.DisplayName).transform;
                root.SetParent(weaponSocket, false);
                root.gameObject.SetActive(false);
                BuildGun(root, definition);
                models.Add(new WeaponModel(definition));
                modelRoots.Add(root);
                muzzles.Add(CreateCube(root, new Vector3(0f, 0.035f, definition.Id == "dalekovid" ? 1.05f : 0.78f), new Vector3(0.07f, 0.07f, 0.20f), darkMetal).transform);
            }
        }

        private void BuildGun(Transform root, WeaponDefinition definition)
        {
            CreateCube(root, new Vector3(0f, 0f, 0.24f), new Vector3(0.13f, 0.15f, 0.58f), darkMetal);
            CreateCube(root, new Vector3(0f, 0.015f, 0.61f), new Vector3(0.065f, 0.065f, definition.Id == "dalekovid" ? 0.68f : 0.42f), metal);
            CreateCube(root, new Vector3(0f, -0.13f, 0.06f), new Vector3(0.09f, 0.22f, 0.12f), wood);
            CreateCube(root, new Vector3(0f, -0.15f, 0.30f), new Vector3(0.09f, definition.Id == "domaca" ? 0.13f : 0.24f, 0.14f), metal);
            CreateCube(root, new Vector3(0f, 0.01f, 0.14f), new Vector3(0.12f, 0.14f, 0.28f), definition.Id == "domaca" ? wood : darkMetal);
            CreateCube(root, new Vector3(0f, 0.105f, 0.23f), new Vector3(0.05f, 0.045f, 0.10f), accent);

            if (definition.Id == "dalekovid")
            {
                CreateCube(root, new Vector3(0f, 0.16f, 0.28f), new Vector3(0.10f, 0.10f, 0.36f), darkMetal);
                CreateCube(root, new Vector3(0f, 0.16f, 0.48f), new Vector3(0.13f, 0.13f, 0.08f), metal);
            }
            else if (definition.Id == "domaca")
            {
                CreateCube(root, new Vector3(0f, -0.02f, 0.58f), new Vector3(0.15f, 0.15f, 0.26f), wood);
            }
        }

        private static GameObject CreateCube(Transform parent, Vector3 position, Vector3 scale, Material material)
        {
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "Gun part";
            cube.transform.SetParent(parent, false);
            cube.transform.localPosition = position;
            cube.transform.localScale = scale;
            Collider collider = cube.GetComponent<Collider>();
            if (collider != null)
            {
                collider.enabled = false;
                Destroy(collider);
            }

            MeshRenderer renderer = cube.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            cube.layer = 2;
            return cube;
        }

        private static Material MakeMaterial(Color color, float gloss)
        {
            Shader shader = Shader.Find("Standard");
            if (shader == null)
            {
                shader = Resources.Load<Material>("BalkanBlockDefaultLit")?.shader;
            }

            return new Material(shader)
            {
                name = "BB Gun Material",
                color = color,
                hideFlags = HideFlags.HideAndDontSave
            };
        }
    }
}
