using System.Collections.Generic;
using System.Text;
using Unity.Collections;
using Unity.Entities;
using Unity.NetCode;
using UnityEngine;
using Unity.MP_FPS.UI;

// This is a server-owned ghost singleton with one registered instance per world/role.
// On the server, its entity can be found by querying for the PlayerScoreEntry buffer.
namespace Gameplay.Leaderboard
{
    [ResetOnPlayMode(resetMethod: "ResetLeaderboardStaticState")]
    public class LeaderboardManager : GhostSingleton<LeaderboardManager>, IUpdateServer, IUpdateClient
    {
        private const float k_MatchSyncIntervalSeconds = 1f;

        [SerializeField, Min(1f)]
        private float m_MatchDurationSeconds = 300f;

        private float _serverRemainingTime;
        private float _serverSyncTimer;
        private uint _serverSyncSequence;
        private bool _serverMatchInitialized;
        private bool _serverMatchStarted;
        private bool _serverMatchFinished;

        private float _clientRemainingTime;
        private uint _lastClientSyncSequence;
        private MatchPhase _clientMatchPhase;
        private bool _clientClockInitialized;
        private bool _clientMatchFinishedLogged;

        public enum MatchPhase : byte
        {
            WaitingForPlayers,
            Running,
            Finished
        }

        public struct MatchState : IComponentData
        {
            [GhostField] public float RemainingTime;
            [GhostField] public byte Phase;
            [GhostField] public uint SyncSequence;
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
            [GhostField] public int Deaths;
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

            // The final standings are immutable. Connections can still be cleaned up,
            // but a disconnect must not change who won after the clock expired.
            if (_serverMatchFinished)
            {
                return;
            }

            if (GhostGameObject == null || !GhostGameObject.IsGhostLinked() || !GhostGameObject.World.IsCreated)
            {
                return;
            }

            var buffer = GhostGameObject.GetGhostDynamicBuffer<PlayerScoreEntry>();
            for (int i = 0; i < buffer.Length; i++)
            {
                if (buffer[i].NetworkId == networkId)
                {
                    buffer.RemoveAt(i);
                    return;
                }
            }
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
            for (int i = 0; i < buffer.Length; i++)
            {
                if (buffer[i].NetworkId == killer)
                {
                    var entry = buffer[i];
                    entry.Kills++;
                    buffer[i] = entry;
                    break;
                }
            }

            for (int i = 0; i < buffer.Length; i++)
            {
                if (buffer[i].NetworkId == victim)
                {
                    var entry = buffer[i];
                    entry.Deaths++;
                    buffer[i] = entry;
                    break;
                }
            }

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

        public void AddDeath(int networkId)
        {
            if (Role != MultiplayerRole.Server)
            {
                Debug.LogWarning("AddDeath can only be called on the server.");
                return;
            }

            if (!GhostGameObject.IsGhostLinked() || _serverMatchFinished) return;

            var buffer = GhostGameObject.GetGhostDynamicBuffer<PlayerScoreEntry>();
            for (int i = 0; i < buffer.Length; i++)
            {
                if (buffer[i].NetworkId == networkId)
                {
                    var entry = buffer[i];
                    entry.Deaths++;
                    buffer[i] = entry;
                    return;
                }
            }
        }

        public void AddEnvironmentalDeath(int networkId)
        {
            if (Role != MultiplayerRole.Server)
            {
                Debug.LogWarning("AddEnvironmentalDeath can only be called on the server.");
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
                entry.Kills--;
                entry.Deaths++;
                buffer[i] = entry;
                return;
            }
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
                return m_MatchDurationSeconds;
            }

            if (Role == MultiplayerRole.Server)
            {
                return Mathf.Max(0f, _serverRemainingTime);
            }

            return _clientClockInitialized
                ? Mathf.Max(0f, _clientRemainingTime)
                : m_MatchDurationSeconds;
        }

        public bool TryGetScoreSummary(int localNetworkId, out int localKills, out int topKills)
        {
            localKills = 0;
            topKills = 0;

            if (GhostGameObject == null || !GhostGameObject.IsGhostLinked() || !GhostGameObject.World.IsCreated)
            {
                return false;
            }

            bool foundLocalPlayer = false;
            var buffer = GhostGameObject.GetGhostDynamicBuffer<PlayerScoreEntry>();
            if (buffer.Length > 0)
            {
                topKills = buffer[0].Kills;
            }

            for (int i = 0; i < buffer.Length; i++)
            {
                PlayerScoreEntry entry = buffer[i];
                topKills = Mathf.Max(topKills, entry.Kills);

                if (entry.NetworkId == localNetworkId)
                {
                    localKills = entry.Kills;
                    foundLocalPlayer = true;
                }
            }

            return foundLocalPlayer;
        }

        public bool TryGetLocalMatchResult(int localNetworkId, out int points, out bool victory)
        {
            points = 0;
            victory = false;

            if (!IsMatchFinished ||
                !TryGetScoreSummary(localNetworkId, out points, out int topKills))
            {
                return false;
            }

            // Every player tied for the highest score wins, including a 0-0 draw.
            victory = points == topKills;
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
                        Deaths = 0
                    });
                    Debug.Log($"[Server] Added player {networkId} ({playerName}) to leaderboard from queue.");

                    // Announce join *after* successfully adding to the buffer
                    AnnouncePlayerJoined(playerName);

                    if (!_serverMatchStarted)
                    {
                        StartServerMatch();
                    }
                }
            }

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
                ActionFeed.Instance.AnnounceKill(killerName.ToString(), victimName.ToString());
            }

            while (_joinedQueue.Count > 0)
            {
                var playerName = _joinedQueue.Dequeue();

                var joinRpc = new PlayerJoinedEntryRpc
                {
                    PlayerName = playerName,
                };
                GhostGameObject.BroadcastRPC(joinRpc);
                ActionFeed.Instance.AnnouncePlayerJoined(playerName.ToString());
            }

            UpdateServerMatchClock(deltaTime, buffer);
        }

        public void UpdateClient(float deltaTime)
        {
            if (!GhostGameObject.IsGhostLinked()) return;

            UpdateClientMatchClock(deltaTime);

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

        private void EnsureServerMatchInitialized()
        {
            if (_serverMatchInitialized)
            {
                return;
            }

            _serverMatchInitialized = true;
            _serverRemainingTime = Mathf.Max(1f, m_MatchDurationSeconds);
            _serverSyncTimer = 0f;
            PublishMatchState(MatchPhase.WaitingForPlayers);
        }

        private void StartServerMatch()
        {
            _serverMatchStarted = true;
            _serverRemainingTime = Mathf.Max(1f, m_MatchDurationSeconds);
            _serverSyncTimer = 0f;
            PublishMatchState(MatchPhase.Running);

            Debug.Log($"[Server][Match] Match started. Duration: {FormatTime(_serverRemainingTime)}.");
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
                SyncSequence = _serverSyncSequence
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

            int topKills = int.MinValue;
            for (int i = 0; i < scores.Length; i++)
            {
                topKills = Mathf.Max(topKills, scores[i].Kills);
            }

            int winnerCount = 0;
            var winnerNames = new StringBuilder();
            for (int i = 0; i < scores.Length; i++)
            {
                PlayerScoreEntry entry = scores[i];
                if (entry.Kills != topKills)
                {
                    continue;
                }

                if (winnerCount > 0)
                {
                    winnerNames.Append(", ");
                }

                winnerNames.Append(entry.PlayerName.ToString());
                winnerCount++;
            }

            string resultType = winnerCount > 1 ? "shared victory" : "victory";
            Debug.Log(
                $"[{source}][Match] Match finished. Top score: {topKills}. {resultType}: {winnerNames}.");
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
