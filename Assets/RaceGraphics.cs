using UnityEngine;
using UnityEngine.Rendering.PostProcessing;

// Values are persisted in userdata.json.
public enum RaceQuality { Low = 0, Medium = 1, High = 2 }

public static class RaceGraphics
{
    public static RaceQuality Current { get; private set; } = RaceQuality.High;

    public static RaceQuality Validate(RaceQuality quality)
    {
        if ((uint)quality <= (uint)RaceQuality.High) return quality;
        return Application.platform == RuntimePlatform.Android ? RaceQuality.Low : RaceQuality.High;
    }

    public static void Apply(RaceQuality quality)
    {
        Current = Validate(quality);
        bool high = Current == RaceQuality.High;
        bool low = Current == RaceQuality.Low;
        QualitySettings.pixelLightCount = high ? 4 : low ? 1 : 2;
        QualitySettings.shadows = high ? ShadowQuality.All :
            low ? ShadowQuality.Disable : ShadowQuality.HardOnly;
        QualitySettings.shadowResolution = high ? ShadowResolution.VeryHigh :
            low ? ShadowResolution.Low : ShadowResolution.Medium;
        QualitySettings.shadowDistance = high ? 150f : low ? 0f : 90f;
        QualitySettings.shadowCascades = high ? 4 : low ? 0 : 2;
        QualitySettings.lodBias = high ? 1f : low ? 0.5f : 0.75f;
        QualitySettings.anisotropicFiltering = high ? AnisotropicFiltering.ForceEnable :
            low ? AnisotropicFiltering.Disable : AnisotropicFiltering.Enable;
        QualitySettings.antiAliasing = high ? 8 : low ? 0 : 2;
        if (low) Shader.EnableKeyword("SGPR_SIMPLE_ROAD");
        else Shader.DisableKeyword("SGPR_SIMPLE_ROAD");
    }

    // Configure the main camera before split-screen cameras are cloned.
    public static void ConfigureCamera(Camera camera, bool inWorld)
    {
        bool post = inWorld && Current != RaceQuality.Low;
        if (camera.TryGetComponent<PostProcessLayer>(out var layer))
            layer.enabled = post;
        camera.allowHDR = post;
        camera.renderingPath = inWorld && Current == RaceQuality.Low
            ? RenderingPath.Forward : RenderingPath.DeferredShading;

        // Only edit the runtime profile. The shared High asset stays untouched.
        if (!post || !layer) return;
        var volumes = new System.Collections.Generic.List<PostProcessVolume>();
        PostProcessManager.instance.GetActiveVolumes(layer, volumes);
        foreach (var volume in volumes)
            if (volume.isGlobal && volume.profile.TryGetSettings<AmbientOcclusion>(out var ao))
                ao.active = Current == RaceQuality.High;
    }
}
