using UnityEngine;

namespace BalkanBlock.Effects
{
    public enum ImpactMaterial
    {
        Default,
        Stone,
        Brick,
        Metal,
        Wood,
        Dirt,
        Glass,
        Cloth,
        Flesh
    }

    [DisallowMultipleComponent]
    public sealed class ImpactSurface : MonoBehaviour
    {
        public ImpactMaterial Surface = ImpactMaterial.Default;
    }
}
