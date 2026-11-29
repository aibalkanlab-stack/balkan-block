using System;
using BalkanBlock.Combat;
using BalkanBlock.Effects;
using UnityEngine;

namespace BalkanBlock.World
{
    [DisallowMultipleComponent]
    public sealed class DestructibleProp : MonoBehaviour
    {
        public event Action<DestructibleProp, DamageInfo> Destroyed;

        private Health health;
        private EffectsSystem effects;
        private Material material;
        private float nextChipThreshold = 0.66f;

        public void Initialize(EffectsSystem effectSystem, Material surfaceMaterial)
        {
            effects = effectSystem;
            material = surfaceMaterial;
            health = GetComponent<Health>();
            if (health != null)
            {
                health.Damaged += HandleDamage;
                health.Died += HandleDeath;
            }
        }

        public void ResetState()
        {
            health?.ResetHealth();
            nextChipThreshold = 0.66f;
            gameObject.SetActive(true);
        }

        private void HandleDamage(Health source, DamageInfo damage)
        {
            float healthRatio = health.CurrentHealth / health.MaxHealth;
            if (healthRatio > nextChipThreshold)
            {
                return;
            }

            nextChipThreshold = healthRatio > 0.33f ? 0.33f : 0f;
            effects?.SpawnDebris(damage.Point, material, 4, 2.4f, 0.075f);
            effects?.SpawnBurst(damage.Point, material, 4, 1.8f);
            ImpactMaterial impact = GetComponent<ImpactSurface>()?.Surface ?? ImpactMaterial.Stone;
            effects?.SpawnImpact(damage.Point, -damage.Direction, impact);
        }

        private void HandleDeath(Health source, DamageInfo damage)
        {
            effects?.SpawnBurst(damage.Point, material, 20, 3.8f);
            effects?.SpawnDebris(damage.Point, material, 12, 4.5f, 0.20f);
            Destroyed?.Invoke(this, damage);
            gameObject.SetActive(false);
        }

        private void OnDestroy()
        {
            if (health != null)
            {
                health.Damaged -= HandleDamage;
                health.Died -= HandleDeath;
            }
        }
    }
}
