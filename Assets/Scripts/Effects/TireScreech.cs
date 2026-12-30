using UnityEngine;

namespace RVP
{
	[RequireComponent(typeof(AudioSource))]
	[DisallowMultipleComponent]
	[AddComponentMenu("RVP/Effects/Tire Screech Audio", 1)]

	// Class for playing tire screech sounds
	public class TireScreech : MonoBehaviour
	{
		AudioSource snd;
		VehicleParent vp;
		Wheel[] wheels;
		const float MinimumSpeed = 0.5f;

		void Start()
		{
			snd = GetComponent<AudioSource>();
			StopScreech();
			vp = transform.GetTopmostParentComponent<VehicleParent>();
			wheels = new Wheel[vp.wheels.Length];

			// Get wheels and average slip threshold
			for (int i = 0; i < vp.wheels.Length; i++)
			{
				wheels[i] = vp.wheels[i];
				if (vp.wheels[i].GetComponent<TireMarkCreate>())
				{
					float newThreshold = vp.wheels[i].slipThres;
					wheels[i].slipThres = i == 0 ? newThreshold : (wheels[i].slipThres + newThreshold) * 0.5f;
				}
			}
		}

		void Update()
		{
			if (CountDownSeq.Countdown > 0 || (F.I && F.I.raceStartDate > System.DateTime.UtcNow) ||
				vp.velMag < MinimumSpeed)
			{
				StopScreech();
				return;
			}

			float screechAmount = 0;
			AudioClip clip = null;
			for (int i = 0; i < wheels.Length; i++)
			{
				var wheel = wheels[i];
				vp.ApplyRemoteWheelPresentation(wheel, i);
				if (!wheel.connected || !wheel.grounded) continue;

				var surface = GroundSurfaceMaster.surfaceTypesStatic[wheel.contactPoint.surfaceType];
				float scrape = surface.alwaysScrape
					? wheel.slipThres + Mathf.Min(0.5f, Mathf.Abs(wheel.rawRPM * 0.001f)) : 0f;
				float slip = Mathf.Clamp01(Mathf.Abs(F.MaxAbs(wheel.sidewaysSlip, wheel.forwardSlip, scrape)) - wheel.slipThres);
				float amount = Mathf.Clamp01(1.25f * Mathf.Pow(slip, 0.65f));
				if (amount <= screechAmount || !surface.tireSnd) continue;
				screechAmount = amount;
				clip = surface.tireSnd;
			}
			if (clip && snd.clip != clip) snd.clip = clip;

			// Set sound volume and pitch
			if (screechAmount > 0)
			{
				if (!snd.isPlaying)
				{
					snd.Play();
					snd.volume = 0;
				}
				else
				{
					snd.volume = Mathf.Lerp(snd.volume,
						screechAmount * ((vp.reallyGroundedWheels * 1.0f) / (wheels.Length * 1.0f)), 8 * Time.deltaTime);
					//snd.pitch = Mathf.Lerp(snd.pitch, 0.5f + screechAmount * 0.9f, 2 * Time.deltaTime);
				}
			}
			else StopScreech();
		}

		void StopScreech()
		{
			snd.volume = 0;
			if (snd.isPlaying) snd.Stop();
		}
	}
}
