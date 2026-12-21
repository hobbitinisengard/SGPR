using System;
using UnityEngine;
/* connectors act as:
 * - connections between tiles for raceline and editor(connection)
 * - stunt zones for AI (isStuntZone), cameras points
*/
public class Connector : MonoBehaviour
{
	[NonSerialized]
	public Connector connection;
	[NonSerialized]
	public TrackCamera trackCamera;
	public Tile tile { get; private set; }
	public static Material blue;
	public static Material red;
	public static Material green;
	public static Material pink;

	public bool isStuntZone;

	public bool marked { get; private set; }
	void Awake()
	{
		if(!blue)
		{
			blue = Resources.Load<Material>("materials/blue");
			red = Resources.Load<Material>("materials/red");
			green = Resources.Load<Material>("materials/green");
			pink = Resources.Load<Material>("materials/pink");
		}
		tile = transform.parent.GetComponent<Tile>();
	}
	/// <summary>
	/// Connected connectors have their colliders disabled. 
	/// But when adding stuntZones, we have to temporarily re-enable colliders
	/// </summary>
	public void EnableColliderForStuntZoneMode()
	{
		GetComponent<Collider>().enabled = true;
	}
	public void DisableCollider()
	{
		if (connection)
		{
			GetComponent<Collider>().enabled = false;
			SwitchEndingCollision(false);
		}
	}
	public void SetCamera(TrackCamera newCamera)
	{
		if(trackCamera)
		{
			trackCamera.SetMaterial(blue);
			trackCamera.connector = null;
		}
		if (newCamera.connector)
			newCamera.connector.trackCamera = null;
		trackCamera = newCamera;
		trackCamera.SetMaterial(green);
		trackCamera.connector = this;
	}
	public Connector Opposite()
	{
		// first element in other's tile hierarchy is always main mesh
		// main
		// connectorA		<-- 0
		//		LeftLine (from A to B)
		//			waypoint1
		//			waypoint2
		//		RightLine
		//			waypoint1
		//			waypoint2
		// connectorB		<-- 1			(always no children)  
		// connectorC		<-- 2
		//		LeftLine (from C to D)
		//			waypoint1
		//			waypoint2
		//		RightLine
		//			waypoint1
		//			waypoint2
		// connectorD		<-- 3			(always no children)
		int nextIdx = NextConnectorIndex(transform.GetSiblingIndex());
		var connector = transform.parent.GetChild(nextIdx).GetComponent<Connector>();
		if(connector == null)
		{

		}
		return connector;
	}
	int NextConnectorIndex(int siblingIdx)
	{
		return siblingIdx + (((siblingIdx - 1) % 2 == 0) ? 1 : -1);
	}
	public void Colorize(in Material mat)
	{
		if (mat != blue)
			marked = true;
		GetComponent<MeshRenderer>().material = mat;
	}
	public void Hide()
	{
		marked = false;
		try
		{
			GetComponent<MeshRenderer>().material = blue;
		}
		catch
		{

		}
	}
	Transform PathRoot(out bool reverse)
	{
		int index = transform.GetSiblingIndex();
		reverse = (index - 1) % 2 == 1;
		return transform.parent.GetChild(reverse ? index - 1 : index);
	}
	public bool HasAlternativePath => TryGetAlternativePath(PathRoot(out _), out _, out _);
	static bool TryGetAlternativePath(Transform root, out Transform left, out Transform right)
	{
		left = root.Find("Center3");
		right = root.Find("Center4");
		// Check names, not child indices: loops and energy tunnels already use
		// a third child for their own special path.
		return left && right && left.childCount >= 2 && left.childCount == right.childCount;
	}
	public void Paths(out Vector3[] Lpath, out Vector3[] Rpath, bool alternative = false)
	{
		Transform root = PathRoot(out bool reverse);
		Transform left = root.Find("Center1") ?? root.GetChild(0);
		Transform right = root.Find("Center2") ?? root.GetChild(1);
		if (alternative && TryGetAlternativePath(root, out var alternateLeft, out var alternateRight))
		{
			left = alternateLeft;
			right = alternateRight;
		}
		if (tile.mirrored ^ reverse)
		{
			Rpath = ListPositions(left, reverse);
			Lpath = ListPositions(right, reverse);
		}
		else
		{
			Lpath = ListPositions(left, reverse);
			Rpath = ListPositions(right, reverse);
		}
	}
	public Vector3[] PathsExtra()
	{
		int idxWithPaths;
		bool reverse = (transform.GetSiblingIndex() - 1) % 2 == 1;
		if (reverse)
			idxWithPaths = transform.GetSiblingIndex() - 1;
		else
			idxWithPaths = transform.GetSiblingIndex();

		return ListPositions(transform.parent.GetChild(idxWithPaths).GetChild(2), reverse);
	}
	Vector3[] ListPositions(Transform node, bool reverse)
	{
		Vector3[] positions = new Vector3[node.childCount];
		for(int i=0; i<positions.Length; ++i)
		{
			positions[reverse ? positions.Length - 1 - i : i] = node.GetChild(i).position;
		}
		return positions;
	}
	private void OnDestroy()
	{ // restore turned off connections of other tiles when destroying this tile
		if(connection)
		{
			connection.GetComponent<Collider>().enabled = true;
			connection.SwitchEndingCollision(true);
		}
		if (trackCamera)
			trackCamera.SetMaterial(pink);
	}
	/// <summary>
	/// turns on/off collision of connector's tile's ending if tile has one
	/// </summary>
	void SwitchEndingCollision(bool enabled)
	{
		if (tile.Endings != null)
		{ 
			tile.Endings[transform.GetSiblingIndex() - 1].enabled = enabled;
		}
	}
	private void OnTriggerStay(Collider otherConnectorsCollider)
	{
		if(tile.panel.mode == EditorPanel.Mode.Build)
		{
			if (!tile.placed)
			{
				tile.panel.SetPlacedAnchor(otherConnectorsCollider.GetComponent<Connector>()); 
				SwitchEndingCollision(false);
			}
			else
			{
				Tile otherTile = otherConnectorsCollider.transform.GetParentComponent<Tile>();
				if (otherTile.placed)
				{ // both connectors are placed, disable other one
					otherConnectorsCollider.enabled = false;
					connection = otherConnectorsCollider.GetComponent<Connector>();
					SwitchEndingCollision(false);
				}
				else
				{
					tile.panel.SetFloatingConnector(otherConnectorsCollider.GetComponent<Connector>());
					SwitchEndingCollision(false);
				}
			}
		}
	}
	
	private void OnTriggerExit(Collider other)
	{
		if (tile.panel.mode == EditorPanel.Mode.Build)
		{
			if (!tile.placed)
			{
				tile.panel.SetPlacedAnchor(null);
				SwitchEndingCollision(true);
			}
			else
			{
				tile.panel.SetFloatingConnector(null);
				SwitchEndingCollision(true);
			}
		}
	}
}
