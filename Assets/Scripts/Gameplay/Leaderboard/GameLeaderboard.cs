using System.Collections.Generic;
using System.Text;
using Unity.Collections;
using Unity.Entities;
using Unity.NetCode;
using UnityEngine;
using Unity.MP_FPS;
using Unity.MP_FPS.UI;

// This is a server-owned ghost singleton with one registered instance per world/role.
// On the server, its entity can be found by querying for the PlayerScoreEntry buffer.
namespace Gameplay.Leaderboard
{
    [ResetOnPlayMode(resetMethod: "ResetLeaderboardStaticState")]
    public class LeaderboardManager : GhostSingleton<LeaderboardManager>, IUpdateServer, IUpdateClient
    {
        private const float k_MatchSyncIntervalSeconds = 1f;
        public const float DefaultMatchDurationSeconds = 300f;
        public const float DefaultRespawnDelaySeconds = 5f;
        public const int DefaultMaxPlayers = GameManager.MaxPlayers;
        public const float RematchApprovalFraction = 0.51f;
        public const int MinimumRematchVotes = 2;
        public const float RematchCountdownDurationSeconds = 10f;

        [SerializeField, Min(1f)]
        private float m_MatchDurationSeconds = DefaultMatchDurationSeconds;

        [SerializeField, Min(0f)]
        private float m_RespawnDelaySeconds = DefaultRespawnDelaySeconds;

        [SerializeField, Range(2, DefaultMaxPlayers)]
        private int m_MaxPlayers = DefaultMaxPlayers;

        private float _serverRemainingTime;
        private float _serverSyncTimer;
        private uint _serverSyncSequence;
        private bool _serverMatchInitialized;
        private bool _serverMatchStarted;
        private bool _serverMatchFinished;
        private bool _serverScoreContractLogged;
        private bool _serverRematchCountdownActive;
        private bool _serverRematchReady;
        private bool _serverRestartPending;
        private bool _serverPlayerLifecycleResetCompleted;
        private uint _serverRestartSequence;
        private uint _serverRoundSequence;
        private float _serverRematchCountdownRemaining = RematchCountdownDurationSeconds;

        private float _clientRemainingTime;
        private uint _lastClientSyncSequence;
        private uint _clientLastLoggedRoundSequence;
        private MatchPhase _clientMatchPhase;
        private bool _clientClockInitialized;
        private bool _clientMatchFinishedLogged;
        private bool _clientMatchConfigLogged;
        private bool _clientScoreContractLogged;
        private bool _clientRematchVoteRequestPending;
        private bool _clientPendingRematchVote;
        private uint _clientLastLoggedRematchRevision;
        private readonly Dictionary<int, uint> _clientPickupStateRevisions = new();

        public enum MatchPhase : byte
        {
            WaitingForPlayers,
            Running,
            Finished,
            Restarting
        }

        public enum MatchOutcome : byte
        {
            None,
            Victory,
            Defeat,
            Draw
        }

        public enum RematchPhase : byte
        {
            Idle,
            CountingDown,
            Ready
        }

        public struct MatchState : IComponentData
        {
            [GhostField] public float RemainingTime;
            [GhostField] public byte Phase;
            [GhostField] public uint SyncSequence;
            [GhostField] public uint RoundSequence;
        }

        public struct RematchState : IComponentData
        {
            [GhostField] public int ActiveVotes;
            [GhostField] public int RequiredVotes;
            [GhostField] public int EligiblePlayers;
            [GhostField] public int CountdownSeconds;
            [GhostField] public byte Phase;
            [GhostField] public uint Revision;
        }

        public struct ServerMatchConfig : IComponentData
        {
            [GhostField] public float DurationSeconds;
            [GhostField] public float RespawnDelaySeconds;
            [GhostField] public int MaxPlayers;
        }

        private struct KillInfo
        {
            public int KillerId;
            public int VictimId;
        }

        private Queue<KillInfo> _killQueue = new Queue<KillInfo>();
        private Queue<FixedString64Bytes> _joinedQueue = new Queue<FixedString64Bytes>();
#pragma warning disable UDR0001
        // This is reset from ResetOnPlayMode attribute
        private static Queue<(int networkId, FixedString64Bytes playerName)> _pendingPlayers =
            new Queue<(int, FixedString64Bytes)>();
#pragma warning restore UDR0001

        protected static void ResetLeaderboardStaticState()
        {
            _pendingPlayers?.Clear();
            _pendingPlayers = new Queue<(int, FixedString64Bytes)>();
        }

        public struct PlayerScoreEntry : IBufferElementData
        {
            [GhostField] public int NetworkId; // Used as the unique key for a player
            [GhostField] public FixedString64Bytes PlayerName;
            [GhostField] public int Kills;
            [GhostField] public int Accidents;

            public int Points => Kills - Accidents;
        }

        public struct RematchVoteEntry : IBufferElementData
        {
            [GhostField] public int NetworkId;
            [GhostField] public byte WantsRematch;
        }

        [InternalBufferCapacity(16)]
        public struct WeaponPickupStateEntry : IBufferElementData
        {
            [GhostField] public int PickupId;
            [GhostField] public uint WeaponId;
            [GhostField] public byte Available;
            [GhostField] public uint Revision;
        }

        public static void AddPlayer(int networkId, FixedString64Bytes playerName)
        {
            _pendingPlayers ??= new Queue<(int, FixedString64Bytes)>();
            _pendingPlayers.Enqueue((networkId, playerName));
        }

        public void RemovePlayer(int networkId)
        {
            if (Role != MultiplayerRole.Server)
            {
                Debug.LogWarning("RemovePlayer can only be called on the server.");
                return;
            }

            if (GhostGameObject == null || !GhostGameObject.IsGhostLinked() || !GhostGameObject.World.IsCreated)
            {
                return;
            }

            // Rematch eligibility follows the live connection even after the final
            // standings have been frozen.
            var rematchVotes = GhostGameObject.GetGhostDynamicBuffer<RematchVoteEntry>();
            for (int i = 0; i < rematchVotes.Length; i++)
            {
                if (rematchVotes[i].NetworkId == networkId)
                {
                    rematchVotes.RemoveAt(i);
                    break;
                }
            }

            // A disconnect after the clock expires must not alter the published result.
            if (_serverMatchFinished)
            {
                return;
            }

            var scores = GhostGameObject.GetGhostDynamicBuffer<PlayerScoreEntry>();
            for (int i = 0; i < scores.Length; i++)
            {
                if (scores[i].NetworkId == networkId)
                {
                    scores.RemoveAt(i);
                    return;
                }
            }
        }

        public bool TryPublishWeaponPickupState(int pickupId, uint weaponId, byte available)
        {
            if (Role != MultiplayerRole.Server ||
                GhostGameObject == null ||
                !GhostGameObject.IsGhostLinked() ||
                !GhostGameObject.World.IsCreated)
            {
                return false;
            }

            var states = GhostGameObject.GetGhostDynamicBuffer<WeaponPickupStateEntry>();
            for (int i = 0; i < states.Length; i++)
            {
                WeaponPickupStateEntry entry = states[i];
                if (entry.PickupId != pickupId)
                {
                    continue;
                }

                if (entry.WeaponId == weaponId && entry.Available == available)
                {
                    return true;
                }

                entry.WeaponId = weaponId;
                entry.Available = available;
                entry.Revision++;
                states[i] = entry;
                Debug.Log(
                    $"[Server][WeaponPickupState] id={pickupId}, weapon={weaponId}, " +
                    $"available={available}, revision={entry.Revision}.");
                return true;
            }

            var newEntry = new WeaponPickupStateEntry
            {
                PickupId = pickupId,
                WeaponId = weaponId,
                Available = available,
                Revision = 1
            };
            states.Add(newEntry);
            Debug.Log(
                $"[Server][WeaponPickupState] id={pickupId}, weapon={weaponId}, " +
                $"available={available}, revision={newEntry.Revision}.");
            return true;
        }

        public bool TryGetWeaponPickupState(int pickupId, out WeaponPickupStateEntry pickupState)
        {
            pickupState = default;
            if (GhostGameObject == null ||
                !GhostGameObject.IsGhostLinked() ||
                !GhostGameObject.World.IsCreated)
            {
                return false;
            }

            var states = GhostGameObject.GetGhostDynamicBuffer<WeaponPickupStateEntry>();
            for (int i = 0; i < states.Length; i++)
            {
                if (states[i].PickupId != pickupId)
                {
                    continue;
                }

                pickupState = states[i];
                return true;
            }

            return false;
        }

        public void AddKill(int killer, int victim)
        {
            if (Role != MultiplayerRole.Server)
            {
                Debug.LogWarning("AddKill can only be called on the server.");
                return;
            }

            if (GhostGameObject == null || !GhostGameObject.IsGhostLinked() || !GhostGameObject.World.IsCreated)
            {
                Debug.LogWarning("[SERVER] NOT LINKED!");
                return;
            }

            // Combat may continue after the timer reaches zero, but the result is
            // already final and the scoreboard must remain frozen.
            if (_serverMatchFinished)
            {
                return;
            }

            var buffer = GhostGameObject.GetGhostDynamicBuffer<PlayerScoreEntry>();
            int killerScoreIndex = -1;
            for (int i = 0; i < buffer.Length; i++)
            {
                if (buffer[i].NetworkId == killer)
                {
                    killerScoreIndex = i;
                    break;
                }
            }

            if (killerScoreIndex < 0)
            {
                Debug.LogWarning(
                    $"[Server][Score] Kill from player {killer} was ignored because the attacker has no score row.");
                return;
            }

            PlayerScoreEntry killerScore = buffer[killerScoreIndex];
            killerScore.Kills++;
            buffer[killerScoreIndex] = killerScore;

            Debug.Log(
                $"[Server][Score] Kill credited to player={killerScore.PlayerName}, " +
                $"kills={killerScore.Kills}, accidents={killerScore.Accidents}, points={killerScore.Points}.");

            AnnounceKillFeed(killer, victim);
        }

        public void AnnouncePlayerJoined(FixedString64Bytes playerName)
        {
            _joinedQueue.Enqueue(playerName);
        }

        private void AnnounceKillFeed(int killer, int victim)
        {
            _killQueue.Enqueue(new KillInfo { KillerId = killer, VictimId = victim });
        }

        public void RegisterAccident(int networkId)
        {
            if (Role != MultiplayerRole.Server)
            {
                Debug.LogWarning("RegisterAccident can only be called on the server.");
                return;
            }

            if (GhostGameObject == null || !GhostGameObject.IsGhostLinked() ||
                !GhostGameObject.World.IsCreated || _serverMatchFinished)
            {
                return;
            }

            var buffer = GhostGameObject.GetGhostDynamicBuffer<PlayerScoreEntry>();
            for (int i = 0; i < buffer.Length; i++)
            {
                if (buffer[i].NetworkId != networkId)
                {
                    continue;
                }

                var entry = buffer[i];
                entry.Accidents++;
                buffer[i] = entry;

                Debug.Log(
                    $"[Server][Score] Accident registered for player={entry.PlayerName}, " +
                    $"kills={entry.Kills}, accidents={entry.Accidents}, points={entry.Points}.");
                return;
            }

            Debug.LogWarning(
                $"[Server][Score] Accident for player {networkId} was ignored because the player has no score row.");
        }

        public bool TrySetRematchVote(int networkId, bool wantsRematch)
        {
            if (Role != MultiplayerRole.Server ||
                GhostGameObject == null ||
                !GhostGameObject.IsGhostLinked() ||
                !GhostGameObject.World.IsCreated ||
                !_serverMatchFinished ||
                _serverRematchReady ||
                _serverRestartPending)
            {
                return false;
            }

            var votes = GhostGameObject.GetGhostDynamicBuffer<RematchVoteEntry>();
            for (int i = 0; i < votes.Length; i++)
            {
                RematchVoteEntry entry = votes[i];
                if (entry.NetworkId != networkId)
                {
                    continue;
                }

                byte requestedValue = wantsRematch ? (byte)1 : (byte)0;
                if (entry.WantsRematch == requestedValue)
                {
                    return true;
                }

                entry.WantsRematch = requestedValue;
                votes[i] = entry;

                Debug.Log(
                    $"[Server][RematchVote] player={networkId}, wantsRematch={wantsRematch}, " +
                    $"votes={CountActiveRematchVotes(votes)}/{votes.Length}.");
                return true;
            }

            Debug.LogWarning(
                $"[Server][RematchVote] Ignored request from ineligible player {networkId}.");
            return false;
        }

        public bool RequestLocalRematchVote(bool wantsRematch)
        {
            if (Role == MultiplayerRole.Server ||
                !IsMatchFinished ||
                (TryGetRematchState(out RematchState rematchState) &&
                 (RematchPhase)rematchState.Phase == RematchPhase.Ready))
            {
                return false;
            }

            _clientPendingRematchVote = wantsRematch;
            _clientRematchVoteRequestPending = true;
            return true;
        }

        public bool TryGetRematchVoteSummary(
            int localNetworkId,
            out bool localWantsRematch,
            out int activeVotes,
            out int eligiblePlayers)
        {
            localWantsRematch = false;
            activeVotes = 0;
            eligiblePlayers = 0;

            if (GhostGameObject == null ||
                !GhostGameObject.IsGhostLinked() ||
                !GhostGameObject.World.IsCreated)
            {
                return false;
            }

            bool foundLocalPlayer = false;
            var votes = GhostGameObject.GetGhostDynamicBuffer<RematchVoteEntry>();
            eligiblePlayers = votes.Length;

            for (int i = 0; i < votes.Length; i++)
            {
                RematchVoteEntry entry = votes[i];
                bool hasVoted = entry.WantsRematch != 0;
                if (hasVoted)
                {
                    activeVotes++;
                }

                if (entry.NetworkId == localNetworkId)
                {
                    localWantsRematch = hasVoted;
                    foundLocalPlayer = true;
                }
            }

            return foundLocalPlayer;
        }

        public bool TryGetRematchState(out RematchState state)
        {
            state = default;
            if (GhostGameObject == null ||
                !GhostGameObject.IsGhostLinked() ||
                !GhostGameObject.World.IsCreated ||
                !TryReadGhostComponentData(out state))
            {
                return false;
            }

            return state.Revision != 0;
        }

        public static int CalculateRequiredRematchVotes(int eligiblePlayers)
        {
            int percentageThreshold = Mathf.CeilToInt(
                Mathf.Max(0, eligiblePlayers) * RematchApprovalFraction);
            return Mathf.Max(MinimumRematchVotes, percentageThreshold);
        }


        public List<PlayerScoreEntry> GetScores()
        {
            var scores = new List<PlayerScoreEntry>();
            if (GhostGameObject.IsGhostLinked())
            {
                var buffer = GhostGameObject.GetGhostDynamicBuffer<PlayerScoreEntry>();
                foreach (var entry in buffer)
                {
                    scores.Add(entry);
                }
            }

            return scores;
        }

        public bool IsMatchFinished => Role == MultiplayerRole.Server
            ? _serverMatchFinished
            : _clientClockInitialized && _clientMatchPhase == MatchPhase.Finished;

        public bool IsMatchRestarting => Role == MultiplayerRole.Server
            ? _serverRestartPending
            : _clientClockInitialized && _clientMatchPhase == MatchPhase.Restarting;

        public bool TryGetPendingServerRestart(out uint restartSequence)
        {
            restartSequence = 0;
            if (Role != MultiplayerRole.Server ||
                !_serverRestartPending ||
                _serverRestartSequence == 0)
            {
                return false;
            }

            restartSequence = _serverRestartSequence;
            return true;
        }

        public bool AcknowledgeServerPlayerLifecycleReset(uint restartSequence)
        {
            if (Role != MultiplayerRole.Server ||
                !_serverRestartPending ||
                restartSequence == 0 ||
                restartSequence != _serverRestartSequence)
            {
                return false;
            }

            if (_serverPlayerLifecycleResetCompleted)
            {
                return true;
            }

            _serverPlayerLifecycleResetCompleted = true;
            Debug.Log(
                $"[Server][Rematch] Player lifecycle reset acknowledged for restart " +
                $"{restartSequence}.");
            return true;
        }

        public static bool IsMatchFinishedInWorld(World world)
        {
            return world != null &&
                   TryGetInstanceFromWorld(world, out var leaderboard) &&
                   leaderboard.IsMatchFinished;
        }

        public float GetDisplayedRemainingTime()
        {
            if (GhostGameObject == null || !GhostGameObject.IsGhostLinked())
            {
                return DefaultMatchDurationSeconds;
            }

            if (Role == MultiplayerRole.Server)
            {
                return _serverMatchInitialized
                    ? Mathf.Max(0f, _serverRemainingTime)
                    : GetConfiguredDurationOrDefault();
            }

            return _clientClockInitialized
                ? Mathf.Max(0f, _clientRemainingTime)
                : GetConfiguredDurationOrDefault();
        }

        public bool TryGetMatchConfig(out ServerMatchConfig config)
        {
            config = default;
            if (GhostGameObject == null ||
                !GhostGameObject.IsGhostLinked() ||
                !GhostGameObject.World.IsCreated ||
                !TryReadGhostComponentData(out config))
            {
                return false;
            }

            return config.DurationSeconds >= 1f &&
                   config.RespawnDelaySeconds >= 0f &&
                   config.MaxPlayers >= 2 &&
                   config.MaxPlayers <= DefaultMaxPlayers;
        }

        public bool TryGetMatchState(out MatchState state)
        {
            state = default;
            if (GhostGameObject == null ||
                !GhostGameObject.IsGhostLinked() ||
                !GhostGameObject.World.IsCreated ||
                !TryReadGhostComponentData(out state))
            {
                return false;
            }

            return state.SyncSequence != 0;
        }

        public bool TryGetPointsSummary(int localNetworkId, out int localPoints, out int topPoints)
        {
            localPoints = 0;
            topPoints = 0;

            if (GhostGameObject == null || !GhostGameObject.IsGhostLinked() || !GhostGameObject.World.IsCreated)
            {
                return false;
            }

            bool foundLocalPlayer = false;
            var buffer = GhostGameObject.GetGhostDynamicBuffer<PlayerScoreEntry>();
            if (buffer.Length == 0)
            {
                return false;
            }

            topPoints = int.MinValue;
            for (int i = 0; i < buffer.Length; i++)
            {
                PlayerScoreEntry entry = buffer[i];
                topPoints = Mathf.Max(topPoints, entry.Points);

                if (entry.NetworkId == localNetworkId)
                {
                    localPoints = entry.Points;
                    foundLocalPlayer = true;
                }
            }

            return foundLocalPlayer;
        }

        public bool TryGetLocalMatchResult(int localNetworkId, out int points, out MatchOutcome outcome)
        {
            points = 0;
            outcome = MatchOutcome.None;

            if (!IsMatchFinished ||
                !TryGetPointsSummary(localNetworkId, out points, out int topPoints))
            {
                return false;
            }

            if (points < topPoints)
            {
                outcome = MatchOutcome.Defeat;
                return true;
            }

            int leaderCount = 0;
            var buffer = GhostGameObject.GetGhostDynamicBuffer<PlayerScoreEntry>();
            for (int i = 0; i < buffer.Length; i++)
            {
                if (buffer[i].Points == topPoints)
                {
                    leaderCount++;
                }
            }

            outcome = leaderCount > 1 ? MatchOutcome.Draw : MatchOutcome.Victory;
            return true;
        }


        public void UpdateServer(float deltaTime)
        {
            if (!GhostGameObject.IsGhostLinked())
            {
                Debug.Log("[Server] LeaderboardManager not linked yet.");
                return;
            }

            EnsureServerMatchInitialized();

            var buffer = GhostGameObject.GetGhostDynamicBuffer<PlayerScoreEntry>();
            var rematchVotes = GhostGameObject.GetGhostDynamicBuffer<RematchVoteEntry>();

            if (_serverRestartPending)
            {
                if (_serverPlayerLifecycleResetCompleted)
                {
                    CompleteServerCoreRestart();
                }

                return;
            }

            if (_serverRematchReady)
            {
                BeginServerCoreRestart(buffer, rematchVotes);
                return;
            }

            // A queued join may arrive on the same frame that the match ends. Discard
            // it instead of mutating the already published final standings.
            if (_serverMatchFinished)
            {
                _pendingPlayers.Clear();
            }

            while (!_serverMatchFinished && _pendingPlayers.Count > 0)
            {
                var (networkId, playerName) = _pendingPlayers.Dequeue();

                bool alreadyExists = false;
                for (int i = 0; i < buffer.Length; i++)
                {
                    if (buffer[i].NetworkId == networkId)
                    {
                        alreadyExists = true;
                        Debug.LogWarning(
                            $"[Server] Player {networkId} already exists in leaderboard, skipping add from queue.");
                        break;
                    }
                }

                if (!alreadyExists)
                {
                    buffer.Add(new PlayerScoreEntry
                    {
                        NetworkId = networkId,
                        PlayerName = playerName,
                        Kills = 0,
                        Accidents = 0
                    });
                    Debug.Log($"[Server] Added player {networkId} ({playerName}) to leaderboard from queue.");

                    // Announce join *after* successfully adding to the buffer
                    AnnouncePlayerJoined(playerName);

                    if (!_serverMatchStarted)
                    {
                        StartServerMatch();
                    }
                }

                EnsureRematchVoteEntry(rematchVotes, networkId);
            }

            LogServerScoreContractOnce(buffer);

            while (_killQueue.Count > 0)
            {
                KillInfo kill = _killQueue.Dequeue();

                FixedString64Bytes killerName = "[Unknown]";
                FixedString64Bytes victimName = "[Unknown]";

                // Find names from the buffer
                for (int i = 0; i < buffer.Length; i++)
                {
                    if (buffer[i].NetworkId == kill.KillerId)
                    {
                        killerName = buffer[i].PlayerName;
                    }

                    if (buffer[i].NetworkId == kill.VictimId)
                    {
                        victimName = buffer[i].PlayerName;
                    }
                }

                // Create and broadcast the RPC
                var killFeedRpc = new KillFeedEntryRpc
                {
                    KillerName = killerName,
                    VictimName = victimName
                };
                GhostGameObject.BroadcastRPC(killFeedRpc);
            }

            while (_joinedQueue.Count > 0)
            {
                var playerName = _joinedQueue.Dequeue();

                var joinRpc = new PlayerJoinedEntryRpc
                {
                    PlayerName = playerName,
                };
                GhostGameObject.BroadcastRPC(joinRpc);
            }

            UpdateServerMatchClock(deltaTime, buffer);
            UpdateServerRematch(deltaTime, rematchVotes);
        }

        public void UpdateClient(float deltaTime)
        {
            if (!GhostGameObject.IsGhostLinked()) return;

            LogClientMatchConfigOnce();
            LogClientScoreContractOnce();
            LogClientWeaponPickupStateChanges();
            UpdateClientMatchClock(deltaTime);
            SendPendingClientRematchVoteRequest();
            LogClientRematchVoteContractIfChanged();

            // Consume any kill feed RPCs received this frame
            while (GhostGameObject.ConsumeRPC(out KillFeedEntryRpc killFeedRpc))
            {
                // Invoke the event for the UI to handle
                ActionFeed.Instance.AnnounceKill(killFeedRpc.KillerName.ToString(),
                    killFeedRpc.VictimName.ToString());
            }

            while (GhostGameObject.ConsumeRPC(out PlayerJoinedEntryRpc joinRpc))
            {
                ActionFeed.Instance.AnnouncePlayerJoined(joinRpc.PlayerName.ToString());
            }
        }

        private void LogClientWeaponPickupStateChanges()
        {
            var states = GhostGameObject.GetGhostDynamicBuffer<WeaponPickupStateEntry>();
            for (int i = 0; i < states.Length; i++)
            {
                WeaponPickupStateEntry entry = states[i];
                if (_clientPickupStateRevisions.TryGetValue(entry.PickupId, out uint revision) &&
                    revision == entry.Revision)
                {
                    continue;
                }

                _clientPickupStateRevisions[entry.PickupId] = entry.Revision;
                Debug.Log(
                    $"[Client][WeaponPickupState] id={entry.PickupId}, weapon={entry.WeaponId}, " +
                    $"available={entry.Available}, revision={entry.Revision}.");
            }
        }

        private void SendPendingClientRematchVoteRequest()
        {
            if (!_clientRematchVoteRequestPending)
            {
                return;
            }

            if (!IsMatchFinished)
            {
                _clientRematchVoteRequestPending = false;
                return;
            }

            EntityCommandBuffer ecb = global::GhostGameObject.UpdateEntityCommandBuffer;
            Entity rpcEntity = ecb.CreateEntity();
            ecb.AddComponent(rpcEntity, new ClientSetRematchVoteRpc
            {
                WantsRematch = _clientPendingRematchVote ? (byte)1 : (byte)0
            });
            ecb.AddComponent(rpcEntity, new SendRpcCommandRequest());
            _clientRematchVoteRequestPending = false;

            Debug.Log(
                $"[Client][RematchVote] Requested wantsRematch={_clientPendingRematchVote}.");
        }

        private void LogClientRematchVoteContractIfChanged()
        {
            if (!IsMatchFinished)
            {
                _clientLastLoggedRematchRevision = 0;
                return;
            }

            if (!TryGetRematchState(out RematchState state) ||
                state.Revision == _clientLastLoggedRematchRevision)
            {
                return;
            }

            _clientLastLoggedRematchRevision = state.Revision;
            Debug.Log(
                $"[Client][RematchVote] Replicated votes={state.ActiveVotes}/{state.RequiredVotes}, " +
                $"eligible={state.EligiblePlayers}, phase={(RematchPhase)state.Phase}, " +
                $"countdown={state.CountdownSeconds}s.");
        }

        private static void EnsureRematchVoteEntry(
            DynamicBuffer<RematchVoteEntry> votes,
            int networkId)
        {
            for (int i = 0; i < votes.Length; i++)
            {
                if (votes[i].NetworkId == networkId)
                {
                    return;
                }
            }

            votes.Add(new RematchVoteEntry
            {
                NetworkId = networkId,
                WantsRematch = 0
            });
        }

        private static int CountActiveRematchVotes(DynamicBuffer<RematchVoteEntry> votes)
        {
            int count = 0;
            for (int i = 0; i < votes.Length; i++)
            {
                if (votes[i].WantsRematch != 0)
                {
                    count++;
                }
            }

            return count;
        }

        private void UpdateServerRematch(
            float deltaTime,
            DynamicBuffer<RematchVoteEntry> votes)
        {
            int eligiblePlayers = votes.Length;
            int activeVotes = CountActiveRematchVotes(votes);
            int requiredVotes = CalculateRequiredRematchVotes(eligiblePlayers);
            RematchPhase phase = RematchPhase.Idle;
            int countdownSeconds = 0;

            if (!_serverMatchFinished)
            {
                _serverRematchCountdownActive = false;
                _serverRematchReady = false;
                _serverRematchCountdownRemaining = RematchCountdownDurationSeconds;
            }
            else if (_serverRematchReady)
            {
                phase = RematchPhase.Ready;
            }
            else
            {
                bool thresholdReached =
                    eligiblePlayers >= MinimumRematchVotes &&
                    activeVotes >= requiredVotes;

                if (thresholdReached)
                {
                    if (!_serverRematchCountdownActive)
                    {
                        _serverRematchCountdownActive = true;
                        _serverRematchCountdownRemaining = RematchCountdownDurationSeconds;
                        Debug.Log(
                            $"[Server][Rematch] Threshold reached ({activeVotes}/{requiredVotes}). " +
                            $"Starting {RematchCountdownDurationSeconds:0}s countdown.");
                    }

                    _serverRematchCountdownRemaining = Mathf.Max(
                        0f,
                        _serverRematchCountdownRemaining - deltaTime);

                    if (_serverRematchCountdownRemaining <= 0f)
                    {
                        _serverRematchCountdownActive = false;
                        _serverRematchReady = true;
                        phase = RematchPhase.Ready;
                        Debug.Log(
                            "[Server][Rematch] Countdown completed. Restart signal is ready for F6.5.");
                    }
                    else
                    {
                        phase = RematchPhase.CountingDown;
                        countdownSeconds = Mathf.CeilToInt(_serverRematchCountdownRemaining);
                    }
                }
                else
                {
                    if (_serverRematchCountdownActive)
                    {
                        Debug.Log(
                            $"[Server][Rematch] Countdown cancelled ({activeVotes}/{requiredVotes}).");
                    }

                    _serverRematchCountdownActive = false;
                    _serverRematchCountdownRemaining = RematchCountdownDurationSeconds;
                }
            }

            PublishRematchState(
                activeVotes,
                requiredVotes,
                eligiblePlayers,
                countdownSeconds,
                phase);
        }

        private void BeginServerCoreRestart(
            DynamicBuffer<PlayerScoreEntry> scores,
            DynamicBuffer<RematchVoteEntry> votes)
        {
            for (int i = 0; i < scores.Length; i++)
            {
                PlayerScoreEntry score = scores[i];
                score.Kills = 0;
                score.Accidents = 0;
                scores[i] = score;
            }

            for (int i = 0; i < votes.Length; i++)
            {
                RematchVoteEntry vote = votes[i];
                vote.WantsRematch = 0;
                votes[i] = vote;
            }

            _killQueue.Clear();
            _joinedQueue.Clear();
            _serverMatchStarted = false;
            _serverRestartPending = true;
            _serverPlayerLifecycleResetCompleted = false;
            AdvanceServerRoundSequence();
            _serverRestartSequence = _serverRoundSequence;
            _serverRematchCountdownActive = false;
            _serverRematchReady = false;
            _serverRematchCountdownRemaining = RematchCountdownDurationSeconds;
            _serverRemainingTime = ReadGhostComponentData<ServerMatchConfig>().DurationSeconds;
            _serverSyncTimer = 0f;

            PublishMatchState(MatchPhase.Restarting);
            PublishRematchState(
                activeVotes: 0,
                requiredVotes: CalculateRequiredRematchVotes(votes.Length),
                eligiblePlayers: votes.Length,
                countdownSeconds: 0,
                phase: RematchPhase.Idle);

            Debug.Log(
                $"[Server][Rematch] Core reset started. Scores and votes cleared; " +
                $"clock restored to {FormatTime(_serverRemainingTime)}. Waiting for player " +
                $"lifecycle reset { _serverRestartSequence }.");
        }

        private void CompleteServerCoreRestart()
        {
            _serverRestartPending = false;
            _serverPlayerLifecycleResetCompleted = false;
            _serverMatchFinished = false;
            _serverMatchStarted = true;
            _serverSyncTimer = 0f;
            PublishMatchState(MatchPhase.Running);

            Debug.Log("[Server][Rematch] Core reset completed. Match is running.");
        }

        private void PublishRematchState(
            int activeVotes,
            int requiredVotes,
            int eligiblePlayers,
            int countdownSeconds,
            RematchPhase phase)
        {
            RematchState current = ReadGhostComponentData<RematchState>();
            if (current.ActiveVotes == activeVotes &&
                current.RequiredVotes == requiredVotes &&
                current.EligiblePlayers == eligiblePlayers &&
                current.CountdownSeconds == countdownSeconds &&
                current.Phase == (byte)phase &&
                current.Revision != 0)
            {
                return;
            }

            WriteGhostComponentData(new RematchState
            {
                ActiveVotes = activeVotes,
                RequiredVotes = requiredVotes,
                EligiblePlayers = eligiblePlayers,
                CountdownSeconds = countdownSeconds,
                Phase = (byte)phase,
                Revision = current.Revision + 1
            });
        }

        private void EnsureServerMatchInitialized()
        {
            if (_serverMatchInitialized)
            {
                return;
            }

            _serverMatchInitialized = true;
            ServerMatchConfig matchConfig = BuildValidatedServerMatchConfig();
            WriteGhostComponentData(matchConfig);
            _serverRemainingTime = matchConfig.DurationSeconds;
            _serverSyncTimer = 0f;
            PublishMatchState(MatchPhase.WaitingForPlayers);

            Debug.Log(
                $"[Server][MatchConfig] Published duration={matchConfig.DurationSeconds:0.##}s, " +
                $"respawn={matchConfig.RespawnDelaySeconds:0.##}s, maxPlayers={matchConfig.MaxPlayers}.");
        }

        private ServerMatchConfig BuildValidatedServerMatchConfig()
        {
            float durationSeconds = m_MatchDurationSeconds;
            if (GameSettings.Instance != null &&
                GameSettings.Instance.TryGetDirectHostMatchDuration(out float directHostDurationSeconds))
            {
                durationSeconds = directHostDurationSeconds;
            }

            return new ServerMatchConfig
            {
                DurationSeconds = Mathf.Max(1f, durationSeconds),
                RespawnDelaySeconds = Mathf.Max(0f, m_RespawnDelaySeconds),
                MaxPlayers = Mathf.Clamp(m_MaxPlayers, 2, DefaultMaxPlayers)
            };
        }

        private float GetConfiguredDurationOrDefault()
        {
            return TryGetMatchConfig(out ServerMatchConfig config)
                ? config.DurationSeconds
                : DefaultMatchDurationSeconds;
        }

        private void LogClientMatchConfigOnce()
        {
            if (_clientMatchConfigLogged || !TryGetMatchConfig(out ServerMatchConfig config))
            {
                return;
            }

            _clientMatchConfigLogged = true;
            Debug.Log(
                $"[Client][MatchConfig] Received duration={config.DurationSeconds:0.##}s, " +
                $"respawn={config.RespawnDelaySeconds:0.##}s, maxPlayers={config.MaxPlayers}.");
        }

        private void LogServerScoreContractOnce(DynamicBuffer<PlayerScoreEntry> scores)
        {
            if (_serverScoreContractLogged || scores.Length == 0)
            {
                return;
            }

            _serverScoreContractLogged = true;
            LogScoreContract("Server", scores[0]);
        }

        private void LogClientScoreContractOnce()
        {
            if (_clientScoreContractLogged)
            {
                return;
            }

            var scores = GhostGameObject.GetGhostDynamicBuffer<PlayerScoreEntry>();
            if (scores.Length == 0)
            {
                return;
            }

            _clientScoreContractLogged = true;
            LogScoreContract("Client", scores[0]);
        }

        private static void LogScoreContract(string source, PlayerScoreEntry score)
        {
            Debug.Log(
                $"[{source}][ScoreContract] player={score.PlayerName}, kills={score.Kills}, " +
                $"accidents={score.Accidents}, points={score.Points}.");
        }

        private void StartServerMatch()
        {
            _serverMatchStarted = true;
            _serverRemainingTime = ReadGhostComponentData<ServerMatchConfig>().DurationSeconds;
            _serverSyncTimer = 0f;
            AdvanceServerRoundSequence();
            PublishMatchState(MatchPhase.Running);

            Debug.Log(
                $"[Server][Match] Round {_serverRoundSequence} started. " +
                $"Duration: {FormatTime(_serverRemainingTime)}.");
        }

        private void AdvanceServerRoundSequence()
        {
            _serverRoundSequence++;
            if (_serverRoundSequence == 0)
            {
                _serverRoundSequence = 1;
            }

            Debug.Log($"[Server][RoundContract] round={_serverRoundSequence}.");
        }

        private void UpdateServerMatchClock(float deltaTime, DynamicBuffer<PlayerScoreEntry> scores)
        {
            if (!_serverMatchStarted || _serverMatchFinished)
            {
                return;
            }

            _serverRemainingTime = Mathf.Max(0f, _serverRemainingTime - deltaTime);
            _serverSyncTimer += deltaTime;

            if (_serverRemainingTime <= 0f)
            {
                _serverMatchFinished = true;
                PublishMatchState(MatchPhase.Finished);
                LogMatchResult("Server", scores);
                return;
            }

            if (_serverSyncTimer >= k_MatchSyncIntervalSeconds)
            {
                _serverSyncTimer %= k_MatchSyncIntervalSeconds;
                PublishMatchState(MatchPhase.Running);
            }
        }

        private void PublishMatchState(MatchPhase phase)
        {
            _serverSyncSequence++;
            WriteGhostComponentData(new MatchState
            {
                RemainingTime = _serverRemainingTime,
                Phase = (byte)phase,
                SyncSequence = _serverSyncSequence,
                RoundSequence = _serverRoundSequence
            });
        }

        private void UpdateClientMatchClock(float deltaTime)
        {
            MatchState matchState = ReadGhostComponentData<MatchState>();
            if (matchState.SyncSequence == 0)
            {
                return;
            }

            if (!_clientClockInitialized || matchState.SyncSequence != _lastClientSyncSequence)
            {
                _clientClockInitialized = true;
                _lastClientSyncSequence = matchState.SyncSequence;
                _clientRemainingTime = Mathf.Max(0f, matchState.RemainingTime);
                _clientMatchPhase = (MatchPhase)matchState.Phase;
            }

            if (matchState.RoundSequence != 0 &&
                matchState.RoundSequence != _clientLastLoggedRoundSequence)
            {
                _clientLastLoggedRoundSequence = matchState.RoundSequence;
                Debug.Log(
                    $"[Client][RoundContract] round={matchState.RoundSequence}, " +
                    $"phase={(MatchPhase)matchState.Phase}.");
            }

            if (_clientMatchPhase != MatchPhase.Finished)
            {
                _clientMatchFinishedLogged = false;
                _clientRematchVoteRequestPending = false;
            }

            if (_clientMatchPhase == MatchPhase.Running)
            {
                _clientRemainingTime = Mathf.Max(0f, _clientRemainingTime - deltaTime);
            }
            else if (_clientMatchPhase == MatchPhase.Finished && !_clientMatchFinishedLogged)
            {
                _clientMatchFinishedLogged = true;
                var scores = GhostGameObject.GetGhostDynamicBuffer<PlayerScoreEntry>();
                LogMatchResult("Client", scores);
            }
        }

        private static void LogMatchResult(string source, DynamicBuffer<PlayerScoreEntry> scores)
        {
            if (scores.Length == 0)
            {
                Debug.Log($"[{source}][Match] Match finished with no players.");
                return;
            }

            int topPoints = int.MinValue;
            for (int i = 0; i < scores.Length; i++)
            {
                topPoints = Mathf.Max(topPoints, scores[i].Points);
            }

            int leaderCount = 0;
            var leaderNames = new StringBuilder();
            for (int i = 0; i < scores.Length; i++)
            {
                PlayerScoreEntry entry = scores[i];
                if (entry.Points != topPoints)
                {
                    continue;
                }

                if (leaderCount > 0)
                {
                    leaderNames.Append(", ");
                }

                leaderNames.Append(entry.PlayerName.ToString());
                leaderCount++;
            }

            if (leaderCount > 1)
            {
                Debug.Log(
                    $"[{source}][Match] Match finished. Top points: {topPoints}. Draw: {leaderNames}.");
            }
            else
            {
                Debug.Log(
                    $"[{source}][Match] Match finished. Top points: {topPoints}. Winner: {leaderNames}.");
            }
        }

        private static string FormatTime(float seconds)
        {
            int totalSeconds = Mathf.CeilToInt(Mathf.Max(0f, seconds));
            return $"{totalSeconds / 60:00}:{totalSeconds % 60:00}";
        }
    }

    public struct KillFeedEntryRpc : IRpcCommand
    {
        public FixedString64Bytes KillerName;
        public FixedString64Bytes VictimName;
    }

    public struct PlayerJoinedEntryRpc : IRpcCommand
    {
        public FixedString64Bytes PlayerName;
    }
}
