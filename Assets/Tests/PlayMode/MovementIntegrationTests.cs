using System.Collections;
using System.Reflection;
using BalkanBlock.AI;
using BalkanBlock.Audio;
using BalkanBlock.Combat;
using BalkanBlock.Core;
using BalkanBlock.Effects;
using BalkanBlock.Movement;
using BalkanBlock.Networking;
using BalkanBlock.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace BalkanBlock.Tests
{
    public sealed class MovementIntegrationTests
    {
        [UnityTest]
        public IEnumerator SlideLowersTheCameraAndCapsule()
        {
            GameObject bootstrapObject = new GameObject("Slide camera test");
            try
            {
                GameBootstrap game = bootstrapObject.AddComponent<GameBootstrap>();
                yield return null;
                yield return null;
                game.StartMatch();
                yield return null;
                foreach (BotController bot in game.Bots)
                {
                    bot.enabled = false;
                }

                game.Player.Movement.Tick(1f / 60f,
                    new MovementInput { Move = Vector2.up, SlidePressed = true },
                    Vector3.forward, Vector3.right);
                for (int i = 0; i < 12; i++)
                {
                    game.Player.SendMessage("UpdateCapsule");
                }

                Assert.That(game.Player.Movement.State.Sliding, Is.True);
                Assert.That(game.Player.EyeHeight, Is.LessThan(1.3f));
                Assert.That(game.Player.Controller.height, Is.LessThan(1.35f));
            }
            finally
            {
                Object.DestroyImmediate(bootstrapObject);
            }
        }

        [UnityTest]
        public IEnumerator FootstepsUseTheGroundMaterial()
        {
            GameObject bankObject = new GameObject("Footstep audio test");
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            GameObject playerObject = new GameObject("Footstep player");
            try
            {
                SoundBank bank = bankObject.AddComponent<SoundBank>();
                bank.Initialize(new SettingsModel());
                bank.GetComponent<AudioSource>().volume = 0f;
                foreach (AudioSource spatial in bank.SpatialSources)
                {
                    spatial.volume = 0f;
                }

                floor.transform.position = new Vector3(0f, -0.5f, 0f);
                floor.transform.localScale = new Vector3(20f, 1f, 20f);
                floor.AddComponent<ImpactSurface>().Surface = ImpactMaterial.Wood;
                playerObject.AddComponent<Health>();
                playerObject.AddComponent<WeaponController>();
                FirstPersonController player = playerObject.AddComponent<FirstPersonController>();
                player.Configure(new SettingsModel(), bank, Balance.Soldier, null, null);
                player.Respawn(new SpawnPoint(Vector3.zero, 0f));
                Physics.SyncTransforms();
                yield return null;

                MovementFeedbackModel feedback = new MovementFeedbackModel();
                bool footstepPlayed = false;
                AudioClip footstepClip = null;
                player.Footstep += () =>
                {
                    footstepPlayed = true;
                    footstepClip = bank.GetLastPlayedClip(FootstepSounds.For(ImpactMaterial.Wood));
                };
                float timeout = Time.realtimeSinceStartup + 2f;
                while (player.IsGrounded == false && Time.realtimeSinceStartup < timeout)
                {
                    yield return null;
                }

                Assert.That(
                    player.IsGrounded,
                    Is.True,
                    $"pos {player.transform.position}, collision {player.Controller.collisionFlags}");

                player.Movement.Reset(Vector3.right * 7f, true);
                player.Movement.Settings.GroundFriction = 0f;
                timeout = Time.realtimeSinceStartup + 1f;
                while (!footstepPlayed && Time.realtimeSinceStartup < timeout)
                {
                    feedback.Tick(1f / 60f, 7f, 0f, 0f, true, false, false, false, false, false);
                    yield return null;
                }

                Assert.That(footstepPlayed, Is.True);
                Assert.That(footstepClip, Is.Not.Null);
                Assert.That(footstepClip.name, Does.StartWith("BB_foot-wood"));
            }
            finally
            {
                Object.DestroyImmediate(floor);
                Object.DestroyImmediate(playerObject);
                Object.DestroyImmediate(bankObject);
            }
        }

        [UnityTest]
        public IEnumerator PlayerSpawnCameraAndHeadUseTheFootOrigin()
        {
            GameObject playerObject = new GameObject("Origin player");
            try
            {
                playerObject.AddComponent<Health>();
                playerObject.AddComponent<WeaponController>();
                FirstPersonController player = playerObject.AddComponent<FirstPersonController>();
                player.Configure(new SettingsModel(), null, Balance.Soldier, null, null);
                SpawnPoint spawn = new SpawnPoint(new Vector3(2f, 0.05f, -3f), 45f);

                player.Respawn(spawn);
                player.Controller.enabled = false;

                Assert.That(player.transform.position, Is.EqualTo(spawn.Position));
                Assert.That(player.Controller.center.y, Is.EqualTo(player.Controller.height * 0.5f).Within(0.001f));
                yield return null;
                Physics.SyncTransforms();

                float cameraY = player.ViewCamera.transform.position.y;
                float headY = player.Health.HeadCollider.bounds.center.y;
                Assert.That(cameraY, Is.EqualTo(headY).Within(0.01f), $"camera {cameraY}, head {headY}");
                Assert.That(cameraY, Is.EqualTo(spawn.Position.y + player.EyeHeight).Within(0.02f));
            }
            finally
            {
                Object.DestroyImmediate(playerObject);
            }
        }

        [UnityTest]
        public IEnumerator BotSpawnKeepsAvatarFeetAtTheSpawnOrigin()
        {
            GameObject botObject = new GameObject("Origin bot");
            try
            {
                botObject.AddComponent<Health>();
                BotController bot = botObject.AddComponent<BotController>();
                SpawnPoint spawn = new SpawnPoint(new Vector3(-2f, 0.05f, 3f), -30f);

                bot.Initialize("origin-bot", "ORIGIN", spawn, 0.5f, null, null, null, null);

                Assert.That(bot.transform.position, Is.EqualTo(spawn.Position));
                Physics.SyncTransforms();
                MeshRenderer leg = bot.transform.Find("Leg L").GetComponent<MeshRenderer>();
                float feetY = leg.bounds.min.y;
                Assert.That(feetY, Is.EqualTo(spawn.Position.y).Within(0.08f), $"feet {feetY}, spawn {spawn.Position.y}");
                Assert.That(bot.Health.HeadCollider.bounds.center.y, Is.GreaterThan(spawn.Position.y + 1.4f));
                yield break;
            }
            finally
            {
                Object.DestroyImmediate(botObject);
            }
        }

        [UnityTest]
        public IEnumerator LandingMovesTheCameraDownBeforeItRecovers()
        {
            GameObject playerObject = new GameObject("Landing player");
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                floor.transform.position = new Vector3(0f, -0.5f, 0f);
                floor.transform.localScale = new Vector3(20f, 1f, 20f);
                playerObject.AddComponent<Health>();
                playerObject.AddComponent<WeaponController>();
                FirstPersonController player = playerObject.AddComponent<FirstPersonController>();
                player.Configure(new SettingsModel(), null, Balance.Soldier, null, null);
                player.Respawn(new SpawnPoint(Vector3.zero, 0f));
                yield return null;

                float restY = player.ViewCamera.transform.localPosition.y;
                bool landed = false;
                player.Landed += () => landed = true;
                player.Controller.enabled = false;
                player.transform.position = new Vector3(0f, 4f, 0f);
                player.Controller.enabled = true;
                Physics.SyncTransforms();
                player.Movement.Reset(Vector3.zero, false);
                float timeout = Time.realtimeSinceStartup + 2f;
                while (!landed && Time.realtimeSinceStartup < timeout)
                {
                    yield return null;
                }

                Assert.That(landed, Is.True);
                yield return null;
                Assert.That(player.ViewCamera.transform.localPosition.y, Is.LessThan(restY - 0.03f));
            }
            finally
            {
                Object.DestroyImmediate(floor);
                Object.DestroyImmediate(playerObject);
            }
        }
    }

    public sealed class OneShotInputIntegrationTests : InputTestFixture
    {
        [Test]
        public void JumpPressedBetweenFixedUpdatesIsConsumed()
        {
            GameObject playerObject = new GameObject("One-shot input player");
            try
            {
                playerObject.AddComponent<Health>();
                playerObject.AddComponent<WeaponController>();
                FirstPersonController player = playerObject.AddComponent<FirstPersonController>();
                player.Configure(new SettingsModel(), null, Balance.Soldier, null, null);
                player.Respawn(new SpawnPoint(Vector3.zero, 0f));
                Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
                bool jumped = false;
                player.Jumped += () => jumped = true;
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                Set(keyboard.spaceKey, 1f);
                typeof(FirstPersonController).GetMethod("Update", flags).Invoke(player, null);
                Set(keyboard.spaceKey, 0f);

                typeof(FirstPersonController).GetMethod("FixedUpdate", flags).Invoke(player, null);

                Assert.That(player.CurrentInput.JumpPressed, Is.True);
                Assert.That(jumped, Is.True);
            }
            finally
            {
                Object.DestroyImmediate(playerObject);
            }
        }

        [Test]
        public void JumpPressedIsNotRepeatedByAnotherFixedUpdate()
        {
            GameObject playerObject = new GameObject("One-shot repeat player");
            try
            {
                playerObject.AddComponent<Health>();
                playerObject.AddComponent<WeaponController>();
                FirstPersonController player = playerObject.AddComponent<FirstPersonController>();
                player.Configure(new SettingsModel(), null, Balance.Soldier, null, null);
                player.Respawn(new SpawnPoint(Vector3.zero, 0f));
                Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                Set(keyboard.spaceKey, 1f);
                typeof(FirstPersonController).GetMethod("Update", flags).Invoke(player, null);

                typeof(FirstPersonController).GetMethod("FixedUpdate", flags).Invoke(player, null);
                Assert.That(player.CurrentInput.JumpPressed, Is.True);

                typeof(FirstPersonController).GetMethod("FixedUpdate", flags).Invoke(player, null);
                Assert.That(player.CurrentInput.JumpPressed, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(playerObject);
            }
        }

        [Test]
        public void SlidePressedBetweenFixedUpdatesIsConsumed()
        {
            GameObject playerObject = new GameObject("One-shot slide player");
            try
            {
                playerObject.AddComponent<Health>();
                playerObject.AddComponent<WeaponController>();
                FirstPersonController player = playerObject.AddComponent<FirstPersonController>();
                player.Configure(new SettingsModel(), null, Balance.Soldier, null, null);
                player.Respawn(new SpawnPoint(Vector3.zero, 0f));
                Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                Set(keyboard.wKey, 1f);
                Set(keyboard.leftCtrlKey, 1f);
                typeof(FirstPersonController).GetMethod("Update", flags).Invoke(player, null);
                Set(keyboard.leftCtrlKey, 0f);

                typeof(FirstPersonController).GetMethod("FixedUpdate", flags).Invoke(player, null);

                Assert.That(player.CurrentInput.SlidePressed, Is.True);
                Assert.That(player.IsSliding, Is.True);
            }
            finally
            {
                Object.DestroyImmediate(playerObject);
            }
        }

        [Test]
        public void GrenadePressedBetweenFixedUpdatesIsConsumed()
        {
            GameObject playerObject = new GameObject("One-shot grenade player");
            GameObject grenadeObject = new GameObject("One-shot grenade system");
            try
            {
                GrenadeSystem grenades = grenadeObject.AddComponent<GrenadeSystem>();
                grenades.Initialize(null, null, new MaterialPalette());
                playerObject.AddComponent<Health>();
                playerObject.AddComponent<WeaponController>();
                FirstPersonController player = playerObject.AddComponent<FirstPersonController>();
                player.Configure(new SettingsModel(), null, Balance.Soldier, null, grenades);
                player.Respawn(new SpawnPoint(Vector3.zero, 0f));
                Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                Set(keyboard.gKey, 1f);
                typeof(FirstPersonController).GetMethod("Update", flags).Invoke(player, null);
                Set(keyboard.gKey, 0f);

                typeof(FirstPersonController).GetMethod("FixedUpdate", flags).Invoke(player, null);

                Assert.That(grenades.ActiveCount, Is.EqualTo(1));
            }
            finally
            {
                Object.DestroyImmediate(playerObject);
                Object.DestroyImmediate(grenadeObject);
            }
        }
    }

    public sealed class RespawnPresentationIntegrationTests
    {
        [Test]
        public void AuthorityRespawnClearsPlayerAndWeaponPresentation()
        {
            GameObject matchObject = new GameObject("Authority respawn match");
            GameObject playerObject = new GameObject("Authority respawn player");
            try
            {
                MatchManager match = matchObject.AddComponent<MatchManager>();
                playerObject.AddComponent<Health>();
                WeaponController weapon = playerObject.AddComponent<WeaponController>();
                FirstPersonController player = playerObject.AddComponent<FirstPersonController>();
                player.Configure(new SettingsModel(), null, Balance.Soldier, null, null);
                player.Respawn(new SpawnPoint(Vector3.zero, 0f));
                weapon.Initialize(player.ViewCamera, null, null, new SettingsModel());
                match.StartClientMatch(player, new System.Collections.Generic.List<BotController>(), 60f, 2);
                match.LocalNetworkId = 0;

                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                SetField(player, "crouching", true);
                player.Controller.height = 1.25f;
                player.Controller.center = new Vector3(0f, 0.625f, 0f);
                typeof(FirstPersonController).GetMethod("UpdateCapsule", flags).Invoke(player, null);
                player.AddRecoil(0.2f, 0.1f);
                MovementFeedbackModel feedback = (MovementFeedbackModel)GetField(player, "movementFeedback");
                feedback.Land(12f);
                weapon.ApplyVisualKick(Balance.Balkanka);
                SetField(weapon, "IsAiming", true);
                SetField(weapon, "adsBlend", 0.8f);
                SetField(weapon, "swayX", 0.02f);
                SetField(weapon, "switchTimer", 0.2f);

                NetSnapshot dead = new NetSnapshot
                {
                    TimeRemaining = 60f,
                    Phase = NetMatchPhase.Playing
                };
                dead.Players.Add(new NetPlayerState { Id = 0, Name = "Ti", Health = 0f, Alive = false });
                match.ApplyNetworkSnapshot(dead);

                NetSnapshot alive = new NetSnapshot
                {
                    TimeRemaining = 60f,
                    Phase = NetMatchPhase.Playing
                };
                alive.Players.Add(new NetPlayerState { Id = 0, Name = "Ti", Health = 100f, Alive = true });
                match.ApplyNetworkSnapshot(alive);

                Assert.That(player.Controller.height, Is.EqualTo(1.8f).Within(0.001f));
                Assert.That(player.Controller.center.y, Is.EqualTo(0.9f).Within(0.001f));
                Assert.That(player.ViewCamera.transform.localPosition.y, Is.EqualTo(player.EyeHeight).Within(0.001f));
                Assert.That(((RecoilSpring)GetField(player, "recoilPitchSpring")).Value, Is.Zero);
                Assert.That(((RecoilSpring)GetField(player, "recoilYawSpring")).Value, Is.Zero);
                Assert.That(feedback.VerticalOffset, Is.Zero);
                Assert.That(feedback.Roll, Is.Zero);
                Assert.That(feedback.PitchOffset, Is.Zero);
                Assert.That(weapon.IsAiming, Is.False);
                Assert.That(weapon.FovModifier, Is.Zero);
                Assert.That(weapon.VisualKick, Is.Zero);
                Assert.That(weapon.CrosshairBloom, Is.Zero);
                Assert.That(weapon.IsSwitchingWeapon, Is.False);
                Assert.That(GetField(weapon, "swayX"), Is.Zero);
                Assert.That(GetField(weapon, "swayY"), Is.Zero);
            }
            finally
            {
                matchObject.GetComponent<MatchManager>().StopMatch();
                Object.DestroyImmediate(playerObject);
                Object.DestroyImmediate(matchObject);
            }
        }

        private static object GetField(object target, string name)
        {
            return target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target);
        }

        private static void SetField(object target, string name, object value)
        {
            target.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public)
                ?.SetValue(target, value);
            target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
                ?.SetValue(target, value);
        }
    }

    public sealed class CursorResumeIntegrationTests : InputTestFixture
    {
        [Test]
        public void ResumeClickRequestsCaptureWithoutFiring()
        {
            GameObject playerObject = new GameObject("Cursor resume player");
            try
            {
                playerObject.AddComponent<Health>();
                WeaponController weapon = playerObject.AddComponent<WeaponController>();
                FirstPersonController player = playerObject.AddComponent<FirstPersonController>();
                player.Configure(new SettingsModel(), null, Balance.Soldier, null, null);
                player.Respawn(new SpawnPoint(Vector3.zero, 0f));
                weapon.Initialize(player.ViewCamera, null, null, new SettingsModel());
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                Mouse mouse = InputSystem.AddDevice<Mouse>();
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                int ammoBefore = weapon.CurrentAmmo;

                Set(mouse.leftButton, 1f);
                typeof(FirstPersonController).GetMethod("Update", flags).Invoke(player, null);
                typeof(WeaponController).GetMethod("Update", flags).Invoke(weapon, null);

                Assert.That(player.SuppressFireThisFrame, Is.True);
                Assert.That(weapon.CurrentAmmo, Is.EqualTo(ammoBefore));

                Set(mouse.leftButton, 0f);
                typeof(FirstPersonController).GetMethod("LateUpdate", flags).Invoke(player, null);
                Assert.That(player.SuppressFireThisFrame, Is.False);
            }
            finally
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                Object.DestroyImmediate(playerObject);
            }
        }
    }

    public sealed class WeaponAuthorityIntegrationTests : InputTestFixture
    {
        [Test]
        public void SameWeaponAuthoritySnapshotPreservesAim()
        {
            GameObject playerObject = new GameObject("Authority aim player");
            try
            {
                playerObject.AddComponent<Health>();
                WeaponController weapon = playerObject.AddComponent<WeaponController>();
                FirstPersonController player = playerObject.AddComponent<FirstPersonController>();
                SettingsModel settings = new SettingsModel();
                player.Configure(settings, null, Balance.Soldier, null, null);
                player.Respawn(new SpawnPoint(Vector3.zero, 0f));
                weapon.Initialize(player.ViewCamera, null, null, settings);
                Mouse mouse = InputSystem.AddDevice<Mouse>();
                Set(mouse.rightButton, 1f);
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                typeof(WeaponController).GetMethod("Update", flags).Invoke(weapon, null);
                float adsBefore = weapon.FovModifier;

                weapon.ApplyAuthorityState(weapon.CurrentIndex, weapon.CurrentAmmo, weapon.CurrentReserve, 0f);

                Assert.That(weapon.IsAiming, Is.True);
                Assert.That(weapon.FovModifier, Is.EqualTo(adsBefore).Within(0.0001f), $"ADS FOV before {adsBefore}, after {weapon.FovModifier}");
            }
            finally
            {
                Object.DestroyImmediate(playerObject);
            }
        }
    }

    public sealed class LookControlIntegrationTests : InputTestFixture
    {
        [Test]
        public void MouseUpLooksUp()
        {
            GameObject playerObject = new GameObject("Look up player");
            try
            {
                FirstPersonController player = CreatePlayer(playerObject, new SettingsModel());
                Mouse mouse = InputSystem.AddDevice<Mouse>();

                Set(mouse.delta, new Vector2(0f, 120f));
                UpdateLookAndCamera(player);

                Assert.That(player.LookAngles.y, Is.LessThan(-0.1f), $"pitch {player.LookAngles.y}");
                Assert.That(player.ViewCamera.transform.localRotation.x, Is.LessThan(-0.001f));
            }
            finally
            {
                Object.DestroyImmediate(playerObject);
            }
        }

        [Test]
        public void MaximumSensitivityTurnsFasterThanTheOldRangeAllowed()
        {
            GameObject playerObject = new GameObject("Maximum sensitivity player");
            try
            {
                FirstPersonController player = CreatePlayer(playerObject, new SettingsModel { Sensitivity = 3f });
                Mouse mouse = InputSystem.AddDevice<Mouse>();

                Set(mouse.delta, new Vector2(100f, 0f));
                UpdateLookAndCamera(player);

                float degrees = Mathf.Abs(player.LookAngles.x) * Mathf.Rad2Deg;
                Assert.That(degrees, Is.GreaterThan(48f),
                    $"Maksimalna osetljivost daje samo {degrees:F1}° za 100 brojeva.");
            }
            finally
            {
                Object.DestroyImmediate(playerObject);
            }
        }

        [Test]
        public void InvertedMouseUpLooksDown()
        {
            GameObject playerObject = new GameObject("Inverted look player");
            try
            {
                FirstPersonController player = CreatePlayer(playerObject, new SettingsModel { InvertY = true });
                Mouse mouse = InputSystem.AddDevice<Mouse>();

                Set(mouse.delta, new Vector2(0f, 120f));
                UpdateLookAndCamera(player);

                Assert.That(player.LookAngles.y, Is.GreaterThan(0.1f), $"pitch {player.LookAngles.y}");
                Assert.That(player.ViewCamera.transform.localRotation.x, Is.GreaterThan(0.001f));
            }
            finally
            {
                Object.DestroyImmediate(playerObject);
            }
        }

        [Test]
        public void PositiveRecoilKicksTheViewUpward()
        {
            GameObject playerObject = new GameObject("Recoil direction player");
            try
            {
                FirstPersonController player = CreatePlayer(playerObject, new SettingsModel());

                player.AddRecoil(0.2f, 0f);
                UpdateLookAndCamera(player);

                Assert.That(player.ViewCamera.transform.localRotation.x, Is.LessThan(-0.02f));
            }
            finally
            {
                Object.DestroyImmediate(playerObject);
            }
        }

        [Test]
        public void MovementFeedbackAnglesKeepTheirDegreeScale()
        {
            GameObject playerObject = new GameObject("Camera feedback player");
            try
            {
                FirstPersonController player = CreatePlayer(playerObject, new SettingsModel());
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                MovementFeedbackModel feedback = (MovementFeedbackModel)typeof(FirstPersonController)
                    .GetField("movementFeedback", flags).GetValue(player);
                feedback.GetType().GetField("roll", flags).SetValue(feedback, 12.5f);
                typeof(FirstPersonController).GetField("lastInput", flags).SetValue(
                    player, MovementInput.Empty);
                player.Movement.Reset(Vector3.zero, true);

                typeof(FirstPersonController).GetMethod("UpdateCamera", flags).Invoke(
                    player, new object[] { 0f, 0f });

                Assert.That(player.ViewCamera.transform.localRotation.eulerAngles.z,
                    Is.EqualTo(12.5f).Within(0.01f));
            }
            finally
            {
                Object.DestroyImmediate(playerObject);
            }
        }

        private static FirstPersonController CreatePlayer(GameObject playerObject, SettingsModel settings)
        {
            playerObject.AddComponent<Health>();
            playerObject.AddComponent<WeaponController>();
            FirstPersonController player = playerObject.AddComponent<FirstPersonController>();
            player.Configure(settings, null, Balance.Soldier, null, null);
            player.Respawn(new SpawnPoint(Vector3.zero, 0f));
            return player;
        }

        private static void UpdateLookAndCamera(FirstPersonController player)
        {
            System.Type type = typeof(FirstPersonController);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            type.GetMethod("UpdateLook", flags).Invoke(player, null);
            UpdateCamera(player, 0f);
        }

        private static void UpdateCamera(FirstPersonController player, float turnDelta)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(FirstPersonController).GetMethod("UpdateCamera", flags).Invoke(
                player, new object[] { 1f / 60f, turnDelta });
        }
    }
}
