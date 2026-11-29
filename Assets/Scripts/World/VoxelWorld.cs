using System;
using System.Collections.Generic;
using BalkanBlock.Combat;
using BalkanBlock.Effects;
using UnityEngine;

namespace BalkanBlock.World
{
    [DisallowMultipleComponent]
    public sealed class VoxelWorld : MonoBehaviour
    {
        public event Action<DestructibleProp, DamageInfo> PropDestroyed;
        public event Action<ArenaPickup, Health> PickupCollected;

        public ArenaData Data { get; private set; }
        public MaterialPalette Palette { get; private set; }
        public int DestroyedProps { get; private set; }
        public IReadOnlyList<ArenaPickup> Pickups => pickups;
        public IReadOnlyList<DestructibleProp> Props => props;

        private readonly List<DestructibleProp> props = new List<DestructibleProp>();
        private readonly List<ArenaPickup> pickups = new List<ArenaPickup>();
        private readonly Dictionary<Vector3, Mesh> boxMeshes = new Dictionary<Vector3, Mesh>();
        private System.Random random = new System.Random(90210);
        private Transform root;
        private EffectsSystem effects;
        private Mesh cubeTemplate;

        public void Initialize(EffectsSystem effects)
        {
            this.effects = effects;
            if (root == null)
            {
                GameObject worldObject = new GameObject("Arena");
                worldObject.transform.SetParent(transform, false);
                root = worldObject.transform;
            }

            Clear();
            Data = ArenaLayout.Build();
            Palette = new MaterialPalette();
            random = new System.Random(90210);

            foreach (VoxelBox box in Data.Boxes)
            {
                GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.name = box.Destructible ? "Razgodnjiv blok" : "Arena blok";
                cube.transform.SetParent(root, false);
                cube.transform.position = box.Center;
                cube.transform.localScale = box.Size;
                MeshFilter filter = cube.GetComponent<MeshFilter>();
                if (cubeTemplate == null)
                {
                    cubeTemplate = filter.sharedMesh;
                }

                filter.sharedMesh = GetBoxMesh(box.Size);
                MeshRenderer renderer = cube.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = Palette.Get(box.Material);
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                renderer.receiveShadows = true;
                ImpactSurface surface = cube.AddComponent<ImpactSurface>();
                surface.Surface = MapImpactMaterial(box.Material);
                cube.isStatic = !box.Destructible;

                if (box.Destructible)
                {
                    Health health = cube.AddComponent<Health>();
                    health.Configure(box.Health, true);
                    DestructibleProp prop = cube.AddComponent<DestructibleProp>();
                    prop.Initialize(effects, Palette.Get(box.Material));
                    prop.Destroyed += HandlePropDestroyed;
                    props.Add(prop);
                }
            }

            BuildPickups();
        }

        private static ImpactMaterial MapImpactMaterial(VoxelMaterial material)
        {
            return material switch
            {
                VoxelMaterial.Brick or VoxelMaterial.Roof => ImpactMaterial.Brick,
                VoxelMaterial.Wood => ImpactMaterial.Wood,
                VoxelMaterial.Grass or VoxelMaterial.Leaf => ImpactMaterial.Dirt,
                VoxelMaterial.Metal or VoxelMaterial.Gold => ImpactMaterial.Metal,
                VoxelMaterial.Glass => ImpactMaterial.Glass,
                VoxelMaterial.FabricRed or VoxelMaterial.FabricTeal => ImpactMaterial.Cloth,
                _ => ImpactMaterial.Stone
            };
        }

        private Mesh GetBoxMesh(Vector3 size)
        {
            if (boxMeshes.TryGetValue(size, out Mesh cached))
            {
                return cached;
            }

            Mesh mesh = new Mesh
            {
                name = $"BB_Box_{size.x:0.##}_{size.y:0.##}_{size.z:0.##}",
                hideFlags = HideFlags.HideAndDontSave
            };
            mesh.vertices = cubeTemplate.vertices;
            mesh.normals = cubeTemplate.normals;
            mesh.triangles = cubeTemplate.triangles;
            Vector2[] uvs = cubeTemplate.uv;
            for (int i = 0; i < uvs.Length; i++)
            {
                Vector3 normal = mesh.normals[i];
                float horizontal = Mathf.Abs(normal.x) > 0.5f ? size.z : size.x;
                float vertical = Mathf.Abs(normal.y) > 0.5f ? size.z : size.y;
                uvs[i] = new Vector2(uvs[i].x * horizontal / 2f, uvs[i].y * vertical / 2f);
            }

            mesh.uv = uvs;
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            boxMeshes[size] = mesh;
            return mesh;
        }

        private void BuildPickups()
        {
            AddPickup(PickupKind.Health, new Vector3(-7f, 0.8f, -19f), 45f);
            AddPickup(PickupKind.Ammo, new Vector3(7f, 0.8f, -19f), 60f);
            AddPickup(PickupKind.Health, new Vector3(-19f, 0.8f, 7f), 45f);
            AddPickup(PickupKind.Ammo, new Vector3(19f, 0.8f, -7f), 60f);
            AddPickup(PickupKind.Health, new Vector3(7f, 0.8f, 19f), 45f);
            AddPickup(PickupKind.Ammo, new Vector3(-7f, 0.8f, 19f), 60f);
        }

        private void AddPickup(PickupKind kind, Vector3 position, float amount)
        {
            GameObject pickupObject = new GameObject(kind == PickupKind.Health ? "Zdravlje pickup" : "Municija pickup");
            pickupObject.transform.SetParent(root, false);
            pickupObject.transform.position = position;
            ArenaPickup pickup = pickupObject.AddComponent<ArenaPickup>();
            pickup.Initialize(kind, Palette, amount, 14f);
            pickup.Collected += HandlePickupCollected;
            pickups.Add(pickup);
        }

        public SpawnPoint GetSpawn(Vector3[] enemyPositions)
        {
            if (Data == null || Data.Spawns.Count == 0)
            {
                return new SpawnPoint(Vector3.zero, 0f);
            }

            SpawnPoint best = Data.Spawns[0];
            float bestDistance = -1f;
            foreach (SpawnPoint candidate in Data.Spawns)
            {
                float nearest = float.MaxValue;
                foreach (Vector3 enemy in enemyPositions)
                {
                    nearest = Mathf.Min(nearest, Vector3.Distance(candidate.Position, enemy));
                }

                if (nearest > bestDistance)
                {
                    bestDistance = nearest;
                    best = candidate;
                }
            }

            if (bestDistance < 4f && enemyPositions.Length > 0)
            {
                best = Data.Spawns[random.Next(Data.Spawns.Count)];
            }

            return best;
        }

        public bool Contains(Vector3 position)
        {
            return Mathf.Abs(position.x) <= 32.5f && Mathf.Abs(position.z) <= 32.5f && position.y >= -4f && position.y <= 24f;
        }

        public byte[] CreateDestroyedMask()
        {
            byte[] mask = new byte[(props.Count + 7) / 8];
            for (int i = 0; i < props.Count; i++)
            {
                if (props[i] != null && !props[i].gameObject.activeSelf)
                {
                    mask[i / 8] |= (byte)(1 << (i % 8));
                }
            }

            return mask;
        }

        public byte CreatePickupMask()
        {
            byte mask = 0;
            for (int i = 0; i < pickups.Count && i < 8; i++)
            {
                if (pickups[i] != null && pickups[i].IsAvailable)
                {
                    mask |= (byte)(1 << i);
                }
            }

            return mask;
        }

        public void ApplyNetworkState(byte[] destroyedMask, byte pickupMask)
        {
            for (int i = 0; i < props.Count; i++)
            {
                if (props[i] == null)
                {
                    continue;
                }

                bool destroyed = destroyedMask != null && i / 8 < destroyedMask.Length
                    && (destroyedMask[i / 8] & (1 << (i % 8))) != 0;
                if (destroyed && props[i].gameObject.activeSelf)
                {
                    effects?.SpawnBurst(props[i].transform.position, null, 10, 2.2f);
                }

                props[i].gameObject.SetActive(!destroyed);
            }

            for (int i = 0; i < pickups.Count && i < 8; i++)
            {
                pickups[i]?.ApplyNetworkAvailability((pickupMask & (1 << i)) != 0);
            }
        }

        public void SetPresentationOnly(bool value)
        {
            foreach (ArenaPickup pickup in pickups)
            {
                pickup?.SetPresentationOnly(value);
            }
        }

        public void ResetForMatch()
        {
            if (Data == null)
            {
                Initialize(effects);
                return;
            }

            foreach (DestructibleProp prop in props)
            {
                prop?.ResetState();
            }

            foreach (ArenaPickup pickup in pickups)
            {
                pickup?.Reset();
            }

            DestroyedProps = 0;
        }

        public void Clear()
        {
            foreach (DestructibleProp prop in props)
            {
                if (prop != null)
                {
                    prop.Destroyed -= HandlePropDestroyed;
                }
            }

            foreach (ArenaPickup pickup in pickups)
            {
                if (pickup != null)
                {
                    pickup.Collected -= HandlePickupCollected;
                }
            }

            props.Clear();
            pickups.Clear();
            if (root == null)
            {
                return;
            }

            for (int i = root.childCount - 1; i >= 0; i--)
            {
                GameObject child = root.GetChild(i).gameObject;
                if (Application.isPlaying)
                {
                    Destroy(child);
                }
                else
                {
                    DestroyImmediate(child);
                }
            }

            DestroyedProps = 0;
        }

        private void HandlePickupCollected(ArenaPickup pickup, Health collector)
        {
            PickupCollected?.Invoke(pickup, collector);
        }

        private void HandlePropDestroyed(DestructibleProp prop, DamageInfo damage)
        {
            DestroyedProps++;
            PropDestroyed?.Invoke(prop, damage);
        }
    }
}
