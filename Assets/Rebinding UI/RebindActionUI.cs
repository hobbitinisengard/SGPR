using System;
using System.Collections.Generic;
using UnityEngine.Events;
using UnityEngine.UI;
using TMPro;
using UnityEngine.InputSystem.LowLevel;
////TODO: localization support

////TODO: deal with composites that have parts bound in different control schemes

namespace UnityEngine.InputSystem.Samples.RebindUI
{
	/// <summary>
	/// A reusable component with a self-contained UI for rebinding a single action.
	/// </summary>
	public class RebindActionUI : MonoBehaviour
	{
		static RebindActionUI activeRebind;
		public static bool IsRebinding => activeRebind && activeRebind.m_RebindOperation != null;
		InputAction captureAction;
		int captureBindingIndex = -1;
		public bool bindingCleared { get; private set; }
		public bool clearedKeyboardBinding { get; private set; }
		static void DeletePressed(InputEventPtr inputEvent, InputDevice device)
		{
			if (!IsRebinding || !(device is Keyboard keyboard) || inputEvent.handled) return;
			if (!inputEvent.IsA<StateEvent>() && !inputEvent.IsA<DeltaStateEvent>()) return;
			if (!keyboard.deleteKey.ReadValueFromEvent(inputEvent, out float value) || value < .5f || keyboard.deleteKey.isPressed) return;
			var ui = activeRebind;
			// Bulk clearing takes priority even if this listener runs before RemapView's.
			var remap = ui.GetComponentInParent<RemapView>();
			if (remap && remap.TryClearVisibleBindings(inputEvent, device)) return;
			if (ui.captureAction == null || ui.captureBindingIndex < 0) return;
			// Empty override disables this binding; removing the override would restore the default.
			inputEvent.handled = true;
			ui.captureAction.ApplyBindingOverride(ui.captureBindingIndex, new InputBinding {
				overridePath = "", overrideProcessors = "", overrideInteractions = ""
			});
			ui.bindingCleared = true;
			ui.m_RebindOperation.Cancel(); // The normal stop path saves, refreshes and closes the overlay.
		}

		static int lastRebindStopFrame = -1;
		// A menu Back action must not leave this view while a key is being captured.
		public static bool ConsumeCancelInput()
		{
			if (activeRebind && activeRebind.m_RebindOperation != null)
			{
				return true;
			}
			return lastRebindStopFrame == Time.frameCount;
		}
		void MarkRebindStopped()
		{
			if (activeRebind == this) activeRebind = null;
			lastRebindStopFrame = Time.frameCount;
		}

		/// <summary>
		/// Reference to the action that is to be rebound.
		/// </summary>
		public InputActionReference actionReference
		{
			get => m_Action;
			set
			{
				m_Action = value;
				UpdateActionLabel();
				UpdateBindingDisplay();
			}
		}

		// RemapView selects a private input set without changing Inspector references.
		InputAction m_RuntimeAction;
		public InputAction runtimeAction
		{
			get => m_RuntimeAction;
			set
			{
				m_RebindOperation?.Cancel();
				m_RuntimeAction = value;
				UpdateActionLabel();
				UpdateBindingDisplay();
			}
		}
		bool hasInputSetContext;
		public int inputSetIndex { get; private set; } = -1;
		public event Action<RebindActionUI> prepareRebind;
		public event Func<RebindActionUI, bool, string, int> resolveCaptureBinding;
		InputAction targetAction => hasInputSetContext ? m_RuntimeAction : m_RuntimeAction ?? m_Action?.action;
		// Set the asset and binding together; no intermediate refresh from another set.
		public void SetInputSet(InputActionAsset asset, int setIndex, string bindingId)
		{
			m_RebindOperation?.Cancel();
			hasInputSetContext = true;
			inputSetIndex = setIndex;
			m_RuntimeAction = m_Action?.action != null ? asset?.FindAction(m_Action.action.id.ToString()) : null;
			m_RuntimeBindingId = bindingId ?? "";
			UpdateActionLabel();
			UpdateBindingDisplay();
		}
		public void ClearInputSet()
		{
			m_RebindOperation?.Cancel();
			hasInputSetContext = false; inputSetIndex = -1;
			m_RuntimeAction = null; m_RuntimeBindingId = null;
			UpdateActionLabel(); UpdateBindingDisplay();
		}
		string m_RuntimeBindingId;
		public string runtimeBindingId
		{
			get => m_RuntimeBindingId;
			set { m_RebindOperation?.Cancel(); m_RuntimeBindingId = value; UpdateBindingDisplay(); }
		}
		string targetBindingId => m_RuntimeBindingId ?? m_BindingId;


		/// <summary>
		/// ID (in string form) of the binding that is to be rebound on the action.
		/// </summary>
		/// <seealso cref="InputBinding.id"/>
		public string bindingId
		{
			get => m_BindingId;
			set
			{
				m_BindingId = value;
				UpdateBindingDisplay();
			}
		}

		public InputBinding.DisplayStringOptions displayStringOptions
		{
			get => m_DisplayStringOptions;
			set
			{
				m_DisplayStringOptions = value;
				UpdateBindingDisplay();
			}
		}

		/// <summary>
		/// Text component that receives the name of the action. Optional.
		/// </summary>
		public TextMeshProUGUI actionLabel
		{
			get => m_ActionLabel;
			set
			{
				m_ActionLabel = value;
				UpdateActionLabel();
			}
		}

		/// <summary>
		/// Text component that receives the display string of the binding. Can be <c>null</c> in which
		/// case the component entirely relies on <see cref="updateBindingUIEvent"/>.
		/// </summary>
		public TextMeshProUGUI bindingText
		{
			get => m_BindingText;
			set
			{
				m_BindingText = value;
				UpdateBindingDisplay();
			}
		}

		/// <summary>
		/// Optional text component that receives a text prompt when waiting for a control to be actuated.
		/// </summary>
		/// <seealso cref="startRebindEvent"/>
		/// <seealso cref="rebindOverlay"/>
		public TextMeshProUGUI rebindPrompt
		{
			get => m_RebindText;
			set => m_RebindText = value;
		}

		/// <summary>
		/// Optional UI that is activated when an interactive rebind is started and deactivated when the rebind
		/// is finished. This is normally used to display an overlay over the current UI while the system is
		/// waiting for a control to be actuated.
		/// </summary>
		/// <remarks>
		/// If neither <see cref="rebindPrompt"/> nor <c>rebindOverlay</c> is set, the component will temporarily
		/// replaced the <see cref="bindingText"/> (if not <c>null</c>) with <c>"Waiting..."</c>.
		/// </remarks>
		/// <seealso cref="startRebindEvent"/>
		/// <seealso cref="rebindPrompt"/>
		public GameObject rebindOverlay
		{
			get => m_RebindOverlay;
			set => m_RebindOverlay = value;
		}

		/// <summary>
		/// Event that is triggered every time the UI updates to reflect the current binding.
		/// This can be used to tie custom visualizations to bindings.
		/// </summary>
		public UpdateBindingUIEvent updateBindingUIEvent
		{
			get
			{
				if (m_UpdateBindingUIEvent == null)
					m_UpdateBindingUIEvent = new UpdateBindingUIEvent();
				return m_UpdateBindingUIEvent;
			}
		}

		/// <summary>
		/// Event that is triggered when an interactive rebind is started on the action.
		/// </summary>
		public InteractiveRebindEvent startRebindEvent
		{
			get
			{
				if (m_RebindStartEvent == null)
					m_RebindStartEvent = new InteractiveRebindEvent();
				return m_RebindStartEvent;
			}
		}

		/// <summary>
		/// Event that is triggered when an interactive rebind has been completed or canceled.
		/// </summary>
		public InteractiveRebindEvent stopRebindEvent
		{
			get
			{
				if (m_RebindStopEvent == null)
					m_RebindStopEvent = new InteractiveRebindEvent();
				return m_RebindStopEvent;
			}
		}

		/// <summary>
		/// When an interactive rebind is in progress, this is the rebind operation controller.
		/// Otherwise, it is <c>null</c>.
		/// </summary>
		public InputActionRebindingExtensions.RebindingOperation ongoingRebind => m_RebindOperation;

		/// <summary>
		/// Return the action and binding index for the binding that is targeted by the component
		/// according to
		/// </summary>
		/// <param name="action"></param>
		/// <param name="bindingIndex"></param>
		/// <returns></returns>
		public bool ResolveActionAndBinding(out InputAction action, out int bindingIndex)
		{
			bindingIndex = -1;

			action = targetAction;
			if (action == null)
				return false;

			if (string.IsNullOrEmpty(targetBindingId))
				return false;

			// Look up binding index.
			if (!Guid.TryParse(targetBindingId, out var bindingId)) return false;
			bindingIndex = action.bindings.IndexOf(x => x.id == bindingId);
			if (bindingIndex == -1)
			{
				Debug.LogError($"Cannot find binding with ID '{bindingId}' on '{action}'", this);
				return false;
			}

			return true;
		}

		/// <summary>
		/// Trigger a refresh of the currently displayed binding.
		/// </summary>
		public void UpdateBindingDisplay()
		{
			var displayString = string.Empty;
			var deviceLayoutName = default(string);
			var controlPath = default(string);

			// Get display string from action.
			var action = targetAction;
			if (action != null)
			{
				var bindingIndex = action.bindings.IndexOf(x => x.id.ToString() == targetBindingId);
				if (bindingIndex != -1)
				{
					var binding = action.bindings[bindingIndex];
					var options = hasInputSetContext ? displayStringOptions & ~InputBinding.DisplayStringOptions.IgnoreBindingOverrides : displayStringOptions;
					if (hasInputSetContext && !binding.isComposite)
					{
						// Read this set's override, without resolving a shared physical device's controls.
						displayString = binding.ToDisplayString(options);
						if (!string.IsNullOrEmpty(binding.effectivePath))
							InputControlPath.ToHumanReadableString(binding.effectivePath, out deviceLayoutName, out controlPath);
					}
					else displayString = action.GetBindingDisplayString(bindingIndex, out deviceLayoutName, out controlPath, options);
				}
			}

			// Set on label (if any).
			if (m_BindingText != null)
				m_BindingText.text = displayString;
			if (m_CombinedBindingText != null)
				m_CombinedBindingText.text = LocalizedBindingLabel() + " - " + displayString;

			// Give listeners a chance to configure UI in response.
			m_UpdateBindingUIEvent?.Invoke(this, displayString, deviceLayoutName, controlPath);
		}

		string LocalizedBindingLabel()
		{
			if (!Application.isPlaying || !F.I || !F.I.StartupReady) return m_BindingLabel;
			// These row captions use the existing localization keys of the old UI.
			string key = m_BindingLabel switch
			{
				"ACCELERATE" => "ACCELERATE AXIS",
				"BRAKE" => "BRAKE AXIS",
				"EVO" => "STUNTS",
				"CAMERA" => "TOGGLE CAMERA",
				"CHAT" => "Chat",
				_ => m_BindingLabel
			};
			const string quickMessage = "QUICK MESSAGE ";
			if (key != null && key.StartsWith(quickMessage, StringComparison.Ordinal))
				return F.I.LocStr("Quick message") + " " + key.Substring(quickMessage.Length);
			return string.IsNullOrEmpty(key) ? "" : F.I.LocStr(key);
		}

		/// <summary>
		/// Remove currently applied binding overrides.
		/// </summary>
		public void ResetToDefault()
		{
			if (!ResolveActionAndBinding(out var action, out var bindingIndex))
				return;

			if (action.bindings[bindingIndex].isComposite)
			{
				// It's a composite. Remove overrides from part bindings.
				for (var i = bindingIndex + 1; i < action.bindings.Count && action.bindings[i].isPartOfComposite; ++i)
					action.RemoveBindingOverride(i);
			}
			else
			{
				action.RemoveBindingOverride(bindingIndex);
			}
			UpdateBindingDisplay();
		}

		/// <summary>
		/// Initiate an interactive rebind that lets the player actuate a control to choose a new binding
		/// for the action.
		/// </summary>
		public void StartInteractiveRebind()
		{
			if (Time.unscaledTime - lastRebindTime < .2f) return;
			prepareRebind?.Invoke(this);
			if (!ResolveActionAndBinding(out var action, out var bindingIndex))
				return;

			//debouncing workaround
			if (Time.unscaledTime - lastRebindTime < .2f)
				return;

			// If the binding is a composite, we need to rebind each part in turn.
			if (action.bindings[bindingIndex].isComposite)
			{
				var firstPartIndex = bindingIndex + 1;
				if (firstPartIndex < action.bindings.Count && action.bindings[firstPartIndex].isPartOfComposite)
					PerformInteractiveRebind(action, firstPartIndex, allCompositeParts: true);
			}
			else
			{
				PerformInteractiveRebind(action, bindingIndex);
			}
		}

		private void PerformInteractiveRebind(InputAction action, int bindingIndex, bool allCompositeParts = false)
		{
			if (activeRebind && activeRebind != this) activeRebind.m_RebindOperation?.Cancel();
			m_RebindOperation?.Cancel(); // Will null out m_RebindOperation.

			var targetBinding = action.bindings[bindingIndex];
			bool keyboardBinding = (targetBinding.path?.StartsWith("<Keyboard>/", StringComparison.OrdinalIgnoreCase) ?? false) ||
				Array.IndexOf((targetBinding.groups ?? "").Split(';'), "Keyboard") >= 0;
			captureAction = action; captureBindingIndex = bindingIndex;
			bindingCleared = false; clearedKeyboardBinding = keyboardBinding;
			bool wasEnabled = action.enabled;
			void CleanUp()
			{
				m_RebindOperation?.Dispose();
				m_RebindOperation = null;
				captureAction = null; captureBindingIndex = -1;
				lastRebindTime = Time.unscaledTime;
				if (wasEnabled) action.Enable();
			}
			// not disabling it causes error
			action.Disable();

			bool anyDevice = resolveCaptureBinding != null;
			// A target binding automatically restricts capture to its control scheme.
			// RemapView chooses the destination binding after the actual input arrives.
			m_RebindOperation = (anyDevice ? action.PerformInteractiveRebinding() : action.PerformInteractiveRebinding(bindingIndex))
				.WithCancelingThrough((string)null)
				.WithControlsExcluding("<Mouse>/*")
				.OnCancel(
					operation =>
					{
						MarkRebindStopped();
						m_RebindStopEvent?.Invoke(this, operation);
						CleanUp();
						m_RebindOverlay?.SetActive(false);
						UpdateBindingDisplay();
					})
				.OnComplete(
					operation =>
					{
						MarkRebindStopped();
						RebindsLoad.RepairDriveAxisPairs(action);
						m_RebindStopEvent?.Invoke(this, operation);
						CleanUp();
						m_RebindOverlay?.SetActive(false);
						UpdateBindingDisplay();

						// If there's more composite parts we should bind, initiate a rebind
						// for the next part.
						if (allCompositeParts)
						{
							var nextBindingIndex = bindingIndex + 1;
							if (nextBindingIndex < action.bindings.Count && action.bindings[nextBindingIndex].isPartOfComposite)
								PerformInteractiveRebind(action, nextBindingIndex, true);
						}
					});

			if (anyDevice && !targetBinding.isPartOfComposite && action.expectedControlType == "Vector2")
			{
				// A whole stunt stick must bind to a Vector2 control, not one of its axes.
				m_RebindOperation.WithExpectedControlType("Vector2")
					.WithControlsHavingToMatchPath("<Gamepad>")
					.WithControlsHavingToMatchPath("<Joystick>")
					.OnApplyBinding((operation, path) =>
					{
						int destination = resolveCaptureBinding(this, false, targetBinding.name);
						if (destination < 0) return;
						action.ApplyBindingOverride(destination, new InputBinding {
							overridePath = path, overrideProcessors = "", overrideInteractions = ""
						});
						captureBindingIndex = destination;
						m_RuntimeBindingId = action.bindings[destination].id.ToString();
					});
			}
			else if (anyDevice)
			{
				bool directionalAxis = targetBinding.isPartOfComposite;
				var axisDirections = new Dictionary<InputControl, float>();
				m_RebindOperation.WithExpectedControlType((string)null)
					.WithExpectedControlType(directionalAxis ? "Axis" : "Button")
					.WithControlsHavingToMatchPath("<Keyboard>")
					.WithControlsHavingToMatchPath("<Gamepad>")
					.WithControlsHavingToMatchPath("<Joystick>")
					.OnComputeScore((control, inputEvent) =>
					{
						if (resolveCaptureBinding(this, control.device is Keyboard, targetBinding.name) < 0) return 0;
						if (!(control is UnityEngine.InputSystem.Controls.AxisControl axis) || !axis.ReadValueFromEvent(inputEvent, out float value)) return 0;
						axisDirections[control] = value;
						return Mathf.Abs(value) + (control.synthetic ? 0f : 1f);
					})
					.OnApplyBinding((operation, path) =>
					{
						bool keyboard = operation.selectedControl.device is Keyboard;
						int destination = resolveCaptureBinding(this, keyboard, targetBinding.name);
						if (destination < 0) return;
						string processors = "";
						if (directionalAxis && !keyboard && !(operation.selectedControl is UnityEngine.InputSystem.Controls.ButtonControl))
						{
							bool negative = axisDirections.TryGetValue(operation.selectedControl, out float value) && value < 0;
							processors = negative ? "Invert,Clamp(min=0,max=1)" : "Clamp(min=0,max=1)";
						}
						action.ApplyBindingOverride(destination, new InputBinding { overridePath = path, overrideProcessors = processors, overrideInteractions = "" });
						captureBindingIndex = destination;
						m_RuntimeBindingId = action.bindings[destination].id.ToString();
					});
			}
			else if (keyboardBinding)
			{
				// Composite parts still describe axes, but their keyboard inputs are buttons.
				m_RebindOperation.WithExpectedControlType("Button")
					.WithControlsHavingToMatchPath("<Keyboard>/*")
					.OnApplyBinding((operation, path) => action.ApplyBindingOverride(bindingIndex, new InputBinding {
						overridePath = path, overrideProcessors = "", overrideInteractions = ""
					}));
			}
			else if (action.name == "Drive" && targetBinding.isPartOfComposite &&
				(targetBinding.name.Equals("up", StringComparison.OrdinalIgnoreCase) ||
				 targetBinding.name.Equals("down", StringComparison.OrdinalIgnoreCase) ||
				 targetBinding.name.Equals("left", StringComparison.OrdinalIgnoreCase) ||
				 targetBinding.name.Equals("right", StringComparison.OrdinalIgnoreCase)))
			{
				// Accept actual axes as well as buttons/triggers. Some controllers
				// expose no synthetic directional buttons for their sticks.
				var axisDirections = new Dictionary<InputControl, float>();
				m_RebindOperation.WithExpectedControlType((string)null)
					.WithExpectedControlType<UnityEngine.InputSystem.Controls.AxisControl>()
					.OnComputeScore((control, inputEvent) =>
					{
						var candidate = control as UnityEngine.InputSystem.Controls.AxisControl;
						if (candidate == null || !candidate.ReadValueFromEvent(inputEvent, out float value)) return 0;
						// Rebinding suppresses the input event, so ReadValue() still sees
						// the prior state. Capture polarity directly from the event.
						axisDirections[control] = value;
						return Mathf.Abs(value) + (control.synthetic ? 0f : 1f);
					})
					.OnApplyBinding((operation, path) =>
					{
						bool negativeDirection = axisDirections.TryGetValue(operation.selectedControl, out float value) && value < 0;
						// Capture the direction the user actually moved. Both composite
						// parts must receive 0..1, never the same signed -1..1 value.
						string processors = negativeDirection
							? "Invert,Clamp(min=0,max=1)" : "Clamp(min=0,max=1)";
						action.ApplyBindingOverride(bindingIndex, new InputBinding
						{
							overridePath = path,
							overrideProcessors = processors
						});
					});
			}
			// If it's a part binding, show the name of the part in the UI.
			var partName = default(string);
			if (action.bindings[bindingIndex].isPartOfComposite)
				partName = $"Binding '{action.bindings[bindingIndex].name}'. ";

			activeRebind = this;
			// Bring up rebind overlay, if we have one.
			m_RebindOverlay?.SetActive(true);
			if (m_RebindText != null)
			{
				var text = !string.IsNullOrEmpty(m_RebindOperation.expectedControlType)
					 ? $"{partName}Waiting for {m_RebindOperation.expectedControlType} input..."
					 : $"{partName}Waiting for input...";
				m_RebindText.text = text;
			}

			// If we have no rebind overlay and no callback but we have a binding text label,
			// temporarily set the binding text label to "<Waiting>".
			if (m_RebindOverlay == null && m_RebindText == null && m_RebindStartEvent == null && m_BindingText != null)
				m_BindingText.text = "<Waiting...>";

			// Give listeners a chance to act on the rebind starting.
			m_RebindStartEvent?.Invoke(this, m_RebindOperation);

			m_RebindOperation?.Start();
		}

		protected void OnEnable()
		{
			if (s_RebindActionUIs == null)
				s_RebindActionUIs = new List<RebindActionUI>();
			s_RebindActionUIs.Add(this);
			if (s_RebindActionUIs.Count == 1)
			{
				InputSystem.onActionChange += OnActionChange;
				InputSystem.onEvent += DeletePressed;
			}
		}

		protected void OnDisable()
		{
			m_RebindOperation?.Cancel();
			m_RebindOperation?.Dispose();
			m_RebindOperation = null;

			s_RebindActionUIs.Remove(this);
			if (s_RebindActionUIs.Count == 0)
			{
				s_RebindActionUIs = null;
				InputSystem.onActionChange -= OnActionChange;
				InputSystem.onEvent -= DeletePressed;
			}
		}

		// When the action system re-resolves bindings, we want to update our UI in response. While this will
		// also trigger from changes we made ourselves, it ensures that we react to changes made elsewhere. If
		// the user changes keyboard layout, for example, we will get a BoundControlsChanged notification and
		// will update our UI to reflect the current keyboard layout.
		private static void OnActionChange(object obj, InputActionChange change)
		{
			if (change != InputActionChange.BoundControlsChanged)
				return;

			var action = obj as InputAction;
			var actionMap = action?.actionMap ?? obj as InputActionMap;
			var actionAsset = actionMap?.asset ?? obj as InputActionAsset;

			for (var i = 0; i < s_RebindActionUIs.Count; ++i)
			{
				var component = s_RebindActionUIs[i];
				var referencedAction = component.targetAction;
				if (referencedAction == null)
					continue;

				if (referencedAction == action ||
					 referencedAction.actionMap == actionMap ||
					 referencedAction.actionMap?.asset == actionAsset)
					component.UpdateBindingDisplay();
			}
		}

		[Tooltip("Reference to action that is to be rebound from the UI.")]
		[SerializeField]
		private InputActionReference m_Action;

		[SerializeField]
		private string m_BindingId;

		[SerializeField]
		private InputBinding.DisplayStringOptions m_DisplayStringOptions;

		[Tooltip("Text label that will receive the name of the action. Optional. Set to None to have the "
			 + "rebind UI not show a label for the action.")]
		[SerializeField]
		private TextMeshProUGUI m_ActionLabel;

		[Tooltip("Text label that will receive the current, formatted binding string.")]
		[SerializeField]
		private TextMeshProUGUI m_BindingText;

		[Tooltip("Optional single-line label using the existing legacy Text row.")]
		[SerializeField] private Text m_CombinedBindingText;
		[SerializeField] private string m_BindingLabel;

		[Tooltip("Optional UI that will be shown while a rebind is in progress.")]
		[SerializeField]
		private GameObject m_RebindOverlay;

		[Tooltip("Optional text label that will be updated with prompt for user input.")]
		[SerializeField]
		private TextMeshProUGUI m_RebindText;

		[Tooltip("Event that is triggered when the way the binding is display should be updated. This allows displaying "
			 + "bindings in custom ways, e.g. using images instead of text.")]
		[SerializeField]
		private UpdateBindingUIEvent m_UpdateBindingUIEvent;

		[Tooltip("Event that is triggered when an interactive rebind is being initiated. This can be used, for example, "
			 + "to implement custom UI behavior while a rebind is in progress. It can also be used to further "
			 + "customize the rebind.")]
		[SerializeField]
		private InteractiveRebindEvent m_RebindStartEvent;

		[Tooltip("Event that is triggered when an interactive rebind is complete or has been aborted.")]
		[SerializeField]
		private InteractiveRebindEvent m_RebindStopEvent;

		private InputActionRebindingExtensions.RebindingOperation m_RebindOperation;

		private static List<RebindActionUI> s_RebindActionUIs;
		static float lastRebindTime;

		// We want the label for the action name to update in edit mode, too, so
		// we kick that off from here.
#if UNITY_EDITOR
		protected void OnValidate()
		{
			UpdateActionLabel();
			UpdateBindingDisplay();
		}

#endif

		private void UpdateActionLabel()
		{
			if (m_ActionLabel != null)
			{
				var action = targetAction;
				m_ActionLabel.text = action != null ? action.name : string.Empty;
			}
		}

		[Serializable]
		public class UpdateBindingUIEvent : UnityEvent<RebindActionUI, string, string, string>
		{
		}

		[Serializable]
		public class InteractiveRebindEvent : UnityEvent<RebindActionUI, InputActionRebindingExtensions.RebindingOperation>
		{
		}
	}
}
