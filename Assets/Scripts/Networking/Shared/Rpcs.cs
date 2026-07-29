using Unity.Collections;
using Unity.NetCode;

namespace Unity.MP_FPS
{

    /// <summary>
    /// Client to server to request joinning current session. 
    /// </summary>
    public struct ClientJoinRequestRpc : IRpcCommand
    {
        public FixedString64Bytes PlayerName;
    }

    /// <summary>
    /// Client request a death + respawn from the server. For testing purposes.
    /// </summary>
    public struct ClientRequestRespawnRpc : IRpcCommand
    {
    }

    /// <summary>
    /// Requests an authoritative rematch-vote state change. The server derives
    /// the player identity from the RPC source connection; clients do not send it.
    /// </summary>
    public struct ClientSetRematchVoteRpc : IRpcCommand
    {
        public byte WantsRematch;
    }
}
