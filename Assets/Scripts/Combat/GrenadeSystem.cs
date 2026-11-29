using System;
using System.Collections.Generic;
using BalkanBlock.Audio;
using BalkanBlock.Effects;
using BalkanBlock.World;
using UnityEngine;
using Random = UnityEngine.Random;

namespace BalkanBlock.Combat
{
    [DisallowMultipleComponent]
    public sealed class GrenadeSystem : MonoBehaviour
    {
        public event Action<DamageInfo> HitConfirmed;
        public event Action<Health, Vector3, Vector3> Thrown;
        public event Action<Vector3> Exploded;

        private sealed class Projectile
        {
            public GameObject View;
            public Health Owner;
            public Vector3 Velocity;
            public float Fuse;
            public bool PresentationOnly;
        }

        private readonly List<Projectile> active = new List<Projectile>();
        private readonly Queue<Projectile> pool = new Queue<Projectile>();
        private EffectsSystem effects;
        private SoundBank sounds;
        private Material material;

        public int ActiveCount => active.Count;

        public void Initialize(EffectsSystem effectSystem, SoundBank soundBank, MaterialPalette palette)
        {
            effects = effectSystem;
            sounds = soundBank;
            material = palette.Get(VoxelMaterial.Gold);
            Clear();
        }

        public bool Throw(Health owner, Vector3 position, Vector3 velocity, bool presentationOnly = false)
        {
            if (owner == null)
            {
                return false;
            }

            Projectile projectile = Rent();
            projectile.Owner = owner;
            projectile.Velocity = velocity;
            projectile.Fuse = Balance.Frag.Fuse;
            projectile.PresentationOnly = presentationOnly;
            projectile.View.transform.position = position;
            projectile.View.transform.rotation = Random.rotation;
            active.Add(projectile);
            sounds?.PlayAt(SoundId.GrenadeThrow, position, 0.5f);
            Thrown?.Invoke(owner, position, velocity);
            return true;
        }

        public void Clear()
        {
            foreach (Projectile projectile in active)
            {
                projectile.View.SetActive(false);
                pool.Enqueue(projectile);
            }

            active.Clear();
        }

        private void FixedUpdate()
        {
            for (int i = active.Count - 1; i >= 0; i--)
            {
                Projectile projectile = active[i];
                projectile.Fuse -= Time.fixedDeltaTime;
                Move(projectile, Time.fixedDeltaTime);
                projectile.View.transform.Rotate(520f * Time.fixedDeltaTime, 710f * Time.fixedDeltaTime, 340f * Time.fixedDeltaTime);
                if (projectile.Fuse <= 0f || projectile.View.transform.position.y < -8f)
                {
                    Explode(projectile);
                    projectile.View.SetActive(false);
                    pool.Enqueue(projectile);
                    active.RemoveAt(i);
                }
            }
        }

        private static void Move(Projectile projectile, float deltaTime)
        {
            const float radius = 0.13f;
            projectile.Velocity.y -= 18f * deltaTime;
            Vector3 movement = projectile.Velocity * deltaTime;
            float distance = movement.magnitude;
            if (distance <= 0.0001f)
            {
                return;
            }

            Vector3 direction = movement / distance;
            if (Physics.SphereCast(projectile.View.transform.position, radius, direction, out RaycastHit hit, distance, ~0, QueryTriggerInteraction.Ignore))
            {
                Health hitHealth = hit.collider.GetComponentInParent<Health>();
                if (hitHealth == projectile.Owner)
                {
                    projectile.View.transform.position += movement;
                    return;
                }

                projectile.View.transform.position = hit.point + hit.normal * (radius + 0.015f);
                projectile.Velocity = Vector3.Reflect(projectile.Velocity, hit.normal) * 0.46f;
                if (projectile.Velocity.magnitude < 0.8f)
                {
                    projectile.Velocity = Vector3.zero;
                }
            }
            else
            {
                projectile.View.transform.position += movement;
            }
        }

        private void Explode(Projectile projectile)
        {
            Vector3 position = projectile.View.transform.position;
            Exploded?.Invoke(position);
            effects?.SpawnExplosion(position);
            sounds?.PlayAt(SoundId.Explosion, position, 1f);
            if (projectile.PresentationOnly)
            {
                return;
            }

            Dictionary<Health, Collider> targets = new Dictionary<Health, Collider>();
            foreach (Collider collider in Physics.OverlapSphere(position, Balance.Frag.Radius, ~0, QueryTriggerInteraction.Ignore))
            {
                Health health = collider.GetComponentInParent<Health>();
                if (health == null || !health.IsAlive)
                {
                    continue;
                }

                float distance = Vector3.Distance(position, collider.ClosestPoint(position));
                if (!targets.TryGetValue(health, out Collider current) || distance < Vector3.Distance(position, current.ClosestPoint(position)))
                {
                    targets[health] = collider;
                }
            }

            foreach (KeyValuePair<Health, Collider> target in targets)
            {
                Vector3 point = target.Value.ClosestPoint(position);
                float distance = Vector3.Distance(position, point);
                if (distance > 0.05f && Physics.Linecast(position, point, out RaycastHit obstruction, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (!obstruction.collider.transform.IsChildOf(target.Key.transform))
                    {
                        continue;
                    }
                }

                Vector3 direction = distance > 0.05f ? (point - position).normalized : Vector3.up;
                float damage = CalculateDamage(Balance.Frag.Damage, Balance.Frag.Radius, distance);
                DamageInfo info = new DamageInfo(projectile.Owner, damage, point, direction, false, Balance.Frag.Id);
                if (target.Key.TakeDamage(info))
                {
                    HitConfirmed?.Invoke(info);
                }
            }
        }

        public static float CalculateDamage(float maxDamage, float radius, float distance)
        {
            float falloff = Mathf.Clamp01(Mathf.Max(0f, distance) / Mathf.Max(0.01f, radius));
            return maxDamage * Mathf.Lerp(1f, 0.2f, falloff);
        }

        private Projectile Rent()
        {
            Projectile projectile;
            if (pool.Count > 0)
            {
                projectile = pool.Dequeue();
            }
            else
            {
                GameObject view = GameObject.CreatePrimitive(PrimitiveType.Cube);
                view.name = "Granata";
                view.transform.SetParent(transform, false);
                view.transform.localScale = Vector3.one * 0.26f;
                Collider collider = view.GetComponent<Collider>();
                if (collider != null)
                {
                    collider.enabled = false;
                    Destroy(collider);
                }

                MeshRenderer renderer = view.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                projectile = new Projectile { View = view };
            }

            projectile.View.SetActive(true);
            return projectile;
        }
    }
}
