using RVP;
using UnityEngine;

public class TrailScaler : MonoBehaviour
{
	// Assigned only on the central prefab. The two independent side trails
	// embedded in each car still use their own TrailRenderers.
	[SerializeField] Shader speedShader;
	VehicleParent vp;
	TrailRenderer side;
	MeshRenderer tube;
	Mesh mesh;
	Material material;

	// retail_trail_profiles.cpp, profile 1, shape 2 (centimetres to metres).
	// The eighth segment is black at both ends and adds no light.
	static readonly float[] Width = { .4f, .5f, .5f, .4f, .3f, .2f, .1f, .1f };
	static readonly int[] Tint = { 0x102040, 0x80c0ff, 0x5080ff, 0x3060f0,
		0x1030d0, 0x1020b0, 0x101080, 0 };
	static readonly Vector3[] Shape = {
		new(-.25f, .12f), new(.25f, .12f), new(.5f, 0), new(-.5f, 0)
	};
	const int Head = 32;
	const float Tick = 1f / 60;
	const float Threshold = 66.666664f;
	Vector3[] history, vertices;
	Color[] colors;
	int cursor, count;
	float elapsed, remainder;
	Vector3 previous;

	void Start()
	{
		vp = transform.GetTopmostParentComponent<VehicleParent>();
		if (!speedShader)
		{
			side = GetComponent<TrailRenderer>();
			return;
		}

		tube = GetComponent<MeshRenderer>();
		tube.enabled = false;
		material = new Material(speedShader);
		tube.sharedMaterial = material;
		mesh = new Mesh { name = "SGP speed trail" };
		mesh.MarkDynamic();
		GetComponent<MeshFilter>().sharedMesh = mesh;
		history = new Vector3[16];
		vertices = new Vector3[Head + 4];
		colors = new Color[vertices.Length];
		var uv = new Vector2[vertices.Length];
		uv[Head] = new(-1, -1);
		uv[Head + 1] = new(1, -1);
		uv[Head + 2] = new(1, 1);
		uv[Head + 3] = new(-1, 1);
		var indices = new int[(7 * 4 + 1) * 6];
		int n = 0;
		void Quad(int a, int b, int c, int d)
		{
			indices[n++] = a; indices[n++] = b; indices[n++] = c;
			indices[n++] = a; indices[n++] = c; indices[n++] = d;
		}
		for (int i = 0; i < Head - 4; i++)
		{
			int next = i % 4 == 3 ? i - 3 : i + 1;
			Quad(i, next, next + 4, i + 4);
		}
		Quad(Head, Head + 1, Head + 2, Head + 3);
		mesh.vertices = vertices;
		mesh.uv = uv;
		mesh.triangles = indices;
	}

	void ResetTrail()
	{
		count = 0;
		remainder = 0;
		if (tube) tube.enabled = false;
	}

	void OnDisable()
	{
		ResetTrail();
		elapsed = 0;
		if (side) side.Clear();
	}

	void OnDestroy()
	{
		if (mesh) Destroy(mesh);
		if (material) Destroy(material);
	}

	void LateUpdate()
	{
		if (!vp) return;
		bool visible = vp.AerodynamicTrailVisible;
		if (side)
		{
			if (side.enabled != visible || side.emitting != visible)
			{
				side.enabled = side.emitting = visible;
				if (!visible) side.Clear();
			}
			return;
		}
		if (!tube) return;
		float dt = Time.deltaTime;
		elapsed += dt;
		float speed = vp.UsesRemoteWheelPresentation || vp.originalVehiclePhysics == null
			? vp.velMag / .6f : vp.originalVehiclePhysics.CurrentSourceSpeed;
		if (!visible || elapsed < 20 * Tick || speed < Threshold)
		{
			ResetTrail();
			return;
		}

		Vector3 anchor = transform.position;
		// Resample the displayed car pose at source tick intervals, including
		// multiple ticks per frame. Never bridge a respawn or a long pause.
		if (dt > 16 * Tick || Vector3.Distance(previous, anchor) > 3 + dt * vp.velMag * 2)
			ResetTrail();
		if (count == 0)
		{
			history[cursor] = anchor;
			count = 1;
		}
		else if (dt > 0)
		{
			remainder += dt;
			while (remainder >= Tick)
			{
				remainder -= Tick;
				cursor = (cursor + 1) & 15;
				history[cursor] = Vector3.Lerp(previous, anchor, 1 - remainder / dt);
				count = Mathf.Min(16, count + 1);
			}
		}
		previous = anchor;
		DrawTrail(anchor, Mathf.Clamp01((speed - Threshold) * .024f));
	}

	void DrawTrail(Vector3 anchor, float strength)
	{
		bool headOnly = F.I.gameMode == GameMode.Splitscreen;
		var local = transform.worldToLocalMatrix;
		var rotation = vp.transform.rotation;
		float alpha = strength * (128f / 255);
		for (int ring = 0; ring < Width.Length; ring++)
		{
			int age = Mathf.Min(2 * ring, count - 1);
			Vector3 center = anchor;
			if (age > 0 && !headOnly)
				center = Vector3.Lerp(history[(cursor - age) & 15],
					history[(cursor - age + 1) & 15], remainder / Tick);
			int rgb = Tint[ring];
			Color color = new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
			if (QualitySettings.activeColorSpace == ColorSpace.Linear) color = color.linear;
			color.a = headOnly ? 0 : alpha;
			for (int j = 0; j < 4; j++)
			{
				int i = ring * 4 + j;
				vertices[i] = local.MultiplyPoint3x4(center + rotation * Shape[j] * (Width[ring] * strength));
				colors[i] = color;
			}
		}
		Color glow = colors[4];
		glow.a = alpha;
		for (int i = Head; i < vertices.Length; i++) colors[i] = glow;
		mesh.vertices = vertices;
		mesh.colors = colors;
		mesh.RecalculateBounds();
		var bounds = mesh.bounds;
		bounds.Expand(.7f);
		mesh.bounds = bounds;
		tube.enabled = true;
	}
}
