using BalkanBlock.Audio;
using BalkanBlock.Effects;
using NUnit.Framework;

namespace BalkanBlock.Tests
{
    public sealed class ImpactSoundTests
    {
        [Test]
        public void ImpactSoundMatchesTheSurfaceMaterial()
        {
            Assert.That(ImpactSounds.For(ImpactMaterial.Metal), Is.EqualTo(SoundId.ImpactMetal));
            Assert.That(ImpactSounds.For(ImpactMaterial.Stone), Is.EqualTo(SoundId.ImpactStone));
            Assert.That(ImpactSounds.For(ImpactMaterial.Brick), Is.EqualTo(SoundId.ImpactStone));
            Assert.That(ImpactSounds.For(ImpactMaterial.Wood), Is.EqualTo(SoundId.ImpactWood));
            Assert.That(ImpactSounds.For(ImpactMaterial.Glass), Is.EqualTo(SoundId.ImpactGlass));
            Assert.That(ImpactSounds.For(ImpactMaterial.Flesh), Is.EqualTo(SoundId.ImpactFlesh));
            Assert.That(ImpactSounds.For(ImpactMaterial.Cloth), Is.EqualTo(SoundId.ImpactFlesh));
            Assert.That(ImpactSounds.For(ImpactMaterial.Dirt), Is.EqualTo(SoundId.ImpactStone));
        }
    }
}
