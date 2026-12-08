using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace RVP
{
	[DisallowMultipleComponent]
	[AddComponentMenu("RVP/Input/Basic Input", 0)]

	// Class for setting the input with the input manager
	public class BasicInput : MonoBehaviour
	{
		static int pauseFrame = -1;
		bool resetRequiresRelease;
		VehicleParent vp;
		[NonSerialized]
		public PlayerInput playerInput;
		PlayerInput cachedInput;
		readonly Dictionary<Guid, InputAction> localActions = new();
		public InputAction Action(InputActionReference reference)
		{
			if (!reference) return null;
			if (vp.localPlayerIndex < 0 || !playerInput) return reference.action;
			if (cachedInput != playerInput) { cachedInput = playerInput; localActions.Clear(); }
			Guid id = reference.action.id;
			if (!localActions.TryGetValue(id, out var action))
			{
				action = playerInput.actions.FindAction(id.ToString());
				localActions[id] = action;
			}
			return action;
		}
		
		// Actions without a serialized reference are found by name in the same
		// asset, using the split-screen player's own copy where there is one.
		InputAction Action(string name)
		{
			if (vp.localPlayerIndex >= 0 && playerInput) return playerInput.actions.FindAction(name);
			return F.I.driveRef ? F.I.driveRef.action.actionMap.FindAction(name) : null;
		}

		// Older HID controllers (e.g. Logitech Dual Action) use the Joystick layout.
		public static bool IsController(InputDevice device) => device is Gamepad || device is Joystick;

		public bool UsingGamepad
		{
			get
			{
				var drive = Action(F.I.driveRef);
				return drive?.activeControl != null
					? IsController(drive.activeControl.device)
					: playerInput && (playerInput.currentControlScheme == "Gamepad"
						|| playerInput.currentControlScheme == "Joystick");
			}
		}
		// Multiplier for the original keyboard steering ramp, rather than a stick gamma.
		public float GamepadSteeringResponse => Mathf.Lerp(0.5f, 2f, Mathf.Clamp01(F.I.playerData.sensitivity));

		public string upshiftButton;
		public string downshiftButton;
		public string lightsButton;
		public string resetOnTrackButton;
		
		private void Awake()
		{
			vp = transform.parent.GetComponent<VehicleParent>();
			vp.basicInput = this;
			playerInput = GameObject.Find("Canvas").GetComponent<PlayerInput>();
		}

		void Update()
		{
			if (!vp || vp.originalVehiclePhysics == null) return;
			// A reset key used while typing must be released before it can reset
			// the car, including the frame in which the chat input loses focus.
			if (F.I.gameMode == GameMode.Multiplayer && F.I.chat.texting)
				resetRequiresRelease = true;
			else if (Action(F.I.resetOnTrackInput)?.IsPressed() != true)
				resetRequiresRelease = false;
			if (vp.localPlayerIndex >= 0)
			{
				// Pause has its own action; Cancel (menu Back) only closes an open pause menu.
				var pause = Action("Pause");
				if (pause?.WasPressedThisFrame() == true && pauseFrame != Time.frameCount)
				{ pauseFrame = Time.frameCount; RaceManager.I.hud.TogglePause(pause.activeControl?.device); }
				else if (Action(F.I.escRef)?.WasPressedThisFrame() == true && pauseFrame != Time.frameCount)
					RaceManager.I.hud.ClosePauseFromCancel(Action(F.I.escRef)?.activeControl?.device);
			}
			// Pause navigation remains available; vehicle actions do not.
			if (Time.timeScale == 0)
			{
				vp.originalVehiclePhysics.CancelSuspensionJump();
				return;
			}
			if (vp.localPlayerIndex >= 0)
			{
				if (Action(F.I.lightsInput)?.WasPressedThisFrame() == true) vp.Switchlights();
				if (vp.localCamera && Action(vp.localCamera.changeCamRef)?.WasPressedThisFrame() == true)
					vp.localCamera.CycleFollowCamera();
			}
			bool playerDriving = vp.Owner && !vp.followAI.selfDriving && !F.I.chat.texting && F.I.s_raceType != RaceType.Survival;
			if (!playerDriving)
			{
				vp.originalVehiclePhysics.CancelSuspensionJump();
				return;
			}
			// Jump has its own action so the menu Alt modifier keeps its button.
			vp.originalVehiclePhysics.SetSuspensionJumpInput((Action("Jump") ?? Action(F.I.altInputRef))?.IsPressed() == true);
		}
		void OnDisable()
		{
			if (vp) vp.SetStuntInputs(false, 0, 0, 0);
			F.I.lightsInput.action.performed -= LightsInputPerformed;
			if (vp && vp.originalVehiclePhysics != null)
				vp.originalVehiclePhysics.CancelSuspensionJump();
		}
		private void OnEnable()
		{
			if (!vp.followAI.selfDriving && F.I.gameMode != GameMode.Splitscreen)
			{
				F.I.lightsInput.action.performed += LightsInputPerformed;
			}
		}

		private void LightsInputPerformed(InputAction.CallbackContext obj)
		{
			if (Time.timeScale == 0) return;
			vp.Switchlights();
		}

		void FixedUpdate()
		{
			if (Time.timeScale == 0) return;
			if (vp.followAI.selfDriving) vp.SetStuntInputs(false, 0, 0, 0);
			if (!vp.followAI.selfDriving)
			{
				if (vp.Owner)
				{
					if (F.I.chat.texting)
					{
						vp.SetStuntInputs(false, 0, 0, 0);
						resetRequiresRelease = true;
						return;
					}

					if (vp.localPlayerIndex < 0 && !string.IsNullOrEmpty(upshiftButton))
					{
						if (Input.GetButtonDown(upshiftButton))
						{
							vp.PressUpshift();
						}
					}

					if (vp.localPlayerIndex < 0 && !string.IsNullOrEmpty(downshiftButton))
					{
						if (Input.GetButtonDown(downshiftButton))
						{
							vp.PressDownshift();
						}
					}

					Vector2 input2 = Action(F.I.driveRef)?.ReadValue<Vector2>() ?? Vector2.zero;
					var mobile = MobileControls.I;
					bool touchDriving = mobile && mobile.Driving && vp == RaceManager.I.playerCar;
					if (touchDriving)
					{
						Vector2 touch = mobile.Drive;
						if (touch.x != 0) input2.x = touch.x;
						if (touch.y != 0) input2.y = touch.y;
					}
					vp.SetAccel(Mathf.Clamp01(input2.y));
					vp.SetBrake(Mathf.Abs(Mathf.Clamp(input2.y, -1, 0)));
					vp.SetSteer(input2.x);
					vp.SetBoost(touchDriving && mobile.Nitro ? 1 : (int)(Action(F.I.boostInput)?.ReadValue<float>() ?? 0));
					if (F.I.chat.texting)
						return;

					
					vp.SetHonkerInput((int)(Action(F.I.honkInput)?.ReadValue<float>() ?? 0));
					var evo = Action(F.I.evoInput);
					bool touchStunt = touchDriving && mobile.Stunts;
					int stunt = touchStunt ? 1 : (int)(evo?.ReadValue<float>() ?? 0);
					vp.SetSGPShift(stunt);
					// With the stunt button held on a controller, the left stick flips
					// (up/down) and barrel rolls (left/right) and the shoulder buttons
					// flat spin, so throttle and brake stay on the triggers.
					bool padStunt = stunt != 0 && !touchStunt && F.I.playerData.separateStuntControls
						&& evo?.activeControl != null && IsController(evo.activeControl.device);
					if (padStunt)
					{
						Vector2 stick = Action("StuntStick")?.ReadValue<Vector2>() ?? Vector2.zero;
						float spin = Action("StuntSpin")?.ReadValue<float>() ?? 0;
						// Only the dominant stick direction counts, so a flip does not
						// turn into a roll when the stick is slightly off-centre.
						bool vertical = Mathf.Abs(stick.y) >= Mathf.Abs(stick.x);
						// Up initiates a back flip; Down a front flip, as on keyboard.
						float pitch = vertical && Mathf.Abs(stick.y) > 0.5f ? -Mathf.Sign(stick.y) : 0;
						float roll = !vertical && Mathf.Abs(stick.x) > 0.5f ? Mathf.Sign(stick.x) : 0;
						vp.SetStuntInputs(true, pitch, spin, roll);
					}
					else
						vp.SetStuntInputs(false, 0, 0, 0);
					if (!resetRequiresRelease && (Action(F.I.resetOnTrackInput)?.ReadValue<float>() ?? 0) == 1
						&& Time.time - vp.resetOnTrackTime > 5)
					{
						vp.ResetOnTrack();
					}
					vp.SetRoll(Action(F.I.rollInput)?.ReadValue<float>() ?? 0);

					if (vp.localPlayerIndex < 0 && !string.IsNullOrEmpty(upshiftButton))
					{
						vp.SetUpshift(Input.GetAxis(upshiftButton));
					}

					if (vp.localPlayerIndex < 0 && !string.IsNullOrEmpty(downshiftButton))
					{
						vp.SetDownshift(Input.GetAxis(downshiftButton));
					}
				}
				else
				{
					vp.SetStuntInputs(false, 0, 0, 0);
					vp.SetAccel(vp.accelInput);
					vp.SetBoost(vp.boostButton);
					vp.SetHonkerInput(vp.honkInput);
					vp.SetSGPShift(vp.SGPshiftbutton);
					vp.SetRoll(vp.rollInput);
				}
			}
		}
	}
}
