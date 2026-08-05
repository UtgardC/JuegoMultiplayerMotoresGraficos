using UnityEngine;
using System;
using Gameplay.Leaderboard;
using Unity.Burst;
using Unity.CharacterController;
using Unity.Collections;
using Unity.Entities;
using Unity.NetCode;
using Unity.Physics;
using Unity.Mathematics;
using Random = Unity.Mathematics.Random;
using Unity.Transforms;
using Collider = UnityEngine.Collider;

namespace Unity.MP_FPS
{
    /// <summary>
    /// Processes client join requests and spawns a character for each client.
    /// </summary>
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    //[UpdateInGroup(typeof(SimulationSystemGroup))]  //Default, no explicit declaration is needed;
    [BurstCompile]
    public partial struct ServerGameSystem : ISystem
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Init()
        {
            _overlapColliders = new Collider[16];
        }
        
        private static Collider[] _overlapColliders = new Collider[16];
        private ComponentLookup<JoinedClient> _joinedClientLookup;
        private uint _queuedRematchRestartSequence;
        private uint _acknowledgedRematchRestartSequence;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<PlayerEntityPrefabs>();
            state.RequireForUpdate<PhysicsWorldSingleton>();
            state.RequireForUpdate<NetworkStreamDriver>();
            state.RequireForUpdate<ClientsMap>();

            Entity randomEntity = state.EntityManager.CreateEntity();
            state.EntityManager.AddComponentData(randomEntity, new FixedRandom
            {
                Random = Random.CreateFromIndex((uint)DateTime.Now.Millisecond),
            });

            var mapSingleton = state.EntityManager.CreateSingletonBuffer<ClientsMap>();
            state.EntityManager.GetBuffer<ClientsMap>(mapSingleton).Add(default); //The server NetworkId is 0
            _joinedClientLookup = state.GetComponentLookup<JoinedClient>();
        }

        [BurstDiscard]
        public void OnUpdate(ref SystemState state)
        {
            _joinedClientLookup.Update(ref state);

            var ecb = SystemAPI.GetSingletonRW<BeginSimulationEntityCommandBufferSystem.Singleton>()
                .ValueRW.CreateCommandBuffer(state.WorldUnmanaged);

            var clientsMap = SystemAPI.GetSingletonBuffer<ClientsMap>();
            var connectionEventsForTick = SystemAPI.GetSingleton<NetworkStreamDriver>().ConnectionEventsForTick;
            RefreshClientsMap(ref state, ecb, clientsMap, connectionEventsForTick);

            if (!SystemAPI.TryGetSingleton(out PlayerEntityPrefabs _))
            {
                return;
            }

            if (SystemAPI.HasSingleton<DisableCharacterDynamicContacts>())
            {
                state.EntityManager.DestroyEntity(SystemAPI.GetSingletonEntity<DisableCharacterDynamicContacts>());
            }

            HandleJoinRequests(ref state, ecb);
            HandleRematchVoteRequests(ref state, ecb);
            HandleRematchPlayerLifecycleReset(ref state, ecb);
            if (LeaderboardManager.ServerInstance?.IsMatchFinished != true)
            {
                HandleWeaponPickups(ref state);
                HandleDeathZones(ref state);
                HandlePlayerDeathAndRespawn(ref state, ecb);
            }
        }

        private void HandleWeaponPickups(ref SystemState state)
        {
            if (WeaponManager.Instance == null || WeaponManager.Instance.WeaponRegistry == null)
            {
                return;
            }

            WeaponRegistry weaponRegistry = WeaponManager.Instance.WeaponRegistry;
            LeaderboardManager leaderboard = LeaderboardManager.ServerInstance;
            float deltaTime = SystemAPI.Time.DeltaTime;
            var pickups = WeaponPickupSpawnPoint.ActiveSpawnPoints;

            // Pickups are the outer loop deliberately: once one player wins the
            // authoritative overlap, Available flips immediately and no second
            // player can consume the same pickup during this server update.
            for (int pickupIndex = 0; pickupIndex < pickups.Count; pickupIndex++)
            {
                WeaponPickupSpawnPoint pickup = pickups[pickupIndex];
                if (pickup == null ||
                    pickup.WeaponId == WeaponPickupSpawnPoint.InvalidWeaponId)
                {
                    continue;
                }

                WeaponData weaponData = weaponRegistry.GetWeaponData(pickup.WeaponId);
                if (weaponData == null || !weaponRegistry.IsWeaponSlotActive(weaponData.Slot))
                {
                    continue;
                }

                if (!pickup.HasPublishedState &&
                    leaderboard != null &&
                    leaderboard.TryPublishWeaponPickupState(
                        pickup.PickupId,
                        pickup.WeaponId,
                        pickup.Available ? (byte)1 : (byte)0))
                {
                    pickup.MarkStatePublished();
                }

                if (!pickup.Available)
                {
                    pickup.TickRespawn(deltaTime);

                    if (pickup.RespawnRemainingSeconds > 0f)
                    {
                        continue;
                    }

                    // A pickup never reappears underneath a player. Once its
                    // timer expires, the volume must become empty before the
                    // server publishes it as available again.
                    bool hasLivingPlayerInside = false;
                    foreach (var playerGhost in SystemAPI.Query<RefRO<PredictedPlayerGhost>>())
                    {
                        if (playerGhost.ValueRO.CurrentHealth > 0f &&
                            pickup.ContainsWorldPoint(
                                (Vector3)playerGhost.ValueRO.ControllerState.CurrentPosition))
                        {
                            hasLivingPlayerInside = true;
                            break;
                        }
                    }

                    if (hasLivingPlayerInside)
                    {
                        continue;
                    }

                    pickup.MakeAvailableFromServer();
                    if (leaderboard != null &&
                        leaderboard.TryPublishWeaponPickupState(
                            pickup.PickupId,
                            pickup.WeaponId,
                            1))
                    {
                        pickup.MarkStatePublished();
                    }

                    Debug.Log(
                        $"[Server][WeaponPickupRespawn] id={pickup.PickupId}, " +
                        $"weapon={weaponData.WeaponId}, available=1.");
                }

                foreach (var (playerGhost, equippedWeapon, ghostOwner, ownedWeapons) in
                         SystemAPI.Query<RefRW<PredictedPlayerGhost>,
                             RefRW<PlayerGhost.EquippedWeaponState>,
                             RefRO<GhostOwner>,
                             DynamicBuffer<PlayerGhost.OwnedWeaponState>>())
                {
                    if (playerGhost.ValueRO.CurrentHealth <= 0f ||
                        !pickup.ContainsWorldPoint(
                            (Vector3)playerGhost.ValueRO.ControllerState.CurrentPosition))
                    {
                        continue;
                    }

                    if (OwnedWeaponStateUtility.TryGetAmmo(
                            ownedWeapons,
                            weaponData.WeaponId,
                            out int currentAmmo))
                    {
                        int maxAmmo = math.max(0, weaponData.MaxAmmo);
                        if (currentAmmo >= maxAmmo || weaponData.RepeatedPickupAmmo <= 0)
                        {
                            // Full ammo (or a zero-value grant) must not consume
                            // the pickup, leaving it available for another player.
                            continue;
                        }

                        int updatedAmmo = math.min(
                            maxAmmo,
                            currentAmmo + weaponData.RepeatedPickupAmmo);
                        if (updatedAmmo <= currentAmmo ||
                            !OwnedWeaponStateUtility.TrySetAmmo(
                                ownedWeapons,
                                weaponData.WeaponId,
                                updatedAmmo))
                        {
                            continue;
                        }

                        if (equippedWeapon.ValueRO.EquippedWeaponId == weaponData.WeaponId)
                        {
                            playerGhost.ValueRW.CurrentAmmo = updatedAmmo;
                        }

                        pickup.ConsumeFromServer();
                        if (leaderboard != null &&
                            leaderboard.TryPublishWeaponPickupState(
                                pickup.PickupId,
                                pickup.WeaponId,
                                0))
                        {
                            pickup.MarkStatePublished();
                        }

                        Debug.Log(
                            $"[Server][WeaponPickup] mode=repeated, " +
                            $"pickup={pickup.PickupId}, " +
                            $"player={ghostOwner.ValueRO.NetworkId}, " +
                            $"weapon={weaponData.WeaponId}, slot={weaponData.Slot}, " +
                            $"ammo={currentAmmo}->{updatedAmmo}, available=0.");
                        break;
                    }

                    int grantedAmmo = math.clamp(
                        weaponData.InitialAmmo,
                        0,
                        math.max(0, weaponData.MaxAmmo));

                    ownedWeapons.Add(new PlayerGhost.OwnedWeaponState
                    {
                        WeaponId = weaponData.WeaponId,
                        Slot = weaponData.Slot,
                        Ammo = grantedAmmo
                    });

                    equippedWeapon.ValueRW.EquippedWeaponId = weaponData.WeaponId;
                    playerGhost.ValueRW.EquippedWeaponID = weaponData.WeaponId;
                    playerGhost.ValueRW.CurrentAmmo = grantedAmmo;
                    playerGhost.ValueRW.WeaponSwitchLockoutRemaining =
                        weaponRegistry.ResolvedWeaponSwitchLockoutSeconds;
                    pickup.ConsumeFromServer();
                    if (leaderboard != null &&
                        leaderboard.TryPublishWeaponPickupState(
                            pickup.PickupId,
                            pickup.WeaponId,
                            0))
                    {
                        pickup.MarkStatePublished();
                    }

                    Debug.Log(
                        $"[Server][WeaponPickup] mode=initial, " +
                        $"pickup={pickup.PickupId}, " +
                        $"player={ghostOwner.ValueRO.NetworkId}, " +
                        $"weapon={weaponData.WeaponId}, slot={weaponData.Slot}, " +
                        $"ammo={grantedAmmo}, available=0.");
                    break;
                }
            }
        }

        void RefreshClientsMap(ref SystemState state, EntityCommandBuffer ecb,
            DynamicBuffer<ClientsMap> clientsMap,
            NativeArray<NetCodeConnectionEvent>.ReadOnly connectionEventsForTick)
        {
            //Maintain the clients map size
            foreach (var evt in connectionEventsForTick)
            {
                if (evt.State == ConnectionState.State.Connected)
                {
                    var lengthNeeded = evt.Id.Value + 1;
                    if (clientsMap.Length < lengthNeeded)
                    {
                        clientsMap.Resize(lengthNeeded, NativeArrayOptions.ClearMemory);
                    }

                    clientsMap.ElementAt(evt.Id.Value).ConnectionEntity = evt.ConnectionEntity;
                }

                if (evt.State == ConnectionState.State.Disconnected)
                {
                    var networkId = evt.Id.Value;
                    Debug.Log($"[Server] Client with NetworkId {networkId} has disconnected.");

                    // Find and destroy the player character entity by querying for its GhostOwner.
                    foreach (var (ghostOwner, entity) in SystemAPI.Query<RefRO<GhostOwner>>().WithEntityAccess())
                    {
                        if (ghostOwner.ValueRO.NetworkId == networkId)
                        {
                            Debug.Log($"[Server] Found and destroying PlayerEntity {entity} for disconnected client {networkId}.");
                            ecb.DestroyEntity(entity);
                            break;
                        }
                    }

                    // Find and destroy the clientInputEntity by querying for its PlayerCommandTarget.
                    foreach (var (commandTarget, entity) in SystemAPI.Query<RefRO<PlayerCommandTarget>>().WithEntityAccess())
                    {
                        if (commandTarget.ValueRO.NetworkId == networkId)
                        {
                            Debug.Log($"[Server] Found and destroying ClientInputEntity {entity} for disconnected client {networkId}.");
                            ecb.DestroyEntity(entity);
                            break;
                        }
                    }

                    RemovePlayerFromLeaderboard(networkId);
                    clientsMap.ElementAt(networkId) = default;
                }
            }

            // Entities created via ECB have temporary Entity IDs. Need to refresh this index lookup. So patch them.
            for (var i = clientsMap.Length - 1; i >= 0; --i)
            {
                ref var map = ref clientsMap.ElementAt(i);
                if (map.OwnerNetworkId.Value == default)
                {
                    break;
                }

                ref var dest = ref clientsMap.ElementAt(map.OwnerNetworkId.Value);
                Patch(map.PlayerEntity, ref dest.PlayerEntity);
                Patch(map.CharacterControllerEntity, ref dest.CharacterControllerEntity);
                map = default;

                static void Patch(Entity possibleRemapValue, ref Entity destination)
                {
                    if (possibleRemapValue != Entity.Null)
                    {
                        destination = possibleRemapValue;
                    }
                }

                ;
            }
        }

        Entity GetChildWithComponent<T>(EntityManager em, Entity parentEntity)
            where T : unmanaged, IComponentData
        {
            if (!em.HasComponent<Child>(parentEntity))
            {
                return Entity.Null;
            }

            var children = em.GetBuffer<Child>(parentEntity);
            foreach (var child in children)
            {
                if (em.HasComponent<T>(child.Value))
                    return child.Value;
            }

            return Entity.Null;
        }
        
        // Add near the top of the struct/class:
        [BurstDiscard]
        private void AddPlayerToLeaderboard(int networkId, FixedString64Bytes playerName)
        {
            LeaderboardManager.AddPlayer(networkId, playerName);
        }
        
        [BurstDiscard]
        private void RemovePlayerFromLeaderboard(int networkId)
        {
            LeaderboardManager.ServerInstance?.RemovePlayer(networkId);
        }

        [BurstDiscard]
        private void HandleDeathZones(ref SystemState state)
        {
            if (!DeathZone.HasActiveZones)
            {
                return;
            }

            foreach (var (playerGhost, ghostOwner) in
                     SystemAPI.Query<RefRW<PredictedPlayerGhost>, RefRO<GhostOwner>>())
            {
                if (playerGhost.ValueRO.CurrentHealth <= 0f ||
                    !DeathZone.Contains((Vector3)playerGhost.ValueRO.ControllerState.CurrentPosition))
                {
                    continue;
                }

                int networkId = ghostOwner.ValueRO.NetworkId;
                playerGhost.ValueRW.LastDamageAmount = playerGhost.ValueRO.CurrentHealth;
                playerGhost.ValueRW.CurrentHealth = 0f;
                LeaderboardManager.ServerInstance?.RegisterAccident(networkId);
                Debug.Log($"[Server] Player {networkId} entered a death zone and was registered as an accident.");
            }
        }

        private void SpawnPlayerCharacter(
            ref SystemState state,
            EntityCommandBuffer ecb,
            Entity connectionEntity,
            FixedString64Bytes playerName,
            bool useSpawnPointOverride = false,
            LocalToWorld spawnPointOverride = default)
        {
            var playerEntityPrefabs = SystemAPI.GetSingleton<PlayerEntityPrefabs>();
            var ownerNetworkId = SystemAPI.GetComponent<NetworkId>(connectionEntity);
            
            // Instantiate the client input entity
            var clientInputEntity = ecb.Instantiate(playerEntityPrefabs.ClientInputEntityPrefab);
            ecb.SetComponent(clientInputEntity, new GhostOwner { NetworkId = ownerNetworkId.Value });
            ecb.SetComponent(connectionEntity, new CommandTarget { targetEntity = clientInputEntity });
            ecb.AddBuffer<ClientCommandInput>(clientInputEntity);
            ecb.SetComponent(clientInputEntity, new PlayerCommandTarget { NetworkId = ownerNetworkId.Value });

            // Instantiate the player entity
            var playerEntity = ecb.Instantiate(playerEntityPrefabs.PlayerEntityPrefab);

            // Registry order is presentation/configuration only. Every life starts
            // from the explicit arena loadout: pistol in slot 1.
            const uint weaponId = WeaponIds.Pistol;
            WeaponRegistry weaponRegistry = WeaponManager.Instance.WeaponRegistry;
            var weaponData = weaponRegistry.GetWeaponData(weaponId);
            var initialAmmo = weaponData != null ? weaponData.InitialAmmo : 30;
            var weaponSlot = weaponData != null ? weaponData.Slot : (int)weaponId + 1;

            ecb.SetComponent(playerEntity, new GhostOwner { NetworkId = ownerNetworkId.Value });
            ecb.AddComponent(playerEntity, new PlayerClientCommandInputLookup { ClientCommandInputEntity = clientInputEntity });
            ecb.SetComponent(playerEntity, new PredictedPlayerGhost
            {
                InputIndex = 0,
                MaxHealth = 100f,
                CurrentHealth = 100f,
                EquippedWeaponID = weaponId,
                CurrentAmmo = initialAmmo
            });
            ecb.SetComponent(playerEntity, new PlayerGhost.EquippedWeaponState
            {
                EquippedWeaponId = weaponId
            });
            ecb.AppendToBuffer(playerEntity, new PlayerGhost.OwnedWeaponState
            {
                WeaponId = weaponId,
                Slot = weaponSlot,
                Ammo = initialAmmo
            });

            int ownedWeaponCount = 1;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (weaponRegistry.EnableDevelopmentGrantAllWeapons)
            {
                for (int i = 0; i < weaponRegistry.Weapons.Count; i++)
                {
                    WeaponData developmentWeapon = weaponRegistry.Weapons[i];
                    if (developmentWeapon == null ||
                        developmentWeapon.WeaponId == weaponId ||
                        !weaponRegistry.IsWeaponSlotActive(developmentWeapon.Slot))
                    {
                        continue;
                    }

                    ecb.AppendToBuffer(playerEntity, new PlayerGhost.OwnedWeaponState
                    {
                        WeaponId = developmentWeapon.WeaponId,
                        Slot = developmentWeapon.Slot,
                        Ammo = developmentWeapon.InitialAmmo
                    });
                    ownedWeaponCount++;
                }

                Debug.Log(
                    $"[Server][WeaponGrantAll] player={playerName}, " +
                    $"owned={ownedWeaponCount}. Development validation only.");
            }
            else if (weaponRegistry.EnableDevelopmentOwnedWeaponSeed &&
                weaponRegistry.TryGetWeaponDataBySlot(
                    weaponRegistry.DevelopmentOwnedWeaponSeedSlot,
                    out WeaponData developmentWeapon) &&
                developmentWeapon.WeaponId != weaponId)
            {
                int developmentAmmo = developmentWeapon.InitialAmmo;
                ecb.AppendToBuffer(playerEntity, new PlayerGhost.OwnedWeaponState
                {
                    WeaponId = developmentWeapon.WeaponId,
                    Slot = developmentWeapon.Slot,
                    Ammo = developmentAmmo
                });
                ownedWeaponCount++;

                Debug.Log(
                    $"[Server][WeaponSlotSeed] player={playerName}, " +
                    $"weapon={developmentWeapon.WeaponId}, slot={developmentWeapon.Slot}, " +
                    $"ammo={developmentAmmo}. Development validation only.");
            }
#endif

            ecb.AddComponent(playerEntity, new PlayerCharacterInitialized());
            ecb.SetComponentEnabled<PlayerCharacterInitialized>(playerEntity, false);

            LocalToWorld spawnPoint = spawnPointOverride;
            bool hasSpawnPoint = useSpawnPointOverride || FindSpawnPoint(ref state, out spawnPoint);
            if (hasSpawnPoint)
            {
                ecb.SetComponent(playerEntity, new LocalTransform { Position = spawnPoint.Position, Rotation = spawnPoint.Rotation, Scale = 1.0f });
            }

            ecb.SetComponent(playerEntity, new GhostGameObjectGuid { Guid = GhostGameObject.GenerateRandomHash() });
            ecb.SetComponent(playerEntity, new PlayerGhost.PlayerData { Name = playerName });

            // Update the clients map
            var clientsMap = SystemAPI.GetSingletonBuffer<ClientsMap>();
            clientsMap.ElementAt(ownerNetworkId.Value).PlayerEntity = playerEntity;

            if (!SystemAPI.HasComponent<JoinedClient>(connectionEntity))
            {
                // Update the connection's JoinedClient component with the new player entity
                ecb.AddComponent(connectionEntity, new JoinedClient
                {
                    PlayerEntity = playerEntity, PlayerName = playerName
                });
            }
            else
            {
                ecb.SetComponent(connectionEntity, new JoinedClient
                {
                    PlayerEntity = playerEntity, PlayerName = playerName
                });
            }

            ecb.AppendToBuffer(connectionEntity, new LinkedEntityGroup { Value = playerEntity });
            if (!SystemAPI.HasComponent<NetworkStreamInGame>(connectionEntity))
            {
                ecb.AddComponent(connectionEntity, new NetworkStreamInGame());
            }

            Debug.Log(
                $"[Server][OwnedWeapons] player={playerName}, count={ownedWeaponCount}, " +
                $"equipped={weaponId}, slot={weaponSlot}, ammo={initialAmmo}.");
        }

        void HandlePlayerDeathAndRespawn(ref SystemState state, EntityCommandBuffer ecb)
        {
            var clientsMap = SystemAPI.GetSingletonBuffer<ClientsMap>();
            float respawnDelaySeconds = LeaderboardManager.DefaultRespawnDelaySeconds;
            LeaderboardManager leaderboard = LeaderboardManager.ServerInstance;
            if (leaderboard != null &&
                leaderboard.TryGetMatchConfig(out LeaderboardManager.ServerMatchConfig matchConfig))
            {
                respawnDelaySeconds = matchConfig.RespawnDelaySeconds;
            }

            // --- Part 1: Detect Death and Destroy Player Entity ---
            foreach (var (playerGhost, ghostOwner, entity) in
                     SystemAPI.Query<RefRO<PredictedPlayerGhost>, RefRO<GhostOwner>>().WithEntityAccess())
            {
                if (playerGhost.ValueRO.CurrentHealth <= 0)
                {
                    var networkId = ghostOwner.ValueRO.NetworkId;
                    var connectionEntity = clientsMap[ghostOwner.ValueRO.NetworkId].ConnectionEntity;

                    // Add a respawn timer to the connection
                    if (!SystemAPI.HasComponent<PendingRespawn>(connectionEntity))
                    {
                        Debug.Log(
                            $"[Server] Player {entity} has died. Starting {respawnDelaySeconds:0.##}s " +
                            $"respawn timer for connection {connectionEntity}.");
                        ecb.AddComponent(connectionEntity,
                            new PendingRespawn { RespawnTimer = respawnDelaySeconds });
                    }
                    
                    if (SystemAPI.HasComponent<PlayerClientCommandInputLookup>(entity))
                    {
                        var inputLookup = SystemAPI.GetComponent<PlayerClientCommandInputLookup>(entity);
                        if (SystemAPI.Exists(inputLookup.ClientCommandInputEntity))
                        {
                            ecb.DestroyEntity(inputLookup.ClientCommandInputEntity);
                        }
                    }

                    // Destroy the player character entity
                    ecb.DestroyEntity(entity);
                }
            }

            // --- Part 2: Countdown Timers and Respawn Players ---
            foreach (var (pendingRespawn, connection, entity) in
                     SystemAPI.Query<RefRW<PendingRespawn>, RefRO<NetworkId>>().WithEntityAccess())
            {
                pendingRespawn.ValueRW.RespawnTimer -= SystemAPI.Time.DeltaTime;

                if (pendingRespawn.ValueRO.RespawnTimer <= 0f)
                {
                    Debug.Log($"[Server] Respawning player for connection {entity}.");

                    if (_joinedClientLookup.HasComponent(entity))
                    {
                        var joinedClientData = _joinedClientLookup[entity];

                        // Call the spawn function again
                        SpawnPlayerCharacter(ref state, ecb, entity, joinedClientData.PlayerName);

                        // Remove the timer component
                        ecb.RemoveComponent<PendingRespawn>(entity);
                    }
                    else
                    {
                        // This would indicate a problem, but we handle it safely.
                        Debug.LogError($"Connection entity {entity} is pending respawn but has no JoinedClient data!");
                        ecb.RemoveComponent<PendingRespawn>(entity);
                    }
                }
            }
        }

        [BurstDiscard]
        private void HandleRematchPlayerLifecycleReset(
            ref SystemState state,
            EntityCommandBuffer ecb)
        {
            LeaderboardManager leaderboard = LeaderboardManager.ServerInstance;
            if (leaderboard == null ||
                !leaderboard.TryGetPendingServerRestart(out uint restartSequence))
            {
                return;
            }

            // The previous frame's BeginSimulation ECB has already played back by
            // the time this system updates again. Acknowledge only then, so the
            // leaderboard cannot resume the clock before replacement ghosts exist.
            if (_queuedRematchRestartSequence == restartSequence)
            {
                if (_acknowledgedRematchRestartSequence != restartSequence &&
                    leaderboard.AcknowledgeServerPlayerLifecycleReset(restartSequence))
                {
                    _acknowledgedRematchRestartSequence = restartSequence;
                }

                return;
            }

            int destroyedPlayerCount = 0;
            int destroyedInputCount = 0;
            int spawnedPlayerCount = 0;

            foreach (var (_, inputEntity) in
                     SystemAPI.Query<RefRO<PlayerCommandTarget>>().WithEntityAccess())
            {
                ecb.DestroyEntity(inputEntity);
                destroyedInputCount++;
            }

            foreach (var (_, playerEntity) in
                     SystemAPI.Query<RefRO<PredictedPlayerGhost>>().WithEntityAccess())
            {
                ecb.DestroyEntity(playerEntity);
                destroyedPlayerCount++;
            }

            var spawnPointsQuery = SystemAPI.QueryBuilder().WithAll<SpawnPoint, LocalToWorld>().Build();
            var spawnPoints = spawnPointsQuery.ToComponentDataArray<LocalToWorld>(Allocator.Temp);
            int spawnPointOffset = 0;
            if (spawnPoints.Length > 1)
            {
                ref FixedRandom random = ref SystemAPI.GetSingletonRW<FixedRandom>().ValueRW;
                spawnPointOffset = random.Random.NextInt(0, spawnPoints.Length);
            }

            foreach (var (joinedClient, _, connectionEntity) in
                     SystemAPI.Query<RefRO<JoinedClient>, RefRO<NetworkId>>().WithEntityAccess())
            {
                if (!SystemAPI.HasComponent<NetworkStreamInGame>(connectionEntity))
                {
                    continue;
                }

                if (SystemAPI.HasBuffer<LinkedEntityGroup>(connectionEntity))
                {
                    DynamicBuffer<LinkedEntityGroup> linkedEntities =
                        SystemAPI.GetBuffer<LinkedEntityGroup>(connectionEntity);
                    for (int i = linkedEntities.Length - 1; i >= 0; i--)
                    {
                        Entity linkedEntity = linkedEntities[i].Value;
                        if (linkedEntity == connectionEntity)
                        {
                            continue;
                        }

                        if (!SystemAPI.Exists(linkedEntity) ||
                            SystemAPI.HasComponent<PredictedPlayerGhost>(linkedEntity))
                        {
                            linkedEntities.RemoveAt(i);
                        }
                    }
                }

                if (SystemAPI.HasComponent<PendingRespawn>(connectionEntity))
                {
                    ecb.RemoveComponent<PendingRespawn>(connectionEntity);
                }

                bool hasSpawnPoint = spawnPoints.Length > 0;
                LocalToWorld spawnPoint = hasSpawnPoint
                    ? spawnPoints[(spawnPointOffset + spawnedPlayerCount) % spawnPoints.Length]
                    : default;

                SpawnPlayerCharacter(
                    ref state,
                    ecb,
                    connectionEntity,
                    joinedClient.ValueRO.PlayerName,
                    hasSpawnPoint,
                    spawnPoint);
                spawnedPlayerCount++;
            }

            spawnPoints.Dispose();
            _queuedRematchRestartSequence = restartSequence;

            Debug.Log(
                $"[Server][Rematch] Queued player lifecycle reset {restartSequence}: " +
                $"destroyedPlayers={destroyedPlayerCount}, destroyedInputs={destroyedInputCount}, " +
                $"spawnedPlayers={spawnedPlayerCount}.");
        }

        void HandleJoinRequests(ref SystemState state, EntityCommandBuffer ecb)
        {
            bool matchFinished = LeaderboardManager.ServerInstance?.IsMatchFinished == true;
            int maxPlayers = GameManager.MaxPlayers;
            if (LeaderboardManager.ServerInstance != null &&
                LeaderboardManager.ServerInstance.TryGetMatchConfig(
                    out LeaderboardManager.ServerMatchConfig matchConfig))
            {
                maxPlayers = matchConfig.MaxPlayers;
            }

            var joinedClientsQuery = SystemAPI.QueryBuilder().WithAll<JoinedClient>().Build();
            int joinedPlayerCount = joinedClientsQuery.CalculateEntityCount();

            foreach (var (request, rpcReceive, entity) in
                     SystemAPI.Query<RefRO<ClientJoinRequestRpc>, RefRW<ReceiveRpcCommandRequest>>().WithEntityAccess())
            {
                Entity connectionEntity = rpcReceive.ValueRW.SourceConnection;
                bool canJoin = !matchFinished &&
                               SystemAPI.HasComponent<NetworkId>(connectionEntity) &&
                               !SystemAPI.HasComponent<NetworkStreamInGame>(connectionEntity);

                if (canJoin && joinedPlayerCount >= maxPlayers)
                {
                    Debug.LogWarning(
                        $"[Server] Rejecting join because the match reached its {maxPlayers}-player limit.");
                    ecb.AddComponent(connectionEntity, new NetworkStreamRequestDisconnect());
                }
                else if (canJoin)
                {
                    SpawnPlayerCharacter(ref state, ecb, connectionEntity, request.ValueRO.PlayerName);
                    
                    var ownerNetworkId = SystemAPI.GetComponent<NetworkId>(connectionEntity);
                    AddPlayerToLeaderboard(ownerNetworkId.Value, request.ValueRO.PlayerName);
                    joinedPlayerCount++;
                }

                ecb.DestroyEntity(entity);
            }
        }

        [BurstDiscard]
        void HandleRematchVoteRequests(ref SystemState state, EntityCommandBuffer ecb)
        {
            foreach (var (request, rpcReceive, rpcEntity) in
                     SystemAPI.Query<RefRO<ClientSetRematchVoteRpc>, RefRO<ReceiveRpcCommandRequest>>()
                         .WithEntityAccess())
            {
                Entity connectionEntity = rpcReceive.ValueRO.SourceConnection;
                bool hasEligibleConnection =
                    SystemAPI.Exists(connectionEntity) &&
                    SystemAPI.HasComponent<NetworkId>(connectionEntity) &&
                    SystemAPI.HasComponent<JoinedClient>(connectionEntity) &&
                    SystemAPI.HasComponent<NetworkStreamInGame>(connectionEntity);

                if (!hasEligibleConnection)
                {
                    Debug.LogWarning(
                        "[Server][RematchVote] Ignored request without an eligible source connection.");
                }
                else
                {
                    int networkId = SystemAPI.GetComponent<NetworkId>(connectionEntity).Value;
                    bool wantsRematch = request.ValueRO.WantsRematch != 0;
                    LeaderboardManager.ServerInstance?.TrySetRematchVote(networkId, wantsRematch);
                }

                ecb.DestroyEntity(rpcEntity);
            }
        }

        [BurstDiscard]
        private bool FindSpawnPoint(ref SystemState state, out LocalToWorld spawnPoint)
        {
            var spawnPointsQuery = SystemAPI.QueryBuilder().WithAll<SpawnPoint, LocalToWorld>().Build();
            var spawnPoints = spawnPointsQuery.ToComponentDataArray<LocalToWorld>(Allocator.Temp);
            ref FixedRandom random = ref SystemAPI.GetSingletonRW<FixedRandom>().ValueRW;

            if (spawnPoints.Length == 0)
            {
                spawnPoint = default;
                spawnPoints.Dispose();
                return false;
            }

            // Shuffle the list to ensure that if multiple points have the same low number
            // of players, the choice among them is still random.
            for (int i = spawnPoints.Length - 1; i > 0; i--)
            {
                int k = random.Random.NextInt(0, i + 1);
                (spawnPoints[k], spawnPoints[i]) = (spawnPoints[i], spawnPoints[k]);
            }

            int bestSpawnPointIndex = 0;
            int minColliderCount = int.MaxValue;

            for (int i = 0; i < spawnPoints.Length; i++)
            {
                int numColliders = UnityEngine.Physics.OverlapSphereNonAlloc(spawnPoints[i].Position, 2f,
                    _overlapColliders, LayerMask.GetMask("ServerPlayer"));

                if (numColliders == 0)
                {
                    bestSpawnPointIndex = i;
                    break;
                }

                if (numColliders < minColliderCount)
                {
                    minColliderCount = numColliders;
                    bestSpawnPointIndex = i;
                }
            }

            spawnPoint = spawnPoints[bestSpawnPointIndex];
            spawnPoints.Dispose();
            return true;
        }
    }
}
