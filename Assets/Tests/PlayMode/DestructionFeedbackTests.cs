using System.Collections;
using System.Linq;
using BalkanBlock.AI;
using BalkanBlock.Combat;
using BalkanBlock.Core;
using BalkanBlock.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace BalkanBlock.Tests
{
    public sealed class DestructionFeedbackTests
    {
        [UnityTest]
        public IEnumerator PropDestructionSpawnsBoundedMaterialDebris()
        {
            GameObject bootstrapObject = new GameObject("Destruction debris test");
            try
            {
                GameBootstrap game = bootstrapObject.AddComponent<GameBootstrap>();
                yield return null;
                yield return null;
                game.StartMatch();
                yield return null;

                DestructibleProp prop = game.Arena.Props[0];
                int before = game.Effects.ActiveDebrisCount;
                prop.GetComponent<Health>().TakeDamage(new DamageInfo(game.Player.Health, 9999f, prop.transform.position, Vector3.up, false, "test"));

                Assert.That(game.Effects.ActiveDebrisCount, Is.GreaterThan(before));
                Assert.That(game.Effects.ActiveDebrisCount, Is.LessThanOrEqualTo(48));
                game.Effects.Clear();
                Assert.That(game.Effects.ActiveDebrisCount, Is.Zero);
            }
            finally
            {
                Object.DestroyImmediate(bootstrapObject);
            }
        }

        [UnityTest]
        public IEnumerator PropDestructionEffectsStartAtTheImpactPoint()
        {
            GameObject bootstrapObject = new GameObject("Prop death origin test");
            try
            {
                GameBootstrap game = bootstrapObject.AddComponent<GameBootstrap>();
                yield return null;
                yield return null;
                game.StartMatch();
                yield return null;

                DestructibleProp prop = game.Arena.Props[0];
                Vector3 impactPoint = prop.transform.position + Vector3.forward * 1.5f;
                prop.GetComponent<Health>().TakeDamage(new DamageInfo(
                    game.Player.Health, 9999f, impactPoint, Vector3.back, false, "test"));

                GameObject[] debris = Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None)
                    .Where(candidate => candidate.name == "Physics debris" && candidate.activeSelf)
                    .ToArray();
                GameObject[] particles = Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None)
                    .Where(candidate => candidate.name == "FX cube" && candidate.activeSelf)
                    .ToArray();
                Assert.That(debris.Length, Is.GreaterThan(0));
                Assert.That(particles.Length, Is.GreaterThan(0));
                Assert.That(debris.Any(piece => Vector3.Distance(piece.transform.position, impactPoint) < 0.5f), Is.True,
                    $"debris origins: {string.Join(", ", debris.Select(piece => piece.transform.position))}");
                Assert.That(particles.Any(piece => Vector3.Distance(piece.transform.position, impactPoint) < 0.5f), Is.True,
                    $"particle origins: {string.Join(", ", particles.Select(piece => piece.transform.position))}");
            }
            finally
            {
                Object.DestroyImmediate(bootstrapObject);
            }
        }

        [UnityTest]
        public IEnumerator PropDamageEffectsStartAtTheImpactPoint()
        {
            GameObject bootstrapObject = new GameObject("Prop impact origin test");
            try
            {
                GameBootstrap game = bootstrapObject.AddComponent<GameBootstrap>();
                yield return null;
                yield return null;
                game.StartMatch();
                yield return null;

                DestructibleProp prop = game.Arena.Props[0];
                Health health = prop.GetComponent<Health>();
                Vector3 impactPoint = prop.transform.position + Vector3.right * 2f;
                health.TakeDamage(new DamageInfo(game.Player.Health, health.MaxHealth * 0.4f, impactPoint, Vector3.left, false, "test"));

                GameObject[] debris = Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None)
                    .Where(candidate => candidate.name == "Physics debris" && candidate.activeSelf)
                    .ToArray();
                Assert.That(debris.Length, Is.GreaterThan(0));
                Assert.That(debris.Any(piece => Vector3.Distance(piece.transform.position, impactPoint) < 0.5f), Is.True,
                    $"debris origins: {string.Join(", ", debris.Select(piece => piece.transform.position))}");
                GameObject[] particles = Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None)
                    .Where(candidate => candidate.name == "FX cube" && candidate.activeSelf)
                    .ToArray();
                Assert.That(particles.Any(piece => Vector3.Distance(piece.transform.position, impactPoint) < 0.5f), Is.True,
                    $"particle origins: {string.Join(", ", particles.Select(piece => piece.transform.position))}");
                GameObject[] decals = Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None)
                    .Where(candidate => candidate.name == "Impact decal" && candidate.activeSelf)
                    .ToArray();
                Assert.That(decals.Any(piece => Vector3.Distance(piece.transform.position, impactPoint) < 0.1f), Is.True,
                    $"decal origins: {string.Join(", ", decals.Select(piece => piece.transform.position))}");
            }
            finally
            {
                Object.DestroyImmediate(bootstrapObject);
            }
        }

        [UnityTest]
        public IEnumerator NonLethalPropDamageSpawnsChipsWithoutDestroyingIt()
        {
            GameObject bootstrapObject = new GameObject("Prop damage test");
            try
            {
                GameBootstrap game = bootstrapObject.AddComponent<GameBootstrap>();
                yield return null;
                yield return null;
                game.StartMatch();
                yield return null;

                DestructibleProp prop = game.Arena.Props[0];
                Health health = prop.GetComponent<Health>();
                int before = game.Effects.ActiveDebrisCount;
                health.TakeDamage(new DamageInfo(game.Player.Health, health.MaxHealth * 0.4f, prop.transform.position, Vector3.up, false, "test"));

                Assert.That(health.IsAlive, Is.True);
                Assert.That(prop.gameObject.activeSelf, Is.True);
                Assert.That(game.Effects.ActiveDebrisCount, Is.GreaterThan(before));

                int afterFirstHit = game.Effects.ActiveDebrisCount;
                health.TakeDamage(new DamageInfo(game.Player.Health, health.MaxHealth * 0.05f, prop.transform.position, Vector3.up, false, "test"));
                Assert.That(game.Effects.ActiveDebrisCount, Is.EqualTo(afterFirstHit));

                prop.ResetState();
                before = game.Effects.ActiveDebrisCount;
                health.TakeDamage(new DamageInfo(game.Player.Health, health.MaxHealth * 0.4f, prop.transform.position, Vector3.up, false, "test"));
                Assert.That(game.Effects.ActiveDebrisCount, Is.GreaterThan(before));
            }
            finally
            {
                Object.DestroyImmediate(bootstrapObject);
            }
        }
    }
}
