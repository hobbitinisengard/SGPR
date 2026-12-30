using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class EnvironmentBakedLighting : MonoBehaviour
{
    EnvironmentNightLightingData data;
    string country;
    bool nightLoaded;
    public bool HasDaytimeLamps => country == nameof(Envir.GER) || country == nameof(Envir.FRA);
    LightmapData[] previousMaps;
    LightmapsMode previousMode;
    LightProbes previousProbes;
    LightProbes indoorProbes;

    // Geometry can be edited after baking, including roads below the original
    // terrain or near the roof. Occluded probes must not switch a car's fill off.
    // Keep a constant diffuse floor and only a bounded hint of lamp direction.
    static LightProbes CarLighting(LightProbes source, bool night)
    {
        var copy = Instantiate(source);
        var samples = copy.bakedProbes;
        var fill = new UnityEngine.Rendering.SphericalHarmonicsL2();
        fill.AddAmbientLight(new Color(1f, .98f, .94f) * (night ? .32f : .45f));
        for (int i = 0; i < samples.Length; i++)
        {
            var sh = samples[i];
            for (int c = 0; c < 3; c++)
            {
                float direction = 0f;
                for (int k = 1; k < 9; k++) direction += Mathf.Abs(sh[c, k]);
                float gain = direction > 0f ? Mathf.Min(1f, fill[c, 0] * .08f / direction) : 0f;
                sh[c, 0] = fill[c, 0];
                for (int k = 1; k < 9; k++) sh[c, k] *= gain;
            }
            samples[i] = sh;
        }
        copy.bakedProbes = samples;
        return copy;
    }

    public static void ApplyAmbient(bool night)
    {
        RenderSettings.ambientIntensity = night ? .25f : 1f;
        if (night)
        {
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color32(100, 98, 86, 255);
            return;
        }
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color32(165, 171, 177, 255);
        RenderSettings.ambientEquatorColor = new Color32(160, 157, 151, 255);
        RenderSettings.ambientGroundColor = new Color32(132, 119, 104, 255);
    }
    static EnvironmentBakedLighting active;
    bool missingDataReported;
    Terrain floor;
    readonly List<Vector3> roadVertices = new();
    readonly List<Vector2> roadUVs = new();
    readonly List<Binding> bindings = new();
    readonly Dictionary<MeshRenderer, (UnityEngine.Rendering.LightProbeUsage usage, Transform anchor)> vehicleBindings = new();

    // All parts sample the same stable point; rotating wheel bounds and legacy
    // body renderers with probes disabled must not select different lighting.
    public static void BindVehicle(Transform vehicle)
    {
        if (!active || !active.HasDaytimeLamps || !active.indoorProbes) return;
        foreach (var renderer in vehicle.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (!active.vehicleBindings.ContainsKey(renderer))
                active.vehicleBindings.Add(renderer, (renderer.lightProbeUsage, renderer.probeAnchor));
            renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.BlendProbes;
            renderer.probeAnchor = vehicle;
        }
    }

    struct Binding
    {
        public Renderer renderer;
        public Terrain terrain;
        public int oldIndex;
        public Vector4 oldOffset;
        public EnvironmentNightLightingData.Surface surface;
    }

    public static void Attach(GameObject environment, string country)
    {
        var lighting = environment.AddComponent<EnvironmentBakedLighting>();
        lighting.country = country;
        foreach (var light in environment.GetComponentsInChildren<Light>(true))
            light.enabled = false;
    }
    public void SetNight(bool night)
    {
        if (!night && !HasDaytimeLamps) { Restore(); return; }
        if (active == this && nightLoaded == night) return;
        // Load just the selected time of day, not both sets on every device.
        string path = "envirs/Lighting/" + country + (night ? "_Night" : "_Day");
        var selected = Resources.Load<EnvironmentNightLightingData>(path);
        if (active) active.Restore();
        if (!selected || selected.lightmaps.Length == 0)
        {
            if (!missingDataReported)
                Debug.LogWarning("Missing baked lighting at " + path, this);
            missingDataReported = true;
            return;
        }
        data = selected;
        nightLoaded = night;
        previousMaps = LightmapSettings.lightmaps;
        previousMode = LightmapSettings.lightmapsMode;
        var maps = new LightmapData[previousMaps.Length + data.lightmaps.Length];
        previousMaps.CopyTo(maps, 0);
        for (int i = 0; i < data.lightmaps.Length; i++)
            maps[previousMaps.Length + i] = new LightmapData { lightmapColor = data.lightmaps[i] };
        LightmapSettings.lightmapsMode = LightmapsMode.NonDirectional;
        LightmapSettings.lightmaps = maps;
        if (data.carProbes)
        {
            previousProbes = LightmapSettings.lightProbes;
            indoorProbes = CarLighting(data.carProbes, night);
            LightmapSettings.lightProbes = indoorProbes;
        }
        active = this;
        foreach (var surface in data.surfaces)
        {
            if (surface.lightmap < 0 || surface.lightmap >= data.lightmaps.Length) continue;
            Transform target = Resolve(transform, surface.path);
            if (!target) continue;
            var binding = new Binding { surface = surface };
            int index = previousMaps.Length + surface.lightmap;
            if (surface.terrain)
            {
                binding.terrain = target.GetComponent<Terrain>();
                if (!binding.terrain) continue;
                binding.oldIndex = binding.terrain.lightmapIndex;
                binding.oldOffset = binding.terrain.lightmapScaleOffset;
                binding.terrain.lightmapIndex = index;
                if (HasDaytimeLamps) floor = binding.terrain;
                binding.terrain.lightmapScaleOffset = surface.scaleOffset;
            }
            else
            {
                binding.renderer = target.GetComponent<MeshRenderer>();
                if (!binding.renderer) continue;
                binding.oldIndex = binding.renderer.lightmapIndex;
                binding.oldOffset = binding.renderer.lightmapScaleOffset;
                binding.renderer.lightmapIndex = index;
                binding.renderer.lightmapScaleOffset = surface.scaleOffset;
            }
            bindings.Add(binding);
        }
        foreach (var vehicle in FindObjectsByType<RVP.VehicleParent>()) BindVehicle(vehicle.transform);
    }
    // Road tiles are assembled after the bake. Project their world XZ onto
    // the floor atlas, leaving the painted UVs and collision geometry intact.
    public static void BindRoad(MeshCollider road, bool updateUVs)
    {
        if (!active || !active.floor || !road || !road.TryGetComponent<MeshRenderer>(out var renderer)) return;
        var terrain = active.floor;
        if (updateUVs)
        {
            if (!road.TryGetComponent<MeshFilter>(out var filter) || !filter.sharedMesh || !filter.sharedMesh.isReadable)
                return;
            // AdjustScale/MirrorTile already use a per-tile mesh instance.
            var mesh = filter.mesh;
            var size = terrain.terrainData.size;
            var toFloor = Matrix4x4.Translate(-terrain.GetPosition()) * filter.transform.localToWorldMatrix;
            mesh.GetVertices(active.roadVertices);
            active.roadUVs.Clear();
            foreach (var vertex in active.roadVertices)
            {
                var point = toFloor.MultiplyPoint3x4(vertex);
                active.roadUVs.Add(new Vector2(Mathf.Clamp01(point.x / size.x), Mathf.Clamp01(point.z / size.z)));
            }
            mesh.SetUVs(1, active.roadUVs);
        }
        renderer.lightmapIndex = terrain.lightmapIndex;
        renderer.lightmapScaleOffset = terrain.lightmapScaleOffset;
    }

    void Restore()
    {
        floor = null;
        foreach (var binding in vehicleBindings)
            if (binding.Key)
            {
                binding.Key.lightProbeUsage = binding.Value.usage;
                binding.Key.probeAnchor = binding.Value.anchor;
            }
        vehicleBindings.Clear();
        foreach (var binding in bindings)
        {
            if (binding.renderer)
            {
                binding.renderer.lightmapIndex = binding.oldIndex;
                binding.renderer.lightmapScaleOffset = binding.oldOffset;
            }
            if (binding.terrain)
            {
                binding.terrain.lightmapIndex = binding.oldIndex;
                binding.terrain.lightmapScaleOffset = binding.oldOffset;
            }
        }
        bindings.Clear();
        if (active == this && data && data.carProbes) LightmapSettings.lightProbes = previousProbes;
        if (indoorProbes)
        {
            if (Application.isPlaying) Destroy(indoorProbes);
            else DestroyImmediate(indoorProbes);
            indoorProbes = null;
        }
        previousProbes = null;
        data = null;
        if (active != this) return;
        LightmapSettings.lightmaps = previousMaps;
        LightmapSettings.lightmapsMode = previousMode;
        previousMaps = null;
        active = null;
    }
    static Transform Resolve(Transform root, string path)
    {
        if (string.IsNullOrEmpty(path)) return root;
        foreach (string segment in path.Split('/'))
        {
            if (!int.TryParse(segment, out int index) || index < 0 || index >= root.childCount) return null;
            root = root.GetChild(index);
        }
        return root;
    }
    void OnDisable() => Restore();
}
