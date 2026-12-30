using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

[DisallowMultipleComponent, RequireComponent(typeof(Camera))]
public sealed class DistantBackgroundBlur : MonoBehaviour
{
    const CameraEvent Stage = CameraEvent.BeforeImageEffectsOpaque;
    static readonly int Mask = Shader.PropertyToID("_SGPRBackgroundMask");
    static readonly int Blur = Shader.PropertyToID("_SGPRSoftBackground");
    static readonly int Source = Shader.PropertyToID("_SGPRSharpScene");
    static readonly List<(MeshRenderer renderer, int count, int pass)> background = new();
    readonly Plane[] planes = new Plane[6];
    Camera view;
    Material material;
    CommandBuffer buffer;

    // Only the two environment roots qualify. Track pieces, vehicles and UI
    // are never selected, even when they are further away than a building.
    public static void SetEnvironment(GameObject scenery, GameObject sky)
    {
        background.Clear();
        Register(scenery, false);
        Register(sky, true);
    }

    static void Register(GameObject root, bool sky)
    {
        if (!root) return;
        foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (!renderer.TryGetComponent<MeshFilter>(out var filter) || !filter.sharedMesh) continue;
            var mat = renderer.sharedMaterial;
            if (!mat || mat.renderQueue > 2500) continue;
            int pass = sky ? 1 : 0;
            if (sky && mat.HasProperty("_Moonlit") && mat.GetFloat("_Moonlit") > 0.5f) pass = 2;
            background.Add((renderer, filter.sharedMesh.subMeshCount, pass));
        }
    }

    void OnEnable()
    {
        view = GetComponent<Camera>();
        var shader = Resources.Load<Shader>("DistantBackgroundBlur");
        if (!shader || !shader.isSupported) return;
        material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        buffer = new CommandBuffer { name = "SGPR distant scenery" };
        view.AddCommandBuffer(Stage, buffer);
    }

    void OnPreCull()
    {
        if (buffer == null) return;
        buffer.Clear();
        if (RaceGraphics.Current != RaceQuality.High || background.Count == 0) return;
        GeometryUtility.CalculateFrustumPlanes(view, planes);
        var target = BuiltinRenderTextureType.CameraTarget;
        buffer.GetTemporaryRT(Mask, -1, -1, 0, FilterMode.Point, RenderTextureFormat.R8, RenderTextureReadWrite.Linear);
        buffer.SetRenderTarget(Mask, target);
        buffer.ClearRenderTarget(false, true, Color.clear);
        foreach (var item in background)
        {
            var r = item.renderer;
            if (!r || !r.enabled || !r.gameObject.activeInHierarchy ||
                (view.cullingMask & (1 << r.gameObject.layer)) == 0 ||
                !GeometryUtility.TestPlanesAABB(planes, r.bounds)) continue;
            for (int i = 0; i < item.count; i++)
                buffer.DrawRenderer(r, material, i, item.pass);
        }
        buffer.GetTemporaryRT(Source, -1, -1, 0, FilterMode.Point, RenderTextureFormat.DefaultHDR);
        buffer.Blit(target, Source);
        buffer.GetTemporaryRT(Blur, -2, -2, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf);
        buffer.Blit(Source, Blur, material, 3);
        buffer.Blit(Source, target, material, 4);
        buffer.ReleaseTemporaryRT(Blur);
        buffer.ReleaseTemporaryRT(Source);
        buffer.ReleaseTemporaryRT(Mask);
    }

    void OnDisable()
    {
        if (buffer != null)
        {
            if (view) view.RemoveCommandBuffer(Stage, buffer);
            buffer.Release();
            buffer = null;
        }
        if (material) Destroy(material);
    }
}
