using System.Threading.Tasks;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Lobbies.Models;
using Unity.Services.Lobbies;
using Unity.Services.Relay.Models;
using Unity.Services.Relay;
using UnityEngine;
using System.Collections.Generic;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Networking.Transport.Relay;
using System.Linq;
using System;
using System.Globalization;
using Random = UnityEngine.Random;
using System.Collections.Concurrent;
using RVP;
class SponsorScore
{
	public Livery sponsor;
	public int score;
}
public class ServerC : MonoBehaviour
{
	//public Dictionary<string, PlayerDataObject> playerMeData;
	//public Dictionary<string, DataObject> lobbyData;
	public enum EncryptionType
	{
		DTLS, // Datagram Transport Layer Security
		UDP
	}
	public static ServerC I;
	/// <summary>
	/// active players are connected to relay & lobby
	/// </summary>
	//public List<LobbyRelayId> activePlayers = new();
	public EncryptionType encryption = EncryptionType.DTLS;
	public bool isCreatingLobby { get; private set; }
	public string lobbyName;
	public string password;
	public int maxPlayers;
	public const int basePort = 7770;
	string connectionType => (encryption == EncryptionType.DTLS) ? "dtls" : "udp";

	const int lobbyHeartbeatInterval = 5;
	const int lobbyPollInterval = 60;
	public const string k_relayCode = "RelayJoinCode";
	public const string k_actionHappening = "ah";
	public const string k_lobbyCode = "lc";
	public const string k_gameVer = "gv";
	public const string k_openedUtc = "openedUtc";
	public const int serverListVisibilityDelayMs = 5000;
	public NetworkManager networkManager;
	public LobbyEventCallbacks callbacks = new();
	string callbacksLobbyId = "";
	public ConcurrentQueue<string> createdLobbyIds = new();
	public Lobby lobby;
	public bool LobbyTrafficBlocked
	{
		get
		{
#if UNITY_EDITOR
			return HighPingNetworkSimulation.IsLobbyDisconnected(lobby?.Id);
#else
			return false;
#endif
		}
	}
	public CountdownTimer heartbeatTimer = new(lobbyHeartbeatInterval);
	CountdownTimer pollForUpdatesTimer = new(lobbyPollInterval);
	bool updatingPlayer;
	readonly Dictionary<string, string> pendingPlayerData = new();
	int playerUpdateSession;

	public const string k_Ready = "r";
	public const string k_Sponsor = "s";
	public const string k_Name = "n";
	public const string k_carName = "c";
	public const string k_tuningClass = "tc";
	public const string k_score = "sc";

	public const string k_raceConfig = "e";
	public const string k_zippedTrack = "t";
	public const string k_duringRace = "d";
	public const string k_trackSHA = "ts";
	public const string k_trackName = "tn";
	public const int tickRate = 10;
	public event Action OnLobbyExit;
	private void Awake()
	{
		networkManager = GetComponent<NetworkManager>();
		I = this;

		heartbeatTimer.OnTimerStop += async () =>
		{
			await HandleHeartbeatAsync();
			if (!HostMigrationInProgress && lobby != null && lobby.HostId == AuthenticationService.Instance.PlayerId)
				heartbeatTimer.Start();
		};
		pollForUpdatesTimer.OnTimerStop += async () =>
		{
			await HandlePollForUpdateAsync();
			pollForUpdatesTimer.Start();
		};
	}
	public int readyPlayers
	{
		get
		{
			return lobby.Players.Count(p => p.ReadyGet());
		}
	}

	List<Player> RandomResults()
	{
		int playersNum = UnityEngine.Random.Range(1, 11);
		List<Player> players = new(playersNum);
		for (int i = 0; i < playersNum; ++i)
		{
			Dictionary<string, PlayerDataObject> Data = new()
			{
				[ServerC.k_Name] = new PlayerDataObject(PlayerDataObject.VisibilityOptions.Public,
					(i == 0) ? F.I.playerData.playerName : F.RandomString(F.R(3, 13))),
				[ServerC.k_Sponsor] = new PlayerDataObject(PlayerDataObject.VisibilityOptions.Public, (F.R(1, F.I.Liveries + 1)).ToString())
			};
			players.Add(new Player(data: Data));

			switch (F.I.scoringType)
			{
				case ScoringType.Championship:
					players[i].Data[ServerC.k_score] = new PlayerDataObject(PlayerDataObject.VisibilityOptions.Public, F.R(0, 10).ToString());
					break;
				case ScoringType.Points:
					players[i].Data[ServerC.k_score] = new PlayerDataObject(PlayerDataObject.VisibilityOptions.Public, F.R(0, 500).ToString());
					break;
				case ScoringType.Victory:
					players[i].Data[ServerC.k_score] = new PlayerDataObject(PlayerDataObject.VisibilityOptions.Public, F.R(0, 50).ToString());
					break;
				default:
					break;
			}
		}
		return players;
	}
	public Player[] ScoreSortedPlayers
	{
		get
		{
			// DEBUG
			//var lobbyPlayers = RandomResults();
			var lobbyPlayers = lobby.Players;

			Player[] players = new Player[lobbyPlayers.Count];
			for (int i = 0; i < lobbyPlayers.Count; ++i)
				players[i] = lobbyPlayers[i];

			// Team scoring
			if (F.I.teams)
			{
				List<SponsorScore> teamScores = new();

				foreach (var p in lobbyPlayers)
				{

					var playerSponsor = p.SponsorGet();
					var playerScore = p.ScoreGet();

					var teamScore = teamScores.Find(s => playerSponsor == s.sponsor);

					if (teamScore == null)
					{
						teamScores.Add(new SponsorScore { sponsor = playerSponsor, score = playerScore });
					}
					else
					{
						teamScore.score += playerScore;
					}
				}
				teamScores.Sort((y, x) => x.score.CompareTo(y.score));

				Array.Sort(players, (Player p2, Player p1) =>
				{
					Livery p1Sponsor = p1.SponsorGet();
					Livery p2Sponsor = p2.SponsorGet();
					var teamScoreA = teamScores.Find(s => s.sponsor == p1Sponsor).score;
					var teamScoreB = teamScores.Find(s => s.sponsor == p2Sponsor).score;
					return teamScoreA.CompareTo(teamScoreB);
				});
			}
			else
			{ // Individual scoring

				Array.Sort(players, (Player a, Player b) => b.ScoreGet().CompareTo(a.ScoreGet()));
			}
			return players;
		}
	}
	private async void Start()
	{
		await Authenticate();
	}
	private void Update()
	{
		heartbeatTimer.Tick(Time.deltaTime);
		pollForUpdatesTimer.Tick(Time.deltaTime);
	}
	void OnApplicationQuit()
	{
		DeleteEmptyLobbies();
	}

	public async void AddCallbacksToLobby()
	{
		if (callbacksLobbyId != lobby.Id)
		{
			callbacksLobbyId = lobby.Id;
			callbacks.PlayerDataChanged += MultiPlayerSelector.I.Callbacks_PlayerDataChanged;
			callbacks.LobbyChanged += MultiPlayerSelector.I.Callbacks_LobbyChanged;
			callbacks.PlayerJoined += MultiPlayerSelector.I.Callbacks_PlayerJoined;
			//Debug.Log("subscribe to lobby events");
			await Lobbies.Instance.SubscribeToLobbyEventsAsync(lobby.Id, callbacks);
		}
	}
	/// <summary>
	/// from 0 
	/// </summary>
	public int LeaderboardPos
	{
		get
		{
			Player[] sortedPlayers = new Player[lobby.Players.Count];
			for (int i = 0; i < sortedPlayers.Length; ++i)
				sortedPlayers[i] = lobby.Players[i];

			Array.Sort(sortedPlayers, (Player a, Player b) =>
			{
				return a.ScoreGet().CompareTo(b.ScoreGet());
			});

			int startingPos = Array.FindIndex(sortedPlayers, 0, p => p == PlayerMe);

			return startingPos;
		}
	}
	public void SetTrackName(string trackName = null)
	{
		// Publish name and checksum from one snapshot of the chosen track.
		trackName ??= F.I.s_trackName;
		string sha = F.I.SHA(F.I.tracksPath + trackName + ".data");
		lobby.Data[k_trackName] = new DataObject(DataObject.VisibilityOptions.Member, trackName);
		lobby.Data[k_trackSHA] = new DataObject(DataObject.VisibilityOptions.Member, sha);
	}
	bool disconnectingFromLobby;
	public async void DisconnectFromLobby()
	{
		if (lobby == null || disconnectingFromLobby) return;
		disconnectingFromLobby = true;
		string departingLobbyId = lobby.Id;
		try
		{
			HostMigrationInProgress = false;
			heartbeatTimer.Pause();
			pollForUpdatesTimer.Pause();
			playerUpdateSession++;
			pendingPlayerData.Clear();
			updatingPlayer = false;
			callbacks.PlayerDataChanged -= MultiPlayerSelector.I.Callbacks_PlayerDataChanged;
			callbacks.LobbyChanged -= MultiPlayerSelector.I.Callbacks_LobbyChanged;
			callbacks.PlayerJoined -= MultiPlayerSelector.I.Callbacks_PlayerJoined;
			callbacksLobbyId = "";

			RaceManager.I.playerCar = null;
			networkManager.Shutdown();
			// Leave the race locally before waiting for a possibly unavailable lobby
			// service. OnLobbyExit defers lobby navigation until its view reappears.
			OnLobbyExit?.Invoke();
			if (F.I.gameMode == GameMode.Multiplayer && RaceManager.I.gameObject.activeInHierarchy)
				RaceManager.I.BackToMenu(applyScoring: false);
			try
			{
				await LobbyService.Instance.RemovePlayerAsync(departingLobbyId, AuthenticationService.Instance.PlayerId);
				DeleteEmptyLobbies();
			}
			catch (Exception e)
			{
				// Membership may already have been removed by the service or host.
				Debug.LogWarning("Lobby cleanup after disconnect: " + e.Message);
			}
			Debug.Log("DISCONNECTED");
		}
		finally { disconnectingFromLobby = false; }
	}
	public async Task GetLobbyManually()
	{
		if (lobby == null || LobbyTrafficBlocked) return;
		string lobbyId = lobby.Id;
		int session = playerUpdateSession;
		var refreshed = await LobbyService.Instance.GetLobbyAsync(lobbyId);
		if (LobbyTrafficBlocked) return;
		// A slow fetch must not overwrite a newer event or another lobby session.
		if (session == playerUpdateSession && lobby != null && lobby.Id == lobbyId &&
			refreshed.Version >= lobby.Version)
		{
			lobby = refreshed;
			if (!lobby.Players.Exists(player => player.Id == AuthenticationService.Instance.PlayerId))
			{
				DisconnectFromLobby();
				return;
			}
			_ = PlayerMe; // Reapply local changes still awaiting acknowledgement.
		}
	}
	Dictionary<string, PlayerDataObject> InitializePlayerData()
	{
		playerUpdateSession++;
		pendingPlayerData.Clear();
		updatingPlayer = false;
		Dictionary<string, PlayerDataObject> playerMeData = new()
		{
			{
				k_carName, new PlayerDataObject(
					visibility: PlayerDataObject.VisibilityOptions.Member,
					value: F.I.cars[F.I.s_playerCarIdx].internalName)
			},
			{
				k_tuningClass, new PlayerDataObject(
					visibility: PlayerDataObject.VisibilityOptions.Member,
					value: LocalTuningClass)
			},
			{
				k_Name, new PlayerDataObject(
					visibility: PlayerDataObject.VisibilityOptions.Member,
					value: F.I.playerData.playerName)
			},
			{
				k_Ready, new PlayerDataObject(
					visibility: PlayerDataObject.VisibilityOptions.Member,
					value: ((int)PlayerState.InLobbyUnready).ToString())
			},
			{
				k_score, new PlayerDataObject(
					visibility: PlayerDataObject.VisibilityOptions.Member,
					value: "0")
			},
			{
				k_Sponsor, new PlayerDataObject(
					visibility: PlayerDataObject.VisibilityOptions.Member,
					value: ((int)F.I.s_PlayerCarSponsor).ToString())
			},
		};
		return playerMeData;
	}

	void DeleteEmptyLobbies()
	{
		

		while (createdLobbyIds.TryDequeue(out var lobbyId))
		{
			if (lobby.Players.Count == 1)
			{
				Debug.Log("Deleting lobby" + lobbyId);
				LobbyService.Instance.DeleteLobbyAsync(lobbyId);
			}
		}
	}
	public int TeamsInLobby
	{
		get
		{
			if (!F.I.teams || lobby == null)
				return 0;
			// Sponsor IDs start at 1 (Mysuko is 7), not at array index 0.
			// Random is not an assigned team and must not count as Team.
			var teams = new HashSet<Livery>();
			foreach (var player in lobby.Players)
			{
				Livery sponsor = player.SponsorGet();
				if ((int)sponsor >= 1 && (int)sponsor <= F.I.Liveries)
					teams.Add(sponsor);
			}
			return teams.Count;
		}
	}
	string EncodeConfig()
	{
		string encodeConfig =
			((int)F.I.scoringType).ToString()
			+ (F.I.randomCars ? "1" : "0")
			+ (F.I.randomTracks ? "1" : "0")
			+ ((int)F.I.s_raceType).ToString()
			+ (F.I.s_laps).ToString("D2")
			+ ((int)F.I.s_timeOfDay).ToString()
			+ ((int)F.I.s_cpuLevel).ToString()
			+ F.I.s_cpuRivals
			+ ((int)F.I.s_roadType).ToString()
			+ (F.I.teams ? "1" : "0")
			+ (F.I.catchup ? "1" : "0");

		if (AnyClientsStillInRace)
			encodeConfig += GetCurRound().ToString("D2") + GetRounds().ToString("D2");
		else
			encodeConfig += F.I.CurRound.ToString("D2") + F.I.Rounds.ToString("D2");

		return encodeConfig;
	}
	public void DecodeConfig(string data)
	{
		if (F.I.scoringType != (ScoringType)(data[0] - '0')) // char to int
		{
			F.I.scoringType = (ScoringType)(data[0] - '0');
			ScoreSet(0);
		}

		F.I.randomCars = data[1] == '1';
		F.I.randomTracks = data[2] == '1';
		F.I.s_raceType = (RaceType)(data[3] - '0');
		F.I.s_laps = int.Parse(data[4..6]);
		F.I.s_timeOfDay = (TimeOfDay)(data[6] - '0');
		F.I.s_cpuLevel = (CpuLevel)(data[7] - '0');
		F.I.s_cpuRivals = data[8] - '0';
		F.I.s_roadType = (PavementType)(data[9] - '0');
		F.I.catchup = false;
		F.I.teams = data[10] == '1';
		F.I.catchup = data[11] == '1';

		if (!AmHost)
		{
			F.I.CurRound = (byte)GetCurRound(data);
			var nRounds = (byte)GetRounds(data);

			if (F.I.Rounds != nRounds)
				ScoreSet(0);
			F.I.Rounds = nRounds;
		}

		if (!F.I.teams)
			F.I.s_PlayerCarSponsor = Livery.Random;
		if (F.I.teams && F.I.s_PlayerCarSponsor == Livery.Random)
			F.I.s_PlayerCarSponsor = Livery.TGR;
	}
	public Player Host
	{
		get
		{
			return lobby.Players.First(p => p.Id == lobby.HostId);
		}
	}

	public bool ServerInRace
	{
		get
		{
			string cfg = lobby.Data[k_raceConfig].Value;
			if (cfg.Length < 12)
				return false;
			return cfg[11] == '1';
		}
	}
	public async void UpdateServerData()
	{
		if (lobby == null || lobby.HostId != AuthenticationService.Instance.PlayerId) return;
		try
		{
			lobby.Data[k_raceConfig] = new DataObject(DataObject.VisibilityOptions.Member, EncodeConfig());

			UpdateLobbyOptions options = new()
			{
				Data = lobby.Data
			};
			await LobbyService.Instance.UpdateLobbyAsync(lobby.Id, options);
		}
		catch (LobbyServiceException e)
		{
			Debug.LogError("Failed to update server data: " + e.Message);
		}
	}
	void QueuePlayerValue(string key, string value, bool force = false)
	{
		var player = PlayerMe;
		if (!force && player.Data.TryGetValue(key, out var current) && current.Value == value) return;
		player.Data[key] = new PlayerDataObject(PlayerDataObject.VisibilityOptions.Member, value);
		pendingPlayerData[key] = value;
	}
	public async void UpdatePlayerData()
	{
		if (LobbyTrafficBlocked || updatingPlayer || lobby == null || pendingPlayerData.Count == 0) return;
		updatingPlayer = true;
		int session = playerUpdateSession;
		string lobbyId = lobby.Id;
		string playerId = AuthenticationService.Instance.PlayerId;
		int retryDelay = 1000;
		try
		{
			while (this && !LobbyTrafficBlocked && session == playerUpdateSession && lobby != null && lobby.Id == lobbyId && pendingPlayerData.Count > 0)
			{
				await Task.Delay(100);
				if (!this || LobbyTrafficBlocked || session != playerUpdateSession || lobby == null || lobby.Id != lobbyId) break;
				var snapshot = new Dictionary<string, string>(pendingPlayerData);
				var data = snapshot.ToDictionary(entry => entry.Key,
					entry => new PlayerDataObject(PlayerDataObject.VisibilityOptions.Member, entry.Value));
				try
				{
					await LobbyService.Instance.UpdatePlayerAsync(lobbyId, playerId, new UpdatePlayerOptions { Data = data });
					if (session != playerUpdateSession) break;
					// Remove only acknowledged values. Changes queued during this
					// request must be sent next, including a return from race to lobby.
					foreach (var entry in snapshot)
						if (pendingPlayerData.TryGetValue(entry.Key, out var latest) && latest == entry.Value)
							pendingPlayerData.Remove(entry.Key);
					retryDelay = 1000;
				}
				catch (LobbyServiceException e)
				{
					if (session != playerUpdateSession) break;
					Debug.LogWarning("Player data update will be retried: " + e.Message);
					await Task.Delay(retryDelay);
					retryDelay = Math.Min(10000, retryDelay * 2);
				}
			}
		}
		finally
		{
			if (session == playerUpdateSession) updatingPlayer = false;
		}
	}

	public Player PlayerMe
	{
		get
		{
			var player = lobby.Players.First(p => p.Id == AuthenticationService.Instance.PlayerId);
			// Delayed lobby events cannot overwrite our unacknowledged local state.
			foreach (var entry in pendingPlayerData)
				player.Data[entry.Key] = new PlayerDataObject(PlayerDataObject.VisibilityOptions.Member, entry.Value);
			return player;
		}
	}
	public bool AmHost
	{
		get
		{
			// Lobby ownership is authoritative while the Relay transport is being replaced.
			return F.I.gameMode != GameMode.Multiplayer ||
				(lobby != null ? lobby.HostId == AuthenticationService.Instance.PlayerId : networkManager.IsHost);
		}
	}
	public ActionHappening ActionHappening
	{
		get { return (ActionHappening)Enum.Parse(typeof(ActionHappening), lobby.Data[k_actionHappening].Value); }
		set { lobby.Data[k_actionHappening] = new DataObject(DataObject.VisibilityOptions.Public, value.ToString()); }
	}

	public bool AnyClientsStillInRace
	{
		get
		{
			if (lobby == null)
				return false;
			return lobby.Players.Any(p => p.PlayerStateGet() == PlayerState.InRace);
		}
	}

	private async Task Authenticate()
	{
		await Authenticate("Player" + Random.Range(0, 1000));
	}
	async Task Authenticate(string playerName)
	{
		if (UnityServices.State == ServicesInitializationState.Uninitialized)
		{
			var options = new InitializationOptions();
			options.SetProfile(playerName);
			await UnityServices.InitializeAsync(options);
		}
		AuthenticationService.Instance.SignedIn += () =>
		{
			Debug.Log("Signed in as " + AuthenticationService.Instance.PlayerId);
		};
		if (!AuthenticationService.Instance.IsSignedIn)
		{
			await AuthenticationService.Instance.SignInAnonymouslyAsync();
		}
	}


	/// <summary>
	/// Returns true if lobby creation succeeded
	/// </summary>
	public async Task<bool> CreateLobby(string trackName, string trackSHA)
	{
		isCreatingLobby = true;
		try
		{
			string relayJoinCode = await StartRelay();
			long openedUtcMilliseconds = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

			CreateLobbyOptions options = new()
			{
				IsPrivate = false,
				Player = new Player(id: AuthenticationService.Instance.PlayerId, data: InitializePlayerData()),
				Data = new()
				{
					{  k_gameVer, new DataObject(
						visibility:DataObject.VisibilityOptions.Public,
						value:Application.version)
					},
					{  k_relayCode, new DataObject(
						visibility:DataObject.VisibilityOptions.Public,
						value:relayJoinCode)
					},
					{
						k_openedUtc, new DataObject(
							visibility: DataObject.VisibilityOptions.Public,
							value: openedUtcMilliseconds.ToString(CultureInfo.InvariantCulture))
					},
					{
						k_actionHappening, new DataObject(
							visibility: DataObject.VisibilityOptions.Public,
							value: F.I.actionHappening.ToString())
					},
					{
						k_raceConfig, new DataObject(
							visibility: DataObject.VisibilityOptions.Member,
							value: EncodeConfig())
					},
					{
						k_trackSHA, new DataObject(
							visibility: DataObject.VisibilityOptions.Member,
							value: trackSHA)
					},
					{
						k_trackName, new DataObject(
							visibility: DataObject.VisibilityOptions.Member,
							value: trackName)
					},
				},
			};
			if (password.Length > 7)
				options.Password = password;

			lobby = await LobbyService.Instance.CreateLobbyAsync(lobbyName, maxPlayers, options);
			AddCallbacksToLobby();
			createdLobbyIds.Enqueue(lobby.Id);
			Debug.Log("created lobby " + lobby.Name + " with code " + lobby.LobbyCode + ", id " + lobby.Id);
			heartbeatTimer.Start();
			pollForUpdatesTimer.Start();
		}
		catch (LobbyServiceException e)
		{
			isCreatingLobby = false;
			Debug.LogError("Failed to create lobby: " + e.Message);
			return false;
		}
		isCreatingLobby = false;
		return true;
	}
	public ScoringType GetScoringType()
	{
		return (ScoringType)(lobby.Data[k_raceConfig].Value[0] - '0');
	}
	public bool GetTeams()
	{
		return lobby.Data[k_raceConfig].Value[10] == '1';
	}
	public int GetCurRound(string serverConfig)
	{
		return byte.Parse(serverConfig[12..14]);
	}
	public int GetCurRound()
	{
		return GetCurRound(lobby.Data[k_raceConfig].Value);
	}
	public int GetRounds(string serverConfig)
	{
		return byte.Parse(serverConfig[14..16]);
	}
	public int GetRounds()
	{
		return GetRounds(lobby.Data[k_raceConfig].Value);
	}
	public Livery GetSponsor()
	{
		return (Livery)int.Parse(PlayerMe.Data[k_Sponsor].Value);
	}
	public void SponsorSet()
	{
		QueuePlayerValue(k_Sponsor, ((int)F.I.s_PlayerCarSponsor).ToString());
	}
	public void ScoreSet(int newScore)
	{
		if (newScore == 0) Debug.LogWarning("ScoreSet 0");
		QueuePlayerValue(k_score, newScore.ToString());
	}
	public void ReadySet(bool ready)
	{
		bool racing = RaceManager.I && RaceManager.I.gameObject.activeInHierarchy && !F.I.s_inEditor;
		ReadySet(racing ? PlayerState.InRace : ready ? PlayerState.InLobbyReady : PlayerState.InLobbyUnready);
	}
	public void ReadySet(PlayerState ready)
	{
		// Publish transitions explicitly even if the local copy already has this
		// value. The service may still hold an earlier in-race state.
		QueuePlayerValue(k_Ready, ((int)ready).ToString(), force: true);
	}
	public void NameSet(string name)
	{
		QueuePlayerValue(k_Name, name);
	}
	public string LocalTuningClass => F.I.GetTuningClass(F.I.s_playerCarIdx);
	public void CarNameSet()
	{
		QueuePlayerValue(k_tuningClass, LocalTuningClass);
		QueuePlayerValue(k_carName, F.I.cars[F.I.s_playerCarIdx].internalName);
	}
	/// <summary>
	/// Connect to lobby Id or Quick Join
	/// </summary>
	public async Task<bool> JoinLobby(string lobbyId)
	{
		try
		{
			JoinLobbyByIdOptions o = new()
			{
				Player = new Player(id: AuthenticationService.Instance.PlayerId, data: InitializePlayerData())
			};
			if (password != null && password.Length > 7)
				o.Password = password;
			lobby = await LobbyService.Instance.JoinLobbyByIdAsync(lobbyId, o);

			AddCallbacksToLobby();
			pollForUpdatesTimer.Start();

			string relayJoinCode = lobby.Data[k_relayCode].Value;
			await JoinRelayByCode(relayJoinCode);
		}
		catch (Exception e)
		{
			Debug.LogError("Failed to join lobby" + e.Message);
			return false;
		}
		return true;
	}
	public bool HostMigrationInProgress { get; set; }
	public async Task<bool> TransferHostAsync(string playerId)
	{
		if (lobby == null || HostMigrationInProgress || !AmHost ||
			lobby.HostId != AuthenticationService.Instance.PlayerId || playerId == lobby.HostId ||
			!lobby.Players.Any(p => p.Id == playerId) || ActionHappening != ActionHappening.InLobby || AnyClientsStillInRace)
			return false;
		HostMigrationInProgress = true;
		heartbeatTimer.Pause();
		string transferLobbyId = lobby.Id;
		try
		{
			var transferred = await LobbyService.Instance.UpdateLobbyAsync(transferLobbyId, new UpdateLobbyOptions { HostId = playerId });
			if (lobby == null || lobby.Id != transferLobbyId) return false;
			if (transferred.Version >= lobby.Version) lobby = transferred;
			// The caller must also process the service response; it cannot rely on its
			// own HostId event arriving before the next heartbeat or READY click.
			await MultiPlayerSelector.I.HandleLobbyHostChangedAsync();
			return true;
		}
		catch (Exception exception)
		{
			HostMigrationInProgress = false;
			if (lobby != null && lobby.Id == transferLobbyId && AmHost) heartbeatTimer.Start();
			Debug.LogError("Host transfer failed: " + exception.Message);
			return false;
		}
	}

	public async Task<string> StartRelay()
	{
		string relayJoinCode = null;
		try
		{
			await ShutdownRelayNetworkAsync();
			var alloc = await HostAllocateRelay();
			relayJoinCode = await HostGetRelayJoinCode(alloc);
			var endpoint = alloc.ServerEndpoints.First(e => e.ConnectionType == connectionType);
			networkManager.GetComponent<UnityTransport>().SetRelayServerData(new RelayServerData(endpoint.Host, (ushort)endpoint.Port, alloc.AllocationIdBytes, alloc.ConnectionData, alloc.ConnectionData, alloc.Key, endpoint.Secure, connectionType == "ws" || connectionType == "wss"));
			if (!networkManager.StartHost()) throw new InvalidOperationException("Could not start the Relay host.");
		}
		catch (Exception e)
		{
			Debug.Log(e.Message);
			return null;
		}
		return relayJoinCode;
	}
	async Task ShutdownRelayNetworkAsync()
	{
		networkManager.Shutdown();
		while (networkManager.ShutdownInProgress) await Task.Yield();
	}
	public async Task JoinRelayByCode(string relayJoinCode)
	{
		await ShutdownRelayNetworkAsync();
		var joinAlloc = await JoinRelay(relayJoinCode);
		var endpoint = joinAlloc.ServerEndpoints.First(e => e.ConnectionType == connectionType);
		networkManager.GetComponent<UnityTransport>().SetRelayServerData(new RelayServerData(endpoint.Host, (ushort)endpoint.Port, joinAlloc.AllocationIdBytes, joinAlloc.ConnectionData, joinAlloc.HostConnectionData, joinAlloc.Key, endpoint.Secure, connectionType == "ws" || connectionType == "wss"));
		if (!networkManager.StartClient()) throw new InvalidOperationException("Could not start the Relay client.");
	}
	async Task<Allocation> HostAllocateRelay()
	{
		try
		{
			var allocation = await RelayService.Instance.CreateAllocationAsync(maxPlayers - 1); // excluding host
			return allocation;
		}
		catch (RelayServiceException e)
		{
			Debug.LogError("Relay alloc failed: " + e.Message);
			return default;
		}
	}
	async Task<string> HostGetRelayJoinCode(Allocation allocation)
	{
		try
		{
			string relayJoinCode = await RelayService.Instance.GetJoinCodeAsync(allocation.AllocationId);
			return relayJoinCode;
		}
		catch (RelayServiceException e)
		{
			Debug.LogError("failed to get Relay join code: " + e.Message);
			return default;
		}
	}
	async Task<JoinAllocation> JoinRelay(string relayJoinCode)
	{
		try
		{
			var joinAlloc = await RelayService.Instance.JoinAllocationAsync(relayJoinCode);
			return joinAlloc;
		}
		catch (RelayServiceException e)
		{
			Debug.LogError("failed to get join relay: " + e.Message);
			throw new RelayServiceException(e);
			//return default;
		}
	}
	async Task HandlePollForUpdateAsync()
	{
		try
		{
			await GetLobbyManually();
		}
		catch (LobbyServiceException e)
		{
			Debug.LogError("Failed to poll for updates on lobby: " + e.Message);
		}
	}

	async Task HandleHeartbeatAsync()
	{
		if (HostMigrationInProgress || lobby == null || lobby.HostId != AuthenticationService.Instance.PlayerId) return;
		string heartbeatLobbyId = lobby.Id;
		try
		{
			await LobbyService.Instance.SendHeartbeatPingAsync(heartbeatLobbyId);
		}
		catch (LobbyServiceException e)
		{
			// An already in-flight heartbeat may finish after ownership was transferred.
			if (!HostMigrationInProgress && lobby != null && lobby.Id == heartbeatLobbyId && AmHost)
				Debug.Log("Failed to heartbeat lobby " + e.Message);
		}
	}


}
