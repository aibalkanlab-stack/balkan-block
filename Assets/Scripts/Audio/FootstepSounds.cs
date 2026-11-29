using BalkanBlock.Effects;

namespace BalkanBlock.Audio
{
    public static class FootstepSounds
    {
        public static SoundId For(ImpactMaterial material)
        {
            return material switch
            {
                ImpactMaterial.Metal => SoundId.FootstepMetal,
                ImpactMaterial.Wood => SoundId.FootstepWood,
                ImpactMaterial.Dirt or ImpactMaterial.Cloth => SoundId.FootstepDirt,
                _ => SoundId.FootstepStone
            };
        }
    }
}
