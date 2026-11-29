using System.Collections;
using System.Linq;
using BalkanBlock.AI;
using BalkanBlock.Core;
using BalkanBlock.Effects;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace BalkanBlock.Tests
{
    public sealed class ImpactFeedbackTests
    {
        [UnityTest]
        public IEnumerator ArenaBlocksExposeTheirImpactMaterial()
        {
            GameObject bootstrapObject = new GameObject("Impact surface test");
            try
            {
                GameBootstrap game = bootstrapObject.AddComponent<GameBootstrap>();
                yield return null;
                yield return null;

                ImpactSurface[] surfaces = game.Arena.GetComponentsInChildren<ImpactSurface>(true);
                Assert.That(surfaces.Length, Is.GreaterThan(100));
                AssertSurface(surfaces, "BB_Brick", ImpactMaterial.Brick);
                AssertSurface(surfaces, "BB_Wood", ImpactMaterial.Wood);
                AssertSurface(surfaces, "BB_Metal", ImpactMaterial.Metal);
                AssertSurface(surfaces, "BB_Glass", ImpactMaterial.Glass);
            }
            finally
            {
                Object.DestroyImmediate(bootstrapObject);
            }
        }

        [UnityTest]
        public IEnumerator SolidImpactsLeavePooledDecalsAndFleshDoesNot()
        {
            GameObject bootstrapObject = new GameObject("Impact decal test");
            try
            {
                GameBootstrap game = bootstrapObject.AddComponent<GameBootstrap>();
                yield return null;
                yield return null;
                game.StartMatch();
                yield return null;
                yield return null;

                int before = game.Effects.ActiveDecalCount;
                game.Effects.SpawnImpact(Vector3.zero, Vector3.up, ImpactMaterial.Stone);
                int afterStone = game.Effects.ActiveDecalCount;
                Assert.That(afterStone, Is.EqualTo(before + 1));
                GameObject decal = Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None)
                    .First(candidate => candidate.name == "Impact decal" && candidate.activeSelf);
                Assert.That(decal.GetComponent<Collider>(), Is.Null);
                Assert.That(decal.GetComponent<MeshFilter>()?.sharedMesh, Is.Not.Null);
                Assert.That(decal.GetComponent<MeshRenderer>(), Is.Not.Null);

                game.Effects.SpawnImpact(Vector3.zero, Vector3.up, ImpactMaterial.Glass);
                Assert.That(game.Effects.ActiveDecalCount, Is.EqualTo(afterStone + 1));

                game.Effects.SpawnImpact(Vector3.zero, Vector3.up, ImpactMaterial.Flesh);
                Assert.That(game.Effects.ActiveDecalCount, Is.EqualTo(afterStone + 1));

                game.Effects.Clear();
                Assert.That(game.Effects.ActiveDecalCount, Is.Zero);
            }
            finally
            {
                Object.DestroyImmediate(bootstrapObject);
            }
        }

        [UnityTest]
        public IEnumerator WeaponFireUsesTheHitSurfaceMaterial()
        {
            GameObject bootstrapObject = new GameObject("Weapon impact test");
            try
            {
                GameBootstrap game = bootstrapObject.AddComponent<GameBootstrap>();
                yield return null;
                yield return null;
                game.StartMatch();
                yield return null;
                yield return null;
                foreach (BotController bot in game.Bots)
                {
                    bot.enabled = false;
                }

                GameObject target = GameObject.CreatePrimitive(PrimitiveType.Cube);
                target.name = "Metal impact target";
                target.transform.SetParent(bootstrapObject.transform, false);
                target.transform.position = game.Player.ViewCamera.transform.position + game.Player.ViewCamera.transform.forward * 2.5f;
                target.transform.localScale = Vector3.one * 2f;
                target.AddComponent<ImpactSurface>().Surface = ImpactMaterial.Metal;
                Physics.SyncTransforms();

                int before = game.Effects.ActiveDecalCount;
                game.Player.Weapon.SendMessage("Fire");
                yield return null;
                Assert.That(game.Effects.ActiveDecalCount, Is.EqualTo(before + 1));
                Object.DestroyImmediate(target);
            }
            finally
            {
                Object.DestroyImmediate(bootstrapObject);
            }
        }

        private static void AssertSurface(ImpactSurface[] surfaces, string materialName, ImpactMaterial expected)
        {
            ImpactSurface match = surfaces.FirstOrDefault(surface =>
            {
                MeshRenderer renderer = surface.GetComponent<MeshRenderer>();
                return renderer != null && renderer.sharedMaterial != null && renderer.sharedMaterial.name == materialName;
            });
            Assert.That(match, Is.Not.Null, $"No arena block uses {materialName}.");
            Assert.That(match.Surface, Is.EqualTo(expected));
        }
    }
}
