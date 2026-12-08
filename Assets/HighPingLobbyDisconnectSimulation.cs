#if UNITY_EDITOR
using System;
using RVP;
using Unity.Services.Authentication;
using Unity.Services.Lobbies;
using UnityEngine;

// Deliberate lobby eviction reproduces the failure without cutting the NGO/Relay socket.
// This behaviour exists only in the tagged Editor process, never in player builds.
public sealed class HighPingLobbyDisconnectSimulation : MonoBehaviour
{
    public bool simulateLobbyDisconnect = true;
    [Min(0)] public float secondsAfterRaceStart = 20;
    float raceActiveSince = -1;
    string attemptedLobbyId;
    bool removing;

    void Update()
    {
        var server = ServerC.I;
        bool ready = simulateLobbyDisconnect && server && server.lobby != null &&
            server.networkManager && server.networkManager.IsConnectedClient &&
            !server.networkManager.IsServer && F.I && F.I.gameMode == GameMode.Multiplayer &&
            F.I.actionHappening == ActionHappening.InRace && RaceManager.I &&
            !RaceManager.I.RestartInProgress && RaceManager.I.playerCar &&
            RaceManager.I.playerCar.originalVehiclePhysics != null &&
            F.I.raceStartDate != DateTime.MinValue && DateTime.UtcNow >= F.I.raceStartDate;
        if (!ready) { raceActiveSince = -1; return; }
        if (HighPingNetworkSimulation.IsLobbyDisconnected(server.lobby.Id) ||
            attemptedLobbyId == server.lobby.Id || removing) return;
        if (raceActiveSince < 0) raceActiveSince = Time.realtimeSinceStartup;
        if (Time.realtimeSinceStartup - raceActiveSince >= secondsAfterRaceStart)
            DisconnectLobbyOnly();
    }

    [ContextMenu("Simulate lobby disconnect (keep Relay)")]
    public async void DisconnectLobbyOnly()
    {
        var server = ServerC.I;
        if (removing || !server || server.lobby == null || !server.networkManager ||
            !server.networkManager.IsConnectedClient || server.networkManager.IsServer) return;
        string lobbyId = server.lobby.Id;
        if (HighPingNetworkSimulation.IsLobbyDisconnected(lobbyId)) return;
        attemptedLobbyId = lobbyId;
        removing = true;
        // Freeze this client's lobby snapshot before the removal event arrives.
        // It intentionally keeps racing over Relay with an obsolete lobby copy.
        HighPingNetworkSimulation.SetLobbyDisconnected(lobbyId);
        try
        {
            await LobbyService.Instance.RemovePlayerAsync(lobbyId, AuthenticationService.Instance.PlayerId);
            Debug.Log("[HighPing] Removed this player from lobby; Relay remains connected. " +
                "Lobby requests/events are blocked locally to simulate lobby-only connection loss.", this);
        }
        catch (Exception exception)
        {
            HighPingNetworkSimulation.SetLobbyDisconnected(null);
            Debug.LogWarning("[HighPing] Could not simulate lobby disconnect: " + exception.Message, this);
        }
        finally { removing = false; }
    }
}
#endif
