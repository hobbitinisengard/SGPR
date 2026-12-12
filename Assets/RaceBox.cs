using RVP;
using System;
using UnityEngine;
using static PtsAnim;
using System.Collections.Generic;
using System.Collections;
public class StuntRotInfo
{
	public int axis;
	public int rotation;
	public override string ToString()
	{
		return (axis > 1 ? 'Z' : (axis == 0 ? 'X' : 'Y')) + rotation.ToString();
	}
}
public class StuntsData : IEnumerable<Stunt>
{
	public enum ExtraName
	{
		Trikstart, Wheelie, Handstand, Looper, Grind, Slide, Powerslide,
		SidewinderLeft,SidewinderRight,
		Railgrind, SideRailgrind
	}
	public bool availableForFrontend;
	public Flip[] flipData; // Meteor X1 | Backflip 360
	public Drift driftData; // Slide x1 123 & Powerslide x1 456
	public Stunt[] extraData;
	public StuntsData(Flip[] flipData)
	{
		// deep copy
		this.flipData = new Flip[flipData.Length];
		for (int i = 0; i < flipData.Length; ++i)
		{
			this.flipData[i] = new Flip(flipData[i]);
		}
		driftData = new Drift("SLIDE", 0);
		extraData = new Stunt[] // = ExtraName.Length
		{
			new Stunt("TRICKSTART", 550),
			new Stunt("WHEELIE", 350),
			new Stunt("HANDSTAND", 350),
			new Stunt("SUPER LOOPER", 1750),
			new Stunt("GRIND", 2000),
			new Stunt("SLIDE", 350),
			new Stunt("POWERSLIDE", 600),
			new Stunt("SIDEWINDER LEFT", 550),
			new Stunt("SIDEWINDER RIGHT", 550),
			new Stunt("RAILGRIND", 1750),
			new Stunt("SIDE RAILGRIND", 3500),
		};
	}

	IEnumerator<Stunt> IEnumerable<Stunt>.GetEnumerator()
	{
		foreach (var item in flipData)
		{
			yield return item;
		}

		yield return driftData;

		foreach (var item in extraData)
		{
			yield return item;
		}
	}

	IEnumerator IEnumerable.GetEnumerator()
	{
		throw new NotImplementedException();
	}
}

public enum StuntSeqStatus { None, Ongoing, Ended };

public class RaceBox : Sfxable
{
	public VehicleParent vp { get; private set; }
	SGP_HUD Hud => vp && vp.localHud ? vp.localHud : RaceManager.I.hud;
	public SGP_Evo evoModule { get; private set; }
	public float distance { get; private set; }
	private float aero;
	public float Aero
	{
		get { return 10 * aero; }
		set { aero = value / 10f; }
	}
	float lapTimer;
	public TimeSpan? CurLaptime
	{
		get
		{
			if (lapTimer == 0 || curLap == 0)
				return null;
			return TimeSpan.FromSeconds(lapTimer);
		}
	}
	public bool IsGrinding
	{
		get { return vp && vp.HasRailbarTriggerContact && Time.time - grindTime < 0.15f; }
	}
	public float RaceProgressLaps
	{
		get { return SurvivalEliminated ? survivalEliminationProgress : curLap + vp.followAI.LapProgressPercent; }
	}
	public float RaceProgressDist
	{
		get { return RaceProgressLaps * vp.followAI.trackPathCreator.path.length; }
	}
	public TimeSpan bestLapTime { get; private set; }
	/// <summary>
	/// set only after the race
	/// </summary>
	public TimeSpan raceTime { get; private set; }
	public static readonly TimeSpan initialRaceTime = TimeSpan.FromHours(12);

	public int curLap;
	public bool SurvivalEliminated { get; private set; }
	bool survivalVictory;
	float survivalStoppedTime;
	float survivalEliminationProgress;

	public void CompleteSurvivalVictory()
	{
		if (SurvivalEliminated) return;
		survivalVictory = true;
		enabled = false;
		ResultsView.Add(vp);
	}

	public void MarkSurvivalEliminated()
	{
		if (SurvivalEliminated) return;
		survivalEliminationProgress = RaceProgressLaps;
		SurvivalEliminated = true;
	}

	public float w_A_dot;

	public int starLevel;
	public float Drift;
	public float grantedComboTime;
	public int maxAeroStars;
	public float topMeterSpeed = 0;
	float aeroMeterResponsiveness = 1f;
	bool prevGroundedWheels0;
	Vector3 w;
	StuntsData stuntsData;
	public Stunt[] stunts { get; private set; }
	public float lastTimeInAir;
	[SerializeField]
	float stableLandingTimer = -1;
	private float prevVel;
	private float jumpTimer;
	private PtsAnimInfo stuntPai;
	private PtsAnimInfo prevStuntPai;
	private PtsAnimInfo jumpPai;
	public Vector3 elecTunnelCameraPos = -Vector3.one;
	public float carStoppedTime;
	public float handstandTimer;
	public float wheelieTimer;
	float lastLooperTime;
	//public float d_positiveProgress;
	public float d_effectiveTurnAngle;
	private float prevSmoothedDriftAngle;
	private float smoothedDriftAngle;
	public float driftingTime;
	public float driftingTimer;
	public float sidewinderLeftTimer;
	public float sidewinderRightTimer;
	private float grindTimer;
	private float grindTime;

	public PtsAnimInfo JumpPai
	{
		get
		{
			if (jumpPai == null)
			{
				return null;
			}
			else
			{
				var local_pai = jumpPai;
				jumpPai = null;
				return local_pai;
			}
		}
		private set
		{
			jumpPai = value;
		}
	}
	
	protected override void Awake()
	{
		base.Awake();
		vp = GetComponent<VehicleParent>();
		evoModule = GetComponent<SGP_Evo>();

		//rots = new Stack<StuntRotInfo>(32);
		var globalcontrol = GameObject.Find("Canvas");
		var stuntTable = globalcontrol.transform.GetComponent<StuntManager>().allPossibleFlips;
		stuntsData = new StuntsData(stuntTable);
	}
	private void OnEnable()
	{
		SurvivalEliminated = false;
		survivalVictory = false;
		survivalStoppedTime = 0;
		lapTimer = 3600 * 24; // 24 hours
		bestLapTime = TimeSpan.FromHours(12);
		raceTime = initialRaceTime;
		starLevel = 0;
		stuntPai = new PtsAnimInfo(0, PtsAnimType.Evo, -1);
	}
	void FixedUpdate()
	{
		if (CheckSurvivalElimination()) return;
		if (F.I.s_laps > 0 || F.I.gameMode == GameMode.Skate)
		{
			if (!F.I.gamePaused && curLap > 0)
				lapTimer += Time.fixedDeltaTime;
			if (vp.reallyGroundedWheels == 0)
				lastTimeInAir = Time.time;

			JumpDetector(Time.fixedDeltaTime);
			StuntDetector();
			DriftDetector(Time.fixedDeltaTime);
			RailgrindDetector();
			if (F.I.s_raceType != RaceType.Drift)
				FlipDetector(Time.fixedDeltaTime);

			if (stableLandingTimer > 0 && vp.reallyGroundedWheels == 4 && vp.followAI.overRoad)
				stableLandingTimer -= Time.deltaTime;
		}
	}
	bool CheckSurvivalElimination()
	{
		if (F.I.s_raceType != RaceType.Survival || F.I.s_inEditor || F.I.gamePaused ||
			F.I.s_laps <= 0 || CountDownSeq.Countdown > 0 || !vp.Owner ||
			vp.originalVehiclePhysics == null || vp.SourceEnergy > 0 || vp.rb.linearVelocity.sqrMagnitude > 1f)
		{
			survivalStoppedTime = 0;
			return false;
		}
		// Allow resting contact velocity and brief stops without immediate elimination.
		survivalStoppedTime += Time.fixedDeltaTime;
		if (survivalStoppedTime < 1f) return false;
		vp.KnockoutMe();
		// Multiplayer's knockout RPC already broadcasts the elimination message.
		if (F.I.gameMode != GameMode.Multiplayer)
			SGP_HUD.ShowRaceMessage(new(vp.name + " " + F.I.LocStr("ELIMINATED!"), BottomInfoType.ELIMINATED));
		return true;
	}

	public bool GetStuntSeq(ref StuntsData outStuntsData)
	{
		if (stuntsData.availableForFrontend)
		{
			stuntsData.availableForFrontend = false;
			outStuntsData = stuntsData;
			return true;
		}
		else
			return false;
	}

	IEnumerator AddExtraStuntCo(StuntsData.ExtraName name)
	{
		stableLandingTimer = .2f;

		while (stableLandingTimer > 0)
			yield return null;

		if (stableLandingTimer == -1)
			yield break;
		AwardExtraStunt(name);
	}
	void AwardExtraStunt(StuntsData.ExtraName name)
	{
		var stunt = stuntsData.extraData[(int)name];
		stunt.updateOverlay = true;
		stunt.doneTimes++;
		stuntsData.availableForFrontend = true;

		stuntPai.level++;
		stuntPai.score += (int)((starLevel + 1) * 1.5f * stunt.score);
		stableLandingTimer = -1;
		AcceptExtraStunt();
		if (name == StuntsData.ExtraName.Railgrind || name == StuntsData.ExtraName.SideRailgrind)
		{
			grantedComboTime = 5 + 0.5f * starLevel;
			AddAeroStar();
			maxAeroStars = Mathf.Max(maxAeroStars, starLevel);
		}
		//stunt.doneTimes = 0;
	}
	public void AddLooper()
	{
		StartCoroutine(AddExtraStuntCo(StuntsData.ExtraName.Looper));
	}
	void ProgressDrift(float addProgress, bool addCombo = false)
	{
		var drift = stuntsData.driftData;
		string overlayName;
		if (driftingTimer <= 2)
			overlayName = F.I.LocStr("SLIDE");
		else if (driftingTimer <= 4)
			overlayName = F.I.LocStr("GOOD");
		else if (driftingTimer <= 6)
			overlayName = F.I.LocStr("GREAT");
		else if (driftingTimer <= 8)
			overlayName = F.I.LocStr("POWERSLIDE");
		else
			overlayName = F.I.LocStr("MASTER DRIFT!");

		drift.frontendName = overlayName;

		if (addProgress > 0 || addCombo)
		{
			drift.updateOverlay = true;
			stuntsData.availableForFrontend = true;
		}

		if (!addCombo)
		{
			drift.positiveProgress += addProgress;
			//Debug.Log(drift.positiveProgress + " " + drift.doneTimes);
		}
		else
		{
			drift.doneTimes++;
		}
	}
	void ResetDrift()
	{
		driftingTimer = 0;
		driftingTime = 0;
		var drift = stuntsData.driftData;
		if (starLevel > 0)
		{
			stuntPai.level = 0;
			stuntPai.score = (int)(drift.positiveProgress);
			grantedComboTime = -1;
			AcceptStunt();
		}

		drift.positiveProgress = 0;
		drift.doneTimes = 0;
		drift.updateOverlay = false;

		driftingTime = 0;
		starLevel = 0;
	}

	void DriftDetector(float deltaTime)
	{
		// slide detector
		if (vp.localVelocity.z > 5f)
		{
			Vector3 locVel = vp.localVelocity;
			locVel.y = 0;
			d_effectiveTurnAngle = Vector3.SignedAngle(Vector3.forward, locVel, Vector3.up);
		}
		else
		{
			d_effectiveTurnAngle = 0;
		}
		prevSmoothedDriftAngle = smoothedDriftAngle;
		smoothedDriftAngle = Mathf.Lerp(smoothedDriftAngle, d_effectiveTurnAngle, 10 * deltaTime);


		if (F.I.s_raceType == RaceType.Drift)
		{
			if (vp.crashing)
			{
				//Debug.LogError("crashed");
				ResetDrift();
			}
			
			float addDriftPoints = 0;
			if (vp.followAI.overRoad && vp.reallyGroundedWheels >= 3 && Mathf.Abs(smoothedDriftAngle) > 5 && vp.velMag > 30)
			{ // drifting
				float comboMult = (int)(9 / 8f * Mathf.Clamp(driftingTimer, 0, 8));
				addDriftPoints = deltaTime * vp.velMag * Mathf.InverseLerp(0, 60, Mathf.Abs(smoothedDriftAngle));
				grantedComboTime = 3;
				driftingTimer += deltaTime;
				ProgressDrift((1 + comboMult) * addDriftPoints);
			}
			else
				if (driftingTimer > 0)
				driftingTimer -= deltaTime;

			if (vp.velMag < 5)
				ResetDrift();

			topMeterSpeed = Mathf.Lerp(topMeterSpeed,
				(vp.reallyGroundedWheels >= 3) ? addDriftPoints : 0,
				deltaTime * aeroMeterResponsiveness);
			Drift += topMeterSpeed;

			if (vp.followAI.overRoad && prevSmoothedDriftAngle * smoothedDriftAngle <= 0 && vp.reallyGroundedWheels == 4 && driftingTimer > 1)
			{ // switching directions
				grantedComboTime = 3;
				AddAeroStar();
				ProgressDrift(0, true);
				vp.AddSourceStuntEnergyAward();
				driftingTimer = 0;
			}
			if (grantedComboTime > 0 && vp.reallyGroundedWheels > 0)
				grantedComboTime = Mathf.Clamp(grantedComboTime - deltaTime, 0, 3);

			if (grantedComboTime == 0)
			{ // no drifting for long

				var drift = stuntsData.driftData;
				if (drift.doneTimes > 0)
				{
					stuntPai.level = (int)Mathf.Clamp((drift.doneTimes - 1) / 2f, 0, 4);
					stuntPai.score = (int)(drift.positiveProgress * drift.doneTimes);
					grantedComboTime = -1;
					AcceptStunt();
				}

				drift.positiveProgress = 0;
				drift.doneTimes = 0;
				drift.updateOverlay = false;

				driftingTimer = 0;
				starLevel = 0;
			}
		}
		else
		{
			if(F.I.s_raceType == RaceType.Stunt)
				return;
				
			if (vp.followAI.overRoad && Mathf.Abs(smoothedDriftAngle) > 5 && vp.velMag > 30 && !vp.colliding)
			{
				driftingTime = Time.time;
				driftingTimer += deltaTime;
			}
			if (driftingTimer > 0 && Time.time - driftingTime > .3f)
			{
				if (driftingTimer > 3)
				{
					StartCoroutine(AddExtraStuntCo(StuntsData.ExtraName.Powerslide));
					Drift += stuntsData.extraData[(int)StuntsData.ExtraName.Powerslide].score;
				}
				else if (driftingTimer > 2)
				{
					StartCoroutine(AddExtraStuntCo(StuntsData.ExtraName.Slide));
					Drift += stuntsData.extraData[(int)StuntsData.ExtraName.Slide].score;
				}
				driftingTime = 0;
				driftingTimer = 0;
			}
		}
		if (starLevel > maxAeroStars)
			maxAeroStars = starLevel;
	}
	void RailgrindDetector()
	{
		if (!vp.HasRailbarTriggerContact || vp.RailbarVelocity.magnitude <= 30)
		{
			grindTimer = 0;
			return;
		}
		float dot = Vector3.Dot(vp.forwardDir, vp.RailbarVelocity.normalized);
		grindTimer += Time.fixedDeltaTime;
		grindTime = Time.time;
		if (grindTimer > 0.15f)
		{
			if (dot > 0.86f)
				StartCoroutine(AddExtraStuntCo(StuntsData.ExtraName.Railgrind));
			if (Mathf.Abs(dot) < .34f)
				StartCoroutine(AddExtraStuntCo(StuntsData.ExtraName.SideRailgrind));
			grindTimer = -99;
		}
	}
	void StuntDetector()
	{
		// trickstart/wheelie/stoppie detection
		if (vp.velMag < .5f)
			carStoppedTime = Time.time;

		if (vp.reallyGroundedWheels == 2)
		{
			if (vp.wheels[0].groundedReally)
				if (vp.wheels[1].groundedReally)
					handstandTimer += Time.fixedDeltaTime;
				else if (vp.wheels[2].groundedReally)
					sidewinderLeftTimer += Time.fixedDeltaTime;

			if (vp.wheels[2].groundedReally)
				if (vp.wheels[3].groundedReally)
					wheelieTimer += Time.fixedDeltaTime;
				else if (vp.wheels[1].groundedReally)
					sidewinderRightTimer += Time.fixedDeltaTime;

			if (wheelieTimer > .6f)
			{
				StartCoroutine(AddExtraStuntCo(StuntsData.ExtraName.Wheelie));
				wheelieTimer = -99;
			}
			else if (handstandTimer > 1)
			{
				StartCoroutine(AddExtraStuntCo(StuntsData.ExtraName.Handstand));
				handstandTimer = -99;
			}
			else if (sidewinderLeftTimer > 1)
			{
				StartCoroutine(AddExtraStuntCo(StuntsData.ExtraName.SidewinderLeft));
				sidewinderLeftTimer = -99;
			}
			else if (sidewinderRightTimer > 1)
			{
				StartCoroutine(AddExtraStuntCo(StuntsData.ExtraName.SidewinderRight));
				sidewinderRightTimer = -99;
			}
		}
		else
		{
			wheelieTimer = 0;
			handstandTimer = 0;
			sidewinderRightTimer = 0;
			sidewinderLeftTimer = 0;
		}
	}
	public void DoTrickstart()
	{
		StartCoroutine(AddExtraStuntCo(StuntsData.ExtraName.Trikstart));
	}
	public void DoOriginalTrickstart()
	{
		// Retail awards trickstart at the successful launch tick. It does not wait
		// for the car to reach the remake's generic extra-stunt speed threshold.
		stableLandingTimer = -1;
		AwardExtraStunt(StuntsData.ExtraName.Trikstart);
	}
	void FlipDetector(float deltaTime)
	{
		// A car resting on its roof has no grounded wheels, but is not in flight.
		bool touchingTrack = vp.originalVehiclePhysics != null
			? vp.originalVehiclePhysics.HasTrackContact : vp.colliding;
		if (vp.reallyGroundedWheels == 0 && !touchingTrack)
		{
			if (!prevGroundedWheels0)
			{
				stableLandingTimer = 2;
				w = vp.rb.linearVelocity;
				//w.y = 0; 
				w = w.normalized;

				prevGroundedWheels0 = true;
				foreach (Flip stunt in stuntsData.flipData)
				{
					stunt.positiveProgress = 0;
					stunt.negativeProgress = 0;
					stunt.isReverse = false;
					stunt.w = w;
				}
			}

			prevGroundedWheels0 = true;

			if (stableLandingTimer == 2)
			{
				Vector3 angularVelocity = vp.WorldAngularVelocity;
				Vector3 normA = angularVelocity.normalized;
				Vector3 lA = vp.transform.InverseTransformDirection(angularVelocity);
				Vector3 normlA = lA.normalized;
				//Debug.DrawRay(vp.transform.position, lA, Color.red, 10);
				Vector3 foundMoves = Vector3.zero;
				int i = 0;
				foreach (Flip stunt in stuntsData.flipData)
				{
					//w_A_dot = Mathf.Abs(Vector3.Dot(w, normA));
					bool w_A_test = stunt.req_w_and_Angular_relation == VectorRelationship.None ||
						Flip.GetRelationship(w, normA) == stunt.req_w_and_Angular_relation;
					if (!w_A_test)
					{
						//if (i == 1)
						//	Debug.Log("w_A_test");
						continue;

					}
					bool gY_A_test = stunt.req_globalY_and_Angular_relation == VectorRelationship.None ||
						Flip.GetRelationship(Vector3.up, normA) == stunt.req_globalY_and_Angular_relation;
					if (!gY_A_test)
					{
						//if(i==1)
						//	Debug.Log("gY_A_test");
						continue;

					}
					var relationship = Flip.GetRelationship(normlA, stunt.rotationAxis);
					bool lA_car_test = relationship == VectorRelationship.None || relationship == VectorRelationship.Parallel;
					if (!lA_car_test)
					{
						//if (i == 1)
						//	Debug.Log("lA_car_test");
						continue;
					}
					bool Y_ok = stunt.StuntingCarAlignmentConditionFulfilled(vp);
					if (!Y_ok)
					{
						//if (i == 1)
						//	Debug.Log("Y_ok");
						continue;
					}

					i++;
					if (foundMoves.x == 0 && stunt.rotationAxis.x != 0 && lA.x != 0)
					{
						//Debug2Mono.DrawText(vp.transform.position, lA.x.ToString(),5,Color.blue);
						//Debug.DrawRay(vp.transform.position, normA, Color.red, 5);
						//Debug.Log(lA.x);
						stunt.AddProgress(lA.x * deltaTime, vp);
						foundMoves.x = 1;

						//stunt.PrintProgress();
					}
					if (foundMoves.y == 0 && stunt.rotationAxis.y != 0 && lA.y != 0)
					{
						stunt.AddProgress(lA.y * deltaTime, vp);
						foundMoves.y = 1;
					}
					if (foundMoves.z == 0 && stunt.rotationAxis.z != 0 && lA.z != 0)
					{
						stunt.AddProgress(lA.z * deltaTime, vp);
						foundMoves.z = 1;
					}

					if (stunt.allowHalfs && stunt.positiveProgress * Mathf.Rad2Deg >= stunt.angleThreshold / 2f
						&& stunt.negativeProgress * Mathf.Rad2Deg >= stunt.angleThreshold / 2f
						&& stunt.CarAlignmentConditionFulfilled(vp))
					{ // done half rotation two-directions
						stuntsData.availableForFrontend = true;
						stunt.ResetProgress();
						stunt.updateOverlay = true;
						stunt.isHalfRotation = true;
						//stunt.WriteHalfOverlayName();
						stuntPai.level++;
						stuntPai.score += (int)((starLevel + 1) * 1.5f * stunt.score * (stunt.isReverse ? 2 : 1) * (!evoModule.stunting ? 2 : 1));
					}
					else if ((stunt.positiveProgress * Mathf.Rad2Deg >= stunt.angleThreshold
						|| stunt.negativeProgress * Mathf.Rad2Deg >= stunt.angleThreshold)
						&& stunt.CarAlignmentConditionFulfilled(vp))
					{ // done full rotation
						stuntsData.availableForFrontend = true;
						if (stunt.positiveProgress * Mathf.Rad2Deg >= stunt.angleThreshold)
							stunt.doneTimes++;
						else
							stunt.negativeDoneTimes++;
							stunt.updateOverlay = true;
						stunt.isNatural = !evoModule.stunting;
						stunt.isHalfRotation = false;
						//stunt.WriteFullOverlayName();
						stunt.ResetProgress();
						stuntPai.level++;
						stuntPai.score += (int)((starLevel + 1) * stunt.score * (stunt.isReverse ? 2 : 1) * (!evoModule.stunting ? 2 : 1));
					}
				}
			}
		}
		else
		{
			if (prevGroundedWheels0) // first frame on road after landing
			{
				foreach (Flip stunt in stuntsData.flipData)
				{
					stunt.positiveProgress = 0;
					stunt.negativeProgress = 0;
					stunt.doneTimes = 0;
					stunt.negativeDoneTimes = 0;
				}
				prevGroundedWheels0 = false;
				stableLandingTimer = .5f;
			}

			//if (stableLandingTimer != -1 && vp.velMag < 0)
			//	DeclineStunt();

			if (stableLandingTimer != -1 && stableLandingTimer <= 0)
				AcceptStunt();

			if (grantedComboTime > 0)
			{
				if (vp.reallyGroundedWheels > 0 && stableLandingTimer == -1)
					grantedComboTime -= deltaTime;
			}
			else
			{// end combo
				starLevel = 0;
			}
		}
	}
	void DeclineStunt()
	{
		//Debug.Log(vp.tr.name + " Decline");
		stableLandingTimer = -1;
		prevStuntPai = null;
		StuntPaiReset();
	}
	void AcceptExtraStunt()
	{
		if (stuntPai.score > 0 && stableLandingTimer == -1)
		{
			aero += stuntPai.score / 10f;
			prevStuntPai = new PtsAnimInfo(stuntPai);
			vp.AddSourceStuntEnergyAward();
		}
		StuntPaiReset();
	}
	void AddAeroStar()
	{
		starLevel = Mathf.Clamp(starLevel + 1, 0, 10);
		if (F.I.playerData.clapping && vp.IsLocalHuman)
			PlaySFX("combo" + ((starLevel + 1) / 2).ToString("D2"));
	}
	void AcceptStunt()
	{
		stableLandingTimer = -1;
		if (stuntPai.score > 0)
		{
			vp.AddSourceStuntEnergyAward();
			if (F.I.s_raceType == RaceType.Drift)
				Drift += stuntPai.score;
			else
			{
				grantedComboTime = 5 + 0.5f * starLevel;
				AddAeroStar();
				aero += stuntPai.score / 10f;
			}
			//Debug.Log(vp.tr.name + " Accept");
			prevStuntPai = new PtsAnimInfo(stuntPai);
			StuntPaiReset();
		}

	}
	void StuntPaiReset()
	{
		stuntPai.score = 0;
		stuntPai.level = -1;
	}
	public void ResetTimers()
	{
		if (F.I.s_laps > 0 || F.I.gameMode == GameMode.Skate)
		{
			driftingTimer = 0;
			grindTime = 0;
			wheelieTimer = 0;
			handstandTimer = 0;
			sidewinderLeftTimer = 0;
			sidewinderRightTimer = 0;
			DeclineStunt();
			evoModule.Reset();
			grantedComboTime = 0;
			starLevel = 0;
			stableLandingTimer = -1;
			jumpTimer = 0;
			if (F.I.s_raceType == RaceType.Drift)
				ResetDrift();
		}
	}
	public StuntSeqStatus StuntSeqEnded(out PtsAnimInfo pai)
	{
		pai = prevStuntPai;
		prevStuntPai = null;

		if (F.I.s_raceType == RaceType.Drift)
		{
			if (pai == null)
			{
				if (grantedComboTime > 0)
					return StuntSeqStatus.Ongoing;
				return StuntSeqStatus.None;
			}
			else
				return StuntSeqStatus.Ended;
		}


		if (pai == null)
		{
			if (stableLandingTimer > -1)
				return StuntSeqStatus.Ongoing;
			return StuntSeqStatus.None;
		}
		else
			return StuntSeqStatus.Ended;
	}

	private void JumpDetector(float deltaTime)
	{
		if (Time.timeScale != 0)
		{
			// aero meter movements
			float maxAeroMeterVelocity = 0.05f;
			float minAeroMeterVelocity = 0;
			topMeterSpeed = Mathf.Lerp(topMeterSpeed,
			(vp.reallyGroundedWheels == 0 && !vp.colliding) ? maxAeroMeterVelocity : minAeroMeterVelocity,
			deltaTime * aeroMeterResponsiveness);
			aero += topMeterSpeed;

			// jump detector
			if (vp.reallyGroundedWheels == 0)
			{
				if (!vp.crashing)
				{
					int groundMask = 1 << F.I.roadLayer;
					if (F.I.gameMode == GameMode.Skate) groundMask |= 1 << F.I.terrainLayer;
					bool traf = Physics.Raycast(vp.tr.position, Vector3.down, out var hit, float.MaxValue,
						groundMask, QueryTriggerInteraction.Ignore);
					if (!traf || Vector3.Distance(vp.tr.position, hit.point) < 4)
						return;
					if (vp.rb.linearVelocity.y > 0 && vp.velMag > 13)
					{
						jumpTimer += Time.deltaTime;
					}
					else if (vp.rb.linearVelocity.y < 0 && prevVel >= 0)
					{ // jump pts
						int level = -1;
						int score = 0;
						if (jumpTimer >= 2f)
						{
							level = 4;
							score = 2000;
						}
						else if (jumpTimer >= 1.5f)
						{
							level = 3;
							score = 1000;
						}
						else if (jumpTimer >= 1)
						{
							level = 2;
							score = 500;
						}
						else if (jumpTimer >= 0.75f)
						{
							level = 1;
							score = 125;
						}
						else if (jumpTimer >= 0.5f)
						{
							level = 0;
							score = 100;
						}

						if (score > 0)
						{
							jumpPai = new PtsAnimInfo(score, PtsAnimType.Jump, level);
							aero += score / 10f;
						}
					}
				}
				prevVel = vp.rb.linearVelocity.y;
			}
			else
			{
				jumpTimer = 0;
			}
		}
	}


	public void NextLap()
	{
		if (F.I.gameMode == GameMode.Skate) return;
		if (F.I.s_laps > 0)
		{
			if (curLap == 0 || vp.followAI.LapProgressPercent > 0.9f)
			{
				vp.followAI.NextLap();

				if (F.I.s_raceType == RaceType.TimeTrial)
				{
					vp.originalVehiclePhysics?.RefillSourceEnergy();
				}

				if (curLap <= F.I.s_laps && enabled)
				{
					curLap++;

					var curlaptime = CurLaptime;

					if (vp.Owner && curlaptime.HasValue)
					{
						if (bestLapTime > curlaptime)
						{
							bestLapTime = curlaptime.Value;
						}
					}

					if (!vp.followAI.IsCPU)
					{
						if (curLap == F.I.s_laps && vp.IsLocalHuman)
						{
							Hud.infoText.AddMessage(
										new(F.I.LocStr("FINAL LAP"), BottomInfoType.FINAL_LAP));
						}
						if(!vp.IsLocalHuman)
						{
							if (starLevel == 10)
							{
								SGP_HUD.ShowRaceMessage(
											new(vp.tr.name + " " + F.I.LocStr("COMPLETES LAP WITH 10 AERO STARS!"), BottomInfoType.HIGHEST_AEROMILES_COMBO));
							}
						}
						

						if (Hud.RECDisplay.activeSelf)
						{
							if (curlaptime.Value.TotalSeconds < F.I.tracks[F.I.s_trackName].records.lap.secondsOrPts)
							{
								F.I.tracks[F.I.s_trackName].records.lap.playerName = vp.name;
								F.I.tracks[F.I.s_trackName].records.lap.secondsOrPts = (float)curlaptime.Value.TotalSeconds;

								if(vp.IsLocalHuman)
									Hud.lapRecordSeq.gameObject.SetActive(true);
								else
									SGP_HUD.ShowRaceMessage(
										new(vp.tr.name + " " + F.I.LocStr("SETS NEW LAP RECORD: ") + curlaptime.Value.ToLaptimeStr(), BottomInfoType.NEW_LAPRECORD));
							}
							Hud.SetRec(TimeSpan.FromSeconds(F.I.tracks[F.I.s_trackName].records.lap.secondsOrPts));
						}

						if (Hud.RECScoreDisplay.activeSelf)
						{
							if(F.I.s_raceType == RaceType.Drift)
								Hud.SetScore((int)F.I.tracks[F.I.s_trackName].records.drift.secondsOrPts);
							else
								Hud.SetScore((int)F.I.tracks[F.I.s_trackName].records.stunt.secondsOrPts);
						}
					}

					if (F.I.s_raceType == RaceType.Knockout && vp.Owner)
					{
						if (F.I.gameMode == GameMode.Multiplayer)
							vp.ReportKnockoutLapRpc(curLap - 1, F.I.raceStartDate.Ticks);
						else
							RaceManager.I.RegisterKnockoutLap(vp, curLap - 1);
					}

					if (curLap == (F.I.s_laps + 1)) // race finished
					{
						enabled = false;
						int curPos = RaceManager.I.Position(vp) + 1;
						if (!F.I.s_inEditor && curPos == 1 && vp.Owner)
						{
							SGP_HUD.ShowRaceMessage(new(vp.tr.name + " " + F.I.LocStr("WINS!"), BottomInfoType.CAR_WINS));
							RaceManager.I.ActivateEndraceTimer(vp);
						}
						// in racemode after the end of a race, cars still run around the track, ghosts overtake each other. Don't let it change results
						curLap += 100 * (F.I.maxCarsInRace - curPos);

						//if (vp.Owner)
						//	vp.ghost.SetGhostPermanently();

						if (F.I.s_raceType == RaceType.Drift)
						{
							var drift = stuntsData.driftData;
							if (drift.doneTimes > 0)
							{
								stuntPai.level = (int)Mathf.Clamp((drift.doneTimes - 1) / 2f, 0, 4);
								stuntPai.score = (int)(drift.positiveProgress * drift.doneTimes);
								grantedComboTime = -1;
								AcceptStunt();
							}
						}

						if (F.I.gameMode == GameMode.Multiplayer && !ResultsView.HasUnfinishedMultiplayerParticipants)
						{
							Hud.endraceTimer.gameObject.SetActive(false);
						}
						
					}
					// A finish line can pass above the energy tunnel. Count the lap
					// while letting the car continue through the tunnel normally.
				}
				else
					enabled = false;

				lapTimer = 0;
			}
		}
	}
	/// <summary>
	/// disabling raceBox means the race has ended for this car
	/// Car has driven past finish or has been eliminated by another car
	/// </summary>

	private void OnDisable()
	{
		// Removing the previous grid during a restart is not a race finish.
		if (RaceManager.I && RaceManager.I.RestartInProgress) return;
		// in case we are disconnecting early
		if (F.I.gameMode == GameMode.Multiplayer && !ServerC.I.networkManager.IsConnectedClient)
			return;

		// You can disable racebox only ONCE
		if (raceTime == initialRaceTime)
		{
			vp.basicInput.enabled = false;

			vp.sampleText.gameObject.SetActive(false);

			raceTime = DateTime.UtcNow - F.I.raceStartDate;

			//Debug.Log(vp.name + " " + raceTime.ToString());

			//vp.ghost.SetGhostPermanently();

			if (F.I.gameMode == GameMode.Multiplayer)
			{
				if (vp.Owner)
				{
					vp.SynchRaceboxValuesRpc(false, ServerC.I.PlayerMe.ScoreGet(), curLap, vp.followAI.dist, vp.followAI.progress, Aero, Drift, (float)bestLapTime.TotalSeconds,
					(float)raceTime.TotalSeconds, vp.RpcTarget.Everyone);
				}
			}
			else
			{
				if(vp.name == F.I.playerData.playerName)
				{
					vp.lastRoundScore = F.I.curArcadeScore;
				}
				ResultsView.Add(vp);
			}
			vp.followAI.selfDriving = F.I.gameMode != GameMode.Skate;

			if (!SurvivalEliminated && !survivalVictory) UpdateTrackRecords();
		}
	}

	public void UpdateValues(bool enabled, int curLap, float dist, float progress, float aero, float drift, 
		float bestLapSecs, float raceTimeSecs)
	{
		this.Aero = aero;
		this.Drift = drift;
		this.curLap = curLap;
		vp.followAI.dist = dist;
		vp.followAI.progress = progress;
		bestLapTime = TimeSpan.FromSeconds(bestLapSecs);
		raceTime = TimeSpan.FromSeconds(raceTimeSecs);
		this.enabled = enabled;
		//Debug.Log($"{vp.name}: {raceTime}");
	}
	void UpdateTrackRecords()
	{
		if (!vp.followAI.IsCPU)
		{ // Save records, if this car beat any
			if (F.I.gameMode != GameMode.Skate &&
				(float)vp.raceBox.bestLapTime.TotalSeconds < F.I.tracks[F.I.s_trackName].records.lap.secondsOrPts)
			{
				F.I.tracks[F.I.s_trackName].records.lap.playerName = vp.name;
				F.I.tracks[F.I.s_trackName].records.lap.secondsOrPts = (float)vp.raceBox.bestLapTime.TotalSeconds;
			}
			if (F.I.gameMode != GameMode.Skate && (float)vp.raceBox.raceTime.TotalSeconds < 36000
				&& (float)vp.raceBox.raceTime.TotalSeconds > F.I.tracks[F.I.s_trackName].records.race.secondsOrPts)
			{
				F.I.tracks[F.I.s_trackName].records.race.playerName = vp.name;
				F.I.tracks[F.I.s_trackName].records.race.secondsOrPts = (float)vp.raceBox.raceTime.TotalSeconds;
			}
			if (vp.raceBox.Aero > F.I.tracks[F.I.s_trackName].records.stunt.secondsOrPts)
			{
				F.I.tracks[F.I.s_trackName].records.stunt.secondsOrPts = vp.raceBox.Aero;
				F.I.tracks[F.I.s_trackName].records.stunt.playerName = vp.name;
			}
			if (F.I.gameMode != GameMode.Skate && vp.raceBox.Drift > F.I.tracks[F.I.s_trackName].records.drift.secondsOrPts)
			{
				F.I.tracks[F.I.s_trackName].records.drift.playerName = vp.name;
				F.I.tracks[F.I.s_trackName].records.drift.secondsOrPts = vp.raceBox.Drift;
			}
		}
	}
}
