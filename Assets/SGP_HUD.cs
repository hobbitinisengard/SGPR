using RVP;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using Unity.Netcode;
using TMPro;

public enum BottomInfoType { 
	NEW_LEADER, NO_BATT, PIT_OUT, PIT_IN, STUNT, CAR_WINS, ELIMINATED, NEW_CAMERA_TARGET, NEW_LAPRECORD,
	FINAL_LAP, HIGHEST_AEROMILES_COMBO
};


public class SGP_HUD : MonoBehaviour
{
	public static SGP_HUD I;
	public static void ShowRaceMessage(Message message)
	{
		if (F.I.gameMode == GameMode.Splitscreen && SplitScreenRace.I)
			SplitScreenRace.I.BroadcastRaceMessage(message);
		else if (I && I.infoText) I.infoText.AddMessage(message);
	}
	[NonSerialized] public bool primaryHud = true;
	public Transform container;
	public EndraceCountdownTimer endraceTimer;
	public GameObject AEROText;
	public GameObject DRIFTText;
	public GameObject AERODisplay;
	public GameObject progressDisplay;
	public GameObject positionDisplay;
	public GameObject TIMEDisplay;
	public GameObject RECDisplay;
	public GameObject RECScoreDisplay;
	public GameObject LAPDisplay;
	public TMP_Text MPProgressText;
	float nextMPProgressUpdate;
	readonly StringBuilder mpProgressBuilder = new();
	public ResultsView resultsMenuView;
	public InfoText infoText;
	public Text pingText;
	float nextPingUpdate;
	public VehicleParent vp { get; private set; }
	GearboxTransmission trans;
	//StuntDetect stunter;
	GasMotor engine;
	readonly int minRpmRotation = 122;
	readonly int maxRpmRotation = -85;
	public ComponentPanel componentPanel;
	public LapRecordSeq lapRecordSeq;
	public PtsAnim ptsAnim;
	public RaceManager raceManager;
	public Sprite[] gearsSprites;
	public Image currentGear;
	public Transform rpmIndicator;
	public RectTransform batteryLack;
	readonly int minBatteryLack = -46;
	readonly int maxBatteryLack = -241;
	// 0,1,2,3,4,5,6,7,8,9
	public Sprite[] speedoSprites;
	// Hundreds, Tens, Ones
	public Image[] SpeedoRows;
	float batteryCutOffTimer;

	public Sprite[] positionsSprites;
	public Image positionImage;
	public GameObject positionSuffixImage;

	/// 8:88:88
	public Roller[] lapRollers;
	/// 8:88:88
	public Roller[] recRollers;

	// 888888
	public Roller[] recScoreRollers;
	// 88:88
	public Roller[] lapNoRollers;

	private float smolScaleGear;
	private float fullScaleGear;

	public Transform starsParent;
	// 8888888
	public Roller[] mainRollers;

	public Image blinker;
	float blinkerPhase;
	float nextProgressBarUpdateTime;

	public Transform progressBar;

	public float hudPos0;
	public float hudHeight;
	RectTransform rt;

	// HUD spring
	public float frequency = 2;
	public float halflife = .5f;
	float compression = 0;
	float spring_v = 0;
	float spring_pos = 0;
	public float spring_maxV = 4;

	// Progress bar
	public Sprite[] SponserSprites; // set collection as in F.I.Livery
											  // Bottom info text
	public PauseMenu pauseMenu;
	public GameObject StuntInfo;
	GameObject stuntTemplate;
	int carStarLevel = 0;
	StuntsData stuntData;
	public float dimStuntTableTimer = 0;
	public Dictionary<VehicleParent, Transform> carProgressIcons = new();
	public GameObject carProgressIconPrefab;
	/// <summary>
	/// Seconds required to dim stuntTableTimer
	/// </summary>
	const float dimmingStuntTableTime = 1;
	
	public void Disconnect()
	{
		vp = null;
		trans = null;
		engine = null;
		UpdatePing(true);
		UpdateMPProgress(true);
	}
	public void OnDisable()
	{
		if (pingText) pingText.gameObject.SetActive(false);
		if (MPProgressText) MPProgressText.gameObject.SetActive(false);
		F.I.escRef.action.performed -= CancelPressed;
		var pause = PauseAction;
		if (pause != null) pause.performed -= EscapePressed;
		ClearStuntInfo();
	}
	private void OnEnable()
	{
		UpdatePing(true);
		UpdateMPProgress(true);
		if (F.I.gameMode != GameMode.Splitscreen)
		{
			// Only the Pause action opens the pause menu while driving. Cancel
			// (menu Back) may still close a pause menu that is already open.
			F.I.escRef.action.performed += CancelPressed;
			var pause = PauseAction;
			if (pause != null) pause.performed += EscapePressed;
		}

		AEROText.SetActive(F.I.s_raceType != RaceType.Drift);
		DRIFTText.SetActive(F.I.s_raceType == RaceType.Drift);

		starTargets = new int[10];
		starCoroutines = new bool[10];
		for (int i = 0; i < 10; i++)
			StartCoroutine(SetStarVisible(i));

		
	}
	private void Awake()
	{
		if (primaryHud) I = this;
		stuntTemplate = StuntInfo.transform.GetChild(0).gameObject;
		fullScaleGear = currentGear.transform.localScale.x;
		smolScaleGear = fullScaleGear * 0.75f;
		rt = container.GetComponent<RectTransform>();
		hudPos0 = rt.anchoredPosition.y;
		hudHeight = -55;//-transform.parent.GetComponent<RectTransform>().sizeDelta.y / 4f;
	}
	public void Connect(VehicleParent newVehicle)
	{
		if (!newVehicle)
		{
			Debug.LogError("newVehicle is null");
			return;
		}
		ClearStuntInfo();
		infoText.Reset();

		vp = newVehicle;
		nextProgressBarUpdateTime = 0;
		foreach (var car in F.I.s_cars) AddToProgressBar(car);
		UpdatePing(true);
		UpdateMPProgress(true);

		trans = newVehicle.GetComponentInChildren<Transmission>() as GearboxTransmission;

		engine = newVehicle.GetComponentInChildren<GasMotor>();

		transform.gameObject.SetActive(true);

		gameObject.SetActive(true);

		bool inRace = F.I.s_laps > 0;
		if(F.I.gameMode == GameMode.Skate)
		{
			AERODisplay.SetActive(true);
			progressDisplay.SetActive(false);
			positionDisplay.SetActive(false);
			TIMEDisplay.SetActive(false);
			RECScoreDisplay.SetActive(true);
			RECDisplay.SetActive(false);
			LAPDisplay.SetActive(false);
		}
		else
		{
			AERODisplay.SetActive(inRace);
			progressDisplay.SetActive(inRace);
			positionDisplay.SetActive(inRace);
			TIMEDisplay.SetActive(inRace);
			RECScoreDisplay.SetActive(inRace && (F.I.s_raceType == RaceType.Stunt || F.I.s_raceType == RaceType.Drift));
			RECDisplay.SetActive(inRace && !RECScoreDisplay.activeSelf);
			LAPDisplay.SetActive(inRace);
		}
			


		if (RECDisplay.activeSelf && F.I.tracks[F.I.s_trackName].records.lap.secondsOrPts > 0)
		{
			SetRec(TimeSpan.FromSeconds(F.I.tracks[F.I.s_trackName].records.lap.secondsOrPts));
		}
		if (RECScoreDisplay.activeSelf)
		{
			if (F.I.s_raceType == RaceType.Stunt)
				SetScore((int)(F.I.tracks[F.I.s_trackName].records.stunt.secondsOrPts));
			if (F.I.s_raceType == RaceType.Drift)
				SetScore((int)(F.I.tracks[F.I.s_trackName].records.drift.secondsOrPts));
		}
	}
	public void AddToProgressBar(VehicleParent newCar)
	{
		if (!newCar) return;
		int sponsorIndex = (int)newCar.sponsor - 1;
		// Network spawn and sponsor/HUD initialization may arrive in either order.
		// The periodic update retries until these data are available.
		if (sponsorIndex < 0 || sponsorIndex >= SponserSprites.Length) return;
		if (!carProgressIcons.TryGetValue(newCar, out var icon) || !icon)
		{
			icon = Instantiate(carProgressIconPrefab, progressBar).transform;
			carProgressIcons[newCar] = icon;
			if (icon is RectTransform rect) rect.anchoredPosition = Vector2.zero;
		}
		icon.localScale = ((newCar == vp) ? 4 : 3) * Vector3.one;
		icon.name = newCar.name;
		icon.GetComponent<Image>().sprite = SponserSprites[sponsorIndex];
		icon.gameObject.SetActive(newCar.TryGetHudRaceProgress(out _));
	}
	public void RemoveFromProgressBar(VehicleParent delCar)
	{
		if (!carProgressIcons.TryGetValue(delCar, out var icon)) return;
		Destroy(icon.gameObject);
		carProgressIcons.Remove(delCar);
	}
	void EscapePressed(UnityEngine.InputSystem.InputAction.CallbackContext obj)
	{
		TogglePause(obj.control.device);
	}
	static UnityEngine.InputSystem.InputAction PauseAction =>
		F.I && F.I.escRef ? F.I.escRef.action.actionMap.FindAction("Pause") : null;
	void CancelPressed(UnityEngine.InputSystem.InputAction.CallbackContext obj)
	{
		ClosePauseFromCancel(obj.control.device);
	}
	public void ClosePauseFromCancel(UnityEngine.InputSystem.InputDevice device)
	{
		if (pauseMenu.gameObject.activeSelf) TogglePause(device);
	}
	// Escape is bound to both Pause and Cancel: act once per frame.
	int lastPauseToggleFrame = -1;
	public void TogglePause() => TogglePause(null);
	public void TogglePause(UnityEngine.InputSystem.InputDevice openingDevice)
	{
		if (lastPauseToggleFrame == Time.frameCount) return;
		lastPauseToggleFrame = Time.frameCount;
		if (CountDownSeq.Countdown <=0 && !componentPanel.gameObject.activeSelf && !raceManager.resultsSeq.gameObject.activeSelf)
		{
			if (pauseMenu.gameObject.activeSelf) pauseMenu.gameObject.SetActive(false);
			else pauseMenu.Open(openingDevice);
		}
	}
	public void UpdateStuntSeqTable(in StuntsData sData)
	{
		if (sData == null)
			return;

		// if previous stunt table hasn't ended dimming yet
		if (dimStuntTableTimer > 0)
		{
			Debug.Log("prev hasn't stopped dimming");
			dimStuntTableTimer = 0;
			ClearStuntInfo();
		}
		foreach (Stunt stunt in sData)
		{
			if (stunt.updateOverlay)
			{
				int stuntEntriesCount = StuntInfo.transform.childCount;
				if (stuntEntriesCount == 1) // if no elements; first element is just a template
				{
					AddStunt(stunt);
				}
				else // at least one element
				{
					StuntInfoOverlay lastElement = StuntInfo.transform
						.GetChild(stuntEntriesCount - 1).GetComponent<StuntInfoOverlay>();
					if (lastElement.stuntObjText.text == stunt.OverlayName())
					{
						lastElement.UpdatePostfix(stunt);
					}
					else
					{
						if (stuntEntriesCount == 7)
							Destroy(StuntInfo.transform.GetChild(1).gameObject);
						AddStunt(stunt);
					}
				}
			}
			stunt.updateOverlay = false;
		}
		if (StuntInfo.transform.childCount > ((F.I.s_raceType == RaceType.Drift) ? 1 : 2))
			StuntInfo.SetActive(true);
	}
	public void AddStunt(in Stunt stunt)
	{
		//if(!vp.followAI.isCPU)
		//	Debug.Log("addElement");
		GameObject stuntEntry = Instantiate(stuntTemplate, StuntInfo.transform);
		stuntEntry.GetComponent<StuntInfoOverlay>().WriteStuntName(stunt);
		stuntEntry.SetActive(true);
	}
	void ClearStuntInfo()
	{
		for (int i = 1; i < StuntInfo.transform.childCount; ++i)
		{
			Destroy(StuntInfo.transform.GetChild(i).gameObject);
		}
	}
	private void Update()
	{
		UpdatePing();
		UpdateMPProgress();
		if (Input.GetKeyDown(KeyCode.F3) && !pauseMenu.gameObject.activeSelf 
			&& F.I.gameMode == GameMode.Exhibition && F.I.s_cpuRivals == 0)
		{
			componentPanel.gameObject.SetActive(!componentPanel.gameObject.activeSelf);
		}
	}
	void UpdateMPProgress(bool force = false)
	{
		if (!MPProgressText) return;
		bool visible = F.I && F.I.gameMode == GameMode.Multiplayer &&
			F.I.actionHappening == ActionHappening.InRace && !F.I.s_inEditor &&
			vp && raceManager && raceManager.gameObject.activeInHierarchy;
		if (MPProgressText.gameObject.activeSelf != visible)
		{
			MPProgressText.gameObject.SetActive(visible);
			force = true;
		}
		if (!visible || (!force && Time.unscaledTime < nextMPProgressUpdate)) return;
		nextMPProgressUpdate = Time.unscaledTime + 0.5f;

		// Position() orders participants by the same live progress used by the position sprite,
		// including the owner-reported progress of remote cars in multiplayer.
		raceManager.Position(vp);
		mpProgressBuilder.Clear();
		int position = 0;
		foreach (var car in F.I.s_cars)
		{
			if (!car || !car.raceBox) continue;
			if (position > 0) mpProgressBuilder.Append('\n');
			mpProgressBuilder.Append(++position).Append(": ").Append(car.name);
			if (F.I.s_raceType == RaceType.Drift)
				mpProgressBuilder.Append(" - ").Append(Mathf.RoundToInt(car.raceBox.Drift));
			else if (F.I.s_raceType == RaceType.Stunt)
				mpProgressBuilder.Append(" - ").Append(Mathf.RoundToInt(car.raceBox.Aero));
		}
		string standings = mpProgressBuilder.ToString();
		if (MPProgressText.text != standings) MPProgressText.text = standings;
	}

	void UpdatePing(bool force = false)
	{
		if (!pingText) return;
		var network = NetworkManager.Singleton;
		bool visible = F.I && F.I.gameMode == GameMode.Multiplayer && !F.I.s_inEditor &&
			vp && raceManager && raceManager.gameObject.activeInHierarchy && network && network.IsConnectedClient;
		if (pingText.gameObject.activeSelf != visible)
		{
			pingText.gameObject.SetActive(visible);
			force = true;
		}
		if (!visible || (!force && Time.unscaledTime < nextPingUpdate)) return;
		nextPingUpdate = Time.unscaledTime + .5f;
		var transport = network.NetworkConfig.NetworkTransport;
		double totalRtt = 0;
		int samples = 0;
		if (network.IsHost)
		{
			// Average the complete host -> Relay -> client -> Relay -> host RTT.
			// Do not include the host's local connection to itself.
			var clients = network.ConnectedClientsIds;
			for (int i = 0; i < clients.Count; i++)
			{
				if (clients[i] == network.LocalClientId) continue;
				ulong rtt = transport.GetCurrentRtt(clients[i]);
				if (rtt == 0) continue; // Transport has no measurement yet.
				totalRtt += rtt;
				samples++;
			}
		}
		else
		{
			totalRtt = transport.GetCurrentRtt(NetworkManager.ServerClientId);
			if (totalRtt > 0) samples = 1;
		}
		if (samples == 0)
		{
			pingText.text = "--";
			pingText.color = Color.gray;
			return;
		}
		ulong ping = (ulong)Math.Round(totalRtt / samples);
		pingText.text = ping.ToString();
		pingText.color = ping < 80 ? Color.green : ping < 140 ? Color.yellow : Color.red;
	}
	void FixedUpdate()
	{
		if (!vp)
			return;

		// debug stunt UI
		//if (Input.GetKeyDown(KeyCode.T)) // update overlay
		//{
		//    vp.raceBox.stunts[d_select].updateOverlay = true;
		//    UpdateStuntSequenceTable();
		//}
		//else if (Input.GetKeyDown(KeyCode.Y)) // select next
		//{
		//    d_select++;
		//}
		//else if (Input.GetKeyDown(KeyCode.U)) // select prev
		//{
		//    d_select--;
		//}
		//else if (Input.GetKeyDown(KeyCode.I)) // succeeded
		//{
		//    EndStuntSeq(true);
		//}
		//else if (Input.GetKeyDown(KeyCode.O)) // failed
		//{
		//    EndStuntSeq(false);
		//}
		if (!vp.raceBox.enabled && (F.I.s_laps > 0 || F.I.gameMode == GameMode.Skate))
		{
			if (F.I.gameMode != GameMode.Splitscreen)
			{
				raceManager.PlayFinishSeq();
				gameObject.SetActive(false);
				return;
			}
		}

		ptsAnim.Play(vp.raceBox.JumpPai);

		// dim stunt table after end of evos
		if (dimStuntTableTimer > 0)
		{
			float progress = (dimStuntTableTimer) / dimmingStuntTableTime;
			for (int i = 1; i < StuntInfo.transform.childCount; ++i)
			{
				StuntInfo.transform.GetChild(i).GetComponent<StuntInfoOverlay>().DimTexts(progress);
			}
			dimStuntTableTimer -= Time.fixedDeltaTime;
		}
		if (StuntInfo.transform.childCount > 1)
		{
			var result = vp.raceBox.StuntSeqEnded(out var stuntPai);
			if (result == StuntSeqStatus.None && dimStuntTableTimer <= 0)
			{ // hide stunt panel abruptly if car suddenly isn't stunting (e.g. when resetting on track)
				ClearStuntInfo();
				StuntInfo.SetActive(false);
			}
			else if (stuntPai != null)
			{ // show animation and stunt info
				if (F.I.s_raceType != RaceType.Drift && StuntInfo.transform.childCount <= 2)
				{
					infoText.AddMessage(new Message(StuntInfo.transform.GetChild(1).GetComponent<StuntInfoOverlay>().ToString(), BottomInfoType.STUNT));
				}
				else
				{
					dimStuntTableTimer = dimmingStuntTableTime;
				}
				ptsAnim.Play(stuntPai);

				foreach (var s in stuntData)
				{
					s.positiveProgress = 0;
					s.doneTimes = 0;
				}
				if(F.I.gameMode == GameMode.Arcade && F.I.arcadeObjectiveStunts != null)
				{
					// add performed stunts to resultsInfo table
					for(int i=1; i<StuntInfo.transform.childCount; i++)
					{
						var split = StuntInfo.transform.GetChild(i).GetComponent<StuntInfoOverlay>().name.Split(',');
						for(int j=0; j<F.I.arcadeObjectiveStunts.Length; j++)
						{
							if (F.I.arcadeObjectiveStunts[j].Item1 == split[0])
							{
								if(F.I.arcadeObjectiveStunts[j].Item2 > 0)
								{
									F.I.arcadeObjectiveStunts[j].Item2 -= int.Parse(split[1]);
								}
								Debug.Log(F.I.arcadeObjectiveStunts[j].Item1 + " " + F.I.arcadeObjectiveStunts[j].Item2);
								break;
							}
						}
					}
				}
			}
		}
		if (vp.raceBox.GetStuntSeq(ref stuntData))
			UpdateStuntSeqTable(stuntData);



		Vector3 hudPos = rt.anchoredPosition;
		if (F.I.gameMode == GameMode.Splitscreen)
		{
			// SplitScreenRace fits the whole panel to its viewport. Suspension
			// movement must not move that fitted panel below the viewport centre.
			spring_pos = spring_v = 0;
			hudPos.y = 0;
		}
		else
		{
			// HUD vibrates along with dampers in the full-screen layout.
			if (vp.wheels != null)
				compression = Mathf.Min(vp.wheels[0].susParent.compression, vp.wheels[1].susParent.compression);
			float target = Mathf.Lerp(hudPos0, hudHeight - hudPos0, compression);
			damper_spring(ref spring_pos, ref spring_v, target, spring_maxV);
			hudPos.y = spring_pos;
		}
		rt.anchoredPosition = hudPos;

		// Gears
		currentGear.sprite = gearsSprites[trans.currentGear];
		float scale = currentGear.transform.localScale.x;
		if (trans.selectedGear != trans.currentGear)
			scale = Mathf.Lerp(scale, smolScaleGear, 20 * Time.fixedDeltaTime);
		else
			scale = Mathf.Lerp(scale, fullScaleGear, 20 * Time.fixedDeltaTime);
		currentGear.transform.localScale = Vector3.one * scale;

		// RPM indicator
		Vector3 rpmRotation = rpmIndicator.rotation.eulerAngles;
		rpmRotation.z = Mathf.LerpUnclamped(minRpmRotation, maxRpmRotation, engine.targetPitch);
		rpmIndicator.rotation = Quaternion.Euler(rpmRotation);

		// Speedometer 888
		int speed = Mathf.Clamp((int)(vp.velMag * 3.6f), 0, 999);
		for (int i = 2; i >= 0; --i)
		{
			int letter = speed % 10;
			SpeedoRows[i].sprite = speedoSprites[letter];
			if (letter == 0 && speed < 10)
				SpeedoRows[i].color = new Color32(128, 128, 128, 128);
			else
				SpeedoRows[i].color = Color.white;
			speed /= 10;
		}
		// Update battery level
		Vector3 batteryLackPosition = batteryLack.anchoredPosition;
		if (vp.SourceEnergyPercent < vp.SourceEnergyThreshold)
		{  // low battery level blink
			if (batteryCutOffTimer == 0 || Time.time - batteryCutOffTimer > 1)
				batteryCutOffTimer = Time.time;

			if (Time.time - batteryCutOffTimer < 0.5f)
				batteryLackPosition.x = maxBatteryLack;
			else
				batteryLackPosition.x = Mathf.Lerp(maxBatteryLack, minBatteryLack, vp.SourceEnergyPercent);
		}
		else
			batteryLackPosition.x = Mathf.Lerp(maxBatteryLack, minBatteryLack, vp.SourceEnergyPercent);
		batteryLack.anchoredPosition = batteryLackPosition;


		if (positionDisplay.activeSelf)
		{  // Update position (1st to 10th)
			int racePosition = raceManager.Position(vp)+1;
			positionImage.sprite = positionsSprites[racePosition];
			//positionImage.SetNativeSize();
			positionSuffixImage.SetActive(racePosition > 3);
		}
		// debug LAP rollers
		//if (Input.GetKeyDown(KeyCode.Alpha0))
		//    vp.raceBox.lapStartTime = DateTime.Now.AddSeconds(-55);
		//if (Input.GetKeyDown(KeyCode.Alpha1))
		//    vp.raceBox.lapStartTime = DateTime.Now.AddSeconds(-595); // < 10 minutes
		//if (Input.GetKeyDown(KeyCode.Alpha2))
		//    vp.raceBox.lapStartTime = DateTime.Now.AddSeconds(-3595); // < 60 minutes
		//if (Input.GetKeyDown(KeyCode.Alpha3))
		//    vp.raceBox.lapStartTime = DateTime.Now.AddSeconds(-7195); // < 2 hours
		//if (Input.GetKeyDown(KeyCode.Alpha4))
		//{
		//    vp.raceBox.NextLap();
		//}

		TimeSpan? curLapTime = vp.raceBox.CurLaptime;
		if (curLapTime.HasValue)
		{
			SetRollers(curLapTime.Value, ref lapRollers, true);
		}
		else
		{
			foreach (var roller in lapRollers)
				roller.SetActive(false);
		}

		if (LAPDisplay.activeSelf)
		{
			if (vp.raceBox.curLap > 0)
			{
				lapNoRollers[1].SetValue(vp.raceBox.curLap % 10); // ones
				lapNoRollers[0].SetValue(vp.raceBox.curLap / 10); // tens

				lapNoRollers[3].SetValue(F.I.s_laps % 10); // ones
				lapNoRollers[2].SetValue(F.I.s_laps / 10); // tens
			}
			else
			{
				foreach (var roller in lapNoRollers)
					roller.SetActive(false);
			}
		}

		if (AERODisplay.activeSelf)
		{
			// UPPER PANEL
			if (vp.raceBox.starLevel != carStarLevel)
			{
				for (int i = 0; i < 10; ++i)
				{
					starTargets[i] = (i < vp.raceBox.starLevel) ? 1 : 0;
					StartCoroutine(SetStarVisible(i));
				}
			}
			carStarLevel = vp.raceBox.starLevel;

			// Alternative AERO movement
			float score = (F.I.s_raceType == RaceType.Drift) ? vp.raceBox.Drift : vp.raceBox.Aero;
			// for (int i = 6; i >= 0; --i)
			// {
			// 	mainRollers[i].SetFrac(score % 10f / 10f);
			// 	score /= 10;
			// }
			// original AERO movement
			score /= 10;
			mainRollers[6].SetFrac(score % 10f);
			for (int i = 5; i >= 0; --i)
			{
				mainRollers[i].SetValue((int)(score % 10f));
				score /= 10;
			}

			// Combo Blinker
			if (vp.raceBox.grantedComboTime > 0)
			{
				float blinkPeriod = Mathf.Lerp(0.2f, 1f,
					Mathf.InverseLerp(1f, 5f, vp.raceBox.grantedComboTime));
				blinkerPhase = Mathf.Repeat(blinkerPhase + Time.fixedDeltaTime / blinkPeriod, 1f);

				Color clr = blinker.color;
				clr.a = Mathf.Lerp(.5f, 1, Mathf.Sin(Mathf.PI * blinkerPhase));
				blinker.color = clr;
			}
			else
			{
				blinkerPhase = 0;
				Color clr = blinker.color;
				clr.a = Mathf.Lerp(clr.a, 0, Time.fixedDeltaTime);
				blinker.color = clr;
			}
		}

		if (progressDisplay.activeSelf && vp && Time.unscaledTime >= nextProgressBarUpdateTime)
		{
			nextProgressBarUpdateTime = Time.unscaledTime + 0.5f;
			bool playerProgressReady = vp.TryGetHudRaceProgress(out float playerDistance);
			foreach (var car in F.I.s_cars)
			{
				AddToProgressBar(car);
				if (!car || !carProgressIcons.TryGetValue(car, out var icon) ||
					!(icon is RectTransform iconRect)) continue;
				bool ready = car.TryGetHudRaceProgress(out float distance) && playerProgressReady;
				icon.gameObject.SetActive(ready);
				if (!ready) continue;
				Vector2 pos = iconRect.anchoredPosition;
				pos.x = 230f * Mathf.Clamp(distance - playerDistance, -1f, 1f);
				iconRect.anchoredPosition = pos;
			}
		}
	}
	int[] starTargets;
	bool[] starCoroutines;

	public void SetRec(TimeSpan lapTime)
	{
		if (lapTime == TimeSpan.MaxValue)
		{
			foreach (var roller in recRollers)
				roller.SetActive(false);
		}
		else
		{
			SetRollers(lapTime, ref recRollers);
		}
	}
	public void SetScore(int score)
	{
		SetRollers(score, ref recScoreRollers);
	}
	IEnumerator SetStarVisible(int starNumber)
	{
		if (starCoroutines[starNumber])
			yield break;

		starCoroutines[starNumber] = true;
		Image starImg = starsParent.GetChild(starNumber).GetComponent<Image>();
		starImg.gameObject.SetActive(true);
		float beginA = starImg.color.a;
		var c = starImg.color;
		float timer = 0;

		while (c.a != starTargets[starNumber])
		{
			if (starTargets[starNumber] == 1)
			{
				starImg.transform.localScale = Mathf.Lerp(2, 1, 2 * timer) * Vector3.one;
			}
			c.a = Mathf.Lerp(beginA, starTargets[starNumber], 2 * timer);
			starImg.color = c;
			timer += Time.deltaTime;
			yield return null;
		}
		starCoroutines[starNumber] = false;
	}
	void SetRollers(int score, ref Roller[] rollers)
	{
		for (int i = rollers.Length-1; i >= 0; --i)
		{
			rollers[i].SetValue(score % 10);
			score /= 10;
		}
	}
	void SetRollers(in TimeSpan timespan, ref Roller[] rollers, bool millisecondsAsFrac = false)
	{
		if (timespan < TimeSpan.FromMinutes(10)) // laptime < 10 mins
		{
			rollers[0].SetValue(timespan.Minutes);

			int seconds = timespan.Seconds;
			rollers[2].SetValue(seconds % 10); // ones
			rollers[1].SetValue(seconds / 10); // tens


			if (millisecondsAsFrac)
			{
				float mills = timespan.Milliseconds / 1000f;
				rollers[4].SetFrac(mills % 0.1f * 10); // frac ones
				rollers[3].SetFrac(mills); // frac tens
			}
			else
			{
				int mills = timespan.Milliseconds / 10;
				rollers[4].SetValue(mills % 10); // ones
				rollers[3].SetValue(mills / 10); // tens
			}
		}
		else
		{ // laptime > 10mins
			rollers[0].SetValue(timespan.Hours);

			int minutes = timespan.Minutes;
			rollers[2].SetValue(minutes % 10); // ones
			rollers[1].SetValue(minutes / 10); // tens

			int seconds = timespan.Seconds;
			rollers[4].SetValue(seconds % 10); // ones
			rollers[3].SetValue(seconds / 10); // tens
		}
	}

	void damper_spring(ref float x, ref float v, in float x_goal, in float v_goal)
	{
		float dt = Time.fixedDeltaTime;
		float g = x_goal;
		float q = v_goal;
		float s = frequency_to_stiffness(frequency);
		float d = halflife_to_damping(halflife);
		float c = g + (d * q) / (s + Mathf.Epsilon);
		float y = d / 2.0f;

		if (Mathf.Abs(s - (d * d) / 4.0f) < Mathf.Epsilon) // Critically Damped
		{
			float j0 = x - c;
			float j1 = v + j0 * y;

			float eydt = fast_negexp(y * dt);

			x = j0 * eydt + dt * j1 * eydt + c;
			v = -y * j0 * eydt - y * dt * j1 * eydt + j1 * eydt;
		}
		else if (s - (d * d) / 4.0f > 0.0) // Under Damped
		{
			float w = Mathf.Sqrt(s - (d * d) / 4.0f);
			float j = Mathf.Sqrt(squaref(v + y * (x - c)) / (w * w + Mathf.Epsilon) + squaref(x - c));
			float p = Mathf.Atan((v + (x - c) * y) / (-(x - c) * w + Mathf.Epsilon));

			j = (x - c) > 0.0f ? j : -j;

			float eydt = fast_negexp(y * dt);

			x = j * eydt * Mathf.Cos(w * dt + p) + c;
			v = -y * j * eydt * Mathf.Cos(w * dt + p) - w * j * eydt * Mathf.Sin(w * dt + p);
		}
		else if (s - (d * d) / 4.0f < 0.0) // Over Damped
		{
			float y0 = (d + Mathf.Sqrt(d * d - 4 * s)) / 2.0f;
			float y1 = (d - Mathf.Sqrt(d * d - 4 * s)) / 2.0f;
			float j1 = (c * y0 - x * y0 - v) / (y1 - y0);
			float j0 = x - j1 - c;

			float ey0dt = fast_negexp(y0 * dt);
			float ey1dt = fast_negexp(y1 * dt);

			x = j0 * ey0dt + j1 * ey1dt + c;
			v = -y0 * j0 * ey0dt - y1 * j1 * ey1dt;
		}
		float frequency_to_stiffness(float frequency)
		{
			return squaref(2.0f * Mathf.PI * frequency);
		}

		float halflife_to_damping(float halflife)
		{
			return (4.0f * 0.69314718056f) / (halflife + Mathf.Epsilon);
		}
		float fast_negexp(float x)
		{
			return 1.0f / (1.0f + x + 0.48f * x * x + 0.235f * x * x * x);
		}
		float squaref(float x) { return x * x; }
	}
}
