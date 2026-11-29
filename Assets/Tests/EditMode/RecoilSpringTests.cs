using BalkanBlock.Combat;
using NUnit.Framework;
using UnityEngine;

namespace BalkanBlock.Tests
{
    public sealed class RecoilSpringTests
    {
        [Test]
        public void ImpulseMovesTheSpringAndItSettlesBackToRest()
        {
            RecoilSpring spring = new RecoilSpring();

            spring.Impulse(0.1f);
            Assert.That(spring.Value, Is.GreaterThan(0.02f));

            for (int i = 0; i < 120; i++)
            {
                spring.Tick(1f / 60f);
            }

            Assert.That(spring.Value, Is.LessThan(0.001f));
            Assert.That(spring.Velocity, Is.LessThan(0.001f));
        }

        [Test]
        public void RepeatedImpulsesStayBounded()
        {
            RecoilSpring spring = new RecoilSpring();

            for (int i = 0; i < 20; i++)
            {
                spring.Impulse(1f);
                spring.Tick(1f / 60f);
            }

            Assert.That(spring.Value, Is.LessThanOrEqualTo(0.281f));
            Assert.That(spring.Velocity, Is.LessThanOrEqualTo(12f));
        }

        [Test]
        public void LargeTimeStepCannotMakeTheSpringExplode()
        {
            RecoilSpring spring = new RecoilSpring();
            spring.Impulse(1f);

            spring.Tick(1f);

            Assert.That(float.IsFinite(spring.Value), Is.True);
            Assert.That(float.IsFinite(spring.Velocity), Is.True);
            Assert.That(Mathf.Abs(spring.Value), Is.LessThanOrEqualTo(0.281f));
        }
    }
}
