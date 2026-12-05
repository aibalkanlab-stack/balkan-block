using BalkanBlock.Effects;

namespace BalkanBlock.Audio
{
    public static class ImpactSounds
    {
        public static SoundId For(ImpactMaterial material)
        {
            return material switch
            {
                ImpactMaterial.Metal => SoundId.ImpactMetal,
                ImpactMaterial.Wood => SoundId.ImpactWood,
                ImpactMaterial.Glass => SoundId.ImpactGlass,
                ImpactMaterial.Flesh or ImpactMaterial.Cloth => SoundId.ImpactFlesh,
                ImpactMaterial.Stone or ImpactMaterial.Brick or ImpactMaterial.Dirt or ImpactMaterial.Default => SoundId.ImpactStone,
                _ => SoundId.ImpactStone,
            };
        }
    }
}
