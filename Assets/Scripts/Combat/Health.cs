using System;
using UnityEngine;

namespace BalkanBlock.Combat
{
    public readonly struct DamageInfo
    {
        public readonly Health Attacker;
        public readonly float Amount;
        public readonly Vector3 Point;
        public readonly Vector3 Direction;
        public readonly bool Headshot;
        public readonly string WeaponId;

        public DamageInfo(Health attacker, float amount, Vector3 point, Vector3 direction, bool headshot, string weaponId)
        {
            Attacker = attacker;
            Amount = amount;
            Point = point;
            Direction = direction;
            Headshot = headshot;
            WeaponId = weaponId;
        }
    }

    [DisallowMultipleComponent]
    public sealed class Health : MonoBehaviour
    {
        [SerializeField] private float maxHealth = 100f;
        [SerializeField] private bool isProp;
        [SerializeField] private Collider headCollider;

        public float MaxHealth => maxHealth;
        public float CurrentHealth { get; private set; }
        public bool IsAlive { get; private set; }
        public bool IsProp => isProp;
        public Collider HeadCollider => headCollider;
        public string DisplayName { get; set; } = "Igrac";
        public string CombatantId { get; set; }
        public float SpawnProtectedUntil { get; private set; }
        public bool SpawnProtected => Time.time < SpawnProtectedUntil;

        public event Action<Health, DamageInfo> Damaged;
        public event Action<Health, DamageInfo> Died;

        private void Awake()
        {
            CurrentHealth = maxHealth;
            IsAlive = true;
        }

        public void Configure(float health, bool prop = false, Collider head = null)
        {
            maxHealth = Mathf.Max(1f, health);
            isProp = prop;
            headCollider = head;
            CurrentHealth = maxHealth;
            IsAlive = true;
        }

        public void ResetHealth()
        {
            CurrentHealth = maxHealth;
            IsAlive = true;
        }

        public void GrantSpawnProtection(float seconds)
        {
            SpawnProtectedUntil = Time.time + Mathf.Max(0f, seconds);
        }

        public void SetNetworkState(float health, bool alive)
        {
            CurrentHealth = Mathf.Clamp(health, 0f, maxHealth);
            IsAlive = alive && CurrentHealth > 0f;
        }

        public bool TakeDamage(DamageInfo damage)
        {
            if (!IsAlive || damage.Amount <= 0f)
            {
                return false;
            }

            CurrentHealth = Mathf.Max(0f, CurrentHealth - damage.Amount);
            Damaged?.Invoke(this, damage);
            if (CurrentHealth > 0f)
            {
                return true;
            }

            IsAlive = false;
            Died?.Invoke(this, damage);
            return true;
        }

        public void Heal(float amount)
        {
            if (!IsAlive)
            {
                return;
            }

            CurrentHealth = Mathf.Min(maxHealth, CurrentHealth + Mathf.Max(0f, amount));
        }

        public bool WasHeadshot(Collider collider)
        {
            return headCollider != null && collider == headCollider;
        }
    }
}
