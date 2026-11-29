using BalkanBlock.World;
using NUnit.Framework;
using UnityEngine;

namespace BalkanBlock.Tests
{
    public sealed class MaterialPaletteTests
    {
        private readonly System.Collections.Generic.List<Material> materials =
            new System.Collections.Generic.List<Material>();

        [TearDown]
        public void Cleanup()
        {
            foreach (Material material in materials)
            {
                Object.DestroyImmediate(material);
            }

            materials.Clear();
        }

        [TestCase(VoxelMaterial.Asphalt, "Asphalt033")]
        [TestCase(VoxelMaterial.Stone, "Concrete034")]
        [TestCase(VoxelMaterial.Brick, "Bricks097")]
        [TestCase(VoxelMaterial.Plaster, "Plaster001")]
        [TestCase(VoxelMaterial.Roof, "RoofingTiles013A")]
        [TestCase(VoxelMaterial.Grass, "Grass004")]
        [TestCase(VoxelMaterial.Wood, "Wood098")]
        [TestCase(VoxelMaterial.Metal, "Metal064")]
        [TestCase(VoxelMaterial.FabricRed, "Fabric085")]
        [TestCase(VoxelMaterial.FabricTeal, "Fabric084")]
        public void SolidMaterialsUsePackedPbrTextures(VoxelMaterial key, string textureSet)
        {
            Material material = CreateMaterial(key);

            Assert.That(material.mainTexture, Is.Not.Null);
            Assert.That(material.mainTexture.name, Does.Contain(textureSet));
            Assert.That(material.GetTexture("_BumpMap"), Is.Not.Null, "Missing PBR normal map");
            Assert.That(material.IsKeywordEnabled("_NORMALMAP"), Is.True, "Normal map shader keyword is disabled");
            Assert.That(material.IsKeywordEnabled("_METALLICGLOSSMAP"), Is.True, "Metallic map shader keyword is disabled");
            Assert.That(material.GetFloat("_Glossiness"), Is.GreaterThan(0f));
        }

        [Test]
        public void RustMetalUsesMetallicResponseAndRoughnessVariation()
        {
            Material material = CreateMaterial(VoxelMaterial.Metal);

            Assert.That(material.GetFloat("_Metallic"), Is.GreaterThanOrEqualTo(0.5f));
            Assert.That(material.GetTexture("_MetallicGlossMap"), Is.Not.Null);
        }

        [Test]
        public void TransparentMaterialsKeepBlendedRendering()
        {
            Material water = CreateMaterial(VoxelMaterial.Water);
            Material glass = CreateMaterial(VoxelMaterial.Glass);

            Assert.That(water.renderQueue, Is.EqualTo(3000));
            Assert.That(glass.renderQueue, Is.EqualTo(3000));
            Assert.That(water.GetFloat("_Mode"), Is.EqualTo(3f));
            Assert.That(glass.GetFloat("_Mode"), Is.EqualTo(3f));
        }

        private Material CreateMaterial(VoxelMaterial key)
        {
            MaterialPalette palette = new MaterialPalette();
            Material material = palette.Get(key);
            materials.Add(material);
            return material;
        }
    }
}
