using System;
using System.Collections.Generic;
using BalkanBlock.AI;
using BalkanBlock.Audio;
using BalkanBlock.Combat;
using BalkanBlock.Effects;
using BalkanBlock.Movement;
using BalkanBlock.Networking;
using BalkanBlock.World;
using UnityEngine;
using Random = UnityEngine.Random;

namespace BalkanBlock.Core
{
    [DisallowMultipleComponent]
    public sealed class MatchManager : MonoBehaviour
    {
        public event Action<KillRecord> KillRecorded;
        public event Action<float> PlayerRespawnCountdown;
        public event Action<int> PlayerCoinsChanged;
        public event Action<CombatantScore> MatchEnded;
        public event Action<PickupKind, float> PlayerPickedUp;

        public MatchSession Session { get; private set; }
        public FirstPersonController Player { get; private set; }
        public IReadOnlyList<BotController> Bots => bots;
        public bool IsPaused { get; private set; }
        public ushort LocalNetworkId { get; set; }

        private readonly List<BotController> bots = new List<BotController>();
        private readonly List<Health> combatants = new List<Health>();
        private readonly List<CoinPickup> coins = new List<CoinPickup>();
        private readonly List<PendingRespawn> respawns = new List<PendingRespawn>();
        private VoxelWorld world;
        private EffectsSystem effects;
        private SoundBank sounds;
        private Transform coinRoot;
        private bool matchActive;
        private bool clientMode;
        private bool localWasAlive = true;
        private int lastLocalCoins;

        private sealed class PendingRespawn
        {
            public Health Health;
            public BotController Bot;
            public float Remaining;
        }

        public void StartMatch(FirstPersonController player, List<BotController> botControllers, VoxelWorld arena, EffectsSystem effectSystem, SoundBank soundBank, float duration, int scoreLimit)
        {
            StopMatch();
            clientMode = false;
            Player = player;
            bots.Clear();
            bots.AddRange(botControllers);
            world = arena;
            effects = effectSystem;
            sounds = soundBank;
            Session = new MatchSession(duration, scoreLimit);
            Session.KillRecorded += HandleKillRecord;
            Session.MatchEnded += HandleMatchEnded;
            world.PropDestroyed += HandlePropDestroyed;
            world.PickupCollected += HandlePickupCollected;

            coinRoot = new GameObject("Coins").transform;
            coinRoot.SetParent(transform, false);
            combatants.Clear();
            combatants.Add(Player.Health);
            Session.Register(Player.Health.CombatantId, Player.Health.DisplayName);
            Player.Health.Died += HandleDeath;

            foreach (BotController bot in bots)
            {
                combatants.Add(bot.Health);
                Session.Register(bot.Health.CombatantId, bot.Health.DisplayName);
                bot.Health.Died += HandleDeath;
            }

            foreach (BotController bot in bots)
            {
                bot.SetCombatants(combatants);
            }

            Session.Start();
            matchActive = true;
            IsPaused = false;
            Player.SetControlEnabled(true);
            PlayerCoinsChanged?.Invoke(0);
        }

        public void StartClientMatch(FirstPersonController player, List<BotController> botControllers, float duration, int scoreLimit)
        {
            StopMatch();
            clientMode = true;
            Player = player;
            bots.Clear();
            bots.AddRange(botControllers);
            Session = new MatchSession(duration, scoreLimit);
            Session.Register(Player.Health.CombatantId, Player.Health.DisplayName);
            localWasAlive = true;
            lastLocalCoins = 0;
            foreach (BotController bot in bots)
            {
                Session.Register(bot.Health.CombatantId, bot.Health.DisplayName);
            }

            Session.Start();
            matchActive = true;
            IsPaused = false;
            Player.SetControlEnabled(true);
            PlayerCoinsChanged?.Invoke(0);
        }

        public void ApplyNetworkSnapshot(NetSnapshot snapshot)
        {
            if (!clientMode || !matchActive || Session == null || Player?.Health == null)
            {
                return;
            }

            List<CombatantScore> scores = new List<CombatantScore>(snapshot.Players.Count);
            NetPlayerState local = null;
            foreach (NetPlayerState state in snapshot.Players)
            {
                string scoreId = state.Id == LocalNetworkId ? Player.Health.CombatantId : $"p{state.Id}";
                scores.Add(new CombatantScore(scoreId, state.Name)
                {
                    Kills = state.Kills,
                    Deaths = state.Deaths,
                    Coins = state.Coins,
                    Streak = state.Streak
                });
                if (state.Id == LocalNetworkId)
                {
                    local = state;
                }
            }

            bool wasEnded = Session.Phase == MatchPhase.Ended;
            Session.ApplyAuthorityState(snapshot.TimeRemaining, snapshot.Phase == NetMatchPhase.Playing ? MatchPhase.Playing : MatchPhase.Ended, scores);
            if (local != null)
            {
                Player.Health.SetNetworkState(local.Health, local.Alive);
                if (local.Alive && !localWasAlive)
                {
                    Player.ResetRespawnPresentation();
                }

                Player.Grenades?.ApplyAuthorityState(local.Grenades);
                Player.Weapon?.ApplyAuthorityState(local.WeaponIndex, local.Ammo, local.Reserve, local.ReloadRemaining);
                if (local.Alive && !localWasAlive)
                {
                    Player.SetControlEnabled(!IsPaused);
                    PlayerRespawnCountdown?.Invoke(0f);
                }
                else if (!local.Alive)
                {
                    Player.SetControlEnabled(false);
                    PlayerRespawnCountdown?.Invoke(local.RespawnRemaining);
                }

                localWasAlive = local.Alive;
                if (local.Coins != lastLocalCoins)
                {
                    lastLocalCoins = local.Coins;
                    PlayerCoinsChanged?.Invoke(local.Coins);
                }
            }

            if (snapshot.Phase == NetMatchPhase.Ended && !wasEnded)
            {
                Player.SetControlEnabled(false);
                foreach (BotController bot in bots)
                {
                    bot.enabled = false;
                }

                MatchEnded?.Invoke(Session.Winner);
            }
        }

        public void SetPaused(bool paused)
        {
            IsPaused = paused && matchActive;
            if (Player != null)
            {
                Player.SetControlEnabled(!IsPaused && Session.Phase != MatchPhase.Ended);
            }

            if (IsPaused)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            else if (matchActive && Session.Phase == MatchPhase.Playing && Player.IsAlive)
            {
                Player.RequestCursorLock();
            }
        }

        private void Update()
        {
            if (!matchActive || IsPaused || clientMode)
            {
                return;
            }

            Session.Tick(Time.deltaTime);
            for (int i = respawns.Count - 1; i >= 0; i--)
            {
                PendingRespawn pending = respawns[i];
                pending.Remaining -= Time.deltaTime;
                if (pending.Health == Player.Health)
                {
                    PlayerRespawnCountdown?.Invoke(Mathf.CeilToInt(Mathf.Max(0f, pending.Remaining)));
                }

                if (pending.Remaining > 0f || Session.Phase == MatchPhase.Ended)
                {
                    continue;
                }

                Respawn(pending);
                respawns.RemoveAt(i);
            }

        }

        private void HandleDeath(Health victim, DamageInfo damage)
        {
            if (!matchActive || Session.Phase == MatchPhase.Ended)
            {
                return;
            }

            Session.RecordKill(damage.Attacker?.CombatantId, victim.CombatantId, damage.Headshot, damage.WeaponId);
            SpawnCoins(victim.transform.position, 5, 2);

            if (victim == Player.Health)
            {
                NetworkTelemetry.Log("player_died", $"\"attacker\":\"{damage.Attacker?.CombatantId ?? "world"}\"");
                Player.SetControlEnabled(false);
                PlayerRespawnCountdown?.Invoke(3);
            }

            BotController bot = bots.Find(candidate => candidate.Health == victim);
            respawns.Add(new PendingRespawn
            {
                Health = victim,
                Bot = bot,
                Remaining = 3f
            });
        }

        private void HandleKillRecord(KillRecord record)
        {
            KillRecorded?.Invoke(record);
            if (record.AttackerId == Player.Health.CombatantId)
            {
                sounds?.Play(SoundId.Kill, 0.7f);
            }
        }

        private void HandleMatchEnded(CombatantScore winner)
        {
            if (!matchActive)
            {
                return;
            }

            Player.SetControlEnabled(false);
            foreach (BotController bot in bots)
            {
                bot.enabled = false;
            }

            MatchEnded?.Invoke(winner);
        }

        private void HandlePickupCollected(ArenaPickup pickup, Health collector)
        {
            if (!matchActive || collector == null)
            {
                return;
            }

            sounds?.PlayAt(SoundId.Pickup, collector.transform.position, 0.55f);
            if (collector == Player?.Health)
            {
                PlayerPickedUp?.Invoke(pickup.Kind, pickup.Amount);
            }
        }

        private void HandlePropDestroyed(DestructibleProp prop, DamageInfo damage)
        {
            if (!matchActive || damage.Attacker == null)
            {
                return;
            }

            Session.AddCoins(damage.Attacker.CombatantId, 3);
            if (damage.Attacker == Player.Health)
            {
                PlayerCoinsChanged?.Invoke(Session.GetScore(Player.Health.CombatantId)?.Coins ?? 0);
                sounds?.Play(SoundId.Coin, 0.4f);
            }
        }

        private void Respawn(PendingRespawn pending)
        {
            List<Vector3> enemyPositions = new List<Vector3>();
            foreach (Health health in combatants)
            {
                if (health != pending.Health && health.IsAlive)
                {
                    enemyPositions.Add(health.transform.position);
                }
            }

            SpawnPoint spawn = world.GetSpawn(enemyPositions.ToArray());
            if (pending.Bot != null)
            {
                pending.Bot.Respawn(spawn);
            }
            else if (pending.Health == Player.Health)
            {
                Player.Respawn(spawn);
                PlayerRespawnCountdown?.Invoke(0);
            }
        }

        private void SpawnCoins(Vector3 position, int count, int value)
        {
            if (coinRoot == null)
            {
                return;
            }

            for (int i = 0; i < count; i++)
            {
                GameObject coinObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
                coinObject.name = "Novcic";
                coinObject.transform.SetParent(coinRoot, false);
                coinObject.transform.position = position + Vector3.up * 0.5f + Random.insideUnitSphere * 0.45f;
                coinObject.transform.localScale = Vector3.one * 0.26f;
                Collider collider = coinObject.GetComponent<Collider>();
                if (collider != null)
                {
                    collider.enabled = false;
                    Destroy(collider);
                }

                coinObject.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                CoinPickup coin = coinObject.AddComponent<CoinPickup>();
                coin.Initialize(Player.transform, world.Palette.Get(VoxelMaterial.Gold), value, 22f);
                coin.Collected += HandleCoinCollected;
                coin.Expired += HandleCoinExpired;
                coins.Add(coin);
            }
        }

        private void HandleCoinCollected(CoinPickup coin)
        {
            if (!matchActive)
            {
                return;
            }

            coin.Collected -= HandleCoinCollected;
            coin.Expired -= HandleCoinExpired;
            coins.Remove(coin);
            Session.AddCoins(Player.Health.CombatantId, coin.Value);
            PlayerCoinsChanged?.Invoke(Session.GetScore(Player.Health.CombatantId)?.Coins ?? 0);
            sounds?.Play(SoundId.Coin, 0.65f);
        }

        private void HandleCoinExpired(CoinPickup coin)
        {
            coin.Collected -= HandleCoinCollected;
            coin.Expired -= HandleCoinExpired;
            coins.Remove(coin);
        }

        public float GetRespawnRemaining(Health health)
        {
            PendingRespawn pending = respawns.Find(candidate => candidate.Health == health);
            return pending?.Remaining ?? 0f;
        }

        public void StopMatch()
        {
            matchActive = false;
            IsPaused = false;
            if (Session != null)
            {
                Session.KillRecorded -= HandleKillRecord;
                Session.MatchEnded -= HandleMatchEnded;
            }

            if (world != null)
            {
                world.PropDestroyed -= HandlePropDestroyed;
                world.PickupCollected -= HandlePickupCollected;
            }

            if (Player?.Health != null)
            {
                Player.Health.Died -= HandleDeath;
                Player.SetControlEnabled(false);
            }

            foreach (BotController bot in bots)
            {
                if (bot?.Health != null)
                {
                    bot.Health.Died -= HandleDeath;
                }
            }

            foreach (CoinPickup coin in coins)
            {
                if (coin != null)
                {
                    coin.Collected -= HandleCoinCollected;
                    coin.Expired -= HandleCoinExpired;
                    Destroy(coin.gameObject);
                }
            }

            coins.Clear();
            respawns.Clear();
            if (coinRoot != null)
            {
                Destroy(coinRoot.gameObject);
                coinRoot = null;
            }

            bots.Clear();
            combatants.Clear();
        }

        private void OnDestroy()
        {
            StopMatch();
        }
    }
}
