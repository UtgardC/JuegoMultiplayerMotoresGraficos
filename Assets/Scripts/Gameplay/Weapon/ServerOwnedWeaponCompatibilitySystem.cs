using Unity.Entities;
using Unity.NetCode;

namespace Unity.MP_FPS
{
    internal static class OwnedWeaponStateUtility
    {
        public static bool TryGetOwnedWeaponBySlot(
            DynamicBuffer<PlayerGhost.OwnedWeaponState> ownedWeapons,
            int slot,
            out PlayerGhost.OwnedWeaponState ownedWeapon)
        {
            for (int i = 0; i < ownedWeapons.Length; i++)
            {
                if (ownedWeapons[i].Slot != slot)
                {
                    continue;
                }

                ownedWeapon = ownedWeapons[i];
                return true;
            }

            ownedWeapon = default;
            return false;
        }

        public static bool TryGetAmmo(
            DynamicBuffer<PlayerGhost.OwnedWeaponState> ownedWeapons,
            uint weaponId,
            out int ammo)
        {
            for (int i = 0; i < ownedWeapons.Length; i++)
            {
                if (ownedWeapons[i].WeaponId != weaponId)
                {
                    continue;
                }

                ammo = ownedWeapons[i].Ammo;
                return true;
            }

            ammo = 0;
            return false;
        }

        public static bool TrySetAmmo(
            DynamicBuffer<PlayerGhost.OwnedWeaponState> ownedWeapons,
            uint weaponId,
            int ammo)
        {
            for (int i = 0; i < ownedWeapons.Length; i++)
            {
                PlayerGhost.OwnedWeaponState entry = ownedWeapons[i];
                if (entry.WeaponId != weaponId)
                {
                    continue;
                }

                entry.Ammo = ammo < 0 ? 0 : ammo;
                ownedWeapons[i] = entry;
                return true;
            }

            return false;
        }

        public static bool TryConsumeAmmo(
            DynamicBuffer<PlayerGhost.OwnedWeaponState> ownedWeapons,
            uint weaponId,
            out int remainingAmmo)
        {
            for (int i = 0; i < ownedWeapons.Length; i++)
            {
                PlayerGhost.OwnedWeaponState entry = ownedWeapons[i];
                if (entry.WeaponId != weaponId)
                {
                    continue;
                }

                if (entry.Ammo <= 0)
                {
                    entry.Ammo = 0;
                    ownedWeapons[i] = entry;
                    remainingAmmo = 0;
                    return false;
                }

                entry.Ammo--;
                ownedWeapons[i] = entry;
                remainingAmmo = entry.Ammo;
                return true;
            }

            remainingAmmo = 0;
            return false;
        }
    }

    /// <summary>
    /// Temporary migration bridge for legacy presentation consumers. F7.4 makes
    /// the owned-weapon buffer authoritative and mirrors its equipped ID and ammo
    /// into PredictedPlayerGhost until the remaining consumers are migrated.
    /// </summary>
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(PredictedSimulationSystemGroup))]
    [UpdateAfter(typeof(ServerPlayerMovementSystem))]
    public partial struct ServerOwnedWeaponCompatibilitySystem : ISystem
    {
        public void OnUpdate(ref SystemState state)
        {
            foreach (var (predictedPlayer, equippedWeapon, playerEntity) in
                     SystemAPI.Query<
                         RefRW<PredictedPlayerGhost>,
                         RefRO<PlayerGhost.EquippedWeaponState>>()
                         .WithEntityAccess())
            {
                DynamicBuffer<PlayerGhost.OwnedWeaponState> ownedWeapons =
                    SystemAPI.GetBuffer<PlayerGhost.OwnedWeaponState>(playerEntity);

                uint equippedWeaponId = equippedWeapon.ValueRO.EquippedWeaponId;
                predictedPlayer.ValueRW.EquippedWeaponID = equippedWeaponId;
                predictedPlayer.ValueRW.CurrentAmmo =
                    OwnedWeaponStateUtility.TryGetAmmo(
                        ownedWeapons,
                        equippedWeaponId,
                        out int equippedAmmo)
                        ? equippedAmmo
                        : 0;
            }
        }
    }
}
