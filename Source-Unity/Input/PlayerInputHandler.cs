using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Events;

namespace Swole.Unity
{

    public class PlayerInputHandler : MonoBehaviour
    {

        public static PlayerInputHandler MainPlayer { get; private set; }
        public bool IsMainPlayer => MainPlayer == this;
        public void SetAsMainPlayer()
        {
            MainPlayer = this;
            ClaimConnectedDevices();
        }

        /// <summary>Assigns every currently connected keyboard, mouse, gamepad and joystick that no other player owns. Devices connected before this became the main player never raise an Added event.</summary>
        private void ClaimConnectedDevices()
        {
            bool changed = false;
            foreach (InputDevice device in UnityEngine.InputSystem.InputSystem.devices)
            {
                if (!(device is Keyboard || device is Mouse || device is Gamepad || device is Joystick)) continue;
                if (_assignedDevices.Contains(device) || IsDeviceAssignedToAnyPlayer(device)) continue;

                _assignedDevices.Add(device);
                changed = true;
            }

            if (changed) SyncDevicesToControls();
        }

        // Listen for newly plugged-in or disconnected devices while this is the MainPlayer
        private void OnEnable()
        {
            UnityEngine.InputSystem.InputSystem.onDeviceChange += OnDeviceChange;
            UnityEngine.InputSystem.InputSystem.onActionChange += OnActionChange;
        }

        private void OnDisable()
        {
            UnityEngine.InputSystem.InputSystem.onDeviceChange -= OnDeviceChange;
            UnityEngine.InputSystem.InputSystem.onActionChange -= OnActionChange;
        }

        private InputDevice _activeDevice;
        /// <summary>The assigned device this player most recently gave input with. Falls back to the most recently assigned device.</summary>
        public InputDevice ActiveDevice
        {
            get
            {
                if (_activeDevice != null && (_assignedDevices.Count == 0 || _assignedDevices.Contains(_activeDevice))) return _activeDevice;
                return _assignedDevices.Count > 0 ? _assignedDevices[_assignedDevices.Count - 1] : null;
            }
        }
        public event Action OnActiveDeviceChangedEvent;

        private void OnActionChange(object obj, InputActionChange change)
        {
            if (change != InputActionChange.ActionPerformed) return;
            if (!(obj is InputAction action) || action.activeControl == null) return;

            InputDevice device = action.activeControl.device;
            if (device == null || device == _activeDevice) return;
            // with no explicitly assigned devices the controls are unrestricted, so any device counts
            if (_assignedDevices.Count > 0 && !_assignedDevices.Contains(device)) return;
            if (!IsActionOwnedByThisPlayer(action)) return;

            _activeDevice = device;
            OnActiveDeviceChangedEvent?.Invoke();
        }

        private bool IsActionOwnedByThisPlayer(InputAction action)
        {
            for (int i = 0; i < _activeControls.Count; i++)
            {
                if (_activeControls[i].Contains(action)) return true;
            }
            return false;
        }

        private readonly List<IInputActionCollection2> _activeControls = new List<IInputActionCollection2>();

        public IReadOnlyList<IInputActionCollection2> ActiveControls => _activeControls;
        private readonly List<InputDevice> _assignedDevices = new List<InputDevice>();
        public IReadOnlyList<InputDevice> AssignedDevices => _assignedDevices;

        private void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (!IsMainPlayer)
                return;

            if (change == InputDeviceChange.Added || change == InputDeviceChange.Reconnected)
            {
                if (!IsDeviceAssignedToAnyPlayer(device))
                {
                    AddDevice(device);
                }
            }
            else if (change == InputDeviceChange.Removed || change == InputDeviceChange.Disconnected)
            {
                RemoveDevice(device);
            }
        }

        public void AssignDevices(params InputDevice[] devices)
        {
            _assignedDevices.Clear();

            if (devices != null)
            {
                for (int i = 0; i < devices.Length; i++)
                {
                    InputDevice device = devices[i];
                    if (device != null && !_assignedDevices.Contains(device))
                    {
                        RemoveDeviceFromOtherPlayers(device);
                        _assignedDevices.Add(device);
                    }
                }
            }

            SyncDevicesToControls();
        }

        public void AddDevice(InputDevice device)
        {
            if (device == null || _assignedDevices.Contains(device))
                return;

            RemoveDeviceFromOtherPlayers(device);
            _assignedDevices.Add(device);
            SyncDevicesToControls();
        }

        public static void TransferDevice(InputDevice device, PlayerInputHandler targetPlayer)
        {
            if (device == null || targetPlayer == null)
                return;

            targetPlayer.AddDevice(device);
        }

        public void ClaimDevice(InputDevice device)
        {
            AddDevice(device);
        }

        private void RemoveDeviceFromOtherPlayers(InputDevice device)
        {
            PlayerInputHandler[] players = FindObjectsByType<PlayerInputHandler>(FindObjectsSortMode.None);

            for (int i = 0; i < players.Length; i++)
            {
                if (players[i] != this)
                {
                    players[i].RemoveDevice(device);
                }
            }
        }

        public void RemoveDevice(InputDevice device)
        {
            if (device == null || !_assignedDevices.Remove(device))
                return;

            SyncDevicesToControls();
        }

        public event Action OnDevicesChangedEvent;
        [SerializeField]
        private UnityEvent OnDevicesChanged;

        private void SyncDevicesToControls()
        {
            InputDevice[] deviceArray = _assignedDevices.ToArray();

            for (int i = 0; i < _activeControls.Count; i++)
            {
                _activeControls[i].devices = deviceArray;
            }

            OnDevicesChanged?.Invoke();
            OnDevicesChangedEvent?.Invoke();
            OnActiveDeviceChangedEvent?.Invoke();
        }

        private static bool IsDeviceAssignedToAnyPlayer(InputDevice device)
        {
            PlayerInputHandler[] players = FindObjectsByType<PlayerInputHandler>(FindObjectsSortMode.None);

            for (int i = 0; i < players.Length; i++)
            {
                for (int j = 0; j < players[i]._assignedDevices.Count; j++)
                {
                    if (players[i]._assignedDevices[j] == device)
                        return true;
                }
            }

            return false;
        }

        public void AddControls(params IInputActionCollection2[] controlSets)
        {
            InputDevice[] deviceArray = _assignedDevices.Count > 0 ? _assignedDevices.ToArray() : null;

            for (int i = 0; i < controlSets.Length; i++)
            {
                IInputActionCollection2 controls = controlSets[i];
                if (controls == null || _activeControls.Contains(controls))
                    continue;

                if (deviceArray != null)
                {
                    controls.devices = deviceArray;
                }

                controls.Enable();
                _activeControls.Add(controls);
            }
        }

        public T AddControls<T>() where T : IInputActionCollection2, new()
        {
            T instance = new T();
            AddControls(instance);
            return instance;
        }

        public T GetControls<T>() where T : class, IInputActionCollection2
        {
            for (int i = 0; i < _activeControls.Count; i++)
            {
                if (_activeControls[i] is T typedControls)
                    return typedControls;
            }

            return null;
        }

        public void RemoveControls(IInputActionCollection2 controls)
        {
            if (controls == null || !_activeControls.Remove(controls))
                return;

            controls.Disable();

            if (controls is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }

        public void RemoveControls<T>() where T : class, IInputActionCollection2
        {
            for (int i = _activeControls.Count - 1; i >= 0; i--)
            {
                if (_activeControls[i] is T)
                {
                    RemoveControls(_activeControls[i]);
                }
            }
        }

        public InputAction GetAction(string actionNameOrId)
        {
            for (int i = 0; i < _activeControls.Count; i++)
            {
                InputAction action = _activeControls[i].FindAction(actionNameOrId, throwIfNotFound: false);
                if (action != null)
                    return action;
            }

            return null;
        }

        public void CleanupControls()
        {
            for (int i = _activeControls.Count - 1; i >= 0; i--)
            {
                IInputActionCollection2 controls = _activeControls[i];
                controls.Disable();

                if (controls is IDisposable disposable)
                {
                    disposable.Dispose();
                }
            }

            _activeControls.Clear();
        }

        private void OnDestroy()
        {
            if (MainPlayer == this)
            {
                MainPlayer = null;
            }

            CleanupControls();
        }
    }

}