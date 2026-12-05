using System;
using System.Collections.Generic;
using System.Linq;
using BalkanBlock.AI;
using BalkanBlock.Audio;
using BalkanBlock.Combat;
using BalkanBlock.Effects;
using BalkanBlock.Movement;
using BalkanBlock.Networking;
using BalkanBlock.UI;
using BalkanBlock.World;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace BalkanBlock.Core
{
    [DisallowMultipleComponent]
    public sealed class GameBootstrap : MonoBehaviour
    {
        [SerializeField] private float matchDuration = 180f;
        [SerializeField] private int scoreLimit = 20;
        [SerializeField] private int botCount = 7;

        public SettingsModel Settings { get; private set; } = new SettingsModel();
        public ClassDefinition SelectedClass { get; private set; } = Balance.Soldier;
        public GameUI Ui { get; private set; }
        public FirstPersonController Player { get; private set; }
        public MatchManager Match { get; private set; }
        public VoxelWorld Arena { get; private set; }
        public EffectsSystem Effects { get; private set; }
        public SoundBank Sounds { get; private set; }
        public GrenadeSystem Grenades { get; private set; }
        public NetworkSession Network { get; private set; }
        public IReadOnlyList<BotController> Bots => bots;

        private enum BootstrapState
        {
            Menu,
            Playing,
            Paused,
            Results
        }

        private readonly List<BotController> bots = new List<BotController>();
        private Camera menuCamera;
        private AudioListener menuListener;
        private BootstrapState state;
        private float hudRefreshTimer;
        private float menuTime;
        private bool onlineClient;
        private bool firstFrameLogged;
        private readonly List<ushort> botNetworkIds = new List<ushort>();
        private readonly Dictionary<ushort, BotController> clientBots = new Dictionary<ushort, BotController>();
        private readonly Dictionary<ushort, string> networkNames = new Dictionary<ushort, string>();
        private NetInputFlags pendingNetworkFlags;
        private int pendingNetworkWeapon = -1;

        private void Awake()
        {
            StartupDiagnostics.Mark("awake_begin");
            Time.timeScale = 1f;
            Settings = SettingsStore.Load();
            SettingsStore.Apply(Settings);
            QualitySettings.vSyncCount = 0;
            StartupDiagnostics.Mark("settings_ready");
            BuildLighting();
            StartupDiagnostics.Mark("lighting_ready");
            BuildSystems();
            StartupDiagnostics.Mark("systems_ready");
            BuildMenuCamera();
            StartupDiagnostics.Mark("menu_camera_ready");
            BuildPlayer();
            StartupDiagnostics.Mark("player_ready");
            BuildBots();
            StartupDiagnostics.Mark("bots_ready");
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (!Array.Exists(Environment.GetCommandLineArgs(), argument => argument == "--no-update"))
            {
                gameObject.AddComponent<BalkanBlock.Update.GameUpdater>();
            }
#endif
            StartupDiagnostics.Mark("awake_end");
        }

        private void Start()
        {
            StartupDiagnostics.Mark("start_begin");
            Ui = gameObject.AddComponent<GameUI>();
            Ui.Initialize(this);
            EnterMenu();
            StartupDiagnostics.Mark("menu_ready");
            string[] args = Environment.GetCommandLineArgs();
            string name = GetArgument(args, "--name", "Igrac");
            string room = GetArgument(args, "--code", "BALKAN");
            int port = int.TryParse(GetArgument(args, "--port", "7777"), out int parsedPort) ? parsedPort : 7777;
            if (Array.Exists(args, argument => argument == "--cloud-host"))
            {
                Network.AutoStartWhenClientJoins = Array.Exists(args, argument => argument == "--online-autostart");
                Network.HostCloud(room, name);
                Ui.ShowOnlineMenu();
            }
            else if (Array.Exists(args, argument => argument == "--cloud-join"))
            {
                Network.JoinCloud(room, name, SelectedClass.Id);
                Ui.ShowOnlineMenu();
            }
            else if (Array.Exists(args, argument => argument == "--host"))
            {
                Network.AutoStartWhenClientJoins = Array.Exists(args, argument => argument == "--online-autostart");
                Network.Host(port, GetArgument(args, "--bind", "0.0.0.0"), name, room);
                Ui.ShowOnlineMenu();
            }
            else if (Array.Exists(args, argument => argument == "--join"))
            {
                Network.Join(GetArgument(args, "--join", "127.0.0.1"), port, name, room, SelectedClass.Id);
                Ui.ShowOnlineMenu();
            }
            else if (Array.Exists(args, argument => argument == "--autostart"))
            {
                StartMatch();
            }

            StartupDiagnostics.Mark("start_end");
        }

        private void Update()
        {
            if (!firstFrameLogged)
            {
                firstFrameLogged = true;
                StartupDiagnostics.Mark("first_update");
            }

            Keyboard keyboard = Keyboard.current;
            if (onlineClient && state == BootstrapState.Playing)
            {
                CaptureClientNetworkActions(keyboard);
            }

            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
            {
                if (state == BootstrapState.Playing)
                {
                    PauseGame();
                }
                else if (state == BootstrapState.Paused)
                {
                    ResumeGame();
                }
                else if (state == BootstrapState.Results)
                {
                    ReturnToMenu();
                }
            }

            if (state == BootstrapState.Menu)
            {
                UpdateMenuCamera();
            }

            if (state == BootstrapState.Playing && Match?.Session != null)
            {
                hudRefreshTimer -= Time.unscaledDeltaTime;
                if (hudRefreshTimer <= 0f)
                {
                    hudRefreshTimer = 0.1f;
                    Ui.RefreshHud();
                }
            }
        }

        public void StartMatch()
        {
            if (Network.Role == OnlineRole.Host)
            {
                Network.BeginMatch();
                return;
            }

            if (Network.Role == OnlineRole.Client)
            {
                Network.RequestRematch();
                return;
            }

            StartMatchCore(false, null);
        }

        public void StartOnlineHostMatch(NetStartMatch start)
        {
            List<NetMember> remote = start.Members.Where(member => member.Id != 0).ToList();
            StartMatchCore(false, remote);
        }

        public void StartOnlineClientMatch(NetStartMatch start)
        {
            NetMember localMember = start.Members.Find(member => member.Id == Network.LocalPlayerId) ?? start.Members[0];
            SelectedClass = Balance.Classes.FirstOrDefault(definition => definition.Id == localMember.ClassId) ?? Balance.Soldier;
            List<NetMember> remote = start.Members.Where(member => member.Id != Network.LocalPlayerId).ToList();
            StartMatchCore(true, remote);
            Match.LocalNetworkId = Network.LocalPlayerId;
            NetworkTelemetry.Log("client_match_ready", $"\"playerId\":{Network.LocalPlayerId},\"remote\":{remote.Count}");
        }

        private void StartMatchCore(bool client, List<NetMember> remoteMembers)
        {
            Match.StopMatch();
            Effects.Clear();
            if (Arena.Data == null)
            {
                Arena.Initialize(Effects);
            }
            else
            {
                Arena.ResetForMatch();
            }

            Effects.Initialize(Arena.Palette, Settings);
            Grenades.Initialize(Effects, Sounds, Arena.Palette);
            Grenades.enabled = true;
            onlineClient = client;
            pendingNetworkFlags = NetInputFlags.None;
            pendingNetworkWeapon = -1;
            botNetworkIds.Clear();
            clientBots.Clear();
            networkNames.Clear();
            Arena.SetPresentationOnly(client);
            Player.AuthorityDriven = client;
            Player.Weapon.AuthorityDriven = client;

            SelectedClass = Balance.Classes[Balance.GetClassIndex(SelectedClass)];
            Player.gameObject.SetActive(true);
            Player.Configure(Settings, Sounds, SelectedClass, Arena, Grenades);
            Player.ViewCamera.enabled = false;
            Player.ViewCamera.tag = "Untagged";

            List<Vector3> enemyPositions = new List<Vector3>();
            SpawnPoint playerSpawn = Arena.GetSpawn(Array.Empty<Vector3>());
            Player.Respawn(playerSpawn);
            enemyPositions.Add(Player.transform.position);
            List<ushort> reservedIds = remoteMembers?.Select(member => member.Id).ToList() ?? new List<ushort>();
            ushort nextBotId = 1;
            string[] names = NameLibrary.BotNames;

            for (int i = 0; i < bots.Count; i++)
            {
                BotController bot = bots[i];
                bot.gameObject.SetActive(true);
                SpawnPoint spawn = Arena.GetSpawn(enemyPositions.ToArray());
                ushort networkId = 0;
                if (client)
                {
                    NetMember member = remoteMembers != null && i < remoteMembers.Count ? remoteMembers[i] : null;
                    networkId = member?.Id ?? (ushort)(100 + i);
                    string displayName = member?.Name ?? $"Bot {i + 1}";
                    string classId = member?.ClassId ?? "vojnik";
                    bot.SetNetworkIdentity($"p{networkId}", displayName, classId, false, true);
                    bot.enabled = false;
                    if (member != null)
                    {
                        clientBots[networkId] = bot;
                        networkNames[networkId] = displayName;
                    }
                }
                else if (remoteMembers != null && i < remoteMembers.Count)
                {
                    NetMember member = remoteMembers[i];
                    networkId = member.Id;
                    bot.SetNetworkIdentity($"p{networkId}", member.Name, member.ClassId, true, false);
                    bot.enabled = true;
                    networkNames[networkId] = member.Name;
                }
                else
                {
                    while (reservedIds.Contains(nextBotId) || nextBotId == 0)
                    {
                        nextBotId++;
                    }

                    networkId = nextBotId++;
                    bot.SetNetworkIdentity($"bot-{i}", names[i % names.Length], "vojnik", false, false);
                    bot.enabled = true;
                }

                botNetworkIds.Add(networkId);
                bot.Respawn(spawn);
                enemyPositions.Add(bot.transform.position);
            }

            if (client)
            {
                Match.StartClientMatch(Player, bots, matchDuration, scoreLimit);
                Match.LocalNetworkId = Network.LocalPlayerId;
            }
            else
            {
                Match.StartMatch(Player, bots, Arena, Effects, Sounds, matchDuration, scoreLimit);
            }

            menuCamera.enabled = false;
            menuListener.enabled = false;
            menuCamera.tag = "Untagged";
            Player.ViewCamera.enabled = true;
            Player.ViewCamera.tag = "MainCamera";
            state = BootstrapState.Playing;
            Ui.ShowHud();
            Ui.RefreshHud();
            Player.RequestCursorLock();
            NetworkTelemetry.Log("local_match_started", $"\"onlineClient\":{client},\"bots\":{bots.Count}");
        }

        public void PauseGame()
        {
            if (state != BootstrapState.Playing || Match?.Session == null || Match.Session.Phase != MatchPhase.Playing)
            {
                return;
            }

            if (onlineClient)
            {
                state = BootstrapState.Paused;
                Player.SetControlEnabled(false);
                pendingNetworkFlags = NetInputFlags.None;
                pendingNetworkWeapon = -1;
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                Ui.ShowPause();
                return;
            }

            state = BootstrapState.Paused;
            Match.SetPaused(true);
            Grenades.enabled = false;
            foreach (BotController bot in bots)
            {
                bot.enabled = false;
            }

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            Ui.ShowPause();
        }

        public void ResumeGame()
        {
            if (state != BootstrapState.Paused)
            {
                return;
            }

            if (onlineClient)
            {
                state = BootstrapState.Playing;
                Player.SetControlEnabled(true);
                Player.RequestCursorLock();
                Ui.ShowHud();
                Ui.RefreshHud();
                return;
            }

            state = BootstrapState.Playing;
            Grenades.enabled = true;
            if (!onlineClient)
            {
                foreach (BotController bot in bots)
                {
                    bot.enabled = true;
                }
            }

            Match.SetPaused(false);
            Ui.ShowHud();
            Ui.RefreshHud();
        }

        public void ReturnToMenu()
        {
            ReturnToMenuCore();
            if (Network.Role != OnlineRole.Offline)
            {
                Network.Leave();
            }
        }

        private void ReturnToMenuCore()
        {
            Match.StopMatch();
            Grenades.Clear();
            Grenades.enabled = false;
            Effects.Clear();
            onlineClient = false;
            EnterMenu();
        }

        public void SelectClass(int index)
        {
            SelectedClass = Balance.Classes[Mathf.Clamp(index, 0, Balance.Classes.Count - 1)];
            Ui?.SetClass(SelectedClass);
            if (Player != null && state == BootstrapState.Playing)
            {
                Player.Configure(Settings, Sounds, SelectedClass, Arena, Grenades);
                int weaponIndex = Array.FindIndex(Balance.Weapons.ToArray(), weapon => weapon.Id == SelectedClass.PrimaryWeaponId);
                Player.Weapon.SwitchWeapon(Mathf.Max(0, weaponIndex));
                Player.Respawn(Arena.GetSpawn(Array.Empty<Vector3>()));
            }
        }

        public void SettingsChanged()
        {
            Settings.Clamp();
            SettingsStore.Apply(Settings);
            SettingsStore.Save(Settings);
            Sounds?.SetSettings(Settings);
            Effects?.ApplySettings(Settings);
            Player?.ApplySettings(Settings);
            Player?.Weapon.ApplySettings(Settings);
            if (Player?.ViewCamera != null)
            {
                Player.ViewCamera.fieldOfView = Settings.FieldOfView;
            }
        }

        public void SetQuality(int level)
        {
            Settings.QualityLevel = Mathf.Clamp(level, 0, 2);
            SettingsChanged();
            Ui?.ShowSettings(state == BootstrapState.Paused);
        }

        public void QuitGame()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void EnterMenu()
        {
            state = BootstrapState.Menu;
            if (Player != null)
            {
                Player.SetControlEnabled(false);
                Player.ViewCamera.enabled = false;
                Player.ViewCamera.tag = "Untagged";
                Player.gameObject.SetActive(false);
            }

            foreach (BotController bot in bots)
            {
                bot.enabled = false;
                bot.gameObject.SetActive(false);
            }

            menuCamera.enabled = true;
            menuListener.enabled = true;
            menuCamera.tag = "MainCamera";
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            Ui?.ShowMenu();
        }

        private void BuildLighting()
        {
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.30f, 0.40f, 0.52f);
            RenderSettings.ambientEquatorColor = new Color(0.34f, 0.35f, 0.32f);
            RenderSettings.ambientGroundColor = new Color(0.10f, 0.11f, 0.10f);
            RenderSettings.ambientIntensity = 1.02f;
            RenderSettings.reflectionIntensity = 0.9f;
            RenderSettings.fog = true;
            RenderSettings.fogColor = new Color(0.46f, 0.56f, 0.59f);
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogDensity = 0.00034f;

            bool lowQuality = Settings.QualityLevel == 0;
            QualitySettings.shadowDistance = lowQuality ? 32f : 58f;
            QualitySettings.shadowCascades = lowQuality ? 1 : 4;
            QualitySettings.shadowResolution = lowQuality ? ShadowResolution.Low : ShadowResolution.Medium;

            GameObject lightObject = new GameObject("Sunce");
            lightObject.transform.SetParent(transform, false);
            Light sun = lightObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.89f, 0.70f);
            sun.intensity = 1.22f;
            sun.shadows = lowQuality ? LightShadows.Hard : LightShadows.Soft;
            sun.shadowStrength = 0.82f;
            sun.shadowBias = 0.018f;
            sun.shadowNormalBias = 0.28f;
            lightObject.transform.rotation = Quaternion.Euler(48f, -32f, 0f);
            RenderSettings.sun = sun;

            Shader skyShader = Shader.Find("BalkanBlock/ProceduralSky");
            if (skyShader != null)
            {
                Material sky = new Material(skyShader)
                {
                    name = "BB Balkan Sky",
                    hideFlags = HideFlags.HideAndDontSave
                };
                sky.SetColor("_TopColor", new Color(0.04f, 0.09f, 0.15f));
                sky.SetColor("_HorizonColor", new Color(0.54f, 0.64f, 0.67f));
                sky.SetColor("_GroundColor", new Color(0.11f, 0.13f, 0.14f));
                sky.SetColor("_SunColor", new Color(1f, 0.78f, 0.48f));
                sky.SetVector("_SunDirection", -sun.transform.forward);
                sky.SetFloat("_SunSize", 0.016f);
                sky.SetFloat("_HazeDensity", 0.46f);
                RenderSettings.skybox = sky;
            }

            GameObject fillObject = new GameObject("Nebo_Fill");
            fillObject.transform.SetParent(transform, false);
            Light fill = fillObject.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.color = new Color(0.36f, 0.52f, 0.76f);
            fill.intensity = 0.28f;
            fill.shadows = LightShadows.None;
            fillObject.transform.rotation = Quaternion.Euler(72f, 128f, 0f);
        }

        private void BuildSystems()
        {
            Arena = gameObject.AddComponent<VoxelWorld>();
            Effects = gameObject.AddComponent<EffectsSystem>();
            Sounds = gameObject.AddComponent<SoundBank>();
            Grenades = gameObject.AddComponent<GrenadeSystem>();
            Network = gameObject.AddComponent<NetworkSession>();
            Network.Initialize(this);
            Match = gameObject.AddComponent<MatchManager>();
            Sounds.Initialize(Settings);
            Arena.Initialize(Effects);
            Effects.Initialize(Arena.Palette, Settings);
            Grenades.Initialize(Effects, Sounds, Arena.Palette);
            Grenades.enabled = false;
            Grenades.HitConfirmed += HandleGrenadeHit;
            Grenades.Thrown += HandleGrenadeThrown;
            Grenades.Exploded += HandleGrenadeExploded;
            Arena.PickupCollected += HandleArenaPickupCollected;
            Network.LobbyUpdated += Ui_SetLobby;
            Network.StatusChanged += Ui_SetNetworkStatus;
            Network.EventReceived += HandleNetworkEvent;
            Network.MatchStarted += HandleNetworkMatchStarted;
            Match.KillRecorded += Ui_AddKill;
            Match.PlayerRespawnCountdown += Ui_SetRespawn;
            Match.PlayerCoinsChanged += Ui_SetCoins;
            Match.PlayerPickedUp += Ui_PlayerPickedUp;
            Match.MatchEnded += HandleMatchEnded;
        }

        private void BuildMenuCamera()
        {
            GameObject cameraObject = new GameObject("MenuCamera", typeof(Camera), typeof(AudioListener));
            cameraObject.transform.SetParent(transform, false);
            menuCamera = cameraObject.GetComponent<Camera>();
            menuListener = cameraObject.GetComponent<AudioListener>();
            menuCamera.tag = "MainCamera";
            menuCamera.nearClipPlane = 0.1f;
            menuCamera.farClipPlane = 260f;
            menuCamera.fieldOfView = 58f;
            menuCamera.clearFlags = CameraClearFlags.Skybox;
            menuCamera.backgroundColor = new Color(0.08f, 0.15f, 0.20f);
            menuCamera.useOcclusionCulling = true;
            cameraObject.transform.position = new Vector3(19f, 13f, -24f);
            cameraObject.transform.LookAt(new Vector3(0f, 2f, 0f));
            menuTime = 0f;
        }

        private void BuildPlayer()
        {
            GameObject playerObject = new GameObject("Igrac");
            playerObject.transform.SetParent(transform, false);
            playerObject.SetActive(false);
            CharacterController controller = playerObject.AddComponent<CharacterController>();
            controller.height = 1.8f;
            controller.radius = 0.38f;
            controller.center = new Vector3(0f, 0.9f, 0f);
            playerObject.AddComponent<Health>();
            Player = playerObject.AddComponent<FirstPersonController>();
            WeaponController weapon = playerObject.AddComponent<WeaponController>();
            playerObject.SetActive(true);
            Player.Configure(Settings, Sounds, SelectedClass, Arena, Grenades);
            weapon.Initialize(Player.ViewCamera, Sounds, Effects, Settings);
            Player.SetControlEnabled(false);
            Player.ViewCamera.enabled = false;
            Player.ViewCamera.tag = "Untagged";
            weapon.HitConfirmed += HandleHitConfirmed;
            weapon.Fired += HandleWeaponFired;
            playerObject.SetActive(false);
        }

        private void BuildBots()
        {
            string[] names = NameLibrary.BotNames;
            for (int i = 0; i < botCount; i++)
            {
                GameObject botObject = new GameObject($"Bot_{names[i % names.Length]}");
                botObject.transform.SetParent(transform, false);
                botObject.SetActive(false);
                CharacterController controller = botObject.AddComponent<CharacterController>();
                controller.height = 1.8f;
                controller.radius = 0.36f;
                controller.center = new Vector3(0f, 0.9f, 0f);
                Health health = botObject.AddComponent<Health>();
                BotController bot = botObject.AddComponent<BotController>();
                botObject.SetActive(true);
                SpawnPoint spawn = Arena.Data.Spawns[i % Arena.Data.Spawns.Count];
                bot.Initialize($"bot-{i}", names[i % names.Length], spawn, 0.45f + i * 0.055f, Arena, Effects, Sounds, Grenades);
                bot.enabled = false;
                botObject.SetActive(false);
                bots.Add(bot);
            }
        }

        private void CaptureClientNetworkActions(Keyboard keyboard)
        {
            if (!Player.ControlEnabled || !Player.Health.IsAlive)
            {
                return;
            }

            if (keyboard != null)
            {
                if (keyboard.spaceKey.wasPressedThisFrame) pendingNetworkFlags |= NetInputFlags.JumpPressed;
                if (keyboard.leftCtrlKey.wasPressedThisFrame || keyboard.cKey.wasPressedThisFrame)
                {
                    pendingNetworkFlags |= NetInputFlags.SlidePressed;
                }

                if (keyboard.rKey.wasPressedThisFrame) pendingNetworkFlags |= NetInputFlags.ReloadPressed;
                if (keyboard.gKey.wasPressedThisFrame) pendingNetworkFlags |= NetInputFlags.GrenadePressed;
                if (keyboard.digit1Key.wasPressedThisFrame) pendingNetworkWeapon = 0;
                if (keyboard.digit2Key.wasPressedThisFrame) pendingNetworkWeapon = 1;
                if (keyboard.digit3Key.wasPressedThisFrame) pendingNetworkWeapon = 2;
            }

            Mouse mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.wasPressedThisFrame)
            {
                pendingNetworkFlags |= NetInputFlags.FirePressed | NetInputFlags.FireHeld;
            }
        }

        public NetInput CreateNetworkInput()
        {
            NetInput input = NetInput.Empty;
            input.Yaw = Player.LookAngles.x;
            input.Pitch = Player.LookAngles.y;
            if (!Player.ControlEnabled || !Player.Health.IsAlive)
            {
                pendingNetworkFlags = NetInputFlags.None;
                pendingNetworkWeapon = -1;
                return input;
            }

            MovementInput movement = Player.CurrentInput;
            input.Move = movement.Move;
            if (movement.JumpHeld) input.Flags |= NetInputFlags.JumpHeld;
            if (movement.Sprint) input.Flags |= NetInputFlags.Sprint;
            if (movement.Crouch) input.Flags |= NetInputFlags.Crouch;
            input.Flags |= pendingNetworkFlags;
            if (pendingNetworkWeapon >= 0)
            {
                input.WeaponDelta = (sbyte)Mathf.Clamp(pendingNetworkWeapon - Player.Weapon.CurrentIndex, -2, 2);
            }

            pendingNetworkFlags = NetInputFlags.None;
            pendingNetworkWeapon = -1;
            Mouse mouse = Mouse.current;
            if (mouse != null)
            {
                if (mouse.leftButton.isPressed) input.Flags |= NetInputFlags.FireHeld;
                if (mouse.rightButton.isPressed) input.Flags |= NetInputFlags.AimHeld;
            }

            return input;
        }

        public NetSnapshot CreateNetworkSnapshot(uint tick)
        {
            NetSnapshot snapshot = new NetSnapshot
            {
                Tick = tick,
                TimeRemaining = Match.Session.TimeRemaining,
                Phase = Match.Session.Phase == MatchPhase.Playing ? NetMatchPhase.Playing : NetMatchPhase.Ended,
                WinnerId = Match.Session.Winner?.Id ?? string.Empty,
                DestroyedMask = Arena.CreateDestroyedMask(),
                PickupMask = Arena.CreatePickupMask()
            };
            snapshot.Players.Add(CreatePlayerState(0, Network.LocalName, SelectedClass.Id, Player.Health, Player.transform.position,
                Player.Movement.State.Velocity, Player.LookAngles.x, Player.LookAngles.y, Player.Weapon.CurrentIndex,
                Player.Weapon.CurrentAmmo, Player.Weapon.CurrentReserve, Player.Weapon.IsReloading ? Player.Weapon.CurrentReloadRemaining : 0f,
                Player.Grenades.Count, Match.GetRespawnRemaining(Player.Health)));
            for (int i = 0; i < bots.Count; i++)
            {
                BotController bot = bots[i];
                snapshot.Players.Add(CreatePlayerState(botNetworkIds[i], bot.DisplayName, bot.NetworkClassId, bot.Health, bot.transform.position,
                    bot.Velocity, bot.transform.eulerAngles.y, bot.AimPitch, bot.WeaponIndex, bot.Ammo, bot.Reserve,
                    bot.ReloadRemaining, bot.GrenadeCount, Match.GetRespawnRemaining(bot.Health)));
            }

            return snapshot;
        }

        private NetPlayerState CreatePlayerState(ushort id, string name, string classId, Health health, Vector3 position, Vector3 velocity,
            float yaw, float pitch, int weaponIndex, int ammo, int reserve, float reloadRemaining, int grenades, float respawnRemaining)
        {
            CombatantScore score = Match.Session.GetScore(health.CombatantId);
            return new NetPlayerState
            {
                Id = id,
                Name = name,
                ClassId = classId,
                Position = position,
                Velocity = velocity,
                Yaw = yaw,
                Pitch = pitch,
                Health = health.CurrentHealth,
                MaxHealth = health.MaxHealth,
                Alive = health.IsAlive,
                WeaponIndex = (byte)weaponIndex,
                Ammo = (ushort)Mathf.Clamp(ammo, 0, 65535),
                Reserve = (ushort)Mathf.Clamp(reserve, 0, 65535),
                ReloadRemaining = reloadRemaining,
                Grenades = (byte)Mathf.Clamp(grenades, 0, 255),
                Kills = score?.Kills ?? 0,
                Deaths = score?.Deaths ?? 0,
                Coins = score?.Coins ?? 0,
                Streak = score?.Streak ?? 0,
                RespawnRemaining = respawnRemaining
            };
        }

        public void ApplyNetworkSnapshot(NetSnapshot snapshot)
        {
            if (!onlineClient || snapshot == null)
            {
                return;
            }

            Arena.ApplyNetworkState(snapshot.DestroyedMask, snapshot.PickupMask);
            foreach (NetPlayerState state in snapshot.Players)
            {
                networkNames[state.Id] = state.Name;
                if (state.Id == Network.LocalPlayerId)
                {
                    Player.Health.SetNetworkState(state.Health, state.Alive);
                    Player.Grenades?.ApplyAuthorityState(state.Grenades);
                    Player.Weapon?.ApplyAuthorityState(state.WeaponIndex, state.Ammo, state.Reserve, state.ReloadRemaining);
                    Player.ApplyNetworkCorrection(state.Position, state.Velocity, state.Yaw, state.Pitch);
                    continue;
                }

                BotController bot;
                if (!clientBots.TryGetValue(state.Id, out bot))
                {
                    bot = null;
                    foreach (BotController candidate in bots)
                    {
                        bool assigned = false;
                        foreach (BotController mapped in clientBots.Values)
                        {
                            if (candidate == mapped)
                            {
                                assigned = true;
                                break;
                            }
                        }

                        if (!assigned)
                        {
                            bot = candidate;
                            break;
                        }
                    }

                    if (bot == null)
                    {
                        continue;
                    }

                    bot.gameObject.SetActive(true);
                    bot.SetNetworkIdentity($"p{state.Id}", state.Name, state.ClassId, false, true);
                    clientBots[state.Id] = bot;
                }

                bot.ApplyNetworkState(state, Time.deltaTime);
            }

            Match.ApplyNetworkSnapshot(snapshot);
            Ui?.RefreshHud();
        }

        public void ApplyRemoteInput(ushort playerId, NetInput input)
        {
            if (onlineClient || !NetValidation.IsValidInput(input))
            {
                return;
            }

            for (int i = 0; i < bots.Count; i++)
            {
                if (botNetworkIds[i] == playerId || bots[i].Health.CombatantId == $"p{playerId}")
                {
                    bots[i].ApplyRemoteInput(input);
                    return;
                }
            }
        }

        public void OnOnlineMemberLeft(ushort playerId)
        {
            if (onlineClient)
            {
                return;
            }

            for (int i = 0; i < bots.Count; i++)
            {
                if (botNetworkIds[i] != playerId)
                {
                    continue;
                }

                bots[i].Health.SetNetworkState(0f, false);
                bots[i].enabled = false;
                bots[i].gameObject.SetActive(false);
                break;
            }
        }

        public void OnOnlineDisconnected(string reason)
        {
            ReturnToMenuCore();
            Ui?.ShowOnlineMenu();
            Ui?.SetNetworkStatus("OFFLINE — VEZA IZGUBLJENA");
            NetworkTelemetry.Log("client_returned_to_menu", $"\"reason\":\"{reason}\"");
        }

        public void SetNetworkStatus(string status)
        {
            Ui?.SetNetworkStatus(status);
        }

        private void HandleWeaponFired(WeaponDefinition definition, Vector3 origin, Vector3 end, bool hit, bool headshot)
        {
            if (Network.Role != OnlineRole.Host || !Network.MatchRunning)
            {
                return;
            }

            Network.QueueHostEvent(NetEventKind.Shot, 0, origin: origin, end: end,
                weaponIndex: Balance.GetWeaponIndex(definition.Id),
                headshot: headshot, text: headshot ? "headshot" : hit ? "hit" : string.Empty);
            NetworkTelemetry.Log("shot_fired", $"\"playerId\":0,\"weapon\":\"{definition.Id}\",\"hit\":{hit.ToString().ToLowerInvariant()}");
        }

        private void HandleGrenadeThrown(Health owner, Vector3 position, Vector3 velocity)
        {
            if (Network.Role == OnlineRole.Host && Network.MatchRunning)
            {
                Network.QueueHostEvent(NetEventKind.GrenadeThrow, GetNetworkId(owner), origin: position, end: velocity);
            }
        }

        private void HandleGrenadeExploded(Vector3 position)
        {
            if (Network.Role == OnlineRole.Host && Network.MatchRunning)
            {
                Network.QueueHostEvent(NetEventKind.GrenadeExplode, origin: position);
            }

            NetworkTelemetry.Log("grenade_exploded", $"\"x\":{NetworkTelemetry.Number(position.x)},\"z\":{NetworkTelemetry.Number(position.z)}");
        }

        private void HandleArenaPickupCollected(ArenaPickup pickup, Health collector)
        {
            if (Network.Role == OnlineRole.Host && Network.MatchRunning)
            {
                Network.QueueHostEvent(NetEventKind.Pickup, GetNetworkId(collector), text: pickup.Kind.ToString());
            }
        }

        private void HandleNetworkEvent(NetEvent netEvent)
        {
            if (!onlineClient)
            {
                return;
            }

            Health owner = netEvent.OwnerId == Network.LocalPlayerId ? Player.Health : FindClientHealth(netEvent.OwnerId);
            switch (netEvent.Kind)
            {
                case NetEventKind.Shot:
                    Effects.SpawnTracer(netEvent.Origin, netEvent.End);
                    Effects.SpawnMuzzle(netEvent.Origin, (netEvent.End - netEvent.Origin).normalized);
                    SoundId sound = netEvent.WeaponIndex == 1 ? SoundId.Shotgun : netEvent.WeaponIndex == 2 ? SoundId.Sniper : SoundId.Rifle;
                    Sounds.PlayAt(sound, netEvent.Origin, netEvent.OwnerId == Network.LocalPlayerId ? 0.9f : 0.5f);
                    if (netEvent.OwnerId == Network.LocalPlayerId)
                    {
                        WeaponDefinition definition = Balance.Weapons[Mathf.Clamp(netEvent.WeaponIndex, 0, Balance.Weapons.Count - 1)];
                        Player.AddRecoil(definition.RecoilPitch, 0f);
                        Player.Weapon.ApplyVisualKick(definition);
                        if (netEvent.Text == "hit" || netEvent.Text == "headshot" || netEvent.Headshot)
                        {
                            bool headshot = netEvent.Text == "headshot" || netEvent.Headshot;
                            Sounds.Play(headshot ? SoundId.Headshot : SoundId.Hit, headshot ? 0.62f : 0.35f);
                            Ui?.FlashHit(headshot);
                        }
                    }
                    break;
                case NetEventKind.GrenadeThrow:
                    Grenades.Throw(owner ?? Player.Health, netEvent.Origin, netEvent.End, true);
                    break;
                case NetEventKind.GrenadeExplode:
                    break;
                case NetEventKind.Kill:
                    string attackerName = GetNetworkName(netEvent.OwnerId);
                    string victimName = GetNetworkName(netEvent.TargetId);
                    CombatantScore attacker = new CombatantScore(netEvent.OwnerId == Network.LocalPlayerId ? "player" : $"p{netEvent.OwnerId}", attackerName);
                    CombatantScore victim = new CombatantScore(netEvent.TargetId == Network.LocalPlayerId ? "player" : $"p{netEvent.TargetId}", victimName);
                    Ui?.AddKill(new KillRecord(attacker, victim, netEvent.Headshot,
                        Balance.Weapons[Mathf.Clamp(netEvent.WeaponIndex, 0, Balance.Weapons.Count - 1)].Id, Match.Session.TimeRemaining));
                    if (netEvent.OwnerId == Network.LocalPlayerId)
                    {
                        Sounds.Play(SoundId.Kill, 0.7f);
                    }

                    NetworkTelemetry.Log("kill_confirmed", $"\"attacker\":{netEvent.OwnerId},\"victim\":{netEvent.TargetId},\"headshot\":{netEvent.Headshot.ToString().ToLowerInvariant()}");
                    break;
                case NetEventKind.Pickup:
                    Sounds.Play(SoundId.Pickup, 0.55f);
                    if (netEvent.OwnerId == Network.LocalPlayerId)
                    {
                        Ui?.ShowToast(netEvent.Text == "Health" ? "+45 ZDRAVLJA" : "+60 MUNICIJE");
                    }
                    break;
                case NetEventKind.Toast:
                    Ui?.ShowToast(netEvent.Text);
                    break;
            }
        }

        private Health FindClientHealth(ushort playerId)
        {
            return clientBots.TryGetValue(playerId, out BotController bot) ? bot.Health : null;
        }

        private string GetNetworkName(ushort playerId)
        {
            if (playerId == Network.LocalPlayerId)
            {
                return "Ti";
            }

            return networkNames.TryGetValue(playerId, out string name) ? name : $"Igrac {playerId}";
        }

        private static ushort GetNetworkId(Health health)
        {
            return health == null ? (ushort)0 : ParseCombatantId(health.CombatantId);
        }

        private static ushort ParseCombatantId(string combatantId)
        {
            if (combatantId == "player")
            {
                return 0;
            }

            return combatantId != null && combatantId.StartsWith("p")
                && ushort.TryParse(combatantId.Substring(1), out ushort id) ? id : (ushort)0;
        }

        private void HandleNetworkMatchStarted(NetStartMatch start)
        {
            if (Network.Role == OnlineRole.Host)
            {
                StartOnlineHostMatch(start);
            }
            else if (Network.Role == OnlineRole.Client)
            {
                StartOnlineClientMatch(start);
            }
        }

        private void Ui_SetLobby(NetLobbyState lobby)
        {
            Ui?.SetLobby(lobby);
        }

        private void Ui_SetNetworkStatus(string status)
        {
            Ui?.SetNetworkStatus(status);
        }

        private static string GetArgument(string[] args, string key, string fallback)
        {
            int index = Array.IndexOf(args, key);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : fallback;
        }

        private void UpdateMenuCamera()
        {
            menuTime += Time.deltaTime * 0.055f;
            float angle = -0.92f + Mathf.Sin(menuTime) * 0.10f;
            menuCamera.transform.position = new Vector3(Mathf.Sin(angle) * 31f, 12.5f + Mathf.Sin(menuTime * 0.7f), Mathf.Cos(angle) * 31f);
            menuCamera.transform.LookAt(new Vector3(0f, 2f, 0f));
        }

        private void HandleHitConfirmed(DamageInfo damage)
        {
            Ui?.FlashHit(damage.Headshot, false, damage.Amount);
        }

        private void HandleGrenadeHit(DamageInfo damage)
        {
            if (damage.Attacker == Player?.Health)
            {
                Ui?.FlashHit(false, false, damage.Amount);
            }
        }

        private void Ui_AddKill(KillRecord record)
        {
            Ui?.AddKill(record);
            if (record.AttackerId == "player")
            {
                Player?.AddShake(0.55f);
            }
            if (Network.Role == OnlineRole.Host && Network.MatchRunning)
            {
                Network.QueueHostEvent(NetEventKind.Kill, ParseCombatantId(record.AttackerId), ParseCombatantId(record.VictimId),
                    weaponIndex: Balance.GetWeaponIndex(record.WeaponId),
                    headshot: record.Headshot, text: record.WeaponId);
            }

            NetworkTelemetry.Log("kill_recorded", $"\"attacker\":\"{ParseCombatantId(record.AttackerId)}\",\"victim\":\"{ParseCombatantId(record.VictimId)}\",\"headshot\":{record.Headshot.ToString().ToLowerInvariant()}");
        }

        private void Ui_SetRespawn(float seconds)
        {
            Ui?.SetDeathCountdown(seconds);
        }

        private void Ui_SetCoins(int coins)
        {
            Ui?.SetCoins(coins);
        }

        private void Ui_PlayerPickedUp(PickupKind kind, float amount)
        {
            Ui?.ShowToast(kind == PickupKind.Health ? $"+{Mathf.RoundToInt(amount)} ZDRAVLJA" : $"+{Mathf.RoundToInt(amount)} MUNICIJE");
        }

        private void HandleMatchEnded(CombatantScore winner)
        {
            if (state != BootstrapState.Playing && state != BootstrapState.Paused)
            {
                return;
            }

            state = BootstrapState.Results;
            Grenades.enabled = false;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            Ui?.SetDeathCountdown(0f);
            Ui?.ShowResults(winner);
        }

        private void OnDestroy()
        {
            if (Grenades != null)
            {
                Grenades.HitConfirmed -= HandleGrenadeHit;
                Grenades.Thrown -= HandleGrenadeThrown;
                Grenades.Exploded -= HandleGrenadeExploded;
            }

            if (Arena != null)
            {
                Arena.PickupCollected -= HandleArenaPickupCollected;
            }

            if (Network != null)
            {
                Network.LobbyUpdated -= Ui_SetLobby;
                Network.StatusChanged -= Ui_SetNetworkStatus;
                Network.EventReceived -= HandleNetworkEvent;
                Network.MatchStarted -= HandleNetworkMatchStarted;
                Network.Leave(false);
            }

            if (Player?.Weapon != null)
            {
                Player.Weapon.Fired -= HandleWeaponFired;
                Player.Weapon.HitConfirmed -= HandleHitConfirmed;
            }

            if (Match == null)
            {
                return;
            }

            Match.KillRecorded -= Ui_AddKill;
            Match.PlayerRespawnCountdown -= Ui_SetRespawn;
            Match.PlayerCoinsChanged -= Ui_SetCoins;
            Match.PlayerPickedUp -= Ui_PlayerPickedUp;
            Match.MatchEnded -= HandleMatchEnded;
        }
    }
}
