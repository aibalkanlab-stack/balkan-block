using System;
using System.Collections;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using BalkanBlock.AI;
using BalkanBlock.Audio;
using BalkanBlock.Combat;
using BalkanBlock.Core;
using BalkanBlock.Effects;
using BalkanBlock.Networking;
using BalkanBlock.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BalkanBlock.Tests
{
    public sealed class BootstrapPlayModeTests
    {
        [UnityTest]
        public IEnumerator OfflineMatchStartsPausesAndReturnsToMenu()
        {
            GameObject bootstrapObject = new GameObject("Bootstrap test");
            GameBootstrap game = bootstrapObject.AddComponent<GameBootstrap>();
            yield return null;
            yield return null;

            Assert.That(game.Ui, Is.Not.Null);
            Assert.That(game.Player, Is.Not.Null);
            Assert.That(game.Bots.Count, Is.EqualTo(7));
            Assert.That(game.Arena.Data.Boxes.Count, Is.GreaterThan(100));

            game.StartMatch();
            yield return null;
            yield return null;
            Assert.That(game.Match.Session.Phase, Is.EqualTo(MatchPhase.Playing));
            Assert.That(game.Match.Session.Scores.Count, Is.EqualTo(8));
            Assert.That(game.Player.Health.IsAlive, Is.True);
            Assert.That(game.Ui.GetComponentInChildren<Canvas>(true), Is.Not.Null);
            Assert.That(Camera.main, Is.Not.Null);
            Assert.That(Camera.main, Is.EqualTo(game.Player.ViewCamera));
            Transform weaponRoot = game.Player.ViewCamera.transform.Find("WeaponSocket/" + Balance.Balkanka.DisplayName);
            Assert.That(weaponRoot, Is.Not.Null);
            Assert.That(weaponRoot.gameObject.activeInHierarchy, Is.True);
            MeshRenderer[] weaponParts = weaponRoot.GetComponentsInChildren<MeshRenderer>();
            Assert.That(weaponParts.Length, Is.GreaterThan(0));
            int weaponPartsInFront = 0;
            foreach (MeshRenderer part in weaponParts)
            {
                Vector3 localPosition = game.Player.ViewCamera.transform.InverseTransformPoint(part.bounds.center);
                if (localPosition.z > game.Player.ViewCamera.nearClipPlane)
                {
                    weaponPartsInFront++;
                }
            }

            Assert.That(weaponPartsInFront, Is.GreaterThan(0));
            int enabledListeners = 0;
            foreach (AudioListener listener in Object.FindObjectsByType<AudioListener>())
            {
                if (listener.enabled && listener.gameObject.activeInHierarchy)
                {
                    enabledListeners++;
                }
            }

            Assert.That(enabledListeners, Is.EqualTo(1));

            game.PauseGame();
            Assert.That(game.Match.IsPaused, Is.True);
            game.ResumeGame();
            Assert.That(game.Match.IsPaused, Is.False);
            yield return null;

            game.ReturnToMenu();
            yield return null;
            Assert.That(game.Player.gameObject.activeSelf, Is.False);
            Assert.That(game.Match.IsPaused, Is.False);

            Object.DestroyImmediate(bootstrapObject);
        }

        [UnityTest]
        public IEnumerator LowQualityStartupKeepsLowCostShadows()
        {
            const string settingsKey = "balkanblock.settings.v1";
            SettingsModel previousSettings = SettingsStore.Load();
            string previousSettingsJson = PlayerPrefs.GetString(settingsKey, string.Empty);
            float previousDistance = QualitySettings.shadowDistance;
            int previousCascades = QualitySettings.shadowCascades;
            ShadowResolution previousResolution = QualitySettings.shadowResolution;
            SettingsModel lowQuality = new SettingsModel { QualityLevel = 0 };
            PlayerPrefs.SetString(settingsKey, JsonUtility.ToJson(lowQuality));
            GameObject bootstrapObject = new GameObject("Low quality startup test");
            try
            {
                GameBootstrap game = bootstrapObject.AddComponent<GameBootstrap>();
                yield return null;

                Assert.That(game.Settings.QualityLevel, Is.Zero);
                Assert.That(QualitySettings.shadowDistance, Is.LessThanOrEqualTo(32f));
                Assert.That(QualitySettings.shadowCascades, Is.EqualTo(1));
                Assert.That(QualitySettings.shadowResolution, Is.EqualTo(ShadowResolution.Low));
                Assert.That(RenderSettings.sun.shadows, Is.EqualTo(LightShadows.Hard));
            }
            finally
            {
                Object.DestroyImmediate(bootstrapObject);
                if (string.IsNullOrEmpty(previousSettingsJson))
                {
                    PlayerPrefs.DeleteKey(settingsKey);
                }
                else
                {
                    PlayerPrefs.SetString(settingsKey, previousSettingsJson);
                }

                PlayerPrefs.Save();
                SettingsStore.Apply(previousSettings);
                QualitySettings.shadowDistance = previousDistance;
                QualitySettings.shadowCascades = previousCascades;
                QualitySettings.shadowResolution = previousResolution;
            }
        }

        private static Transform FindDeep(Transform root, string name)
        {
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
            {
                if (child.name == name)
                {
                    return child;
                }
            }

            return null;
        }

        [UnityTest]
        public IEnumerator BrutalistMenuUsesDominantPlayActionAndVisibleControls()
        {
            GameObject bootstrapObject = new GameObject("Brutalist menu test");
            try
            {
                GameBootstrap game = bootstrapObject.AddComponent<GameBootstrap>();
                yield return null;
                yield return null;
                Transform menu = game.Ui.GetComponentInChildren<Canvas>(true).transform.Find("Menu");
                RectTransform play = (RectTransform)menu.Find("Play");
                RectTransform canvasRect = (RectTransform)menu.parent;

                Assert.That(menu.Find("Brand block"), Is.Not.Null);
                Assert.That(menu.Find("Accent diagonal"), Is.Not.Null);
                Assert.That(play.sizeDelta.x, Is.GreaterThanOrEqualTo(330f));
                Assert.That(play.GetComponent<Image>().color.r, Is.GreaterThan(0.9f));
                Assert.That(play.GetComponent<Image>().color.g, Is.GreaterThan(0.55f));
                Assert.That(play.GetComponent<Image>().color.b, Is.LessThan(0.25f));

                foreach (string controlName in new[] { "Play", "Online", "Classes", "Settings", "Quit", "Class name", "Change class" })
                {
                    RectTransform control = (RectTransform)FindDeep(menu, controlName);
                    Vector3[] corners = new Vector3[4];
                    control.GetWorldCorners(corners);
                    foreach (Vector3 corner in corners)
                    {
                        Vector2 local = canvasRect.InverseTransformPoint(corner);
                        Assert.That(local.x, Is.GreaterThanOrEqualTo(canvasRect.rect.xMin - 1f), $"{controlName} left edge");
                        Assert.That(local.x, Is.LessThanOrEqualTo(canvasRect.rect.xMax + 1f), $"{controlName} right edge");
                        Assert.That(local.y, Is.GreaterThanOrEqualTo(canvasRect.rect.yMin - 1f), $"{controlName} bottom edge");
                        Assert.That(local.y, Is.LessThanOrEqualTo(canvasRect.rect.yMax + 1f), $"{controlName} top edge");
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(bootstrapObject);
            }
        }

        [UnityTest]
        public IEnumerator MainMenuLayoutAndClassStatsAreFunctional()
        {
            GameObject bootstrapObject = new GameObject("Menu test");
            try
            {
                GameBootstrap game = bootstrapObject.AddComponent<GameBootstrap>();
                yield return null;
                yield return null;
                Canvas canvas = game.Ui.GetComponentInChildren<Canvas>(true);
                Transform menu = canvas.transform.Find("Menu");
                Assert.That(menu, Is.Not.Null);
                Assert.That(menu.gameObject.activeSelf, Is.True);
                Assert.That(menu.Find("Brand").GetComponent<Text>().text, Does.Contain("BALKAN"));
                RectTransform title = (RectTransform)menu.Find("Brand");
                RectTransform season = (RectTransform)menu.Find("Footer right");
                RectTransform canvasRect = (RectTransform)canvas.transform;
                foreach (RectTransform element in new[] { title, season })
                {
                    Vector3[] corners = new Vector3[4];
                    element.GetWorldCorners(corners);
                    float minX = float.PositiveInfinity;
                    float maxX = float.NegativeInfinity;
                    foreach (Vector3 corner in corners)
                    {
                        float x = canvasRect.InverseTransformPoint(corner).x;
                        minX = Mathf.Min(minX, x);
                        maxX = Mathf.Max(maxX, x);
                    }

                    string bounds = $"{element.name}: {minX:0.##}..{maxX:0.##}, canvas {canvasRect.rect.xMin:0.##}..{canvasRect.rect.xMax:0.##}";
                    Assert.That(minX, Is.GreaterThanOrEqualTo(canvasRect.rect.xMin - 0.01f), bounds);
                    Assert.That(maxX, Is.LessThanOrEqualTo(canvasRect.rect.xMax + 0.01f), bounds);
                }
                Assert.That(menu.Find("Play").GetComponent<Button>().interactable, Is.True);
                Assert.That(FindDeep(menu, "Class name").GetComponent<Text>().font.name, Does.Contain("BarlowCondensed"));
                yield return new WaitForSeconds(0.55f);
                Assert.That(menu.GetComponent<CanvasGroup>().alpha, Is.GreaterThan(0.95f));

                game.SelectClass(1);
                Assert.That(FindDeep(menu, "Class name").GetComponent<Text>().text, Is.EqualTo("IZVIĐAČ"));
                Assert.That(FindDeep(menu, "Health value").GetComponent<Text>().text, Is.EqualTo("85 HP"));
                Assert.That(FindDeep(menu, "Speed value").GetComponent<Text>().text, Is.EqualTo("110%"));
                Assert.That(FindDeep(menu, "Weapon value").GetComponent<Text>().text, Is.EqualTo("DOMAĆICA"));
            }
            finally
            {
                Object.DestroyImmediate(bootstrapObject);
            }
        }

        [UnityTest]
        public IEnumerator WeaponsDestructionAndPlayerRespawnWork()
        {
            GameObject bootstrapObject = new GameObject("Combat test");
            GameBootstrap game = bootstrapObject.AddComponent<GameBootstrap>();
            yield return null;
            yield return null;
            game.StartMatch();
            yield return null;
            yield return null;
            foreach (BotController bot in game.Bots)
            {
                bot.enabled = false;
            }

            DestructibleProp[] props = Object.FindObjectsByType<DestructibleProp>();
            Assert.That(props.Length, Is.GreaterThan(0));
            DestructibleProp prop = props[0];
            int destroyedBefore = game.Arena.DestroyedProps;
            prop.GetComponent<Health>().TakeDamage(new DamageInfo(game.Player.Health, 9999f, prop.transform.position, Vector3.up, false, "test"));
            Assert.That(game.Arena.DestroyedProps, Is.EqualTo(destroyedBefore + 1));
            Assert.That(game.Match.Session.GetScore("player").Coins, Is.EqualTo(3));

            Vector3 arenaPosition = game.Player.transform.position;
            game.Player.transform.position = new Vector3(0f, 20f, 0f);
            game.Player.Movement.Reset(Vector3.zero, false);
            yield return null;
            GameObject targetObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
            targetObject.name = "Weapon test target";
            targetObject.transform.SetParent(bootstrapObject.transform, false);
            targetObject.transform.position = game.Player.ViewCamera.transform.position + game.Player.ViewCamera.transform.forward * 2.5f;
            targetObject.transform.localScale = Vector3.one * 2f;
            Health targetHealth = targetObject.AddComponent<Health>();
            targetHealth.Configure(100f);
            Physics.SyncTransforms();
            int ammoBefore = game.Player.Weapon.CurrentAmmo;
            game.Player.Weapon.SendMessage("Fire");
            yield return null;
            Assert.That(game.Player.Weapon.CurrentAmmo, Is.EqualTo(ammoBefore - 1));
            Assert.That(targetHealth.CurrentHealth, Is.LessThan(100f));
            game.Player.transform.position = arenaPosition;
            game.Player.Controller.enabled = true;
            game.Player.Movement.Reset(Vector3.zero, true);

            game.Player.Health.TakeDamage(new DamageInfo(game.Bots[0].Health, 9999f, game.Player.transform.position, Vector3.down, false, "test"));
            Assert.That(game.Player.Health.IsAlive, Is.False);
            Assert.That(game.Player.ControlEnabled, Is.False);
            yield return new WaitForSeconds(3.15f);
            Assert.That(game.Player.Health.IsAlive, Is.True);
            Assert.That(game.Player.ControlEnabled, Is.True);

            GameObject coinObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
            coinObject.name = "Expiry test coin";
            coinObject.transform.SetParent(bootstrapObject.transform, false);
            coinObject.transform.position = new Vector3(100f, 100f, 100f);
            GameObject distantTarget = new GameObject("Distant coin target");
            distantTarget.transform.SetParent(bootstrapObject.transform, false);
            distantTarget.transform.position = new Vector3(-100f, -100f, -100f);
            CoinPickup coin = coinObject.AddComponent<CoinPickup>();
            coin.Initialize(distantTarget.transform, game.Arena.Palette.Get(VoxelMaterial.Gold), 2, 0.1f);
            bool expired = false;
            bool collected = false;
            coin.Expired += _ => expired = true;
            coin.Collected += _ => collected = true;
            yield return new WaitForSeconds(0.25f);
            Assert.That(expired, Is.True);
            Assert.That(collected, Is.False);

            Object.DestroyImmediate(bootstrapObject);
        }

        [UnityTest]
        public IEnumerator MatchRestartRestoresArenaWithoutRecreatingObjects()
        {
            GameObject bootstrapObject = new GameObject("Arena reset test");
            try
            {
                GameBootstrap game = bootstrapObject.AddComponent<GameBootstrap>();
                yield return null;
                yield return null;
                game.StartMatch();
                yield return null;

                DestructibleProp[] props = game.Arena.Props.ToArray();
                ArenaPickup[] pickups = game.Arena.Pickups.ToArray();
                Transform arenaRoot = game.Arena.transform.Find("Arena");
                GameObject[] arenaChildren = Enumerable.Range(0, arenaRoot.childCount)
                    .Select(index => arenaRoot.GetChild(index).gameObject)
                    .ToArray();
                int effectMaterials = Resources.FindObjectsOfTypeAll<Material>()
                    .Count(material => material.name == "BB Effect");

                props[0].GetComponent<Health>().TakeDamage(new DamageInfo(game.Player.Health, 9999f, props[0].transform.position, Vector3.up, false, "test"));
                game.Player.Health.TakeDamage(new DamageInfo(null, 10f, game.Player.transform.position, Vector3.up, false, "test"));
                Assert.That(pickups[0].TryCollect(game.Player.Health), Is.True);
                Assert.That(game.Arena.DestroyedProps, Is.EqualTo(1));
                Assert.That(pickups[0].IsAvailable, Is.False);

                game.StartMatch();
                yield return null;

                Assert.That(game.Arena.Props, Is.EqualTo(props));
                Assert.That(game.Arena.Pickups, Is.EqualTo(pickups));
                Assert.That(game.Arena.transform.Find("Arena"), Is.SameAs(arenaRoot));
                Assert.That(arenaRoot.childCount, Is.EqualTo(arenaChildren.Length));
                for (int i = 0; i < arenaChildren.Length; i++)
                {
                    Assert.That(arenaRoot.GetChild(i).gameObject, Is.SameAs(arenaChildren[i]));
                }

                Assert.That(game.Arena.DestroyedProps, Is.Zero);
                foreach (DestructibleProp prop in props)
                {
                    Health health = prop.GetComponent<Health>();
                    Assert.That(prop.gameObject.activeSelf, Is.True);
                    Assert.That(health.IsAlive, Is.True);
                    Assert.That(health.CurrentHealth, Is.EqualTo(health.MaxHealth));
                }

                Assert.That(pickups.All(pickup => pickup.IsAvailable), Is.True);
                Assert.That(pickups.All(pickup => pickup.transform.GetChild(0).gameObject.activeSelf), Is.True);
                Assert.That(Resources.FindObjectsOfTypeAll<Material>().Count(material => material.name == "BB Effect"), Is.EqualTo(effectMaterials));
            }
            finally
            {
                Object.DestroyImmediate(bootstrapObject);
            }
        }

        [UnityTest]
        public IEnumerator GrenadeExplosionDamagesPlayerTargetsAndProps()
        {
            GameObject bootstrapObject = new GameObject("Grenade test");
            GameBootstrap game = bootstrapObject.AddComponent<GameBootstrap>();
            yield return null;
            yield return null;
            game.StartMatch();
            yield return null;
            foreach (BotController bot in game.Bots)
            {
                bot.enabled = false;
            }

            Vector3 forward = game.Player.ViewCamera.transform.forward;
            GameObject targetObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
            targetObject.name = "Grenade target";
            targetObject.transform.SetParent(bootstrapObject.transform, false);
            targetObject.transform.position = game.Player.ViewCamera.transform.position + forward * 3f;
            targetObject.transform.localScale = Vector3.one * 2f;
            Health targetHealth = targetObject.AddComponent<Health>();
            targetHealth.Configure(150f);

            DestructibleProp prop = Object.FindObjectsByType<DestructibleProp>().First(candidate => candidate.transform.localScale.x <= 2f);
            Vector3 origin = game.Player.transform.position + forward * 1.2f + Vector3.up * 0.6f;
            prop.transform.position = origin + Vector3.right * 1.8f;
            Physics.SyncTransforms();
            int destroyedBefore = game.Arena.DestroyedProps;
            float playerHealthBefore = game.Player.Health.CurrentHealth;

            Assert.That(game.Grenades.Throw(game.Player.Health, origin, Vector3.zero), Is.True);
            Assert.That(game.Grenades.ActiveCount, Is.EqualTo(1));
            yield return new WaitForSeconds(2.4f);

            Assert.That(game.Grenades.ActiveCount, Is.Zero);
            Assert.That(targetHealth.CurrentHealth, Is.LessThan(150f));
            Assert.That(game.Player.Health.CurrentHealth, Is.LessThan(playerHealthBefore));
            Assert.That(game.Player.Health.IsAlive, Is.True);
            Assert.That(game.Arena.DestroyedProps, Is.EqualTo(destroyedBefore + 1));
            Assert.That(game.Sounds.GetLastPlayedClip(SoundId.Explosion).name, Does.StartWith("BB_exp-grenade"));
            Object.DestroyImmediate(bootstrapObject);
        }

        [UnityTest]
        public IEnumerator UdpHostAcceptsClientAndReplicatesAuthoritativeState()
        {
            Socket probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            probe.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            int port = ((IPEndPoint)probe.LocalEndPoint).Port;
            probe.Close();
            IPEndPoint hostEndpoint = new IPEndPoint(IPAddress.Loopback, port);
            Socket client = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            client.ReceiveTimeout = 50;
            GameObject bootstrapObject = new GameObject("Online transport test");
            try
            {
                GameBootstrap game = bootstrapObject.AddComponent<GameBootstrap>();
                yield return null;
                yield return null;
                game.Network.Host(port, "127.0.0.1", "Host", "TEST");
                Assert.That(game.Network.Role, Is.EqualTo(OnlineRole.Host));
                byte[] hello = NetMessages.Hello(new NetHello { Name = "Gost", ClassId = "izvidjac", RoomCode = "TEST" });
                client.SendTo(hello, hello.Length, SocketFlags.None, hostEndpoint);

                NetAccept accept = null;
                yield return WaitForPacket(client, packet => packet.Type == NetPacketType.Accepted, packet => accept = NetMessages.ReadAccepted(packet.Reader));
                Assert.That(accept.PlayerId, Is.EqualTo(1));
                Assert.That(accept.RoomCode, Is.EqualTo("TEST"));
                NetLobbyState lobby = null;
                yield return WaitForPacket(client, packet => packet.Type == NetPacketType.LobbyState, packet => lobby = NetMessages.ReadLobbyState(packet.Reader));
                Assert.That(lobby.Members.Count, Is.EqualTo(2));
                Assert.That(lobby.Members[1].Name, Is.EqualTo("Gost"));

                game.Network.BeginMatch();
                Assert.That(game.Network.MatchRunning, Is.True);
                NetStartMatch start = null;
                yield return WaitForPacket(client, packet => packet.Type == NetPacketType.StartMatch, packet => start = NetMessages.ReadStartMatch(packet.Reader));
                Assert.That(start.Members.Count, Is.EqualTo(2));
                Assert.That(game.Match.Session.Scores.Count, Is.EqualTo(8));

                NetInput input = new NetInput
                {
                    Sequence = 1,
                    Move = Vector2.up,
                    Yaw = 25f,
                    Pitch = 5f,
                    Flags = NetInputFlags.Sprint | NetInputFlags.FireHeld
                };
                byte[] inputPacket = NetMessages.Input(input);
                client.SendTo(inputPacket, inputPacket.Length, SocketFlags.None, hostEndpoint);
                NetSnapshot snapshot = null;
                yield return WaitForPacket(client, packet =>
                {
                    if (packet.Type != NetPacketType.Snapshot)
                    {
                        return false;
                    }

                    NetSnapshot candidate = NetMessages.ReadSnapshot(packet.Reader);
                    NetPlayerState remote = candidate.Players.Find(state => state.Id == accept.PlayerId);
                    if (remote == null || remote.Velocity.magnitude < 0.5f)
                    {
                        return false;
                    }

                    snapshot = candidate;
                    return true;
                }, _ => { });
                Assert.That(snapshot.Players.Count, Is.EqualTo(8));
                Assert.That(snapshot.Players.Find(state => state.Id == accept.PlayerId).ClassId, Is.EqualTo("izvidjac"));
                byte[] ack = NetMessages.EventAck(snapshot.EventId);
                client.SendTo(ack, ack.Length, SocketFlags.None, hostEndpoint);
                float keepAliveDeadline = Time.realtimeSinceStartup + 10.5f;
                while (Time.realtimeSinceStartup < keepAliveDeadline)
                {
                    byte[] ping = NetMessages.Ping(Stopwatch.GetTimestamp());
                    client.SendTo(ping, ping.Length, SocketFlags.None, hostEndpoint);
                    yield return new WaitForSeconds(0.5f);
                }

                Assert.That(game.Network.RemoteCount, Is.EqualTo(1));
            }
            finally
            {
                client.Close();
                if (bootstrapObject != null)
                {
                    Object.DestroyImmediate(bootstrapObject);
                }
            }
        }

        [UnityTest]
        public IEnumerator UdpClientReceivesLobbyMatchAndSnapshots()
        {
            Socket probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            probe.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            int port = ((IPEndPoint)probe.LocalEndPoint).Port;
            probe.Close();
            GameObject hostObject = new GameObject("Online host test");
            GameObject clientObject = new GameObject("Online client test");
            NetSnapshot received = null;
            int matchStarts = 0;
            try
            {
                GameBootstrap host = hostObject.AddComponent<GameBootstrap>();
                GameBootstrap client = clientObject.AddComponent<GameBootstrap>();
                yield return null;
                yield return null;
                host.Network.Host(port, "127.0.0.1", "Host", "TEST");
                host.Network.MatchStarted += start => matchStarts++;
                client.Network.MatchStarted += start => matchStarts++;
                client.Network.SnapshotReceived += snapshot => received = snapshot;
                client.Network.Join("127.0.0.1", port, "Gost", "TEST", "izvidjac");

                for (int frame = 0; frame < 120 && host.Network.RemoteCount == 0; frame++)
                {
                    yield return null;
                }

                Assert.That(host.Network.RemoteCount, Is.EqualTo(1));
                Assert.That(client.Network.LocalPlayerId, Is.EqualTo(1));
                Assert.That(client.Network.Role, Is.EqualTo(OnlineRole.Client));
                host.Network.BeginMatch();

                for (int frame = 0; frame < 120 && received == null; frame++)
                {
                    yield return null;
                }

                Assert.That(client.Network.MatchRunning, Is.True);
                Assert.That(client.Match.Session.Scores.Count, Is.EqualTo(8));
                Assert.That(received, Is.Not.Null);
                Assert.That(received.Players.Count, Is.EqualTo(8));
                Assert.That(received.Players.Find(state => state.Id == 1).ClassId, Is.EqualTo("izvidjac"));
                client.PauseGame();
                Assert.That(client.Player.ControlEnabled, Is.False);
                client.ResumeGame();
                Assert.That(client.Player.ControlEnabled, Is.True);

                host.Network.BeginMatch();
                Assert.That(matchStarts, Is.EqualTo(2), "Meč u toku se ne sme restartovati.");
                CombatantScore hostScore = host.Match.Session.Scores.First();
                string hostScoreId = hostScore.Id;
                hostScore.Kills = 7;
                host.Match.Session.Finish(hostScore);
                for (int frame = 0; frame < 120 && !client.Network.MatchFinished; frame++)
                {
                    yield return null;
                }

                Assert.That(host.Network.MatchFinished, Is.True);
                Assert.That(client.Network.MatchFinished, Is.True);
                uint endedTick = received.Tick;
                client.StartMatch();
                for (int frame = 0; frame < 120 && (matchStarts < 4 || received.Tick <= endedTick || received.Phase != NetMatchPhase.Playing); frame++)
                {
                    yield return null;
                }

                Assert.That(matchStarts, Is.EqualTo(4));
                Assert.That(host.Match.Session.Phase, Is.EqualTo(MatchPhase.Playing));
                Assert.That(client.Match.Session.Phase, Is.EqualTo(MatchPhase.Playing));
                Assert.That(host.Match.Session.Scores.First(score => score.Id == hostScoreId).Kills, Is.Zero);
                Assert.That(host.Network.MatchFinished, Is.False);
                Assert.That(client.Network.MatchFinished, Is.False);
                Assert.That(received.Tick, Is.GreaterThan(endedTick));
                Assert.That(received.Phase, Is.EqualTo(NetMatchPhase.Playing));
            }
            finally
            {
                Object.DestroyImmediate(clientObject);
                Object.DestroyImmediate(hostObject);
            }
        }

        [UnityTest]
        public IEnumerator WeaponSwitchHasShortAnimationWindow()
        {
            GameObject bootstrapObject = new GameObject("Weapon switch test");
            try
            {
                GameBootstrap game = bootstrapObject.AddComponent<GameBootstrap>();
                yield return null;
                yield return null;
                game.StartMatch();
                yield return null;
                yield return null;

                game.Player.Weapon.SwitchWeapon(1);
                Assert.That(game.Player.Weapon.IsSwitchingWeapon, Is.True);
                Assert.That(game.Player.Weapon.CurrentIndex, Is.EqualTo(1));

                yield return new WaitForSeconds(0.4f);
                Assert.That(game.Player.Weapon.IsSwitchingWeapon, Is.False);
                Transform shotgun = game.Player.ViewCamera.transform.Find("WeaponSocket/" + Balance.Domaca.DisplayName);
                Assert.That(shotgun, Is.Not.Null);
                Assert.That(shotgun.gameObject.activeInHierarchy, Is.True);
            }
            finally
            {
                Object.DestroyImmediate(bootstrapObject);
            }
        }

        [UnityTest]
        public IEnumerator ImportedFoleyPlaysForWeaponImpactsAndExplosions()
        {
            GameObject bootstrapObject = new GameObject("Imported foley test");
            try
            {
                GameBootstrap game = bootstrapObject.AddComponent<GameBootstrap>();
                yield return null;
                yield return null;

                game.Sounds.Play(SoundId.Rifle, 0.9f);
                Assert.That(game.Sounds.GetLastPlayedClip(SoundId.Rifle).name, Does.StartWith("BB_gun-rifle"));
                game.Sounds.PlayAt(ImpactSounds.For(ImpactMaterial.Metal), Vector3.zero, 0.3f);
                Assert.That(game.Sounds.GetLastPlayedClip(ImpactSounds.For(ImpactMaterial.Metal)).name, Does.StartWith("BB_impact-metal"));
                game.Sounds.PlayAt(SoundId.Explosion, Vector3.zero, 1f);
                Assert.That(game.Sounds.GetLastPlayedClip(SoundId.Explosion).name, Does.StartWith("BB_exp-grenade"));

                AudioSource spatial = game.Sounds.SpatialSources.First(source => source.gameObject.activeSelf);
                Assert.That(spatial.clip.loadState, Is.EqualTo(AudioDataLoadState.Loaded));
                Assert.That(spatial.clip.channels, Is.EqualTo(1));
            }
            finally
            {
                Object.DestroyImmediate(bootstrapObject);
            }
        }

        [UnityTest]
        public IEnumerator ArenaPbrMaterialsLightingAndUvScalingAreConfigured()
        {
            GameObject bootstrapObject = new GameObject("Rendering test");
            try
            {
                GameBootstrap game = bootstrapObject.AddComponent<GameBootstrap>();
                yield return null;
                yield return null;

                Assert.That(RenderSettings.ambientMode, Is.EqualTo(AmbientMode.Trilight));
                Assert.That(RenderSettings.fog, Is.True);
                Assert.That(RenderSettings.fogDensity, Is.GreaterThan(0f));
                Assert.That(RenderSettings.skybox, Is.Not.Null);
                Assert.That(RenderSettings.skybox.name, Is.EqualTo("BB Balkan Sky"));
                Assert.That(Shader.Find("BalkanBlock/ProceduralSky"), Is.Not.Null);
                Assert.That(RenderSettings.sun, Is.Not.Null);
                Assert.That(RenderSettings.sun.shadows, Is.EqualTo(
                    game.Settings.QualityLevel == 0 ? LightShadows.Hard : LightShadows.Soft));

                Material stone = game.Arena.Palette.Get(VoxelMaterial.Stone);
                Texture2D stoneTexture = stone.mainTexture as Texture2D;
                Assert.That(stoneTexture, Is.Not.Null);
                Assert.That(stoneTexture.name, Does.Contain("Concrete034"));
                Assert.That(stoneTexture.width, Is.GreaterThanOrEqualTo(512));
                Assert.That(stoneTexture.height, Is.GreaterThanOrEqualTo(512));
                Assert.That(stoneTexture.wrapMode, Is.EqualTo(TextureWrapMode.Repeat));
                Assert.That(stone.GetTexture("_BumpMap"), Is.Not.Null);
                Assert.That(stone.enableInstancing, Is.True);

                foreach (VoxelMaterial key in new[] { VoxelMaterial.Glass, VoxelMaterial.Water })
                {
                    Material transparent = game.Arena.Palette.Get(key);
                    Assert.That(transparent.color.a, Is.LessThan(1f));
                    Assert.That(transparent.GetFloat("_Mode"), Is.EqualTo(3f));
                    Assert.That(transparent.renderQueue, Is.GreaterThanOrEqualTo(3000));
                    Assert.That(transparent.IsKeywordEnabled("_ALPHABLEND_ON"), Is.True);
                }

                Transform arenaRoot = game.Arena.transform.Find("Arena");
                VoxelBox ground = game.Arena.Data.Boxes.First(box => box.Material == VoxelMaterial.Asphalt && box.Size.x > 60f);
                Transform groundObject = arenaRoot.Cast<Transform>().First(child => (child.position - ground.Center).sqrMagnitude < 0.001f);
                MeshFilter groundFilter = groundObject.GetComponent<MeshFilter>();
                MeshRenderer groundRenderer = groundObject.GetComponent<MeshRenderer>();
                Assert.That(groundFilter.sharedMesh.name, Does.StartWith("BB_Box_"));
                Vector4[] tangents = groundFilter.sharedMesh.tangents;
                Assert.That(tangents, Is.Not.Null, "Arena mesh has no tangent basis for normal mapping");
                Assert.That(tangents.Length, Is.EqualTo(groundFilter.sharedMesh.vertexCount));
                foreach (Vector4 tangent in tangents)
                {
                    Assert.That(float.IsFinite(tangent.x) && float.IsFinite(tangent.y)
                        && float.IsFinite(tangent.z) && float.IsFinite(tangent.w), Is.True);
                    Assert.That(new Vector3(tangent.x, tangent.y, tangent.z).magnitude,
                        Is.EqualTo(1f).Within(0.01f));
                }
                Assert.That(groundFilter.sharedMesh.uv.Max(value => Mathf.Max(value.x, value.y)), Is.GreaterThan(20f));
                Assert.That(groundRenderer.receiveShadows, Is.True);
                Assert.That(groundRenderer.sharedMaterial, Is.SameAs(game.Arena.Palette.Get(ground.Material)));
            }
            finally
            {
                Object.DestroyImmediate(bootstrapObject);
            }
        }

        [UnityTest]
        public IEnumerator PooledEffectsAudioAndImmediateWeaponFeedbackWork()
        {
            GameObject bootstrapObject = new GameObject("Feedback test");
            try
            {
                GameBootstrap game = bootstrapObject.AddComponent<GameBootstrap>();
                yield return null;
                yield return null;
                game.SelectClass(0);
                game.StartMatch();
                yield return null;
                foreach (BotController bot in game.Bots)
                {
                    bot.enabled = false;
                }

                int particleViews = game.Effects.PooledParticleCount + game.Effects.ActiveParticleCount;
                int pooledBefore = game.Effects.PooledParticleCount;
                Assert.That(pooledBefore, Is.GreaterThan(0));
                game.Effects.SpawnImpact(Vector3.zero, Vector3.up);
                game.Effects.SpawnMuzzle(Vector3.zero, Vector3.forward);
                game.Effects.SpawnShell(Vector3.zero, Vector3.right);
                game.Effects.SpawnTracer(Vector3.zero, Vector3.forward * 5f);
                Assert.That(game.Effects.ActiveParticleCount, Is.GreaterThan(0));
                Assert.That(game.Effects.PooledParticleCount, Is.LessThan(pooledBefore));
                Assert.That(game.Effects.PooledParticleCount + game.Effects.ActiveParticleCount, Is.EqualTo(particleViews));
                yield return new WaitForSeconds(1.25f);
                Assert.That(game.Effects.ActiveParticleCount, Is.Zero);
                Assert.That(game.Effects.PooledParticleCount, Is.EqualTo(particleViews));

                Assert.That(game.Sounds.SpatialSourceCount, Is.GreaterThanOrEqualTo(12));
                Assert.That(game.Sounds.GetComponent<AudioSource>().volume, Is.EqualTo(1f));
                Assert.That(AudioListener.volume, Is.EqualTo(game.Settings.Volume).Within(0.001f));

                Transform hud = game.Ui.GetComponentInChildren<Canvas>(true).transform.Find("HUD");
                Text ammoText = hud.Find("Ammo").GetComponent<Text>();
                Text hitmarker = hud.Find("Hitmarker").GetComponent<Text>();
                RectTransform crosshairTop = (RectTransform)hud.Find("Cross top");
                game.Player.Weapon.SwitchWeapon(0, false);
                game.Player.Weapon.RefillAll();
                game.Ui.RefreshHud();
                game.Player.transform.position = new Vector3(0f, 20f, 0f);
                game.Player.Movement.Reset(Vector3.zero, true);
                yield return null;

                GameObject targetObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
                targetObject.name = "Feedback target";
                targetObject.transform.SetParent(bootstrapObject.transform, false);
                targetObject.transform.position = game.Player.ViewCamera.transform.position + game.Player.ViewCamera.transform.forward * 2.5f;
                targetObject.transform.localScale = Vector3.one * 2f;
                Health targetHealth = targetObject.AddComponent<Health>();
                targetHealth.Configure(100f);
                Physics.SyncTransforms();

                int ammoEvents = 0;
                int reloadCompletions = 0;
                game.Player.Weapon.AmmoChanged += (_, _, _, _) => ammoEvents++;
                game.Player.Weapon.ReloadCompleted += _ => reloadCompletions++;
                int ammoBefore = game.Player.Weapon.CurrentAmmo;
                float crosshairBefore = crosshairTop.anchoredPosition.y;
                game.Player.Weapon.SendMessage("Fire");

                Assert.That(ammoEvents, Is.EqualTo(1));
                Assert.That(ammoText.text, Is.EqualTo($"{ammoBefore - 1} / {game.Player.Weapon.CurrentReserve}"));
                Assert.That(game.Player.Weapon.VisualKick, Is.GreaterThan(0f));
                Assert.That(game.Player.Weapon.CrosshairBloom, Is.GreaterThan(0f));
                Assert.That(game.Sounds.GetLastPlayedClip(SoundId.Rifle).name, Does.StartWith("BB_gun-rifle"));
                Assert.That(hitmarker.color.a, Is.GreaterThan(0.1f));
                Assert.That(targetHealth.CurrentHealth, Is.LessThan(100f));
                yield return null;
                Assert.That(crosshairTop.anchoredPosition.y, Is.GreaterThan(crosshairBefore));

                game.Player.Weapon.Reload();
                Assert.That(game.Player.Weapon.IsReloading, Is.True);
                Assert.That(ammoText.text, Is.EqualTo("PUNJENJE..."));
                yield return new WaitForSeconds(game.Player.Weapon.CurrentReloadRemaining + 0.2f);
                Assert.That(reloadCompletions, Is.EqualTo(1));
                Assert.That(game.Player.Weapon.IsReloading, Is.False);
                Assert.That(ammoText.text, Does.StartWith($"{game.Player.Weapon.CurrentWeapon.MagazineSize} /"));
            }
            finally
            {
                Object.DestroyImmediate(bootstrapObject);
            }
        }

        private static IEnumerator WaitForPacket(Socket client, Func<NetPacket, bool> matches, Action<NetPacket> handle)
        {
            byte[] buffer = new byte[NetLimits.MaxDatagramBytes];
            for (int attempt = 0; attempt < 120; attempt++)
            {
                try
                {
                    EndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                    int length = client.ReceiveFrom(buffer, ref remote);
                    if (NetCodec.TryDecode(buffer, length, out NetPacket packet) && matches(packet))
                    {
                        handle(packet);
                        yield break;
                    }
                }
                catch (SocketException exception) when (exception.SocketErrorCode == SocketError.TimedOut || exception.SocketErrorCode == SocketError.WouldBlock)
                {
                }

                yield return null;
            }

            Assert.Fail("UDP paket nije primljen na vreme.");
        }

        [UnityTest]
        public IEnumerator HealthAndAmmoPickupsAreCollectedByProximity()
        {
            GameObject bootstrapObject = new GameObject("Pickup test");
            GameBootstrap game = bootstrapObject.AddComponent<GameBootstrap>();
            yield return null;
            yield return null;
            game.StartMatch();
            yield return null;
            foreach (BotController bot in game.Bots)
            {
                bot.enabled = false;
            }

            game.Player.Health.TakeDamage(new DamageInfo(null, 50f, game.Player.transform.position, Vector3.down, false, "test"));
            ArenaPickup healthPickup = game.Arena.Pickups.First(pickup => pickup.Kind == PickupKind.Health);
            game.Player.transform.position = healthPickup.transform.position + Vector3.up * 0.15f;
            Physics.SyncTransforms();
            yield return new WaitForSeconds(0.2f);
            Assert.That(game.Player.Health.CurrentHealth, Is.GreaterThan(50f));
            Assert.That(healthPickup.IsAvailable, Is.False);

            int reserveBefore = game.Player.Weapon.CurrentReserve;
            ArenaPickup ammoPickup = game.Arena.Pickups.First(pickup => pickup.Kind == PickupKind.Ammo);
            game.Player.transform.position = ammoPickup.transform.position + Vector3.up * 0.15f;
            Physics.SyncTransforms();
            yield return new WaitForSeconds(0.2f);
            Assert.That(game.Player.Weapon.CurrentReserve, Is.GreaterThan(reserveBefore));
            Assert.That(ammoPickup.IsAvailable, Is.False);
            Object.DestroyImmediate(bootstrapObject);
        }
    }
}
