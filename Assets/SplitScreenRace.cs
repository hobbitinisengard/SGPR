using System;
using System.Collections.Generic;
using System.Linq;
using RVP;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// Local players share menus and results; only the running race has viewports.
public sealed class SplitScreenRace : MonoBehaviour
{
	public const int MaxPlayers = 10;
	public static SplitScreenRace I { get; private set; }
	public VehicleParent[] Cars { get; private set; } = Array.Empty<VehicleParent>();
	CameraControl[] cameras;
	SGP_HUD[] huds;
	CanvasGroup[] hudVisibility;
	CanvasGroup[] spectatorInfoVisibility;
	bool[] originalInfoIgnoreParent;
	int[] previousSpectatorDirection;
	readonly List<GameObject> ownedObjects = new();
	readonly List<(Transform child, Transform parent, int sibling)> sharedHudElements = new();
	RectTransform[] viewports;
	int screenWidth, screenHeight;
	Vector2 viewportSize;
	RaceManager race;
	Transform hudParent;
	int hudSibling;
	Vector2 hudAnchorMin, hudAnchorMax, hudSize, hudPosition, hudPivot;
	Vector2 hudLayoutSize;
	Vector3 hudScale;
	Rect cameraRect;
	int cameraMask;
	bool ending;
	int pauseHandledFrame = -1;
	readonly MoveDirection[] pauseNavigationDirection = new MoveDirection[MaxPlayers];
	readonly float[] pauseNavigationRepeatTime = new float[MaxPlayers];
	public static InputDevice[] AvailableDevices() => InputSystem.devices
		.Where(device => device is Keyboard || device is Gamepad || device is Joystick).ToArray();
	public static bool ValidatePlayers(out string error)
	{
		error = "";
		var players = F.I.splitScreenPlayers;
		if (players.Count < 2 || players.Count > MaxPlayers) { error = "Select 2-10 players"; return false; }
		var used = new HashSet<int>();
		var keyboards = new HashSet<string>();
		foreach (var player in players)
		{
			if (player.car < 0 || player.car >= F.I.cars.Length) { error = "Select a vehicle for each player"; return false; }
			var device = InputSystem.GetDeviceById(player.deviceId);
			if (device == null || !device.added || !(device is Keyboard || device is Gamepad || device is Joystick))
			{ error = "Assign a connected keyboard or gamepad to each player"; return false; }
			if (device is Keyboard)
			{
				if (player.keyboardProfile < 0 || player.keyboardProfile >= MaxPlayers ||
					!keyboards.Add(device.deviceId + ":" + player.keyboardProfile))
				{ error = "Select a different keyboard profile for each keyboard player"; return false; }
			}
			else if (!used.Add(device.deviceId)) { error = "Assign a different gamepad to each player"; return false; }
		}
		return true;
	}
	public bool Prepare(RaceManager manager)
	{
		if (!ValidatePlayers(out string error)) { Debug.LogWarning(error); return false; }
		I = this;
		race = manager;
		ending = false;
		int count = F.I.splitScreenPlayers.Count;
		Cars = new VehicleParent[count]; cameras = new CameraControl[count]; huds = new SGP_HUD[count];
		hudVisibility = new CanvasGroup[count];
		spectatorInfoVisibility = new CanvasGroup[count];
		originalInfoIgnoreParent = new bool[count];
		previousSpectatorDirection = new int[count];
		var menuInput = GameObject.Find("Canvas").GetComponent<PlayerInput>();
		F.I.playerInputs = new PlayerInput[MaxPlayers];
		cameraRect = race.cam.GetComponent<Camera>().rect;
		cameraMask = race.cam.GetComponent<Camera>().cullingMask;
		viewports = new RectTransform[count];
		var hudRect = (RectTransform)race.hud.transform;
		Canvas.ForceUpdateCanvases();
		hudLayoutSize = hudRect.rect.size;
		hudParent = hudRect.parent; hudSibling = hudRect.GetSiblingIndex();
		hudAnchorMin = hudRect.anchorMin; hudAnchorMax = hudRect.anchorMax;
		hudSize = hudRect.sizeDelta; hudPosition = hudRect.anchoredPosition; hudPivot = hudRect.pivot; hudScale = hudRect.localScale;
		// These animations/messages are siblings of SGPHUD in Demo. Move them
		// into the template so Unity remaps every clone's serialized references.
		foreach (var child in new[] { race.hud.infoText.transform, race.hud.lapRecordSeq.transform,
			race.hud.ptsAnim.transform, race.hud.StuntInfo.transform }.Distinct())
			if (!child.IsChildOf(hudRect)) sharedHudElements.Add((child, child.parent, child.GetSiblingIndex()));
		foreach (var item in sharedHudElements) item.child.SetParent(hudRect, false);
		var inactive = new GameObject("Split screen construction"); inactive.SetActive(false);
		var templateRollers = race.hud.GetComponentsInChildren<Roller>(true);
		// Clone the untouched HUD before connecting any cars or adding progress icons.
		for (int i = 0; i < count; i++)
		{
			var inputObject = new GameObject("PlayerInput " + (i + 1)); inputObject.SetActive(false);
			inputObject.transform.SetParent(transform, false); ownedObjects.Add(inputObject);
			var input = inputObject.AddComponent<PlayerInput>();
			input.actions = Instantiate(menuInput.actions);
			input.actions.Disable();
			RemapView.ApplyInputSet(input.actions, F.I.splitScreenPlayers[i].keyboardProfile,
				InputSystem.GetDeviceById(F.I.splitScreenPlayers[i].deviceId) is Keyboard);
			input.actions.FindAction(F.I.driveRef.action.id.ToString()).wantsInitialStateCheck = true;
			input.notificationBehavior = PlayerNotifications.InvokeCSharpEvents;
			input.defaultActionMap = F.I.driveRef.action.actionMap.name;
			input.neverAutoSwitchControlSchemes = true;
			inputObject.SetActive(true);
			InputDevice device = InputSystem.GetDeviceById(F.I.splitScreenPlayers[i].deviceId);
			string scheme = input.actions.controlSchemes.First(s => s.SupportsDevice(device)).name;
			if (device is Keyboard && Mouse.current != null) input.SwitchCurrentControlScheme(scheme, device, Mouse.current);
			else input.SwitchCurrentControlScheme(scheme, device);
			input.ActivateInput(); F.I.playerInputs[i] = input;
			cameras[i] = i == 0 ? race.cam : Instantiate(race.cam.gameObject, inactive.transform).GetComponent<CameraControl>();
			if (i > 0)
			{
				cameras[i].gameObject.name = "Player camera " + (i + 1);
				cameras[i].gameObject.tag = "Untagged";
				cameras[i].GetComponent<AudioListener>().enabled = false;
				cameras[i].transform.SetParent(transform, true); ownedObjects.Add(cameras[i].gameObject);
			}
			Camera camera = cameras[i].GetComponent<Camera>();
			camera.rect = Viewport(i, count);
			input.camera = camera;
			huds[i] = i == 0 ? race.hud : Instantiate(race.hud.gameObject, inactive.transform).GetComponent<SGP_HUD>();
			if (i > 0)
			{
				var clonedRollers = huds[i].GetComponentsInChildren<Roller>(true);
				for (int roller = 0; roller < templateRollers.Length; roller++)
					clonedRollers[roller].InitializeClone(templateRollers[roller]);
			}
			huds[i].gameObject.SetActive(false);
			huds[i].primaryHud = i == 0; huds[i].raceManager = race;
			var canvasObject = new GameObject("Player HUD " + (i + 1), typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
			// Keep each overlay canvas at the scene root, outside the main menu canvas.
			ownedObjects.Add(canvasObject);
			var canvas = canvasObject.GetComponent<Canvas>();
			canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = -1;
			var scaler = canvasObject.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
			var originalScaler = hudParent.GetComponentInParent<CanvasScaler>();
			scaler.referenceResolution = originalScaler ? originalScaler.referenceResolution : new Vector2(1920, 1080);
			scaler.screenMatchMode = originalScaler ? originalScaler.screenMatchMode : CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
			scaler.matchWidthOrHeight = originalScaler ? originalScaler.matchWidthOrHeight : 1f;
			scaler.referencePixelsPerUnit = originalScaler ? originalScaler.referencePixelsPerUnit : 100f;
			var viewport = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D), typeof(CanvasGroup)).GetComponent<RectTransform>();
			hudVisibility[i] = viewport.GetComponent<CanvasGroup>();
			hudVisibility[i].blocksRaycasts = false;
			viewport.SetParent(canvasObject.transform, false); viewport.anchorMin = camera.rect.min; viewport.anchorMax = camera.rect.max;
			viewport.offsetMin = viewport.offsetMax = Vector2.zero; viewports[i] = viewport;
			var rect = (RectTransform)huds[i].transform; rect.SetParent(viewport, false);
			rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f); rect.anchoredPosition = Vector2.zero;
			// Keep the original layout dimensions; fit the whole HUD by scaling it uniformly.
			rect.sizeDelta = hudLayoutSize;
		}
		Canvas.ForceUpdateCanvases(); ResizeHuds(); Destroy(inactive); SGP_HUD.I = race.hud;
		return true;
	}
	static Rect Viewport(int index, int count)
	{
		// Prefer a vertical screen division first. On 16:9 displays this keeps
		// side-by-side views wide enough to see the cars and racing line.
		if (count == 2) return new Rect(index == 0 ? 0 : 0.5f, 0, 0.5f, 1);
		if (count == 3 && index == 0) return new Rect(0, 0, 0.5f, 1);
		if (count == 3) return new Rect(0.5f, index == 1 ? 0.5f : 0, 0.5f, 0.5f);
		// Balance rows and use the whole screen, including an incomplete final row.
		int rows = count <= 6 ? 2 : 3;
		int columns = Mathf.CeilToInt(count / (float)rows);
		int row = index / columns;
		int inRow = Mathf.Min(columns, count - row * columns);
		return new Rect((index % columns) / (float)inRow, 1 - (row + 1f) / rows, 1f / inRow, 1f / rows);
	}
	void HandlePlayerControlActions()
	{
		if (F.I.playerInputs == null || race == null || !race.hud) return;
		var pauseMenu = race.hud.pauseMenu;
		bool endraceActive = race.hud.endraceTimer &&
			race.hud.endraceTimer.gameObject.activeInHierarchy;
		if (!pauseMenu || !pauseMenu.gameObject.activeSelf)
		{
			Array.Clear(pauseNavigationDirection, 0, pauseNavigationDirection.Length);
			Array.Clear(pauseNavigationRepeatTime, 0, pauseNavigationRepeatTime.Length);
		}
		for (int i = 0; i < F.I.playerInputs.Length; i++)
		{
			// RaceBox disables itself when that player finishes. A finished player
			// may still watch the remaining cars, but cannot pause or reset their own.
			if (i < Cars.Length && Cars[i] && Cars[i].raceBox && !Cars[i].raceBox.enabled) continue;
			var input = F.I.playerInputs[i];
			if (!input || !input.actions) continue;
			var pause = input.actions.FindAction("Pause");
			var cancel = input.actions.FindAction(F.I.escRef.action.id.ToString());
			bool pausePressed = pause != null && pause.WasPressedThisFrame();
			bool cancelPressed = cancel != null && cancel.WasPressedThisFrame();
			bool pauseChanged = false;
			if ((pausePressed || cancelPressed) && pauseMenu && pauseHandledFrame != Time.frameCount)
			{
				bool open = pauseMenu.gameObject.activeSelf;
				// While the first finisher's post-race countdown is running, nobody may
				// open the shared pause menu. An already-open menu can still be closed.
				if ((pausePressed && (!endraceActive || open)) || (cancelPressed && open))
				{
					var device = (pausePressed ? pause : cancel).activeControl?.device;
					// The pause menu and Time.timeScale are shared by all local players.
					// Consume both actions together so a key bound to both Pause and Cancel
					// cannot open and immediately close the menu in the same frame.
					pauseHandledFrame = Time.frameCount;
					race.hud.TogglePause(device);
					pauseChanged = true;
				}
			}

			if (!pauseChanged && pauseHandledFrame != Time.frameCount && pauseMenu && pauseMenu.gameObject.activeSelf && i > 0)
				HandlePauseNavigation(i, input);

			if (i >= Cars.Length || !Cars[i] || Time.timeScale <= 0 || F.I.gamePaused ||
				CountDownSeq.Countdown > 0 || (F.I.gameMode == GameMode.Multiplayer && F.I.chat.texting)) continue;
			var reset = input.actions.FindAction(F.I.resetOnTrackInput.action.id.ToString());
			if (reset != null && reset.WasPressedThisFrame())
				Cars[i].RequestResetOnTrack();
		}
	}
	void HandlePauseNavigation(int playerIndex, PlayerInput input)
	{
		// The main UI module is paired with player one. Other local devices use
		// their own remapped gameplay/UI actions and forward navigation to the
		// shared EventSystem, just like SplitScreenSelector does in its menus.
		MoveDirection direction = MoveDirection.None;
		var player = F.I.splitScreenPlayers[playerIndex];
		var device = InputSystem.GetDeviceById(player.deviceId);
		var globalMove = F.I.enterRef.action.actionMap.FindAction("Move");
		// After a race the shared menu PlayerInput can become paired with the
		// second player's device. In that case the UI module already handles
		// its movement; forwarding it again would advance two menu entries.
		bool mainUiHandlesMove = globalMove != null && globalMove.enabled &&
			globalMove.activeControl != null && globalMove.activeControl.device == device &&
			globalMove.controls.Contains(globalMove.activeControl);
		Vector2 move = mainUiHandlesMove ? Vector2.zero : device is Keyboard
			? input.actions.FindAction(F.I.driveRef.action.id.ToString())?.ReadValue<Vector2>() ?? Vector2.zero
			: input.actions.FindAction("Move")?.ReadValue<Vector2>() ?? Vector2.zero;
		if (move.sqrMagnitude >= .25f)
		{
			if (Mathf.Abs(move.x) > Mathf.Abs(move.y))
				direction = move.x > 0 ? MoveDirection.Right : MoveDirection.Left;
			else
				direction = move.y > 0 ? MoveDirection.Up : MoveDirection.Down;
		}
		var eventSystem = EventSystem.current;
		var selected = eventSystem ? eventSystem.currentSelectedGameObject : null;
		float now = Time.unscaledTime;
		if (direction == MoveDirection.None)
		{
			pauseNavigationDirection[playerIndex] = MoveDirection.None;
			pauseNavigationRepeatTime[playerIndex] = 0;
		}
		else
		{
			bool sameDirection = pauseNavigationDirection[playerIndex] == direction;
			if (!sameDirection || now >= pauseNavigationRepeatTime[playerIndex])
			{
				pauseNavigationDirection[playerIndex] = direction;
				pauseNavigationRepeatTime[playerIndex] = now + (sameDirection ? .12f : .45f);
				if (selected)
				{
					var data = new AxisEventData(eventSystem) { moveDir = direction, moveVector = move.normalized };
					ExecuteEvents.Execute(selected, data, ExecuteEvents.moveHandler);
				}
			}
		}
		var submit = input.actions.FindAction(F.I.enterRef.action.id.ToString());
		var globalSubmit = F.I.enterRef.action;
		bool mainUiHandlesSubmit = globalSubmit.enabled && globalSubmit.activeControl != null &&
			globalSubmit.activeControl.device == device;
		if (!mainUiHandlesSubmit && submit != null && submit.WasPressedThisFrame())
		{
			selected = eventSystem ? eventSystem.currentSelectedGameObject : null;
			if (selected) ExecuteEvents.Execute(selected, new BaseEventData(eventSystem), ExecuteEvents.submitHandler);
		}
	}
	public void Bind(VehicleParent car)
	{
		int index = car.localPlayerIndex;
		if (index < 0 || index >= Cars.Length) return;
		Cars[index] = car; car.localCamera = cameras[index]; car.localHud = huds[index];
		car.basicInput.playerInput = F.I.playerInputs[index];
		car.followAI.SetCPU(false);
		if (index == 0) race.playerCar = car;
		huds[index].gameObject.SetActive(true); // Initialize cloned InfoText/Awake before Connect resets it.
		cameras[index].Connect(car); huds[index].Connect(car);
		var info = huds[index].infoText;
		if (info)
		{
			var group = info.GetComponent<CanvasGroup>();
			// Unity can return a missing native component wrapper; ?? does not
			// use Unity's null check and would skip adding the component.
			if (!group) group = info.gameObject.AddComponent<CanvasGroup>();
			spectatorInfoVisibility[index] = group;
			originalInfoIgnoreParent[index] = group.ignoreParentGroups;
		}
	}
	public void AddProgress(VehicleParent car) { if (huds != null) foreach (var hud in huds) hud.AddToProgressBar(car); }
	public void BroadcastRaceMessage(Message message)
	{
		if (huds == null) return;
		foreach (var hud in huds)
			if (hud && hud.infoText) hud.infoText.AddMessage(new Message(message.text, message.type));
	}
	public void RemoveProgress(VehicleParent car) { if (huds != null) foreach (var hud in huds) if (hud) hud.RemoveFromProgressBar(car); }
	void Update()
	{
		HandlePlayerControlActions();
		if (huds != null && (Screen.width != screenWidth || Screen.height != screenHeight ||
			(viewports[0].rect.size - viewportSize).sqrMagnitude > .01f)) ResizeHuds();
		if (ending || Cars.Length == 0 || Cars.Any(car => !car)) return;
		foreach (var car in Cars)
			if (car.originalVehiclePhysics == null) return;
		// Hide visuals without stopping the shared finish countdown hosted by HUD 1P.
		for (int i = 0; i < Cars.Length; i++)
		{
			bool finished = !Cars[i].raceBox.enabled;
			hudVisibility[i].alpha = finished ? 0 : 1;
			// Keep only the info text visible over a finished player's hidden HUD.
			if (spectatorInfoVisibility[i])
				spectatorInfoVisibility[i].ignoreParentGroups = finished || originalInfoIgnoreParent[i];
			// Use the finished player's own input set, not the global menu action.
			float move = Cars[i].basicInput.Action(cameras[i].moveRef)?.ReadValue<Vector2>().x ?? 0;
			int direction = Mathf.Abs(move) > .5f ? (move > 0 ? 1 : -1) : 0;
			if (finished && direction != 0 && direction != previousSpectatorDirection[i])
				cameras[i].SwitchSpectatorTarget(direction, huds[i]);
			previousSpectatorDirection[i] = direction;
		}
		if (Cars.Any(car => car.raceBox.enabled)) return;
		ending = true;
		race.hud.endraceTimer.gameObject.SetActive(false);
		foreach (var hud in huds) hud.gameObject.SetActive(false);
		for (int i = 1; i < cameras.Length; i++)
		{
			cameras[i].enabled = false; cameras[i].GetComponent<Camera>().enabled = false;
		}
		cameras[0].GetComponent<Camera>().rect = cameraRect;
		race.PlayFinishSeq();
	}
	void ResizeHuds()
	{
		screenWidth = Screen.width; screenHeight = Screen.height;
		viewportSize = viewports[0].rect.size;
		for (int i = 0; i < huds.Length; i++)
		{
			Vector2 available = viewports[i].rect.size;
			float width = Mathf.Max(.001f, hudLayoutSize.x * Mathf.Abs(hudScale.x));
			float height = Mathf.Max(.001f, hudLayoutSize.y * Mathf.Abs(hudScale.y));
			// Fit the complete single-player panel inside this player's viewport.
			// The limiting dimension determines the largest uniform scale, leaving
			// symmetric margins instead of stretching or repositioning HUD groups.
			float scale = Mathf.Min(available.x / width, available.y / height);
			var rect = (RectTransform)huds[i].transform;
			rect.localScale = hudScale * scale;
		}
	}
	public void Cleanup()
	{
		if (huds == null) { if (I == this) I = null; return; }
		if (spectatorInfoVisibility != null)
			for (int i = 0; i < spectatorInfoVisibility.Length; i++)
				if (spectatorInfoVisibility[i]) spectatorInfoVisibility[i].ignoreParentGroups = originalInfoIgnoreParent[i];
		if (race && hudParent)
		{
			foreach (var hud in huds) if (hud) { hud.Disconnect(); hud.gameObject.SetActive(false); }
			var rect = (RectTransform)race.hud.transform; rect.SetParent(hudParent, false); rect.SetSiblingIndex(hudSibling);
			rect.anchorMin = hudAnchorMin; rect.anchorMax = hudAnchorMax; rect.pivot = hudPivot;
			rect.sizeDelta = hudSize; rect.anchoredPosition = hudPosition; rect.localScale = hudScale;
			foreach (var item in sharedHudElements) if (item.child && item.parent) { item.child.SetParent(item.parent, false); item.child.SetSiblingIndex(item.sibling); }
			race.cam.GetComponent<Camera>().rect = cameraRect; race.cam.GetComponent<Camera>().cullingMask = cameraMask;
			SGP_HUD.I = race.hud;
		}
		foreach (var input in F.I.playerInputs) if (input) { input.DeactivateInput(); Destroy(input.actions); }
		foreach (var obj in ownedObjects) if (obj) { obj.SetActive(false); Destroy(obj); }
		F.I.playerInputs = new PlayerInput[MaxPlayers];
		ownedObjects.Clear(); sharedHudElements.Clear(); Cars = Array.Empty<VehicleParent>(); huds = null; cameras = null; hudVisibility = null;
		spectatorInfoVisibility = null; originalInfoIgnoreParent = null; previousSpectatorDirection = null;
		Array.Clear(pauseNavigationDirection, 0, pauseNavigationDirection.Length);
		Array.Clear(pauseNavigationRepeatTime, 0, pauseNavigationRepeatTime.Length);
		pauseHandledFrame = -1;
		if (I == this) I = null;
	}
}
