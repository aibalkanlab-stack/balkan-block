using System;
using UnityEngine;

namespace BalkanBlock.Movement
{
    [Serializable]
    public class MovementSettings
    {
        [Min(1f)] public float WalkSpeed = 6.4f;
        [Min(1f)] public float SprintSpeed = 9.2f;
        [Min(1f)] public float CrouchSpeed = 3.8f;
        [Min(1f)] public float GroundAcceleration = 68f;
        [Min(1f)] public float GroundFriction = 12f;
        [Min(1f)] public float AirAcceleration = 19f;
        [Min(1f)] public float MaxAirAccelerationSpeed = 34f;
        [Min(1f)] public float Gravity = 26f;
        [Min(1f)] public float JumpSpeed = 8.4f;
        [Min(1f)] public float SlideSpeed = 13.8f;
        [Min(0.05f)] public float SlideDuration = 0.62f;
        [Min(0f)] public float SlideCooldown = 0.85f;
        [Min(1f)] public float TerminalSpeed = 48f;
        [Range(1f, 1.5f)] public float SlideJumpBoost = 1.12f;
        [Min(1f)] public float MaxHorizontalSpeed = 42f;
        [Min(0f)] public float CoyoteTime = 0.1f;
        [Min(0f)] public float JumpBufferTime = 0.12f;
        [Range(0.1f, 1f)] public float JumpCutMultiplier = 0.45f;
        [Min(1f)] public float FallGravityMultiplier = 1.35f;
    }

    public struct MovementInput
    {
        public Vector2 Move;
        public bool Sprint;
        public bool Crouch;
        public bool Aiming;
        public bool JumpHeld;
        public bool JumpPressed;
        public bool SlidePressed;

        public static MovementInput Empty => new MovementInput();
    }

    public struct MovementState
    {
        public Vector3 Velocity;
        public bool Grounded;
        public bool Sliding;
        public float SlideRemaining;
        public float SlideCooldownRemaining;
        public bool JustJumped;
        public bool LandedThisTick;
        public float LandingSpeed;
        public float DistanceTravelled;
    }

    public sealed class MovementModel
    {
        public MovementSettings Settings { get; }
        public MovementState State;
        public float HorizontalSpeed => new Vector2(State.Velocity.x, State.Velocity.z).magnitude;

        private Vector3 _slideDirection;
        private float _coyoteTimer;
        private float _jumpBufferTimer;
        private bool _jumpCutAvailable;

        public MovementModel(MovementSettings settings = null)
        {
            Settings = settings ?? new MovementSettings();
            State.Grounded = true;
        }

        public void Tick(float deltaTime, MovementInput input, Vector3 forward, Vector3 right)
        {
            deltaTime = Mathf.Clamp(deltaTime, 0f, 0.05f);
            State.JustJumped = false;
            State.LandedThisTick = false;
            State.LandingSpeed = 0f;
            State.SlideCooldownRemaining = Mathf.Max(0f, State.SlideCooldownRemaining - deltaTime);

            Vector3 wishDirection = GetWishDirection(input.Move, forward, right);
            bool hasMovementInput = input.Move.sqrMagnitude > 0.001f;

            if (input.JumpPressed)
            {
                _jumpBufferTimer = Settings.JumpBufferTime;
            }
            else
            {
                _jumpBufferTimer = Mathf.Max(0f, _jumpBufferTimer - deltaTime);
            }

            if (State.Grounded)
            {
                _coyoteTimer = Settings.CoyoteTime;
            }
            else
            {
                _coyoteTimer = Mathf.Max(0f, _coyoteTimer - deltaTime);
            }

            if (State.Grounded)
            {
                TickGround(deltaTime, input, wishDirection, hasMovementInput);
            }
            else
            {
                if (_jumpBufferTimer > 0f && _coyoteTimer > 0f)
                {
                    _jumpBufferTimer = 0f;
                    _coyoteTimer = 0f;
                    State.Velocity.y = Settings.JumpSpeed;
                    State.JustJumped = true;
                    _jumpCutAvailable = true;
                }

                AirAccelerate(wishDirection, deltaTime);
                float gravityScale = State.Velocity.y < 0f ? Settings.FallGravityMultiplier : 1f;
                State.Velocity.y = Mathf.Max(-Settings.TerminalSpeed, State.Velocity.y - Settings.Gravity * gravityScale * deltaTime);
                if (!input.JumpHeld && _jumpCutAvailable && State.Velocity.y > 0f)
                {
                    State.Velocity.y *= Settings.JumpCutMultiplier;
                    _jumpCutAvailable = false;
                }
            }

            Vector2 horizontal = new Vector2(State.Velocity.x, State.Velocity.z);
            if (horizontal.magnitude > Settings.MaxHorizontalSpeed)
            {
                horizontal = horizontal.normalized * Settings.MaxHorizontalSpeed;
                State.Velocity.x = horizontal.x;
                State.Velocity.z = horizontal.y;
            }

            State.DistanceTravelled = new Vector2(State.Velocity.x, State.Velocity.z).magnitude * deltaTime;
        }

        public void SetGrounded(bool grounded, float verticalVelocityBeforeCollision)
        {
            if (grounded && !State.Grounded && verticalVelocityBeforeCollision < -1f)
            {
                State.LandedThisTick = true;
                State.LandingSpeed = -verticalVelocityBeforeCollision;
            }

            State.Grounded = grounded;
            if (grounded)
            {
                State.Velocity.y = 0f;
            }
        }

        public void Reset(Vector3 velocity, bool grounded)
        {
            State = new MovementState
            {
                Velocity = velocity,
                Grounded = grounded,
                SlideCooldownRemaining = 0f
            };
            _slideDirection = Vector3.zero;
            _coyoteTimer = 0f;
            _jumpBufferTimer = 0f;
            _jumpCutAvailable = false;
        }

        private void TickGround(float deltaTime, MovementInput input, Vector3 wishDirection, bool hasMovementInput)
        {
            if (input.SlidePressed && State.SlideCooldownRemaining <= 0f && hasMovementInput)
            {
                State.Sliding = true;
                State.SlideRemaining = Settings.SlideDuration;
                State.SlideCooldownRemaining = Settings.SlideDuration + Settings.SlideCooldown;
                _slideDirection = HorizontalVelocity.sqrMagnitude > 0.1f
                    ? HorizontalVelocity.normalized
                    : wishDirection;

                float speed = Mathf.Max(Settings.SlideSpeed, HorizontalSpeed);
                State.Velocity.x = _slideDirection.x * speed;
                State.Velocity.z = _slideDirection.z * speed;
            }

            if (State.Sliding)
            {
                State.SlideRemaining -= deltaTime;
                float speed = HorizontalSpeed;
                float newSpeed = Mathf.MoveTowards(speed, Settings.WalkSpeed * 0.92f, 4.2f * deltaTime);
                if (speed > 0.001f)
                {
                    Vector3 current = HorizontalVelocity / speed;
                    Vector3 blended = Vector3.Lerp(current, _slideDirection, Mathf.Clamp01(2.2f * deltaTime)).normalized;
                    State.Velocity.x = blended.x * newSpeed;
                    State.Velocity.z = blended.z * newSpeed;
                }

                if (State.SlideRemaining <= 0f)
                {
                    State.Sliding = false;
                }
            }
            else
            {
                float targetSpeed = input.Crouch
                    ? Settings.CrouchSpeed
                    : input.Sprint && hasMovementInput && !input.Aiming
                        ? Settings.SprintSpeed
                        : input.Aiming ? Settings.WalkSpeed * 0.9f : Settings.WalkSpeed;
                Vector3 targetVelocity = wishDirection * targetSpeed;
                if (!hasMovementInput)
                {
                    State.Velocity = Vector3.MoveTowards(State.Velocity, Vector3.zero, Settings.GroundFriction * targetSpeed * deltaTime);
                }
                else
                {
                    State.Velocity = Vector3.MoveTowards(State.Velocity, targetVelocity, Settings.GroundAcceleration * deltaTime);
                }
            }

            if (input.JumpHeld)
            {
                _jumpBufferTimer = Settings.JumpBufferTime;
            }

            if (_jumpBufferTimer > 0f)
            {
                _jumpBufferTimer = 0f;
                _coyoteTimer = 0f;
                State.Velocity.y = Settings.JumpSpeed;
                if (State.Sliding)
                {
                    Vector3 boost = HorizontalVelocity * (Settings.SlideJumpBoost - 1f);
                    State.Velocity.x += boost.x;
                    State.Velocity.z += boost.z;
                }

                State.Sliding = false;
                State.Grounded = false;
                State.JustJumped = true;
                _jumpCutAvailable = true;
            }
        }

        private void AirAccelerate(Vector3 wishDirection, float deltaTime)
        {
            if (wishDirection.sqrMagnitude < 0.0001f)
            {
                return;
            }

            float currentSpeed = Vector3.Dot(State.Velocity, wishDirection);
            float wishSpeed = Mathf.Min(Settings.MaxAirAccelerationSpeed, Settings.SprintSpeed);
            float addSpeed = Mathf.Clamp(wishSpeed - currentSpeed, 0f, Settings.AirAcceleration * deltaTime);
            State.Velocity += wishDirection * addSpeed;
        }

        private static Vector3 GetWishDirection(Vector2 input, Vector3 forward, Vector3 right)
        {
            forward.y = 0f;
            right.y = 0f;
            if (forward.sqrMagnitude < 0.0001f)
            {
                forward = Vector3.forward;
            }

            if (right.sqrMagnitude < 0.0001f)
            {
                right = Vector3.right;
            }

            forward.Normalize();
            right.Normalize();
            Vector2 normalized = input.magnitude > 1f ? input.normalized : input;
            Vector3 direction = right * normalized.x + forward * normalized.y;
            return direction.sqrMagnitude > 1f ? direction.normalized : direction;
        }

        private Vector3 HorizontalVelocity => new Vector3(State.Velocity.x, 0f, State.Velocity.z);
    }
}
