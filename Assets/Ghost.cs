using RVP;
using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

public class Ghost : NetworkBehaviour
{
	// Normal spawns are solid; reset/time-trial ghosting explicitly disables hits.
	public bool hittable { get; private set; } = true;
	public bool justResetted { get; private set; }
	public Collider[] colliders;
	public Renderer[] ghostableParts;
	VehicleParent vp;
	Coroutine ghostCo;
	readonly Dictionary<Renderer, Material[]> originalMaterials = new Dictionary<Renderer, Material[]>();
	readonly List<Material> temporaryMaterials = new List<Material>();

	private void Awake()
	{
		vp = GetComponent<VehicleParent>();
	}
	public void SetHittable(bool isHittable, bool updateColliders = true)
	{
		if (updateColliders)
		{
			hittable = isHittable;
			foreach (var c in colliders)
			{
				c.gameObject.layer = isHittable ? F.I.carCarCollisionLayer : F.I.ghostLayer;
			}
		}
		if (vp.rearLights.Length > 0)
			foreach(var rl in vp.rearLights)
				rl.GetComponent<MeshRenderer>().enabled = isHittable;

		if (isHittable)
		{
			RestoreMaterials();
			return;
		}

		foreach (var r in ghostableParts)
		{
			// A second reset can interrupt the first while the car is transparent.
			if (!r || originalMaterials.ContainsKey(r))
				continue;

			var materials = r.sharedMaterials;
			originalMaterials.Add(r, (Material[])materials.Clone());
			for (int i = 0; i < materials.Length; ++i)
			{
				var source = materials[i];
				if (!source || source.name.Contains("reflect") ||
					source.shader.name == "SGPR/Polished Chrome" || !source.mainTexture)
					continue;

				var ghost = new Material(F.I.transpMaterial);
				temporaryMaterials.Add(ghost);
				ghost.mainTexture = source.mainTexture;
				ghost.mainTextureScale = source.mainTextureScale;
				ghost.mainTextureOffset = source.mainTextureOffset;
				var tint = source.HasProperty("_BaseColor") ? source.GetColor("_BaseColor") :
					source.HasProperty("_Color") ? source.GetColor("_Color") : Color.white;
				tint.a = .4f;
				if (ghost.HasProperty("_BaseColor"))
					ghost.SetColor("_BaseColor", tint);
				else if (ghost.HasProperty("_Color"))
					ghost.SetColor("_Color", tint);
				materials[i] = ghost;
			}
			r.sharedMaterials = materials;
		}
	}

	void RestoreMaterials()
	{
		foreach (var pair in originalMaterials)
			if (pair.Key)
				pair.Key.sharedMaterials = pair.Value;
		originalMaterials.Clear();

		foreach (var material in temporaryMaterials)
			Destroy(material);
		temporaryMaterials.Clear();
	}

	public override void OnDestroy()
	{
		RestoreMaterials();
		base.OnDestroy();
	}

	public void SetGhostPermanently()
	{
		if (F.I.gameMode == GameMode.Multiplayer && vp.Owner)
			SetHittableRpc(false, true);
		else
			SetHittable(false, true);
	}
	[Rpc(SendTo.Everyone)]
	void SetHittableRpc(bool isHittable, bool updateColliders)
	{
		SetHittable(isHittable, updateColliders);
	}
	public void StartGhostResetting()
	{
		if (F.I.gameMode == GameMode.Multiplayer)
			StartGhostResettingRpc();
		else
		{
			if (ghostCo != null)
				StopCoroutine(ghostCo);
			ghostCo = StartCoroutine(ResetSeq());
		}
	}
	[Rpc(SendTo.Everyone)]
	void StartGhostResettingRpc()
	{
		if (ghostCo != null)
			StopCoroutine(ghostCo);
		ghostCo = StartCoroutine(ResetSeq());
	}
	IEnumerator ResetSeq()
	{
		float timer = 5;
		float prev = 9;
		justResetted = true;
		SetHittable(false);
		while (timer > 0)
		{
			if (timer < 1)
			{
				if ((int)(timer * 10) != prev)
				{
					prev = (int)(timer * 10);
					SetHittable(prev % 2 == 0, false);
				}
			}

			if (!F.I.gamePaused)
				timer -= Time.deltaTime;

			if (Physics.CheckSphere(transform.position, 1.5f, 1 << F.I.carCarCollisionLayer) && timer <= 0)
				timer = 1;
			yield return null;
			justResetted = false;
		}
		SetHittable(true);
	}
}
