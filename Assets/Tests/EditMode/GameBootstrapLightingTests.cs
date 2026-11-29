using BalkanBlock.Core;
using NUnit.Framework;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

namespace BalkanBlock.Tests
{
    public sealed class GameBootstrapLightingTests
    {
        [Test]
        public void LightingUsesContactShadowsDistanceAndMatchingSun()
        {
            GameObject bootstrapObject = new GameObject("Lighting test bootstrap");
            bootstrapObject.SetActive(false);
            GameBootstrap bootstrap = bootstrapObject.AddComponent<GameBootstrap>();
            Light previousSun = RenderSettings.sun;
            Material previousSky = RenderSettings.skybox;
            FogMode previousFogMode = RenderSettings.fogMode;
            float previousFogDensity = RenderSettings.fogDensity;
            float previousReflection = RenderSettings.reflectionIntensity;
            float previousShadowDistance = QualitySettings.shadowDistance;
            int previousShadowCascades = QualitySettings.shadowCascades;
            ShadowResolution previousShadowResolution = QualitySettings.shadowResolution;

            try
            {
                MethodInfo buildLighting = typeof(GameBootstrap).GetMethod("BuildLighting",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.That(buildLighting, Is.Not.Null);
                buildLighting.Invoke(bootstrap, null);

                Light sun = RenderSettings.sun;
                Material sky = RenderSettings.skybox;
                Assert.That(sun, Is.Not.Null);
                Assert.That(sun.transform.parent, Is.EqualTo(bootstrap.transform));
                Assert.That(sun.shadows, Is.EqualTo(LightShadows.Soft));
                Assert.That(sun.shadowStrength, Is.GreaterThanOrEqualTo(0.8f));
                Assert.That(sun.shadowNormalBias, Is.LessThanOrEqualTo(0.3f));
                Assert.That(QualitySettings.shadowDistance, Is.GreaterThanOrEqualTo(55f));
                Assert.That(RenderSettings.reflectionIntensity, Is.GreaterThanOrEqualTo(0.85f));
                Assert.That(RenderSettings.fogMode, Is.EqualTo(FogMode.ExponentialSquared));
                Assert.That(RenderSettings.fogDensity, Is.InRange(0.0002f, 0.0006f));
                Assert.That(sky, Is.Not.Null);
                Assert.That(sky.GetFloat("_HazeDensity"), Is.GreaterThanOrEqualTo(0.4f));
                Assert.That(Vector3.Dot(sky.GetVector("_SunDirection"), -sun.transform.forward),
                    Is.GreaterThan(0.995f));
            }
            finally
            {
                Object.DestroyImmediate(bootstrapObject);
                if (RenderSettings.skybox != null && RenderSettings.skybox != previousSky)
                {
                    Object.DestroyImmediate(RenderSettings.skybox);
                }
                RenderSettings.sun = previousSun;
                RenderSettings.skybox = previousSky;
                RenderSettings.fogMode = previousFogMode;
                RenderSettings.fogDensity = previousFogDensity;
                RenderSettings.reflectionIntensity = previousReflection;
                QualitySettings.shadowDistance = previousShadowDistance;
                QualitySettings.shadowCascades = previousShadowCascades;
                QualitySettings.shadowResolution = previousShadowResolution;
            }
        }
    }
}
