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
        ConfigureShadowRange(false);
        QualitySettings.shadowCascades = high ? 4 : low ? 0 : 2;
        QualitySettings.lodBias = high ? 1f : low ? 0.5f : 0.75f;
        QualitySettings.anisotropicFiltering = high ? AnisotropicFiltering.ForceEnable :
            low ? AnisotropicFiltering.Disable : AnisotropicFiltering.Enable;
        QualitySettings.antiAliasing = high ? 8 : low ? 0 : 2;
        if (low) Shader.EnableKeyword("SGPR_SIMPLE_ROAD");
        else Shader.DisableKeyword("SGPR_SIMPLE_ROAD");
    }

    public static void ConfigureShadowRange(bool parking)
    {
        bool high = Current == RaceQuality.High;
        bool low = Current == RaceQuality.Low;
        // The USA garage spans several levels. Keep the final cascade beyond
        // the roof while reserving the first cascades for nearby geometry.
        const float garageRange = 2100f;
        QualitySettings.shadowDistance = low ? 0f : parking ? garageRange : high ? 150f : 90f;
        QualitySettings.shadowCascade2Split = parking ? 35f / garageRange : 1f / 3f;
        QualitySettings.shadowCascade4Split = parking
            ? new Vector3(15f, 65f, 320f) / garageRange
            : new Vector3(10f, 30f, 70f) / 150f;
    }

    // Configure the main camera before split-screen cameras are cloned.
    public static void ConfigureCamera(Camera camera, bool inWorld)
    {
        bool soften = inWorld && Current == RaceQuality.High;
        if (!camera.TryGetComponent<DistantBackgroundBlur>(out var blur) && soften)
            blur = camera.gameObject.AddComponent<DistantBackgroundBlur>();
        if (blur) blur.enabled = soften;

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
