using System;
using System.Collections.Generic;
using UnityEngine;

namespace BalkanBlock.World
{
    public enum VoxelMaterial
    {
        Asphalt,
        Stone,
        Brick,
        Plaster,
        Roof,
        Grass,
        Wood,
        Water,
        Metal,
        Glass,
        Gold,
        Leaf,
        FabricRed,
        FabricTeal
    }

    public readonly struct VoxelBox
    {
        public readonly Vector3 Center;
        public readonly Vector3 Size;
        public readonly VoxelMaterial Material;
        public readonly bool Destructible;
        public readonly float Health;

        public VoxelBox(Vector3 center, Vector3 size, VoxelMaterial material, bool destructible = false, float health = 75f)
        {
            Center = center;
            Size = size;
            Material = material;
            Destructible = destructible;
            Health = health;
        }
    }

    public readonly struct SpawnPoint
    {
        public readonly Vector3 Position;
        public readonly float Yaw;

        public SpawnPoint(Vector3 position, float yaw)
        {
            Position = position;
            Yaw = yaw;
        }
    }

    public static class ArenaLayout
    {
        public static ArenaData Build()
        {
            List<VoxelBox> boxes = new List<VoxelBox>();
            List<SpawnPoint> spawns = new List<SpawnPoint>();

            Box(boxes, 0f, -0.65f, 0f, 68f, 1.3f, 68f, VoxelMaterial.Asphalt);
            Box(boxes, 0f, -1.6f, 0f, 150f, 1f, 150f, VoxelMaterial.Grass);
            Box(boxes, -33f, 2.6f, 0f, 2f, 6f, 68f, VoxelMaterial.Stone);
            Box(boxes, 33f, 2.6f, 0f, 2f, 6f, 68f, VoxelMaterial.Stone);
            Box(boxes, 0f, 2.6f, -33f, 68f, 6f, 2f, VoxelMaterial.Stone);
            Box(boxes, 0f, 2.6f, 33f, 68f, 6f, 2f, VoxelMaterial.Stone);

            for (int i = -30; i <= 30; i += 5)
            {
                Box(boxes, i, 6.1f, -33f, 2f, 1.2f, 2.2f, VoxelMaterial.Stone);
                Box(boxes, i, 6.1f, 33f, 2f, 1.2f, 2.2f, VoxelMaterial.Stone);
                Box(boxes, -33f, 6.1f, i, 2.2f, 1.2f, 2f, VoxelMaterial.Stone);
                Box(boxes, 33f, 6.1f, i, 2.2f, 1.2f, 2f, VoxelMaterial.Stone);
            }

            BuildFountain(boxes);
            BuildBuilding(boxes, -21f, -21f, 12f, 10f, 8f, VoxelMaterial.Plaster, VoxelMaterial.Roof);
            BuildBuilding(boxes, 21f, -21f, 12f, 10f, 7f, VoxelMaterial.Brick, VoxelMaterial.Roof);
            BuildBuilding(boxes, -21f, 21f, 12f, 10f, 9f, VoxelMaterial.Brick, VoxelMaterial.Roof);
            BuildBuilding(boxes, 21f, 21f, 12f, 10f, 8f, VoxelMaterial.Plaster, VoxelMaterial.Roof);

            Box(boxes, 0f, 1.4f, -18f, 12f, 0.8f, 6f, VoxelMaterial.Stone);
            for (int i = 0; i < 5; i++)
            {
                Box(boxes, 0f, 0.15f + i * 0.16f, -11.5f - i * 1.15f, 5f, 0.3f + i * 0.32f, 1.2f, VoxelMaterial.Stone);
            }

            Box(boxes, -10f, 1.25f, -10f, 6f, 2.5f, 2.5f, VoxelMaterial.Metal, true, 120f);
            Box(boxes, 11f, 1.25f, 11f, 6f, 2.5f, 2.5f, VoxelMaterial.FabricTeal, true, 95f);
            Box(boxes, -11f, 1.25f, 11f, 6f, 2.5f, 2.5f, VoxelMaterial.FabricRed, true, 95f);
            Box(boxes, 11f, 1.25f, -11f, 6f, 2.5f, 2.5f, VoxelMaterial.Metal, true, 120f);

            BuildMarket(boxes, -13f, 0f, VoxelMaterial.FabricRed);
            BuildMarket(boxes, 13f, 0f, VoxelMaterial.FabricTeal);

            Vector3[] crates =
            {
                new Vector3(-5f, 0.8f, 7f), new Vector3(-5f, 2.4f, 7f), new Vector3(-6.6f, 0.8f, 7f),
                new Vector3(6f, 0.8f, -7f), new Vector3(6f, 2.4f, -7f), new Vector3(7.6f, 0.8f, -7f),
                new Vector3(-15f, 0.8f, -3f), new Vector3(15f, 0.8f, 3f), new Vector3(3f, 0.8f, 15f),
                new Vector3(-3f, 0.8f, -15f), new Vector3(18f, 0.8f, -5f), new Vector3(-18f, 0.8f, 5f)
            };
            foreach (Vector3 crate in crates)
            {
                Box(boxes, crate.x, crate.y, crate.z, 1.6f, 1.6f, 1.6f, VoxelMaterial.Wood, true, 55f);
            }

            for (int i = 0; i < 4; i++)
            {
                float x = i < 2 ? -29f : 29f;
                float z = i % 2 == 0 ? -20f : 20f;
                Box(boxes, x, 2.8f, z, 5f, 5.6f, 5f, VoxelMaterial.Stone);
                Box(boxes, x, 5.9f, z, 6f, 0.6f, 6f, VoxelMaterial.Roof);
            }

            BuildTree(boxes, -38f, -15f);
            BuildTree(boxes, -38f, 17f);
            BuildTree(boxes, 38f, -19f);
            BuildTree(boxes, 38f, 14f);

            AddSpawn(spawns, 0f, -28f, 0f);
            AddSpawn(spawns, 0f, 28f, 180f);
            AddSpawn(spawns, -28f, 0f, 90f);
            AddSpawn(spawns, 28f, 0f, -90f);
            AddSpawn(spawns, -27f, -27f, 90f);
            AddSpawn(spawns, 27f, -27f, -90f);
            AddSpawn(spawns, -27f, 27f, 90f);
            AddSpawn(spawns, 27f, 27f, -90f);
            AddSpawn(spawns, -15f, -27f, 20f);
            AddSpawn(spawns, 15f, 27f, -160f);
            AddSpawn(spawns, -27f, 15f, 110f);
            AddSpawn(spawns, 27f, -15f, -110f);

            return new ArenaData(boxes, spawns);
        }

        private static void BuildFountain(List<VoxelBox> boxes)
        {
            Box(boxes, 0f, 0.35f, 0f, 8f, 0.7f, 8f, VoxelMaterial.Stone);
            Box(boxes, 0f, 0.76f, 0f, 5.6f, 0.16f, 5.6f, VoxelMaterial.Water);
            Box(boxes, 0f, 1.6f, 0f, 1.2f, 1.8f, 1.2f, VoxelMaterial.Stone);
            Box(boxes, 0f, 2.7f, 0f, 2.6f, 0.4f, 2.6f, VoxelMaterial.Stone);
            Box(boxes, 0f, 3.4f, 0f, 0.7f, 1.2f, 0.7f, VoxelMaterial.Gold);
        }

        private static void BuildBuilding(List<VoxelBox> boxes, float x, float z, float width, float depth, float height, VoxelMaterial wall, VoxelMaterial roof)
        {
            Box(boxes, x, height * 0.5f, z, width, height, depth, wall);
            Box(boxes, x, height + 0.35f, z, width + 1.2f, 0.7f, depth + 1.2f, roof);
            float faceZ = z + Mathf.Sign(-z) * (depth * 0.5f + 0.04f);
            for (int floor = 0; floor < Mathf.FloorToInt(height / 2.4f); floor++)
            {
                for (int column = -1; column <= 1; column++)
                {
                    float windowX = x + column * 2.8f;
                    Box(boxes, windowX, 1.8f + floor * 2.4f, faceZ, 1.3f, 1.2f, 0.12f, VoxelMaterial.Glass);
                }
            }
        }

        private static void BuildMarket(List<VoxelBox> boxes, float x, float z, VoxelMaterial fabric)
        {
            Box(boxes, x, 1.25f, z, 5f, 0.25f, 2.6f, VoxelMaterial.Wood);
            Box(boxes, x - 2.3f, 1.3f, z, 0.18f, 2.6f, 0.18f, VoxelMaterial.Wood);
            Box(boxes, x + 2.3f, 1.3f, z, 0.18f, 2.6f, 0.18f, VoxelMaterial.Wood);
            for (int i = 0; i < 5; i++)
            {
                Box(boxes, x - 2f + i, 2.75f + Mathf.Abs(i - 2) * -0.06f, z, 1f, 0.12f, 3.2f, i % 2 == 0 ? fabric : VoxelMaterial.Plaster);
            }
        }

        private static void BuildTree(List<VoxelBox> boxes, float x, float z)
        {
            Box(boxes, x, 1.6f, z, 1f, 3.2f, 1f, VoxelMaterial.Wood);
            Box(boxes, x, 4.2f, z, 4.2f, 2.6f, 4.2f, VoxelMaterial.Leaf);
            Box(boxes, x + 0.6f, 5.7f, z - 0.4f, 2.4f, 1.6f, 2.4f, VoxelMaterial.Leaf);
        }

        private static void AddSpawn(List<SpawnPoint> spawns, float x, float z, float yaw)
        {
            spawns.Add(new SpawnPoint(new Vector3(x, 0.05f, z), yaw));
        }

        private static void Box(List<VoxelBox> boxes, float x, float y, float z, float width, float height, float depth, VoxelMaterial material, bool destructible = false, float health = 75f)
        {
            boxes.Add(new VoxelBox(new Vector3(x, y, z), new Vector3(width, height, depth), material, destructible, health));
        }
    }

    public sealed class ArenaData
    {
        public IReadOnlyList<VoxelBox> Boxes { get; }
        public IReadOnlyList<SpawnPoint> Spawns { get; }

        public ArenaData(IReadOnlyList<VoxelBox> boxes, IReadOnlyList<SpawnPoint> spawns)
        {
            Boxes = boxes;
            Spawns = spawns;
        }
    }
}
