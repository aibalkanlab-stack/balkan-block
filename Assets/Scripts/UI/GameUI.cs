using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using BalkanBlock.Combat;
using BalkanBlock.Core;
using BalkanBlock.Movement;
using BalkanBlock.Networking;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace BalkanBlock.UI
{
    [DisallowMultipleComponent]
    public sealed class GameUI : MonoBehaviour
    {
        private GameBootstrap bootstrap;
        private SettingsModel settings;
        private GameObject menuPanel;
        private GameObject classPanel;
        private GameObject settingsPanel;
        private GameObject onlinePanel;
        private GameObject hudPanel;
        private GameObject pausePanel;
        private GameObject resultsPanel;
        private GameObject deathPanel;
        private GameObject scoreboardPanel;
        private Text healthText;
        private Text coinsText;
        private Text ammoText;
        private Text weaponText;
        private Text grenadeText;
        private Text matchText;
        private Text fpsText;
        private Text miniLeaderboardText;
        private Text scoreboardText;
        private Text killfeedText;
        private Text hitmarkerText;
        private Text damageText;
        private float damageTimer;
        private float damageDuration = 0.5f;
        private RectTransform[] crosshairLines;
        private Image crosshairDot;
        private float crosshairGap = 8f;
        private float hitmarkerDuration = 0.16f;
        private Color hitmarkerColor = UIFactory.Gold;
        private Text toastText;
        private Text respawnText;
        private Text resumePrompt;
        private GameObject resumePromptPanel;
        private Text menuClassNameText;
        private Text menuClassDescriptionText;
        private Text menuClassIndexText;
        private Text menuClassHealthText;
        private Text menuClassSpeedText;
        private Text menuClassWeaponText;
        private Image menuHealthFill;
        private Image menuSpeedFill;
        private CanvasGroup menuGroup;
        private RectTransform menuDiagonal;
        private RectTransform menuWatermark;
        private RectTransform menuSignal;
        private float menuTime;
        private float menuReveal;
        private Text classNameText;
        private Text classDescriptionText;
        private Text sensitivityValue;
        private Text volumeValue;
        private Text fovValue;
        private Text invertButtonText;
        private Text fpsButtonText;
        private Text motionButtonText;
        private Text frameLimitButtonText;
        private Slider sensitivitySlider;
        private Slider volumeSlider;
        private Slider fovSlider;
        private Button[] classButtons;
        private Button[] qualityButtons;
        private readonly Queue<string> killfeed = new Queue<string>();
        private float hitmarkerTimer;
        private float toastTimer;
        private float fpsTimer;
        private int fpsFrames;
        private int fpsValue;
        private bool settingsFromPause;
        private InputField onlineNameInput;
        private InputField onlineRoomInput;
        private InputField onlineJoinNameInput;
        private Text onlineStatusText;
        private Text onlineLobbyText;
        private Button onlineStartButton;

        public void Initialize(GameBootstrap game)
        {
            bootstrap = game;
            settings = game.Settings;
            UIFactory.EnsureEventSystem();
            GameObject canvasObject = new GameObject("BalkanBlockCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasObject.transform.SetParent(transform, false);
            Canvas canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.matchWidthOrHeight = 0.5f;

            BuildMenu(canvas.transform);
            BuildClasses(canvas.transform);
            BuildSettings(canvas.transform);
            BuildOnline(canvas.transform);
            BuildHud(canvas.transform);
            BuildPause(canvas.transform);
            BuildResults(canvas.transform);
            bootstrap.Player.Weapon.AmmoChanged += HandleAmmoChanged;
            SetClass(bootstrap.SelectedClass);
            ApplySettingsToUi();
            ShowMenu();
        }

        public void ShowMenu()
        {
            HideAll();
            menuPanel.SetActive(true);
            menuReveal = 0f;
            if (menuGroup != null)
            {
                menuGroup.alpha = 0f;
            }

            scoreboardPanel.SetActive(false);
            deathPanel.SetActive(false);
            toastTimer = 0f;
            toastText.gameObject.SetActive(false);
        }

        public void ShowOnlineMenu()
        {
            HideAll();
            onlinePanel.SetActive(true);
            scoreboardPanel.SetActive(false);
            deathPanel.SetActive(false);
            killfeed.Clear();
            killfeedText.text = string.Empty;
        }

        public void SetLobby(NetLobbyState lobby)
        {
            if (onlinePanel == null || lobby == null)
            {
                return;
            }

            StringBuilder roster = new StringBuilder();
            roster.AppendLine($"SOBA {lobby.RoomCode}  •  HOST: {lobby.HostName}  •  {lobby.Members.Count}/8");
            foreach (NetMember member in lobby.Members)
            {
                roster.AppendLine($"{(member.Id == 0 ? "HOST" : "IGRAČ")}  {member.Name}  •  {member.ClassId.ToUpperInvariant()}");
            }

            onlineLobbyText.text = roster.ToString();
            onlineStartButton.interactable = bootstrap.Network.Role == OnlineRole.Host
                && lobby.Phase == NetMatchPhase.Lobby && lobby.Members.Count > 1;
        }

        public void SetNetworkStatus(string status)
        {
            if (onlineStatusText != null)
            {
                onlineStatusText.text = status;
            }
        }

        public void ShowClasses()
        {
            HideAll();
            classPanel.SetActive(true);
            SetClass(bootstrap.SelectedClass);
        }

        public void ShowSettings(bool fromPause)
        {
            settingsFromPause = fromPause;
            HideAll();
            settingsPanel.SetActive(true);
            ApplySettingsToUi();
        }

        public void ShowHud()
        {
            HideAll();
            hudPanel.SetActive(true);
            deathPanel.SetActive(false);
            hitmarkerTimer = 0f;
            hitmarkerText.color = new Color(1f, 0.8f, 0.25f, 0f);
            crosshairGap = 8f;
        }

        public void ShowPause()
        {
            HideAll();
            pausePanel.SetActive(true);
        }

        public void ShowResults(CombatantScore winner)
        {
            HideAll();
            resultsPanel.SetActive(true);
            string winnerName = winner?.DisplayName ?? "Nerešeno";
            Transform title = resultsPanel.transform.Find("Title");
            Transform subtitle = resultsPanel.transform.Find("Subtitle");
            Transform stats = resultsPanel.transform.Find("Stats");
            title.GetComponent<Text>().text = winner?.Id == "player" ? "KOJI SI TI!" : "MEČ ZAVRŠEN";
            subtitle.GetComponent<Text>().text = $"{winnerName} je osvojio/la arenu.";
            CombatantScore playerScore = bootstrap.Match?.Session?.GetScore("player");
            stats.GetComponent<Text>().text = playerScore == null
                ? string.Empty
                : $"Tvoji rezultati:  {playerScore.Kills} ubistava  •  {playerScore.Deaths} smrti  •  {playerScore.Coins} novčića";
        }

        public void SetClass(ClassDefinition definition)
        {
            if (classNameText == null || definition == null)
            {
                return;
            }

            menuClassNameText.text = definition.DisplayName;
            menuClassDescriptionText.text = definition.Description;
            classNameText.text = definition.DisplayName;
            classDescriptionText.text = definition.Description;
            int selected = Balance.GetClassIndex(definition);
            if (menuClassIndexText != null)
            {
                menuClassIndexText.text = $"{selected + 1:00}";
                menuClassHealthText.text = $"{Mathf.RoundToInt(definition.MaxHealth)} HP";
                menuClassSpeedText.text = $"{Mathf.RoundToInt(definition.MoveSpeedMultiplier * 100f)}%";
                menuClassWeaponText.text = Balance.GetWeapon(definition.PrimaryWeaponId).DisplayName;
                menuHealthFill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(definition.MaxHealth / 125f), 1f);
                menuSpeedFill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(definition.MoveSpeedMultiplier / 1.1f), 1f);
            }

            for (int i = 0; i < classButtons.Length; i++)
            {
                classButtons[i].GetComponent<Image>().color = i == selected ? UIFactory.Gold : UIFactory.PanelLight;
            }
        }

        public void RefreshHud()
        {
            FirstPersonController player = bootstrap.Player;
            MatchSession session = bootstrap.Match?.Session;
            if (player == null || session == null)
            {
                return;
            }

            healthText.text = $"{Mathf.CeilToInt(player.Health.CurrentHealth)}";
            CombatantScore playerScore = session.GetScore("player");
            coinsText.text = $"{playerScore?.Coins ?? 0}";
            var weapon = player.Weapon.CurrentWeapon;
            HandleAmmoChanged(weapon, player.Weapon.CurrentAmmo, player.Weapon.CurrentReserve, player.Weapon.IsReloading);
            grenadeText.text = $"G  —  GRANATE  {player.Grenades?.Count ?? 0}";
            int seconds = Mathf.CeilToInt(session.TimeRemaining);
            matchText.text = $"{seconds / 60:00}:{seconds % 60:00}   •   {playerScore?.Kills ?? 0}/{session.ScoreLimit}   •   FFA";

            StringBuilder mini = new StringBuilder();
            int count = 0;
            foreach (CombatantScore score in session.GetLeaderboard())
            {
                if (count++ >= 4)
                {
                    break;
                }

                mini.AppendLine($"{count}. {score.DisplayName}   {score.Kills}");
            }

            miniLeaderboardText.text = mini.ToString();

            StringBuilder board = new StringBuilder();
            board.AppendLine("IGRAČ                    K     D     NOVČIĆI");
            board.AppendLine("────────────────────────────────────────────");
            int rank = 1;
            foreach (CombatantScore score in session.GetLeaderboard())
            {
                board.AppendLine($"{rank++}. {score.DisplayName,-20} {score.Kills,3}   {score.Deaths,3}   {score.Coins,6}");
            }

            scoreboardText.text = board.ToString();
        }

        public void AddKill(KillRecord record)
        {
            string headshot = record.Headshot ? " [HS]" : string.Empty;
            string attacker = string.IsNullOrEmpty(record.AttackerId) || record.AttackerId == record.VictimId ? "Arena" : record.AttackerName;
            killfeed.Enqueue($"{attacker}  >  {record.VictimName}{headshot}");
            while (killfeed.Count > 5)
            {
                killfeed.Dequeue();
            }

            killfeedText.text = string.Join("\n", killfeed);
            if (record.AttackerId == "player")
            {
                FlashHit(record.Headshot, true);
                ShowToast(headshot.Length > 0 ? "HEADSHOT!" : "+1 UBISTVO");
            }
        }

        public void SetDeathCountdown(float seconds)
        {
            bool dead = seconds > 0f;
            deathPanel.SetActive(dead);
            if (dead)
            {
                respawnText.text = $"RESPAWN ZA {Mathf.CeilToInt(seconds)}";
            }
        }

        public void SetCoins(int coins)
        {
            coinsText.text = coins.ToString();
        }

        public void FlashHit(bool headshot = false, bool kill = false, float damage = 0f)
        {
            hitmarkerDuration = kill ? 0.28f : headshot ? 0.22f : 0.16f;
            hitmarkerTimer = hitmarkerDuration;
            hitmarkerColor = kill ? UIFactory.Gold : headshot ? new Color(1f, 0.32f, 0.18f) : new Color(1f, 0.88f, 0.55f);
            hitmarkerText.text = headshot ? "×" : "x";
            hitmarkerText.color = hitmarkerColor;

            if (damage >= 1f && damageText != null)
            {
                damageText.text = Mathf.RoundToInt(damage).ToString();
                damageDuration = kill ? 0.6f : 0.5f;
                damageTimer = damageDuration;
                damageText.rectTransform.anchoredPosition = new Vector2(34f, -18f);
                damageText.color = hitmarkerColor;
            }
        }

        private void HandleAmmoChanged(WeaponDefinition weapon, int ammo, int reserve, bool reloading)
        {
            if (weaponText == null)
            {
                return;
            }

            weaponText.text = weapon?.DisplayName ?? "BALKANKA-12";
            ammoText.text = reloading ? "PUNJENJE..." : $"{ammo} / {reserve}";
            ammoText.color = !reloading && ammo <= Mathf.Max(1, (weapon?.MagazineSize ?? 30) / 4)
                ? new Color(1f, 0.36f, 0.22f)
                : UIFactory.Text;
        }

        public void ShowToast(string message)
        {
            toastText.text = message;
            toastTimer = 1.2f;
            toastText.gameObject.SetActive(true);
        }

        private void Update()
        {
            if (menuPanel != null && menuPanel.activeSelf)
            {
                menuTime += Time.unscaledDeltaTime;
                menuReveal = Mathf.Min(1f, menuReveal + Time.unscaledDeltaTime / 0.42f);
                if (menuGroup != null)
                {
                    menuGroup.alpha = 1f - Mathf.Pow(1f - menuReveal, 3f);
                }

                float motion = settings.ReduceMotion ? 0f : 1f;
                Vector2 pointer = Vector2.zero;
                Mouse mouse = Mouse.current;
                if (mouse != null && Screen.width > 0 && Screen.height > 0)
                {
                    Vector2 mousePosition = mouse.position.ReadValue();
                    pointer = new Vector2(mousePosition.x / Screen.width - 0.5f, mousePosition.y / Screen.height - 0.5f);
                }

                if (menuDiagonal != null)
                {
                    menuDiagonal.anchoredPosition = new Vector2(452f + pointer.x * 12f * motion, 30f + pointer.y * 8f * motion);
                    menuWatermark.anchoredPosition = new Vector2(-180f + pointer.x * 8f * motion, 130f + pointer.y * 5f * motion);
                    menuSignal.anchoredPosition = new Vector2(-500f + (menuTime * 86f % 1000f) * motion, -282f);
                }
            }

            fpsFrames++;
            fpsTimer += Time.unscaledDeltaTime;
            if (fpsTimer >= 0.5f)
            {
                fpsValue = Mathf.RoundToInt(fpsFrames / fpsTimer);
                fpsFrames = 0;
                fpsTimer = 0f;
            }

            if (fpsText != null)
            {
                fpsText.text = settings.ShowFps ? $"{fpsValue} FPS" : string.Empty;
            }

            if (hitmarkerTimer > 0f)
            {
                hitmarkerTimer -= Time.unscaledDeltaTime;
                float alpha = Mathf.Clamp01(hitmarkerTimer / hitmarkerDuration);
                float pop = settings.ReduceMotion ? 1f : 1f + (1f - alpha) * 0.28f;
                hitmarkerText.color = new Color(hitmarkerColor.r, hitmarkerColor.g, hitmarkerColor.b, alpha);
                hitmarkerText.rectTransform.localScale = Vector3.one * pop;
            }

            if (damageTimer > 0f && damageText != null)
            {
                damageTimer -= Time.unscaledDeltaTime;
                float progress = 1f - Mathf.Clamp01(damageTimer / damageDuration);
                float alpha = 1f - progress * progress;
                damageText.color = new Color(hitmarkerColor.r, hitmarkerColor.g, hitmarkerColor.b, alpha);
                float rise = settings.ReduceMotion ? 0f : 36f * progress;
                damageText.rectTransform.anchoredPosition = new Vector2(34f, -18f + rise);
            }

            if (hudPanel != null && hudPanel.activeSelf && bootstrap.Player != null)
            {
                FirstPersonController player = bootstrap.Player;
                resumePromptPanel.SetActive(player.IsAlive && player.ControlEnabled && !player.IsCursorLocked);
                WeaponController weapon = player.Weapon;
                float targetGap = 7f + weapon.CrosshairBloom * 8f + weapon.CurrentSpread * 190f + Mathf.Clamp01(player.HorizontalSpeed / 10f) * 2f;
                targetGap = Mathf.Clamp(targetGap, 5f, 22f) * (weapon.IsAiming ? 0.72f : 1f);
                crosshairGap = Mathf.Lerp(crosshairGap, targetGap, 1f - Mathf.Exp(-18f * Time.unscaledDeltaTime));
                if (crosshairLines != null)
                {
                    crosshairLines[0].anchoredPosition = new Vector2(0f, crosshairGap);
                    crosshairLines[1].anchoredPosition = new Vector2(0f, -crosshairGap);
                    crosshairLines[2].anchoredPosition = new Vector2(-crosshairGap, 0f);
                    crosshairLines[3].anchoredPosition = new Vector2(crosshairGap, 0f);
                }

                bool visible = player.IsAlive && player.ControlEnabled;
                for (int i = 0; i < crosshairLines.Length; i++)
                {
                    crosshairLines[i].gameObject.SetActive(visible);
                }

                if (crosshairDot != null)
                {
                    crosshairDot.gameObject.SetActive(visible);
                    crosshairDot.color = weapon.IsAiming ? UIFactory.Gold : new Color(1f, 1f, 1f, 0.9f);
                }
            }

            if (toastTimer > 0f)
            {
                toastTimer -= Time.unscaledDeltaTime;
                toastText.color = new Color(UIFactory.Gold.r, UIFactory.Gold.g, UIFactory.Gold.b, Mathf.Clamp01(toastTimer / 0.35f));
                if (toastTimer <= 0f)
                {
                    toastText.gameObject.SetActive(false);
                }
            }

            Keyboard keyboard = Keyboard.current;
            bool showBoard = keyboard != null && keyboard.tabKey.isPressed && bootstrap.Match?.Session?.Phase == MatchPhase.Playing;
            if (scoreboardPanel != null)
            {
                scoreboardPanel.SetActive(showBoard);
            }
        }

        private void BuildMenu(Transform canvas)
        {
            Color signal = new Color(0.98f, 0.72f, 0.07f, 1f);
            Color ink = new Color(0.045f, 0.041f, 0.034f, 1f);
            Color concrete = new Color(0.105f, 0.10f, 0.088f, 0.96f);
            Color concreteLift = new Color(0.15f, 0.142f, 0.124f, 0.98f);
            Color muted = new Color(0.64f, 0.62f, 0.56f, 1f);
            Color rule = new Color(0.95f, 0.93f, 0.85f, 0.14f);

            menuPanel = FullPanel("Menu", new Color(0.06f, 0.057f, 0.05f, 1f), canvas);
            Image menuBackdrop = menuPanel.GetComponent<Image>();
            menuBackdrop.sprite = UIFactory.BackdropSprite;
            menuBackdrop.color = new Color(1f, 1f, 1f, 0.98f);
            menuGroup = menuPanel.AddComponent<CanvasGroup>();

            UIFactory.Image("Top rule", menuPanel.transform, rule, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 338f), new Vector2(1000f, 2f), false);
            UIFactory.Image("Footer rule", menuPanel.transform, rule, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -282f), new Vector2(1000f, 2f), false);
            menuSignal = UIFactory.Image("Signal", menuPanel.transform, signal, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-500f, -282f), new Vector2(84f, 3f), false).rectTransform;
            menuDiagonal = UIFactory.Image("Red diagonal", menuPanel.transform, new Color(0.62f, 0.08f, 0.045f, 0.14f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(452f, 30f), new Vector2(112f, 650f), false).rectTransform;
            menuDiagonal.rotation = Quaternion.Euler(0f, 0f, -22f);
            menuWatermark = UIFactory.Label("Watermark", menuPanel.transform, "BB", 300, new Color(1f, 1f, 1f, 0.018f), TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-180f, 130f), new Vector2(520f, 330f), FontStyle.Bold).rectTransform;

            Image brandBlock = UIFactory.Image("Brand block", menuPanel.transform, signal, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-454f, 298f), new Vector2(92f, 22f), false);
            UIFactory.Label("Brand caption", brandBlock.transform, "BB / 01", 12, ink, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, FontStyle.Bold);
            UIFactory.Label("Studio", menuPanel.transform, "BALKAN BLOCK STUDIO  /  TACTICAL DIVISION", 13, muted, TextAnchor.MiddleLeft, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-340f, 318f), new Vector2(300f, 20f), FontStyle.Bold);
            UIFactory.Label("Season", menuPanel.transform, "SEZONA 01  //  KALEMEGDAN", 13, signal, TextAnchor.MiddleRight, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(340f, 318f), new Vector2(300f, 20f), FontStyle.Bold);
            Text title = UIFactory.Label("Title", menuPanel.transform, "BALKAN\n<color=#FAB812>BLOCK</color>", 124, UIFactory.Text, TextAnchor.MiddleLeft, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-180f, 175f), new Vector2(640f, 200f), FontStyle.Bold);
            title.lineSpacing = 0.82f;
            UIFactory.Label("Tagline", menuPanel.transform, "BRŽE OD AVIONA. TVRĐE OD BLOKA.", 14, signal, TextAnchor.MiddleLeft, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-180f, 48f), new Vector2(640f, 20f), FontStyle.Bold);

            Button playButton = UIFactory.Button("Play", menuPanel.transform, "IGRAJ", new Vector2(-180f, -20f), new Vector2(640f, 88f), bootstrap.StartMatch, signal, 48);
            playButton.transform.Find("Caption").GetComponent<Text>().color = ink;
            UIFactory.Label("Play index", playButton.transform, "01", 18, ink, TextAnchor.MiddleLeft, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-286f, 0f), new Vector2(50f, 24f), FontStyle.Bold);
            UIFactory.Label("Play mode", playButton.transform, "LOKALNA ARENA", 13, ink, TextAnchor.MiddleRight, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-130f, 0f), new Vector2(150f, 22f), FontStyle.Bold);
            UIFactory.Label("Play arrow", playButton.transform, "→", 30, ink, TextAnchor.MiddleRight, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-26f, 0f), new Vector2(40f, 40f), FontStyle.Bold);
            ColorBlock playColors = playButton.colors;
            playColors.highlightedColor = new Color(1.08f, 1.08f, 1.08f, 1f);
            playColors.pressedColor = new Color(0.82f, 0.82f, 0.82f, 1f);
            playColors.selectedColor = new Color(1.04f, 1.04f, 1.04f, 1f);
            playColors.fadeDuration = 0.08f;
            playButton.colors = playColors;

            Button onlineButton = MenuButton("Online", menuPanel.transform, "02", "ONLINE", "CLOUD / ONLINE", new Vector2(-180f, -86f), bootstrap.Ui.ShowOnlineMenu, concrete, signal);
            if (!NetworkSession.IsPlatformSupported)
            {
                onlineButton.interactable = false;
                onlineButton.transform.Find("Metadata").GetComponent<Text>().text = "WINDOWS";
            }
            MenuButton("Classes", menuPanel.transform, "03", "KLASA", "IZBOR", new Vector2(-180f, -130f), () => bootstrap.Ui.ShowClasses(), concrete, signal);
            MenuButton("Settings", menuPanel.transform, "04", "PODEŠAVANJA", "MIŠ / ZVUK / GRAFIKA", new Vector2(-180f, -174f), () => bootstrap.Ui.ShowSettings(false), concrete, signal);
            MenuButton("Quit", menuPanel.transform, "05", "IZAĐI", "IZLAZ", new Vector2(-180f, -218f), bootstrap.QuitGame, concrete, signal);

            UIFactory.Image("Dossier divider", menuPanel.transform, rule, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(160f, 4f), new Vector2(2f, 580f), false);
            UIFactory.Label("Class heading", menuPanel.transform, "AKTIVNA KLASA  /  DOSJE", 14, signal, TextAnchor.MiddleLeft, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(340f, 282f), new Vector2(320f, 22f), FontStyle.Bold);
            menuClassIndexText = UIFactory.Label("Class index", menuPanel.transform, "01", 96, new Color(0.98f, 0.72f, 0.07f, 0.22f), TextAnchor.MiddleRight, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(420f, 220f), new Vector2(140f, 92f), FontStyle.Bold);
            menuClassNameText = UIFactory.Label("Class name", menuPanel.transform, "VOJNIK", 38, UIFactory.Text, TextAnchor.MiddleLeft, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(340f, 172f), new Vector2(320f, 44f), FontStyle.Bold);
            menuClassDescriptionText = UIFactory.Label("Class description", menuPanel.transform, string.Empty, 17, muted, TextAnchor.UpperLeft, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(340f, 116f), new Vector2(320f, 64f));

            UIFactory.Label("Health label", menuPanel.transform, "ZDRAVLJE", 13, muted, TextAnchor.MiddleRight, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(210f, 54f), new Vector2(80f, 22f), FontStyle.Bold);
            Image healthTrack = UIFactory.Image("Health track", menuPanel.transform, new Color(1f, 1f, 1f, 0.1f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(320f, 54f), new Vector2(120f, 8f), false);
            menuHealthFill = UIFactory.Image("Health fill", healthTrack.transform, signal, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, false);
            menuHealthFill.rectTransform.anchorMin = new Vector2(0f, 0f);
            menuHealthFill.rectTransform.anchorMax = new Vector2(0.8f, 1f);
            menuHealthFill.rectTransform.offsetMin = Vector2.zero;
            menuHealthFill.rectTransform.offsetMax = Vector2.zero;
            menuClassHealthText = UIFactory.Label("Health value", menuPanel.transform, "100 HP", 14, UIFactory.Text, TextAnchor.MiddleLeft, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(435f, 54f), new Vector2(90f, 22f), FontStyle.Bold);

            UIFactory.Label("Speed label", menuPanel.transform, "BRZINA", 13, muted, TextAnchor.MiddleRight, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(210f, 18f), new Vector2(80f, 22f), FontStyle.Bold);
            Image speedTrack = UIFactory.Image("Speed track", menuPanel.transform, new Color(1f, 1f, 1f, 0.1f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(320f, 18f), new Vector2(120f, 8f), false);
            menuSpeedFill = UIFactory.Image("Speed fill", speedTrack.transform, new Color(0.78f, 0.75f, 0.66f, 1f), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, false);
            menuSpeedFill.rectTransform.anchorMin = new Vector2(0f, 0f);
            menuSpeedFill.rectTransform.anchorMax = new Vector2(0.9f, 1f);
            menuSpeedFill.rectTransform.offsetMin = Vector2.zero;
            menuSpeedFill.rectTransform.offsetMax = Vector2.zero;
            menuClassSpeedText = UIFactory.Label("Speed value", menuPanel.transform, "100%", 14, UIFactory.Text, TextAnchor.MiddleLeft, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(435f, 18f), new Vector2(90f, 22f), FontStyle.Bold);

            UIFactory.Label("Weapon label", menuPanel.transform, "ORUŽJE", 13, muted, TextAnchor.MiddleRight, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(210f, -20f), new Vector2(80f, 22f), FontStyle.Bold);
            menuClassWeaponText = UIFactory.Label("Weapon value", menuPanel.transform, "BALKANKA-12", 16, signal, TextAnchor.MiddleLeft, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(375f, -20f), new Vector2(210f, 22f), FontStyle.Bold);
            Button changeClass = UIFactory.Button("Change class", menuPanel.transform, "PROMENI KLASU  →", new Vector2(340f, -72f), new Vector2(320f, 42f), () => bootstrap.Ui.ShowClasses(), concreteLift, 18);
            changeClass.transform.Find("Caption").GetComponent<Text>().color = signal;
            UIFactory.Image("Class divider", menuPanel.transform, rule, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(340f, -112f), new Vector2(320f, 1f), false);
            UIFactory.Label("Arena", menuPanel.transform, "KALEMEGDAN  •  FFA  •  PRVI DO 20", 13, muted, TextAnchor.MiddleLeft, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(340f, -148f), new Vector2(320f, 22f), FontStyle.Bold);
            UIFactory.Label("Status", menuPanel.transform, "BOTOVI PUNJEPAJE PRAZNA MESTA", 12, signal, TextAnchor.MiddleLeft, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(340f, -190f), new Vector2(320f, 20f), FontStyle.Bold);

            UIFactory.Label("Footer left", menuPanel.transform, "60 HZ  •  SERVER-AUTHORITATIVE", 12, muted, TextAnchor.MiddleLeft, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-350f, -316f), new Vector2(280f, 22f), FontStyle.Bold);
            UIFactory.Label("Footer controls", menuPanel.transform, "WASD KRETANJE  •  MIŠ PUCANJE  •  SPACE SKOK  •  R PUNJENJE", 12, muted, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -316f), new Vector2(400f, 22f));
            UIFactory.Label("Footer right", menuPanel.transform, "CLOUD MULTIPLAYER  •  8 IGRAČA", 12, signal, TextAnchor.MiddleRight, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(350f, -316f), new Vector2(280f, 22f), FontStyle.Bold);
            UIFactory.Label("Build", menuPanel.transform, "BALKAN BLOCK  //  TACTICAL BUILD 04", 11, new Color(0.5f, 0.48f, 0.43f, 1f), TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -342f), new Vector2(600f, 18f));
        }

        private void BuildOnline(Transform canvas)
        {
            onlinePanel = FullPanel("Online", new Color(0.015f, 0.03f, 0.045f, 0.94f), canvas);
            UIFactory.Label("Title", onlinePanel.transform, "ONLINE ARENA", 42, UIFactory.Text, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 250f), new Vector2(800f, 58f), FontStyle.Bold);
            onlineStatusText = UIFactory.Label("Status", onlinePanel.transform, "ODABERI HOST ILI SE POVEŽI", 17, UIFactory.Teal, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 205f), new Vector2(900f, 32f), FontStyle.Bold);
            UIFactory.Label("Subtitle", onlinePanel.transform, "ONLINE PREKO CLOUDFLARE RELAY-A  •  DO 8 IGRAČA  •  BOTOVI PUNJEPAJE PRAZNA MESTA", 14, UIFactory.Muted, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 175f), new Vector2(940f, 28f));

            UIFactory.Image("Host card", onlinePanel.transform, UIFactory.Panel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-250f, 5f), new Vector2(450f, 300f));
            UIFactory.Image("Join card", onlinePanel.transform, UIFactory.Panel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(250f, 5f), new Vector2(450f, 300f));
            UIFactory.Label("Host heading", onlinePanel.transform, "HOSTUJ SOBU", 20, UIFactory.Gold, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-250f, 120f), new Vector2(380f, 32f), FontStyle.Bold);
            UIFactory.Label("Join heading", onlinePanel.transform, "POVEŽI SE", 20, UIFactory.Gold, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(250f, 120f), new Vector2(380f, 32f), FontStyle.Bold);

            UIFactory.Label("Name label", onlinePanel.transform, "IME", 13, UIFactory.Muted, TextAnchor.MiddleLeft, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-410f, 85f), new Vector2(160f, 24f));
            onlineNameInput = UIFactory.InputField("Name", onlinePanel.transform, "Igrac", 16, new Vector2(-250f, 62f), new Vector2(380f, 40f));
            UIFactory.Label("Room label", onlinePanel.transform, "KOD SOBE", 13, UIFactory.Muted, TextAnchor.MiddleLeft, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-410f, 25f), new Vector2(160f, 24f));
            onlineRoomInput = UIFactory.InputField("Room", onlinePanel.transform, "BALKAN", 12, new Vector2(-250f, 2f), new Vector2(380f, 40f));
            Button hostButton = UIFactory.Button("Host", onlinePanel.transform, "HOSTUJ", new Vector2(-340f, -68f), new Vector2(180f, 50f), HostOnline, UIFactory.Gold, 21);
            UIFactory.Button("Host class", onlinePanel.transform, "KLASA", new Vector2(-160f, -68f), new Vector2(180f, 50f), bootstrap.Ui.ShowClasses, UIFactory.PanelLight, 19);

            UIFactory.Label("Join name label", onlinePanel.transform, "IME", 13, UIFactory.Muted, TextAnchor.MiddleLeft, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(90f, 85f), new Vector2(160f, 24f));
            onlineJoinNameInput = UIFactory.InputField("Join name", onlinePanel.transform, "Igrac", 16, new Vector2(250f, 62f), new Vector2(380f, 40f));
            UIFactory.Label("Join room label", onlinePanel.transform, "KOD SOBE", 13, UIFactory.Muted, TextAnchor.MiddleLeft, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(90f, 25f), new Vector2(160f, 24f));
            InputField joinRoom = UIFactory.InputField("Join room", onlinePanel.transform, "BALKAN", 12, new Vector2(250f, 2f), new Vector2(380f, 40f));
            Button joinButton = UIFactory.Button("Join", onlinePanel.transform, "POVEŽI SE", new Vector2(250f, -68f), new Vector2(380f, 50f), () => JoinOnline(joinRoom, onlineJoinNameInput), UIFactory.Teal, 21);
            if (!NetworkSession.IsCloudSupported)
            {
                hostButton.interactable = false;
                joinButton.interactable = false;
                onlineStatusText.text = "ONLINE JE DOSTUPAN SAMO U WINDOWS VERZIJI";
            }

            UIFactory.Image("Roster card", onlinePanel.transform, UIFactory.PanelLight, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -192f), new Vector2(900f, 82f));
            onlineLobbyText = UIFactory.Label("Roster", onlinePanel.transform, "SOBA JOŠ NIJE HOSTOVANA", 16, UIFactory.Text, TextAnchor.UpperLeft, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-425f, -165f), new Vector2(850f, 68f));
            onlineStartButton = UIFactory.Button("Start", onlinePanel.transform, "ZAPOČNI MEČ", new Vector2(-170f, -280f), new Vector2(300f, 54f), bootstrap.StartMatch, UIFactory.Gold, 22);
            onlineStartButton.interactable = false;
            UIFactory.Button("Online back", onlinePanel.transform, "NAZAD / NAPUSTI", new Vector2(170f, -280f), new Vector2(300f, 54f), bootstrap.ReturnToMenu, UIFactory.PanelLight, 20);
        }

        private void HostOnline()
        {
            bootstrap.Network.HostCloud(onlineRoomInput.text, onlineNameInput.text);
        }

        private void JoinOnline(InputField room, InputField name)
        {
            bootstrap.Network.JoinCloud(room.text, name.text, bootstrap.SelectedClass.Id);
        }

        private void BuildClasses(Transform canvas)
        {
            classPanel = FullPanel("Classes", new Color(0.02f, 0.04f, 0.06f, 0.92f), canvas);
            UIFactory.Label("Title", classPanel.transform, "IZABERI KLASU", 42, UIFactory.Text, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 240f), new Vector2(800f, 60f), FontStyle.Bold);
            UIFactory.Label("Subtitle", classPanel.transform, "Svaka klasa menja zdravlje, brzinu i početno oružje.", 18, UIFactory.Muted, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 194f), new Vector2(800f, 34f));
            classButtons = new Button[Balance.Classes.Count];
            for (int i = 0; i < Balance.Classes.Count; i++)
            {
                int index = i;
                ClassDefinition definition = Balance.Classes[i];
                classButtons[i] = UIFactory.Button($"Class {i}", classPanel.transform, definition.DisplayName, new Vector2(-270f + i * 270f, 85f), new Vector2(240f, 72f), () => bootstrap.SelectClass(index), UIFactory.PanelLight, 24);
            }

            classNameText = UIFactory.Label("Class name", classPanel.transform, string.Empty, 30, UIFactory.Gold, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -10f), new Vector2(700f, 42f), FontStyle.Bold);
            classDescriptionText = UIFactory.Label("Class description", classPanel.transform, string.Empty, 19, UIFactory.Text, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -64f), new Vector2(760f, 60f));
            UIFactory.Button("Back", classPanel.transform, "NAZAD", new Vector2(-150f, -190f), new Vector2(230f, 54f), bootstrap.Ui.ShowMenu);
            UIFactory.Button("Play class", classPanel.transform, "IGRAJ", new Vector2(150f, -190f), new Vector2(230f, 54f), bootstrap.StartMatch, UIFactory.Gold, 24);
        }

        private void BuildSettings(Transform canvas)
        {
            settingsPanel = FullPanel("Settings", new Color(0.02f, 0.04f, 0.06f, 0.94f), canvas);
            UIFactory.Image("Settings card", settingsPanel.transform, UIFactory.Panel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(720f, 620f));
            UIFactory.Label("Title", settingsPanel.transform, "PODEŠAVANJA", 36, UIFactory.Text, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 260f), new Vector2(600f, 50f), FontStyle.Bold);

            UIFactory.Label("Sensitivity label", settingsPanel.transform, "Osetljivost miša", 18, UIFactory.Text, TextAnchor.MiddleLeft, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-170f, 162f), new Vector2(260f, 28f));
            sensitivityValue = UIFactory.Label("Sensitivity value", settingsPanel.transform, "1.00", 16, UIFactory.Gold, TextAnchor.MiddleRight, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(258f, 162f), new Vector2(90f, 28f));
            sensitivitySlider = UIFactory.Slider("Sensitivity", settingsPanel.transform, new Vector2(40f, 162f), settings.Sensitivity, 0.2f, 3f, value =>
            {
                settings.Sensitivity = value;
                sensitivityValue.text = value.ToString("0.00");
                bootstrap.SettingsChanged();
            });

            UIFactory.Label("Volume label", settingsPanel.transform, "Jačina zvuka", 18, UIFactory.Text, TextAnchor.MiddleLeft, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-170f, 100f), new Vector2(260f, 28f));
            volumeValue = UIFactory.Label("Volume value", settingsPanel.transform, "75%", 16, UIFactory.Gold, TextAnchor.MiddleRight, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(258f, 100f), new Vector2(90f, 28f));
            volumeSlider = UIFactory.Slider("Volume", settingsPanel.transform, new Vector2(40f, 100f), settings.Volume, 0f, 1f, value =>
            {
                settings.Volume = value;
                volumeValue.text = $"{Mathf.RoundToInt(value * 100f)}%";
                bootstrap.SettingsChanged();
            });

            UIFactory.Label("FOV label", settingsPanel.transform, "Vidno polje (FOV)", 18, UIFactory.Text, TextAnchor.MiddleLeft, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-170f, 38f), new Vector2(260f, 28f));
            fovValue = UIFactory.Label("FOV value", settingsPanel.transform, "78", 16, UIFactory.Gold, TextAnchor.MiddleRight, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(258f, 38f), new Vector2(90f, 28f));
            fovSlider = UIFactory.Slider("FOV", settingsPanel.transform, new Vector2(40f, 38f), settings.FieldOfView, 65f, 105f, value =>
            {
                settings.FieldOfView = value;
                fovValue.text = Mathf.RoundToInt(value).ToString();
                bootstrap.SettingsChanged();
            });

            UIFactory.Label("Quality label", settingsPanel.transform, "Kvalitet grafike", 18, UIFactory.Text, TextAnchor.MiddleLeft, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-60f, -26f), new Vector2(280f, 28f));
            qualityButtons = new[]
            {
                UIFactory.Button("Low", settingsPanel.transform, "NISKO", new Vector2(-120f, -75f), new Vector2(110f, 38f), () => bootstrap.SetQuality(0), UIFactory.PanelLight, 16),
                UIFactory.Button("Medium", settingsPanel.transform, "SREDNJE", new Vector2(0f, -75f), new Vector2(110f, 38f), () => bootstrap.SetQuality(1), UIFactory.PanelLight, 16),
                UIFactory.Button("High", settingsPanel.transform, "VISOKO", new Vector2(120f, -75f), new Vector2(110f, 38f), () => bootstrap.SetQuality(2), UIFactory.PanelLight, 16)
            };

            invertButtonText = UIFactory.Button("Invert", settingsPanel.transform, "OBRNI Y: NE", new Vector2(-145f, -139f), new Vector2(260f, 46f), () =>
            {
                settings.InvertY = !settings.InvertY;
                bootstrap.SettingsChanged();
                ApplySettingsToUi();
            }, UIFactory.PanelLight, 17).GetComponentInChildren<Text>();
            fpsButtonText = UIFactory.Button("FPS", settingsPanel.transform, "FPS BROJAČ: DA", new Vector2(145f, -139f), new Vector2(260f, 46f), () =>
            {
                settings.ShowFps = !settings.ShowFps;
                bootstrap.SettingsChanged();
                ApplySettingsToUi();
            }, UIFactory.PanelLight, 17).GetComponentInChildren<Text>();

            motionButtonText = UIFactory.Button("Motion", settingsPanel.transform, "KRETANJE: PUNO", new Vector2(-145f, -193f), new Vector2(260f, 46f), () =>
            {
                settings.ReduceMotion = !settings.ReduceMotion;
                bootstrap.SettingsChanged();
                ApplySettingsToUi();
            }, UIFactory.PanelLight, 17).GetComponentInChildren<Text>();
            frameLimitButtonText = UIFactory.Button("Frame limit", settingsPanel.transform, "FPS LIMIT: 120", new Vector2(145f, -193f), new Vector2(260f, 46f), () =>
            {
                int[] limits = { 60, 120, 144, 0 };
                int current = Array.IndexOf(limits, settings.FrameLimit);
                settings.FrameLimit = limits[(current + 1) % limits.Length];
                bootstrap.SettingsChanged();
                ApplySettingsToUi();
            }, UIFactory.PanelLight, 17).GetComponentInChildren<Text>();

            UIFactory.Button("Settings back", settingsPanel.transform, "NAZAD", new Vector2(0f, -268f), new Vector2(260f, 54f), () =>
            {
                if (settingsFromPause) bootstrap.Ui.ShowPause();
                else bootstrap.Ui.ShowMenu();
            }, UIFactory.Teal, 22);
        }

        private void BuildHud(Transform canvas)
        {
            hudPanel = FullPanel("HUD", new Color(0f, 0f, 0f, 0f), canvas, false);
            fpsText = UIFactory.Label("FPS", hudPanel.transform, "60 FPS", 15, UIFactory.Muted, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(92f, -28f), new Vector2(120f, 24f));
            killfeedText = UIFactory.Label("Killfeed", hudPanel.transform, string.Empty, 15, UIFactory.Text, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(216f, -66f), new Vector2(380f, 125f));
            matchText = UIFactory.Label("Match", hudPanel.transform, "03:00 • 0/20 • FFA", 20, UIFactory.Text, TextAnchor.MiddleCenter, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -30f), new Vector2(460f, 34f), FontStyle.Bold);
            miniLeaderboardText = UIFactory.Label("Mini leaderboard", hudPanel.transform, string.Empty, 15, UIFactory.Text, TextAnchor.UpperRight, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-151f, -88f), new Vector2(250f, 112f));

            UIFactory.Image("Health card", hudPanel.transform, new Color(0.03f, 0.06f, 0.08f, 0.75f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(112f, 80f), new Vector2(210f, 104f));
            UIFactory.Label("Health label", hudPanel.transform, "ZDRAVLJE", 13, UIFactory.Teal, TextAnchor.UpperLeft, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(97f, 112f), new Vector2(130f, 22f), FontStyle.Bold);
            healthText = UIFactory.Label("Health", hudPanel.transform, "100", 38, UIFactory.Text, TextAnchor.MiddleLeft, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(72f, 73f), new Vector2(120f, 50f), FontStyle.Bold);
            UIFactory.Label("Coin label", hudPanel.transform, "NOVČIĆI", 12, UIFactory.Gold, TextAnchor.MiddleRight, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(181f, 73f), new Vector2(80f, 22f));
            coinsText = UIFactory.Label("Coins", hudPanel.transform, "0", 22, UIFactory.Gold, TextAnchor.MiddleRight, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(184f, 47f), new Vector2(70f, 30f), FontStyle.Bold);

            UIFactory.Image("Ammo card", hudPanel.transform, new Color(0.03f, 0.06f, 0.08f, 0.75f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-112f, 80f), new Vector2(230f, 104f));
            weaponText = UIFactory.Label("Weapon", hudPanel.transform, "BALKANKA-12", 14, UIFactory.Gold, TextAnchor.UpperRight, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-130f, 112f), new Vector2(200f, 22f), FontStyle.Bold);
            ammoText = UIFactory.Label("Ammo", hudPanel.transform, "30 / 120", 28, UIFactory.Text, TextAnchor.MiddleRight, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-130f, 72f), new Vector2(200f, 42f), FontStyle.Bold);

            UIFactory.Label("Hotbar", hudPanel.transform, "1  BALKANKA     2  DOMAĆICA     3  DALEKOVID", 14, UIFactory.Muted, TextAnchor.MiddleCenter, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 30f), new Vector2(560f, 26f));
            grenadeText = UIFactory.Label("Grenades", hudPanel.transform, "G  —  GRANATE  2", 14, UIFactory.Gold, TextAnchor.MiddleCenter, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 58f), new Vector2(240f, 24f), FontStyle.Bold);
            UIFactory.Label("Objective", hudPanel.transform, "UNIŠTI BLOKOVE  •  SAKUPI NOVČIĆE  •  PRVI DO 20", 12, UIFactory.Muted, TextAnchor.MiddleCenter, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 8f), new Vector2(600f, 22f));

            CreateCrosshair(hudPanel.transform);
            resumePromptPanel = UIFactory.Image("Resume prompt background", hudPanel.transform, new Color(0.015f, 0.03f, 0.04f, 0.82f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -210f), new Vector2(440f, 58f), false).gameObject;
            resumePrompt = UIFactory.Label("Resume prompt", resumePromptPanel.transform, Application.platform == RuntimePlatform.WebGLPlayer ? "KLIKNI ZA KONTROLU" : "KLIKNI ZA NASTAVAK", 20, UIFactory.Gold, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, FontStyle.Bold);
            resumePromptPanel.SetActive(false);
            hitmarkerText = UIFactory.Label("Hitmarker", hudPanel.transform, "x", 30, new Color(1f, 0.8f, 0.25f, 0f), TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(40f, 40f), FontStyle.Bold);
            damageText = UIFactory.Label("Damage number", hudPanel.transform, "", 24, new Color(1f, 0.88f, 0.55f, 0f), TextAnchor.MiddleLeft, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(34f, -18f), new Vector2(90f, 34f), FontStyle.Bold);
            toastText = UIFactory.Label("Toast", hudPanel.transform, string.Empty, 24, UIFactory.Gold, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 74f), new Vector2(400f, 36f), FontStyle.Bold);
            toastText.gameObject.SetActive(false);

            deathPanel = UIFactory.Image("Death", hudPanel.transform, new Color(0.12f, 0.02f, 0.02f, 0.68f), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero).gameObject;
            UIFactory.Label("Death title", deathPanel.transform, "PAO SI NA ASFALT", 40, UIFactory.Text, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 50f), new Vector2(700f, 56f), FontStyle.Bold);
            respawnText = UIFactory.Label("Respawn", deathPanel.transform, "RESPAWN ZA 3", 22, UIFactory.Gold, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -18f), new Vector2(500f, 36f));
            deathPanel.SetActive(false);

            scoreboardPanel = UIFactory.Image("Scoreboard", hudPanel.transform, new Color(0.02f, 0.04f, 0.06f, 0.90f), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, false).gameObject;
            UIFactory.Label("Scoreboard title", scoreboardPanel.transform, "REZULTATI", 34, UIFactory.Gold, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 265f), new Vector2(700f, 48f), FontStyle.Bold);
            scoreboardText = UIFactory.Label("Scoreboard rows", scoreboardPanel.transform, string.Empty, 19, UIFactory.Text, TextAnchor.UpperLeft, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -15f), new Vector2(800f, 440f));
            scoreboardPanel.SetActive(false);
        }

        private void BuildPause(Transform canvas)
        {
            pausePanel = FullPanel("Pause", new Color(0.02f, 0.04f, 0.06f, 0.90f), canvas);
            UIFactory.Label("Title", pausePanel.transform, "PAUZA", 46, UIFactory.Text, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 170f), new Vector2(500f, 60f), FontStyle.Bold);
            UIFactory.Button("Resume", pausePanel.transform, "NASTAVI", new Vector2(0f, 75f), new Vector2(300f, 58f), bootstrap.ResumeGame, UIFactory.Gold, 24);
            UIFactory.Button("Pause settings", pausePanel.transform, "PODEŠAVANJA", new Vector2(0f, 5f), new Vector2(300f, 54f), () => bootstrap.Ui.ShowSettings(true));
            UIFactory.Button("Pause menu", pausePanel.transform, "GLAVNI MENI", new Vector2(0f, -61f), new Vector2(300f, 54f), bootstrap.ReturnToMenu);
            UIFactory.Label("Hint", pausePanel.transform, "ESC za nastavak", 15, UIFactory.Muted, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -145f), new Vector2(400f, 30f));
        }

        private void BuildResults(Transform canvas)
        {
            resultsPanel = FullPanel("Results", new Color(0.02f, 0.04f, 0.06f, 0.94f), canvas);
            UIFactory.Label("Title", resultsPanel.transform, "MEČ ZAVRŠEN", 46, UIFactory.Gold, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 210f), new Vector2(800f, 64f), FontStyle.Bold);
            UIFactory.Label("Subtitle", resultsPanel.transform, string.Empty, 25, UIFactory.Text, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 145f), new Vector2(800f, 44f));
            UIFactory.Label("Stats", resultsPanel.transform, string.Empty, 19, UIFactory.Muted, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 92f), new Vector2(800f, 36f));
            UIFactory.Label("Final board", resultsPanel.transform, "Kalemegdan je ostao bez saveznika.\nSledeći meč može biti tvoj.", 18, UIFactory.Text, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 10f), new Vector2(700f, 90f));
            UIFactory.Button("Restart", resultsPanel.transform, "JOŠ JEDAN MEČ", new Vector2(-150f, -115f), new Vector2(260f, 58f), bootstrap.StartMatch, UIFactory.Gold, 21);
            UIFactory.Button("Results menu", resultsPanel.transform, "GLAVNI MENI", new Vector2(150f, -115f), new Vector2(260f, 58f), bootstrap.ReturnToMenu);
        }

        private void CreateCrosshair(Transform parent)
        {
            Color color = new Color(1f, 1f, 1f, 0.88f);
            crosshairLines = new[]
            {
                UIFactory.Image("Cross top", parent, color, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 8f), new Vector2(2f, 8f), false).rectTransform,
                UIFactory.Image("Cross bottom", parent, color, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -8f), new Vector2(2f, 8f), false).rectTransform,
                UIFactory.Image("Cross left", parent, color, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-8f, 0f), new Vector2(8f, 2f), false).rectTransform,
                UIFactory.Image("Cross right", parent, color, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(8f, 0f), new Vector2(8f, 2f), false).rectTransform
            };
            crosshairDot = UIFactory.Image("Cross dot", parent, new Color(1f, 1f, 1f, 0.9f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(2f, 2f), false);
        }

        private void ApplySettingsToUi()
        {
            if (sensitivitySlider != null)
            {
                sensitivitySlider.SetValueWithoutNotify(settings.Sensitivity);
                volumeSlider.SetValueWithoutNotify(settings.Volume);
                fovSlider.SetValueWithoutNotify(settings.FieldOfView);
                sensitivityValue.text = settings.Sensitivity.ToString("0.00");
                volumeValue.text = $"{Mathf.RoundToInt(settings.Volume * 100f)}%";
                fovValue.text = Mathf.RoundToInt(settings.FieldOfView).ToString();
                invertButtonText.text = settings.InvertY ? "OBRNI Y: DA" : "OBRNI Y: NE";
                fpsButtonText.text = settings.ShowFps ? "FPS BROJAČ: DA" : "FPS BROJAČ: NE";
                motionButtonText.text = settings.ReduceMotion ? "KRETANJE: MANJE" : "KRETANJE: PUNO";
                frameLimitButtonText.text = settings.FrameLimit <= 0 ? "FPS LIMIT: BEZ" : $"FPS LIMIT: {settings.FrameLimit}";
                for (int i = 0; i < qualityButtons.Length; i++)
                {
                    qualityButtons[i].GetComponent<Image>().color = i == settings.QualityLevel ? UIFactory.Teal : UIFactory.PanelLight;
                }
            }
        }

        private void HideAll()
        {
            menuPanel.SetActive(false);
            classPanel.SetActive(false);
            settingsPanel.SetActive(false);
            onlinePanel.SetActive(false);
            hudPanel.SetActive(false);
            pausePanel.SetActive(false);
            resultsPanel.SetActive(false);
        }

        private static GameObject FullPanel(string name, Color color, Transform parent, bool raycast = true)
        {
            return UIFactory.Image(name, parent, color, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, raycast).gameObject;
        }

        private static Button MenuButton(string name, Transform parent, string index, string caption, string metadata, Vector2 position, Action onClick, Color background, Color accent)
        {
            Button button = UIFactory.Button(name, parent, caption, position, new Vector2(640f, 38f), onClick, background, 20);
            Text label = button.transform.Find("Caption").GetComponent<Text>();
            label.alignment = TextAnchor.MiddleLeft;
            label.rectTransform.offsetMin = new Vector2(52f, 0f);
            label.rectTransform.offsetMax = new Vector2(-150f, 0f);
            UIFactory.Label("Index", button.transform, index, 13, accent, TextAnchor.MiddleLeft, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-286f, 0f), new Vector2(36f, 20f), FontStyle.Bold);
            UIFactory.Label("Metadata", button.transform, metadata, 12, new Color(0.64f, 0.62f, 0.56f, 1f), TextAnchor.MiddleRight, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(220f, 0f), new Vector2(140f, 20f), FontStyle.Bold);
            UIFactory.Label("Arrow", button.transform, "→", 20, UIFactory.Text, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(296f, 0f), new Vector2(24f, 24f), FontStyle.Bold);
            UIFactory.Image("Rule", button.transform, new Color(0.95f, 0.93f, 0.85f, 0.12f), new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(0f, 2f), false);
            ColorBlock colors = button.colors;
            colors.highlightedColor = new Color(1.55f, 1.48f, 1.25f, 1f);
            colors.pressedColor = new Color(0.72f, 0.72f, 0.72f, 1f);
            colors.selectedColor = new Color(1.25f, 1.2f, 1.05f, 1f);
            colors.fadeDuration = 0.08f;
            button.colors = colors;
            return button;
        }

        private void OnDestroy()
        {
            if (bootstrap?.Player?.Weapon != null)
            {
                bootstrap.Player.Weapon.AmmoChanged -= HandleAmmoChanged;
            }
        }
    }
}
