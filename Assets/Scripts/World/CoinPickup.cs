using System;
using UnityEngine;
using VoxelMaterial = BalkanBlock.World.VoxelMaterial;

namespace BalkanBlock.World
{
    [DisallowMultipleComponent]
    public sealed class CoinPickup : MonoBehaviour
    {
        public event Action<CoinPickup> Collected;
        public event Action<CoinPickup> Expired;

        private Transform target;
        private Material material;
        private float life;
        private float baseY;
        private bool collected;

        public int Value { get; private set; }

        public void Initialize(Transform player, Material coinMaterial, int value, float lifetime)
        {
            target = player;
            material = coinMaterial;
            Value = Mathf.Max(1, value);
            life = lifetime;
            baseY = transform.position.y;
            GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        private void Update()
        {
            if (collected)
            {
                return;
            }

            life -= Time.deltaTime;
            transform.Rotate(0f, 150f * Time.deltaTime, 0f);
            transform.position = new Vector3(transform.position.x, baseY + Mathf.Sin(Time.time * 4f + Value) * 0.12f, transform.position.z);
            if (life < 3f)
            {
                transform.localScale = Vector3.one * Mathf.Max(0.1f, Mathf.Abs(Mathf.Sin(Time.time * 10f)));
            }

            if (life <= 0f)
            {
                collected = true;
                Expired?.Invoke(this);
                Destroy(gameObject);
                return;
            }

            if (target != null && Vector3.Distance(transform.position, target.position) < 1.15f)
            {
                collected = true;
                Collected?.Invoke(this);
                Destroy(gameObject);
            }
        }
    }
}
