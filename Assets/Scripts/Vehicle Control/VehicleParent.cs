using UnityEngine;
using System.Collections;
using System.Collections.Generic;
using System;
using Unity.Netcode;
using Unity.Collections;
using Unity.Profiling;

namespace RVP
{
	//public struct StatePayload : INetworkSerializable
	//{
	//	public int tick;
	//	public DateTime timestamp;
	//	public Vector3 position;
	//	public Quaternion rotation;
	//	public Vector3 velocity;
	//	public Vector3 angularVelocity;

	//	public StatePayload(int tick, VehicleParent vp) : this()
	//	{
	//		this.tick = tick;
	//		timestamp = DateTime.UtcNow;
	//		position = vp.tr.position;
	//		rotation = vp.tr.rotation;
	//		velocity = vp.rb.velocity;
	//		angularVelocity = vp.rb.angularVelocity;
	//	}

	//	public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
	//	{
	//		s.SerializeValue(ref tick);
	//		s.SerializeValue(ref position);
	//		s.SerializeValue(ref rotation);
	//		s.SerializeValue(ref velocity);
	//		s.SerializeValue(ref angularVelocity);
	//		s.SerializeValue(ref timestamp);
	//	}
	//}
	//public struct InputPayload : INetworkSerializable
	//{
	//	public int tick;
	//	byte honkBoostShift;
	//	ushort accel;
	//	ushort steer;
	//	ushort brake;
	//	ushort roll;
	//	public void ApplyToCar(VehicleParent vp)
	//	{
	//		vp.SetAccel(Mathf.HalfToFloat(accel));
	//		vp.SetSteer(Mathf.HalfToFloat(steer));
	//		vp.SetBrake(Mathf.HalfToFloat(brake));
	//		vp.SetRoll(Mathf.HalfToFloat(roll));
	//		vp.SetHonkerInput(honkBoostShift & 0x01);
	//		vp.SetBoost((honkBoostShift >> 1) & 0x01);
	//		vp.SetRoll((honkBoostShift >> 2) & 0x01);
	//	}
	//	public InputPayload(VehicleParent vp, int tick)
	//	{
	//		accel = Mathf.FloatToHalf(vp.accelInput);
	//		steer = Mathf.FloatToHalf(vp.steerInput);
	//		brake = Mathf.FloatToHalf(vp.brakeInput);
	//		roll = Mathf.FloatToHalf(vp.rollInput);
	//		honkBoostShift = (byte)(vp.honkInput | vp.boostButton << 1 | vp.SGPshiftbutton << 2);
	//		this.tick = tick;

	//	}
	//	public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
	//	{
	//		if(s.IsWriter)
	//		{
	//			s.SerializeValue(ref honkBoostShift);
	//			s.SerializeValue(ref accel);
	//			s.SerializeValue(ref steer);
	//			s.SerializeValue(ref brake);
	//			s.SerializeValue(ref roll);

	//			s.SerializeValue(ref tick);
	//		}
	//	}
	//}

	public enum CatchupStatus { NoCatchup, Speeding, Slowing };

	[RequireComponent(typeof(Rigidbody))]
	[DisallowMultipleComponent]
	[AddComponentMenu("RVP/Vehicle Controllers/Vehicle Parent", 0)]

	// Vehicle root class
	public class VehicleParent : NetworkBehaviour
	{
		static readonly ProfilerMarker OriginalPhysicsStepMarker =
			new ProfilerMarker("RVP.VehicleParent.OriginalPhysicsStep");
		//public Transform roadColParent;
		public Renderer antennaFlag;
		[NonSerialized]
		public Antenna antenna;
		public MeshRenderer[] springRenderers;
		public AudioSource honkerAudio;
		public SampleText sampleText;
		[NonSerialized]
		public BasicInput basicInput;
		[NonSerialized]
		public CarConfig carConfig;
		[NonSerialized]
		public OriginalVehiclePhysics originalVehiclePhysics;
		[NonSerialized]
		public OriginalVehicleCarSetup originalPartsSetup;
		readonly float[] prefabSuspensionTravel = new float[4];
		bool wasKinematicBeforePhysicsSetup;
		public float PrefabSuspensionTravel(int wheelIndex)
		{
			return wheelIndex >= 0 && wheelIndex < prefabSuspensionTravel.Length
				? prefabSuspensionTravel[wheelIndex] : 0;
		}
		public RailbarLogic ActiveRailbar { get; internal set; }
		internal float RailbarContactTime = float.NegativeInfinity;
		public bool HasRailbarTriggerContact => ActiveRailbar && ActiveRailbar.isActiveAndEnabled &&
			Time.fixedTime - RailbarContactTime <= Time.fixedDeltaTime * 1.5f;
		public Vector3 RailbarVelocity { get; internal set; }
		public Vector3 RailbarAngularVelocity { get; internal set; }
		internal float RailbarReleaseTime = float.NegativeInfinity;
		public Vector3 WorldAngularVelocity => ActiveRailbar ? RailbarAngularVelocity
			: originalVehiclePhysics != null ? originalVehiclePhysics.SourceAngularVelocity : Vector3.zero;
		public float SourceEnergy => originalVehiclePhysics != null ? originalVehiclePhysics.Energy : 0;
		public float SourceEnergyPercent => originalVehiclePhysics != null ? originalVehiclePhysics.EnergyPercent : 0;
		public float SourceEnergyThreshold => originalVehiclePhysics != null ? originalVehiclePhysics.EnergyThreshold : 0;
		public void UseOriginalPhysics(OriginalVehiclePhysicsConfig config)
		{
			ActiveRailbar?.Release(this);
			if (!OriginalVehiclePhysics.IsUsable(config))
				throw new InvalidOperationException($"Missing or invalid original vehicle physics data: {config?.sourceConfig ?? carConfig?.name}");
			originalVehiclePhysics = new OriginalVehiclePhysics(this, config);
			if (F.I.gameMode == GameMode.Multiplayer && !GetComponent<NetworkVehicleSyncGuard>())
				gameObject.AddComponent<NetworkVehicleSyncGuard>();
		}
		public void RefreshOriginalPhysicsParameters()
		{
			originalVehiclePhysics?.RefreshParameters();
		}
		/// <summary>
		/// starting from 0
		/// </summary>
		public int carNumber;
		[NonSerialized]
		public Ghost ghost;
		public GameObject bodyObj;
		[System.NonSerialized]
		public Rigidbody rb;
		[System.NonSerialized]
		public Transform tr;
		[System.NonSerialized]
		public Transform norm; // Normal orientation object

		/// <summary>
		/// This can't be set to random.
		/// </summary>
		NetworkVariable<Livery> _sponsor = new(Livery.Random);
		readonly NetworkVariable<bool> networkTurboActive = new(false,
			NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
		public bool AerodynamicTrailVisible
		{
			get
			{
				if (followAI && followAI.IsCPU) return true;
				if (F.I.gameMode == GameMode.Multiplayer)
					return !IsOwner || F.I.playerData.trail;
				return !IsLocalHuman || F.I.playerData.trail;
			}
		}

		public struct WheelPresentationState : INetworkSerializable, IEquatable<WheelPresentationState>
		{
			public Vector4 rpm, forwardSlip, sidewaysSlip, gripUsage;
			public Vector4 tireParticleTotals;
			public Vector4 bodyPose; // roll, displayed pitch, heave; W marks a valid snapshot
			public byte groundedMask, skidMask;
			public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
			{
				serializer.SerializeValue(ref rpm);
				serializer.SerializeValue(ref forwardSlip);
				serializer.SerializeValue(ref sidewaysSlip);
				serializer.SerializeValue(ref gripUsage);
				serializer.SerializeValue(ref tireParticleTotals);
				serializer.SerializeValue(ref bodyPose);
				serializer.SerializeValue(ref groundedMask);
				serializer.SerializeValue(ref skidMask);
			}
			public bool Equals(WheelPresentationState other) => rpm.Equals(other.rpm) &&
				forwardSlip.Equals(other.forwardSlip) && sidewaysSlip.Equals(other.sidewaysSlip) && gripUsage.Equals(other.gripUsage) &&
				tireParticleTotals.Equals(other.tireParticleTotals) && bodyPose.Equals(other.bodyPose) &&
				groundedMask == other.groundedMask && skidMask == other.skidMask;
		}
		readonly NetworkVariable<WheelPresentationState> networkWheelPresentation = new(default,
			NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
		float nextWheelPresentationSyncTime;
		public bool UsesRemoteWheelPresentation => F.I.gameMode == GameMode.Multiplayer && IsSpawned && !IsOwner;
		public void GetRemoteTireEffects(int index, out bool grounded, out bool skid, out int particleTotal)
		{
			grounded = skid = false;
			particleTotal = 0;
			if (!UsesRemoteWheelPresentation || index < 0 || index >= 4) return;
			var state = networkWheelPresentation.Value;
			grounded = (state.groundedMask & (1 << index)) != 0;
			skid = (state.skidMask & (1 << index)) != 0;
			particleTotal = (int)state.tireParticleTotals[index];
		}
		public void ApplyRemoteWheelPresentation(Wheel wheel, int index)
		{
			if (!UsesRemoteWheelPresentation || index < 0 || index >= 4) return;
			var state = networkWheelPresentation.Value;
			wheel.currentRPM = wheel.rawRPM = wheel.connected ? state.rpm[index] : 0;
			wheel.forwardSlip = state.forwardSlip[index];
			wheel.sidewaysSlip = state.sidewaysSlip[index];
			wheel.originalGripUsage = state.gripUsage[index];
		}
		void SynchronizeWheelPresentation()
		{
			if (wheels == null || wheels.Length < 4 || originalVehiclePhysics == null) return;
			var state = new WheelPresentationState();
			Vector3 bodyPose = originalVehiclePhysics.BodyPresentation;
			state.bodyPose = new Vector4(bodyPose.x, bodyPose.y, bodyPose.z, 1);
			for (int i = 0; i < 4; i++)
			{
				Wheel wheel = wheels[i];
				state.tireParticleTotals[i] = originalVehiclePhysics.GetTireParticleEventTotal(i);
				if (!wheel || !wheel.connected || ActiveRailbar) continue;
				state.rpm[i] = wheel.currentRPM;
				originalVehiclePhysics.GetWheelSlip(i, out float forwardSlip, out float sidewaysSlip);
				state.forwardSlip[i] = forwardSlip;
				state.sidewaysSlip[i] = sidewaysSlip;
				state.gripUsage[i] = originalVehiclePhysics.GetWheelGripUsage(i);
				if (originalVehiclePhysics.HasWheelGroundContact(i))
				{
					state.groundedMask |= (byte)(1 << i);
					if (originalVehiclePhysics.ShouldEmitSourceSkidStrip(i))
						state.skidMask |= (byte)(1 << i);
				}
			}
			// Send at most 20 updates per second, but transmit stopping immediately.
			bool stopped = state.rpm == Vector4.zero && networkWheelPresentation.Value.rpm != Vector4.zero;
			if (!stopped && Time.unscaledTime < nextWheelPresentationSyncTime) return;
			nextWheelPresentationSyncTime = Time.unscaledTime + 0.05f;
			if (!networkWheelPresentation.Value.Equals(state)) networkWheelPresentation.Value = state;
		}
		public bool BoostPresentationActive => F.I.gameMode == GameMode.Multiplayer && IsSpawned && !IsOwner
			? networkTurboActive.Value
			: !ActiveRailbar && originalVehiclePhysics != null && originalVehiclePhysics.TurboActive;

		[System.NonSerialized]
		public float accelInput;
		[System.NonSerialized]
		public int honkInput;
		[System.NonSerialized]
		float requestedBrakeInput;
		public bool StartBrakeActive => F.I && !F.I.s_inEditor && raceBox &&
			raceBox.enabled && CountDownSeq.Countdown > 0;
		public float DriverBrakeInput => requestedBrakeInput;
		public float brakeInput => StartBrakeActive ? 1f : requestedBrakeInput;
		[System.NonSerialized]
		[Range(-1, 1)]
		public float steerInput;
		[System.NonSerialized]
		float requestedEbrakeInput;
		public float ebrakeInput => StartBrakeActive ? 1f : requestedEbrakeInput;
		[System.NonSerialized]
		public int boostButton;
		[System.NonSerialized]
		public int SGPshiftbutton;
		[System.NonSerialized]
		public float rollInput;
		// Gamepad stunt mode inputs, separate from throttle, brake and steering.
		// Pitch: +1 front flip, -1 back flip. Yaw and roll: +1 right, -1 left.
		[System.NonSerialized]
		public bool stuntInputsSeparate;
		[System.NonSerialized]
		public float stuntPitchInput, stuntYawInput, stuntRollInput;
		[NonSerialized]
		public float resetOnTrackTime = 0;
		public Vector3 worldCOM { get; private set; }

		//NetworkVariable<float> _accelInput = new(writePerm: NetworkVariableWritePermission.Owner);
		//public float accelInput { get { return _accelInput.Value; } set { _accelInput.Value = value; } }
		//[System.NonSerialized]
		//NetworkVariable<int> _honkInput = new(writePerm: NetworkVariableWritePermission.Owner);
		//public int honkInput { get { return _honkInput.Value; } set { _honkInput.Value = value; } }
		//[System.NonSerialized]
		//NetworkVariable<float> _brakeInput = new(writePerm: NetworkVariableWritePermission.Owner);
		//public float brakeInput { get { return _brakeInput.Value; } set { _brakeInput.Value = value; } }
		//[Range(-1, 1)]
		//NetworkVariable<float> _steerInput = new(writePerm: NetworkVariableWritePermission.Owner);
		//public float steerInput { get { return _steerInput.Value; } set { _steerInput.Value = value; } }
		//[System.NonSerialized]
		//public float ebrakeInput;
		//[System.NonSerialized]
		//NetworkVariable<int> _boostButton = new(writePerm: NetworkVariableWritePermission.Owner);
		//public int boostButton { get { return _boostButton.Value; } set { _boostButton.Value = value; } }
		//[System.NonSerialized]
		//NetworkVariable<int> _SGPshiftbutton = new(writePerm: NetworkVariableWritePermission.Owner);
		//public int SGPshiftbutton { get { return _SGPshiftbutton.Value; } set { _SGPshiftbutton.Value = value; } }

		//[System.NonSerialized]
		//NetworkVariable<int> _rollButton = new(writePerm: NetworkVariableWritePermission.Owner);
		//public int rollInput { get { return _boostButton.Value; } set { _boostButton.Value = value; } }

		public Livery sponsor
		{
			get
			{
				return _sponsor.Value;
			}
			set
			{
				if (ServerC.I.AmHost)
				{
					if (value == Livery.Random)
					{
						if (name == F.I.playerData.playerName)
						{
							// pick random from unlocked liveries
							var pickedLivery = F.I.unlockedLiveries.GetRandom();
							if (pickedLivery == null || pickedLivery == Livery.Random)
								value = F.I.cars[carNumber].defaultLivery;
							else
								value = pickedLivery.Value;
						}
						else
						{
							value = F.RandomLivery();
						}
					}
					_sponsor.Value = value;
				}
			}
		}

		readonly NetworkVariable<FixedString128Bytes> networkLobbyPlayerId = new();
		public string LobbyPlayerId
		{
			get => networkLobbyPlayerId.Value.ToString();
			set { if (IsServer) networkLobbyPlayerId.Value = new FixedString128Bytes(value); }
		}
		NetworkVariable<FixedString32Bytes> _name = new(); // SERVER
		public new string name
		{
			get
			{
				return _name.Value.ToString();
			}
			set
			{
				if (ServerC.I.AmHost)
				{
					base.name = value;
					_name.Value = value;
				}
			}
		}
		[System.NonSerialized]
		public bool SGPlockbutton;
		[System.NonSerialized]
		public bool lightsInput;
		[System.NonSerialized]
		public bool upshiftPressed;
		[System.NonSerialized]
		public bool downshiftPressed;
		[System.NonSerialized]
		public float upshiftHold;
		[System.NonSerialized]
		public float downshiftHold;
		[System.NonSerialized]
		public float pitchInput;
		[System.NonSerialized]
		public float yawInput;


		public GameObject[] frontLights;
		public GameObject[] rearLights;

		Material rearLightsLighter;
		Material rearLightsDarker;
		readonly List<Material> lampMaterialInstances = new();
		public GasMotor engine;
		public Transform batteryLoadingParticleSystemParent;


		bool stopUpshift;
		bool stopDownShift;

		[System.NonSerialized]
		public Vector3 localVelocity; // Local space velocity
		[System.NonSerialized]
		public Vector3 localAngularVel; // Local space angular velocity
		[System.NonSerialized]
		public Vector3 forwardDir; // Forward direction
		[System.NonSerialized]
		public Vector3 rightDir; // Right direction
		[System.NonSerialized]
		public Vector3 upDir; // Up direction
		[System.NonSerialized]
		public float forwardDot; // Dot product between forwardDir and GlobalControl.worldUpDir
		[System.NonSerialized]
		public float rightDot; // Dot product between rightDir and GlobalControl.worldUpDir
		[System.NonSerialized]
		public float upDot; // Dot product between upDir and GlobalControl.worldUpDir
		[System.NonSerialized]
		public float velMag; // Velocity magnitude
		Vector3 prevVel;
		[System.NonSerialized]
		public float sqrVelMag; // Velocity squared magnitude
		public Vector3 acceleration { get; private set; }
		public bool reversing => originalVehiclePhysics != null && originalVehiclePhysics.CurrentGear == 0;
		[Tooltip("convention for placing wheels is FL, FR, RL, RR")]
		public Wheel[] wheels;
		[System.NonSerialized]
		public int groundedWheels; // Number of wheels grounded
		public int reallyGroundedWheels; // Number of really grounded wheels (cars can steer in air)
		[System.NonSerialized]
		public Vector3 wheelNormalAverage; // Average normal of the wheel contact points
		Vector3 wheelContactsVelocity; // Average velocity of wheel contact points

		[Header("Crashing")]
		public AudioSource roadNoiseSnd;
		public AudioSource crashSnd;
		public AudioSource scrapeSnd;
		public AudioSource batteryLoadingSnd;
		public AudioClip[] crashClips;
		[System.NonSerialized]
		public bool playCrashSounds = true;
		public ParticleSystem sparks;
		[System.NonSerialized]
		public bool playCrashSparks = true;

		[Header("Steering wheel")]
		public SteeringControl steeringControl;
		/// <summary>
		/// touching anything
		/// </summary>
		public bool colliding;
		private Coroutine colCo;
		public bool crashing; // serious impact
		[NonSerialized]
		public GameObject customCam;
		public bool Owner { get { return IsOwner || F.I.gameMode != GameMode.Multiplayer; } }
		[NonSerialized] public int localPlayerIndex = -1;
		[NonSerialized] public CameraControl localCamera;
		[NonSerialized] public SGP_HUD localHud;
		public bool IsLocalHuman => localPlayerIndex >= 0 || (RaceManager.I && RaceManager.I.playerCar == this);
		[NonSerialized]
		public int lastRoundScore;
		[Rpc(SendTo.SpecifiedInParams)]
		public void RelinquishRpc(RpcParams ps)
		{
			NetworkObject.RemoveOwnership();
			Destroy(gameObject);
		}
		[Rpc(SendTo.SpecifiedInParams)]
		public void RequestRaceboxValuesRpc(RpcParams ps)
		{
			SynchRaceboxValuesRpc(raceBox.enabled, ServerC.I.PlayerMe.ScoreGet(), raceBox.curLap, followAI.dist, followAI.progress, raceBox.Aero, raceBox.Drift,
				(float)raceBox.bestLapTime.TotalSeconds, (float)raceBox.raceTime.TotalSeconds,
				RpcTarget.Single(ps.Receive.SenderClientId, RpcTargetUse.Temp));
		}
		[Rpc(SendTo.SpecifiedInParams)]
		public void SynchRaceboxValuesRpc(bool enabled, int lastRoundScore, int curLap, float dist, float progress, float aero, float drift,
			float bestLapSecs, float raceTimeSecs, RpcParams ps)
		{
			if (RaceManager.I && RaceManager.I.RestartInProgress) return;
			this.lastRoundScore = lastRoundScore;
			raceBox.UpdateValues(enabled, curLap, dist, progress, aero, drift, bestLapSecs, raceTimeSecs);
			ResultsView.Add(this);
		}
		float nextProgressSyncTime;
		float remoteHudProgress;
		long remoteProgressRaceTicks;
		double remoteProgressSampleTime = double.NegativeInfinity;

		// Keep HUD icons and live standings independent of remote path projection and missed lap triggers.
		// Owner lap validation and the local car's progress still use the local RaceBox.
		public bool TryGetHudRaceProgress(out float progress)
		{
			progress = 0;
			if (!Owner && F.I.gameMode == GameMode.Multiplayer)
			{
				// A replica can spawn before its first transform/progress update.
				// Do not initialize its icon from that provisional path projection.
				if (remoteProgressRaceTicks != F.I.raceStartDate.Ticks ||
					double.IsNegativeInfinity(remoteProgressSampleTime)) return false;
				progress = remoteHudProgress;
			}
			else
			{
				if (!raceBox || !followAI || !followAI.trackPathCreator) return false;
				progress = raceBox.RaceProgressLaps;
			}
			return !float.IsNaN(progress) && !float.IsInfinity(progress);
		}

		void SynchronizeHudProgress()
		{
			if (!raceBox || !followAI || F.I.actionHappening != ActionHappening.InRace ||
				!RaceManager.I || !RaceManager.I.RaceStartPrepared || RaceManager.I.RestartInProgress ||
				Time.unscaledTime < nextProgressSyncTime)
				return;
			nextProgressSyncTime = Time.unscaledTime + 0.5f;
			float progress = raceBox.RaceProgressLaps;
			if (float.IsNaN(progress) || float.IsInfinity(progress)) return;
			SynchronizeHudProgressRpc(progress, NetworkManager.ServerTime.Time, F.I.raceStartDate.Ticks);
		}

		// Absolute snapshots recover after packet loss without queuing obsolete updates.
		[Rpc(SendTo.NotOwner, Delivery = RpcDelivery.Unreliable)]
		void SynchronizeHudProgressRpc(float progress, double sampleTime, long raceStartTicks,
			RpcParams rpcParams = default)
		{
			if (rpcParams.Receive.SenderClientId != OwnerClientId ||
				F.I.gameMode != GameMode.Multiplayer || F.I.actionHappening != ActionHappening.InRace ||
				raceStartTicks != F.I.raceStartDate.Ticks ||
				!RaceManager.I || RaceManager.I.RestartInProgress ||
				float.IsNaN(progress) || float.IsInfinity(progress) ||
				double.IsNaN(sampleTime) || double.IsInfinity(sampleTime)) return;
			if (remoteProgressRaceTicks == raceStartTicks && sampleTime <= remoteProgressSampleTime) return;
			remoteProgressRaceTicks = raceStartTicks;
			remoteProgressSampleTime = sampleTime;
			remoteHudProgress = progress;
		}

		float aeroSyncElapsed;
		void SynchronizeAeroScore()
		{
			if (F.I.s_raceType != RaceType.Stunt || F.I.actionHappening != ActionHappening.InRace ||
				!raceBox.enabled || CountDownSeq.Countdown > 0 ||
				(RaceManager.I && RaceManager.I.RestartInProgress))
			{
				aeroSyncElapsed = 0;
				return;
			}
			aeroSyncElapsed += Time.fixedDeltaTime;
			if (aeroSyncElapsed < 15f) return;
			aeroSyncElapsed %= 15f;
			SynchronizeAeroScoreRpc(raceBox.Aero, F.I.raceStartDate.Ticks);
		}
		[Rpc(SendTo.NotOwner)]
		void SynchronizeAeroScoreRpc(float aeroScore, long raceStartTicks, RpcParams rpcParams = default)
		{
			if (rpcParams.Receive.SenderClientId != OwnerClientId ||
				F.I.gameMode != GameMode.Multiplayer || F.I.s_raceType != RaceType.Stunt ||
				F.I.raceStartDate.Ticks != raceStartTicks || !raceBox.enabled ||
				(RaceManager.I && RaceManager.I.RestartInProgress) ||
				float.IsNaN(aeroScore) || float.IsInfinity(aeroScore) || aeroScore < 0)
				return;
			raceBox.Aero = aeroScore;
			ResultsView.Add(this);
		}
		public FollowAI followAI { get; private set; }
		public RaceBox raceBox { get; private set; }

		int roadSurfaceType;
		[NonSerialized]
		public float tyresOffroad;

		public CatchupStatus catchupStatus { get; private set; }

		private float lastCrashingTime;

		public void SetCatchup(CatchupStatus newStatus)
		{
			catchupStatus = newStatus;
		}
		void OnSponsorChanged()
		{
			var mr = bodyObj.GetComponent<MeshRenderer>();
			string matName = mr.sharedMaterial.name;
			if (matName.Contains("Variant"))
				matName = matName[..matName.IndexOf(' ')];
			matName = matName[..^1] + ((int)sponsor).ToString();
			Material newMat = Resources.Load<Material>("materials/" + matName);
			newMat.name = matName;
			newMat.mainTexture = ImgPathToTexture2D(F.I.documentsSGPRpath + "textures/" + matName + ".jpg");

			// Both lamp states keep the painted lens texture in the lit pass. The
			// brake tint is brighter, but neither state replaces probe lighting
			// with a constant emissive glow.
			rearLightsLighter.mainTexture = newMat.mainTexture;
			rearLightsDarker.mainTexture = newMat.mainTexture;
			// assign to body
			mr.material = newMat;
			// assign to wheels
			foreach (var w in wheels)
			{
				var wmr = w.transform.GetChild(0).GetComponent<MeshRenderer>();
				var mats = wmr.materials;
				// by convention first material is liverable, second is tyre texture
				for (int i = 0; i < mats.Length; i++)
				{
					if (mats[i].name.Contains("grid"))
					{
						mats[i] = newMat;
					}
				}
				wmr.materials = mats;

			}
			ApplyOriginalTyreMaterial();
			// assign to antennas
			var anchor = bodyObj.transform.GetChild(0);
			for (int i = 0; i < anchor.childCount; i++)
			{
				if (anchor.GetChild(i).TryGetComponent<MeshRenderer>(out var amr))
				{
					var mats = amr.materials;
					for (int j = 0; j < mats.Length; j++)
					{
						if (mats[j].name.Contains("grid"))
						{
							mats[j] = newMat;
						}
					}
					amr.materials = mats;
				}
			}

			// assign to flag
			if (antennaFlag != null)
				antennaFlag.material = newMat;

			if (SplitScreenRace.I) SplitScreenRace.I.AddProgress(this);
			else RaceManager.I.hud.AddToProgressBar(this);
			sampleText.textMesh.color = F.ReadColor(sponsor);
		}
		public void ApplyOriginalPartPresentation()
		{
			OriginalVehiclePartSlot engineSlot = originalPartsSetup?.GetSlot(OriginalVehiclePartType.Engine);
			if (engine && engineSlot != null)
			{
				var part = F.I.originalVehiclePartCatalog.GetPart(engineSlot.SelectedPartId);
				if (engineSlot.selectedIndex == 0 && part == null &&
					F.I.originalVehiclePartCatalog.TryGetEffectiveParameter(originalPartsSetup, "Engine", out float revSound) &&
					F.I.originalVehiclePartCatalog.TryGetEffectiveParameter(originalPartsSetup, "Engine Idle", out float idleSound))
					engine.SetStockAudio(Mathf.RoundToInt(revSound), Mathf.RoundToInt(idleSound));
				else
					engine.SetPartAudio(part != null && part.IsUserPart ? part.presentationIndex : engineSlot.selectedIndex);
			}
			OriginalVehiclePartSlot hornSlot = originalPartsSetup?.GetSlot(OriginalVehiclePartType.Horn);
			if (hornSlot != null)
			{
				var part = F.I.originalVehiclePartCatalog.GetPart(hornSlot.SelectedPartId);
				SetHonkerAudio(part != null && part.IsUserPart ? part.presentationIndex : hornSlot.selectedIndex);
			}
			ApplyOriginalTyreMaterial();
		}
		void ApplyOriginalTyreMaterial()
		{
			OriginalVehicleCarSetup setup = originalPartsSetup ?? carConfig?.originalParts ??
				F.I.cars[carNumber].config?.originalParts ?? F.I.cars[carNumber].defaultOriginalParts;
			OriginalVehiclePartSlot slot = setup?.GetSlot(OriginalVehiclePartType.Tyres);
			if (slot == null || slot.selectedIndex <= 0 || wheels == null) return;
			OriginalVehiclePartDefinition part = F.I.originalVehiclePartCatalog.GetPresentationPart(
				F.I.originalVehiclePartCatalog.GetPart(slot.SelectedPartId));
			if (part == null) return;
			int tread = Mathf.RoundToInt(part.GetParameter("Tread", -99999));
			if (tread <= 0) return;
			Material tyreMaterial = Resources.Load<Material>("materials/carModels/Materials/cars_misc_tyre" + tread);
			if (!tyreMaterial) return;
			foreach (Wheel wheel in wheels)
			{
				if (!wheel) continue;
				foreach (MeshRenderer renderer in wheel.GetComponentsInChildren<MeshRenderer>(true))
				{
					Material[] materials = renderer.sharedMaterials;
					bool changed = false;
					for (int i = 0; i < materials.Length; i++)
						if (materials[i] && materials[i].name.IndexOf("tyre", StringComparison.OrdinalIgnoreCase) >= 0 &&
							materials[i] != tyreMaterial)
						{
							materials[i] = tyreMaterial;
							changed = true;
						}
					if (changed) renderer.sharedMaterials = materials;
				}
			}
		}
		private Texture2D ImgPathToTexture2D(string imgPath)
		{
			byte[] pngBytes = System.IO.File.ReadAllBytes(imgPath);
			Texture2D tex = new Texture2D(1024, 1024);
			tex.LoadImage(pngBytes);
			return tex;
		}
		void OnNameChanged()
		{
			base.name = name;
			sampleText.textMesh.text = name;
			if (F.I.gameMode == GameMode.Splitscreen && localPlayerIndex >= 0)
				SplitScreenRace.I?.Bind(this);
			else if (F.I.gameMode != GameMode.Splitscreen && name == F.I.playerData.playerName && Owner)
			{
				RaceManager.I.playerCar = this;

				RaceManager.I.cam.Connect(this);
				RaceManager.I.hud.Connect(this);

				NetworkManager.OnTransportFailure += NetworkManager_OnTransportFailure;
				//newCar.followAI.SetCPU(true); // CPU drives player's car
			}
			sampleText.gameObject.SetActive(!F.I.s_spectator && F.I.gameMode == GameMode.Multiplayer && RaceManager.I.playerCar != this);
		}

		private void NetworkManager_OnTransportFailure()
		{
			RaceManager.I.ExitButton();
		}

		public void PlayBatteryLoadingFXs(bool status)
		{
			if (status)
			{
				batteryLoadingParticleSystemParent.GetComponent<ParticleSystem>().Play();
				batteryLoadingParticleSystemParent.GetChild(0).GetComponent<ParticleSystem>().Play();
				batteryLoadingSnd.Play();
			}
			else
			{
				batteryLoadingSnd.Stop();
				batteryLoadingParticleSystemParent.GetComponent<ParticleSystem>().Stop();
				batteryLoadingParticleSystemParent.GetChild(0).GetComponent<ParticleSystem>().Stop();
			}
		}
		private void Awake()
		{
			if (wheels != null)
				for (int i = 0; i < prefabSuspensionTravel.Length && i < wheels.Length; i++)
					if (wheels[i])
					{
						Suspension suspension = wheels[i].transform.parent.GetComponent<Suspension>();
						if (suspension)
							prefabSuspensionTravel[i] = suspension.suspensionDistance;
					}
			ghost = GetComponent<Ghost>();
			followAI = GetComponent<FollowAI>();
			raceBox = GetComponent<RaceBox>();
			tr = transform;
			rb = GetComponent<Rigidbody>();
			wasKinematicBeforePhysicsSetup = rb.isKinematic;
			// Keep the car stationary until its original physics config has loaded.
			rb.isKinematic = true;
			rb.collisionDetectionMode = CollisionDetectionMode.Discrete;
			//for (int i = 0; i < roadColParent.childCount; i++)
			//	roadColParent.GetChild(i).GetComponent<CapsuleCollider>().hasModifiableContacts = true;

			F.I.s_cars.Add(this);
			EnvironmentBakedLighting.BindVehicle(tr);
			rearLightsLighter = new Material(Resources.Load<Material>($"materials/rearlights/lighter/grid1l"));
			rearLightsDarker = new Material(Resources.Load<Material>($"materials/rearlights/darker/grid1d"));
			
		}

		// Vehicle probes illuminate the painted lamp texture through the normal lit
		// pass. Emissive Standard materials bypass them and stay equally bright in
		// dark rooms and under lamps, so keep per-car lit copies instead of mutating
		// the shared material assets.
		Material CreateLitLampMaterial(Material source, Color tint)
		{
			Material material = new Material(source);
			material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
			if (material.HasProperty("_EmissionColor")) material.SetColor("_EmissionColor", tint);
			if (material.HasProperty("_EmissionMap")) material.SetTexture("_EmissionMap",material.mainTexture);
			if (material.HasProperty("_Color")) material.SetColor("_Color", Color.white);
			// Emission-only lenses often carry leftover metallic values from the
			// old shader. Give them a diffuse response and soft highlights.
			if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", .05f);
			if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", .25f);
			lampMaterialInstances.Add(material);
			return material;
		}

		void PrepareFrontLampMaterials()
		{
			if (frontLights == null) return;
			foreach (GameObject lamp in frontLights)
			{
				if (!lamp) continue;
				foreach (MeshRenderer renderer in lamp.GetComponentsInChildren<MeshRenderer>(true))
				{
					Material[] materials = renderer.sharedMaterials;
					bool changed = false;
					for (int i = 0; i < materials.Length; i++)
					{
						Material source = materials[i];
						if (!source || source.shader.name != "Standard" || !source.IsKeywordEnabled("_EMISSION")) continue;
						Color tint = source.HasProperty("_Color") ? source.GetColor("_Color") : Color.white;
						if (!source.mainTexture && source.HasProperty("_EmissionColor"))
						{
							Color emission = source.GetColor("_EmissionColor");
							float peak = Mathf.Max(emission.r, Mathf.Max(emission.g, emission.b));
							if (peak > Mathf.Epsilon)
							{
								Color chroma = new Color(emission.r / peak, emission.g / peak, emission.b / peak, tint.a);
								tint = Color.Lerp(tint, chroma, .5f);
							}
						}
						materials[i] = CreateLitLampMaterial(source, tint);
						changed = true;
					}
					if (changed) renderer.sharedMaterials = materials;
				}
			}
		}

		public override void OnNetworkSpawn()
		{
			base.OnNetworkSpawn();
			Initialize();
		}

		private void Start()
		{
			if (F.I.gameMode != GameMode.Multiplayer)
				Initialize();
		}

		void Initialize()
		{

			SetLights(F.I.EnvironmentLightsOn);
			Color c = F.RandomColor();
			foreach (var s in springRenderers)
				s.material.color = c;


			// Create normal orientation object
			GameObject normTemp = new(tr.name + "'s Normal");
			norm = normTemp.transform;

			if (F.I.s_spectator)
			{
				if (UnityEngine.Random.value > 0.5f)
					RaceManager.I.cam.Connect(this, CameraControl.Mode.Replay);
			}

			StartCoroutine(ApplySetup());
		}

		IEnumerator ApplySetup()
		{
			while (sponsor == Livery.Random)
			{ // sending sponsor info may come from the server after a while
				yield return null;
			}

			OnNameChanged();
			OnSponsorChanged();

			rearLightsLighter.mainTexture = rearLightsDarker.mainTexture = bodyObj.GetComponent<MeshRenderer>().sharedMaterial.mainTexture;
			rearLightsLighter = CreateLitLampMaterial(rearLightsLighter, new Color(.9f,0,0,1));
			rearLightsDarker = CreateLitLampMaterial(rearLightsDarker, new Color(.7f,0,0,1));
			PrepareFrontLampMaterials();

			bool isLocalPlayer = localPlayerIndex >= 0 || (Owner && string.Equals(name,
				F.I.playerData.playerName, StringComparison.Ordinal));
			bool isCpuCar = !isLocalPlayer && name != null && name.Length > 2 &&
				char.IsDigit(name[2]);
			followAI.SetCPU(isCpuCar);

			yield return new WaitForSeconds(.5f); // wait for all the components to load

			if (F.I.gameMode == GameMode.Splitscreen && localPlayerIndex >= 0 && localPlayerIndex < F.I.splitScreenPlayers.Count)
				carConfig = F.I.CreateSplitScreenCarConfig(carNumber, F.I.splitScreenPlayers[localPlayerIndex]);
			else
				carConfig = Championships.Active && isCpuCar ? Championships.OpponentConfig(carNumber) :
					new CarConfig(F.I.cars[carNumber].config);
			carConfig.Apply(this);
			rb.isKinematic = wasKinematicBeforePhysicsSetup;

			//if (F.I.s_raceType == RaceType.TimeTrial)
			//	ghost.SetGhostPermanently();

			if (!Owner)
			{
				//rb.isKinematic = true;
				basicInput.enabled = false;
				if (Online.I.raceAlreadyStarted.Value)
				{// latecomer's request to synch progress
				 //Debug.Log("RequestRaceboxValuesRpc");
					RequestRaceboxValuesRpc(RpcTarget.Owner);
				}
			}
			else if (F.I.gameMode == GameMode.Multiplayer)
			{
				ServerC.I.ReadySet(PlayerState.InRace);
				ServerC.I.UpdatePlayerData();
			}
			ResultsView.Add(this);
		}


		[Rpc(SendTo.SpecifiedInParams)]
		public void SetCurLapRpc(int curLap, RpcParams ps)
		{
			raceBox.curLap = curLap;
		}
		void Update()
		{

			// Shift single frame pressing logic
			if (stopUpshift)
			{
				upshiftPressed = false;
				stopUpshift = false;
			}

			if (stopDownShift)
			{
				downshiftPressed = false;
				stopDownShift = false;
			}

			if (upshiftPressed)
			{
				stopUpshift = true;
			}

			if (downshiftPressed)
			{
				stopDownShift = true;
			}

			if (wheels[2].curSurfaceType != roadSurfaceType)
			{
				roadSurfaceType = wheels[2].curSurfaceType;
				roadNoiseSnd.clip = GroundSurfaceMaster.surfaceTypesStatic[roadSurfaceType].roadNoise;
			}
			roadNoiseSnd.gameObject.SetActive((!F.I.gamePaused && reallyGroundedWheels > 0));
			roadNoiseSnd.volume = Mathf.InverseLerp(0, 80,
				(GroundSurfaceMaster.surfaceTypesStatic[roadSurfaceType].alwaysScrape ? 10 : 1) * velMag);// (1 + 80 * 2 / 3f * Mathf.Log10(volume)); 

			if (brakeInput > 0 && !reversing)
			{
				// brake lights
				foreach (var l in rearLights)
				{
					l.SetActive(true);
					l.GetComponent<MeshRenderer>().sharedMaterial = rearLightsLighter;
					//l.transform.GetChild(0).GetComponent<Light>().range = 10;
				}
			}
			else if (brakeInput == 0)
			{
				// no brake lights
				foreach (var l in rearLights)
				{
					l.SetActive(lightsInput);
					l.GetComponent<MeshRenderer>().sharedMaterial = rearLightsDarker;
					//l.transform.GetChild(0).GetComponent<Light>().range = 2;
				}
			}

			// Norm orientation visualizing
			// Debug.DrawRay(norm.position, norm.forward, Color.blue);
			// Debug.DrawRay(norm.position, norm.up, Color.green);
			// Debug.DrawRay(norm.position, norm.right, Color.red);
		}
		bool remoteTrackResetPending;
		public void PublishTrackResetTeleport()
		{
			if (!F.I || F.I.gameMode != GameMode.Multiplayer || !IsSpawned || !IsOwner) return;
			// Send a discontinuity through Smooth Sync rather than interpolating
			// through the road/walls between the previous pose and the reset pose.
			var sync = GetComponent<Smooth.SmoothSyncNetcode>();
			if (sync)
			{
				sync.teleportOwnedObjectFromOwner();
				sync.forceStateSendNextFixedUpdate();
			}
			TrackResetTeleportRpc(rb.position, rb.rotation);
		}
		[Rpc(SendTo.Everyone)]
		void TrackResetTeleportRpc(Vector3 position, Quaternion rotation)
		{
			if (IsOwner || !OriginalVehiclePhysics.IsFinite(position) || !OriginalVehiclePhysics.IsFinite(rotation)) return;
			// The reset RPC is itself an authoritative discontinuity. Discard the
			// pre-reset interpolation history before applying its pose immediately.
			var sync = GetComponent<Smooth.SmoothSyncNetcode>();
			if (sync) { sync.clearBuffer(); sync.stopEasing(); }
			GetComponent<NetworkVehicleSyncGuard>()?.ResetReceived();
			ActiveRailbar?.Release(this);
			tr.SetPositionAndRotation(position, rotation.normalized);
			rb.position = position;
			rb.rotation = rotation.normalized;
			remoteTrackResetPending = true;
			if (!rb.isKinematic && originalVehiclePhysics != null)
			{
				originalVehiclePhysics.ResetToNeutral();
				originalVehiclePhysics.ResetSourceProbeHistory();
			}
			foreach (Wheel wheel in wheels)
				if (wheel) wheel.GetComponent<TireMarkCreate>()?.EndMark();
		}
		bool PrepareRemoteTrackReset()
		{
			if (!remoteTrackResetPending) return true;
			if (rb.isKinematic || originalVehiclePhysics == null) return false;
			// Re-seed after the teleport without waiting on a second network message.
			remoteTrackResetPending = false;
			ActiveRailbar?.Release(this);
			originalVehiclePhysics.ResetToNeutral();
			originalVehiclePhysics.ResetSourceProbeHistory();
			antenna?.Reset();
			return true;
		}
		public void FixedUpdate()
		{
			if (!PrepareRemoteTrackReset()) return;
			if (originalVehiclePhysics != null && !originalVehiclePhysics.ValidateMotion()) return;
			// Source contacts do not produce OnCollisionExit. Expire impacts unless
			// another impact or OnCollisionStay refreshes their timestamp.
			if (crashing && Time.time - lastCrashingTime > 0.1f)
				crashing = false;

			GetGroundedWheels();

			prevVel = localVelocity;
			Vector3 velocity = ActiveRailbar ? RailbarVelocity : rb.linearVelocity;
			localVelocity = tr.InverseTransformDirection(velocity - wheelContactsVelocity);
			acceleration = localVelocity - prevVel;

			localAngularVel = tr.InverseTransformDirection(WorldAngularVelocity);

			velMag = velocity.magnitude;

			sqrVelMag = velocity.sqrMagnitude;
			forwardDir = tr.forward;
			rightDir = tr.right;
			upDir = tr.up;
			forwardDot = Vector3.Dot(forwardDir, RaceManager.worldUpDir);
			rightDot = Vector3.Dot(rightDir, RaceManager.worldUpDir);
			upDot = Vector3.Dot(upDir, RaceManager.worldUpDir);
			worldCOM = rb.worldCenterOfMass;
			Vector3 surfaceNormal = reallyGroundedWheels == 0 ? upDir : wheelNormalAverage;
			if (!OriginalVehiclePhysics.IsFinite(surfaceNormal) || surfaceNormal.sqrMagnitude < .000001f)
				surfaceNormal = upDir;
			norm.transform.SetPositionAndRotation(tr.position, Quaternion.LookRotation(surfaceNormal, forwardDir));
			if (originalVehiclePhysics != null && !ActiveRailbar)
			{
				using (OriginalPhysicsStepMarker.Auto())
					originalVehiclePhysics.Step();
				if (!originalVehiclePhysics.ValidateMotion()) return;
			}
			if (F.I.gameMode == GameMode.Multiplayer && IsSpawned && IsOwner)
			{
				bool active = BoostPresentationActive;
				if (networkTurboActive.Value != active) networkTurboActive.Value = active;
				SynchronizeWheelPresentation();
				SynchronizeAeroScore();
				SynchronizeHudProgress();
			}
		}
		void LateUpdate()
		{
			if (!UsesRemoteWheelPresentation || originalVehiclePhysics == null) return;
			Vector4 pose = networkWheelPresentation.Value.bodyPose;
			if (pose.w > 0)
				originalVehiclePhysics.ApplyBodyPresentation(new Vector3(pose.x, pose.y, pose.z),
					1 - Mathf.Exp(-20f * Time.deltaTime));
		}
		public void SetHonkerInput(int f)
		{
			honkInput = f;
			if (honkInput == 1)
			{
				if (!honkerAudio.isPlaying)
					honkerAudio.Play();
			}
			else
				honkerAudio.Stop();
		}
		/// <summary>
		/// Zero disables the horn; installed horns use hornloop01 through hornloop06.
		/// </summary>
		public void SetHonkerAudio(int type)
		{
			if (!honkerAudio) return;
			AudioClip clip = type <= 0 ? null : Resources.Load<AudioClip>("sfx/hornloop" + Mathf.Clamp(type, 1, 6).ToString("D2"));
			if (honkerAudio.clip == clip) return;
			bool resume = honkerAudio.isPlaying;
			honkerAudio.Stop();
			honkerAudio.clip = clip;
			if (resume && clip) honkerAudio.Play();
		}
		// Set accel input
		public void SetAccel(float f)
		{
			f = Mathf.Clamp(f, -1, 1);

			if (Owner)
				accelInput = f;
		}

		// Set brake input
		public void SetBrake(float f)
		{
			requestedBrakeInput = Mathf.Clamp01(f);
		}
		public void SetSteer(float f)
		{
			steerInput = Mathf.Clamp(f, -1, 1);
		}
		// Set ebrake input
		public void SetEbrake(float f)
		{
			requestedEbrakeInput = Mathf.Clamp01(f);
		}
		public void SetBoost(bool b)
		{
			SetBoost(b ? 1 : 0);
		}
		public void SetBoost(int b)
		{
			boostButton = Mathf.Clamp(b, 0, 1);
		}
		public void SetSGPShift(int b)
		{
			SGPshiftbutton = b;
			originalVehiclePhysics?.SetStuntButton(b);
		}
		public void Switchlights() => SetLights(!lightsInput);

		void SetLights(bool enabledLights)
		{
			lightsInput = enabledLights;
			foreach (var l in frontLights)
				l.SetActive(lightsInput);
			foreach (var l in rearLights)
				l.SetActive(lightsInput);
		}
		// turned off
		public void SetPitch(float f)
		{
			pitchInput = 0;// = Mathf.Clamp(f, -1, 1);
		}

		// Set yaw rotate input
		public void SetYaw(float f)
		{
			yawInput = Mathf.Clamp(f, -1, 1);
		}

		public void SetStuntInputs(bool separate, float pitch, float yaw, float roll)
		{
			stuntInputsSeparate = separate;
			stuntPitchInput = separate ? Mathf.Clamp(pitch, -1, 1) : 0;
			stuntYawInput = separate ? Mathf.Clamp(yaw, -1, 1) : 0;
			stuntRollInput = separate ? Mathf.Clamp(roll, -1, 1) : 0;
		}

		// Set roll rotate input
		public void SetRoll(float f)
		{
			rollInput = Mathf.Clamp(f, -1, 1);
		}

		// Do upshift input
		public void PressUpshift()
		{
			upshiftPressed = true;
		}

		// Do downshift input
		public void PressDownshift()
		{
			downshiftPressed = true;
		}

		// Set held upshift input
		public void SetUpshift(float f)
		{
			upshiftHold = f;
		}

		// Set held downshift input
		public void SetDownshift(float f)
		{
			downshiftHold = f;
		}

		// Get the number of grounded wheels and the normals and velocities of surfaces they're sitting on
		void GetGroundedWheels()
		{
			groundedWheels = 0;
			reallyGroundedWheels = 0;
			wheelContactsVelocity = Vector3.zero;

			for (int i = 0; i < wheels.Length; i++)
			{
				if (wheels[i].grounded)
				{
					wheelContactsVelocity = (i == 0) ? wheels[i].contactVelocity : (wheelContactsVelocity + wheels[i].contactVelocity) * 0.5f;
					wheelNormalAverage = (i == 0) ? wheels[i].contactPoint.normal : (wheelNormalAverage + wheels[i].contactPoint.normal).normalized;
					groundedWheels++;
				}
				if (wheels[i].groundedReally)
				{
					reallyGroundedWheels++;
				}
			}

			if (originalVehiclePhysics != null)
			{
				// Source contact grace counters define the original grounded class;
				// wheel visuals can update a fixed step before or after this method.
				groundedWheels = originalVehiclePhysics.GroundedWheelCount;
				reallyGroundedWheels = originalVehiclePhysics.ReallyGroundedWheelCount;
				wheelContactsVelocity = Vector3.zero;
			}
		}

		public void PlaySparks(Collision c)
		{
			sparks.transform.position = c.GetContact(0).point;
			sparks.transform.rotation = Quaternion.LookRotation(c.relativeVelocity.normalized, c.GetContact(0).normal);
			sparks.Play();
		}
		public void StopSparks()
		{
			sparks.Stop();
		}
		float nextCrashSoundTime;
		float nextVehicleCrashSoundTime;
		public void PlayCrashSound(float impactSpeed, float minimumSpeed = 1f, bool vehicleCollision = false)
		{
			if (impactSpeed < minimumSpeed || Time.time < nextCrashSoundTime ||
				(vehicleCollision && Time.time < nextVehicleCrashSoundTime) ||
				CountDownSeq.Countdown > 0 || !crashSnd || !crashSnd.isActiveAndEnabled ||
				crashClips == null || crashClips.Length == 0) return;
			AudioClip clip = crashClips[UnityEngine.Random.Range(0, crashClips.Length)];
			if (!clip) return;
			nextCrashSoundTime = Time.time + 0.15f;
			if (vehicleCollision) nextVehicleCrashSoundTime = Time.time + 0.5f;
			crashSnd.PlayOneShot(clip, Mathf.Lerp(0.35f, 1f, Mathf.Clamp01(impactSpeed / 10f)));
			crashing = true;
			lastCrashingTime = Time.time;
		}
		// Unity callbacks and the original contact solver share sound playback.
		void OnCollisionEnter(Collision col)
		{
			originalVehiclePhysics?.ResolveBodyContact(col, true);
			raceBox.evoModule.Reset();

			float impactSpeed = 0;
			for (int i = 0; i < col.contactCount; i++)
			{
				ContactPoint contact = col.GetContact(i);
				if (contact.thisCollider.gameObject.layer == RaceManager.ignoreWheelCastLayer) continue;
				impactSpeed = Mathf.Max(impactSpeed, Mathf.Abs(Vector3.Dot(contact.normal, col.relativeVelocity)));
			}
			bool vehicleCollision = col.rigidbody && col.rigidbody.GetComponent<VehicleParent>();
			PlayCrashSound(impactSpeed, vehicleCollision: vehicleCollision);
		}
		// Continuous collision checking
		void OnCollisionStay(Collision col)
		{
			originalVehiclePhysics?.ResolveBodyContact(col, false);
			bool nowCrashing = false;
			if (col.contacts.Length > 0)
			{
				foreach (ContactPoint curCol in col.contacts)
				{
					if (!curCol.thisCollider.CompareTag("Underside")
						&& curCol.thisCollider.gameObject.layer != RaceManager.ignoreWheelCastLayer)
					{
						nowCrashing = true;

						if (!scrapeSnd.isPlaying)
							scrapeSnd.Play();
						//play sparks
						sparks.transform.position = curCol.point;
						sparks.transform.rotation = Quaternion.LookRotation(col.relativeVelocity.normalized, curCol.normal);
						if (!sparks.isPlaying)
							sparks.Play();
					}
				}
			}
			crashing = nowCrashing;
			if (crashing)
				lastCrashingTime = Time.time;
			if (!(colliding || crashing))
				scrapeSnd.Stop();
		}
		//IEnumerator Bla()
		//{
		//	yield return new WaitForSeconds(0.1f);
		//}
		void OnCollisionExit(Collision col)
		{
			//colCo = StartCoroutine(Bla());
			crashing = false;
			scrapeSnd.Stop();
		}
		public override void OnDestroy()
		{
			foreach (Material material in lampMaterialInstances)
				if (material) Destroy(material);
			lampMaterialInstances.Clear();
			ActiveRailbar?.Release(this);
			F.I.s_cars.Remove(this);
			if (SplitScreenRace.I) SplitScreenRace.I.RemoveProgress(this);
			else SGP_HUD.I?.RemoveFromProgressBar(this);
			if (norm)
			{
				Destroy(norm.gameObject);
			}

			if (sparks)
			{
				Destroy(sparks.gameObject);
			}
			base.OnDestroy();
		}

		// Loop through all wheel groups to check for wheel contacts

		internal bool CanRequestResetOnTrack()
		{
			return Owner && followAI && !followAI.selfDriving &&
				(raceBox == null || raceBox.enabled) &&
				(ghost == null || ghost.hittable) &&
				CountDownSeq.Countdown <= 0 && Time.timeScale > 0 && !F.I.gamePaused &&
				!(F.I.gameMode == GameMode.Multiplayer && F.I.chat.texting) &&
				Time.time - resetOnTrackTime > 5;
		}
		// Player-requested resets use the same eligibility rules in every mode.
		// Automatic recovery callers keep using ResetOnTrack directly.
		internal void RequestResetOnTrack()
		{
			if (CanRequestResetOnTrack())
				ResetOnTrack();
		}
		internal void ResetOnTrack()
		{
			if (CountDownSeq.Countdown > 0)
				return;
			StartCoroutine(followAI.ResetOnTrack());
		}
		public void RefuelSourceEnergy(float stepSeconds = -1f)
		{
			if (!batteryLoadingSnd.isPlaying)
			{
				batteryLoadingSnd.clip = F.I.audioClips["elec" + Mathf.RoundToInt(3 * UnityEngine.Random.value)];
				batteryLoadingSnd.Play();
			}
			if (originalVehiclePhysics != null)
				originalVehiclePhysics.TransferSourceTunnelEnergy(originalVehiclePhysics.SourceRefuelRate *
					(stepSeconds >= 0 ? stepSeconds : Time.fixedDeltaTime));
		}

		public void AddSourceStuntEnergyAward()
		{
			originalVehiclePhysics?.AddSourceStuntEnergyAward();
		}
		public void ApplySourceRespawnEnergyCost()
		{
			originalVehiclePhysics?.ApplySourceRespawnEnergyCost();
		}
		[Rpc(SendTo.Server)]
		public void ReportKnockoutLapRpc(int completedLaps, long raceStartTicks, RpcParams rpc = default)
		{
			if (rpc.Receive.SenderClientId != OwnerClientId ||
				F.I.gameMode != GameMode.Multiplayer || F.I.actionHappening != ActionHappening.InRace ||
				raceStartTicks != F.I.raceStartDate.Ticks || DateTime.UtcNow < F.I.raceStartDate ||
				!RaceManager.I || RaceManager.I.RestartInProgress)
				return;
			RaceManager.I.RegisterKnockoutLap(this, completedLaps);
		}
		public void KnockoutMe()
		{
			if (F.I.gameMode == GameMode.Multiplayer)
			{
				if (F.I.s_raceType == RaceType.Knockout && !IsServer) return;
				KnockoutMeRpc(F.I.raceStartDate.Ticks);
			}
			else
				KnockoutMeInternal();
		}
		void KnockoutMeInternal()
		{
			if (F.I.s_raceType == RaceType.Survival) raceBox.MarkSurvivalEliminated();
			SetAccel(0);
			SetBrake(0);
			SetSteer(0);
			raceBox.enabled = false;
		}
		[Rpc(SendTo.Everyone)]
		void KnockoutMeRpc(long raceStartTicks, RpcParams rpc = default)
		{
			if (raceStartTicks != F.I.raceStartDate.Ticks ||
				(RaceManager.I && RaceManager.I.RestartInProgress)) return;
			if (F.I.s_raceType == RaceType.Knockout &&
				rpc.Receive.SenderClientId != Unity.Netcode.NetworkManager.ServerClientId) return;
			KnockoutMeInternal();
			SGP_HUD.ShowRaceMessage(new(tr.name + " " + F.I.LocStr("ELIMINATED!"), BottomInfoType.ELIMINATED));
		}

	}
}
