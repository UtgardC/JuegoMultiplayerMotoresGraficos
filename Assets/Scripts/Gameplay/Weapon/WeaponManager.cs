using UnityEngine;

namespace Unity.MP_FPS
{
    public class WeaponManager : MonoBehaviour
    {
        public static WeaponManager Instance { get; private set; }

        public WeaponRegistry WeaponRegistry;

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
                $"using {lookupMode}.");
        }
    }
}
