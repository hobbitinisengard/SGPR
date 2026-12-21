using UnityEngine;
using System.Collections;
using PathCreation;
using System.Collections.Generic;
using System;
using Unity.Profiling;

namespace RVP
{
	[RequireComponent(typeof(VehicleParent))]
	[DisallowMultipleComponent]
	[AddComponentMenu("RVP/AI/Follow AI", 0)]

	// Class for following AI
	public class FollowAI : MonoBehaviour
	{
		List<int> stuntPoints;
		public List<ReplayCam> replayCams { get; private set; }
		public PathCreator trackPathCreator { get; private set; }
		PathCreator pitsPathCreator;
		/// <summary>
		/// CPU takes control in pits
		/// </summary>
		public bool IsCPU { get; private set; }
		/// <summary>
		/// CPU drives
		/// </summary>
		public bool selfDriving = false;
		Transform tr;
		Rigidbody rb;
		VehicleParent vp;
		Vector4 tPos;
		private Vector4 tPos2;
		public float forwardTargetDot;
		public float tSpeed;
		public float lookAheadBase = 15;
		const float radius = 60;
		private Vector4 tPos0;
		public float stoppedTime;
		public float reverseTime;
		public float brakeTime;

		public float progress = 0;
		public float pitsProgress = 0;
		// Both the autopilot and source physics use the same pit speed, in m/s.
		public float PitTargetSpeed => pitsProgress > 225 ? 80f : 22f;

		public float dist = 0;
		public float speedLimit = 999;
		public float speedLimitDist = 0;
		public float hardCornerDot = 0.7f;
		public float slowingCoeff = 1;
		float maxPhysicalSteerAngle = 5;

		const float steerMinDist = 10;

		[Tooltip("Time limit in seconds which the vehicle is stuck before attempting to reverse")]
		public float stopTimeReverse = 5;

		[Tooltip("Duration in seconds the vehicle will reverse after getting stuck")]
		public float reverseAttemptTime = 6;

		[Tooltip("How many times the vehicle will attempt reversing before resetting, -1 = no reset")]
		const int resetReverseCount = 0;
		int reverseAttempts;

		[Tooltip("Seconds a vehicle will be rolled over before resetting, -1 = no reset")]
		public float rollResetTime = 1;
		public float rolledOverTime;
		private bool dumbBool;
		public AnimationCurve lookAheadMultCurve = new();
		public AnimationCurve lookAheadSteerCurve = new();
		public AnimationCurve tSpeedExpCurve = new();
		public bool searchForPits;
		float inPitsTime;
		public float outOfTrackTime;
		public float outOfTrackRequiredTime = 1;
		public float lowSpeedTime;
		int curStuntpointIdx;
		int preparedStuntpointIdx = -1;
		int curReplayPointIdx = 0;
		private bool revvingCo;
		bool resetRoutineActive;
		public float targetSteer;
		[SerializeField] bool debugDrawAIPath;
		static readonly ProfilerMarker PathProjectionMarker =
			new ProfilerMarker("RVP.FollowAI.PathProjection");
		[Range(0, 1)]
		public float maxDiff = 0.01f;
		public bool overRoad { get; private set; }

		public bool Pitting { get { return pitsPathCreator != null; } }
		public PathCreator PitsPathCreator { get { return pitsPathCreator; } }
		public ReplayCam currentCam { get { return replayCams[curReplayPointIdx]; } }

		public float univProgress;
		private float lastOutOfTrackTime;
		internal bool looping;

		public float LapProgressPercent
		{
			get
			{
				return univProgress / RaceManager.I.racingPaths[1].path.length;
			}
		}
		public bool NextStuntPointIn(float distanceOffset)
		{
			return stuntPoints != null && curStuntpointIdx >= 0 && curStuntpointIdx < stuntPoints.Count && stuntPoints[curStuntpointIdx] > progress && stuntPoints[curStuntpointIdx] - progress < distanceOffset;
		}
		public void ResetCurCameraIdx()
		{
			curReplayPointIdx = 0;
		}
		public void NextLap()
		{
			univProgress = 1;
			progress = 1;
			dist = 1;
			trackPathCreator = RaceManager.I.racingPaths.GetRandom();
			curStuntpointIdx = 0;
			preparedStuntpointIdx = -1;
			ResetCurCameraIdx();
			speedLimitDist = -1;
		}
		public void SetCPU(bool enabled)
		{
			if (!vp.Owner)
				return;
			selfDriving = enabled;
			IsCPU = enabled;
		}
		private void Awake()
		{
			tr = transform;
			rb = GetComponent<Rigidbody>();
			vp = GetComponent<VehicleParent>();
			stuntPoints = F.I.stuntpointsContainer;
			replayCams = F.I.replayCams;
			trackPathCreator = RaceManager.I.racingPaths.GetRandom();
			ResetCurCameraIdx();
			enabled = true;
		}
		private void Start()
		{
			dist = trackPathCreator.path.GetClosestDistanceAlongPath(tr.position);
			progress = dist;
			univProgress = dist;
			StartCoroutine(Prepare());
		}
		IEnumerator Prepare()
		{
			while (vp && vp.originalVehiclePhysics == null)
				yield return null;

			if (vp && vp.originalVehiclePhysics != null)
				maxPhysicalSteerAngle = vp.originalVehiclePhysics.SteeringLimitDegrees;

			if (!vp.IsOwner && progress == 0) // progress could be synched earlier so set progress when it's not been set
			{
				progress = dist;
				univProgress = dist;
			}
		}
		float GetDist(PathCreator p)
		{
			using (PathProjectionMarker.Auto())
			{
				VertexPath path = p.path;
				return path.GetClosestTimeOnPath(tr.position) * path.length;
			}
		}
		float GetDist(PathCreator p, float progress)
		{
			using (PathProjectionMarker.Auto())
			{
				VertexPath path = p.path;
				return path.GetClosestPointOnPath(tr.position, Mathf.Max(0, progress - 100), progress + 200);
			}
		}
		//int GetDist(int layer)
		//{
		//	float dist = 0;
		//	string closestLen = null;
		//	float min = 3 * radius;

		//	var racingPathHits = Physics.CapsuleCastAll(tr.position + Vector3.up,
		//		tr.position + .5f * Vector3.up, radius, Vector3.down, Mathf.Infinity, layer);



		//	foreach (var hit in racingPathHits)
		//	{
		//		dist = Vector3.Distance(tr.position, hit.tr.position);
		//		if (dist < min && !Physics.Linecast(tr.position + Vector3.up,
		//			hit.tr.position + 3 * Vector3.up, 1 | 1 << F.I.roadLayer | 1 << F.I.terrainLayer))
		//		{
		//			min = dist;
		//			distPoint = hit.point;
		//			closestLen = hit.transform.name;
		//		}
		//	}
		//	if (closestLen != null)
		//	{
		//		try
		//		{
		//			dist = int.Parse(closestLen);
		//		}
		//		catch
		//		{
		//		}
		//	}
		//	return (int)dist;
		//}
		void UpdateUniversalProgress()
		{
			// The end of the lap can be physically next to the start/pit exit.
			// Never use a whole-path projection to grant race progress there.
			var referencePath = RaceManager.I.racingPaths[1];
			float next = GetDist(referencePath, univProgress);
			float advance = next - univProgress;
			float maxAdvance = Mathf.Min(200f, referencePath.path.length * .25f);
			if (advance > 0 && advance < maxAdvance)
				univProgress = next;
		}
		void UpdateUniversalProgressAfterReset(float previousProgress)
		{
			var referencePath = RaceManager.I.racingPaths[1].path;
			var drivingPath = trackPathCreator.path;
			// A reset may skip 300 m ahead (or fall back 200 m). The ordinary
			// update's 200 m window and per-tick limit cannot follow that teleport.
			// Move the projection window with the selected reset point instead.
			float distanceScale = referencePath.length / Mathf.Max(0.001f, drivingPath.length);
			float expected = Mathf.Clamp(univProgress + (progress - previousProgress) * distanceScale,
				0, referencePath.length);
			// Keep the projection local to this part of the lap, including at
			// crossings and the start/pit exit; do not wrap through the finish.
			univProgress = referencePath.GetClosestPointOnPath(tr.position,
				Mathf.Max(0, expected - 100f), Mathf.Min(referencePath.length, expected + 100f));
		}
		void OutOfPits(bool resetProgress = true)
		{
			if (pitsPathCreator)
			{
				SGP_HUD.ShowRaceMessage(new Message(vp.name + " " + F.I.LocStr("RETURNS ON TRACK!"), BottomInfoType.PIT_OUT));
				speedLimit = 1024;
				speedLimitDist = -1;
				if (resetProgress)
				{
					var newDist = GetDist(trackPathCreator,progress) + 40;
					if (newDist >= progress && newDist < progress + 300)
					{
						progress = newDist;
						UpdateUniversalProgress();
					}
				}
				pitsProgress = 0;
				pitsPathCreator = null;
				searchForPits = false;
				selfDriving = IsCPU || (vp.raceBox && !vp.raceBox.enabled && F.I.gameMode != GameMode.Skate);
				vp.basicInput.enabled = vp.Owner && !selfDriving;
			}
		}
		IEnumerator RevvingCoroutine()
		{
			revvingCo = true;
			float targetRev = 0;
			bool revHigher = true;
			while (CountDownSeq.Countdown > 0)
			{
				if (CountDownSeq.Countdown < 0.5f)
					vp.SetAccel(1);
				else
				{
					if ((revHigher && vp.engine.targetPitch > targetRev) || (!revHigher && vp.engine.targetPitch < targetRev))
					{
						revHigher = !revHigher;
						targetRev = 0.1f + 0.4f * UnityEngine.Random.value + (revHigher ? 0.4f : 0);
					}
					vp.SetAccel(revHigher ? 1 : 0);
				}
				yield return null;
			}
			revvingCo = false;
		}
		public void PitsTrigger()
		{
			if (F.I.gameMode == GameMode.Skate) return;
			if (searchForPits)
			{
				Collider[] pitsPathHits;
				pitsPathHits = Physics.OverlapSphere(tr.position, radius, 1 << F.I.pitsLineLayer);

				if (pitsPathHits.Length > 0)
				{
					pitsPathCreator = pitsPathHits[0].transform.parent.GetComponent<PathCreator>();
					pitsProgress = 0;
					searchForPits = false;
					inPitsTime = Time.time;
				}
			}
		}
		void FixedUpdate()
		{
			if (resetRoutineActive) return;
			// CPU drivers use the regular brake for corners; handbrake only holds the starting grid.
			if (IsCPU && CountDownSeq.Countdown <= 0)
				vp.SetEbrake(0);

			if (!trackPathCreator || vp.originalVehiclePhysics == null)
				return;

			if (CountDownSeq.Countdown > 0)
			{
				// VehicleParent applies the starting-grid brake separately from driver input.

				if (IsCPU)
				{
					if (!revvingCo)
						StartCoroutine(RevvingCoroutine());
				}
				return;
			}
			vp.SetEbrake(0);
			if (vp.ActiveRailbar)
			{
				overRoad = true;
				outOfTrackTime = rolledOverTime = 0;
			}
			if (F.I.gameMode == GameMode.Skate)
			{
				UpdateSkate();
				return;
			}

			overRoad = Physics.Raycast(tr.position + Vector3.up, Vector3.down, out var _, Mathf.Infinity, 1 << F.I.roadLayer);
			// Rollover uses the nearby Unity road normal, independent of material profiles.
			if (overRoad && Physics.Raycast(tr.position + Vector3.up, Vector3.down,
				out var roadHit, 4, 1 << F.I.roadLayer))
				rolledOverTime = Mathf.Clamp(Vector3.Dot(roadHit.normal, vp.tr.up) < 0.5f
					? rolledOverTime + Time.fixedDeltaTime : rolledOverTime - Time.fixedDeltaTime, 0, rollResetTime);

			if (rolledOverTime >= rollResetTime)
			{
				StartCoroutine(ResetOnTrack("rollover timer"));
				if (resetRoutineActive) return;
			}


			if (!pitsPathCreator)
			{


				bool wrongWay = vp.velMag > 10 && vp.groundedWheels > 2 &&
					Vector3.Dot(vp.forwardDir, trackPathCreator.path.GetDirectionAtDistance(dist)) < -0.5f &&
					Vector3.Dot(vp.rb.linearVelocity.normalized,
						trackPathCreator.path.GetDirectionAtDistance(dist)) < -0.5f;
				if (!overRoad || wrongWay)
				{
					outOfTrackTime += Time.fixedDeltaTime;
					lastOutOfTrackTime = Time.time;
				}


				if (Time.time - lastOutOfTrackTime > 1)
				{
					outOfTrackTime = 0;
				}


				if (outOfTrackTime > outOfTrackRequiredTime || vp.tr.position.y < -250) // out of bounds
				{
					StartCoroutine(ResetOnTrack(vp.tr.position.y < -250
						? "below world bound" : "out-of-track timer"));
					if (resetRoutineActive) return;
				}
			}

			if (pitsPathCreator)
			{
				if (Time.time - inPitsTime > 13)
				{
					OutOfPits();
					StartCoroutine(ResetOnTrack("pit timeout"));
					return;
				}

				pitsProgress = GetDist(pitsPathCreator,pitsProgress);

				if (pitsProgress + lookAheadBase > pitsPathCreator.path.length)
				{
					OutOfPits();
				}
			}
			else
			{
				UpdateUniversalProgress();

				dist = GetDist(trackPathCreator, progress);


				if (!overRoad && dist != 1 &&
					(dist < progress || dist > progress + 2 * radius))
					outOfTrackTime += Time.fixedDeltaTime;


				if (dist < progress)
					dist = progress;

				if (dist <= progress + 2 * radius
					|| (pitsPathCreator && pitsProgress >= pitsPathCreator.path.length))
				{
					progress = dist;
				}
				else if (progress == 1)
				{
					dist = progress;
					outOfTrackTime += 0.1f * Time.fixedDeltaTime;
				}
			}

			if (trackPathCreator)
			{
				while (replayCams.Count > 0 && replayCams[curReplayPointIdx].dist < vp.followAI.progress && curReplayPointIdx < replayCams.Count - 1)
				{
					++curReplayPointIdx;
				}
			}
			//UpdateFollowTarget();

			if (vp.Owner)
			{
				if (selfDriving)
				{
					
					//Vector3 targetPos;
					lowSpeedTime = vp.velMag < 5 ? lowSpeedTime + Time.fixedDeltaTime : 0;

					if (lowSpeedTime > 3)
					{
						StartCoroutine(ResetOnTrack("AI low-speed timeout"));
						if (resetRoutineActive) return;
					}
					if (vp.SourceEnergyPercent < 0.2f && vp.raceBox.curLap < F.I.s_laps)
					{
						searchForPits = true;
					}
					if (pitsPathCreator)
					{
					 // targetPos = trackPathCreator.path.GetPointAtDistance(progress + reqDist);
						tPos0 = pitsPathCreator.path.GetPointAtDistance(pitsProgress, EndOfPathInstruction.Stop);
						tPos = pitsPathCreator.path.GetPointAtDistance(pitsProgress + 15, EndOfPathInstruction.Stop);
						tPos2 = pitsPathCreator.path.GetPointAtDistance(pitsProgress + 30, EndOfPathInstruction.Stop);
					}
					else if (trackPathCreator)
					{
						//targetPos = trackPathCreator.path.GetPointAtDistance(progress + reqDist);
						if (curStuntpointIdx >= 0 && curStuntpointIdx < stuntPoints.Count && stuntPoints[curStuntpointIdx] < progress)
						{
							if (curStuntpointIdx < stuntPoints.Count - 1)
								++curStuntpointIdx;
						}

						tPos0 = trackPathCreator.path.GetPointAtDistance(dist);
						tPos = trackPathCreator.path.GetPointAtDistance(dist + lookAheadBase * lookAheadSteerCurve.Evaluate(vp.velMag));
						tPos2 = trackPathCreator.path.GetPointAtDistance(dist + lookAheadBase * lookAheadMultCurve.Evaluate(vp.velMag));
					}

					tPos0.y = tr.position.y;
					tPos.y = tr.position.y;
					tPos2.y = tr.position.y;
					//Debug.DrawLine((Vector3)tPos, (Vector3)tPos + 100 * Vector3.up, Color.magenta);
					//Debug.DrawLine((Vector3)tPos2, (Vector3)tPos2 + 100 * Vector3.up, Color.red);

					
					if (pitsPathCreator)
					{
						tSpeed = PitTargetSpeed;
					}
					else
					{
						float aheadSpeed = tSpeedExpCurve.Evaluate(Mathf.Abs(tPos2.w));
						if (aheadSpeed < speedLimit)
						{
							speedLimit = aheadSpeed;
							speedLimitDist = (dist + lookAheadBase * lookAheadMultCurve.Evaluate(vp.velMag));
						}

						if (dist > speedLimitDist)
						{
							tSpeed = tSpeedExpCurve.Evaluate(Mathf.Abs(tPos0.w));
							speedLimit = 999;
							speedLimitDist = -1;
						}
						else
						{
							//var pos = trackPathCreator.path.GetPointAtDistance(speedLimitDist);
							//Debug.DrawLine((Vector3)pos, (Vector3)pos + 100 * Vector3.up, Color.blue);
							tSpeed = speedLimit;
						}
					}

					// Attempt to reverse if vehicle is stuck
					stoppedTime = (Mathf.Abs(vp.localVelocity.z) < 1
					&& vp.reallyGroundedWheels > 0) ? stoppedTime + Time.fixedDeltaTime : 0;

					if (!dumbBool && stoppedTime > 0)
					{
						dumbBool = true;
						vp.SetAccel(0);
					}
					if (stoppedTime > stopTimeReverse && reverseTime == 0)
					{
						dumbBool = false;
						reverseTime = reverseAttemptTime;
						reverseAttempts++;
					}

					// Reset if reversed too many times
					if (reverseAttempts > resetReverseCount && resetReverseCount >= 0 && trackPathCreator)
					{
						StartCoroutine(ResetOnTrack("AI reverse-attempt limit"));
						if (resetRoutineActive) return;
					}

					reverseTime = Mathf.Max(0, reverseTime - Time.fixedDeltaTime);


					if (!vp.raceBox.evoModule.stunting &&
						!(vp.originalVehiclePhysics.AIStuntInProgress && vp.reallyGroundedWheels == 0))
					{
						//UpdateFollowTarget();

						if (debugDrawAIPath)
							Debug.DrawLine(tr.position,
								RaceManager.I.racingPaths[1].path.GetPointAtDistance(univProgress), Color.yellow);
						//Debug.DrawRay(targetPos, Vector3.up * 3, Color.yellow);
						Vector2 targetDir;
						if (pitsPathCreator)
							targetDir = ((Vector3)tPos - vp.tr.position).Flat();
						else if ((vp.originalVehiclePhysics.AIStuntInProgress || NextStuntPointIn(30)) && overRoad)
						{
							targetDir = ((Vector3)trackPathCreator.path.GetPointAtDistance(dist + 90) - vp.tr.position).Flat().normalized;
							if (debugDrawAIPath)
								Debug.DrawRay(vp.tr.position + Vector3.up * 3, targetDir, Color.yellow);
						}
						else
						{
							targetDir = F.Flat((Vector3)tPos - vp.tr.position);
						}

						if (looping || vp.reallyGroundedWheels <= 2)
							vp.SetSteer(0);
						else
						{
							var newTargetSteer = Vector2.SignedAngle(targetDir, (vp.rb.linearVelocity.normalized.Flat() + tr.forward.Flat()) / 2f);
							newTargetSteer = F.Sign(newTargetSteer) * Mathf.InverseLerp(0, maxPhysicalSteerAngle, Mathf.Abs(newTargetSteer));
							newTargetSteer *= (reverseTime == 0) ? 1 : -1;
							vp.SetSteer(newTargetSteer);
						}

						vp.SetBoost(vp.SourceEnergyPercent > 0.5f && vp.reallyGroundedWheels > 2 && vp.velMag < 30);
					}

					if (IsCPU && !Pitting && !looping && !resetRoutineActive &&
						CountDownSeq.Countdown <= 0 && reverseTime == 0 && vp.velMag > 35 &&
						vp.reallyGroundedWheels > 0 && NextStuntPointIn(15) &&
						preparedStuntpointIdx != curStuntpointIdx && !vp.originalVehiclePhysics.AIStuntInProgress)
					{
						if (vp.originalVehiclePhysics.PrepareAIStunt())
							preparedStuntpointIdx = curStuntpointIdx;
					}

					if (vp.reallyGroundedWheels > 0)
					{
						vp.SetAccel((vp.velMag < tSpeed && reverseTime == 0) ? 1 : 0);

						if (reverseTime == 0 && brakeTime == 0)
						{
							if (vp.velMag > tSpeed)
							{
								vp.SetBrake(Mathf.InverseLerp(0, 20, vp.velMag - tSpeed));
							}
							else
							{
								vp.SetBrake(0);
							}
						}
						else
						{
							if (reverseTime > 0)
							{
								vp.SetBrake(1);
							}
							else
							{
								if (brakeTime > 0)
								{
									vp.SetBrake(brakeTime * 0.2f);
								}
								else
								{
									vp.SetBrake(1 - Mathf.Clamp01(Vector3.Distance(tr.position, tPos)));
								}
							}
						}
					}
				}
			}
		}
		void UpdateSkate()
		{
			selfDriving = false;
			outOfTrackTime = 0;
			int groundMask = (1 << F.I.roadLayer) | (1 << F.I.terrainLayer);
			overRoad = Physics.Raycast(tr.position + Vector3.up, Vector3.down,
				out var ground, 4f, groundMask, QueryTriggerInteraction.Ignore);
			bool restingOnGround = overRoad && vp.reallyGroundedWheels < 2
				&& Mathf.Abs(Vector3.Dot(rb.linearVelocity, ground.normal)) < 1.5f
				&& !vp.originalVehiclePhysics.StuntActive;
			rolledOverTime = Mathf.Clamp(restingOnGround && Vector3.Dot(ground.normal, tr.up) < 0.5f
				? rolledOverTime + Time.fixedDeltaTime : 0f, 0f, Mathf.Max(0f, rollResetTime));
			if (rollResetTime > 0f &&  rolledOverTime >= rollResetTime /2f)
				StartCoroutine(ResetOnTrack("Skate rollover", resetInPlace: true));
			// Arena movement has no wrong-way or monotonic lap-progress restriction.
			dist = progress = GetDist(trackPathCreator);
			univProgress = dist;
		}
		float ResetDistanceBeforeFinish()
		{
			var path = trackPathCreator.path;
			float limit = Mathf.Max(0, path.length - 5f);
			var tiles = RaceManager.I.editorPanel.placedTilesContainer;
			if (!tiles) return limit;

			// Use the physical finish trigger, not the path seam: the seam is at
			// a connector of the start tile and can already be beyond the finish.
			foreach (var finish in tiles.GetComponentsInChildren<LapTrigger>())
			{
				var trigger = finish.GetComponent<Collider>();
				if (!trigger || !trigger.enabled || !trigger.isTrigger) continue;
				float finishDistance = path.GetClosestPointOnPath(trigger.bounds.center,
					path.length * 0.75f, path.length);
				Vector3 direction = path.GetDirectionAtDistance(finishDistance, EndOfPathInstruction.Stop).normalized;
				float triggerExtent;
				if (trigger is BoxCollider box)
				{
					// Project the actual oriented box; world AABB width is excessive on rotated tracks.
					Vector3 half = box.size * 0.5f;
					triggerExtent = Mathf.Abs(Vector3.Dot(direction, box.transform.TransformVector(Vector3.right * half.x))) +
						Mathf.Abs(Vector3.Dot(direction, box.transform.TransformVector(Vector3.up * half.y))) +
						Mathf.Abs(Vector3.Dot(direction, box.transform.TransformVector(Vector3.forward * half.z)));
				}
				else
				{
					Vector3 extents = trigger.bounds.extents;
					triggerExtent = Vector3.Dot(new Vector3(Mathf.Abs(direction.x), Mathf.Abs(direction.y),
						Mathf.Abs(direction.z)), extents);
				}
				// Allow for the whole car, up to 5 m of ground snapping, the
				// one-metre forward spawn offset, and a one-metre safety gap.
				float vehicleRadius = 3f;
				foreach (var collider in vp.GetComponentsInChildren<Collider>())
					if (collider.enabled && !collider.isTrigger && collider.attachedRigidbody == rb)
						vehicleRadius = Mathf.Max(vehicleRadius,
							Vector3.Distance(tr.position, collider.bounds.center) + collider.bounds.extents.magnitude);
				limit = Mathf.Min(limit, Mathf.Max(0, finishDistance - triggerExtent - vehicleRadius - 7f));
			}
			return limit;
		}

		public IEnumerator ResetOnTrack(string resetCause = "external request", bool resetInPlace = false)
		{
			if (!vp.Owner || F.I.s_inEditor || resetRoutineActive)
				yield break;
			resetRoutineActive = true;
			vp.ActiveRailbar?.Release(vp);
			// Debug.LogWarning($"[FollowAI] Reset on track: cause={resetCause}, overRoad={overRoad}, " +
			// 	$"outOfTrackTime={outOfTrackTime:F2}, rolledOverTime={rolledOverTime:F2}, " +
			// 	$"lowSpeedTime={lowSpeedTime:F2}, position={tr.position:F2}", vp);

			vp.customCam = null;

			foreach (var w in vp.wheels)
				w.gameObject.GetComponent<TireMarkCreate>().EndMark();


			vp.originalVehiclePhysics.ResetToNeutral();
			vp.ApplySourceRespawnEnergyCost();
			rolledOverTime = 0;
			pitsProgress = 0;
			reverseAttempts = 0;
			outOfTrackTime = 0;
			lastOutOfTrackTime = Time.time;
			lowSpeedTime = 0;
			reverseTime = 0;
			stoppedTime = 0;
			// These belong to the pre-reset path/pose, not the new driving target.
			brakeTime = 0;
			dumbBool = false;
			looping = false;
			speedLimit = 999;
			speedLimitDist = -1;
			tSpeed = 0;
			targetSteer = 0;
			if (selfDriving)
			{
				vp.SetAccel(0);
				vp.SetBrake(0);
				vp.SetEbrake(0);
				vp.SetSteer(0);
				vp.SetBoost(0);
				vp.SetSGPShift(0);
				vp.SetRoll(0);
			}

			bool skate = F.I.gameMode == GameMode.Skate;
			resetInPlace &= skate;
			float previousProgress = progress;
			float maxResetDistance = skate ? trackPathCreator.path.length : ResetDistanceBeforeFinish();
			progress = skate ? GetDist(trackPathCreator)
				: Mathf.Clamp(progress + 5, 0, maxResetDistance);
			Vector3 resetPos = resetInPlace ? tr.position : (Vector3)trackPathCreator.path.GetPointAtDistance(progress,
				EndOfPathInstruction.Stop);
			RaycastHit h = default;
			Vector3 resetDir = resetInPlace ? tr.forward : trackPathCreator.path.GetDirectionAtDistance(progress,
				EndOfPathInstruction.Stop);
			if (skate)
			{
				int groundMask = (1 << F.I.roadLayer) | (1 << F.I.terrainLayer);
				if (Physics.Raycast(resetPos + Vector3.up * 5, Vector3.down, out h, 30,
					groundMask, QueryTriggerInteraction.Ignore))
					resetPos = h.point;
				else
					h.normal = Vector3.up;
			}
			else
			{
				// Search far enough along the path to clear long jumps before trying
				// points behind the car. Path distance preserves the route at crossings.
				const float searchStep = 10f;
				const int forwardSearchSteps = 30; // 300 metres ahead
				const int backwardSearchSteps = 20; // 200 metres back as a fallback
				float initialDistance = progress;
				for (int candidate = 0; candidate <= forwardSearchSteps + backwardSearchSteps; candidate++)
				{
					float offset = candidate <= forwardSearchSteps ? candidate * searchStep
						: -(candidate - forwardSearchSteps) * searchStep;
					float distance = Mathf.Clamp(initialDistance + offset, 0, maxResetDistance);
					Vector3 point = trackPathCreator.path.GetPointAtDistance(distance, EndOfPathInstruction.Stop);
					Vector3 direction = trackPathCreator.path.GetDirectionAtDistance(distance, EndOfPathInstruction.Stop);
					if (!Physics.Raycast(point + 5 * Vector3.up, Vector3.down, out var hit, 15,
						1 << F.I.roadLayer, QueryTriggerInteraction.Ignore) ||
						(hit.point - point).sqrMagnitude > 5f * 5f ||
						Vector3.Dot(hit.normal, Vector3.up) < 0.5f ||
						Mathf.Abs(Vector3.Dot(direction.normalized, Vector3.up)) > 0.26f ||
						Physics.CheckSphere(hit.point + Vector3.up, 1, 1 << F.I.vehicleTriggerLayer,
							QueryTriggerInteraction.Collide))
						continue;
					progress = distance;
					resetPos = hit.point;
					resetDir = direction;
					h = hit;
					break;
				}
			}
			dist = progress;
			if (h.normal.sqrMagnitude < 0.0001f)
				h.normal = Vector3.up;
				
			Vector3 resetForward = Vector3.ProjectOnPlane(resetDir, h.normal);
			if (resetForward.sqrMagnitude < 0.0001f)
				resetForward = Vector3.ProjectOnPlane(Vector3.forward, h.normal);
			if (resetForward.sqrMagnitude < 0.0001f)
				resetForward = Vector3.ProjectOnPlane(Vector3.right, h.normal);
			Quaternion resetRotation = Quaternion.LookRotation(resetForward.normalized, h.normal);
			Vector3 resetPosition = resetPos + Vector3.up + (skate ? Vector3.zero : resetDir);
			vp.ghost.StartGhostResetting();
			rb.isKinematic = true;
			tr.SetPositionAndRotation(resetPosition, resetRotation);
			rb.position = resetPosition;
			rb.rotation = resetRotation;
			vp.originalVehiclePhysics.ResetSourceProbeHistory();
			vp.PublishTrackResetTeleport();
			yield return new WaitForFixedUpdate();
			vp.raceBox.ResetTimers();

			if (skate)
				univProgress = GetDist(RaceManager.I.racingPaths[1]);
			else
				UpdateUniversalProgressAfterReset(previousProgress);

			vp.antenna?.Reset();
			//rb.angularVelocity = Vector3.zero;
			//rb.velocity = Vector3.zero;
			vp.originalVehiclePhysics.ResetSourceProbeHistory();

			OutOfPits(resetProgress: false);
			rb.isKinematic = false;
			vp.resetOnTrackTime = Time.time;
			resetRoutineActive = false;


		}

		public void DriveThruPits(in PathCreator pitsPathCreator)
		{
			if (F.I.gameMode == GameMode.Skate) return;
			inPitsTime = Time.time;
			this.pitsPathCreator = pitsPathCreator;
			selfDriving = true;
			vp.basicInput.enabled = false;
		}
	}

}
