using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

[Serializable]
public class TileSplineData
{
    // All values are relative to the tile root, so moving the tile keeps its shape.
    public Vector3 start, controlA, controlB, end;
    public Vector3 startUp, endUp;
}

// Created only on bent tiles. Resource meshes are never modified.
public sealed class TileSplineDeformer : MonoBehaviour
{
    public TileSplineData Data { get; private set; }
    readonly List<Mesh> ownedMeshes = new();
    const int FrameCount = 128;
    readonly Quaternion[] frames = new Quaternion[FrameCount + 1];
    Vector3 sourceStart;
    Quaternion sourceFrame, inverseSourceFrame;
    float sourceLength, endTwist;
    int strips;
    float surfaceCellSize;
    // Coarse geometry suits the retro track art; do not chase millimetre accuracy.
    const float SurfaceTolerance = .05f;
    const float MinAcrossCellSize = 2f;
    const float MaxCellSize = 10f;

    public static Vector3 Outward(Connector connector)
    {
        // Connector.up is the imported Blender Y axis; forward is its surface normal.
        Vector3 direction = connector.transform.up;
        Vector3 away = connector.transform.position - connector.Opposite().transform.position;
        return Vector3.Dot(direction, away) < 0 ? -direction : direction;
    }

    public bool Apply(TileSplineData data, out string error)
    {
        error = null;
        var tile = GetComponent<Tile>();
        if (Data != null) { error = "Spline: choose the element again before changing its curve."; return false; }
        if (!tile || tile.type != Tile.Type.Road || transform.childCount != 3 ||
            !transform.GetChild(1).TryGetComponent<Connector>(out var portA) ||
            !transform.GetChild(2).TryGetComponent<Connector>(out var portB))
        { error = "Spline: choose a road element with two connectors."; return false; }
        sourceStart = portA.transform.localPosition;
        Vector3 axis = portB.transform.localPosition - sourceStart;
        sourceLength = axis.magnitude;
        if (sourceLength < .01f || (data.end - data.start).sqrMagnitude < .0001f)
        { error = "Spline: connectors are too close together."; return false; }
        sourceFrame = Quaternion.LookRotation(axis, SafeUp(axis.normalized,
            transform.InverseTransformDirection(portA.transform.forward)));
        var filters = transform.GetChild(0).GetComponentsInChildren<MeshFilter>(true);
        foreach (var filter in filters)
            if (filter.sharedMesh && !filter.sharedMesh.isReadable)
            { error = "Spline: the element mesh requires Read/Write Enabled in its import settings."; return false; }

        inverseSourceFrame = Quaternion.Inverse(sourceFrame);
        Data = data;
        BuildFrames();
        ChooseSubdivision(filters);
        // Capture every path point before moving its parent connector.
        var nodes = new List<Transform>();
        var positions = new List<Vector3>();
        var rotations = new List<Quaternion>();
        for (int i = 1; i <= 2; i++)
            foreach (var node in transform.GetChild(i).GetComponentsInChildren<Transform>(true))
            {
                nodes.Add(node);
                positions.Add(transform.InverseTransformPoint(node.position));
                rotations.Add(Quaternion.Inverse(transform.rotation) * node.rotation);
            }
        foreach (var filter in filters)
        {
            if (!filter.sharedMesh) continue;
            Mesh mesh = BendMesh(filter.sharedMesh, filter.transform);
            ownedMeshes.Add(mesh);
            filter.sharedMesh = mesh;
            if (filter.TryGetComponent<MeshCollider>(out var collider))
            {
                collider.sharedMesh = null;
                collider.sharedMesh = mesh;
            }
        }
        for (int i = 0; i < nodes.Count; i++)
        {
            Vector3 position = Warp(positions[i], out Quaternion rotation);
            nodes[i].SetPositionAndRotation(transform.TransformPoint(position),
                transform.rotation * rotation * rotations[i]);
        }
        return true;
    }

    Vector3 Point(float t)
    {
        float u = 1 - t;
        return u * u * u * Data.start + 3 * u * u * t * Data.controlA +
            3 * u * t * t * Data.controlB + t * t * t * Data.end;
    }
    Vector3 Tangent(float t)
    {
        float u = 1 - t;
        Vector3 tangent = 3 * u * u * (Data.controlA - Data.start) +
            6 * u * t * (Data.controlB - Data.controlA) + 3 * t * t * (Data.end - Data.controlB);
        return tangent.sqrMagnitude > .000001f ? tangent.normalized : (Data.end - Data.start).normalized;
    }
    static Vector3 SafeUp(Vector3 tangent, Vector3 up)
    {
        up = Vector3.ProjectOnPlane(up, tangent);
        if (up.sqrMagnitude < .000001f)
            up = Vector3.ProjectOnPlane(Mathf.Abs(tangent.y) < .9f ? Vector3.up : Vector3.right, tangent);
        return up.normalized;
    }
    void BuildFrames()
    {
        Vector3 previousTangent = Tangent(0);
        frames[0] = Quaternion.LookRotation(previousTangent, SafeUp(previousTangent, Data.startUp));
        float length = 0;
        Vector3 previousPoint = Point(0);
        for (int i = 1; i <= FrameCount; i++)
        {
            float t = (float)i / FrameCount;
            Vector3 tangent = Tangent(t);
            frames[i] = Quaternion.FromToRotation(previousTangent, tangent) * frames[i - 1];
            Vector3 point = Point(t);
            length += Vector3.Distance(previousPoint, point);
            previousPoint = point;
            previousTangent = tangent;
        }
        endTwist = Vector3.SignedAngle(frames[FrameCount] * Vector3.up,
            SafeUp(previousTangent, Data.endUp), previousTangent);
        strips = Mathf.Clamp(Mathf.CeilToInt(length / MaxCellSize), 1, 1024);
    }
    Vector3 Warp(Vector3 position, out Quaternion rotation)
    {
        Vector3 section = inverseSourceFrame * (position - sourceStart);
        float t = Mathf.Clamp01(section.z / sourceLength);
        Quaternion frame = Frame(t);
        rotation = frame * inverseSourceFrame;
        // Geometry beyond the connector planes (e.g. end caps) keeps its overhang.
        return Point(t) + frame * new Vector3(section.x, section.y, section.z - t * sourceLength);
    }
    Quaternion Frame(float t)
    {
        float sample = t * FrameCount;
        int index = Mathf.Min((int)sample, FrameCount - 1);
        Quaternion frame = Quaternion.Slerp(frames[index], frames[index + 1], sample - index);
        Vector3 tangent = Tangent(t);
        frame = Quaternion.FromToRotation(frame * Vector3.forward, tangent) * frame;
        // Zero bank-change rate at either connector avoids a transverse kink at
        // the join. Apply analytically rather than interpolating baked twist samples.
        frame = Quaternion.AngleAxis(endTwist * Mathf.SmoothStep(0, 1, t), tangent) * frame;
        return frame;
    }

    void ChooseSubdivision(MeshFilter[] filters)
    {
        // Estimate curvature at the outside of the mesh, including raised barriers.
        // A wide, banked road needs more sections than a narrow, nearly straight one.
        float radius = 0;
        foreach (var filter in filters)
        {
            if (!filter.sharedMesh) continue;
            Matrix4x4 toSection = Matrix4x4.Rotate(inverseSourceFrame) *
                Matrix4x4.Translate(-sourceStart) * transform.worldToLocalMatrix *
                filter.transform.localToWorldMatrix;
            Bounds bounds = filter.sharedMesh.bounds;
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 point = bounds.center + Vector3.Scale(bounds.extents,
                    new Vector3((corner & 1) == 0 ? -1 : 1,
                        (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1));
                point = toSection.MultiplyPoint3x4(point);
                radius = Mathf.Max(radius, new Vector2(point.x, point.y).magnitude);
            }
        }
        float curvature = 0, frameRate = 0;
        Quaternion previousFrame = Frame(0);
        Quaternion currentFrame = Frame(1f / FrameCount);
        Vector3 previousPoint = Point(0), currentPoint = Point(1f / FrameCount);
        for (int i = 1; i < FrameCount; i++)
        {
            float t = (i + 1f) / FrameCount;
            Quaternion nextFrame = Frame(t);
            Vector3 nextPoint = Point(t);
            // Triangle error is bounded using centreline curvature plus frame curvature
            // times mesh radius. The mixed derivative also controls transverse spacing.
            Vector3 second = nextPoint - 2 * currentPoint + previousPoint;
            Vector3 secondRight = nextFrame * Vector3.right -
                2 * (currentFrame * Vector3.right) + previousFrame * Vector3.right;
            Vector3 secondUp = nextFrame * Vector3.up -
                2 * (currentFrame * Vector3.up) + previousFrame * Vector3.up;
            curvature = Mathf.Max(curvature, (second.magnitude + radius *
                (secondRight.magnitude + secondUp.magnitude)) * FrameCount * FrameCount);
            // Only changes of the transverse direction require cuts across the road.
            // Pitch alone leaves each cross-section parallel, even on a steep ramp.
            frameRate = Mathf.Max(frameRate,
                ((currentFrame * Vector3.right) - (previousFrame * Vector3.right)).magnitude * FrameCount);
            frameRate = Mathf.Max(frameRate,
                ((nextFrame * Vector3.right) - (currentFrame * Vector3.right)).magnitude * FrameCount);
            previousPoint = currentPoint; currentPoint = nextPoint;
            previousFrame = currentFrame; currentFrame = nextFrame;
        }
        strips = Mathf.Clamp(Mathf.Max(strips,
            Mathf.CeilToInt(Mathf.Sqrt(curvature / (8 * SurfaceTolerance)))), 1, 1024);
        surfaceCellSize = frameRate > .0001f
            ? Mathf.Clamp(4 * SurfaceTolerance * strips / frameRate, MinAcrossCellSize, MaxCellSize)
            : float.PositiveInfinity;
    }

    struct Vertex : IEquatable<Vertex>
    {
        public Vector3 position, normal;
        public Vector2 uv, uv2;
        public Color color;
        public bool Equals(Vertex other) => position.Equals(other.position) &&
            normal.Equals(other.normal) && uv.Equals(other.uv) &&
            uv2.Equals(other.uv2) && color.Equals(other.color);
        public override bool Equals(object obj) => obj is Vertex other && Equals(other);
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = position.GetHashCode();
                hash = hash * 397 ^ normal.GetHashCode();
                hash = hash * 397 ^ uv.GetHashCode();
                hash = hash * 397 ^ uv2.GetHashCode();
                return hash * 397 ^ color.GetHashCode();
            }
        }
        public static Vertex Lerp(Vertex a, Vertex b, float t) => new Vertex {
            position = Vector3.LerpUnclamped(a.position, b.position, t),
            normal = Vector3.LerpUnclamped(a.normal, b.normal, t),
            uv = Vector2.LerpUnclamped(a.uv, b.uv, t),
            uv2 = Vector2.LerpUnclamped(a.uv2, b.uv2, t),
            color = Color.LerpUnclamped(a.color, b.color, t)
        };
    }
    float Along(Vertex vertex) => Vector3.Dot(vertex.position - sourceStart, sourceFrame * Vector3.forward);
    float Across(Vertex vertex) => Vector3.Dot(vertex.position - sourceStart, sourceFrame * Vector3.right);
    void Clip(List<Vertex> input, List<Vertex> output, float plane, bool keepAbove, bool across = false)
    {
        output.Clear();
        if (input.Count == 0) return;
        Vertex previous = input[input.Count - 1];
        float previousDistance = (across ? Across(previous) : Along(previous)) - plane;
        bool previousInside = keepAbove ? previousDistance >= 0 : previousDistance <= 0;
        foreach (var current in input)
        {
            float distance = (across ? Across(current) : Along(current)) - plane;
            bool inside = keepAbove ? distance >= 0 : distance <= 0;
            if (inside != previousInside)
                output.Add(Vertex.Lerp(previous, current, previousDistance / (previousDistance - distance)));
            if (inside) output.Add(current);
            previous = current; previousDistance = distance; previousInside = inside;
        }
    }
    bool IsNearlyPlanar(List<Vertex> polygon, Vertex centre)
    {
        Vector3 origin = Warp(polygon[0].position, out _);
        Vector3 firstEdge = Warp(polygon[1].position, out _) - origin;
        Vector3 normal = Vector3.zero;
        for (int i = 2; i < polygon.Count; i++)
        {
            normal = Vector3.Cross(firstEdge, Warp(polygon[i].position, out _) - origin);
            if (normal.sqrMagnitude > 1e-12f) break;
        }
        if (normal.sqrMagnitude <= 1e-12f) return false;
        normal.Normalize();
        // Reserve half the surface tolerance for this triangulation simplification.
        float tolerance = SurfaceTolerance * .5f;
        if (Mathf.Abs(Vector3.Dot(Warp(centre.position, out _) - origin, normal)) > tolerance)
            return false;
        for (int i = 2; i < polygon.Count; i++)
            if (Mathf.Abs(Vector3.Dot(Warp(polygon[i].position, out _) - origin, normal)) > tolerance)
                return false;
        return true;
    }

    Mesh BendMesh(Mesh original, Transform meshTransform)
    {
        Matrix4x4 toRoot = transform.worldToLocalMatrix * meshTransform.localToWorldMatrix;
        Matrix4x4 fromRoot = toRoot.inverse;
        Matrix4x4 normalToRoot = fromRoot.transpose;
        var vertices = original.vertices;
        var normals = original.normals;
        var uv = original.uv;
        var uv2 = original.uv2;
        var colors = original.colors;
        var inputVertices = new Vertex[vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
            inputVertices[i] = new Vertex {
                position = toRoot.MultiplyPoint3x4(vertices[i]),
                normal = normalToRoot.MultiplyVector(normals.Length == vertices.Length ? normals[i] : Vector3.up).normalized,
                uv = uv.Length == vertices.Length ? uv[i] : Vector2.zero,
                uv2 = uv2.Length == vertices.Length ? uv2[i] : Vector2.zero,
                color = colors.Length == vertices.Length ? colors[i] : Color.white
            };
        var vertexIndices = new Dictionary<Vertex, int>();
        Matrix4x4 normalFromRoot = toRoot.transpose;
        var outputPositions = new List<Vector3>();
        var outputNormals = new List<Vector3>();
        var outputUV = new List<Vector2>();
        var outputUV2 = new List<Vector2>();
        var outputColors = new List<Color>();
        var submeshes = new List<int>[original.subMeshCount];
        var triangle = new List<Vertex>(3);
        var firstClip = new List<Vertex>(6);
        var secondClip = new List<Vertex>(6);
        var thirdClip = new List<Vertex>(8);
        var cell = new List<Vertex>(8);
        float step = sourceLength / strips;
        for (int sub = 0; sub < submeshes.Length; sub++)
        {
            var indices = original.GetTriangles(sub);
            submeshes[sub] = new List<int>();
            for (int i = 0; i < indices.Length; i += 3)
            {
                triangle.Clear();
                triangle.Add(inputVertices[indices[i]]);
                triangle.Add(inputVertices[indices[i + 1]]);
                triangle.Add(inputVertices[indices[i + 2]]);
                float min = Mathf.Min(Along(triangle[0]), Mathf.Min(Along(triangle[1]), Along(triangle[2])));
                float max = Mathf.Max(Along(triangle[0]), Mathf.Max(Along(triangle[1]), Along(triangle[2])));
                int first = Mathf.Clamp(Mathf.FloorToInt(min / step), 0, strips - 1);
                int last = Mathf.Clamp(Mathf.FloorToInt(max / step), 0, strips - 1);
                for (int strip = first; strip <= last; strip++)
                {
                    Clip(triangle, firstClip, strip == 0 ? float.NegativeInfinity : strip * step, true);
                    Clip(firstClip, secondClip, strip == strips - 1 ? float.PositiveInfinity : (strip + 1) * step, false);
                    if (secondClip.Count < 3) continue;
                    // Longitudinal strips alone leave road-width triangles. A twisted
                    // road is a saddle surface: those diagonals create false bumps.
                    // Clip into the same transverse grid on both halves of the road.
                    float minAcross = float.PositiveInfinity, maxAcross = float.NegativeInfinity;
                    foreach (var vertex in secondClip)
                    {
                        float across = Across(vertex);
                        minAcross = Mathf.Min(minAcross, across);
                        maxAcross = Mathf.Max(maxAcross, across);
                    }
                    bool cutAcross = !float.IsPositiveInfinity(surfaceCellSize);
                    int firstColumn = cutAcross ? Mathf.FloorToInt(minAcross / surfaceCellSize) : 0;
                    int lastColumn = cutAcross ? Mathf.FloorToInt(maxAcross / surfaceCellSize) : 0;
                    for (int column = firstColumn; column <= lastColumn; column++)
                    {
                        if (cutAcross)
                        {
                            Clip(secondClip, thirdClip, column * surfaceCellSize, true, true);
                            Clip(thirdClip, cell, (column + 1) * surfaceCellSize, false, true);
                        }
                        else
                        {
                            cell.Clear();
                            cell.AddRange(secondClip);
                        }
                        if (cell.Count < 3) continue;
                        // A triangular cell already has its minimal triangulation.
                        if (cell.Count == 3)
                        {
                            if (Vector3.Cross(cell[1].position - cell[0].position,
                                cell[2].position - cell[0].position).sqrMagnitude >= 1e-12f)
                            { AddVertex(cell[0]); AddVertex(cell[1]); AddVertex(cell[2]); }
                            continue;
                        }
                        // Sample the centre too, avoiding one privileged diagonal across
                        // a non-planar cell. UVs, hard edges and material boundaries survive.
                        Vertex centre = cell[0];
                        for (int k = 1; k < cell.Count; k++)
                            centre = Vertex.Lerp(centre, cell[k], 1f / (k + 1));
                        // Flat cells need no extra centre vertex. Keep the centre fan
                        // only where bending really makes the polygon non-planar.
                        if (IsNearlyPlanar(cell, centre))
                        {
                            for (int k = 1; k < cell.Count - 1; k++)
                            {
                                if (Vector3.Cross(cell[k].position - cell[0].position,
                                    cell[k + 1].position - cell[0].position).sqrMagnitude < 1e-12f) continue;
                                AddVertex(cell[0]); AddVertex(cell[k]); AddVertex(cell[k + 1]);
                            }
                            continue;
                        }
                        for (int k = 0; k < cell.Count; k++)
                        {
                            Vertex a = cell[k], b = cell[(k + 1) % cell.Count];
                            if (Vector3.Cross(a.position - centre.position,
                                b.position - centre.position).sqrMagnitude < 1e-12f) continue;
                            AddVertex(centre); AddVertex(a); AddVertex(b);
                        }
                    }
                }
            }
            void AddVertex(Vertex vertex)
            {
                // Include every attribute in the key: UV seams and hard normals stay split.
                if (vertexIndices.TryGetValue(vertex, out int existing))
                {
                    submeshes[sub].Add(existing);
                    return;
                }
                int index = outputPositions.Count;
                vertexIndices.Add(vertex, index);
                submeshes[sub].Add(index);
                outputPositions.Add(fromRoot.MultiplyPoint3x4(Warp(vertex.position, out var rotation)));
                outputNormals.Add(normalFromRoot.MultiplyVector(rotation * vertex.normal).normalized);
                outputUV.Add(vertex.uv); outputUV2.Add(vertex.uv2); outputColors.Add(vertex.color);
            }
        }
        var mesh = new Mesh { name = original.name + " (Spline)", indexFormat = IndexFormat.UInt32 };
        mesh.SetVertices(outputPositions); mesh.SetNormals(outputNormals);
        mesh.SetUVs(0, outputUV); mesh.SetUVs(1, outputUV2);
        if (colors.Length == vertices.Length) mesh.SetColors(outputColors);
        mesh.subMeshCount = submeshes.Length;
        for (int i = 0; i < submeshes.Length; i++) mesh.SetTriangles(submeshes[i], i);
        mesh.RecalculateBounds(); mesh.RecalculateTangents();
        return mesh;
    }
    void OnDestroy()
    {
        foreach (var mesh in ownedMeshes) if (mesh) Destroy(mesh);
    }
}
