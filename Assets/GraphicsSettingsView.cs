using TMPro;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.Localization.Settings;

public class GraphicsSettingsView : MonoBehaviour
{
	private static readonly int[] FPSLimits = { 60, 75, 120, 144, 165, 175, 200, 240 };
	public TMP_Text vSyncText;
	public TMP_Text trailText;
	public TMP_Text langText;
	public TMP_Text limiterText;
	public TMP_Text musicText;
	public TMP_Text sfxText;
	public TMP_Text clappingText;
	public TMP_Text levelOfDetailText;
	private void OnEnable()
	{
		SwitchLang(true);
		SwitchTrail(true);
		SwitchVSync(true);
		SwitchMusicVol(true);
		SwitchSFXVol(true);
		SwitchClapping(true);
		SwitchFPSLimiter(true);
		SwitchLevelOfDetail(true);
	}

	public void SwitchLevelOfDetail(bool init)
	{
		var settings = F.I.playerData;
		if (!init)
		{
			int direction = F.I.shiftRef.action.ReadValue<float>() > 0.5f ? -1 : 1;
			settings.graphicsQuality = (RaceQuality)F.Wraparound((int)settings.graphicsQuality + direction, 0, 2);
			RaceGraphics.Apply(settings.graphicsQuality);
		}
		if (levelOfDetailText)
			levelOfDetailText.text = F.I.LocStr("Graphics quality") + ": " +
				F.I.LocStr("Quality " + settings.graphicsQuality);
	}

	private void OnDisable()
	{
		F.I.SaveSettingsDataToJson();
	}
	public void UpdateFPSLimiter(string newLimit)
	{
		if (int.TryParse(newLimit, out int limit))
			F.I.playerData.fpsLimit = FPSLimits[FindFPSLimitIndex(limit)];
		SwitchFPSLimiter(true);
	}
	public void SwitchFPSLimiter(bool init)
	{
		int index = FindFPSLimitIndex(F.I.playerData.fpsLimit);
		if (!init)
		{
			int dir = F.I.shiftRef.action.ReadValue<float>() > 0.5f ? -1 : 1;
			index = F.Wraparound(index + dir, 0, FPSLimits.Length - 1);
		}
		F.I.playerData.fpsLimit = FPSLimits[index];
		Application.targetFrameRate = F.I.playerData.fpsLimit;
		limiterText.text = F.I.LocStr("FPS limiter") + ": " + F.I.playerData.fpsLimit.ToString();
	}
	private static int FindFPSLimitIndex(int limit)
	{
		int closest = 0;
		for (int i = 1; i < FPSLimits.Length; i++)
		{
			if (System.Math.Abs((long)FPSLimits[i] - limit) < System.Math.Abs((long)FPSLimits[closest] - limit))
				closest = i;
		}
		return closest;
	}
	public void SwitchTrail(bool init)
	{
		if(!init)
			F.I.playerData.trail = !F.I.playerData.trail;
		trailText.text = F.I.LocStr("Aerodynamic trail") + ": " + (F.I.playerData.trail ? F.I.LocStr("Yes") : F.I.LocStr("No"));
	}

	public void SwitchClapping(bool init)
	{
		if (!init)
			F.I.playerData.clapping = !F.I.playerData.clapping;
		clappingText.text = F.I.LocStr("Clapping") + ": " + (F.I.playerData.clapping ? F.I.LocStr("Yes") : F.I.LocStr("No"));
	}
	public void SwitchLang(bool init)
	{
		if (!init)
		{
			int dir = F.I.shiftRef.action.ReadValue<float>() > 0.5f ? -1 : 1;
			F.I.playerData.language = (Language)F.Wraparound((int)F.I.playerData.language + dir, 0, LocalizationSettings.AvailableLocales.Locales.Count-1);
			F.I.UpdateLanguage();
			OnEnable();
		}
		langText.text = F.I.LocStr("Language") + ": " + F.I.LocStr(F.I.playerData.language.ToString());
	}
	public void SwitchVSync(bool init)
	{
		if (!init)
		{
			F.I.playerData.vSync = !F.I.playerData.vSync;
			QualitySettings.vSyncCount = F.I.playerData.vSync ? 1 : 0;
		}
		vSyncText.text = F.I.LocStr("VSync") + ": " + (F.I.playerData.vSync ? F.I.LocStr("Yes") : F.I.LocStr("No"));
	}
    public void SwitchMusicVol(bool init)
    {
        if (!init)
        {
            int add = (F.I.shiftRef.action.ReadValue<float>() > 0 ? -1 : 1);
			int val = Mathf.RoundToInt(F.I.playerData.musicVol * 10);
            F.I.playerData.musicVol = F.Wraparound(val + add, 0, 10) / 10f;
            F.I.SetMixerLevelLog("musicVol", F.I.playerData.musicVol, F.I.mainAudioMixer);
        }
        musicText.text = F.I.LocStr("Music Volume") + ": " + (F.I.playerData.musicVol*100).ToString("F0") + "%";
    }
    public void SwitchSFXVol(bool init)
    {
        if (!init)
        {
            int add = (F.I.shiftRef.action.ReadValue<float>() > 0 ? -1 : 1);
            int val = Mathf.RoundToInt(F.I.playerData.sfxVol * 10);
            F.I.playerData.sfxVol = F.Wraparound(val + add, 0, 10)/10f;
            F.I.SetMixerLevelLog("sfxVol", F.I.playerData.sfxVol, F.I.mainAudioMixer);
        }
        sfxText.text = F.I.LocStr("SFX Volume") + ": " + (F.I.playerData.sfxVol * 100).ToString("F0") + "%";
    }
}
