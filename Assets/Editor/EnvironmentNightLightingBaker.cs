using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

// Baking is explicit: never start expensive GI work on script import or Play Mode.
public static class EnvironmentNightLightingBaker
{
    const string Prefabs = "Assets/Resources/envirs/";
    const string DataFolder = Prefabs + "Lighting";
    const string SceneFolder = "Assets/EnvironmentLightingBakeScenes";
    static readonly string[] Countries = { "ENG", "FRA", "GER", "ITA", "JAP", "MEX", "SPN", "USA" };
    static Queue<(string country, bool day)> pending;
    static SceneSetup[] oldScenes;
    static GameObject current;
    static string country;
    static bool daylight;
    static string BakeName => country + (daylight ? "_Day" : "_Night");

    [MenuItem("Tools/Environment lighting/Prepare night prefabs")]
    public static void PrepareAll() => PrepareCountries(Countries);

    static void PrepareCountries(IEnumerable<string> countries)
    {
        foreach (string name in countries)
        {
            string path = Prefabs + name + ".prefab";
            PrepareImportedUVs(AssetDatabase.LoadAssetAtPath<GameObject>(path));
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                Prepare(root);
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
        AssetDatabase.SaveAssets();
        Debug.Log("Night environment prefabs prepared. Use Tools/Environment lighting/Bake all night environments to generate lightmaps.");
    }
    static void Prepare(GameObject root)
    {
        foreach (var light in root.GetComponentsInChildren<Light>(true))
            light.lightmapBakeType = LightmapBakeType.Baked;
        foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            var filter = renderer.GetComponent<MeshFilter>();
            if (!filter || !filter.sharedMesh) continue;
            // Animated decoration must stay dynamic.
            if (renderer.GetComponentInParent<Animator>() || renderer.GetComponentInParent<Animation>()) continue;
            GameObjectUtility.SetStaticEditorFlags(renderer.gameObject,
                GameObjectUtility.GetStaticEditorFlags(renderer.gameObject) | StaticEditorFlags.ContributeGI);
            renderer.receiveGI = ReceiveGI.Lightmaps;
            renderer.scaleInLightmap = .25f;
        }
        foreach (var terrain in root.GetComponentsInChildren<Terrain>(true))
        {
            GameObjectUtility.SetStaticEditorFlags(terrain.gameObject,
                GameObjectUtility.GetStaticEditorFlags(terrain.gameObject) | StaticEditorFlags.ContributeGI);
            // Terrain exposes its GI mode through serialized properties, unlike MeshRenderer.
            var terrainSettings = new SerializedObject(terrain);
            var receiveGI = terrainSettings.FindProperty("m_ReceiveGI");
            if (receiveGI != null) receiveGI.intValue = (int)ReceiveGI.Lightmaps;
            terrainSettings.ApplyModifiedPropertiesWithoutUndo();
        }
    }
    static void PrepareImportedUVs(GameObject prefab)
    {
        var paths = new HashSet<string>();
        foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>(true))
            if (filter.sharedMesh) paths.Add(AssetDatabase.GetAssetPath(filter.sharedMesh));
        // Reimport before opening prefab contents: reimports can invalidate model instances.
        foreach (string path in paths)
            if (AssetImporter.GetAtPath(path) is ModelImporter importer && !importer.generateSecondaryUV)
            {
                importer.generateSecondaryUV = true;
                importer.SaveAndReimport();
            }
    }
    [MenuItem("Tools/Environment lighting/Bake all night environments")]
    public static void BakeAll() => BakeCountries(Countries);

    [MenuItem("Tools/Environment lighting/Bake Germany night environment")]
    public static void BakeGermany() => BakeCountries(new[] { "GER" });

    [MenuItem("Tools/Environment lighting/Bake France night environment")]
    public static void BakeFranceNight() => BakeCountries(new[] { "FRA" }, prepare: false);

    [MenuItem("Tools/Environment lighting/Bake German and French daylight")]
    public static void BakeDaylight() => BakeCountries(new[] { "GER", "FRA" }, true);

    [MenuItem("Tools/Environment lighting/Bake France daylight")]
    public static void BakeFranceDaylight() => BakeCountries(new[] { "FRA" }, true);

    [MenuItem("Tools/Environment lighting/Bake Germany daylight")]
    public static void BakeGermanyDaylight() => BakeCountries(new[] { "GER" }, true);

    [MenuItem("Tools/Environment lighting/Bake indoor environments and USA night")]
    public static void BakeIndoorAndParking() => BakeCountries(new[] { "USA", "GER", "FRA" }, prepare: false, includeDay: true);

    [MenuItem("Tools/Environment lighting/Bake France day and night")]
    public static void BakeFranceBoth() => BakeCountries(new[] { "FRA" }, prepare: false, includeDay: true);

    [MenuItem("Tools/Environment lighting/Bake France and Germany day and night")]
    public static void BakeFranceGermanyBoth() => BakeCountries(new[] { "FRA", "GER" }, prepare: false, includeDay: true);

    static void BakeCountries(string[] countries, bool day = false, bool prepare = true, bool includeDay = false)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || Lightmapping.isRunning || pending != null)
        {
            Debug.LogWarning("Stop Play Mode or the current lighting bake first.");
            return;
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        daylight = day;
        // Day and night share the same prepared UVs and static geometry.
        if (!daylight && prepare) PrepareCountries(countries);
        Directory.CreateDirectory(DataFolder);
        Directory.CreateDirectory(SceneFolder);
        AssetDatabase.Refresh();
        oldScenes = EditorSceneManager.GetSceneManagerSetup();
        pending = new Queue<(string, bool)>();
        foreach (var name in countries)
        {
            pending.Enqueue((name, day));
            if (includeDay && name != "USA") pending.Enqueue((name, true));
        }
        Lightmapping.bakeCompleted += Completed;
        Lightmapping.bakeCancelled += Cancelled;
        Next();
    }
    static void Next()
    {
        if (pending == null) return;
        try
        {
            if (pending.Count == 0) { Finish(); return; }
            (country, daylight) = pending.Dequeue();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            current = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(Prefabs + country + ".prefab"));
            // Keep the bake independent of any scene lighting overrides.
            foreach (var lamp in current.GetComponentsInChildren<Light>(true))
                lamp.lightmapBakeType = LightmapBakeType.Baked;
            var lights = current.transform.Find("Lights");
            if (lights) lights.gameObject.SetActive(true);
            EnvironmentBakedLighting.ApplyAmbient(!daylight);
            if (country == "GER" || country == "FRA") AddCarProbes();
            if (country == "FRA")
            {
                // The closed roof blocks sky lighting. Bake a broad diffuse fill
                // into both the floor atlas and probes, never the runtime prefab.
                var fill = new GameObject("Hall bounce (bake only)").AddComponent<Light>();
                fill.type = LightType.Directional;
                fill.lightmapBakeType = LightmapBakeType.Baked;
                fill.shadows = LightShadows.None;
                fill.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                fill.color = new Color32(255, 249, 239, 255);
                fill.intensity = daylight ? .55f : .36f;
            }
            var settings = new LightingSettings
            {
                bakedGI = true,
                realtimeGI = false,
                directionalityMode = LightmapsMode.NonDirectional,
                lightmapResolution = 2,
                lightmapMaxSize = 2048,
                directSampleCount = 32,
                indirectSampleCount = 64
            };
            string settingsPath = SceneFolder + "/" + BakeName + ".lighting";
            var existing = AssetDatabase.LoadAssetAtPath<LightingSettings>(settingsPath);
            if (existing)
            {
                EditorUtility.CopySerialized(settings, existing);
                UnityEngine.Object.DestroyImmediate(settings);
                settings = existing;
            }
            else AssetDatabase.CreateAsset(settings, settingsPath);
            Lightmapping.lightingSettings = settings;
            EditorSceneManager.SaveScene(scene, SceneFolder + "/" + BakeName + ".unity");
            Debug.Log("Baking environment: " + BakeName);
            if (!Lightmapping.BakeAsync()) throw new InvalidOperationException("Unity could not start the lightmap bake.");
        }
        catch (Exception exception) { Debug.LogException(exception); Finish(); }
    }
    static void AddCarProbes()
    {
        var floor = current.GetComponentInChildren<Terrain>();
        var size = 2*floor.terrainData.size;
        var origin = floor.GetPosition();
        const float margin = 20f;
        int nx = Mathf.CeilToInt((size.x + 2f * margin) / 20f), nz = Mathf.CeilToInt((size.z + 2f * margin) / 20f);
        var points = new List<Vector3>();
        // Cover the editor's entire terrain height range, plus the hall roof.
        // Never tie the grid to the current heightmap: users can reshape it later.
        // Pad the hull so edge-of-terrain cars never fall back to sky ambient.
        float bottom = origin.y - margin;
        float top = origin.y + size.y + margin;
        foreach (var renderer in current.GetComponentsInChildren<MeshRenderer>())
        {
            var bounds = renderer.bounds;
            // Ignore distant scenery (for example FRA's sea) outside the arena.
            if (bounds.max.x < origin.x || bounds.min.x > origin.x + size.x ||
                bounds.max.z < origin.z || bounds.min.z > origin.z + size.z) continue;
            top = Mathf.Max(top, bounds.max.y + margin);
        }
        int ny = Mathf.CeilToInt((top - bottom) / 20f);
        for (int z = 0; z <= nz; ++z)
        for (int x = 0; x <= nx; ++x)
        for (int y = 0; y <= ny; ++y)
            points.Add(new Vector3(origin.x - margin + (size.x + 2f * margin) * x / nx,
                Mathf.Lerp(bottom, top, (float)y / ny), origin.z - margin + (size.z + 2f * margin) * z / nz));
        new GameObject("Car probes").AddComponent<LightProbeGroup>().probePositions = points.ToArray();
    }

    static string ObjectPath(Transform target)
    {
        var parts = new List<string>();
        while (target != current.transform)
        {
            parts.Add(target.GetSiblingIndex().ToString());
            target = target.parent;
        }
        parts.Reverse();
        return string.Join("/", parts);
    }
    static void Completed()
    {
        if (pending == null || !current) return;
        try
        {
            var maps = LightmapSettings.lightmaps;
            if (maps.Length == 0) throw new InvalidOperationException("Bake produced no lightmaps for " + country);
            var surfaces = new List<EnvironmentNightLightingData.Surface>();
            foreach (var renderer in current.GetComponentsInChildren<MeshRenderer>(true))
                if (renderer.lightmapIndex >= 0 && renderer.lightmapIndex < maps.Length)
                    surfaces.Add(new EnvironmentNightLightingData.Surface { path = ObjectPath(renderer.transform),
                        lightmap = renderer.lightmapIndex, scaleOffset = renderer.lightmapScaleOffset });
            foreach (var terrain in current.GetComponentsInChildren<Terrain>(true))
            {
                if (!terrain.enabled || !terrain.gameObject.activeInHierarchy || !terrain.terrainData) continue;
                if (terrain.lightmapIndex < 0 || terrain.lightmapIndex >= maps.Length)
                    throw new InvalidOperationException("Bake omitted terrain '" + terrain.name +
                        "' in " + country + ". Check that its material uses a terrain shader. Previous runtime data was preserved.");
                surfaces.Add(new EnvironmentNightLightingData.Surface { path = ObjectPath(terrain.transform), terrain = true,
                    lightmap = terrain.lightmapIndex, scaleOffset = terrain.lightmapScaleOffset });
            }
            if (surfaces.Count == 0 || Array.Exists(maps, m => m == null || !m.lightmapColor))
                throw new InvalidOperationException("Incomplete lightmap data for " + BakeName);
            string path = DataFolder + "/" + BakeName + ".asset";
            var data = AssetDatabase.LoadAssetAtPath<EnvironmentNightLightingData>(path);
            if (!data)
            {
                data = ScriptableObject.CreateInstance<EnvironmentNightLightingData>();
                AssetDatabase.CreateAsset(data, path);
            }
            var probes = LightProbes.GetSharedLightProbesForScene(SceneManager.GetActiveScene());
            if ((country == "GER" || country == "FRA") && (!probes || probes.count == 0 || !EditorUtility.IsPersistent(probes)))
                throw new InvalidOperationException("No persistent baked car probes in " + BakeName);
            data.carProbes = probes && probes.count > 0 ? probes : null;
            data.lightmaps = Array.ConvertAll(maps, map => map.lightmapColor);
            data.surfaces = surfaces.ToArray();
            EditorUtility.SetDirty(data);
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
            AssetDatabase.SaveAssets();
            // Leave Unity's bake callback before loading the next scene.
            EditorApplication.update += AdvanceWhenReady;
        }
        catch (Exception exception) { Debug.LogException(exception); Finish(); }
    }
    static void AdvanceWhenReady()
    {
        if (Lightmapping.isRunning || EditorApplication.isCompiling) return;
        EditorApplication.update -= AdvanceWhenReady;
        Next();
    }
    static void Cancelled()
    {
        Debug.LogWarning("Environment bake cancelled; remaining environments have not been baked.");
        Finish();
    }
    static void Finish()
    {
        Lightmapping.bakeCompleted -= Completed;
        Lightmapping.bakeCancelled -= Cancelled;
        EditorApplication.update -= AdvanceWhenReady;
        pending = null;
        current = null;
        if (oldScenes != null) EditorSceneManager.RestoreSceneManagerSetup(oldScenes);
        oldScenes = null;
        Debug.Log("Environment baking finished. Generated data is in Resources/envirs/Lighting.");
    }
}
