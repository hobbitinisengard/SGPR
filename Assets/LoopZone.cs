using RVP;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class LoopZone : MonoBehaviour
{
	readonly Dictionary<VehicleParent, HashSet<Collider>> overlappingVehicles = new();
	readonly Dictionary<VehicleParent, Coroutine> pendingExits = new();

	static VehicleParent GetVehicle(Collider collider)
	{
		var body = collider.attachedRigidbody;
		return body && body.TryGetComponent<VehicleParent>(out var vehicle) ? vehicle : null;
	}

	private void OnTriggerEnter(Collider carCollider) => TrackContact(carCollider);
	private void OnTriggerStay(Collider carCollider) => TrackContact(carCollider);

	void TrackContact(Collider carCollider)
	{
		var vehicle = GetVehicle(carCollider);
		if (!vehicle) return;
		if (pendingExits.TryGetValue(vehicle, out var pending))
		{
			StopCoroutine(pending);
			pendingExits.Remove(vehicle);
		}
		if (!overlappingVehicles.TryGetValue(vehicle, out var colliders))
		{
			colliders = new HashSet<Collider>();
			overlappingVehicles.Add(vehicle, colliders);
		}
		colliders.Add(carCollider);
		if (vehicle.followAI) vehicle.followAI.looping = true;
	}

	private void OnTriggerExit(Collider carCollider)
	{
		var vehicle = GetVehicle(carCollider);
		if (!vehicle) return;
		if (overlappingVehicles.TryGetValue(vehicle, out var colliders))
		{
			colliders.Remove(carCollider);
			colliders.RemoveWhere(c => !c || !c.enabled || !c.gameObject.activeInHierarchy);
			if (colliders.Count > 0) return;
		}
		// Each car owns its exit delay. Another car cannot cancel its camera return.
		if (!pendingExits.ContainsKey(vehicle))
			pendingExits.Add(vehicle, StartCoroutine(FinishExit(vehicle)));
	}

	IEnumerator FinishExit(VehicleParent vehicle)
	{
		// Allow brief contact gaps at the trigger boundary without switching cameras.
		yield return new WaitForSeconds(0.1f);
		pendingExits.Remove(vehicle);
		overlappingVehicles.Remove(vehicle);
		ReturnToFollow(vehicle);
	}

	static void ReturnToFollow(VehicleParent vehicle)
	{
		if (!vehicle) return;
		// CameraControl detects this change and uses its normal smooth chase return.
		vehicle.customCam = null;
		if (vehicle.followAI) vehicle.followAI.looping = false;
	}

	private void OnDisable()
	{
		StopAllCoroutines();
		foreach (var vehicle in overlappingVehicles.Keys) ReturnToFollow(vehicle);
		foreach (var vehicle in pendingExits.Keys) ReturnToFollow(vehicle);
		pendingExits.Clear();
		overlappingVehicles.Clear();
	}
}
