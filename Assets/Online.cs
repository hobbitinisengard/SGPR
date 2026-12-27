using RVP;
using System;
using System.Threading.Tasks;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

public class Online : NetworkBehaviour
{
	public static Online I;
	public NetworkVariable<bool> raceAlreadyStarted = new();
	readonly NetworkVariable<double> endraceDeadline = new();
	public bool RaceStartDateReceived { get; private set; }
	bool awaitingRaceStartDate;
	double raceStartServerTime;
	int raceStartRequestVersion;
	float nextRaceStartRequest;
	float nextLobbyParticipantCheck;
	public void PrepareRaceStartSynchronization()
	{
		raceStartRequestVersion++;
		RaceStartDateReceived = false;
		awaitingRaceStartDate = true;
		nextRaceStartRequest = 0;
	}
	private void Awake()
	{
		I = this;
	}
	public override void OnNetworkSpawn()
	{
		base.OnNetworkSpawn();
		if (!IsServer)
		{
			if (F.I.actionHappening == ActionHappening.InRace)
				PrepareRaceStartSynchronization();
			// The lobby may still be initializing or downloading its missing track.
			MultiPlayerSelector.I?.JoinRunningRaceWhenReady(requestEntry: true);
		}
	}
	public override void OnNetworkDespawn()
	{
		raceAlreadyStarted = new();
		awaitingRaceStartDate = false;
		RaceStartDateReceived = false;
		base.OnNetworkDespawn();
	}
	public void GibCar(Vector3 position, Quaternion rotation)
	{
		GibCarAtRpc(ServerC.I.PlayerMe.Id, position, rotation, RpcTarget.Server);
	}
	[Rpc(SendTo.SpecifiedInParams)]
	void GibCarAtRpc(string lobbyId, Vector3 position, Quaternion rotation, RpcParams ps)
	{
		RaceManager.I.SpawnCarForPlayer(ps.Receive.SenderClientId, lobbyId, position, rotation);
	}
	
	[Rpc(SendTo.Server)]
	public void CountdownTillForceEveryoneToResultsRpc(ulong winnerId, long raceStartTicks, RpcParams rpcParams = default)
	{
		// Only the finishing car's owner can announce this race's finish.
		// Ignore delayed announcements from a previous race or during countdown.
		if (rpcParams.Receive.SenderClientId != winnerId || F.I.gameMode != GameMode.Multiplayer ||
			F.I.actionHappening != ActionHappening.InRace || F.I.raceStartDate.Ticks != raceStartTicks ||
			CountDownSeq.Countdown > 0 || !RaceManager.I || !RaceManager.I.gameObject.activeInHierarchy)
			return;
		if (endraceDeadline.Value <= 0 && ResultsView.HasUnfinishedMultiplayerParticipants)
			endraceDeadline.Value = NetworkManager.ServerTime.Time + Info.AfterMultiPlayerRaceWaitForPlayersSeconds;
	}
	public void ResetEndraceCountdown()
	{
		if (IsServer) endraceDeadline.Value = 0;
	}
	void Update()
	{
		ReconcileRaceLobbyMembers();
		// A request can reach the host before its track/car has loaded. Retry
		// independently of HUD activation instead of accepting an invalid date.
		if (IsSpawned && !IsServer && awaitingRaceStartDate &&
			F.I.gameMode == GameMode.Multiplayer && F.I.actionHappening == ActionHappening.InRace &&
			RaceManager.I && RaceManager.I.gameObject.activeInHierarchy &&
			Time.realtimeSinceStartup >= nextRaceStartRequest)
			AskHostForRacestartdate();
		// The replicated deadline also survives a late HUD activation or joining
		// while the countdown is already running. All peers use server time.
		if (!IsSpawned || F.I.gameMode != GameMode.Multiplayer ||
			F.I.actionHappening != ActionHappening.InRace || !RaceManager.I ||
			!RaceManager.I.gameObject.activeInHierarchy || !RaceManager.I.hud)
			return;
		if (RaceManager.I.RestartInProgress) return;
		var timer = RaceManager.I.hud.endraceTimer;
		if (timer) timer.SetNetworkDeadline(DateTime.UtcNow < F.I.raceStartDate ? 0 : endraceDeadline.Value);
	}

	void ReconcileRaceLobbyMembers()
	{
		if (!IsSpawned || !IsServer || F.I.gameMode != GameMode.Multiplayer ||
			F.I.actionHappening != ActionHappening.InRace || !RaceManager.I ||
			RaceManager.I.RestartInProgress || !ServerC.I || ServerC.I.lobby == null ||
			Time.realtimeSinceStartup < nextLobbyParticipantCheck) return;
		nextLobbyParticipantCheck = Time.realtimeSinceStartup + .5f;
		var disconnectedClients = new HashSet<ulong>();
		foreach (var car in F.I.s_cars)
		{
			if (!car || !car.IsSpawned) continue;
			string lobbyPlayerId = car.LobbyPlayerId;
			// CPU cars have no lobby identity. A lost lobby membership counts as
			// a disconnect even when the player's Relay transport is still alive.
			if (string.IsNullOrEmpty(lobbyPlayerId) ||
				ServerC.I.lobby.Players.Exists(player => player.Id == lobbyPlayerId)) continue;
			if (!ResultsView.IsDisconnected(car.OwnerClientId))
			{
				ResultsView.MarkDisconnected(car.OwnerClientId);
				ClientDisconnected(car.OwnerClientId);
			}
			disconnectedClients.Add(car.OwnerClientId);
		}
		// Disconnect outside the car enumeration: despawning modifies s_cars.
		foreach (ulong clientId in disconnectedClients)
			if (clientId != Unity.Netcode.NetworkManager.ServerClientId &&
				NetworkManager.ConnectedClients.ContainsKey(clientId))
				NetworkManager.DisconnectClient(clientId);
	}

	public void ClientDisconnected(ulong id)
	{
		ClientDisconnectedRpc(id);
	}
	[Rpc(SendTo.Everyone)]
	void ClientDisconnectedRpc(ulong id)
	{
		if (F.I.actionHappening == ActionHappening.InRace)
			ResultsView.MarkDisconnected(id);
		else
			ResultsView.Remove(id);
	}

	[Rpc(SendTo.Everyone)]
	public void CompleteSurvivalRaceRpc(ulong winnerId, long raceStartTicks, RpcParams rpc = default)
	{
		if (rpc.Receive.SenderClientId != Unity.Netcode.NetworkManager.ServerClientId ||
			F.I.gameMode != GameMode.Multiplayer || F.I.raceStartDate.Ticks != raceStartTicks ||
			F.I.actionHappening != ActionHappening.InRace || !RaceManager.I ||
			RaceManager.I.RestartInProgress) return;
		ResetEndraceCountdown();
		foreach (var car in F.I.s_cars)
			if (car && car.OwnerClientId == winnerId)
			{
				RaceManager.I.CompleteSurvivalRace(car);
				break;
			}
	}

	public void EndRaceByTimeout()
	{
		if (!IsServer) return;
		// One host snapshot supplies the same order to every peer before stopping
		// race clocks. Locally elapsed countdowns and truncated times are not ranks.
		var cars = new List<VehicleParent>(F.I.s_cars);
		cars.RemoveAll(car => !car || !car.raceBox || !car.raceBox.enabled);
		cars.Sort((a, b) =>
		{
			int order = b.raceBox.RaceProgressLaps.CompareTo(a.raceBox.RaceProgressLaps);
			return order != 0 ? order : a.OwnerClientId.CompareTo(b.OwnerClientId);
		});
		var ids = new ulong[cars.Count];
		for (int i = 0; i < cars.Count; i++) ids[i] = cars[i].OwnerClientId;
		EndRaceByTimeoutRpc(ids);
	}
	[Rpc(SendTo.Everyone)]
	void EndRaceByTimeoutRpc(ulong[] unfinishedPlayers)
	{
		ResultsView.PreserveTimeoutPositions(unfinishedPlayers);
		RaceManager.I.StopRaceAfterTimeout();
	}

	public void PublishRaceStart(DateTime raceStartDate)
	{
		if (!IsServer || !IsSpawned || raceStartDate == DateTime.MinValue) return;
		// ServerTime is monotonic and synchronized between peers, unlike wall
		// clocks. Sending an absolute local DateTime made clock skew shift the
		// countdown and could make clients begin after the host had already started.
		double remaining = Math.Max(0, (raceStartDate - DateTime.UtcNow).TotalSeconds);
		raceStartServerTime = NetworkManager.ServerTime.Time + remaining;
		// Send at the same moment the host activates its countdown. Clients waiting
		// for the host no longer depend on a request/response round trip.
		BroadcastRacestartdateRpc(raceStartServerTime);
	}
	[Rpc(SendTo.NotServer)]
	private void BroadcastRacestartdateRpc(double startServerTime, RpcParams ps = default)
	{
		if (ps.Receive.SenderClientId != Unity.Netcode.NetworkManager.ServerClientId ||
			F.I.gameMode != GameMode.Multiplayer || F.I.actionHappening != ActionHappening.InRace ||
			!RaceManager.I || !RaceManager.I.gameObject.activeInHierarchy) return;
		ApplyRaceStartTime(startServerTime);
	}
	void ApplyRaceStartTime(double startServerTime)
	{
		if (IsServer) return;
		awaitingRaceStartDate = false;
		RaceStartDateReceived = true;
		double remaining = Math.Max(0, startServerTime - NetworkManager.ServerTime.Time);
		F.I.raceStartDate = DateTime.UtcNow.AddSeconds(remaining);
		CountDownSeq.Countdown = (float)remaining;
		// A delayed correction must never leave a positive, frozen countdown
		// after its coroutine has already deactivated itself.
		if (remaining > 0 && RaceManager.I.playerCar &&
			RaceManager.I.hud.gameObject.activeInHierarchy && !RaceManager.I.RestartInProgress)
			RaceManager.I.countDownSeq.gameObject.SetActive(true);
	}
	public void AskHostForRacestartdate()
	{
		awaitingRaceStartDate = true;
		nextRaceStartRequest = Time.realtimeSinceStartup + 1f;
		if (IsSpawned && !IsServer)
			AskHostForRacestartdateRpc(raceStartRequestVersion, RpcTarget.Server);
	}
	[Rpc(SendTo.SpecifiedInParams)]
	private void AskHostForRacestartdateRpc(int requestVersion, RpcParams ps)
	{
		if (!IsServer || !RaceManager.I || !RaceManager.I.gameObject.activeInHierarchy ||
			RaceManager.I.RestartInProgress || F.I.actionHappening != ActionHappening.InRace ||
			raceStartServerTime <= 0 || !RaceManager.I.RaceStartPrepared) return;
		TellRacestartdateRpc(requestVersion, raceStartServerTime,
			RpcTarget.Single(ps.Receive.SenderClientId, RpcTargetUse.Temp));
	}
	[Rpc(SendTo.SpecifiedInParams)]
	private void TellRacestartdateRpc(int requestVersion, double startServerTime, RpcParams ps)
	{
		if (ps.Receive.SenderClientId != Unity.Netcode.NetworkManager.ServerClientId ||
			requestVersion != raceStartRequestVersion || startServerTime <= 0 ||
			F.I.gameMode != GameMode.Multiplayer || F.I.actionHappening != ActionHappening.InRace ||
			!RaceManager.I || !RaceManager.I.gameObject.activeInHierarchy) return;
		ApplyRaceStartTime(startServerTime);
	}
}
