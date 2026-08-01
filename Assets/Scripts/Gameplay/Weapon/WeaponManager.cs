using UnityEngine;

namespace Unity.MP_FPS
{
    [ResetOnPlayMode(resetMethod: "ResetStaticState")]
    public class WeaponManager : MonoBehaviour
    {
        public static WeaponManager Instance { get; private set; }

        public WeaponRegistry WeaponRegistry;

        public static int ActiveWeaponSlotCount =>
            Instance != null && Instance.WeaponRegistry != null
                ? Instance.WeaponRegistry.ResolvedActiveWeaponSlotCount
                : Unity.MP_FPS.WeaponRegistry.MaxSupportedSlots;

        public static bool IsWeaponSlotActive(int slot) =>
            slot >= 1 && slot <= ActiveWeaponSlotCount;

        private static void ResetStaticState()
        {
            Instance = null;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;

            if (WeaponRegistry == null)
            {
                Debug.LogError("[WeaponRegistry] WeaponManager has no registry assigned.", this);
                return;
            }

            if (!WeaponRegistry.TryValidateDefinitions(out string validationError))
            {
                Debug.LogError($"[WeaponRegistry] Invalid definition: {validationError}", WeaponRegistry);
                return;
            }

            string lookupMode = WeaponRegistry.UsesStableIds ? "stable IDs" : "legacy list indexes";
            Debug.Log(
                $"[WeaponRegistry] Loaded {WeaponRegistry.Weapons.Count} weapon definitions " +
                $"using {lookupMode}. Active slots=1-{WeaponRegistry.ResolvedActiveWeaponSlotCount} " +
                "(keyboard 0 selects slot 10).");
        }
    }
}
