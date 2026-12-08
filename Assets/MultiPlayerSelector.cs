using RVP;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using TMPro;
using Unity.Netcode;
using Unity.Services.Authentication;
using Unity.Services.Lobbies;
using Unity.Services.Lobbies.Models;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
public class MultiPlayerSelector : TrackSelector
{
	public static MultiPlayerSelector I;
	public NetworkManager networkManager;
	public MainMenuView thisView;
	
	public LeaderBoardTable leaderboard;
	public TextMeshProUGUI ipText;
	public TextMeshProUGUI randomCarsText;
	public TextMeshProUGUI randomTracksText;
	public TextMeshProUGUI readyText;
	public TextMeshProUGUI scoringText;
	public TextMeshProUGUI roundText;
	public Button garageBtn;
	public Button tuningBtn;
	public GameObject dataTransferWnd;
	public TextMeshProUGUI dataTransferText;
	public CarSelector carSelector;
	
	public GameObject zippedTrackDataObjectPrefab;
	
	public SelectedPlayerActionWnd selectedPlayerActionWnd;

	bool lobbyInitialized;
	bool joiningRunningRace;
	bool pendingRaceEntry;
	bool raceEntryRequested;
	bool trackDownloadPending;
	string trackDownloadName;
	string trackDownloadLobby;
	bool readyClicked = false;
	[NonSerialized]
	public ZippedTrackDataObject zippedTrackDataObject;
	private Coroutine lobbyCntdwnCo;
	private float readyTimeoutTime;
	private float connectionTimeoutTime;
	private Coroutine afterEnabledCo;
	public bool Busy { get { return dataTransferWnd.activeSelf; } }

	bool OnLobbyExitAndWaitingForThisToBecomeActive;

	List<string> AvailableTracksForRandomSession = new();
	float clientConnectedTime;
	public string SelectedLobbyTrack => selectedTrack ? selectedTrack.name : persistentSelectedTrack;


	protected override void Awake()
	{
		ServerC.I.OnLobbyExit += OnLobbyExit;
		networkManager.OnTransportFailure += NetworkManager_OnTransportFailure;
		networkManager.OnClientDisconnectCallback += NetworkManager_OnClientDisconnectCallback;
		networkManager.OnClientConnectedCallback += NetworkManager_OnClientConnectedCallback;
		garageBtn.onClick.AddListener(() =>
		{
			if (F.I.scoringType == ScoringType.Championship)
			{
				carSelector.SetType(GarageType.Earned, ServerC.I.PlayerMe.ScoreGet());
			}
			else
			{
				carSelector.SetType(GarageType.Unlocked);
			}
		});
	}

	public void ShowPlayerActions(string playerId)
	{
		if (isActiveAndEnabled && selectedPlayerActionWnd && ServerC.I.lobby != null)
			selectedPlayerActionWnd.Show(playerId);
	}
	public bool ClosePlayerActions(MainMenuView view)
	{
		if (view != thisView || !selectedPlayerActionWnd || !selectedPlayerActionWnd.gameObject.activeSelf) return false;
		selectedPlayerActionWnd.Close();
		return true;
	}
	string handledHostLobbyId, handledHostPlayerId;
	public async Task HandleLobbyHostChangedAsync()
	{
		var server = ServerC.I;
		var lobby = server.lobby;
		if (lobby == null) return;
		// Both the transfer response and the lobby event can report the same change.
		if (handledHostLobbyId == lobby.Id && handledHostPlayerId == lobby.HostId) return;
		handledHostLobbyId = lobby.Id;
		handledHostPlayerId = lobby.HostId;
		string migrationLobbyId = lobby.Id;
		string newHostId = lobby.HostId;
		server.HostMigrationInProgress = true;
		server.heartbeatTimer.Pause();
		if (lobbyCntdwnCo != null) { StopCoroutine(lobbyCntdwnCo); lobbyCntdwnCo = null; }
		if (selectedPlayerActionWnd) selectedPlayerActionWnd.Close();
		server.ReadySet(PlayerState.InLobbyUnready);
		server.UpdatePlayerData();
		// Update the crown and READY prefix before awaiting the replacement Relay.
		UpdateInteractableButtons();
		EnableSelectionOfTracks(server.AmHost && !server.PlayerMe.ReadyGet());
		leaderboard.Refresh();
		if (newHostId != AuthenticationService.Instance.PlayerId) return;
		try
		{
			server.maxPlayers = lobby.MaxPlayers;
			string code = await server.StartRelay();
			if (!SameLobby(migrationLobbyId) || server.lobby.HostId != newHostId) return;
			if (string.IsNullOrEmpty(code))
				throw new InvalidOperationException("Could not create Relay for the new host.");
			server.lobby.Data[ServerC.k_relayCode] = new DataObject(DataObject.VisibilityOptions.Public, code);
			server.createdLobbyIds.Enqueue(migrationLobbyId);
			server.UpdateServerData();
		}
		catch (Exception exception) { Debug.LogError("Host migration failed: " + exception.Message); }
		finally
		{
			if (SameLobby(migrationLobbyId) && server.lobby.HostId == newHostId)
			{
				server.HostMigrationInProgress = false;
				server.heartbeatTimer.Start();
				UpdateInteractableButtons();
				leaderboard.Refresh();
			}
		}
	}
	public async Task<bool> GiveHostToPlayer(string playerId)
	{
		if (lobbyCntdwnCo != null) { StopCoroutine(lobbyCntdwnCo); lobbyCntdwnCo = null; }
		ServerC.I.ReadySet(PlayerState.InLobbyUnready);
		ServerC.I.UpdatePlayerData();
		return await ServerC.I.TransferHostAsync(playerId);
	}

	private void NetworkManager_OnClientConnectedCallback(ulong id)
	{
		if(F.I.minimized)
		{
			PlaySFX("fe-cardssuccess");
		}
		clientConnectedTime = Time.time;
	}
	// this event is called only on disconnecting client and the server
	private void NetworkManager_OnClientDisconnectCallback(ulong id)
	{
		if (!ServerC.I.HostMigrationInProgress && !networkManager.IsServer &&
			id == networkManager.LocalClientId)
		{
			ServerC.I.DisconnectFromLobby();
			return;
		}
		if (!ServerC.I.HostMigrationInProgress && networkManager.IsServer &&
			id != networkManager.LocalClientId && Online.I && Online.I.IsSpawned)
		{
			Online.I.ClientDisconnected(id);
		}
	}

	public void OnLobbyExit()
	{
		handledHostLobbyId = handledHostPlayerId = null;
		pendingRaceEntry = false;
		trackDownloadPending = false;
		trackDownloadLobby = null;
		dataTransferWnd.SetActive(false);
		if(!gameObject.activeInHierarchy)
		{
			OnLobbyExitAndWaitingForThisToBecomeActive = true;
			return;
		}
		thisView.GoBack(true);
		F.I.Rounds = 0;
		F.I.CurRound = 1;
		F.I.randomTracks = false;
		F.I.randomCars = false;
		F.I.actionHappening = ActionHappening.InLobby;
		AvailableTracksForRandomSession.Clear();
	}
	public void Callbacks_PlayerJoined(List<LobbyPlayerJoined> newPlayers)
	{
		if (ServerC.I.LobbyTrafficBlocked) return;
		clientConnectedTime = Time.time;
		maxCPURivals = F.I.maxCarsInRace - ServerC.I.lobby.Players.Count;

		if (F.I.s_raceType == RaceType.Knockout && F.I.actionHappening != ActionHappening.InRace)
		{
			if (ServerC.I.AmHost && ServerC.I.PlayerMe.ReadyGet())
			{
				SwitchReady();
				ServerC.I.UpdatePlayerData();
			}
			SwitchRivals();
		}
		foreach (var p in newPlayers)
		{
			F.I.chat.AddChatRowLocally(p.Player.NameGet(), F.I.LocStr("has joined the server"), Color.white, Color.grey);
		}
	}

	private void NetworkManager_OnTransportFailure()
	{
		if (ServerC.I.HostMigrationInProgress) return;
		ExitLobby();
	}
	public void ExitLobby()
	{
		if(!thisView.prevViewForbidden)
			ServerC.I.DisconnectFromLobby();
	}
	void OnApplicationQuit()
	{
		ServerC.I.DisconnectFromLobby();
	}
	protected override void OnEnable()
	{
		if (selectedPlayerActionWnd) selectedPlayerActionWnd.gameObject.SetActive(false);
		lobbyInitialized = false;
		raceEntryRequested = false;
		connectionTimeoutTime = Time.time;
		ResultsView.Clear();
		F.I.chat.UpdateCanvases();

		if (afterEnabledCo != null)
			StopCoroutine(afterEnabledCo);

		if (OnLobbyExitAndWaitingForThisToBecomeActive)
		{
			OnLobbyExitAndWaitingForThisToBecomeActive = false;
			OnLobbyExit();
			return;
		}

		ServerC.I.ReadySet(PlayerState.InLobbyUnready);
		ServerC.I.UpdatePlayerData();
		afterEnabledCo = StartCoroutine(EnableSeq());
	}
	IEnumerator EnableSeq()
	{
		thisView.prevViewForbidden = true; 

		if (ServerC.I.AmHost)
		{
			F.I.actionHappening = ActionHappening.InLobby;

			if (ServerC.I.ActionHappening != F.I.actionHappening)
			{
				ServerC.I.ActionHappening = F.I.actionHappening;
				ServerC.I.UpdateServerData();
			}
		}
		else
		{
			F.I.actionHappening = ServerC.I.ActionHappening;
			ServerC.I.DecodeConfig(ServerC.I.lobby.Data[ServerC.k_raceConfig].Value);
			F.I.s_trackName = ServerC.I.lobby.Data[ServerC.k_trackName].Value;
		}

		loadCo = true;
		base.OnEnable();
		while (loadCo) //wait for OnEnable to end
			yield return null;

		ResetButtons();

		dataTransferWnd.SetActive(trackDownloadPending);
		EnableSelectionOfTracks(ServerC.I.AmHost && !ServerC.I.PlayerMe.ReadyGet());

		// Load() can select a local fallback when the host's track is missing.
		// Restore the host's name before validating or requesting the download.
		if (!ServerC.I.AmHost)
			F.I.s_trackName = ServerC.I.lobby.Data[ServerC.k_trackName].Value;

		if (!ServerC.I.AmHost && !IsCurrentTrackSyncedWithServerTrack(ServerC.I.lobby.Data[ServerC.k_trackSHA].Value))
		{
			RequestTrackSequence();
		}

		leaderboard.Refresh();

		while(!Online.I.IsSpawned && Time.time - connectionTimeoutTime < 5)
		{
			yield return null;
		}
		thisView.prevViewForbidden = false;
		lobbyInitialized = true;
		JoinRunningRaceWhenReady();
	}
	bool SameLobby(string lobbyId) => this && ServerC.I && ServerC.I.lobby != null && ServerC.I.lobby.Id == lobbyId;

	public async void ZippedTrackDataObject_OnNewTrackArrived()
	{
		string lobbyId = trackDownloadLobby;
		if (!SameLobby(lobbyId)) return;
		try
		{
			// Stay in the lobby until the installed track has also reached the menu.
			while (!isActiveAndEnabled)
			{
				await Task.Delay(100);
				if (!SameLobby(lobbyId)) return;
			}
			string hostTrack = ServerC.I.lobby.Data[ServerC.k_trackName].Value;
			loadCo = true;
			StartCoroutine(Load(hostTrack, forceReload: true));
			while (loadCo)
			{
				await Task.Delay(100);
				if (!SameLobby(lobbyId)) return;
			}
			F.I.s_trackName = hostTrack;
		}
		catch (Exception exception) { Debug.LogError("Refreshing downloaded track failed: " + exception.Message); }
		finally
		{
			trackDownloadPending = false;
			dataTransferWnd.SetActive(false);
		}
		JoinRunningRaceWhenReady();
	}

	public async void JoinRunningRaceWhenReady(bool requestEntry = false)
	{
		if (raceEntryRequested) return;
		if (requestEntry) pendingRaceEntry = true;
		if (!pendingRaceEntry || joiningRunningRace || !ServerC.I ||
			ServerC.I.lobby == null || ServerC.I.AmHost) return;
		joiningRunningRace = true;
		string lobbyId = ServerC.I.lobby.Id;
		try
		{
			while (SameLobby(lobbyId))
			{
				// Online can spawn before EnableSeq has selected/checked the server track.
				if (!lobbyInitialized || loadCo || !isActiveAndEnabled)
				{
					if (RaceManager.I && RaceManager.I.gameObject.activeInHierarchy)
					{
						pendingRaceEntry = false;
						return;
					}
					await Task.Delay(100);
					continue;
				}
				if (ServerC.I.ActionHappening != ActionHappening.InRace)
				{
					pendingRaceEntry = false;
					return;
				}
				string trackName = ServerC.I.lobby.Data[ServerC.k_trackName].Value;
				string sha = ServerC.I.lobby.Data[ServerC.k_trackSHA].Value;
				bool trackReady = !trackDownloadPending && IsTrackSyncedWithServerTrack(trackName, sha);
				if (trackReady && Online.I && Online.I.IsSpawned)
				{
					F.I.s_trackName = trackName;
					F.I.actionHappening = ActionHappening.InRace;
					pendingRaceEntry = false;
					raceEntryRequested = true;
					thisView.ToRaceScene();
					return;
				}
				if (!trackDownloadPending && !trackReady) RequestTrackSequence();
				await Task.Delay(100);
			}
		}
		catch (Exception exception) { Debug.LogError("Joining running race failed: " + exception.Message); }
		finally { joiningRunningRace = false; }
	}
	public async void Callbacks_LobbyChanged(ILobbyChanges changes)
	{
		if (ServerC.I.LobbyTrafficBlocked) return;
		bool refreshLeaderboard = false;
		bool trackChanged = false;
		bool joinRunningRace = false;
		string changedRelayCode = null;
		if (changes.PlayerLeft.Changed)
		{ // PLAYER LEFT REQUIRES OLD LOBBY
			foreach (var pIndex in changes.PlayerLeft.Value)
			{
				var p = ServerC.I.lobby.Players[pIndex];
				F.I.chat.PlayerLeft(p);
				refreshLeaderboard = true;
				if(F.I.teams && p.SponsorGet() == F.I.s_PlayerCarSponsor)
				{ // cash earned by the leaving player is distributed evenly to his teammates
					int teammates = ServerC.I.lobby.Players.Count(pl => pl.SponsorGet() == F.I.s_PlayerCarSponsor) - 1;
					ServerC.I.ScoreSet(ServerC.I.PlayerMe.ScoreGet() + Mathf.RoundToInt(p.ScoreGet() / teammates));
				}
			}
		}
		if (changes.Data.Changed)
		{
			if (changes.Data.Value.ContainsKey(ServerC.k_raceConfig))
			{ // SCORING TYPE CHANGED
				string config = changes.Data.Value[ServerC.k_raceConfig].Value.Value;
				if (!ServerC.I.lobby.Data.TryGetValue(ServerC.k_raceConfig, out var previous) ||
					previous.Value != config)
				{
					ServerC.I.DecodeConfig(config);
					ResetButtons();
					refreshLeaderboard = true;
				}
			}
			if (ServerC.I.lobby.HostId != AuthenticationService.Instance.PlayerId || changes.HostId.Changed)
			{
				if (changes.Data.Value.ContainsKey(ServerC.k_relayCode))
				{
					string code = changes.Data.Value[ServerC.k_relayCode].Value.Value;
					if (!ServerC.I.lobby.Data.TryGetValue(ServerC.k_relayCode, out var previousCode) || previousCode.Value != code)
						changedRelayCode = code;
				}

				if (changes.Data.Value.ContainsKey(ServerC.k_trackName) || changes.Data.Value.ContainsKey(ServerC.k_trackSHA))
				{
					trackChanged = true;
				}

				if (changes.Data.Value.ContainsKey(ServerC.k_actionHappening))
				{
					var ah = (ActionHappening)Enum.Parse(typeof(ActionHappening), changes.Data.Value[ServerC.k_actionHappening].Value.Value);
					if (ah == ActionHappening.InRace)
					{
						joinRunningRace = true;
					}
				}
				if (ServerC.I.PlayerMe.ReadyGet())
				{ // CHANGE IN SERVER DATA TURNS OFF READY
					ServerC.I.ReadySet(false);
					SwitchReady(init: true);
				}
			}
		}
		try
		{
			changes.ApplyToLobby(ServerC.I.lobby); // from now on lobby updated 
			if (!ServerC.I.lobby.Players.Exists(player => player.Id == AuthenticationService.Instance.PlayerId))
			{
				ServerC.I.DisconnectFromLobby();
				return;
			}
		}
		catch
		{
			Debug.LogWarning("ApplyToLobby failed. fetching whole lobby");
			await ServerC.I.GetLobbyManually();
			OnEnable();
			return;
		}

		// Heartbeat/version/timestamp-only events still update the lobby model,
		// but must not rebuild controls or restart the lobby countdown.
		bool controlsChanged = changes.Data.Changed || changes.PlayerJoined.Changed ||
			changes.PlayerLeft.Changed || changes.PlayerData.Changed || changes.HostId.Changed;
		if (!controlsChanged) return;
		ServerC.I.UpdatePlayerData();

		if (trackChanged)
		{
			F.I.s_trackName = ServerC.I.lobby.Data[ServerC.k_trackName].Value;
			string newSha = ServerC.I.lobby.Data[ServerC.k_trackSHA].Value;
			Debug.Log("new trackname = " + F.I.s_trackName);

			if (!IsCurrentTrackSyncedWithServerTrack(newSha))
			{
				RequestTrackSequence();
			}
		}
		maxCPURivals = F.I.maxCarsInRace - ServerC.I.lobby.Players.Count;

		UpdateInteractableButtons();

		if (F.I.actionHappening == ActionHappening.InLobby && ServerC.I.AmHost 
			&& ServerC.I.readyPlayers == ServerC.I.lobby.Players.Count)
		{
			if (lobbyCntdwnCo != null)
				StopCoroutine(lobbyCntdwnCo);

			lobbyCntdwnCo = StartCoroutine(LobbyCountdown());
		}

		if (changes.HostId.Changed)
		{
			await HandleLobbyHostChangedAsync();
			refreshLeaderboard = true;
		}
		if (!string.IsNullOrEmpty(changedRelayCode) && ServerC.I.lobby.HostId != AuthenticationService.Instance.PlayerId)
		{
			ServerC.I.HostMigrationInProgress = true;
			try
			{
				await ServerC.I.JoinRelayByCode(changedRelayCode);
			}
			catch (Exception exception) { Debug.LogError("Connecting to new host failed: " + exception.Message); }
			finally
			{
				ServerC.I.HostMigrationInProgress = false;
				if (ServerC.I.lobby != null) UpdateInteractableButtons();
			}
			refreshLeaderboard = true;
		}
		if (changes.HostId.Changed || changedRelayCode != null)
		{
			UpdateInteractableButtons();
			EnableSelectionOfTracks(ServerC.I.AmHost && !ServerC.I.PlayerMe.ReadyGet());
		}
		if (refreshLeaderboard)
			leaderboard.Refresh();
		if (joinRunningRace) JoinRunningRaceWhenReady(requestEntry: true);

	}
	
	public void Callbacks_PlayerDataChanged(Dictionary<int, Dictionary<string, ChangedOrRemovedLobbyValue<PlayerDataObject>>> playerDatas)
	{
		if (ServerC.I.LobbyTrafficBlocked) return;
		leaderboard.Refresh();
		
		if(F.I.minimized && !dataTransferWnd.activeSelf)
		{
			var hostRdy = ServerC.I.Host.ReadyGet();
			if (hostRdy && !ServerC.I.PlayerMe.ReadyGet())
			{
				SwitchReady();
			}
		}
	}

	async void RequestTrackSequence()
	{
		if (!ServerC.I || ServerC.I.lobby == null || ServerC.I.AmHost || trackDownloadPending) return;
		trackDownloadPending = true;
		trackDownloadLobby = ServerC.I.lobby.Id;
		// Capture the authoritative name; the menu may select another local thumbnail meanwhile.
		trackDownloadName = ServerC.I.lobby.Data[ServerC.k_trackName].Value;
		string lobbyId = trackDownloadLobby;
		dataTransferText.text = $"Downloading track {trackDownloadName} from host..";
		dataTransferWnd.SetActive(true);
		UpdateInteractableButtons();
		try
		{
			while (!zippedTrackDataObject || !zippedTrackDataObject.IsSpawned)
			{
				await Task.Delay(100);
				if (!SameLobby(lobbyId))
				{
					trackDownloadPending = false;
					dataTransferWnd.SetActive(false);
					return;
				}
			}
			zippedTrackDataObject.RequestTrackUpdate(trackDownloadName);
		}
		catch (Exception exception)
		{
			trackDownloadPending = false;
			dataTransferWnd.SetActive(false);
			Debug.LogError("Track download failed: " + exception.Message);
		}
	}

	public new void ResetButtons()
	{
		Selectable selection = CaptureLobbySelection();
		base.ResetButtons();
		SwitchScoring(true);
		SwitchRandomCar(true);
		SwitchRandomTrack(true);
		UpdateInteractableButtons();
		SwitchReady(true);
		SwitchRound(true);
		RestoreLobbySelection(selection);
	}

	Selectable CaptureLobbySelection()
	{
		if (!isActiveAndEnabled || !thisView || !EventSystem.current) return null;
		GameObject selected = EventSystem.current.currentSelectedGameObject;
		if (!selected || !selected.transform.IsChildOf(thisView.transform)) return null;
		var selectable = selected.GetComponent<Selectable>();
		return selectable && selectable.IsActive() && selectable.IsInteractable() ? selectable : null;
	}
	void RestoreLobbySelection(Selectable selected)
	{
		// Restore only a selection cleared by this synchronous UI refresh. Do not
		// steal focus from chat, dialogs, another view, or a player's new selection.
		if (!selected || !isActiveAndEnabled || !EventSystem.current ||
			EventSystem.current.alreadySelecting || EventSystem.current.currentSelectedGameObject ||
			!selected.IsActive() || !selected.IsInteractable()) return;
		selected.Select();
	}

	void UpdateInteractableButtons()
	{
		Selectable selection = CaptureLobbySelection();
		bool isHost = ServerC.I.AmHost;
		readyText.text = (isHost ? F.I.LocStr("HOST") + " " : "") + F.I.LocStr("READY");
		bool notRdy = !ServerC.I.PlayerMe.ReadyGet();
		// Track browsing follows committed lobby state, not an attempted READY click.
		EnableSelectionOfTracks(isHost && notRdy);
		SwitchRound(true);
		//sortButton.gameObject.SetActive(isHost);
		//sortButton.buttonComponent.interactable = notRdy;
		garageBtn.interactable = notRdy && !F.I.randomCars;
		tuningBtn.interactable = notRdy;
		scoringText.transform.parent.GetComponent<Button>().interactable = isHost && notRdy;
		randomCarsText.transform.parent.GetComponent<Button>().interactable = isHost && notRdy;
		randomTracksText.transform.parent.GetComponent<Button>().interactable = isHost && notRdy;
		raceTypeButtonText.transform.parent.GetComponent<Button>().interactable = isHost && notRdy;
		lapsButtonText.transform.parent.GetComponent<Button>().interactable = isHost && notRdy && F.I.s_raceType != RaceType.Knockout;
		nightButtonText.transform.parent.GetComponent<Button>().interactable = isHost && notRdy;
		//CPULevelButtonText.transform.parent.GetComponent<Button>().interactable = isHost && notRdy;
		catchupButtonText.transform.parent.GetComponent<Button>().interactable = isHost && notRdy;
		wayButtonText.transform.parent.GetComponent<Button>().interactable = isHost && notRdy;
		roundText.transform.parent.GetComponent<Button>().interactable = isHost && notRdy;
		sponsorButtonText.transform.parent.gameObject.SetActive(isHost || F.I.teams);
		sponsorButtonText.transform.parent.GetComponent<Button>().interactable = (isHost || F.I.teams) && notRdy;
		RestoreLobbySelection(selection);
	}
	
	public void SwitchRandomCar(bool init = false)
	{
		if (!init)
		{
			F.I.randomCars = !F.I.randomCars;

			if (F.I.randomCars)
			{
				F.I.s_playerCarIdx = UnityEngine.Random.Range(0, F.I.cars.Length);
			}
			else
			{
				F.I.s_playerCarIdx = 0;
			}
		}
		

		ServerC.I.CarNameSet();
		randomCarsText.text = F.I.LocStr("Cars")+ ": " + (F.I.randomCars ? F.I.LocStr("Random") : F.I.LocStr("Select"));
		garageBtn.interactable = !F.I.randomCars;
	}
	void PickRandomTrack()
	{
		if (AvailableTracksForRandomSession.Count == 0)
			AvailableTracksForRandomSession.AddRange(F.I.tracks.Where(kv => kv.Value.valid && kv.Key.Length > 3).Select(kv => kv.Key));

		int randomTrkNr = UnityEngine.Random.Range(0, AvailableTracksForRandomSession.Count);

		F.I.s_trackName = AvailableTracksForRandomSession[randomTrkNr];
		ServerC.I.SetTrackName();
		Debug.Log(F.I.s_trackName);
		AvailableTracksForRandomSession.RemoveAt(randomTrkNr);
	}
	public void SwitchRandomTrack(bool init = false)
	{
		if (!init)
		{
			F.I.randomTracks = !F.I.randomTracks;
		}

		if (F.I.randomTracks)
		{
			EnableSelectionOfTracks(false);
			trackDescText.text = F.I.LocStr("Random");
		}
		else
		{
			EnableSelectionOfTracks(ServerC.I.AmHost);
		}
		SetTrackShaenigans();

		randomTracksText.text = F.I.LocStr("Tracks") + ":" + F.I.LocStr(F.I.randomTracks ? "Random" : "Select");
	}
	public async void SwitchReady(bool init = false)
	{
		if (readyClicked)
			return;

		readyClicked = true;

		if (!init && Time.time - readyTimeoutTime < 1)
			await Task.Delay(Mathf.RoundToInt((1 - (Time.time - readyTimeoutTime)) * 1000));

		var playerMe = ServerC.I.PlayerMe;
		bool amReady = !init && !playerMe.ReadyGet();

		try
		{
			// You can set ready in lobby only if nobody is racing
			if (!init)
			{
				readyTimeoutTime = Time.time;

				if (amReady && ServerC.I.AnyClientsStillInRace)
				{
					// Lobby events can lag or be lost. Confirm with the service before
					// blocking the next race based on a cached in-race flag.
					string lobbyId = ServerC.I.lobby.Id;
					await ServerC.I.GetLobbyManually();
					if (!isActiveAndEnabled || ServerC.I.lobby == null || ServerC.I.lobby.Id != lobbyId)
					{
						readyClicked = false;
						return;
					}
				}
				if (ServerC.I.HostMigrationInProgress || !Online.I.IsSpawned || ServerC.I.AnyClientsStillInRace || (amReady && Time.time - clientConnectedTime < 3))
				{
					if (Time.time - clientConnectedTime < 3)
						F.I.chat.AddChatRowLocally("", F.I.LocStr("A new player is synching right now..."), Color.grey, Color.grey);
					if (!Online.I.IsSpawned)
						F.I.chat.AddChatRowLocally("", F.I.LocStr("No synchronization. Try again or reconnect"), Color.grey, Color.grey);
					if (ServerC.I.AnyClientsStillInRace)
						F.I.chat.AddChatRowLocally("", F.I.LocStr("Some players haven't come back to lobby yet"), Color.grey, Color.grey);

					PlaySFX("fe-cardserror");
					readyClicked = false;
					return;
				}

				if (amReady)
				{
					if (F.I.randomCars)
					{
						F.I.s_playerCarIdx = UnityEngine.Random.Range(0, F.I.cars.Length);
					}

					if(F.I.teams && F.I.s_PlayerCarSponsor != ServerC.I.GetSponsor())
					{
						ServerC.I.ScoreSet(0);
						F.I.CurRound = 0;
					}

					ServerC.I.SponsorSet();

					if (ServerC.I.AmHost)
					{
						if (F.I.CurRound == 0 || F.I.Rounds != ServerC.I.GetRounds() || (F.I.Rounds > 0 && F.I.CurRound > F.I.Rounds)
							|| F.I.scoringType != ServerC.I.GetScoringType())
						{
							ServerC.I.ScoreSet(0);
							AvailableTracksForRandomSession.Clear();
							F.I.CurRound = 1;
						}

						if (F.I.randomTracks)
							PickRandomTrack();

						ServerC.I.SetTrackName();
						ServerC.I.UpdateServerData();
					}
				}
				
				ServerC.I.ReadySet(amReady);
				ServerC.I.CarNameSet();
				ServerC.I.UpdatePlayerData();
			}
		}
		catch (Exception e)
		{
			Debug.LogError("Ready switch failed: " + e.Message);
		}

		UpdateInteractableButtons();

		readyText.text = (ServerC.I.AmHost ? F.I.LocStr("HOST") + " " : "") + F.I.LocStr("READY");

		if (lobbyCntdwnCo != null)
			StopCoroutine(lobbyCntdwnCo);

		if ((ServerC.I.AmHost && ServerC.I.readyPlayers == ServerC.I.lobby.Players.Count))
		{
			lobbyCntdwnCo = StartCoroutine(LobbyCountdown());
		}

		leaderboard.Refresh();

		readyClicked = false;
	}
	bool IsTrackSyncedWithServerTrack(string trackName, string serverSha)
	{
		string path = Path.Combine(F.I.tracksPath, trackName);
		return F.I.tracks.ContainsKey(trackName) && File.Exists(path + ".data") &&
			File.Exists(path + ".track") && File.Exists(path + ".jpg") && F.I.SHA(path + ".data") == serverSha;
	}
	bool IsCurrentTrackSyncedWithServerTrack(string serverSha)
	{
		if (!IsTrackSyncedWithServerTrack(F.I.s_trackName, serverSha)) return false;
		MoveToSelectedTrack();
		return true;
	}
	public void MoveToSelectedTrack()
	{
		if (FindSelectedTrackEqualToTrackname())
		{
			SetTrackShaenigans();
		}
	}
	public void EnableSelectionOfTracks(bool enabled)
	{
		// remove it first to make sure we don't subscribe to event more than once
		// -= is not throwing
		F.I.move2Ref.action.performed -= CalculateTargetToSelect;
		if (isActiveAndEnabled && enabled && !F.I.randomTracks &&
			(!F.I.chat || !F.I.chat.texting) && ServerC.I && ServerC.I.lobby != null &&
			ServerC.I.AmHost && !ServerC.I.PlayerMe.ReadyGet())
			F.I.move2Ref.action.performed += CalculateTargetToSelect;
	}
	public void SwitchScoring(bool init)
	{
		int dir = 0;
		if (!init)
		{
			dir = F.I.shiftRef.action.ReadValue<float>() > 0.5f ? -1 : 1;
		}
		F.I.scoringType = (ScoringType)F.Wraparound((int)F.I.scoringType + dir, 0, Enum.GetNames(typeof(ScoringType)).Length - 1);
		scoringText.text = F.I.LocStr(F.I.scoringType.ToString());
	}
	public void SwitchRound(bool init = false)
	{
		if (!init)
		{
			if (F.I.shiftInputRef.action.ReadValue<float>() > 0.5f)
				F.I.Rounds -= 3;
			else
			{
				if (F.I.ctrlInputRef.action.ReadValue<float>() > 0.5f)
					F.I.Rounds -= 1;
				else if (F.I.altInputRef.action.ReadValue<float>() > 0.5f)
					F.I.Rounds += 1;
				else
					F.I.Rounds += 3;
			}
			//if (F.I.Rounds < 3)
			//	F.I.Rounds = 0;
		}

		F.I.Rounds = (byte)F.Wraparound(F.I.Rounds, 0, 99);

		
		if (ServerC.I.GetRounds() != F.I.Rounds && F.I.Rounds > 0)
			roundText.text = F.I.LocStr("Rounds") + ": " + F.I.Rounds;
		else
		{
			if (F.I.Rounds == 0)
				roundText.text = F.I.LocStr("Rounds") + ": " + F.I.LocStr("No limit");
			else
				roundText.text = $"{F.I.LocStr("Round")} {F.I.CurRound}/{F.I.Rounds}";
		}
	}

	IEnumerator LobbyCountdown()
	{
		yield return new WaitForSecondsRealtime(2.5f);
		if (ServerC.I.AmHost && !ServerC.I.HostMigrationInProgress && ServerC.I.readyPlayers == ServerC.I.lobby.Players.Count)
		{
			if (F.I.teams && ServerC.I.TeamsInLobby < 2)
			{
				F.I.chat.AddChatRowLocally("", F.I.LocStr("You need at least two teams"), Color.grey, Color.grey);
			}
			else
			{
				F.I.actionHappening = ActionHappening.InRace;
				ServerC.I.ActionHappening = F.I.actionHappening;
				ServerC.I.UpdateServerData();
				thisView.ToRaceScene();
			}
		}
	}
}

