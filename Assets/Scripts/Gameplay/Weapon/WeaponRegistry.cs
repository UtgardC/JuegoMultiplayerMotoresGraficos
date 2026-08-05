using System.Collections.Generic;
using UnityEngine;

namespace Unity.MP_FPS
{
    [CreateAssetMenu(fileName = "WeaponRegistry", menuName = "FPS Sample/Weapon Registry")]
    public class WeaponRegistry : ScriptableObject
    {
        public const int MaxSupportedSlots = 10;
        public const float MinWeaponSlotHorizontalPadding = 5f;

        [Header("Slot Configuration")]
        [Range(1, MaxSupportedSlots)]
        [Tooltip("Numeric slots enabled for this game build. Keyboard 0 selects slot 10.")]
        public int ActiveWeaponSlotCount = MaxSupportedSlots;

        [Header("Weapon Switching")]
        [Min(0f)]
        [Tooltip("Seconds after an accepted weapon change during which shooting is blocked. Zero disables the lockout.")]
        public float WeaponSwitchLockoutSeconds = 0.2f;

        [Header("Weapon Slot HUD")]
        [Range(0f, 1f)]
        [Tooltip("Opacity of slots the player has not acquired.")]
        public float UnavailableWeaponSlotOpacity = 0.2f;

        [Tooltip("Tint of the frame, icon and number for unavailable slots.")]
        public Color UnavailableWeaponSlotColor = Color.gray;

        [Range(0f, 1f)]
        [Tooltip("Opacity of acquired weapon slots.")]
        public float AvailableWeaponSlotOpacity = 0.4f;

        [Tooltip("Tint of the frame, icon and number for acquired weapon slots.")]
        public Color AvailableWeaponSlotColor = Color.white;

        [Min(MinWeaponSlotHorizontalPadding)]
        [Tooltip("Space between the frame, icon and slot number. Kept at 5 px or greater.")]
        public float WeaponSlotHorizontalPadding = MinWeaponSlotHorizontalPadding;

        [Header("Weapon Pickup Presentation")]
        [Min(0f)]
        [Tooltip("Brightness pulse cycles per second. Zero disables animation.")]
        public float WeaponPickupPulseCyclesPerSecond = 0.75f;

        [Range(0f, 2f)]
        [Tooltip("Lowest brightness multiplier used by map weapon pickups.")]
        public float WeaponPickupPulseMinBrightness = 0.7f;

        [Range(0f, 2f)]
        [Tooltip("Highest brightness multiplier used by map weapon pickups.")]
        public float WeaponPickupPulseMaxBrightness = 1f;

        [Header("Development Validation")]
        [Tooltip("Editor/Development Build only: grants every registered weapon in an active slot at spawn. This takes priority over the single-weapon seed below.")]
        public bool EnableDevelopmentGrantAllWeapons;

        [Tooltip("Editor/Development Build only: grants one extra owned weapon at spawn to validate slot switching. Ignored while Grant All Weapons is enabled.")]
        public bool EnableDevelopmentOwnedWeaponSeed;

        [Range(1, MaxSupportedSlots)]
        public int DevelopmentOwnedWeaponSeedSlot = 1;

        public List<WeaponData> Weapons = new();

        public int ResolvedActiveWeaponSlotCount =>
            Mathf.Clamp(ActiveWeaponSlotCount, 1, MaxSupportedSlots);

        public float ResolvedWeaponSwitchLockoutSeconds =>
            Mathf.Max(0f, WeaponSwitchLockoutSeconds);

        public float ResolvedUnavailableWeaponSlotOpacity =>
            Mathf.Clamp01(UnavailableWeaponSlotOpacity);

        public float ResolvedAvailableWeaponSlotOpacity =>
            Mathf.Clamp01(AvailableWeaponSlotOpacity);

        public float ResolvedWeaponSlotHorizontalPadding =>
            Mathf.Max(MinWeaponSlotHorizontalPadding, WeaponSlotHorizontalPadding);

        public float ResolvedWeaponPickupPulseCyclesPerSecond =>
            Mathf.Max(0f, WeaponPickupPulseCyclesPerSecond);

        public float ResolvedWeaponPickupPulseMinBrightness =>
            Mathf.Clamp(WeaponPickupPulseMinBrightness, 0f, 2f);

        public float ResolvedWeaponPickupPulseMaxBrightness =>
            Mathf.Max(
                ResolvedWeaponPickupPulseMinBrightness,
                Mathf.Clamp(WeaponPickupPulseMaxBrightness, 0f, 2f));

        public bool IsWeaponSlotActive(int slot) =>
            slot >= 1 && slot <= ResolvedActiveWeaponSlotCount;

        public bool UsesStableIds
        {
            get
            {
                if (Weapons == null || Weapons.Count <= 1)
                {
                    return true;
                }

                // Old registries predate WeaponId and deserialize every entry as zero.
                // Any non-zero value signals the stable-ID schema.
                for (int i = 0; i < Weapons.Count; i++)
                {
                    if (Weapons[i] != null && Weapons[i].WeaponId != 0)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        public WeaponData GetWeaponData(uint weaponID)
        {
            TryGetWeaponData(weaponID, out WeaponData weaponData);
            return weaponData;
        }

        public bool TryGetWeaponData(uint weaponId, out WeaponData weaponData)
        {
            weaponData = null;
            if (Weapons == null)
            {
                return false;
            }

            if (UsesStableIds)
            {
                for (int i = 0; i < Weapons.Count; i++)
                {
                    WeaponData candidate = Weapons[i];
                    if (candidate != null && candidate.WeaponId == weaponId)
                    {
                        weaponData = candidate;
                        return true;
                    }
                }

                return false;
            }

            // Compatibility path for registry assets created before WeaponId existed.
            if (weaponId < Weapons.Count)
            {
                weaponData = Weapons[(int)weaponId];
            }

            return weaponData != null;
        }

        public bool TryGetWeaponDataBySlot(int slot, out WeaponData weaponData)
        {
            weaponData = null;
            if (Weapons == null)
            {
                return false;
            }

            for (int i = 0; i < Weapons.Count; i++)
            {
                WeaponData candidate = Weapons[i];
                if (candidate != null && candidate.Slot == slot)
                {
                    weaponData = candidate;
                    return true;
                }
            }

            return false;
        }

        public bool TryValidateDefinitions(out string validationError)
        {
            if (ActiveWeaponSlotCount is < 1 or > MaxSupportedSlots)
            {
                validationError =
                    $"Active weapon slot count {ActiveWeaponSlotCount} is outside the supported " +
                    $"1-{MaxSupportedSlots} range.";
                return false;
            }

            if (WeaponSwitchLockoutSeconds < 0f)
            {
                validationError = "Weapon switch lockout cannot be negative.";
                return false;
            }

            if (UnavailableWeaponSlotOpacity is < 0f or > 1f ||
                AvailableWeaponSlotOpacity is < 0f or > 1f)
            {
                validationError = "Weapon slot HUD opacities must stay between zero and one.";
                return false;
            }

            if (WeaponSlotHorizontalPadding < MinWeaponSlotHorizontalPadding)
            {
                validationError =
                    $"Weapon slot HUD padding cannot be lower than " +
                    $"{MinWeaponSlotHorizontalPadding} px.";
                return false;
            }

            if (WeaponPickupPulseCyclesPerSecond < 0f ||
                WeaponPickupPulseMinBrightness is < 0f or > 2f ||
                WeaponPickupPulseMaxBrightness is < 0f or > 2f ||
                WeaponPickupPulseMinBrightness > WeaponPickupPulseMaxBrightness)
            {
                validationError =
                    "Weapon pickup pulse requires a non-negative speed, brightness values " +
                    "between zero and two, and min brightness not greater than max brightness.";
                return false;
            }

            if (Weapons == null || Weapons.Count == 0)
            {
                validationError = "The weapon registry is empty.";
                return false;
            }

            var ids = new HashSet<uint>();
            var slots = new HashSet<int>();
            bool validateStableKeys = UsesStableIds;

            for (int i = 0; i < Weapons.Count; i++)
            {
                WeaponData weapon = Weapons[i];
                if (weapon == null)
                {
                    validationError = $"Registry entry {i} is null.";
                    return false;
                }

                if (!weapon.TryValidateDefinition(out string weaponError))
                {
                    validationError = $"{weapon.name}: {weaponError}";
                    return false;
                }

                if (validateStableKeys && !ids.Add(weapon.WeaponId))
                {
                    validationError = $"Duplicate WeaponId {weapon.WeaponId}.";
                    return false;
                }

                if (validateStableKeys && !slots.Add(weapon.Slot))
                {
                    validationError = $"Duplicate weapon slot {weapon.Slot}.";
                    return false;
                }
            }

            if (!EnableDevelopmentGrantAllWeapons && EnableDevelopmentOwnedWeaponSeed)
            {
                if (!IsWeaponSlotActive(DevelopmentOwnedWeaponSeedSlot))
                {
                    validationError =
                        $"Development seed slot {DevelopmentOwnedWeaponSeedSlot} is outside the " +
                        $"active 1-{ResolvedActiveWeaponSlotCount} range.";
                    return false;
                }

                if (!TryGetWeaponDataBySlot(
                        DevelopmentOwnedWeaponSeedSlot,
                        out WeaponData developmentWeapon))
                {
                    validationError =
                        $"Development seed slot {DevelopmentOwnedWeaponSeedSlot} has no registered weapon.";
                    return false;
                }
            }

            validationError = string.Empty;
            return true;
        }
    }
}
