using UnityEngine;

using UnityEngine.Serialization;

namespace Unity.MP_FPS
{
    public static class WeaponIds
    {
        // Canonical mapping for the fixed arena slots: WeaponId = Slot - 1.
        public const uint Pistol = 0;
        public const uint SubmachineGun = 1;
        public const uint Shotgun = 2;
        public const uint AssaultRifle = 3;
        public const uint Sniper = 4;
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
        [Tooltip("Minimum time in seconds between two shots.")]
        public float FireIntervalSeconds;

        [Min(0f)]
        public float Damage = 15f;

        [Header("Hitscan Properties")]
        [Min(0f)]
        [Tooltip("Max range for raycast-based weapons.")]
        public float HitscanRange = 100f;

        [Header("Arena Ammo")]
        [Min(0)]
        [Tooltip("Total ammo granted the first time this weapon is acquired.")]
        public int InitialAmmo = 30;

        [Min(0)]
        [Tooltip("Ammo granted when collecting a weapon that is already owned.")]
        public int RepeatedPickupAmmo = 30;

        [Min(0)]
        [Tooltip("Maximum total ammo the player can carry for this weapon.")]
        public int MaxAmmo = 90;

        [Header("Presentation")]
        [Tooltip("Sprite displayed in the persistent weapon-slot HUD.")]
        public Sprite HudIcon;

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

        public ProjectileBehavior Behavior = ProjectileBehavior.DirectDamage;
        public float AoeRadius = 5f;
        public float ProjectileSpeed = 30f;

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

            if (FireIntervalSeconds <= 0f)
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

            if (InitialAmmo < 0 || RepeatedPickupAmmo < 0 || MaxAmmo < 0)
            {
                validationError = "Ammo values cannot be negative.";
                return false;
            }

            if (InitialAmmo > MaxAmmo)
            {
                validationError =
                    $"Initial ammo {InitialAmmo} exceeds max ammo {MaxAmmo}.";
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
