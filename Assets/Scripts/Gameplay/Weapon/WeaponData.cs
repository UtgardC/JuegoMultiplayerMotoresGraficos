using UnityEngine;

using UnityEngine.Serialization;

namespace Unity.MP_FPS
{
    public static class WeaponIds
    {
        // Canonical mapping for the fixed arena slots: WeaponId = Slot - 1.
        public const uint Pistol = 0;
        public const uint Shotgun = 3;
        public const uint AssaultRifle = 4;
    }

    public enum WeaponType
    {
        Hitscan = 0,
        Projectile = 1,
        HitscanSpread = 2
    }

    public enum WeaponTriggerMode
    {
        SemiAutomatic = 0,
        Automatic = 1
    }

    public enum ReticleType
    {
        Cross,
        TCross,
        OpenCircular,
        CircularCross
    }

    [CreateAssetMenu(fileName = "NewWeaponData", menuName = "FPS Sample/Weapon Data")]
    public class WeaponData : ScriptableObject
    {
        [Header("Identity")]
        [Tooltip("Stable network/gameplay identifier. It must not depend on registry order.")]
        public uint WeaponId;

        [Min(1)]
        [Tooltip("Reserved numeric selection slot. Supported slots are 1-10; keyboard 0 selects slot 10.")]
        public int Slot = 1;

        public string WeaponName = "Assault Rifle";

        [Header("General")]
        public WeaponType Type = WeaponType.Hitscan;
        public WeaponTriggerMode TriggerMode = WeaponTriggerMode.Automatic;
        public ReticleType ReticleType = ReticleType.TCross;

        [Header("Firing Mechanics")]
        [Min(0f)]
        [Tooltip("Minimum time in seconds between two shots. Zero keeps the legacy value below.")]
        public float FireIntervalSeconds;

        [Tooltip("Legacy field: despite its name, existing assets store seconds. Kept until consumers migrate.")]
        public float CooldownInMs = 10f;

        [Min(0f)]
        public float Damage = 15f;

        [Header("Hitscan Properties")]
        [Min(0f)]
        [Tooltip("Max range for raycast-based weapons.")]
        public float HitscanRange = 100f;

        [Header("Arena Ammo")]
        [Min(-1)]
        [Tooltip("-1 inherits MagazineSize while legacy gameplay is still active.")]
        public int InitialAmmo = -1;

        [Min(-1)]
        [Tooltip("Ammo granted when collecting a weapon that is already owned. -1 inherits MagazineSize.")]
        public int RepeatedPickupAmmo = -1;

        [Min(-1)]
        [Tooltip("Maximum total ammo for this weapon. -1 inherits MagazineSize.")]
        public int MaxAmmo = -1;

        [Header("Legacy Magazine & Reloading")]
        public int MagazineSize = 30;
        public float ReloadTime = 2.0f; // Time in seconds

        [Header("Presentation")]
        [Tooltip("Optional owner-only viewmodel prefab. It contains arms, this weapon, its Animator and muzzle point.")]
        public WeaponViewModel FirstPersonViewModelPrefab;

        [FormerlySerializedAs("ThirdPersonVisualPrefab")]
        [Tooltip("Optional weapon-only model cached on the shared third-person hand socket.")]
        public GameObject ThirdPersonWorldModelPrefab;

        [Tooltip("Optional visual used by map pickups and dropped weapons.")]
        public GameObject PickupVisualPrefab;

        [Header("Projectile Properties")]
        [Tooltip("The ghost prefab for the projectile to be spawned.")]
        public GhostSpawner.GhostReference ProjectileGhostPrefab;

        public GhostSpawner.GhostReference ProjectileHitVfxPrefab;
        public GhostSpawner.GhostReference MuzzleFlashVfxPrefab;
        public SoundDef WeaponFireSfx;
        public SoundDef WeaponReloadSfx;

        public ProjectileBehavior Behavior = ProjectileBehavior.DirectDamage;
        public float AoeRadius = 5f;
        public float ProjectileSpeed = 30f;

        public float ResolvedFireIntervalSeconds =>
            FireIntervalSeconds > 0f ? FireIntervalSeconds : Mathf.Max(0f, CooldownInMs);

        public int ResolvedInitialAmmo =>
            InitialAmmo >= 0 ? InitialAmmo : Mathf.Max(0, MagazineSize);

        public int ResolvedRepeatedPickupAmmo =>
            RepeatedPickupAmmo >= 0 ? RepeatedPickupAmmo : Mathf.Max(0, MagazineSize);

        public int ResolvedMaxAmmo =>
            MaxAmmo >= 0 ? MaxAmmo : Mathf.Max(0, MagazineSize);

        public bool TryValidateDefinition(out string validationError)
        {
            if (string.IsNullOrWhiteSpace(WeaponName))
            {
                validationError = "WeaponName cannot be empty.";
                return false;
            }

            if (Slot is < 1 or > WeaponRegistry.MaxSupportedSlots)
            {
                validationError =
                    $"Slot {Slot} is outside the supported 1-{WeaponRegistry.MaxSupportedSlots} range.";
                return false;
            }

            if (ResolvedFireIntervalSeconds <= 0f)
            {
                validationError = "Fire interval must be greater than zero.";
                return false;
            }

            if (Damage < 0f)
            {
                validationError = "Damage cannot be negative.";
                return false;
            }

            if ((Type == WeaponType.Hitscan || Type == WeaponType.HitscanSpread) &&
                HitscanRange <= 0f)
            {
                validationError = "Hitscan weapons require a positive range.";
                return false;
            }

            if (ResolvedInitialAmmo < 0 ||
                ResolvedRepeatedPickupAmmo < 0 ||
                ResolvedMaxAmmo < 0)
            {
                validationError = "Resolved ammo values cannot be negative.";
                return false;
            }

            if (ResolvedInitialAmmo > ResolvedMaxAmmo)
            {
                validationError =
                    $"Initial ammo {ResolvedInitialAmmo} exceeds max ammo {ResolvedMaxAmmo}.";
                return false;
            }

            if (FirstPersonViewModelPrefab != null &&
                !FirstPersonViewModelPrefab.TryValidateContract(out string viewModelError))
            {
                validationError = $"First-person viewmodel is invalid: {viewModelError}";
                return false;
            }

            validationError = string.Empty;
            return true;
        }
    }

    public enum ProjectileBehavior
    {
        DirectDamage,
        AreaOfEffect
    }
}
