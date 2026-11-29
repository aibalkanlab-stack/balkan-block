using BalkanBlock.Combat;
using BalkanBlock.Movement;
using NUnit.Framework;
using UnityEngine;

namespace BalkanBlock.Tests
{
    public sealed class MovementFeedbackTests
    {
        [Test]
        public void LandingDipIsBoundedAndSettlesBackToRest()
        {
            MovementFeedbackModel feedback = new MovementFeedbackModel();
            feedback.Land(100f);
            feedback.Tick(1f / 60f, 0f, 0f, 0f, true, false, false, false, false, false);

            Assert.That(feedback.VerticalOffset, Is.LessThan(-0.05f));
            Assert.That(feedback.VerticalOffset, Is.GreaterThanOrEqualTo(-0.22f));

            for (int i = 0; i < 120; i++)
            {
                feedback.Tick(1f / 60f, 0f, 0f, 0f, true, false, false, false, false, false);
            }

            Assert.That(feedback.VerticalOffset, Is.GreaterThan(-0.002f));
            Assert.That(feedback.VerticalOffset, Is.LessThan(0.002f));
        }

        [Test]
        public void FootstepCadenceAdaptsToSprintAndCrouch()
        {
            int walkSteps = CountSteps(6.4f);
            int sprintSteps = CountSteps(9.2f, true);
            int crouchSteps = CountSteps(3.8f, false, true);

            Assert.That(sprintSteps, Is.GreaterThan(walkSteps));
            Assert.That(crouchSteps, Is.LessThan(walkSteps));
        }

        [Test]
        public void StrafeRollIsReducedWhileAiming()
        {
            MovementFeedbackModel hip = new MovementFeedbackModel();
            MovementFeedbackModel ads = new MovementFeedbackModel();
            for (int i = 0; i < 60; i++)
            {
                hip.Tick(1f / 60f, 6.4f, 1f, 0f, true, false, false, false, false, false);
                ads.Tick(1f / 60f, 6.4f, 1f, 0f, true, false, false, true, false, false);
            }

            Assert.That(hip.Roll, Is.LessThan(-0.5f));
            Assert.That(Mathf.Abs(ads.Roll), Is.LessThan(Mathf.Abs(hip.Roll) * 0.6f));
        }

        [Test]
        public void SlideAddsCameraRollAndFov()
        {
            MovementFeedbackModel feedback = new MovementFeedbackModel();
            for (int i = 0; i < 30; i++)
            {
                feedback.Tick(1f / 60f, 12f, 0.4f, 0f, true, true, true, false, false, false);
            }

            Assert.That(feedback.FovModifier, Is.GreaterThan(5f));
            Assert.That(Mathf.Abs(feedback.Roll), Is.GreaterThan(2f));
            Assert.That(feedback.VerticalOffset, Is.LessThan(0f));
        }

        [Test]
        public void ReducedMotionSuppressesLandingAndBob()
        {
            MovementFeedbackModel feedback = new MovementFeedbackModel();
            feedback.Land(12f);
            feedback.Tick(1f / 60f, 8f, 1f, 0.1f, true, true, false, false, false, true);

            Assert.That(feedback.VerticalOffset, Is.EqualTo(0f).Within(0.0001f));
            Assert.That(feedback.Roll, Is.EqualTo(0f).Within(0.0001f));
            Assert.That(feedback.PitchOffset, Is.EqualTo(0f).Within(0.0001f));
        }

        [Test]
        public void SprintAndSlideSuppressWeaponAim()
        {
            Assert.That(WeaponController.CanAim(true, false, false, false), Is.True);
            Assert.That(WeaponController.CanAim(true, true, false, false), Is.False);
            Assert.That(WeaponController.CanAim(true, false, true, false), Is.False);
            Assert.That(WeaponController.CanAim(true, false, false, true), Is.False);
        }

        [Test]
        public void AimingCapsGroundSpeedBelowSprint()
        {
            MovementModel movement = new MovementModel();
            MovementInput input = new MovementInput { Move = Vector2.up, Sprint = true, Aiming = true };
            for (int i = 0; i < 60; i++)
            {
                movement.Tick(1f / 60f, input, Vector3.forward, Vector3.right);
            }

            Assert.That(movement.HorizontalSpeed, Is.LessThan(movement.Settings.WalkSpeed));
            Assert.That(movement.HorizontalSpeed, Is.GreaterThan(movement.Settings.CrouchSpeed));
        }

        private static int CountSteps(float speed, bool sprint = false, bool crouch = false)
        {
            MovementFeedbackModel feedback = new MovementFeedbackModel();
            int steps = 0;
            for (int i = 0; i < 180; i++)
            {
                feedback.Tick(1f / 60f, speed, 0f, 0f, true, sprint, false, false, crouch, false);
                if (feedback.StepTriggered)
                {
                    steps++;
                }
            }

            return steps;
        }
    }
}
