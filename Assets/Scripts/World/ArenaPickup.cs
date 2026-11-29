using System;
using BalkanBlock.Combat;
using UnityEngine;
using Random = UnityEngine.Random;

namespace BalkanBlock.World
{
    public enum PickupKind
    {
        Health,
        Ammo
    }

    [DisallowMultipleComponent]
    public sealed class ArenaPickup : MonoBehaviour
    {
        public event Action<ArenaPickup, Health> Collected;

        public PickupKind Kind { get; private set; }
        public float Amount { get; private set; }
        public bool IsAvailable { get; private set; }
        public float RespawnRemaining { get; private set; }

        private Transform visual;
        private SphereCollider trigger;
        private float respawnDelay;
        private float phase;
        private bool presentationOnly;

        public void Initialize(PickupKind kind, MaterialPalette palette, float amount, float delay)
        {
            Kind = kind;
            Amount = amount;
            respawnDelay = delay;
            phase = Random.Range(0f, Mathf.PI * 2f);

            visual = new GameObject("Pickup visual").transform;
            visual.SetParent(transform, false);
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = Kind == PickupKind.Health ? "Zdravlje" : "Municija";
            cube.transform.SetParent(visual, false);
            cube.transform.localScale = Vector3.one * 0.82f;
            MeshRenderer renderer = cube.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = palette.Get(Kind == PickupKind.Health ? VoxelMaterial.FabricTeal : VoxelMaterial.Gold);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Collider cubeCollider = cube.GetComponent<Collider>();
            if (cubeCollider != null)
            {
                cubeCollider.enabled = false;
                Destroy(cubeCollider);
            }

            Material symbolMaterial = palette.Get(VoxelMaterial.Plaster);
            if (Kind == PickupKind.Health)
            {
                CreateSymbol(new Vector3(0f, 0.53f, 0f), new Vector3(0.12f, 0.42f, 0.12f), symbolMaterial);
                CreateSymbol(new Vector3(0f, 0.53f, 0f), new Vector3(0.42f, 0.12f, 0.12f), symbolMaterial);
            }
            else
            {
                for (int i = -1; i <= 1; i++)
                {
                    CreateSymbol(new Vector3(i * 0.18f, 0.53f, 0f), new Vector3(0.10f, 0.34f, 0.10f), symbolMaterial);
                }
            }

            trigger = gameObject.AddComponent<SphereCollider>();
            trigger.radius = 0.78f;
            trigger.isTrigger = true;
            Reset();
        }

        public void Reset()
        {
            IsAvailable = true;
            RespawnRemaining = 0f;
            if (visual != null)
            {
                visual.gameObject.SetActive(true);
            }

            if (trigger != null)
            {
                trigger.enabled = !presentationOnly;
            }
        }

        public void SetPresentationOnly(bool value)
        {
            presentationOnly = value;
            if (trigger != null)
            {
                trigger.enabled = !value && IsAvailable;
            }
        }

        public void ApplyNetworkAvailability(bool available)
        {
            IsAvailable = available;
            RespawnRemaining = available ? 0f : respawnDelay;
            if (visual != null)
            {
                visual.gameObject.SetActive(available);
            }

            if (trigger != null)
            {
                trigger.enabled = !presentationOnly && available;
            }
        }

        public bool TryCollect(Health collector)
        {
            if (!IsAvailable || collector == null || !collector.IsAlive || collector.IsProp)
            {
                return false;
            }

            if (Kind == PickupKind.Health)
            {
                if (collector.CurrentHealth >= collector.MaxHealth - 0.5f)
                {
                    return false;
                }

                collector.Heal(Amount);
            }
            else
            {
                WeaponController weapon = collector.GetComponent<WeaponController>();
                if (weapon == null || !weapon.NeedsAmmo)
                {
                    return false;
                }

                weapon.AddReserveAll(Mathf.RoundToInt(Amount));
            }

            IsAvailable = false;
            RespawnRemaining = respawnDelay;
            visual.gameObject.SetActive(false);
            trigger.enabled = false;
            Collected?.Invoke(this, collector);
            return true;
        }

        private void Update()
        {
            if (!IsAvailable)
            {
                if (!presentationOnly)
                {
                    RespawnRemaining = Mathf.Max(0f, RespawnRemaining - Time.deltaTime);
                    if (RespawnRemaining <= 0f)
                    {
                        Reset();
                    }
                }

                return;
            }

            visual.Rotate(0f, 65f * Time.deltaTime, 0f);
            visual.localPosition = new Vector3(0f, Mathf.Sin(Time.time * 2.2f + phase) * 0.10f, 0f);
        }

        private void OnTriggerEnter(Collider other)
        {
            TryCollect(other.GetComponentInParent<Health>());
        }

        private void CreateSymbol(Vector3 position, Vector3 scale, Material material)
        {
            GameObject symbol = GameObject.CreatePrimitive(PrimitiveType.Cube);
            symbol.name = "Pickup symbol";
            symbol.transform.SetParent(visual, false);
            symbol.transform.localPosition = position;
            symbol.transform.localScale = scale;
            symbol.GetComponent<MeshRenderer>().sharedMaterial = material;
            Collider collider = symbol.GetComponent<Collider>();
            if (collider != null)
            {
                collider.enabled = false;
                Destroy(collider);
            }
        }
    }
}
