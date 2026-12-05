using System.Collections;
using BalkanBlock.Core;
using BalkanBlock.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;

namespace BalkanBlock.Tests
{
    public sealed class SpawnAndBotFairnessTests : InputTestFixture
    {
        private static void ClearScene()
        {
            foreach (GameObject root in Object.FindObjectsByType<GameObject>())
            {
                if (root.transform.parent == null)
                {
                    Object.Destroy(root);
                }
            }
        }

        [UnityTest]
        public IEnumerator EverySpawnPointLeavesThePlayerAbleToWalk()
        {
            ClearScene();
            GameObject bootstrapObject = new GameObject("Spawn test");
            GameBootstrap game = bootstrapObject.AddComponent<GameBootstrap>();
            yield return null;
            yield return null;

            foreach (SpawnPoint spawn in game.Arena.Data.Spawns)
            {
                GameObject probe = new GameObject("Spawn probe");
                CharacterController controller = probe.AddComponent<CharacterController>();
                controller.height = 1.8f;
                controller.radius = 0.38f;
                controller.center = new Vector3(0f, 0.9f, 0f);
                controller.stepOffset = 0.42f;
                controller.skinWidth = 0.04f;
                probe.transform.position = spawn.Position;
                probe.transform.rotation = Quaternion.Euler(0f, spawn.Yaw, 0f);
                yield return null;

                Vector3 start = probe.transform.position;
                for (int i = 0; i < 30; i++)
                {
                    controller.Move(probe.transform.forward * 6f * 0.02f);
                }

                float walked = Vector3.Distance(start, probe.transform.position);
                Object.Destroy(probe);
                Assert.That(walked, Is.GreaterThan(1.5f),
                    $"Spawn {spawn.Position} je zaglavljen — pomjeraj samo {walked:F2}m.");
            }

            Object.Destroy(bootstrapObject);
        }

        [UnityTest]
        public IEnumerator MatchSpawnDoesNotTrapThePlayer()
        {
            ClearScene();
            GameObject bootstrapObject = new GameObject("Match spawn test");
            GameBootstrap game = bootstrapObject.AddComponent<GameBootstrap>();
            yield return null;
            yield return null;

            game.StartMatch();
            yield return null;

            CharacterController controller = game.Player.GetComponent<CharacterController>();
            Vector3 start = game.Player.transform.position;
            for (int i = 0; i < 30; i++)
            {
                controller.Move(game.Player.transform.forward * 6f * 0.02f);
            }

            float walked = Vector3.Distance(start, game.Player.transform.position);
            Assert.That(walked, Is.GreaterThan(1.5f),
                $"Match spawn {start} je zaglavljen — pomjeraj samo {walked:F2}m.");

            Object.Destroy(bootstrapObject);
        }

        [UnityTest]
        public IEnumerator FirstSpawnSurvivesTheFirstPhysicsTick()
        {
            ClearScene();
            GameObject bootstrapObject = new GameObject("First spawn physics test");
            GameBootstrap game = bootstrapObject.AddComponent<GameBootstrap>();
            yield return null;
            yield return null;

            game.StartMatch();
            SpawnPoint expected = game.Arena.Data.Spawns[0];
            Assert.That(game.Player.transform.position, Is.EqualTo(expected.Position),
                "Prvi meč ne startuje na prvom definisanom spawnu.");

            yield return null;

            Vector3 actual = game.Player.transform.position;
            float horizontalError = Vector2.Distance(new Vector2(actual.x, actual.z),
                new Vector2(expected.Position.x, expected.Position.z));
            Assert.That(horizontalError, Is.LessThan(0.05f),
                $"Fizika je pomjerila igrača sa prvog spawn-a {expected.Position} na {actual}.");

            Object.Destroy(bootstrapObject);
        }

        [UnityTest]
        public IEnumerator RealKeyboardInputMovesThePlayerAfterMatchStart()
        {
            ClearScene();
            GameObject bootstrapObject = new GameObject("Input spawn test");
            GameBootstrap game = bootstrapObject.AddComponent<GameBootstrap>();
            yield return null;
            yield return null;

            game.StartMatch();
            yield return null;

            InputSystem.settings.SetInternalFeatureFlag("PARANOID_READ_VALUE_CACHING_CHECKS", false);
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            yield return null;
            Assert.That(keyboard, Is.Not.Null);
            Vector3 start = game.Player.transform.position;
            Press(keyboard.wKey);
            InputSystem.Update();
            Assert.That(Keyboard.current, Is.SameAs(keyboard), "Test tastatura nije aktivna.");
            Assert.That(keyboard.wKey.isPressed, Is.True, "W nije registrovan nakon Press.");
            yield return new WaitForSeconds(1f);

            float walked = Vector3.Distance(start, game.Player.transform.position);
            Release(keyboard.wKey);
            InputSystem.Update();

            Assert.That(walked, Is.GreaterThan(2f),
                $"Igrač se ne kreće na W nakon spawn-a — pomjeraj samo {walked:F2}m (spawn {start}, " +
                $"kraj {game.Player.transform.position}, kontrole {game.Player.ControlEnabled}, " +
                $"živ {game.Player.IsAlive}, w {keyboard.wKey.isPressed}, brzina {game.Player.HorizontalSpeed:F2}, " +
                $"input {game.Player.CurrentInput.Move}, timeScale {Time.timeScale}).");

            Object.Destroy(bootstrapObject);
        }

        [UnityTest]
        public IEnumerator SpawnProtectionKeepsPlayerAliveRightAfterRespawn()
        {
            ClearScene();
            GameObject bootstrapObject = new GameObject("Spawn protection test");
            GameBootstrap game = bootstrapObject.AddComponent<GameBootstrap>();
            yield return null;
            yield return null;

            game.StartMatch();
            yield return null;

            for (int i = 1; i < game.Bots.Count; i++)
            {
                game.Bots[i].enabled = false;
            }

            game.Player.transform.position = new Vector3(0f, 0.05f, 28f);
            game.Bots[0].Respawn(new SpawnPoint(new Vector3(0f, 0.05f, 23f), 0f));
            game.Player.Respawn(new SpawnPoint(new Vector3(0f, 0.05f, 28f), 180f));
            float healthBefore = game.Player.Health.CurrentHealth;

            yield return new WaitForSeconds(1.2f);

            Assert.That(game.Player.Health.CurrentHealth, Is.EqualTo(healthBefore),
                "Igrač prima štetu odmah nakon respawn-a — treba spawn zaštita.");

            Object.Destroy(bootstrapObject);
        }

        [UnityTest]
        public IEnumerator AllBotsTogetherCannotDeletePlayerWithinThreeSeconds()
        {
            ClearScene();
            GameObject bootstrapObject = new GameObject("Combined pressure test");
            GameBootstrap game = bootstrapObject.AddComponent<GameBootstrap>();
            yield return null;
            yield return null;

            game.StartMatch();
            yield return null;
            float healthBefore = game.Player.Health.CurrentHealth;

            yield return new WaitForSeconds(3f);

            Assert.That(game.Player.Health.IsAlive, Is.True, "Svi botovi zajedno ubiju igrača u 3s.");
            Assert.That(game.Player.Health.CurrentHealth, Is.GreaterThanOrEqualTo(healthBefore - 60f),
                $"Udruženi botovi skinu {healthBefore - game.Player.Health.CurrentHealth:F0} HP za 3s.");

            Object.Destroy(bootstrapObject);
        }

        [UnityTest]
        public IEnumerator BotCannotBurstThePlayerDownWithinTwoSecondsOfContact()
        {
            ClearScene();
            GameObject bootstrapObject = new GameObject("Bot fairness test");
            GameBootstrap game = bootstrapObject.AddComponent<GameBootstrap>();
            yield return null;
            yield return null;

            game.StartMatch();
            yield return null;

            for (int i = 1; i < game.Bots.Count; i++)
            {
                game.Bots[i].enabled = false;
            }

            game.Player.transform.position = new Vector3(0f, 0.05f, 28f);
            game.Bots[0].Respawn(new SpawnPoint(new Vector3(0f, 0.05f, 18f), 0f));
            game.Player.Health.ResetHealth();
            float healthBefore = game.Player.Health.CurrentHealth;

            yield return new WaitForSeconds(3f);

            float healthAfter = game.Player.Health.CurrentHealth;
            Assert.That(game.Player.Health.IsAlive, Is.True, "Bot je ubio igrača u 3s od prvog kontakta.");
            Assert.That(healthAfter, Is.GreaterThanOrEqualTo(healthBefore - 45f),
                $"Bot je skinuo {healthBefore - healthAfter:F0} HP za 3s — previše nasrtljiv.");

            Object.Destroy(bootstrapObject);
        }
    }
}