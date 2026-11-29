using System;
using System.Collections.Generic;
using UnityEngine;

namespace BalkanBlock.Combat
{
    [Serializable]
    public sealed class WeaponDefinition
    {
        public string Id;
        public string DisplayName;
        public bool Automatic;
        public float Damage = 24f;
        public float HeadshotMultiplier = 1.85f;
        public float Range = 120f;
        public float FireInterval = 0.105f;
        public int MagazineSize = 30;
        public int StartingReserve = 120;
        public float ReloadDuration = 1.75f;
        public float HipSpread = 0.018f;
        public float AdsSpread = 0.005f;
        public float RecoilPitch = 0.021f;
        public float RecoilYaw = 0.006f;
        public float VisualRecoil = 0.18f;
        public int Pellets = 1;
    }

    [Serializable]
    public sealed class ClassDefinition
    {
        public string Id;
        public string DisplayName;
        public string Description;
        public float MaxHealth = 100f;
        public float MoveSpeedMultiplier = 1f;
        public float JumpMultiplier = 1f;
        public string PrimaryWeaponId = "balkanka";
    }

    public sealed class GrenadeDefinition
    {
        public string Id;
        public string DisplayName;
        public float Damage = 110f;
        public float Radius = 6.5f;
        public float Fuse = 2.25f;
        public float ThrowSpeed = 15f;
        public float ThrowCooldown = 0.85f;
        public int StartingCount = 2;
    }

    public sealed class GrenadeModel
    {
        public GrenadeDefinition Definition { get; }
        public int Count { get; private set; }
        public float Cooldown { get; private set; }

        public GrenadeModel(GrenadeDefinition definition)
        {
            Definition = definition;
            Count = definition.StartingCount;
        }

        public void Tick(float deltaTime)
        {
            Cooldown = Mathf.Max(0f, Cooldown - Mathf.Max(0f, deltaTime));
        }

        public bool TryThrow()
        {
            if (Count <= 0 || Cooldown > 0f)
            {
                return false;
            }

            Count--;
            Cooldown = Definition.ThrowCooldown;
            return true;
        }

        public void Reset()
        {
            Count = Definition.StartingCount;
            Cooldown = 0f;
        }

        public void Add(int amount)
        {
            Count = Mathf.Min(Definition.StartingCount * 2, Count + Mathf.Max(0, amount));
        }

        public void ApplyAuthorityState(int count)
        {
            Count = Mathf.Clamp(count, 0, Definition.StartingCount * 2);
        }
    }

    public sealed class WeaponModel
    {
        public WeaponDefinition Definition { get; }
        public int AmmoInMagazine { get; private set; }
        public int ReserveAmmo { get; private set; }
        public float FireCooldown { get; private set; }
        public float ReloadRemaining { get; private set; }
        public bool IsReloading => ReloadRemaining > 0f;

        public WeaponModel(WeaponDefinition definition)
        {
            Definition = definition;
            AmmoInMagazine = definition.MagazineSize;
            ReserveAmmo = definition.StartingReserve;
        }

        public void Tick(float deltaTime)
        {
            FireCooldown = Mathf.Max(0f, FireCooldown - deltaTime);
            if (!IsReloading)
            {
                return;
            }

            ReloadRemaining = Mathf.Max(0f, ReloadRemaining - deltaTime);
            if (ReloadRemaining <= 0f)
            {
                int needed = Definition.MagazineSize - AmmoInMagazine;
                int loaded = Mathf.Min(needed, ReserveAmmo);
                AmmoInMagazine += loaded;
                ReserveAmmo -= loaded;
            }
        }

        public bool CanFire => !IsReloading && FireCooldown <= 0f && AmmoInMagazine > 0;

        public bool TryFire()
        {
            if (!CanFire)
            {
                return false;
            }

            AmmoInMagazine--;
            FireCooldown = Definition.FireInterval;
            return true;
        }

        public bool StartReload()
        {
            if (IsReloading || AmmoInMagazine >= Definition.MagazineSize || ReserveAmmo <= 0)
            {
                return false;
            }

            ReloadRemaining = Definition.ReloadDuration;
            return true;
        }

        public void Refill()
        {
            AmmoInMagazine = Definition.MagazineSize;
            ReserveAmmo = Definition.StartingReserve;
            FireCooldown = 0f;
            ReloadRemaining = 0f;
        }

        public void AddReserve(int amount)
        {
            ReserveAmmo = Mathf.Min(Definition.StartingReserve * 2, ReserveAmmo + Mathf.Max(0, amount));
        }

        public void ApplyAuthorityState(int ammo, int reserve, float reloadRemaining)
        {
            AmmoInMagazine = Mathf.Clamp(ammo, 0, Definition.MagazineSize);
            ReserveAmmo = Mathf.Clamp(reserve, 0, Definition.StartingReserve * 2);
            ReloadRemaining = Mathf.Clamp(reloadRemaining, 0f, Definition.ReloadDuration);
            FireCooldown = 0f;
        }

        public static float CalculateDamage(WeaponDefinition definition, bool headshot)
        {
            return definition.Damage * (headshot ? definition.HeadshotMultiplier : 1f);
        }
    }

    public static class Balance
    {
        public static readonly WeaponDefinition Balkanka = new WeaponDefinition
        {
            Id = "balkanka",
            DisplayName = "BALKANKA-12",
            Automatic = true,
            Damage = 24f,
            HeadshotMultiplier = 1.85f,
            Range = 140f,
            FireInterval = 0.105f,
            MagazineSize = 30,
            StartingReserve = 120,
            ReloadDuration = 1.75f,
            HipSpread = 0.014f,
            AdsSpread = 0.004f,
            RecoilPitch = 0.018f,
            RecoilYaw = 0.0045f,
            VisualRecoil = 0.16f,
            Pellets = 1
        };

        public static readonly WeaponDefinition Domaca = new WeaponDefinition
        {
            Id = "domaca",
            DisplayName = "DOMAĆICA",
            Automatic = false,
            Damage = 15f,
            HeadshotMultiplier = 1.5f,
            Range = 42f,
            FireInterval = 0.72f,
            MagazineSize = 6,
            StartingReserve = 36,
            ReloadDuration = 2.15f,
            HipSpread = 0.065f,
            AdsSpread = 0.045f,
            RecoilPitch = 0.065f,
            RecoilYaw = 0.012f,
            VisualRecoil = 0.28f,
            Pellets = 8
        };

        public static readonly WeaponDefinition Dalekovid = new WeaponDefinition
        {
            Id = "dalekovid",
            DisplayName = "DALEKOVID",
            Automatic = false,
            Damage = 82f,
            HeadshotMultiplier = 1.75f,
            Range = 240f,
            FireInterval = 1.18f,
            MagazineSize = 5,
            StartingReserve = 25,
            ReloadDuration = 2.5f,
            HipSpread = 0.035f,
            AdsSpread = 0.0007f,
            RecoilPitch = 0.075f,
            RecoilYaw = 0.008f,
            VisualRecoil = 0.30f,
            Pellets = 1
        };

        private static readonly WeaponDefinition[] WeaponList = { Balkanka, Domaca, Dalekovid };

        public static IReadOnlyList<WeaponDefinition> Weapons => WeaponList;

        public static readonly GrenadeDefinition Frag = new GrenadeDefinition
        {
            Id = "granata",
            DisplayName = "GRANATA",
            Damage = 112f,
            Radius = 6.5f,
            Fuse = 2.25f,
            ThrowSpeed = 15f,
            ThrowCooldown = 0.85f,
            StartingCount = 2
        };

        public static readonly ClassDefinition Soldier = new ClassDefinition
        {
            Id = "vojnik",
            DisplayName = "VOJNIK",
            Description = "Balansirana brzina, automat i puna zaštita.",
            MaxHealth = 100f,
            MoveSpeedMultiplier = 1f,
            PrimaryWeaponId = Balkanka.Id
        };

        public static readonly ClassDefinition Scout = new ClassDefinition
        {
            Id = "izvidjac",
            DisplayName = "IZVIĐAČ",
            Description = "Brži skok, manji kadar, brži korak.",
            MaxHealth = 85f,
            MoveSpeedMultiplier = 1.1f,
            JumpMultiplier = 1.06f,
            PrimaryWeaponId = Domaca.Id
        };

        public static readonly ClassDefinition Guardian = new ClassDefinition
        {
            Id = "zastitnik",
            DisplayName = "ZAŠTITNIK",
            Description = "Više zdravlja, sporiji korak, teška puška.",
            MaxHealth = 125f,
            MoveSpeedMultiplier = 0.9f,
            JumpMultiplier = 0.96f,
            PrimaryWeaponId = Dalekovid.Id
        };

        private static readonly ClassDefinition[] ClassList = { Soldier, Scout, Guardian };

        public static IReadOnlyList<ClassDefinition> Classes => ClassList;

        public static int GetWeaponIndex(string id)
        {
            for (int i = 0; i < WeaponList.Length; i++)
            {
                if (WeaponList[i].Id == id)
                {
                    return i;
                }
            }

            return 0;
        }

        public static int GetClassIndex(ClassDefinition definition)
        {
            for (int i = 0; i < ClassList.Length; i++)
            {
                if (ClassList[i] == definition)
                {
                    return i;
                }
            }

            return 0;
        }

        public static WeaponDefinition GetWeapon(string id)
        {
            foreach (WeaponDefinition weapon in Weapons)
            {
                if (weapon.Id == id)
                {
                    return weapon;
                }
            }

            return Balkanka;
        }
    }
}
