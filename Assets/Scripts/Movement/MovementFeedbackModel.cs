using UnityEngine;

namespace BalkanBlock.Movement
{
    public sealed class MovementFeedbackModel
    {
        private float landingOffset;
        private float landingVelocity;
        private float roll;
        private float bobPhase;
        private float stepDistance;
        private bool nextStepLeft = true;

        public float VerticalOffset { get; private set; }
        public float BobX { get; private set; }
        public float Roll { get; private set; }
        public float PitchOffset { get; private set; }
        public float FovModifier { get; private set; }
        public bool StepTriggered { get; private set; }
        public bool StepLeft => nextStepLeft;

        public void Land(float impactSpeed)
        {
            float speed = Mathf.Clamp(impactSpeed, 0f, 100f);
            landingOffset = Mathf.Min(landingOffset, -Mathf.Clamp(speed * 0.007f, 0.012f, 0.10f));
            landingVelocity = Mathf.Min(landingVelocity, -Mathf.Clamp(speed * 0.04f, 0.1f, 1.4f));
        }

        public void Tick(float deltaTime, float horizontalSpeed, float strafe, float turnDelta, bool grounded,
            bool sprinting, bool sliding, bool aiming, bool crouching, bool reducedMotion)
        {
            deltaTime = Mathf.Clamp(deltaTime, 0f, 0.05f);
            StepTriggered = false;
            float motion = reducedMotion ? 0f : 1f;
            TickLanding(deltaTime, motion);

            if (grounded)
            {
                float cadence = crouching ? 1.2f : sprinting ? 1.7f : 1.45f;
                bobPhase += Mathf.Max(0f, horizontalSpeed) * deltaTime * cadence;
            }

            float bobAmount = grounded && !sliding
                ? Mathf.Clamp01(horizontalSpeed / 8f) * (aiming ? 0.55f : 1f) * motion
                : 0f;
            BobX = Mathf.Cos(bobPhase * 0.5f) * 0.018f * bobAmount;
            float bobY = Mathf.Abs(Mathf.Sin(bobPhase)) * 0.032f * bobAmount;
            float slideDip = sliding ? 0.045f * motion : 0f;
            VerticalOffset = landingOffset + bobY - slideDip;
            PitchOffset = Mathf.Sin(bobPhase * 2f) * 0.38f * bobAmount + landingOffset * 35f
                + (sliding ? 1.4f * motion : 0f);

            float turnRoll = -Mathf.Rad2Deg * turnDelta * 0.035f * (aiming ? 0.4f : 1f) * motion;
            float targetRoll = -strafe * 1.8f * bobAmount + turnRoll - (sliding ? 3.5f * motion : 0f);
            roll = Mathf.Lerp(roll, targetRoll, 1f - Mathf.Exp(-10f * deltaTime));
            Roll = roll;

            float speedFov = sprinting && horizontalSpeed > 7f ? 4f : 0f;
            FovModifier = (speedFov + (sliding ? 8f : 0f)) * motion;

            if (grounded && !sliding && horizontalSpeed > 1.2f)
            {
                float stride = crouching ? 1.7f : sprinting ? 3f : 2.45f;
                stepDistance += horizontalSpeed * deltaTime;
                if (stepDistance >= stride)
                {
                    stepDistance -= stride;
                    nextStepLeft = !nextStepLeft;
                    StepTriggered = true;
                }
            }
        }

        public void Reset()
        {
            landingOffset = 0f;
            landingVelocity = 0f;
            roll = 0f;
            bobPhase = 0f;
            stepDistance = 0f;
            nextStepLeft = true;
            VerticalOffset = 0f;
            BobX = 0f;
            Roll = 0f;
            PitchOffset = 0f;
            FovModifier = 0f;
            StepTriggered = false;
        }

        private void TickLanding(float deltaTime, float motion)
        {
            if (motion <= 0f)
            {
                landingOffset = 0f;
                landingVelocity = 0f;
                return;
            }

            int steps = Mathf.Max(1, Mathf.CeilToInt(deltaTime / (1f / 120f)));
            float step = deltaTime / steps;
            for (int i = 0; i < steps; i++)
            {
                landingVelocity += (-120f * landingOffset - 17f * landingVelocity) * step;
                landingOffset += landingVelocity * step;
                landingOffset = Mathf.Clamp(landingOffset, -0.22f, 0.06f);
            }

            if (Mathf.Abs(landingOffset) < 0.00001f && Mathf.Abs(landingVelocity) < 0.0001f)
            {
                landingOffset = 0f;
                landingVelocity = 0f;
            }
        }
    }
}
