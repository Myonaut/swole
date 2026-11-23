using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Swole.Unity
{

    [RequireComponent(typeof(Image))]
    public class InputPromptImage : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private InputIconDatabase iconDatabase;
        [SerializeField] private PlayerInputHandler playerInput;
        [SerializeField] private InputActionReference actionReference;

        [Header("Optional Action Lookup")]
        [Tooltip("Used if no InputActionReference or runtime InputAction is provided (e.g., 'Gameplay/Interact').")]
        [SerializeField] private string actionNameOrId;

        private Image _targetImage;
        private InputAction _runtimeAction;

        private void Awake()
        {
            _targetImage = GetComponent<Image>();
        }

        private void OnEnable()
        {
            SubscribeToPlayer(playerInput);
            UpdatePrompt();
        }

        private void OnDisable()
        {
            UnsubscribeFromPlayer(playerInput);
        }

        // Bind to a PlayerInputHandler and an action name from its IInputActionCollection2 wrappers
        public void Bind(PlayerInputHandler player, string actionName)
        {
            SetPlayer(player);
            actionNameOrId = actionName;
            _runtimeAction = null;
            UpdatePrompt();
        }

        // Bind to a PlayerInputHandler and a direct InputAction instance
        public void Bind(PlayerInputHandler player, InputAction action)
        {
            SetPlayer(player);
            _runtimeAction = action;
            UpdatePrompt();
        }

        public void SetPlayer(PlayerInputHandler newPlayer)
        {
            if (playerInput == newPlayer)
                return;

            if (isActiveAndEnabled)
            {
                UnsubscribeFromPlayer(playerInput);
            }

            playerInput = newPlayer;

            if (isActiveAndEnabled)
            {
                SubscribeToPlayer(playerInput);
                UpdatePrompt();
            }
        }

        private void SubscribeToPlayer(PlayerInputHandler player)
        {
            if (player != null)
            {
                player.OnDevicesChangedEvent += HandlePlayerDevicesChanged;
                player.OnActiveDeviceChangedEvent += HandlePlayerDevicesChanged;
            }
        }

        private void UnsubscribeFromPlayer(PlayerInputHandler player)
        {
            if (player != null)
            {
                player.OnDevicesChangedEvent -= HandlePlayerDevicesChanged;
                player.OnActiveDeviceChangedEvent -= HandlePlayerDevicesChanged;
            }
        }

        private void HandlePlayerDevicesChanged()
        {
            UpdatePrompt();
        }

        public void UpdatePrompt()
        {
            if (iconDatabase == null)
                return;

            InputAction action = ResolveAction();
            if (action == null)
                return;

            InputDevice targetDevice = GetActiveDeviceForPlayer();
            int bindingIndex = GetBindingIndexForDevice(action, targetDevice);

            if (bindingIndex < 0 || bindingIndex >= action.bindings.Count)
                return;

            action.GetBindingDisplayString(
                bindingIndex,
                out string deviceLayoutName,
                out string controlPath,
                InputBinding.DisplayStringOptions.DontUseShortDisplayNames
            );

#if UNITY_EDITOR
            Debug.Log($"Device Layout: {deviceLayoutName}, Control Path: {controlPath}");
#endif

            Sprite matchedSprite = iconDatabase.GetSprite(deviceLayoutName, controlPath);
            if (matchedSprite != null)
            {
                _targetImage.sprite = matchedSprite;
            }
        }

        private InputAction ResolveAction()
        {
            if (_runtimeAction != null)
                return _runtimeAction;

            if (playerInput != null && !string.IsNullOrEmpty(actionNameOrId))
            {
                InputAction found = playerInput.GetAction(actionNameOrId);
                if (found != null)
                    return found;
            }

            return actionReference != null ? actionReference.action : null;
        }

        private InputDevice GetActiveDeviceForPlayer()
        {
            if (playerInput == null)
                return null;

            // The device this player most recently gave input with (or the newest assigned device)
            return playerInput.ActiveDevice;
        }

        private bool IsDeviceOwnedByPlayer(InputDevice device)
        {
            if (playerInput == null || device == null)
                return false;

            IReadOnlyList<InputDevice> devices = playerInput.AssignedDevices;
            for (int i = 0; i < devices.Count; i++)
            {
                if (devices[i] == device)
                    return true;
            }

            return false;
        }

        private int GetBindingIndexForDevice(InputAction action, InputDevice device)
        {
            if (device == null)
                return 0;

            // 1. The first binding whose device layout is compatible with the device in use
            int fallback = -1;
            for (int i = 0; i < action.bindings.Count; i++)
            {
                var binding = action.bindings[i];
                if (binding.isComposite)
                    continue;

                string layout = InputControlPath.TryGetDeviceLayout(binding.effectivePath);
                if (string.IsNullOrEmpty(layout))
                    continue;

                if (string.Equals(layout, device.layout, System.StringComparison.OrdinalIgnoreCase))
                    return i;

                if (fallback < 0 && UnityEngine.InputSystem.InputSystem.IsFirstLayoutBasedOnSecond(device.layout, layout))
                    fallback = i;
            }
            if (fallback >= 0)
                return fallback;

            // 3. Match against control paths compatible with this device (e.g., <Gamepad>/buttonSouth)
            for (int i = 0; i < action.bindings.Count; i++)
            {
                if (action.bindings[i].isComposite)
                    continue;

                InputControl matchedControl = UnityEngine.InputSystem.InputSystem.FindControl(action.bindings[i].effectivePath);
                if (matchedControl != null && matchedControl.device == device)
                    return i;
            }

            // 4. Match by base device type (Gamepad vs Keyboard/Mouse)
            for (int i = 0; i < action.bindings.Count; i++)
            {
                if (action.bindings[i].isComposite)
                    continue;

                string path = action.bindings[i].effectivePath;
                if (device is Gamepad && path.Contains("<Gamepad>"))
                    return i;
                if ((device is Keyboard || device is Mouse) && (path.Contains("<Keyboard>") || path.Contains("<Mouse>")))
                    return i;
            }

            return 0;
        }
    }

}