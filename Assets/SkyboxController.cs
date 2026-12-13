using UnityEngine;

[ExecuteAlways]
public class SkyboxController : MonoBehaviour
{
    public GameObject extraToTurnOffInNight;
    public GameObject nightSky;

    static readonly int NightLandscape = Shader.PropertyToID("_NightLandscape");
    static readonly int HasHorizon = Shader.PropertyToID("_HasHorizon");
    MaterialPropertyBlock properties;

    void OnEnable() => SetNightTimeLights();

    public void SetNightTimeLights()
    {
        if (F.I) ApplyNight(F.I.s_timeOfDay == TimeOfDay.Night);
    }

    internal void ApplyNight(bool night)
    {
        if (!nightSky) return;

        // Only shells with an alpha-cut landscape need to stay visible behind the track.
        foreach (var shell in GetComponents<Renderer>())
        {
            bool keep = false;
            foreach (var mat in shell.sharedMaterials)
                if (mat && mat.HasProperty(HasHorizon) && mat.GetFloat(HasHorizon) > 0.5f)
                    keep = true;

            shell.enabled = !night || keep;
            if (!keep) continue;
            properties ??= new MaterialPropertyBlock();
            shell.GetPropertyBlock(properties);
            properties.SetFloat(NightLandscape, night ? 1f : 0f);
            shell.SetPropertyBlock(properties);
        }

        // Old window meshes no longer line up with the atlas. Keep actual airport lamps.
        foreach (Transform child in transform)
        {
            if (child.gameObject == nightSky || child.gameObject == extraToTurnOffInNight) continue;
            if (child.GetComponentInChildren<Light>(true))
                child.gameObject.SetActive(night);
            else if (child.name == "Nighttime lights" || child.name == "Lights" || child.name == "lights")
                child.gameObject.SetActive(false);
        }

        nightSky.SetActive(night);
        if (extraToTurnOffInNight) extraToTurnOffInNight.SetActive(!night);
    }
}
