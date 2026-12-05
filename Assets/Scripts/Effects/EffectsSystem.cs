using System.Collections.Generic;
using BalkanBlock.Core;
using BalkanBlock.World;
using UnityEngine;

namespace BalkanBlock.Effects
{
    public sealed class EffectsSystem : MonoBehaviour
    {
        private sealed class Particle
        {
            public GameObject View;
            public Vector3 Velocity;
            public float Life;
            public float MaxLife;
            public float Gravity;
            public Vector3 Spin;
            public Vector3 BaseScale;
        }

        private sealed class Decal
        {
            public GameObject View;
            public float Life;
            public float MaxLife;
            public Vector3 BaseScale;
        }

        private sealed class Debris
        {
            public GameObject View;
            public Rigidbody Body;
            public float Life;
            public float MaxLife;
            public Vector3 BaseScale;
        }

        private readonly List<Particle> active = new List<Particle>();
        private readonly Queue<Particle> pool = new Queue<Particle>();
        private readonly List<Decal> activeDecals = new List<Decal>();
        private readonly Queue<Decal> decalPool = new Queue<Decal>();
        private readonly List<Debris> activeDebris = new List<Debris>();
        private readonly Queue<Debris> debrisPool = new Queue<Debris>();
        private MaterialPalette palette;
        private Material muzzleMaterial;
        private Material tracerMaterial;
        private Material smokeMaterial;
        private Material brassMaterial;
        private Material sparkMaterial;
        private Material dustMaterial;
        private Material woodMaterial;
        private Material glassMaterial;
        private Material fleshMaterial;
        private Material clothMaterial;
        private Material decalMaterial;
        private Mesh decalMesh;
        private Transform root;
        private SettingsModel settings = new SettingsModel();
        private int particleLimit = 96;
        private int debrisLimit = 40;
        private const int DecalLimit = 64;

        public int ActiveParticleCount => active.Count;
        public int PooledParticleCount => pool.Count;
        public int ActiveDecalCount => activeDecals.Count;
        public int ActiveDebrisCount => activeDebris.Count;

        public void Initialize(MaterialPalette materialPalette, SettingsModel model)
        {
            bool paletteChanged = palette != materialPalette;
            palette = materialPalette;
            settings = model ?? new SettingsModel();
            Clear();
            if (root == null)
            {
                root = new GameObject("FX").transform;
                root.SetParent(transform, false);
            }

            root.gameObject.SetActive(true);
            root.SetParent(transform, false);
            if (paletteChanged || muzzleMaterial == null)
            {
                muzzleMaterial = CreateEffectMaterial(new Color(1f, 0.62f, 0.08f), true);
                tracerMaterial = CreateEffectMaterial(new Color(1f, 0.88f, 0.35f), true);
                smokeMaterial = CreateEffectMaterial(new Color(0.16f, 0.18f, 0.20f), false);
                brassMaterial = CreateEffectMaterial(new Color(0.72f, 0.46f, 0.12f), false);
                brassMaterial.SetFloat("_Metallic", 0.72f);
                brassMaterial.SetFloat("_Glossiness", 0.55f);
                sparkMaterial = CreateEffectMaterial(new Color(1f, 0.72f, 0.24f), true);
                dustMaterial = CreateEffectMaterial(new Color(0.48f, 0.43f, 0.34f), false);
                woodMaterial = CreateEffectMaterial(new Color(0.34f, 0.19f, 0.08f), false);
                glassMaterial = CreateEffectMaterial(new Color(0.62f, 0.88f, 1f), true);
                fleshMaterial = CreateEffectMaterial(new Color(0.34f, 0.025f, 0.018f), false);
                clothMaterial = CreateEffectMaterial(new Color(0.10f, 0.13f, 0.14f), false);
                decalMaterial = CreateDecalMaterial();
            }

            ApplySettings(settings);
        }

        public void ApplySettings(SettingsModel model)
        {
            settings = model ?? new SettingsModel();
            if (Application.platform == RuntimePlatform.WebGLPlayer)
            {
                particleLimit = settings.QualityLevel == 0 ? 40 : settings.QualityLevel == 1 ? 64 : 80;
            }
            else
            {
                particleLimit = settings.QualityLevel == 0 ? 56 : settings.QualityLevel == 1 ? 96 : 144;
            }

            if (settings.ReduceMotion)
            {
                particleLimit = Mathf.RoundToInt(particleLimit * 0.7f);
            }

            debrisLimit = Application.platform == RuntimePlatform.WebGLPlayer
                ? settings.QualityLevel == 0 ? 16 : 24
                : settings.QualityLevel == 0 ? 24 : 40;
            if (settings.ReduceMotion)
            {
                debrisLimit = Mathf.RoundToInt(debrisLimit * 0.7f);
            }

            int prewarm = Mathf.Min(36, particleLimit / 2);
            while (pool.Count < prewarm)
            {
                pool.Enqueue(CreateParticle());
            }

            int decalPrewarm = Mathf.Min(12, DecalLimit);
            while (decalPool.Count < decalPrewarm)
            {
                decalPool.Enqueue(CreateDecal());
            }

            int debrisPrewarm = Mathf.Min(16, debrisLimit);
            while (debrisPool.Count < debrisPrewarm)
            {
                debrisPool.Enqueue(CreateDebris());
            }
        }

        public void SpawnImpact(Vector3 point, Vector3 normal)
        {
            SpawnImpact(point, normal, ImpactMaterial.Default);
        }

        public void SpawnImpact(Vector3 point, Vector3 normal, ImpactMaterial material)
        {
            if (normal.sqrMagnitude < 0.0001f)
            {
                normal = Vector3.up;
            }
            else
            {
                normal.Normalize();
            }

            switch (material)
            {
                case ImpactMaterial.Metal:
                    SpawnSparks(point, normal);
                    SpawnCube(point + normal * 0.03f, smokeMaterial, Vector3.one * 0.07f,
                        normal * 0.3f + Vector3.up * 0.45f, 0.34f, -0.4f);
                    break;
                case ImpactMaterial.Glass:
                    SpawnFragments(point, normal, glassMaterial, 9, 0.10f);
                    break;
                case ImpactMaterial.Wood:
                    SpawnFragments(point, normal, woodMaterial, 6, 0.08f);
                    SpawnCube(point + normal * 0.03f, dustMaterial, Vector3.one * 0.06f,
                        normal * 0.3f, 0.28f, -0.3f);
                    break;
                case ImpactMaterial.Dirt:
                    SpawnFragments(point, normal, dustMaterial, 7, 0.07f);
                    break;
                case ImpactMaterial.Flesh:
                    SpawnFragments(point, normal, fleshMaterial, 5, 0.035f);
                    break;
                case ImpactMaterial.Cloth:
                    SpawnFragments(point, normal, clothMaterial, 4, 0.045f);
                    break;
                default:
                    SpawnFragments(point, normal, dustMaterial, 7, 0.065f);
                    if (!settings.ReduceMotion)
                    {
                        SpawnCube(point + normal * 0.04f, smokeMaterial, Vector3.one * Random.Range(0.08f, 0.14f),
                            normal * 0.4f + Vector3.up * 0.55f, Random.Range(0.30f, 0.48f), -0.5f);
                    }
                    break;
            }

            if (material != ImpactMaterial.Flesh && material != ImpactMaterial.Cloth && material != ImpactMaterial.Default)
            {
                SpawnDecal(point, normal, material);
            }
        }

        private void SpawnSparks(Vector3 point, Vector3 normal)
        {
            Vector3 tangent = Vector3.Cross(normal, Mathf.Abs(normal.y) > 0.9f ? Vector3.forward : Vector3.up).normalized;
            int count = EffectCount(6);
            for (int i = 0; i < count; i++)
            {
                Vector3 velocity = normal * Random.Range(2.4f, 6.5f)
                    + tangent * Random.Range(-3.8f, 3.8f)
                    + Vector3.up * Random.Range(0.4f, 2.4f);
                SpawnCube(point, sparkMaterial, new Vector3(0.018f, 0.018f, Random.Range(0.07f, 0.16f)),
                    velocity, Random.Range(0.18f, 0.42f), 8f, Quaternion.LookRotation(velocity));
            }
        }

        private void SpawnFragments(Vector3 point, Vector3 normal, Material material, int count, float size)
        {
            int scaledCount = EffectCount(count);
            for (int i = 0; i < scaledCount; i++)
            {
                Vector3 velocity = normal * Random.Range(1.2f, 4.4f) + Random.insideUnitSphere * 1.8f;
                Vector3 scale = new Vector3(size * Random.Range(0.6f, 1.4f), size * Random.Range(0.35f, 0.8f), size * Random.Range(1.2f, 2.8f));
                SpawnCube(point, material, scale, velocity, Random.Range(0.28f, 0.72f), 10f);
            }
        }

        public void SpawnMuzzle(Vector3 position, Vector3 direction)
        {
            Quaternion rotation = Quaternion.LookRotation(direction);
            SpawnCube(position + direction * 0.2f, muzzleMaterial, new Vector3(0.12f, 0.12f, 0.34f),
                direction * 0.8f, 0.055f, 0f, rotation);
            if (settings.ReduceMotion)
            {
                return;
            }

            SpawnCube(position + direction * 0.16f, tracerMaterial, new Vector3(0.28f, 0.025f, 0.18f),
                direction * 0.4f, 0.038f, 0f, rotation * Quaternion.AngleAxis(38f, Vector3.forward));
            SpawnCube(position + direction * 0.16f, tracerMaterial, new Vector3(0.28f, 0.025f, 0.18f),
                direction * 0.4f, 0.038f, 0f, rotation * Quaternion.AngleAxis(-38f, Vector3.forward));
        }

        public void SpawnTracer(Vector3 from, Vector3 to)
        {
            Vector3 direction = to - from;
            float length = direction.magnitude;
            if (length < 0.05f)
            {
                return;
            }

            GameObject view = Rent();
            view.transform.position = (from + to) * 0.5f;
            view.transform.rotation = Quaternion.LookRotation(direction.normalized);
            view.transform.localScale = new Vector3(0.016f, 0.016f, length);
            Particle particle = active[active.Count - 1];
            particle.BaseScale = view.transform.localScale;
            particle.Velocity = Vector3.zero;
            particle.Gravity = 0f;
            particle.Life = 0.06f;
            particle.MaxLife = 0.06f;
            particle.Spin = Vector3.zero;
            view.GetComponent<MeshRenderer>().sharedMaterial = tracerMaterial;
        }

        private void SpawnDecal(Vector3 point, Vector3 normal, ImpactMaterial material)
        {
            Decal decal;
            if (decalPool.Count > 0)
            {
                decal = decalPool.Dequeue();
            }
            else if (activeDecals.Count >= DecalLimit)
            {
                decal = activeDecals[0];
                decal.View.SetActive(false);
                activeDecals.RemoveAt(0);
                decalPool.Enqueue(decal);
                decal = decalPool.Dequeue();
            }
            else
            {
                decal = CreateDecal();
            }

            float size = material switch
            {
                ImpactMaterial.Glass => Random.Range(0.06f, 0.11f),
                ImpactMaterial.Metal => Random.Range(0.09f, 0.15f),
                ImpactMaterial.Wood => Random.Range(0.11f, 0.18f),
                _ => Random.Range(0.14f, 0.24f)
            };
            decal.View.transform.position = point + normal * 0.008f;
            decal.View.transform.rotation = Quaternion.LookRotation(normal);
            decal.View.transform.Rotate(0f, 0f, Random.Range(0f, 360f));
            decal.View.transform.localScale = new Vector3(size, size, 1f);
            decal.BaseScale = decal.View.transform.localScale;
            decal.Life = 14f;
            decal.MaxLife = 14f;
            decal.View.SetActive(true);
            activeDecals.Add(decal);
        }

        public void SpawnShell(Vector3 position, Vector3 right)
        {
            if (settings.ReduceMotion)
            {
                return;
            }

            Vector3 velocity = right * Random.Range(1.8f, 3.1f) + Vector3.up * Random.Range(1.1f, 2.2f);
            SpawnCube(position, brassMaterial, new Vector3(0.026f, 0.026f, 0.075f), velocity, Random.Range(0.85f, 1.2f), 10f);
        }

        public void SpawnBurst(Vector3 position, Material material, int count, float force)
        {
            int scaledCount = EffectCount(count);
            for (int i = 0; i < scaledCount; i++)
            {
                Vector3 velocity = Random.insideUnitSphere.normalized * Random.Range(force * 0.45f, force);
                velocity.y = Mathf.Abs(velocity.y) + 1.2f;
                SpawnCube(position, material ?? palette?.Get(VoxelMaterial.Stone), Vector3.one * Random.Range(0.12f, 0.34f), velocity, Random.Range(0.65f, 1.25f), 13f);
            }
        }

        public void SpawnDebris(Vector3 position, Material material, int count, float force, float size)
        {
            int scaledCount = Mathf.Min(EffectCount(count), debrisLimit);
            for (int i = 0; i < scaledCount; i++)
            {
                Debris debris = RentDebris();
                float pieceSize = size * Random.Range(0.55f, 1.35f);
                debris.View.transform.position = position + Random.insideUnitSphere * Mathf.Min(0.35f, size);
                debris.View.transform.rotation = Random.rotation;
                debris.View.transform.localScale = new Vector3(
                    pieceSize * Random.Range(0.65f, 1.35f),
                    pieceSize * Random.Range(0.45f, 1.1f),
                    pieceSize * Random.Range(0.65f, 1.5f));
                debris.BaseScale = debris.View.transform.localScale;
                debris.View.GetComponent<MeshRenderer>().sharedMaterial = material;
                debris.Body.linearVelocity = Random.insideUnitSphere.normalized * Random.Range(force * 0.45f, force) + Vector3.up * Random.Range(0.8f, 2.8f);
                debris.Body.angularVelocity = Random.insideUnitSphere * Random.Range(3f, 10f);
                debris.Life = Random.Range(2.6f, 4.2f);
                debris.MaxLife = debris.Life;
                debris.View.SetActive(true);
                activeDebris.Add(debris);
            }
        }

        public void SpawnExplosion(Vector3 position)
        {
            SpawnCube(position, muzzleMaterial, Vector3.one * 1.4f, Vector3.zero, 0.1f, 0f);
            SpawnBurst(position, muzzleMaterial, 26, 8.5f);
            SpawnBurst(position, smokeMaterial, 14, 3.2f);
        }

        public void Clear()
        {
            foreach (Particle particle in active)
            {
                particle.View.SetActive(false);
                pool.Enqueue(particle);
            }

            active.Clear();
            foreach (Decal decal in activeDecals)
            {
                decal.View.SetActive(false);
                decalPool.Enqueue(decal);
            }

            activeDecals.Clear();
            foreach (Debris debris in activeDebris)
            {
                RecycleDebris(debris);
                debrisPool.Enqueue(debris);
            }

            activeDebris.Clear();
        }

        private void Update()
        {
            for (int i = active.Count - 1; i >= 0; i--)
            {
                Particle particle = active[i];
                particle.Life -= Time.deltaTime;
                if (particle.Life <= 0f)
                {
                    particle.View.SetActive(false);
                    pool.Enqueue(particle);
                    active.RemoveAt(i);
                    continue;
                }

                particle.Velocity.y -= particle.Gravity * Time.deltaTime;
                particle.View.transform.position += particle.Velocity * Time.deltaTime;
                particle.View.transform.Rotate(particle.Spin * Time.deltaTime);
                float scale = Mathf.Clamp01(particle.Life / Mathf.Min(0.2f, particle.MaxLife));
                particle.View.transform.localScale = particle.BaseScale * Mathf.Lerp(0.25f, 1f, scale);
            }

            for (int i = activeDecals.Count - 1; i >= 0; i--)
            {
                Decal decal = activeDecals[i];
                decal.Life -= Time.deltaTime;
                if (decal.Life <= 0f)
                {
                    decal.View.SetActive(false);
                    decalPool.Enqueue(decal);
                    activeDecals.RemoveAt(i);
                    continue;
                }

                float fade = Mathf.Clamp01(decal.Life / 0.5f);
                decal.View.transform.localScale = decal.BaseScale * fade;
            }

            for (int i = activeDebris.Count - 1; i >= 0; i--)
            {
                Debris debris = activeDebris[i];
                debris.Life -= Time.deltaTime;
                if (debris.Life <= 0f || debris.View.transform.position.y < -20f)
                {
                    RecycleDebris(debris);
                    activeDebris.RemoveAt(i);
                    continue;
                }

                float shrink = Mathf.Clamp01(debris.Life / 0.35f);
                debris.View.transform.localScale = debris.BaseScale * shrink;
            }
        }

        private int EffectCount(int count)
        {
            float scale = settings.QualityLevel == 0 ? 0.55f : settings.QualityLevel == 1 ? 0.8f : 1f;
            if (Application.platform == RuntimePlatform.WebGLPlayer)
            {
                scale = Mathf.Min(scale, 0.7f);
            }

            return Mathf.Max(1, Mathf.RoundToInt(count * scale));
        }

        private void SpawnCube(Vector3 position, Material material, Vector3 scale, Vector3 velocity, float life, float gravity, Quaternion? rotation = null)
        {
            GameObject view = Rent();
            view.transform.position = position;
            view.transform.rotation = rotation ?? Random.rotation;
            view.transform.localScale = scale;
            view.GetComponent<MeshRenderer>().sharedMaterial = material;

            Particle particle = active[active.Count - 1];
            particle.Velocity = velocity;
            particle.Life = life;
            particle.MaxLife = life;
            particle.Gravity = gravity;
            particle.BaseScale = scale;
            particle.Spin = new Vector3(Random.Range(-540f, 540f), Random.Range(-540f, 540f), Random.Range(-540f, 540f));
        }

        private GameObject Rent()
        {
            Particle particle;
            if (pool.Count > 0)
            {
                particle = pool.Dequeue();
            }
            else if (active.Count >= particleLimit)
            {
                particle = active[0];
                particle.View.SetActive(false);
                active.RemoveAt(0);
                pool.Enqueue(particle);
                particle = pool.Dequeue();
            }
            else
            {
                particle = CreateParticle();
            }

            particle.View.SetActive(true);
            active.Add(particle);
            return particle.View;
        }

        private Debris RentDebris()
        {
            Debris debris;
            if (debrisPool.Count > 0)
            {
                debris = debrisPool.Dequeue();
            }
            else if (activeDebris.Count >= debrisLimit)
            {
                debris = activeDebris[0];
                RecycleDebris(debris);
                activeDebris.RemoveAt(0);
                debrisPool.Enqueue(debris);
                debris = debrisPool.Dequeue();
            }
            else
            {
                debris = CreateDebris();
            }

            return debris;
        }

        private static void RecycleDebris(Debris debris)
        {
            debris.View.SetActive(false);
            debris.Body.linearVelocity = Vector3.zero;
            debris.Body.angularVelocity = Vector3.zero;
        }

        private Debris CreateDebris()
        {
            GameObject view = GameObject.CreatePrimitive(PrimitiveType.Cube);
            view.name = "Physics debris";
            view.transform.SetParent(root, false);
            Rigidbody body = view.AddComponent<Rigidbody>();
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.useGravity = true;
            body.collisionDetectionMode = CollisionDetectionMode.Discrete;
            MeshRenderer renderer = view.GetComponent<MeshRenderer>();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = true;
            view.SetActive(false);
            return new Debris { View = view, Body = body };
        }

        private Particle CreateParticle()
        {
            GameObject view = GameObject.CreatePrimitive(PrimitiveType.Cube);
            view.name = "FX cube";
            Collider collider = view.GetComponent<Collider>();
            if (collider != null)
            {
                collider.enabled = false;
                Destroy(collider);
            }

            view.transform.SetParent(root, false);
            MeshRenderer renderer = view.GetComponent<MeshRenderer>();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            view.SetActive(false);
            return new Particle { View = view };
        }

        private Decal CreateDecal()
        {
            if (decalMesh == null)
            {
                decalMesh = new Mesh
                {
                    name = "BB Impact Decal Quad",
                    hideFlags = HideFlags.HideAndDontSave,
                    vertices = new[]
                    {
                        new Vector3(-0.5f, -0.5f, 0f),
                        new Vector3(0.5f, -0.5f, 0f),
                        new Vector3(0.5f, 0.5f, 0f),
                        new Vector3(-0.5f, 0.5f, 0f)
                    },
                    triangles = new[] { 0, 1, 2, 0, 2, 3 },
                    normals = new[] { Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward },
                    uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) }
                };
                decalMesh.RecalculateBounds();
            }

            GameObject view = new GameObject("Impact decal", typeof(MeshFilter), typeof(MeshRenderer));
            view.transform.SetParent(root, false);
            view.GetComponent<MeshFilter>().sharedMesh = decalMesh;
            MeshRenderer renderer = view.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = decalMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            view.SetActive(false);
            return new Decal { View = view };
        }

        private static Material CreateDecalMaterial()
        {
            Shader shader = Shader.Find("Standard");
            if (shader == null)
            {
                shader = Resources.Load<Material>("BalkanBlockDefaultLit")?.shader;
            }

            Material material = new Material(shader)
            {
                name = "BB Impact Decal",
                hideFlags = HideFlags.HideAndDontSave
            };
            material.color = new Color(0.035f, 0.03f, 0.025f, 0.62f);
            material.SetFloat("_Glossiness", 0.02f);
            material.SetFloat("_Mode", 3f);
            material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            material.SetInt("_ZWrite", 0);
            material.SetInt("_Cull", 0);
            material.renderQueue = 3000;
            material.EnableKeyword("_ALPHABLEND_ON");
            return material;
        }

        private static Material CreateEffectMaterial(Color color, bool emissive)
        {
            Shader shader = Shader.Find("Standard");
            if (shader == null)
            {
                shader = Resources.Load<Material>("BalkanBlockDefaultLit")?.shader;
            }

            Material material = new Material(shader)
            {
                name = "BB Effect",
                hideFlags = HideFlags.HideAndDontSave
            };
            material.color = color;
            material.enableInstancing = true;
            if (emissive)
            {
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", color * 2.2f);
            }

            material.SetFloat("_Glossiness", 0.1f);
            return material;
        }

        private void OnDestroy()
        {
            if (muzzleMaterial != null)
            {
                Destroy(muzzleMaterial);
            }

            if (tracerMaterial != null)
            {
                Destroy(tracerMaterial);
            }

            if (smokeMaterial != null)
            {
                Destroy(smokeMaterial);
            }

            if (brassMaterial != null)
            {
                Destroy(brassMaterial);
            }

            if (sparkMaterial != null)
            {
                Destroy(sparkMaterial);
            }

            if (dustMaterial != null)
            {
                Destroy(dustMaterial);
            }

            if (woodMaterial != null)
            {
                Destroy(woodMaterial);
            }

            if (glassMaterial != null)
            {
                Destroy(glassMaterial);
            }

            if (fleshMaterial != null)
            {
                Destroy(fleshMaterial);
            }

            if (clothMaterial != null)
            {
                Destroy(clothMaterial);
            }

            if (decalMaterial != null)
            {
                Destroy(decalMaterial);
            }

            if (decalMesh != null)
            {
                Destroy(decalMesh);
            }
        }
    }
}
