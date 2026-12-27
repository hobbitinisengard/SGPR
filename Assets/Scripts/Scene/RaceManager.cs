using Newtonsoft.Json;
using PathCreation;
using Smooth;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Unity.Netcode;
using Unity.Services.Lobbies.Models;
using UnityEngine;

namespace RVP
{
	[DisallowMultipleComponent]
	public class RaceManager : MonoBehaviour
	{
		AudioSource musicPlayer;
		public Light Sun;
		public ViewSwitcher viewSwitcher;
		public PathCreator[] racingPaths;
		[Tooltip("Mask for what the wheels collide with")]
		public LayerMask wheelCastMask;

		//[Tooltip("Mask for what the wheels get surface info from")]
		//public LayerMask surfaceWheelCastMask;
		//public static LayerMask surfaceWheelCastMaskStatic;


		[Tooltip("Mask for objects which vehicles check against if they are rolled over")]
		public LayerMask groundMask;

		[Tooltip("Mask for objects that cause damage to vehicles")]
		public LayerMask damageMask;

		public static int ignoreWheelCastLayer;

		[Tooltip("Frictionless physic material")]
		public PhysicsMaterial frictionlessMat;

		public static Vector3 worldUpDir; // Global up direction, opposite of normalized gravity direction

		[Tooltip("Maximum segments per tire mark")]
		public int tireMarkLength;

		[Tooltip("Gap between tire mark segments")]
		public float tireMarkGap;

		[Tooltip("Tire mark height above ground")]
		public float tireMarkHeight;

		[Tooltip("Lifetime of tire marks")]
		public float tireFadeTime;

		public NetworkManager networkManager;
		public SGP_HUD hud;
		public EditorPanel editorPanel;
		public CameraControl cam;
		public CountDownSeq countDownSeq;
		public ResultsSeq resultsSeq;
		public PauseMenuButton sfxButton;
		public PauseMenuButton musicButton;
		public GameObject DemoSGPLogo;

		readonly Dictionary<VehicleParent, int> knockoutCompletedLaps = new();
		readonly HashSet<int> knockoutResolvedLaps = new();
		readonly HashSet<VehicleParent> knockoutEliminatedCars = new();
		int knockoutRaceLaps;
		VehicleParent leader;
		[NonSerialized]
		public VehicleParent playerCar;

		public static RaceManager I;
		public enum InfoMessage
		{
			TAKES_THE_LEAD, NO_ENERGY, SPLIT_TIME,
		}
		public void RemoveCars()
		{
			var split = GetComponent<SplitScreenRace>();
			if (split) split.Cleanup();
			hud.Disconnect();
			hud.gameObject.SetActive(false);
			cam.Disconnect();

			if (F.I.gameMode != GameMode.Multiplayer || ServerC.I.AmHost)
			{
				for (int i = 0; i < F.I.s_cars.Count; i++)
				{
					if (F.I.s_cars[i].Owner)
						Destroy(F.I.s_cars[i].gameObject);
				}
			}
			else
			{
				if (playerCar != null)
				{
					//Debug.Log("Relinquish rpc");
					playerCar.RelinquishRpc(playerCar.RpcTarget.Server);
				}
			}
		}
		//public void TurnOffSmoothSyncForEveryCar()
		//{
		//	foreach (var car in F.I.s_cars)
		//	{
		//		car.GetComponent<SmoothSyncNetcode>().enabled = false;
		//	}
		//}
		public void BackToMenu(bool applyScoring)
		{
			Time.timeScale = 0;
			viewSwitcher.PlayDimmerToMenu(applyScoring);
		}
		public void RestartButton()
		{
			switch (F.I.gameMode)
			{
				case GameMode.Exhibition:
				case GameMode.Splitscreen:
					countDownSeq.gameObject.SetActive(false);
					RemoveCars();
					StartRace();
					break;
				case GameMode.Multiplayer:
					if (Voting.I != null)
						Voting.I.VoteForRestart();
					break;
				default:
					break;
			}
		}
		public void VoteForEndButton()
		{
			if (Voting.I != null && ResultsView.FinishedPlayers == 0)
				Voting.I.VoteForEnd();
		}

		public void ExitButton()
		{
			if (F.I.s_laps == 0) // when backing from editor
				F.I.s_laps = 3;

			if (resultsSeq.gameObject.activeSelf)
				return;

			if (F.I.gameMode == GameMode.Multiplayer && ServerC.I.AmHost)
				if (ResultsView.FinishedPlayers == 0)
					Voting.I.EndForEveryone(); // host's decision is immediate
				else
					return;

			musicPlayer.Stop();
			countDownSeq.gameObject.SetActive(false);


			if (F.I.s_inEditor)
			{
				RemoveCars();
				editorPanel.gameObject.SetActive(true);
			}
			else
			{
				if (Championships.Active && Championships.RacePending && playerCar)
				{
					// Capture all competitors before menu cleanup destroys the cars.
					foreach (var car in F.I.s_cars)
						if (car && car.raceBox) ResultsView.Add(car);
					var playerResult = ResultsView.Get(playerCar);
					playerResult.retired = true;
					playerResult.finished = true;
					ResultsView.playerDNF = true;
					BackToMenu(applyScoring: true);
				}
				else if (F.I.gameMode == GameMode.Arcade)
				{
					ResultsView.playerDNF = true;
					BackToMenu(applyScoring: true);
				}
				else
				{
					BackToMenu(applyScoring: false);
					if (F.I.gameMode == GameMode.Multiplayer && !ServerC.I.AmHost)
						ServerC.I.DisconnectFromLobby();
				}
			}
		}

		public float LiveProgress(VehicleParent vp)
		{
			return F.I.s_raceType switch
			{
				RaceType.Stunt => vp.raceBox.Aero,
				RaceType.Drift => vp.raceBox.Drift,
				RaceType.TimeTrial => -(float)vp.raceBox.bestLapTime.TotalMilliseconds, // trick to compare in a descending order
				// Use the same owner-reported lap/progress as the progress-bar icons.
				// Remote trigger crossings can be missed as network poses skip past the finish line.
				_ => F.I.gameMode == GameMode.Multiplayer && vp.TryGetHudRaceProgress(out float progress)
					? progress : vp.raceBox.RaceProgressLaps,
			};
		}
		public int Position(VehicleParent vp)
		{
			if (F.I.s_cars.Count > 0)
			{
				F.I.s_cars.Sort((carA, carB) => LiveProgress(carB).CompareTo(LiveProgress(carA)));
				if (leader != F.I.s_cars[0])
				{
					if (leader == null)
					{
						leader = F.I.s_cars[0];
					}
					else
					{
						leader = F.I.s_cars[0];
						switch (F.I.s_raceType)
						{
							case RaceType.Survival:
							case RaceType.Race:
								SGP_HUD.ShowRaceMessage(new(leader.name + " " + F.I.LocStr("TAKES THE LEAD!"), BottomInfoType.NEW_LEADER));
								break;
							case RaceType.Knockout:
								SGP_HUD.ShowRaceMessage(new(leader.name + " " + F.I.LocStr("TAKES THE LEAD!"), BottomInfoType.NEW_LEADER));
								break;
							case RaceType.Stunt:
								SGP_HUD.ShowRaceMessage(new(leader.name + " " + F.I.LocStr("TAKES THE LEAD!") + " " + F.I.LocStr("AEROMILES") + ": " + leader.raceBox.Aero, BottomInfoType.NEW_LEADER));
								break;
							case RaceType.Drift:
								SGP_HUD.ShowRaceMessage(new(leader.name + " " + F.I.LocStr("TAKES THE LEAD!") + " " + F.I.LocStr("DRIFT") + ": " + leader.raceBox.Drift, BottomInfoType.NEW_LEADER));
								break;
							case RaceType.TimeTrial:
								SGP_HUD.ShowRaceMessage(new(leader.name + " " + F.I.LocStr("TAKES THE LEAD!") + " " + F.I.LocStr("LAP") + ": " + leader.raceBox.bestLapTime.ToLaptimeStr(), BottomInfoType.NEW_LEADER));
								break;
							default:
								break;
						}
					}
				}
				for (int i = 0; i < F.I.s_cars.Count; ++i)
				{
					if (F.I.s_cars[i] == vp)
						return Mathf.Clamp(i, 0, 9);
				}
			}
			return 0;
		}

		public void RegisterKnockoutLap(VehicleParent car, int completedLaps)
		{
			if (F.I.s_raceType != RaceType.Knockout || RestartInProgress || !car ||
				!F.I.s_cars.Contains(car) || knockoutEliminatedCars.Contains(car) || completedLaps < 1 || completedLaps > knockoutRaceLaps ||
				(F.I.gameMode == GameMode.Multiplayer && !networkManager.IsServer))
				return;
			if (knockoutCompletedLaps.TryGetValue(car, out int previous) && previous >= completedLaps)
				return;
			knockoutCompletedLaps[car] = completedLaps;

			// The last safe finisher of each lap eliminates the cars which have
			// not completed it. With three entrants, two survive lap one, one lap two.
			// Use confirmed crossings, never a remote replica's estimated position.
			for (int lap = 1; lap <= completedLaps; lap++)
			{
				if (knockoutResolvedLaps.Contains(lap)) continue;
				int safeFinishers = 0;
				foreach (var entry in knockoutCompletedLaps)
					if (entry.Key && F.I.s_cars.Contains(entry.Key) && entry.Value >= lap)
						safeFinishers++;
				if (safeFinishers < knockoutRaceLaps - lap + 1) continue;
				knockoutResolvedLaps.Add(lap);

				// Disabling a RaceBox can update and sort standings. Snapshot victims
				// before callbacks so a changing global car list cannot skip/select cars.
				var eliminated = new List<VehicleParent>();
				foreach (var candidate in F.I.s_cars)
					if (candidate && candidate.raceBox.enabled &&
						(!knockoutCompletedLaps.TryGetValue(candidate, out int done) || done < lap))
						eliminated.Add(candidate);
				foreach (var victim in eliminated)
				{
					knockoutEliminatedCars.Add(victim);
					victim.KnockoutMe();
					if (F.I.gameMode != GameMode.Multiplayer)
						SGP_HUD.ShowRaceMessage(new(victim.name + " " + F.I.LocStr("ELIMINATED!"), BottomInfoType.ELIMINATED));
				}
			}
		}
		//Color HDRColor(float r, float g, float b, int intensity = 0)
		//{
		//	float factor = Mathf.Pow(2, intensity);
		//	return new Color(r * factor, g * factor, b * factor);
		//}
		void Awake()
		{
			I = this;
			worldUpDir = Physics.gravity.sqrMagnitude == 0 ? Vector3.up : -Physics.gravity.normalized;
			ignoreWheelCastLayer = LayerMask.NameToLayer("Ignore Wheel Cast");

			musicPlayer = GetComponent<AudioSource>();
			CountDownSeq.OnRaceStarted += () =>
			{
				if (F.I.gameMode == GameMode.Skate)
				{
					
					hud.endraceTimer.gameObject.SetActive(true);
				}
			};
		}
		private void OnDisable()
		{
			RaceStartPrepared = false;
			StopRaceSequences();
			RestartInProgress = false;
			GetComponent<SplitScreenRace>()?.Cleanup();
			playerCar = null;
			F.I.raceStartDate = DateTime.MinValue;
			DemoSGPLogo.SetActive(false);
		}
		private void OnEnable()
		{
			// Apply before loading the sky, environment and track lights.
			if (MobileControls.Enabled && !F.I.s_inEditor)
				F.I.s_timeOfDay = TimeOfDay.Day;
			StartCoroutine(editorPanel.LoadTrack());
			editorPanel.ApplyEnvironmentLighting();

			F.I.chat.SetVisibility(false);

			if (F.I.s_inEditor)
			{
				RemoveCars();
			}
			else
			{
				StartRace();
			}
		}
		void SetPitsLayer(int layer)
		{
			Transform t = editorPanel.placedTilesContainer.transform;
			int tilesCount = t.childCount;
			for (int i = 0; i < tilesCount; ++i)
			{
				if (t.GetChild(i).name == "pits")
					t.GetChild(i).GetChild(0).gameObject.layer = layer;
			}
		}
		public void StartFreeRoam(Vector3 position, Quaternion rotation)
		{
			position.y += 1;
			editorPanel.gameObject.SetActive(false);
			F.I.s_raceType = RaceType.Race;
			F.I.s_laps = 0;
			var carModel = Resources.Load<GameObject>(F.I.carPrefabsPath + F.I.cars[F.I.s_playerCarIdx].internalName);
			var newCar = Instantiate(carModel, position, rotation).GetComponent<VehicleParent>();
			newCar.followAI.enabled = false;
			newCar.raceBox.enabled = true;
			newCar.sponsor = F.RandomLivery();
			newCar.name = F.I.playerData.playerName;
		}
		public void ActivateEndraceTimer(VehicleParent winner)
		{
			// Remote lap triggers are predictions, not confirmation of a finish.
			if (!winner || !winner.Owner || !winner.raceBox || winner.raceBox.enabled ||
				winner.raceBox.curLap < F.I.s_laps + 1 || F.I.s_laps <= 0 || CountDownSeq.Countdown > 0)
				return;
			if (F.I.gameMode == GameMode.Splitscreen) hud.endraceTimer.gameObject.SetActive(true);
			if (F.I.gameMode == GameMode.Multiplayer)
				Online.I.CountdownTillForceEveryoneToResultsRpc(winner.OwnerClientId, F.I.raceStartDate.Ticks);
		}
		Coroutine startRaceRoutine;
		Coroutine finishRaceRoutine;
		Coroutine spectatorRoutine;
		void StopRaceSequences()
		{
			// LoadTrack also runs on this component. Cancel only race sequences.
			if (startRaceRoutine != null) StopCoroutine(startRaceRoutine);
			if (finishRaceRoutine != null) StopCoroutine(finishRaceRoutine);
			if (spectatorRoutine != null) StopCoroutine(spectatorRoutine);
			startRaceRoutine = finishRaceRoutine = spectatorRoutine = null;
		}
		public bool RestartInProgress { get; private set; }
		public bool RaceStartPrepared { get; private set; }
		public void RestartMultiplayerRace(DateTime raceStartDate)
		{
			// Cancel FinishSeq before removing cars: its delayed continuation can
			// otherwise reopen ResultsSeq or leave the new race for the menu.
			StopRaceSequences();
			RestartInProgress = true;
			resultsSeq.gameObject.SetActive(false);
			countDownSeq.gameObject.SetActive(false);
			hud.pauseMenu.gameObject.SetActive(false);
			Time.timeScale = 1;
			RemoveCars();
			BeginRace(raceStartDate);
		}
		public void StartRace()
		{
			BeginRace(DateTime.UtcNow.AddSeconds(5));
		}
		void BeginRace(DateTime raceStartDate)
		{
			RaceStartPrepared = false;
			if (F.I.gameMode == GameMode.Multiplayer)
			{
				ServerC.I.ReadySet(PlayerState.InRace);
				ServerC.I.UpdatePlayerData();
			}
			knockoutCompletedLaps.Clear();
			knockoutResolvedLaps.Clear();
			knockoutEliminatedCars.Clear();
			knockoutRaceLaps = F.I.s_laps;
			StopRaceSequences();
			resultsSeq.gameObject.SetActive(false);
			finishSequenceStarted = false;
			survivalRaceResolved = false;
			if (F.I.gameMode == GameMode.Multiplayer && Online.I)
			{
				Online.I.ResetEndraceCountdown();
				if (Online.I.IsServer) Online.I.raceAlreadyStarted.Value = false;
			}
			hud.endraceTimer.gameObject.SetActive(false);
			ResultsView.Clear();
			F.I.raceStartDate = raceStartDate;
			if (F.I.gameMode == GameMode.Multiplayer)
				CountDownSeq.Countdown = CountDownSeq.startRaceCountdownSecs;
			// A client entering an existing race must use the host's start time,
			// otherwise its temporary countdown suppresses the endrace timer UI.
			if (F.I.gameMode == GameMode.Multiplayer && Online.I && !Online.I.IsServer)
				Online.I.PrepareRaceStartSynchronization();
			cam.isSkateCam = F.I.tracks[F.I.s_trackName].isSkatePark;
			startRaceRoutine = StartCoroutine(StartRaceCoroutine());
		}
		IEnumerator StartRaceCoroutine()
		{
			if (RestartInProgress)
			{
				// Destroy is deferred. Do not include old cars in the new race results.
				yield return null;
				ResultsView.Clear();
			}
			bool splitScreen = F.I.gameMode == GameMode.Splitscreen;
			bool skate = F.I.gameMode == GameMode.Skate;
			if (skate)
			{
				F.I.s_cpuRivals = 0;
				F.I.s_spectator = false;
				F.I.s_raceType = RaceType.Stunt;
				hud.endraceTimer.gameObject.SetActive(false);
			}
			musicPlayer.Stop();
			int startlines = 0;
			while (editorPanel.loadingTrack)
			{
				yield return null;
			}

			// Also cover restarts and races launched from the track editor.
			if (MobileControls.Enabled && F.I.s_timeOfDay != TimeOfDay.Day)
				editorPanel.SwitchDayNight(TimeOfDay.Day);


			hud.pauseMenu.gameObject.SetActive(false);
			editorPanel.pathFollower.SetActive(false);
			for (int i = 0; i < editorPanel.placedTilesContainer.transform.childCount; ++i)
			{
				string tileName = editorPanel.placedTilesContainer.transform.GetChild(i).name;
				if (tileName.Contains("startline") || (skate && tileName.Contains("startGround")))
					startlines++;
			}
			if (startlines != 1)
			{
				editorPanel.DisplayMessageFor(F.I.LocStr("Exactly 1 startline needed"), 3);
				yield break;
			}
			if (skate && !editorPanel.PathValid())
			{
				Debug.LogError("path invalid");
				yield break;
			}
			editorPanel.gameObject.SetActive(false);

			SetPitsLayer(0);
			if (splitScreen)
			{
				var split = GetComponent<SplitScreenRace>() ?? gameObject.AddComponent<SplitScreenRace>();
				if (!split.Prepare(this)) { BackToMenu(false); yield break; }
				F.I.s_spectator = false;
			}

			if ((F.I.tracks[F.I.s_trackName].envir == Envir.SPN
						|| F.I.tracks[F.I.s_trackName].envir == Envir.ENG
						|| F.I.tracks[F.I.s_trackName].envir == Envir.FRA) && F.I.s_timeOfDay == TimeOfDay.Night)
			{
				musicPlayer.clip = Resources.Load<AudioClip>($"music/{F.I.tracks[F.I.s_trackName].envir}2");
				musicPlayer.Play();
			}
			else
			{
				musicPlayer.clip = Resources.Load<AudioClip>($"music/{F.I.tracks[F.I.s_trackName].envir}");
				musicPlayer.PlayDelayed(5);
			}

			List<int> preferredCarsIdxs = new();
			for (int i = 0; i < F.I.cars.Length; i++)
			{
				//if (F.I.cars[i].category == F.I.tracks[F.I.s_trackName].preferredCarClass)
				if (F.I.cars[i].category == F.I.cars[F.I.s_playerCarIdx].category)
					preferredCarsIdxs.Add(i);
			}
			CarPlacement[] carPlacements;
			if (splitScreen)
			{
				var localPlayers = F.I.splitScreenPlayers;
				int rivals = Mathf.Clamp(F.I.s_cpuRivals, 0, F.I.maxCarsInRace - localPlayers.Count);
				carPlacements = new CarPlacement[rivals + localPlayers.Count];
				for (int i = 0; i < rivals; i++)
				{
					carPlacements[i] = CarPlacement.CPU(i, preferredCarsIdxs.GetRandom());
					if (F.I.teams) carPlacements[i].livery = SplitScreenSelector.I.CpuSponsor(i);
					foreach (var player in localPlayers)
						if (string.Equals(player.name, carPlacements[i].name, StringComparison.OrdinalIgnoreCase)) carPlacements[i].name += "_CPU";
				}
				for (int i = 0; i < localPlayers.Count; i++)
				{
					var player = localPlayers[i];
					carPlacements[rivals + i] = new CarPlacement { localPlayerIndex = i, position = rivals + i,
						carIdx = player.car, name = player.name, livery = player.sponsor };
				}
			}
			else if (skate)
				carPlacements = new[] { CarPlacement.LocalPlayer() };
			else if (ServerC.I.AmHost)
			{
                if (MobileControls.Enabled && (F.I.gameMode == GameMode.Arcade || Championships.Active))
                    F.I.s_cpuRivals = Mathf.Clamp(F.I.s_cpuRivals, 0, 3);
                carPlacements = new CarPlacement[F.I.s_cpuRivals + 1];

				if (Championships.Active)
					carPlacements = Championships.Placements();
				else if (F.I.gameMode == GameMode.Arcade)
				{
					for (int i = 0; i < Mathf.Min(F.I.targetNode.cars.Length, F.I.s_cpuRivals); ++i)
					{
						carPlacements[i] = F.I.targetNode.cars[i];
						carPlacements[i].position = i;
					}
				}
				else
				{
					List<int> roosterCars = new();

					for (int i = 0; i < F.I.cars.Length; ++i)
					{
						Car c = F.I.cars[i];
						for (int j = 0; j < c.rooster; j++)
							roosterCars.Add(i);
					}

					for (int i = 0; i < F.I.s_cpuRivals; ++i)
					{
						int carIdx;
						if (roosterCars.Count > 0)
						{
							carIdx = roosterCars[^1];
							roosterCars.RemoveAt(roosterCars.Count - 1);
						}
						else
						{
							bool pickPreferred = UnityEngine.Random.value <= .7f;
							carIdx = pickPreferred ? preferredCarsIdxs.GetRandom() : UnityEngine.Random.Range(0, 19);
						}
						carPlacements[i] = CarPlacement.CPU(i, carIdx);
					}
				}

				if (!Championships.Active && F.I.s_spectator)
				{
					carPlacements[^1] = CarPlacement.CPU(F.I.s_cpuRivals, preferredCarsIdxs.GetRandom());
				}
				else if (!Championships.Active)
				{
					if (F.I.gameMode == GameMode.Multiplayer)
						carPlacements[^1] = CarPlacement.OnlinePlayer(ServerC.I.LeaderboardPos + F.I.s_cpuRivals, ServerC.I.PlayerMe);
					else
						carPlacements[^1] = CarPlacement.LocalPlayer();
				}
			}
			else
			{
				carPlacements = new CarPlacement[] { CarPlacement.OnlinePlayer(ServerC.I.LeaderboardPos + F.I.s_cpuRivals, ServerC.I.PlayerMe) };
			}
			foreach (var cp in carPlacements)
			{
				float dist = skate ? Mathf.Min(5f, racingPaths[0].path.length * 0.5f) : -20 - 10 * cp.position;
				var pathEnd = skate ? EndOfPathInstruction.Stop : EndOfPathInstruction.Loop;
				Vector3 startPos = racingPaths[0].path.GetPointAtDistance(dist, pathEnd);
				Vector3 dirVec = racingPaths[0].path.GetDirectionAtDistance(dist, pathEnd);
				Vector3 rotDirVec = Quaternion.AngleAxis(90, Vector3.up) * dirVec;
				Vector3 leftSide = startPos;
				Vector3 rightSide = startPos;
				Vector3 leftNormal = Vector3.zero;
				Vector3 rightNormal = Vector3.zero;

				for (int j = 2; j < 8; j += 2)//track width is around 30
				{
					if (Physics.Raycast(startPos + 5 * Vector3.up + rotDirVec * j, Vector3.down, out var hit, 10, 1 << F.I.roadLayer))
					{
						rightSide = hit.point;
						rightNormal += hit.normal;
					}
					else
						break;
				}
				for (int j = 2; j < 8; j += 2)
				{
					if (Physics.Raycast(startPos + 5 * Vector3.up - rotDirVec * j, Vector3.down, out var hit, 10, 1 << F.I.roadLayer))
					{
						leftSide = hit.point;
						leftNormal += hit.normal;
					}
					else
						break;
				}
				startPos = Vector3.Lerp(leftSide, rightSide, skate ? 0.5f : (cp.position % 2 == 0) ? 0 : 1);
				var position = new Vector3(startPos.x, startPos.y + 3, startPos.z);
				Vector3 trackNormal = leftNormal + rightNormal;
				if (trackNormal.sqrMagnitude < 0.0001f)
					trackNormal = Vector3.up;
				else
					trackNormal.Normalize();
				Vector3 trackForward = Vector3.ProjectOnPlane(dirVec, trackNormal);
				if (trackForward.sqrMagnitude < 0.0001f)
					trackForward = Vector3.ProjectOnPlane(Vector3.forward, trackNormal);
				var rotation = Quaternion.LookRotation(trackForward.normalized, trackNormal);

				if (!skate && !splitScreen && !ServerC.I.AmHost)
					Online.I.GibCar(position, rotation);
				else
				{
					VehicleParent newCar;
					var carModel = Resources.Load<GameObject>(F.I.carPrefabsPath + F.I.cars[cp.carIdx].internalName);

					if (F.I.gameMode == GameMode.Multiplayer)
					{
						newCar = NetworkObject.InstantiateAndSpawn(carModel, networkManager, networkManager.LocalClientId, position: position, rotation: rotation).GetComponent<VehicleParent>();
						if (!string.IsNullOrEmpty(cp.lobbyPlayerId)) newCar.LobbyPlayerId = cp.lobbyPlayerId;
					}
					else
						newCar = Instantiate(carModel, position, rotation).GetComponent<VehicleParent>();

					newCar.localPlayerIndex = cp.localPlayerIndex;
					newCar.name = cp.name;
					newCar.sponsor = cp.livery;
				}
			} // ---carPlacements
			SetPitsLayer(F.I.roadLayer);
			RestartInProgress = false;

			if (F.I.gameMode == GameMode.Multiplayer)
			{
				// Spawning on a remote host is asynchronous. Start the sequence only
				// after our own car is connected to the HUD and the host confirms time.
				while (!F.I.s_spectator && (!playerCar || playerCar.originalVehiclePhysics == null))
					yield return null;
				if (networkManager.IsServer)
					F.I.raceStartDate = DateTime.UtcNow.AddSeconds(CountDownSeq.startRaceCountdownSecs);
				else
					while (!Online.I || !Online.I.RaceStartDateReceived)
						yield return null;
			}

			RaceStartPrepared = true;
			if (F.I.gameMode == GameMode.Multiplayer && Online.I && Online.I.IsServer)
				Online.I.PublishRaceStart(F.I.raceStartDate);
			DemoSGPLogo.SetActive(F.I.s_spectator);
			if (skate || splitScreen)
				F.I.raceStartDate = DateTime.UtcNow.AddSeconds(CountDownSeq.startRaceCountdownSecs);
			hud.gameObject.SetActive(!F.I.s_spectator);
			countDownSeq.gameObject.SetActive(!F.I.s_spectator);

			yield return null;

			if (F.I.s_spectator)
				spectatorRoutine = StartCoroutine(SpectatorLoop());
		}
		public void SpawnCarForPlayer(ulong relayId, string lobbyId, Vector3? position, Quaternion? rotation)
		{
			if (ServerC.I.lobby == null) return;
			int index = ServerC.I.lobby.Players.FindIndex(p => p.Id == lobbyId);
			if (index < 0) return;
			Player p = ServerC.I.lobby.Players[index];
			var carModel = Resources.Load<GameObject>(F.I.carPrefabsPath + p.carNameGet());
			if (position == null)
				position = F.I.s_cars[^1].tr.position + Vector3.up * 3;
			if (rotation == null)
				rotation = F.I.s_cars[^1].tr.rotation;

			if (F.I.s_cars.Count == F.I.maxCarsInRace)
			{
				for (int i = F.I.s_cars.Count - 1; i >= 0; i--)
				{
					if (F.I.s_cars[i].followAI.IsCPU)
					{
						Debug.Log("Removed CPU car: " + F.I.s_cars[i].name);
						Destroy(F.I.s_cars[i].gameObject);
						break;
					}
				}
			}

			VehicleParent currentLeader = null;
			foreach (var car in F.I.s_cars)
				if (car && car.raceBox && (!currentLeader || LiveProgress(car) > LiveProgress(currentLeader)))
					currentLeader = car;
			// Finished cars encode their final position in curLap; exclude that bonus.
			int leaderLap = currentLeader ? Mathf.Clamp(currentLeader.raceBox.curLap, 0, F.I.s_laps + 1) : 0;
			// Restart spawns are starting-grid cars, not mid-race joiners.
			int curLap = RestartInProgress || DateTime.UtcNow < F.I.raceStartDate
				? 0 : Mathf.Max(0, leaderLap - 1);
			var newCar = NetworkObject.InstantiateAndSpawn(carModel, networkManager, relayId, position: position.Value, rotation: rotation.Value).GetComponent<VehicleParent>();
			newCar.LobbyPlayerId = p.Id;
			newCar.sponsor = p.SponsorGet();
			newCar.name = p.NameGet();
			newCar.SetCurLapRpc(curLap, newCar.RpcTarget.Owner);
		}

		IEnumerator SpectatorLoop()
		{
			while (F.I.s_spectator)
			{
				if ((DateTime.UtcNow - F.I.raceStartDate).TotalSeconds > 120
					|| (F.I.enterRef.action.ReadValue<float>() == 1) || (F.I.escRef.action.ReadValue<float>() == 1))
				{
					BackToMenu(applyScoring: false);
					yield break;
				}
				yield return null;
			}
		}

		public void PlayFinishSeq()
		{
			if (finishSequenceStarted || RestartInProgress) return;
			finishSequenceStarted = true;
			finishRaceRoutine = StartCoroutine(FinishSeq());
		}
		bool survivalRaceResolved;
		void LateUpdate()
		{
			if (survivalRaceResolved || RestartInProgress || F.I.s_raceType != RaceType.Survival ||
				F.I.actionHappening != ActionHappening.InRace || F.I.s_inEditor ||
				DateTime.UtcNow < F.I.raceStartDate || F.I.s_cars.Count < 2 ||
				(F.I.gameMode == GameMode.Multiplayer && !networkManager.IsServer)) return;

			VehicleParent survivor = null;
			foreach (var car in F.I.s_cars)
			{
				if (!car || !car.raceBox) return;
				if (car.raceBox.SurvivalEliminated) continue;
				// A normal finisher already decided the race; this rule only applies
				// when every other entrant has been eliminated.
				if (!car.raceBox.enabled || survivor) return;
				survivor = car;
			}
			if (!survivor) return;
			survivalRaceResolved = true;
			if (F.I.gameMode == GameMode.Multiplayer)
				Online.I.CompleteSurvivalRaceRpc(survivor.OwnerClientId, F.I.raceStartDate.Ticks);
			else
				CompleteSurvivalRace(survivor);
		}

		public void CompleteSurvivalRace(VehicleParent winner)
		{
			if (!winner || F.I.s_raceType != RaceType.Survival || RestartInProgress) return;
			survivalRaceResolved = true;
			winner.raceBox.CompleteSurvivalVictory();
			hud.endraceTimer.gameObject.SetActive(false);
			SGP_HUD.ShowRaceMessage(new(winner.name + " " + F.I.LocStr("WINS!"), BottomInfoType.CAR_WINS));
			PlayFinishSeq();
		}
		bool finishSequenceStarted;
		IEnumerator FinishSeq()
		{
			if (ServerC.I.AmHost)
				Online.I.raceAlreadyStarted.Value = false;

			musicPlayer.Stop();

			// ask all cars to synchronize race results
			// this is needed as cars synchronize their racebox values only when they finish
			foreach (var c in F.I.s_cars)
			{
				if (c == playerCar)
					continue;

				if (F.I.gameMode == GameMode.Multiplayer)
				{
						c.RequestRaceboxValuesRpc(c.RpcTarget.Owner);
				}
				else
				{
						ResultsView.Add(c);
				}
			}

			if (F.I.gameMode == GameMode.Multiplayer)
				yield return new WaitForSeconds(1);

			if(F.I.gameMode != GameMode.Skate)
				resultsSeq.gameObject.SetActive(true);

			cam.mode = CameraControl.Mode.Replay;
			foreach (var c in F.I.s_cars)
				c.sampleText.gameObject.SetActive(false);

			while (!ResultsView.Get(playerCar).finished)
			{
				yield return new WaitForSeconds(.25f);
			}

			do
			{
				yield return null;
			} while (resultsSeq.gameObject.activeSelf);

			if (F.I.tracks.ContainsKey(F.I.s_trackName))
			{
				var json = JsonConvert.SerializeObject(F.I.tracks[F.I.s_trackName].records);
				var path = Path.Combine(F.I.tracksPath, F.I.s_trackName + ".rec");
				File.WriteAllTextAsync(path, json);
			}

			countDownSeq.gameObject.SetActive(false);
			if (F.I.s_inEditor)
			{
				//Debug.Log("back to editor");
				editorPanel.gameObject.SetActive(true);
				RemoveCars();
			}
			else
			{
				//Debug.Log("back to menu");
				BackToMenu(applyScoring: F.I.gameMode != GameMode.Exhibition && F.I.gameMode != GameMode.QuickRace);
			}
		}
		public void TimeForRaceEnded()
		{
			if (F.I.gameMode == GameMode.Multiplayer && F.I.s_raceType == RaceType.Race)
			{
				Online.I.EndRaceByTimeout();
				return;
			}
			StopRaceAfterTimeout();
		}
		public void StopRaceAfterTimeout()
		{
			for (int i = 0; i < F.I.s_cars.Count; ++i)
			{
				F.I.s_cars[i].raceBox.enabled = false;
			}
		}
	}
}
