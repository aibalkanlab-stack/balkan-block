using UnityEngine;

namespace BalkanBlock.Combat
{
    public sealed class RecoilSpring
    {
        private const float Stiffness = 220f;
        private const float Damping = 22f;
        private const float MaxValue = 0.28f;
        private const float MaxVelocity = 12f;

        public float Value { get; private set; }
        public float Velocity { get; private set; }

        public void Impulse(float amount)
        {
            Value = Mathf.Clamp(Value + amount * 0.45f, -MaxValue, MaxValue);
            Velocity = Mathf.Clamp(Velocity + amount * 42f, -MaxVelocity, MaxVelocity);
        }

        public void Tick(float deltaTime)
        {
            if (!float.IsFinite(deltaTime) || deltaTime <= 0f)
            {
                return;
            }

            int steps = Mathf.CeilToInt(deltaTime / (1f / 120f));
            float step = deltaTime / steps;
            for (int i = 0; i < steps; i++)
            {
                Velocity += (-Stiffness * Value - Damping * Velocity) * step;
                Value += Velocity * step;
                if (Mathf.Abs(Value) >= MaxValue)
                {
                    Value = Mathf.Clamp(Value, -MaxValue, MaxValue);
                    Velocity = Value > 0f ? Mathf.Min(0f, Velocity) : Mathf.Max(0f, Velocity);
                }

                Velocity = Mathf.Clamp(Velocity, -MaxVelocity, MaxVelocity);
            }

            if (Mathf.Abs(Value) < 0.00001f && Mathf.Abs(Velocity) < 0.0001f)
            {
                Reset();
            }
        }

        public void Reset()
        {
            Value = 0f;
            Velocity = 0f;
        }
    }
}
