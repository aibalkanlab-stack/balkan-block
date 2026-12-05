using System;
using System.Collections.Generic;
using System.Linq;
using BalkanBlock.Audio;
using BalkanBlock.Combat;
using BalkanBlock.Effects;
using BalkanBlock.Movement;
using BalkanBlock.Networking;
using BalkanBlock.World;
using UnityEngine;
using Random = UnityEngine.Random;

namespace BalkanBlock.AI
{
    [RequireComponent(typeof(CharacterController))]
    [DisallowMultipleComponent]
    public sealed class BotController : MonoBehaviour
    {
        public Health Health { get; private set; }
        public CharacterController Controller { get; private set; }
        public bool NetworkControlled { get; private set; }
        public bool NetworkAvatar { get; private set; }
        public Vector3 Velocity => movement?.State.Velocity ?? Vector3.zero;
        public float AimPitch { get; private set; }
        public int WeaponIndex => remoteWeaponIndex;
        public int Ammo => remoteWeapons.Count == 0 ? 0 : remoteWeapons[remoteWeaponIndex].AmmoInMagazine;
        public int Reserve => remoteWeapons.Count == 0 ? 0 : remoteWeapons[remoteWeaponIndex].ReserveAmmo;
        public float ReloadRemaining => remoteWeapons.Count == 0 ? 0f : remoteWeapons[remoteWeaponIndex].ReloadRemaining;
        public int GrenadeCount => grenades?.Count ?? 0;
        public bool IsAlive => Health != null && Health.IsAlive;
        public string DisplayName => Health?.DisplayName ?? name;
        public string NetworkClassId => networkClassId;

        private VoxelWorld world;
        private EffectsSystem effects;
        private SoundBank sounds;
        private MovementModel movement;
        private GrenadeModel grenades;
        private GrenadeSystem grenadeSystem;
        private Health target;
        private Transform eye;
        private Transform muzzle;
        private Transform head;
        private Transform leftArm;
        private Transform rightArm;
        private Transform leftLeg;
        private Transform rightLeg;
        private TextMesh nameplate;
        private readonly List<Health> combatants = new List<Health>();
        private readonly List<Vector3> waypoints = new List<Vector3>();
        private float targetRefresh;
        private float fireTimer;
        private float jumpTimer;
        private float grenadeDecisionTimer;
        private float animationPhase;
        private float hitFlash;
        private float difficulty;
        private int strafeDirection = 1;
        private System.Random random;
        private readonly List<WeaponModel> remoteWeapons = new List<WeaponModel>();
        private NetInput remoteInput = NetInput.Empty;
        private uint lastRemoteInputSequence;
        private int remoteWeaponIndex;
        private string networkClassId = "vojnik";

        public void Initialize(string id, string displayName, SpawnPoint spawn, float botDifficulty, VoxelWorld arena, EffectsSystem effectSystem, SoundBank soundBank, GrenadeSystem grenadeLauncher)
        {
            world = arena;
            effects = effectSystem;
            sounds = soundBank;
            grenadeSystem = grenadeLauncher;
            grenades = new GrenadeModel(Balance.Frag);
            difficulty = Mathf.Clamp(botDifficulty, 0.1f, 1f);
            random = new System.Random(id.GetHashCode() ^ Environment.TickCount);
            Controller = GetComponent<CharacterController>();
            Controller.height = 1.8f;
            Controller.radius = 0.36f;
            Controller.center = new Vector3(0f, 0.9f, 0f);
            Controller.stepOffset = 0.42f;
            Controller.slopeLimit = 52f;
            Controller.skinWidth = 0.04f;
            Controller.minMoveDistance = 0f;
            gameObject.layer = 3;

            BuildAvatar(displayName);
            Health = GetComponent<Health>();
            Health.CombatantId = id;
            Health.DisplayName = displayName;
            Health.Configure(100f, false, head.GetComponent<Collider>());
            Health.Damaged += HandleDamaged;
            Health.Died += HandleDeath;
            movement = new MovementModel(new MovementSettings
            {
                WalkSpeed = 5.2f,
                SprintSpeed = 6.3f,
                GroundAcceleration = 42f,
                GroundFriction = 9f,
                AirAcceleration = 13f,
                Gravity = 26f,
                JumpSpeed = 7.8f,
                SlideSpeed = 9.5f,
                SlideDuration = 0.45f
            });

            foreach (WeaponDefinition definition in Balance.Weapons)
            {
                remoteWeapons.Add(new WeaponModel(definition));
            }

            waypoints.Add(new Vector3(0f, 0f, 0f));
            waypoints.Add(new Vector3(-18f, 0f, -8f));
            waypoints.Add(new Vector3(18f, 0f, 8f));
            waypoints.Add(new Vector3(-8f, 0f, 18f));
            waypoints.Add(new Vector3(8f, 0f, -18f));
            waypoints.Add(new Vector3(0f, 0f, -24f));
            waypoints.Add(new Vector3(0f, 0f, 24f));
            Respawn(spawn);
        }

        public void SetNetworkIdentity(string id, string displayName, string classId, bool controlled, bool avatar)
        {
            ClassDefinition definition = Balance.Classes.FirstOrDefault(candidate => candidate.Id == classId) ?? Balance.Soldier;
            Health.CombatantId = id;
            Health.DisplayName = NetValidation.CleanName(displayName);
            Health.Configure(definition.MaxHealth, false, head.GetComponent<Collider>());
            nameplate.text = Health.DisplayName;
            NetworkControlled = controlled;
            NetworkAvatar = avatar;
            networkClassId = definition.Id;
            remoteInput = NetInput.Empty;
            lastRemoteInputSequence = 0;
            remoteWeaponIndex = Mathf.Max(0, Array.FindIndex(Balance.Weapons.ToArray(), weapon => weapon.Id == definition.PrimaryWeaponId));
            foreach (WeaponModel weapon in remoteWeapons)
            {
                weapon.Refill();
            }

            movement.Settings.WalkSpeed = 6.4f * definition.MoveSpeedMultiplier;
            movement.Settings.SprintSpeed = 9.2f * definition.MoveSpeedMultiplier;
            movement.Settings.CrouchSpeed = 3.8f * definition.MoveSpeedMultiplier;
            movement.Settings.JumpSpeed = 8.4f * definition.JumpMultiplier;
            movement.Settings.SlideSpeed = 13.8f * definition.MoveSpeedMultiplier;
            enabled = controlled;
            Controller.enabled = controlled;
        }

        public void ApplyRemoteInput(NetInput input)
        {
            if (!NetworkControlled || input == null || input.Sequence <= lastRemoteInputSequence)
            {
                return;
            }

            lastRemoteInputSequence = input.Sequence;
            remoteInput = input;
        }

        public void ApplyNetworkState(NetPlayerState state, float deltaTime)
        {
            if (!NetworkAvatar || state == null || Health == null)
            {
                return;
            }

            Health.SetNetworkState(state.Health, state.Alive);
            gameObject.SetActive(state.Alive);
            if (!state.Alive)
            {
                Controller.enabled = false;
                return;
            }

            Controller.enabled = false;
            Vector3 target = state.Position + state.Velocity * 0.05f;
            float error = Vector3.Distance(transform.position, target);
            transform.position = error > 3f ? target : Vector3.Lerp(transform.position, target, 1f - Mathf.Exp(-18f * deltaTime));
            Quaternion targetRotation = Quaternion.Euler(0f, state.Yaw, 0f);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, 1f - Mathf.Exp(-18f * deltaTime));
            AimPitch = Mathf.Lerp(AimPitch, state.Pitch, 1f - Mathf.Exp(-18f * deltaTime));
            if (eye != null)
            {
                eye.localRotation = Quaternion.Euler(AimPitch, 0f, 0f);
            }

            movement?.Reset(state.Velocity, true);
        }

        public bool TryGetNetworkId(out ushort id)
        {
            id = 0;
            return Health != null && Health.CombatantId != null && Health.CombatantId.StartsWith("p")
                && ushort.TryParse(Health.CombatantId.Substring(1), out id);
        }

        public void SetCombatants(IReadOnlyList<Health> targets)
        {
            combatants.Clear();
            if (targets == null)
            {
                return;
            }

            foreach (Health candidate in targets)
            {
                if (candidate != null && candidate != Health && !candidate.IsProp)
                {
                    combatants.Add(candidate);
                }
            }
        }

        public void Respawn(SpawnPoint spawn)
        {
            Controller.enabled = false;
            gameObject.SetActive(true);
            transform.position = spawn.Position;
            transform.rotation = Quaternion.Euler(0f, spawn.Yaw, 0f);
            Controller.enabled = true;
            Physics.SyncTransforms();
            Health.ResetHealth();
            Health.GrantSpawnProtection(2.2f);
            movement.Reset(Vector3.zero, true);
            target = null;
            targetRefresh = 0f;
            fireTimer = 0.6f + (float)random.NextDouble();
            jumpTimer = 0f;
            grenadeDecisionTimer = 4f + (float)random.NextDouble() * 4f;
            grenades?.Reset();
            foreach (WeaponModel weapon in remoteWeapons)
            {
                weapon.Refill();
            }

            remoteInput = NetInput.Empty;
            AimPitch = 0f;
            hitFlash = 0f;
            nameplate.color = Color.white;
        }

        private void FixedUpdate()
        {
            if (NetworkAvatar || !IsAlive)
            {
                return;
            }

            if (NetworkControlled)
            {
                SimulateRemotePlayer(Time.fixedDeltaTime);
                return;
            }

            targetRefresh -= Time.fixedDeltaTime;
            fireTimer -= Time.fixedDeltaTime;
            jumpTimer -= Time.fixedDeltaTime;
            grenadeDecisionTimer -= Time.fixedDeltaTime;
            grenades?.Tick(Time.fixedDeltaTime);
            hitFlash = Mathf.Max(0f, hitFlash - Time.fixedDeltaTime);
            if (targetRefresh <= 0f)
            {
                SelectTarget();
                targetRefresh = 0.35f + (float)random.NextDouble() * 0.35f;
            }

            Vector3 destination = target != null && target.IsAlive ? target.transform.position : waypoints[random.Next(waypoints.Count)];
            float distance = Vector3.Distance(transform.position, destination);
            Vector3 direction = destination - transform.position;
            direction.y = 0f;
            direction.Normalize();
            bool visible = target != null && target.IsAlive && HasLineOfSight(target);
            Vector3 moveDirection = direction;

            if (visible && distance < 22f)
            {
                float approach = distance > 13f ? 1f : distance < 8f ? -0.85f : 0.1f;
                moveDirection = direction * approach + transform.right * strafeDirection * 0.72f;
                if (random.NextDouble() < 0.012)
                {
                    strafeDirection *= -1;
                }
            }
            else if (direction.sqrMagnitude > 0.01f && random.NextDouble() < 0.02)
            {
                moveDirection += transform.right * (random.NextDouble() > 0.5f ? 0.7f : -0.7f);
            }

            MovementInput input = new MovementInput
            {
                Move = new Vector2(moveDirection.x, moveDirection.z),
                Sprint = distance > 15f,
                JumpHeld = false,
                JumpPressed = jumpTimer <= 0f && ShouldJump(moveDirection),
                SlidePressed = movement.State.Grounded && movement.HorizontalSpeed > 4f && random.NextDouble() < 0.004f
            };
            if (input.JumpPressed)
            {
                jumpTimer = 1.1f;
            }

            movement.Tick(Time.fixedDeltaTime, input, Vector3.forward, Vector3.right);
            if (movement.State.Grounded)
            {
                movement.State.Velocity.y = -1.6f;
            }

            float verticalBeforeCollision = movement.State.Velocity.y;
            Controller.Move(movement.State.Velocity * Time.fixedDeltaTime);
            bool grounded = (Controller.collisionFlags & CollisionFlags.Below) != 0 && verticalBeforeCollision <= 0.2f;
            movement.SetGrounded(grounded, verticalBeforeCollision);

            if (visible)
            {
                TryThrowGrenade(target, distance);
                AimAndFire(target);
            }

            Animate(Time.fixedDeltaTime);
            if (nameplate != null)
            {
                nameplate.color = hitFlash > 0f ? new Color(1f, 0.35f, 0.25f) : Color.white;
                nameplate.transform.rotation = Quaternion.LookRotation(Camera.main.transform.position - nameplate.transform.position);
            }

            if (world != null && !world.Contains(transform.position))
            {
                Health.TakeDamage(new DamageInfo(null, 9999f, transform.position, Vector3.down, false, "fall"));
            }
        }

        private void SimulateRemotePlayer(float deltaTime)
        {
            Controller.enabled = true;
            grenades?.Tick(deltaTime);
            foreach (WeaponModel weapon in remoteWeapons)
            {
                weapon.Tick(deltaTime);
            }

            if (remoteInput.WeaponDelta != 0)
            {
                int requested = Mathf.Clamp(remoteWeaponIndex + remoteInput.WeaponDelta, 0, remoteWeapons.Count - 1);
                if (requested != remoteWeaponIndex)
                {
                    remoteWeaponIndex = requested;
                    sounds?.Play(SoundId.Click, 0.7f);
                }
            }

            transform.rotation = Quaternion.Euler(0f, remoteInput.Yaw, 0f);
            AimPitch = remoteInput.Pitch;
            if (eye != null)
            {
                eye.localRotation = Quaternion.Euler(AimPitch, 0f, 0f);
            }

            MovementInput input = new MovementInput
            {
                Move = remoteInput.Move,
                Sprint = (remoteInput.Flags & NetInputFlags.Sprint) != 0,
                Crouch = (remoteInput.Flags & NetInputFlags.Crouch) != 0,
                JumpPressed = (remoteInput.Flags & NetInputFlags.JumpPressed) != 0,
                JumpHeld = (remoteInput.Flags & NetInputFlags.JumpHeld) != 0,
                SlidePressed = (remoteInput.Flags & NetInputFlags.SlidePressed) != 0
            };
            movement.Tick(deltaTime, input, transform.forward, transform.right);
            if (movement.State.Grounded)
            {
                movement.State.Velocity.y = -1.6f;
            }

            float verticalBeforeCollision = movement.State.Velocity.y;
            Controller.Move(movement.State.Velocity * deltaTime);
            bool grounded = (Controller.collisionFlags & CollisionFlags.Below) != 0 && verticalBeforeCollision <= 0.2f;
            movement.SetGrounded(grounded, verticalBeforeCollision);

            WeaponModel current = remoteWeapons[remoteWeaponIndex];
            if ((remoteInput.Flags & NetInputFlags.ReloadPressed) != 0 && current.StartReload())
            {
                sounds?.Play(SoundId.Reload, 0.8f);
            }

            if ((remoteInput.Flags & NetInputFlags.GrenadePressed) != 0)
            {
                ThrowRemoteGrenade();
            }

            bool wantsFire = current.Definition.Automatic
                ? (remoteInput.Flags & NetInputFlags.FireHeld) != 0
                : (remoteInput.Flags & NetInputFlags.FirePressed) != 0;
            if (wantsFire)
            {
                FireRemoteWeapon(current);
            }

            remoteInput.Flags &= ~(NetInputFlags.JumpPressed | NetInputFlags.SlidePressed | NetInputFlags.FirePressed
                | NetInputFlags.ReloadPressed | NetInputFlags.GrenadePressed);
            remoteInput.WeaponDelta = 0;
            Animate(deltaTime);
            if (world != null && !world.Contains(transform.position))
            {
                Health.TakeDamage(new DamageInfo(null, 9999f, transform.position, Vector3.down, false, "fall"));
            }
        }

        private void ThrowRemoteGrenade()
        {
            if (grenades == null || grenadeSystem == null || !grenades.TryThrow() || eye == null)
            {
                return;
            }

            Vector3 direction = Quaternion.Euler(AimPitch, remoteInput.Yaw, 0f) * Vector3.forward;
            Vector3 position = eye.position + direction * 0.65f;
            Vector3 velocity = direction * Balance.Frag.ThrowSpeed + Vector3.up * 3.8f + Velocity * 0.25f;
            grenadeSystem.Throw(Health, position, velocity);
            NetworkTelemetry.Log("grenade_thrown", $"\"playerId\":{ParseNetworkId()}");
        }

        private void FireRemoteWeapon(WeaponModel model)
        {
            if (eye == null || !model.TryFire())
            {
                if (!model.IsReloading && model.AmmoInMagazine <= 0)
                {
                    model.StartReload();
                    sounds?.Play(SoundId.Reload, 0.8f);
                }

                return;
            }

            WeaponDefinition definition = model.Definition;
            bool aiming = (remoteInput.Flags & NetInputFlags.AimHeld) != 0;
            float spread = aiming ? definition.AdsSpread : definition.HipSpread;
            if (movement.HorizontalSpeed > 8f)
            {
                spread *= 1.35f;
            }

            bool anyHit = false;
            bool headshot = false;
            ushort targetId = 0;
            Vector3 firstEnd = eye.position;
            for (int pellet = 0; pellet < Mathf.Max(1, definition.Pellets); pellet++)
            {
                Vector3 direction = Quaternion.Euler(AimPitch, remoteInput.Yaw, 0f) * Vector3.forward;
                direction += transform.right * Random.Range(-spread, spread);
                direction += transform.up * Random.Range(-spread, spread);
                direction.Normalize();
                RaycastHit[] hits = Physics.RaycastAll(eye.position, direction, definition.Range, ~0, QueryTriggerInteraction.Ignore);
                Array.Sort(hits, (left, right) => left.distance.CompareTo(right.distance));
                RaycastHit? validHit = null;
                foreach (RaycastHit candidateHit in hits)
                {
                    Health health = candidateHit.collider.GetComponentInParent<Health>();
                    if (health == Health || candidateHit.collider.transform.IsChildOf(Health.transform))
                    {
                        continue;
                    }

                    validHit = candidateHit;
                    break;
                }

                Vector3 end = validHit.HasValue ? validHit.Value.point : eye.position + direction * definition.Range;
                if (pellet == 0)
                {
                    firstEnd = end;
                }

                effects?.SpawnTracer(muzzle.position, end);
                if (!validHit.HasValue)
                {
                    continue;
                }

                RaycastHit hit = validHit.Value;
                Health target = hit.collider.GetComponentInParent<Health>();
                if (target != null && target.IsAlive)
                {
                    bool isHeadshot = target.WasHeadshot(hit.collider);
                    float damage = WeaponModel.CalculateDamage(definition, isHeadshot);
                    target.TakeDamage(new DamageInfo(Health, damage, hit.point, direction, isHeadshot, definition.Id));
                    anyHit = true;
                    headshot |= isHeadshot;
                    if (target.CombatantId != null && target.CombatantId.StartsWith("p"))
                    {
                        targetId = ParseNetworkId(target.CombatantId);
                    }
                }

                ImpactMaterial impactMaterial = target != null
                    ? ImpactMaterial.Flesh
                    : hit.collider.GetComponentInParent<ImpactSurface>()?.Surface ?? ImpactMaterial.Default;
                effects?.SpawnImpact(hit.point, hit.normal, impactMaterial);
                sounds?.PlayAt(ImpactSounds.For(impactMaterial), hit.point, 0.30f);
            }

            SoundId sound = definition.Id switch
            {
                "domaca" => SoundId.Shotgun,
                "dalekovid" => SoundId.Sniper,
                _ => SoundId.Rifle
            };
            sounds?.PlayAt(sound, muzzle.position, 0.75f);
            effects?.SpawnMuzzle(muzzle.position, Quaternion.Euler(AimPitch, remoteInput.Yaw, 0f) * Vector3.forward);
            GetNetworkSession()?.QueueHostEvent(NetEventKind.Shot, ParseNetworkId(), targetId,
                eye.position, firstEnd, remoteWeaponIndex, headshot, anyHit ? "hit" : string.Empty);
            NetworkTelemetry.Log("shot_fired",
                $"\"playerId\":{ParseNetworkId()},\"weapon\":\"{definition.Id}\",\"hit\":{anyHit.ToString().ToLowerInvariant()}");
        }

        private NetworkSession GetNetworkSession()
        {
            return grenadeSystem != null ? grenadeSystem.GetComponent<NetworkSession>() : null;
        }

        private ushort ParseNetworkId()
        {
            TryGetNetworkId(out ushort id);
            return id;
        }

        private static ushort ParseNetworkId(string combatantId)
        {
            return combatantId != null && combatantId.StartsWith("p") && ushort.TryParse(combatantId.Substring(1), out ushort id)
                ? id
                : (ushort)0;
        }

        private void SelectTarget()
        {
            Health best = null;
            float bestDistance = float.MaxValue;
            foreach (Health candidate in combatants)
            {
                if (candidate == null || !candidate.IsAlive || candidate.SpawnProtected)
                {
                    continue;
                }

                float distance = Vector3.Distance(transform.position, candidate.transform.position);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = candidate;
                }
            }

            if (best != target)
            {
                fireTimer = Mathf.Max(fireTimer, 0.75f + (1f - difficulty) * 0.6f);
            }

            target = best;
        }

        private void TryThrowGrenade(Health enemy, float distance)
        {
            if (grenadeDecisionTimer > 0f || distance < 6f || distance > 22f || enemy.SpawnProtected || random.NextDouble() > 0.018f)
            {
                return;
            }

            Vector3 aimPoint = enemy.transform.position + Vector3.up * 1.1f;
            Vector3 direction = aimPoint - eye.position;
            direction.Normalize();
            Vector3 position = eye.position + direction * 0.65f;
            Vector3 velocity = direction * 13f + Vector3.up * 4.4f;
            if (grenades != null && grenades.TryThrow())
            {
                grenadeSystem?.Throw(Health, position, velocity);
                grenadeDecisionTimer = 7f + (float)random.NextDouble() * 4f;
            }
        }

        private void AimAndFire(Health enemy)
        {
            if (eye == null || enemy == null || enemy.SpawnProtected)
            {
                return;
            }

            Vector3 enemyEye = enemy.transform.position + Vector3.up * (enemy.IsProp ? 0f : 1.25f);
            Vector3 aimPoint = enemyEye;
            float error = (1f - difficulty) * 0.9f;
            aimPoint += transform.right * Mathf.Sin(Time.time * 2.3f + animationPhase) * error;
            aimPoint += Vector3.up * Mathf.Cos(Time.time * 1.7f + animationPhase) * error * 0.5f;
            Vector3 direction = aimPoint - eye.position;
            float distance = direction.magnitude;
            direction.Normalize();
            Vector3 flat = new Vector3(direction.x, 0f, direction.z);
            if (flat.sqrMagnitude > 0.001f)
            {
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(flat), 0.22f);
            }

            if (fireTimer > 0f || distance > 42f)
            {
                return;
            }

            float spreadScale = (1.2f - difficulty) * (1f + distance / 50f) * 2.4f;
            direction += transform.right * Random.Range(-0.022f, 0.022f) * spreadScale;
            direction += transform.up * Random.Range(-0.018f, 0.018f) * spreadScale;
            direction.Normalize();
            RaycastHit[] hits = Physics.RaycastAll(eye.position, direction, 90f, ~0, QueryTriggerInteraction.Ignore);
            Array.Sort(hits, (left, right) => left.distance.CompareTo(right.distance));
            RaycastHit? firstHit = null;
            foreach (RaycastHit hit in hits)
            {
                Health hitHealth = hit.collider.GetComponentInParent<Health>();
                if (hitHealth == Health || hit.collider.transform.IsChildOf(Health.transform))
                {
                    continue;
                }

                if (hitHealth != null && hitHealth.IsAlive)
                {
                    bool headshot = hitHealth.WasHeadshot(hit.collider);
                    float damage = (9f + difficulty * 5f) * (headshot ? 1.5f : 1f);
                    hitHealth.TakeDamage(new DamageInfo(Health, damage, hit.point, direction, headshot, "balkanka"));
                }

                ImpactMaterial impactMaterial = hitHealth != null
                    ? ImpactMaterial.Flesh
                    : hit.collider.GetComponentInParent<ImpactSurface>()?.Surface ?? ImpactMaterial.Default;
                effects?.SpawnImpact(hit.point, hit.normal, impactMaterial);
                sounds?.PlayAt(ImpactSounds.For(impactMaterial), hit.point, 0.30f);
                firstHit = hit;
                break;
            }

            Vector3 end = eye.position + direction * 75f;
            if (firstHit.HasValue)
            {
                end = firstHit.Value.point;
            }

            effects?.SpawnMuzzle(muzzle.position, direction);
            effects?.SpawnTracer(muzzle.position, end);
            sounds?.PlayAt(SoundId.Rifle, muzzle.position, 0.38f);
            fireTimer = 0.3f + (float)random.NextDouble() * 0.28f + (random.NextDouble() < 0.3f ? 0.6f : 0f);
        }

        private bool HasLineOfSight(Health enemy)
        {
            if (eye == null || enemy == null)
            {
                return false;
            }

            Vector3 targetPoint = enemy.transform.position + Vector3.up * 1.2f;
            Vector3 direction = targetPoint - eye.position;
            float distance = direction.magnitude;
            RaycastHit[] hits = Physics.RaycastAll(eye.position, direction.normalized, distance, ~0, QueryTriggerInteraction.Ignore);
            Array.Sort(hits, (left, right) => left.distance.CompareTo(right.distance));
            foreach (RaycastHit hit in hits)
            {
                Health health = hit.collider.GetComponentInParent<Health>();
                if (health == Health || health == enemy)
                {
                    continue;
                }

                if (!hit.collider.transform.IsChildOf(Health.transform))
                {
                    return false;
                }
            }

            return true;
        }

        private bool ShouldJump(Vector3 direction)
        {
            if (!movement.State.Grounded || direction.sqrMagnitude < 0.01f)
            {
                return false;
            }

            Vector3 origin = transform.position + Vector3.up * 0.45f;
            return Physics.SphereCast(origin, 0.32f, direction, out _, 0.9f, ~0, QueryTriggerInteraction.Ignore);
        }

        private void Animate(float deltaTime)
        {
            animationPhase += movement.HorizontalSpeed * deltaTime * 2.1f;
            float swing = Mathf.Sin(animationPhase) * Mathf.Clamp01(movement.HorizontalSpeed / 5f) * 0.55f;
            if (leftLeg != null) leftLeg.localRotation = Quaternion.Euler(swing, 0f, 0f);
            if (rightLeg != null) rightLeg.localRotation = Quaternion.Euler(-swing, 0f, 0f);
            if (leftArm != null) leftArm.localRotation = Quaternion.Euler(-swing * 0.65f, 0f, 0f);
            if (rightArm != null) rightArm.localRotation = Quaternion.Euler(-swing * 0.35f - 0.55f, 0f, 0f);
        }

        private void LateUpdate()
        {
            if (NetworkAvatar && nameplate != null && Camera.main != null)
            {
                nameplate.transform.rotation = Quaternion.LookRotation(Camera.main.transform.position - nameplate.transform.position);
            }
        }

        private void HandleDamaged(Health source, DamageInfo damage)
        {
            hitFlash = 0.13f;
        }

        private void HandleDeath(Health source, DamageInfo damage)
        {
            effects?.SpawnBurst(transform.position + Vector3.up * 1.3f, null, 18, 3.5f);
            sounds?.PlayAt(SoundId.Death, transform.position, 0.55f);
            Controller.enabled = false;
            gameObject.SetActive(false);
        }

        private void BuildAvatar(string displayName)
        {
            Material shirt = MakeMaterial(new Color(0.12f, 0.43f, 0.40f));
            Material pants = MakeMaterial(new Color(0.12f, 0.16f, 0.22f));
            Material skin = MakeMaterial(new Color(0.72f, 0.48f, 0.31f));
            Material hair = MakeMaterial(new Color(0.12f, 0.08f, 0.05f));
            Material gun = MakeMaterial(new Color(0.10f, 0.12f, 0.14f));

            Vector3 avatarOffset = Vector3.up * 0.9f;
            GameObject torso = CreateCube("Torso", new Vector3(0f, 0.18f, 0f) + avatarOffset, new Vector3(0.68f, 0.78f, 0.38f), shirt);
            head = CreateCube("Head", new Vector3(0f, 0.86f, 0f) + avatarOffset, new Vector3(0.50f, 0.50f, 0.50f), skin).transform;
            CreateCube("Hair", new Vector3(0f, 1.10f, -0.02f) + avatarOffset, new Vector3(0.52f, 0.12f, 0.52f), hair);
            CreateCube("Eye L", new Vector3(-0.12f, 0.89f, 0.256f) + avatarOffset, new Vector3(0.07f, 0.07f, 0.02f), hair);
            CreateCube("Eye R", new Vector3(0.12f, 0.89f, 0.256f) + avatarOffset, new Vector3(0.07f, 0.07f, 0.02f), hair);
            leftArm = CreateCube("Arm L", new Vector3(-0.46f, 0.20f, 0f) + avatarOffset, new Vector3(0.18f, 0.72f, 0.22f), shirt).transform;
            rightArm = CreateCube("Arm R", new Vector3(0.46f, 0.20f, 0f) + avatarOffset, new Vector3(0.18f, 0.72f, 0.22f), shirt).transform;
            leftLeg = CreateCube("Leg L", new Vector3(-0.18f, -0.52f, 0f) + avatarOffset, new Vector3(0.24f, 0.72f, 0.28f), pants).transform;
            rightLeg = CreateCube("Leg R", new Vector3(0.18f, -0.52f, 0f) + avatarOffset, new Vector3(0.24f, 0.72f, 0.28f), pants).transform;
            CreateCube("Bot gun", new Vector3(0.44f, 0.23f, 0.48f) + avatarOffset, new Vector3(0.14f, 0.15f, 0.75f), gun);
            muzzle = CreateCube("Muzzle", new Vector3(0.44f, 0.25f, 0.90f) + avatarOffset, new Vector3(0.06f, 0.06f, 0.12f), gun).transform;
            eye = new GameObject("EyePoint").transform;
            eye.SetParent(head, false);
            eye.localPosition = new Vector3(0f, 0f, 0.28f);

            GameObject label = new GameObject("Nameplate");
            label.transform.SetParent(transform, false);
            label.transform.localPosition = new Vector3(0f, 2.42f, 0f);
            nameplate = label.AddComponent<TextMesh>();
            nameplate.text = displayName;
            nameplate.fontSize = 28;
            nameplate.characterSize = 0.055f;
            nameplate.anchor = TextAnchor.MiddleCenter;
            nameplate.alignment = TextAlignment.Center;
            nameplate.color = Color.white;
            nameplate.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            MeshRenderer labelRenderer = label.GetComponent<MeshRenderer>();
            labelRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            labelRenderer.receiveShadows = false;
        }

        private GameObject CreateCube(string label, Vector3 position, Vector3 scale, Material material)
        {
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = label;
            cube.transform.SetParent(transform, false);
            cube.transform.localPosition = position;
            cube.transform.localScale = scale;
            cube.layer = 3;
            cube.GetComponent<MeshRenderer>().sharedMaterial = material;
            return cube;
        }

        private static Material MakeMaterial(Color color)
        {
            Shader shader = Shader.Find("Standard");
            if (shader == null)
            {
                shader = Resources.Load<Material>("BalkanBlockDefaultLit")?.shader;
            }

            return new Material(shader)
            {
                name = "BB Bot Material",
                color = color,
                hideFlags = HideFlags.HideAndDontSave
            };
        }

        private void OnDestroy()
        {
            if (Health != null)
            {
                Health.Damaged -= HandleDamaged;
                Health.Died -= HandleDeath;
            }
        }
    }
}
