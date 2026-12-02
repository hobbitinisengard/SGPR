using System;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.UI;
using UnityEngine.InputSystem;

public class PauseMenu : Sfxable
{
	public SGP_HUD hud;
	public Button firstButton;
	public GameObject restartButton;
	public GameObject endButton;
	public GameObject steerGamma;
	public Image veil;
	public AudioMixer mainMixer;
	public AudioMixerSnapshot paused;
	public AudioMixerSnapshot unPaused;
	AudioSource clickSoundEffect;
	Color startColor;
	public Color blackColor;
	public float duration = 3;
	float timeElapsed = 0;
	[NonSerialized]
	public bool controllerInUse = false;
	InputDevice openingDevice;
	private new void Awake()
	{
		base.Awake();
		clickSoundEffect = GetComponent<AudioSource>();
		clickSoundEffect.ignoreListenerPause = true;
	}
	private void Update()
	{
		if (timeElapsed < duration)
		{
			// fade background
			veil.color = Color.Lerp(startColor, blackColor, timeElapsed / duration);
		}
		timeElapsed += Time.unscaledDeltaTime;
	}
	public void Open(InputDevice device)
	{
		// Input callbacks run before PlayerInput necessarily switches control schemes.
		openingDevice = device;
		gameObject.SetActive(true);
	}
	private void OnEnable()
	{
		var car = hud ? hud.vp : RVP.RaceManager.I ? RVP.RaceManager.I.playerCar : null;
		controllerInUse = openingDevice != null ? RVP.BasicInput.IsController(openingDevice)
			: car && car.basicInput && car.basicInput.UsingGamepad;
		openingDevice = null;
		steerGamma.SetActive(controllerInUse);
		if(F.I.gameMode != GameMode.Multiplayer)
			Time.timeScale = 0;
		F.I.gamePaused = true;
		paused.TransitionTo(0);
		timeElapsed = 0;
		restartButton.SetActive(!F.I.s_inEditor && F.I.gameMode != GameMode.Arcade && F.I.gameMode != GameMode.Championships);
		endButton.SetActive(F.I.gameMode == GameMode.Multiplayer);
		startColor = veil.color;
		firstButton.Select();
		PlaySFX("menublip2", true);
	}
	private void OnDisable()
	{
		unPaused.TransitionTo(0);
		F.I.gamePaused = false;
		Time.timeScale = 1;
		F.I.SaveSettingsDataToJson(mainMixer);
		PlaySFX("menublip2",true);
		veil.color = startColor;

		if(!F.I.s_inEditor && F.I.gameMode != GameMode.Multiplayer)
			F.I.raceStartDate = F.I.raceStartDate.AddSeconds(timeElapsed);
	}
}