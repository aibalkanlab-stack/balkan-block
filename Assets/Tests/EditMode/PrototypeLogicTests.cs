using System.Linq;
using BalkanBlock.Combat;
using BalkanBlock.Core;
using BalkanBlock.Movement;
using BalkanBlock.Networking;
using BalkanBlock.World;
using NUnit.Framework;
using UnityEngine;

namespace BalkanBlock.Tests
{
    public sealed class PrototypeLogicTests
    {
        [Test]
        public void MovementReachesWalkSpeedAndStopsWithFriction()
        {
            MovementModel movement = new MovementModel();
            Tick(movement, 60, new MovementInput { Move = Vector2.up });
            Assert.That(movement.HorizontalSpeed, Is.EqualTo(movement.Settings.WalkSpeed).Within(0.02f));
            Tick(movement, 60, MovementInput.Empty);
            Assert.That(movement.HorizontalSpeed, Is.LessThan(0.02f));
        }

        [Test]
        public void SprintIsFasterThanWalk()
        {
            MovementModel walk = new MovementModel();
            MovementModel sprint = new MovementModel();
            Tick(walk, 60, new MovementInput { Move = Vector2.up });
            Tick(sprint, 60, new MovementInput { Move = Vector2.up, Sprint = true });
            Assert.That(sprint.HorizontalSpeed, Is.GreaterThan(walk.HorizontalSpeed + 2f));
        }

        [Test]
        public void SlideJumpAddsHorizontalBoostAndLeavesGround()
        {
            MovementModel movement = new MovementModel();
            movement.Reset(new Vector3(0f, 0f, 10f), true);
            movement.Tick(1f / 60f, new MovementInput { Move = Vector2.up, SlidePressed = true }, Vector3.forward, Vector3.right);
            Assert.That(movement.State.Sliding, Is.True);
            float slideSpeed = movement.HorizontalSpeed;
            movement.Tick(1f / 60f, new MovementInput { JumpPressed = true }, Vector3.forward, Vector3.right);
            Assert.That(movement.State.Grounded, Is.False);
            Assert.That(movement.State.JustJumped, Is.True);
            Assert.That(movement.HorizontalSpeed, Is.GreaterThan(slideSpeed));
            Assert.That(movement.State.Velocity.y, Is.EqualTo(movement.Settings.JumpSpeed).Within(0.01f));
        }

        [Test]
        public void GravityAndLandingAreReported()
        {
            MovementModel movement = new MovementModel();
            movement.Reset(Vector3.up * 6f, false);
            Tick(movement, 60, MovementInput.Empty);
            Assert.That(movement.State.Velocity.y, Is.LessThan(0f));
            float impactSpeed = movement.State.Velocity.y;
            movement.SetGrounded(true, impactSpeed);
            Assert.That(movement.State.LandedThisTick, Is.True);
            Assert.That(movement.State.LandingSpeed, Is.EqualTo(-impactSpeed).Within(0.01f));
        }

        [Test]
        public void WeaponReloadRespectsCooldownAndReserve()
        {
            WeaponDefinition definition = Balance.Balkanka;
            WeaponModel weapon = new WeaponModel(definition);
            Assert.That(weapon.TryFire(), Is.True);
            Assert.That(weapon.TryFire(), Is.False);
            Assert.That(weapon.StartReload(), Is.True);
            weapon.Tick(definition.ReloadDuration * 0.5f);
            Assert.That(weapon.IsReloading, Is.True);
            Assert.That(weapon.TryFire(), Is.False);
            weapon.Tick(definition.ReloadDuration);
            Assert.That(weapon.IsReloading, Is.False);
            Assert.That(weapon.AmmoInMagazine, Is.EqualTo(definition.MagazineSize));
            Assert.That(weapon.ReserveAmmo, Is.EqualTo(definition.StartingReserve - 1));
        }

        [Test]
        public void HeadshotDamageUsesWeaponMultiplier()
        {
            float body = WeaponModel.CalculateDamage(Balance.Balkanka, false);
            float head = WeaponModel.CalculateDamage(Balance.Balkanka, true);
            Assert.That(head, Is.EqualTo(body * Balance.Balkanka.HeadshotMultiplier).Within(0.001f));
            Assert.That(WeaponModel.CalculateDamage(Balance.Dalekovid, true), Is.GreaterThan(WeaponModel.CalculateDamage(Balance.Domaca, true)));
        }

        [Test]
        public void HealthTracksDamageDeathAndHealing()
        {
            GameObject actor = new GameObject("Test actor");
            try
            {
                Health health = actor.AddComponent<Health>();
                health.Configure(100f);
                int deathEvents = 0;
                health.Died += (_, _) => deathEvents++;
                Assert.That(health.TakeDamage(new DamageInfo(null, 40f, Vector3.zero, Vector3.up, false, "test")), Is.True);
                Assert.That(health.CurrentHealth, Is.EqualTo(60f));
                health.Heal(20f);
                Assert.That(health.CurrentHealth, Is.EqualTo(80f));
                health.TakeDamage(new DamageInfo(health, 10f, Vector3.zero, Vector3.up, false, "granata"));
                Assert.That(health.CurrentHealth, Is.EqualTo(70f));
                health.TakeDamage(new DamageInfo(null, 100f, Vector3.zero, Vector3.up, false, "test"));
                Assert.That(health.IsAlive, Is.False);
                Assert.That(health.TakeDamage(new DamageInfo(null, 100f, Vector3.zero, Vector3.up, false, "test")), Is.False);
                Assert.That(deathEvents, Is.EqualTo(1));
            }
            finally
            {
                Object.DestroyImmediate(actor);
            }
        }

        [Test]
        public void MatchEndsAtScoreLimitAndStopsAcceptingKills()
        {
            MatchSession session = new MatchSession(60f, 2);
            session.Register("a", "Amina");
            session.Register("b", "Milos");
            session.Start();
            session.RecordKill("a", "b", false, "balkanka");
            CombatantScore winner = null;
            session.MatchEnded += score => winner = score;
            session.RecordKill("a", "b", true, "balkanka");
            Assert.That(session.Phase, Is.EqualTo(MatchPhase.Ended));
            Assert.That(winner, Is.Not.Null);
            Assert.That(winner.Id, Is.EqualTo("a"));
            session.RecordKill("b", "a", false, "balkanka");
            Assert.That(session.GetScore("a").Kills, Is.EqualTo(2));
            Assert.That(session.GetScore("b").Deaths, Is.EqualTo(2));
        }

        [Test]
        public void GrenadeInventoryIsLimitedAndRespectsCooldown()
        {
            GrenadeModel grenades = new GrenadeModel(Balance.Frag);
            Assert.That(grenades.Count, Is.EqualTo(Balance.Frag.StartingCount));
            Assert.That(grenades.TryThrow(), Is.True);
            Assert.That(grenades.TryThrow(), Is.False);
            grenades.Tick(Balance.Frag.ThrowCooldown);
            Assert.That(grenades.TryThrow(), Is.True);
            Assert.That(grenades.Count, Is.Zero);
            Assert.That(grenades.TryThrow(), Is.False);
            grenades.Reset();
            Assert.That(grenades.Count, Is.EqualTo(Balance.Frag.StartingCount));
        }

        [Test]
        public void ExplosionDamageFallsOffWithDistance()
        {
            float center = GrenadeSystem.CalculateDamage(Balance.Frag.Damage, Balance.Frag.Radius, 0f);
            float edge = GrenadeSystem.CalculateDamage(Balance.Frag.Damage, Balance.Frag.Radius, Balance.Frag.Radius);
            Assert.That(center, Is.EqualTo(Balance.Frag.Damage));
            Assert.That(edge, Is.LessThan(center));
            Assert.That(edge, Is.GreaterThan(0f));
        }

        [Test]
        public void SettingsAreClampedAndArenaHasValidSpawns()
        {
            SettingsModel settings = new SettingsModel
            {
                Sensitivity = 99f,
                Volume = 5f,
                FieldOfView = 1f,
                QualityLevel = 9,
                FrameLimit = 999,
                ReduceMotion = true
            };
            settings.Clamp();
            Assert.That(settings.Sensitivity, Is.EqualTo(3f));
            Assert.That(settings.Volume, Is.EqualTo(1f));
            Assert.That(settings.FieldOfView, Is.EqualTo(65f));
            Assert.That(settings.QualityLevel, Is.EqualTo(2));
            Assert.That(settings.FrameLimit, Is.EqualTo(240));
            Assert.That(settings.ReduceMotion, Is.True);

            ArenaData arena = ArenaLayout.Build();
            Assert.That(arena.Spawns.Count, Is.GreaterThanOrEqualTo(8));
            Assert.That(arena.Boxes.Any(box => box.Destructible), Is.True);
            foreach (SpawnPoint spawn in arena.Spawns)
            {
                Assert.That(Mathf.Abs(spawn.Position.x), Is.LessThan(32f));
                Assert.That(Mathf.Abs(spawn.Position.z), Is.LessThan(32f));
                Assert.That(spawn.Position.y, Is.GreaterThanOrEqualTo(0f));
                foreach (VoxelBox box in arena.Boxes)
                {
                    bool horizontalOverlap = Mathf.Abs(spawn.Position.x - box.Center.x) < box.Size.x * 0.5f + 0.38f
                        && Mathf.Abs(spawn.Position.z - box.Center.z) < box.Size.z * 0.5f + 0.38f;
                    bool verticalOverlap = spawn.Position.y < box.Center.y + box.Size.y * 0.5f
                        && spawn.Position.y + 1.8f > box.Center.y - box.Size.y * 0.5f;
                    Assert.That(horizontalOverlap && verticalOverlap, Is.False, $"Spawn {spawn.Position} se preklapa sa blokom {box.Center}.");
                }
            }
        }

        [Test]
        public void NetworkRematchPacketIsEmptyAndChecksummed()
        {
            byte[] packet = NetMessages.Rematch();
            Assert.That(NetCodec.TryDecode(packet, packet.Length, out NetPacket decoded), Is.True);
            Assert.That(decoded.Type, Is.EqualTo(NetPacketType.Rematch));
            Assert.That(decoded.Reader.BaseStream.Position, Is.EqualTo(decoded.Reader.BaseStream.Length));
        }

        [Test]
        public void NetworkInputRoundTripPreservesCommands()
        {
            NetInput source = new NetInput
            {
                Sequence = 42,
                Move = new Vector2(0.5f, -1f),
                Yaw = 183.5f,
                Pitch = -22f,
                WeaponDelta = -1,
                Flags = NetInputFlags.JumpPressed | NetInputFlags.Sprint | NetInputFlags.FireHeld | NetInputFlags.AimHeld
            };
            byte[] packet = NetMessages.Input(source);
            Assert.That(NetCodec.TryDecode(packet, packet.Length, out NetPacket decoded), Is.True);
            Assert.That(decoded.Type, Is.EqualTo(NetPacketType.Input));
            NetInput result = NetMessages.ReadInput(decoded.Reader);
            Assert.That(result.Sequence, Is.EqualTo(source.Sequence));
            Assert.That(result.Move, Is.EqualTo(source.Move));
            Assert.That(result.Yaw, Is.EqualTo(source.Yaw));
            Assert.That(result.Pitch, Is.EqualTo(source.Pitch));
            Assert.That(result.WeaponDelta, Is.EqualTo(source.WeaponDelta));
            Assert.That(result.Flags, Is.EqualTo(source.Flags));
        }

        [Test]
        public void NetworkSnapshotRoundTripPreservesWorldAndEvents()
        {
            NetSnapshot source = new NetSnapshot
            {
                Tick = 77,
                EventId = 9,
                TimeRemaining = 121.5f,
                Phase = NetMatchPhase.Playing,
                DestroyedMask = new byte[] { 1, 0, 255 },
                PickupMask = 0x25
            };
            source.Players.Add(new NetPlayerState
            {
                Id = 0,
                Name = "Domacin",
                ClassId = "vojnik",
                Position = new Vector3(1f, 2f, 3f),
                Velocity = new Vector3(4f, 0f, 5f),
                Yaw = 90f,
                Pitch = 10f,
                Health = 85f,
                MaxHealth = 100f,
                Alive = true,
                WeaponIndex = 2,
                Ammo = 4,
                Reserve = 20,
                ReloadRemaining = 1.25f,
                Grenades = 1,
                Kills = 3,
                Deaths = 2,
                Coins = 8,
                Streak = 2,
                RespawnRemaining = 0f
            });
            source.Players.Add(new NetPlayerState { Id = 1, Name = "Gost", ClassId = "izvidjac", MaxHealth = 85f, Health = 85f, Alive = true });
            source.Events.Add(new NetEvent { Id = 9, Kind = NetEventKind.Kill, OwnerId = 0, TargetId = 1, Headshot = true, WeaponIndex = 2, Text = "dalekovid" });
            byte[] packet = NetMessages.Snapshot(source);
            Assert.That(NetCodec.TryDecode(packet, packet.Length, out NetPacket decoded), Is.True);
            NetSnapshot result = NetMessages.ReadSnapshot(decoded.Reader);
            Assert.That(result.Tick, Is.EqualTo(source.Tick));
            Assert.That(result.EventId, Is.EqualTo(source.EventId));
            Assert.That(result.TimeRemaining, Is.EqualTo(source.TimeRemaining));
            Assert.That(result.DestroyedMask, Is.EqualTo(source.DestroyedMask));
            Assert.That(result.PickupMask, Is.EqualTo(source.PickupMask));
            Assert.That(result.Players.Count, Is.EqualTo(2));
            Assert.That(result.Players[0].Name, Is.EqualTo("Domacin"));
            Assert.That(result.Players[0].ClassId, Is.EqualTo("vojnik"));
            Assert.That(result.Players[0].Ammo, Is.EqualTo((ushort)4));
            Assert.That(result.Events.Count, Is.EqualTo(1));
            Assert.That(result.Events[0].Kind, Is.EqualTo(NetEventKind.Kill));
            Assert.That(result.Events[0].Headshot, Is.True);
        }

        [Test]
        public void NetworkCodecRejectsTamperingAndOversizedPackets()
        {
            byte[] packet = NetMessages.Hello(new NetHello { Name = "Igrac", ClassId = "vojnik", RoomCode = "BALKAN" });
            byte[] corrupted = (byte[])packet.Clone();
            corrupted[corrupted.Length - 1] ^= 0xFF;
            Assert.That(NetCodec.TryDecode(corrupted, corrupted.Length, out _), Is.False);
            corrupted = (byte[])packet.Clone();
            corrupted[1]++;
            Assert.That(NetCodec.TryDecode(corrupted, corrupted.Length, out _), Is.False);
            Assert.That(NetCodec.TryDecode(new byte[NetLimits.MaxDatagramBytes + 1], NetLimits.MaxDatagramBytes + 1, out _), Is.False);
            Assert.That(NetCodec.TryDecode(packet, packet.Length - 1, out _), Is.False);
        }

        [Test]
        public void NetworkValidationRejectsInvalidMovementAndNames()
        {
            NetInput valid = new NetInput { Move = Vector2.right, Yaw = 0f, Pitch = 89f, Flags = NetInputFlags.FirePressed };
            Assert.That(NetValidation.IsValidInput(valid), Is.True);
            Assert.That(NetValidation.IsValidInput(new NetInput { Move = new Vector2(1.3f, 0f) }), Is.False);
            Assert.That(NetValidation.IsValidInput(new NetInput { Pitch = 90f }), Is.False);
            Assert.That(NetValidation.IsValidInput(new NetInput { Yaw = float.NaN }), Is.False);
            Assert.That(NetValidation.IsValidInput(new NetInput { Flags = (NetInputFlags)(1u << 20) }), Is.False);
            Assert.That(NetValidation.CleanName("<b>Igrac\n</b>"), Is.EqualTo("bIgrac/b"));
            Assert.That(NetValidation.CleanRoomCode(" balkan-42 "), Is.EqualTo("BALKAN42"));
            Assert.That(NetValidation.CleanRoomCode("BBU201150"), Is.EqualTo("BBU201150"));
            Assert.That(NetValidation.CleanRoomCode("ABCDEFGHIJKLM"), Is.EqualTo("ABCDEFGHIJKL"));
            Assert.That(NetValidation.CleanClassId("nepoznata"), Is.EqualTo("vojnik"));
        }

        private static void Tick(MovementModel movement, int frames, MovementInput input)
        {
            for (int i = 0; i < frames; i++)
            {
                movement.Tick(1f / 60f, input, Vector3.forward, Vector3.right);
            }
        }
    }
}
