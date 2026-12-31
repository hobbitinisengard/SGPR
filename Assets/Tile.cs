using RVP;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;



[DisallowMultipleComponent]
public class Tile : MonoBehaviour
{
	public enum Type
	{
		NotRoad = 0,
		NotRoadWithLights = 1,
		Road = 2,
	}
	[NonSerialized]
	public EditorPanel panel;
	/// <summary>
	/// Only one tile at a time may be not 'placed': the one that the player is currently selecting in track editor
	/// </summary>
	public bool placed { get; private set; }
	public bool mirrored { get; private set; }

	public string url;

	public MeshCollider mc { get; private set; }

	GameObject lightObj;

	public MeshCollider[] Endings { get; private set; }
	public Type type { get; private set; } = Type.NotRoad;

	public void UpdateLights()
	{
		if (placed && type == Type.Road) EnvironmentBakedLighting.BindRoad(mc, false);
		if (lightObj)
		{
			for (int i = 0; i < lightObj.transform.childCount; ++i)
			{
				lightObj.transform.GetChild(i).gameObject.SetActive(F.I.s_timeOfDay == TimeOfDay.Night);
			}
		}
	}
	private void Awake()
	{
		RVP.OriginalVehiclePhysics.InvalidateCollisionInventory();
		// add mesh collider to 'main' mesh 
		if (transform.childCount == 0) // tile isn't a road
		{
			mc = gameObject.AddComponent<MeshCollider>();
			type = Type.NotRoad;
		}
		else
		{
			var childObj = transform.GetChild(0);

			if (childObj.name == "lights")
			{
				type = Type.NotRoadWithLights;
				mc = gameObject.AddComponent<MeshCollider>();

				lightObj = childObj.gameObject;
				UpdateLights();
			}
			else if (childObj.name != "extra")
			{
				// some of the ad tiles have moving parts. they are not roads, but they have mesh colliders
				if (childObj.name != "obrot")
					type = Type.Road;

				mc = childObj.gameObject.AddComponent<MeshCollider>();

				if (childObj.childCount > 0)
				{
					List<MeshCollider> endings = new();
					for (int i = 0; i < childObj.childCount; ++i)
					{ // each ending requires mesh collider
						GameObject mainMeshChild = childObj.GetChild(i).gameObject;
						if (mainMeshChild.name[..3] == "end")
						{
							var ending = mainMeshChild.AddComponent<MeshCollider>();
							endings.Add(ending);
						}
					}
					if (endings.Count > 0)
						Endings = endings.ToArray();
				}
			}
			else
			{
				mc = gameObject.AddComponent<MeshCollider>();
				type = Type.NotRoad;
			}
			mc.enabled = true;
			mc.hasModifiableContacts = true;

			if (F.I.s_roadType == PavementType.Random)
			{
				Debug.LogError("PavementType is random");
			}
			else if (F.I.s_roadType != PavementType.Arena)
			{
				if(mc.transform.TryGetComponent(out MeshRenderer mr))
				{
					string replacementStr = "0" + ((int)F.I.s_roadType).ToString();
					var materials = mr.materials;
					for (int i = 0; i < materials.Length; ++i)
					{
						if (materials[i].name.Contains("00"))
						{
							var newName = materials[i].name.Replace("00", replacementStr).Split(' ')[0];
							materials[i] = Resources.Load<Material>("materials/" + newName);
						}
					}
					mr.materials = materials;
				}
			}

			if(type == Type.Road)
			{ 
				for (int i = 1; i < transform.childCount; ++i)
				{
					var connector = transform.GetChild(i).gameObject;
					var col = connector.AddComponent<SphereCollider>();
					col.radius = 3;
					col.isTrigger = true;
					var rb = connector.AddComponent<Rigidbody>();
					rb.useGravity = false;
					rb.isKinematic = true;
					connector.AddComponent<Connector>();
					connector.layer = F.I.connectorLayer;
					var mf = connector.AddComponent<MeshFilter>();
					var mr = connector.AddComponent<MeshRenderer>();
					if(mf != null)
					{
						mf.mesh = F.I.sphereMesh;
						mr.enabled = true;
						mr.material = Connector.blue;
					}
				}
			}
		}
	}
	internal void SetPlaced()
	{
		placed = true;
		if (type == Type.Road)
		{
			mc.gameObject.layer = F.I.roadLayer;
			EnvironmentBakedLighting.BindRoad(mc, true);
		}
		int surfaceType = GetGroundSurfaceType();
		SetSourceSurface(mc, surfaceType);
		if (Endings != null)
			foreach (MeshCollider ending in Endings)
				SetSourceSurface(ending, surfaceType);

		var etp = GetComponent<EnergyTunnelPath>();
		if (etp)
			etp.CalculatePitsPath();
	}
	int GetGroundSurfaceType()
	{
		string surfaceName = "Default";
		int fallbackIndex = 0;
		string tileName = name.ToLowerInvariant();
		// Preserve the track editor's existing tile categories, but resolve them by
		// GroundSurfaceMaster name so reordering that list does not change physics.
		if (tileName.Contains("dirt"))
		{
			surfaceName = "Mud";
			fallbackIndex = 1;
		}
		else if (tileName.Contains("sand"))
		{
			surfaceName = "Dirt";
			fallbackIndex = 2;
		}
		else if (tileName.Contains("ice"))
		{
			surfaceName = "Ice";
			fallbackIndex = 3;
		}

		return GroundSurfaceMaster.FindSurfaceTypeIndex(surfaceName, fallbackIndex);
	}

	void SetSourceSurface(Collider surfaceCollider, int surfaceType)
	{
		GroundSurfaceInstance surface = surfaceCollider.GetComponent<GroundSurfaceInstance>();
		if (!surface)
			surface = surfaceCollider.gameObject.AddComponent<GroundSurfaceInstance>();
		surface.surfaceType = surfaceType;
		// Tile contact values come from GroundSurfaceMaster, not local overrides.
		surface.UseGroundSurfaceMasterProfile();
	}
	Mesh MirrorMesh(Mesh mesh)
	{
		Vector3[] verts = mesh.vertices;
		for (int i = 0; i < verts.Length; i++)
			verts[i] = new Vector3(-verts[i].x, verts[i].y, verts[i].z);
		mesh.vertices = verts;

		for (int i = 0; i < mesh.subMeshCount; i++) // Every material has to be assigned with triangle array
		{
			int[] trgs = mesh.GetTriangles(i);
			mesh.SetTriangles(trgs.Reverse().ToArray(), i);
		}
		mesh.RecalculateBounds();
		mesh.RecalculateNormals();
		return mesh;
	}
	public bool MirrorTile()
	{
		// mirroring crossings is useless and breaks the code
		if (name.Contains("crossing"))
			return false;

		mirrored = !mirrored;

		var mf = mc.transform.GetComponent<MeshFilter>();
		mf.mesh = MirrorMesh(mf.mesh);
		if (mc)
			mc.sharedMesh = mf.mesh;

		if (Endings != null)
		{
			foreach (MeshCollider end in Endings)
			{ // mirror endings
				mf = end.GetComponent<MeshFilter>();
				mf.mesh = MirrorMesh(mf.mesh);
				end.sharedMesh = mf.mesh;
			}
		}

		if (transform.childCount > 0)
		{
			//if(transform.GetChild(0).name == "lights")
			//{
			//	var lightsObj = transform.GetChild(0);
			//	for (int i=0; i< lightsObj.childCount; ++i)
			//	{
			//		var light = lightsObj.GetChild(i);
			//		Vector3 a = transform.InverseTransformPoint(light.position);
			//		a.x = -a.x;
			//		light.position = transform.TransformPoint(a);

			//		var lookVector = light.forward;
			//		lookVector = transform.InverseTransformVector(lookVector);
			//		lookVector.x = -lookVector.x;
			//		lookVector = transform.TransformVector(lookVector);
			//		light.rotation = Quaternion.LookRotation(lookVector);
			//	}
			//}

			var mainMeshTr = transform.GetChild(0);
			for (int i = 0; i < mainMeshTr.childCount; ++i)
			{
				var pos = mainMeshTr.GetChild(i).transform.localPosition;
				pos.x = -pos.x;
				mainMeshTr.GetChild(i).transform.localPosition = pos;
				var euler = mainMeshTr.GetChild(i).transform.localEulerAngles;
				euler.y = -euler.y;
				euler.z = -euler.z;
				mainMeshTr.GetChild(i).transform.localRotation = Quaternion.Euler(euler);
			}
		}

		for (int i = 1; i < transform.childCount; ++i)
		{
			Transform connector = transform.GetChild(i);

			// mirror path positions relative to connector
			Transform[] paths = new Transform[connector.childCount];

			for (int j = 0; connector.childCount > 0; ++j)
			{
				Transform path = connector.GetChild(0); // incrementally disconnecting
				path.parent = null;
				paths[j] = path;
				for (int k = 0; k < path.childCount; ++k)
				{
					Vector3 lPos = path.GetChild(k).localPosition;// connector.InverseTransformPoint(path.GetChild(k).position); //
					lPos.x = -lPos.x;
					path.GetChild(k).localPosition = lPos;
					//path.GetChild(k).position = connector.TransformPoint(lPos);
				}
			}

			// mirror connector position and its rotation
			var p = connector.localPosition;
			p.x = -p.x;
			var euler = connector.localEulerAngles;
			euler.y = -euler.y;
			euler.z = -euler.z;
			connector.SetLocalPositionAndRotation(p, Quaternion.Euler(euler));

			foreach (var c in paths)
			{
				if (c != null)
					c.SetParent(connector, true);
			}
		}
		return mirrored;
	}
	public float Length()
	{
		return transform.localScale.z * mc.transform.GetComponent<MeshFilter>().mesh.bounds.size.y;
	}
	public void AdjustScale(float distance)
	{
		if (distance == 0)
			return;
		var mf = mc.transform.GetComponent<MeshFilter>();

		float scale = distance / mf.mesh.bounds.size.y;
		if (scale == 1)
			return;
		transform.localScale = new Vector3(1, 1, scale);


		Mesh mesh = mf.mesh;
		Vector2[] uvs = mesh.uv;

		for (int i = 0; i < mesh.subMeshCount; i++)
		{
			int[] triangles = mesh.GetTriangles(i);

			float minUVY = float.MaxValue;

			foreach (int index in triangles)
				minUVY = Mathf.Min(minUVY, uvs[index].y);

			HashSet<int> processed = new HashSet<int>();

			foreach (int index in triangles)
			{
				if (!processed.Add(index))
					continue;

				float originalY = uvs[index].y;

				uvs[index].y = minUVY + (originalY - minUVY) * scale;
			}
		}
		mesh.uv = uvs;
		// make connectors round again
		int scaleX = 1;// mirrored ? -1 : 1;
		for (int i = 1; i < transform.childCount; ++i)
		{
			var connector = transform.GetChild(i);

			if (connector.childCount > 0)
			{
				GameObject[] children = new GameObject[connector.childCount];
				for (int j = 0; j < children.Length; ++j)
				{ // every time you change parent of a prev child, you pick 0th child 
					children[j] = connector.GetChild(0).gameObject;
					children[j].transform.parent = connector.parent;
				}
				connector.localScale = new Vector3(scaleX, 1 / scale, 1);
				foreach (var c in children)
				{
					c.transform.parent = connector;
				}
			}
			else
				connector.localScale = new Vector3(scaleX, 1 / scale, 1);
		}
	}
}
