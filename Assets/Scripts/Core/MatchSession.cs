using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace BalkanBlock.Core
{
    public enum MatchPhase
    {
        Warmup,
        Playing,
        Ended
    }

    public sealed class CombatantScore
    {
        public string Id { get; }
        public string DisplayName { get; }
        public int Kills { get; set; }
        public int Deaths { get; set; }
        public int Coins { get; set; }
        public int Streak { get; set; }

        public CombatantScore(string id, string displayName)
        {
            Id = id;
            DisplayName = displayName;
        }
    }

    public readonly struct KillRecord
    {
        public readonly string AttackerId;
        public readonly string VictimId;
        public readonly string AttackerName;
        public readonly string VictimName;
        public readonly bool Headshot;
        public readonly string WeaponId;
        public readonly float TimeRemaining;

        public KillRecord(CombatantScore attacker, CombatantScore victim, bool headshot, string weaponId, float timeRemaining)
        {
            AttackerId = attacker?.Id;
            VictimId = victim.Id;
            AttackerName = attacker?.DisplayName ?? "Arena";
            VictimName = victim.DisplayName;
            Headshot = headshot;
            WeaponId = weaponId;
            TimeRemaining = timeRemaining;
        }
    }

    public sealed class MatchSession
    {
        public MatchPhase Phase { get; private set; } = MatchPhase.Warmup;
        public float TimeRemaining { get; private set; }
        public int ScoreLimit { get; }
        public CombatantScore Winner { get; private set; }
        public IReadOnlyCollection<CombatantScore> Scores => scores.Values;

        public event Action<KillRecord> KillRecorded;
        public event Action<CombatantScore> MatchEnded;

        private readonly Dictionary<string, CombatantScore> scores = new Dictionary<string, CombatantScore>();
        private readonly float duration;

        public MatchSession(float durationSeconds = 180f, int scoreLimit = 20)
        {
            duration = Mathf.Max(1f, durationSeconds);
            ScoreLimit = Mathf.Max(1, scoreLimit);
            TimeRemaining = duration;
        }

        public void Register(string id, string displayName)
        {
            if (string.IsNullOrWhiteSpace(id) || scores.ContainsKey(id))
            {
                return;
            }

            scores[id] = new CombatantScore(id, displayName);
        }

        public void Start()
        {
            if (Phase == MatchPhase.Ended)
            {
                return;
            }

            Phase = MatchPhase.Playing;
        }

        public void Tick(float deltaTime)
        {
            if (Phase != MatchPhase.Playing)
            {
                return;
            }

            TimeRemaining = Mathf.Max(0f, TimeRemaining - Mathf.Max(0f, deltaTime));
            if (TimeRemaining <= 0f)
            {
                Finish();
            }
        }

        public KillRecord RecordKill(string attackerId, string victimId, bool headshot, string weaponId)
        {
            if (Phase != MatchPhase.Playing || !scores.TryGetValue(victimId, out CombatantScore victim))
            {
                return default;
            }

            CombatantScore attacker = null;
            if (!string.IsNullOrEmpty(attackerId) && attackerId != victimId && scores.TryGetValue(attackerId, out CombatantScore candidate))
            {
                attacker = candidate;
                attacker.Kills++;
                attacker.Streak++;
            }

            victim.Deaths++;
            victim.Streak = 0;
            KillRecord record = new KillRecord(attacker, victim, headshot, weaponId, TimeRemaining);
            KillRecorded?.Invoke(record);

            if (attacker != null && attacker.Kills >= ScoreLimit)
            {
                Finish(attacker);
            }

            return record;
        }

        public void ApplyAuthorityState(float timeRemaining, MatchPhase phase, IReadOnlyList<CombatantScore> authoritativeScores)
        {
            TimeRemaining = Mathf.Max(0f, timeRemaining);
            Phase = phase;
            scores.Clear();
            if (authoritativeScores != null)
            {
                foreach (CombatantScore score in authoritativeScores)
                {
                    if (score != null && !string.IsNullOrEmpty(score.Id))
                    {
                        scores[score.Id] = score;
                    }
                }
            }

            Winner = phase == MatchPhase.Ended ? GetLeaderboard().FirstOrDefault() : null;
        }

        public void AddCoins(string combatantId, int amount)
        {
            if (scores.TryGetValue(combatantId, out CombatantScore score))
            {
                score.Coins += Mathf.Max(0, amount);
            }
        }

        public CombatantScore GetScore(string id)
        {
            return scores.TryGetValue(id, out CombatantScore score) ? score : null;
        }

        public IReadOnlyList<CombatantScore> GetLeaderboard()
        {
            return scores.Values
                .OrderByDescending(score => score.Kills)
                .ThenBy(score => score.Deaths)
                .ThenBy(score => score.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public void Finish(CombatantScore forcedWinner = null)
        {
            if (Phase == MatchPhase.Ended)
            {
                return;
            }

            Phase = MatchPhase.Ended;
            Winner = forcedWinner ?? GetLeaderboard().FirstOrDefault();
            MatchEnded?.Invoke(Winner);
        }
    }
}
