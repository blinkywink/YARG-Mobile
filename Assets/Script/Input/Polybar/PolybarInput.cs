#if UNITY_IOS && !UNITY_EDITOR
using System;
using System.Linq;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using YARG.Core;
using YARG.Core.Game;
using YARG.Core.Logging;
using YARG.Input.Bindings;
using YARG.Menu;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Player;

namespace YARG.Input.Polybar
{
    /// <summary>
    /// Turns a Bluetooth keyboard (the Polybar Mini in Santroller's keyboard mode) into a
    /// <see cref="PolybarGuitar"/>. The guitar exists only while a keyboard is connected.
    /// </summary>
    public static class PolybarInput
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct KeyEvent
        {
            public double Age;
            public int Key;
            public int Pressed;
        }

        [DllImport("__Internal")]
        private static extern int YargKeyboard_IsConnected();

        [DllImport("__Internal")]
        private static extern int YargKeyboard_Read([Out] KeyEvent[] events, int capacity);

        private static readonly KeyEvent[] _events = new KeyEvent[64];
        private static readonly bool[] _keys = new bool[256];

        private static PolybarGuitar _guitar;
        private static bool _silenced;

        private const string KEYBOARD_PROFILE = "Keyboard";
        private const string POLYBAR_PROFILE = "Polybar";
        private const string PROFILES_ADDED_KEY = "YargIos.GuitarProfilesAdded";
        private static bool _profilesAdded;

        /// <summary>
        /// Whether YARG's own menu shortcut for a key has to be skipped: every key reaches YARG both
        /// from the guitar and from Unity's keyboard, and would otherwise count twice in the menus.
        /// </summary>
        public static bool HandlesMenuKey(Key key)
        {
            if (InputControlBindingHelper.RecordingDevice != null)
            {
                return true;
            }

            // Escape and Tab are not part of the guitar, so they keep working as shortcuts
            return key is not (Key.Escape or Key.Tab) &&
                _guitar != null && !IsKeyboardInUse() && PlayerContainer.IsControllerTaken(_guitar);
        }

        /// <summary>
        /// Whether the keys belong to Unity's keyboard device rather than the guitar: a player uses
        /// the keyboard with their own bindings, or one of its keys is being bound right now.
        /// </summary>
        private static bool IsKeyboardInUse()
        {
            if (InputControlBindingHelper.RecordingDevice is Keyboard)
            {
                return true;
            }

            // Runs every frame, so no LINQ
            foreach (var device in InputSystem.devices)
            {
                if (device is Keyboard && PlayerContainer.IsControllerTaken(device))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Whether an event is Unity's own report of the hardware keyboard, to be dropped: it is late
        /// to let go of keys. <see cref="QueueKeyboardState"/> sends the real presses and releases.
        /// </summary>
        public static unsafe bool ReplacesEvent(InputEventPtr eventPtr, InputDevice device)
        {
            if (device is not Keyboard || _guitar == null)
            {
                return false;
            }

            // Typed text comes as another kind of event, and still has to get through
            if (eventPtr.IsA<StateEvent>())
            {
                return (*(byte*) StateEvent.From(eventPtr)->state & 1) == 0;
            }

            return eventPtr.IsA<DeltaStateEvent>();
        }

        /// <summary>Puts the keys that are down right now on Unity's keyboard, for its bindings.</summary>
        private static void QueueKeyboardState(double time)
        {
            var state = new KeyboardState();
            // No key uses this first bit, so it marks the event as ours
            state.Set(Key.None, true);
            for (int usage = 0; usage < _keys.Length; usage++)
            {
                if (_keys[usage] && PolybarKeyMap.ToUnityKey(usage) is var key and not Key.None)
                {
                    state.Set(key, true);
                }
            }

            foreach (var device in InputSystem.devices)
            {
                if (device is Keyboard)
                {
                    InputSystem.QueueStateEvent(device, state, time);
                }
            }
        }

        /// <summary>
        /// Gives the guitar to a guitar profile that was just connected without any controller, taking
        /// it from whoever has the keyboard, so nobody has to know which controller to pick.
        /// </summary>
        /// <returns>False when there is no keyboard, or it is not a five-fret guitar profile.</returns>
        public static bool TakeOver(YargPlayer player)
        {
            if (_guitar == null || player.Profile.IsBot || player.Profile.GameMode != GameMode.FiveFretGuitar)
            {
                return false;
            }

            foreach (var other in PlayerContainer.Players.ToArray())
            {
                if (other != player && other.DeviceInfo.Controllers.Any(c => c is Keyboard || c == _guitar))
                {
                    PlayerContainer.DisposePlayer(other);
                }
            }

            player.DeviceInfo.AddController(_guitar);
            PlayerContainer.SaveProfiles();
            return true;
        }

        public static void Initialize()
        {
            InputSystem.RegisterLayout<PolybarGuitar>();
        }

        /// <summary>Call before each input update, so the events are part of that update.</summary>
        /// <param name="currentTime">The input system's current time.</param>
        /// <param name="lastUpdateTime">When the last update was. The game has already been run up
        /// to then, so no input can be placed before it.</param>
        public static void Update(double currentTime, double lastUpdateTime)
        {
            AddProfilesOnce();

            bool connected = YargKeyboard_IsConnected() != 0;
            if (connected && _guitar == null)
            {
                _guitar = InputSystem.AddDevice<PolybarGuitar>("Polybar Guitar");
                YargLogger.LogInfo("Bluetooth keyboard connected, using it as a guitar");
            }

            if (_guitar == null)
            {
                return;
            }

            // Let go of everything once when the keyboard takes over, then send nothing
            bool silenced = IsKeyboardInUse();
            if (silenced && !_silenced)
            {
                InputSystem.QueueStateEvent(_guitar, new PolybarGuitarState(), currentTime);
            }
            _silenced = silenced;

            bool anyPressed = false;
            bool? polybar = null;
            int count;
            do
            {
                count = YargKeyboard_Read(_events, _events.Length);
                for (int i = 0; i < count; i++)
                {
                    var key = _events[i];
                    if (key.Key < 0 || key.Key >= _keys.Length)
                    {
                        continue;
                    }

                    _keys[key.Key] = key.Pressed != 0;
                    double time = Math.Min(currentTime, Math.Max(currentTime - key.Age, lastUpdateTime));
                    QueueKeyboardState(time);
                    if (silenced)
                    {
                        continue;
                    }

                    if (key.Key != PolybarKeyMap.WHAMMY_KEY && PolybarKeyMap.GetBit(key.Key) < 0)
                    {
                        continue;
                    }

                    if (key.Pressed != 0)
                    {
                        anyPressed = true;
                        polybar = PolybarKeyMap.IsPolybarFret(key.Key) ?? polybar;
                    }
                    InputSystem.QueueStateEvent(_guitar, BuildState(), time);
                }
            } while (count == _events.Length);

            if (!connected)
            {
                Array.Clear(_keys, 0, _keys.Length);
                QueueKeyboardState(currentTime);
                var removed = _guitar;
                _guitar = null;
                InputSystem.RemoveDevice(removed);
                YargLogger.LogInfo("Bluetooth keyboard disconnected");
                return;
            }

            // Typing in a text box is not playing
            if (anyPressed && !Navigator.IsTextInputFocused())
            {
                ConnectPlayer(polybar);
            }
        }

        private static PolybarGuitarState BuildState()
        {
            var state = new PolybarGuitarState();
            for (int key = 0; key < _keys.Length; key++)
            {
                if (!_keys[key])
                {
                    continue;
                }

                int bit = PolybarKeyMap.GetBit(key);
                if (bit >= 0)
                {
                    state.Buttons |= 1u << bit;
                }
            }

            state.Whammy = _keys[PolybarKeyMap.WHAMMY_KEY] ? byte.MaxValue : byte.MinValue;
            return state;
        }

        /// <summary>
        /// Adds the "Keyboard" and "Polybar" profiles the first time the menu is reached. Done once
        /// per install, so deleting one of them sticks (it comes back only when its keys are played
        /// with no other profile to use).
        /// </summary>
        private static void AddProfilesOnce()
        {
            if (_profilesAdded || GlobalVariables.Instance == null || LoadingScreen.IsActive ||
                GlobalVariables.Instance.CurrentScene != SceneIndex.Menu)
            {
                return;
            }

            _profilesAdded = true;
            if (PlayerPrefs.GetInt(PROFILES_ADDED_KEY, 0) != 0)
            {
                return;
            }

            GetOrAddProfile(KEYBOARD_PROFILE);
            GetOrAddProfile(POLYBAR_PROFILE);
            PlayerContainer.SaveProfiles();
            PlayerPrefs.SetInt(PROFILES_ADDED_KEY, 1);
            PlayerPrefs.Save();
        }

        private static bool IsOwnProfile(YargProfile profile)
        {
            return !profile.IsBot && profile.GameMode == GameMode.FiveFretGuitar &&
                profile.Name is KEYBOARD_PROFILE or POLYBAR_PROFILE;
        }

        private static YargProfile FindProfile(string name)
        {
            return PlayerContainer.Profiles.FirstOrDefault(p => IsOwnProfile(p) && p.Name == name);
        }

        private static YargProfile GetOrAddProfile(string name)
        {
            var profile = FindProfile(name);
            if (profile != null)
            {
                return profile;
            }

            profile = new YargProfile
            {
                Name = name,
                NoteSpeed = 5,
                HighwayLength = 1,
                GameMode = GameMode.FiveFretGuitar
            };

            // Start from what was already set up on the other one
            var other = FindProfile(name == KEYBOARD_PROFILE ? POLYBAR_PROFILE : KEYBOARD_PROFILE);
            if (other != null)
            {
                profile.NoteSpeed = other.NoteSpeed;
                profile.HighwayLength = other.HighwayLength;
                profile.CameraPreset = other.CameraPreset;
                profile.HighwayPreset = other.HighwayPreset;
                profile.ColorProfile = other.ColorProfile;
                profile.ThemePreset = other.ThemePreset;
                profile.EnginePreset = other.EnginePreset;
            }

            PlayerContainer.AddProfile(profile);
            return profile;
        }

        /// <summary>
        /// Switches between the "Keyboard" and "Polybar" profiles when the other one's keys are
        /// played. Only on the main menu, where nothing is using the current profile yet, and never
        /// away from a profile the player made.
        /// </summary>
        private static void SwitchProfile(bool polybar)
        {
            if (GlobalVariables.Instance.CurrentScene != SceneIndex.Menu || LoadingScreen.IsActive ||
                MenuManager.Instance == null || MenuManager.Instance.CurrentMenu != MenuManager.Menu.MainMenu)
            {
                return;
            }

            string name = polybar ? POLYBAR_PROFILE : KEYBOARD_PROFILE;
            var player = PlayerContainer.GetControllerUser(_guitar);
            if (player == null || !IsOwnProfile(player.Profile) || player.Profile.Name == name)
            {
                return;
            }

            var profile = FindProfile(name);
            if (profile == null || !PlayerContainer.SwapPlayerToProfile(player, profile))
            {
                return;
            }

            player.RefreshPresets();
            player.DeviceInfo.AddController(_guitar);
            PlayerContainer.SaveProfiles();
            ToastManager.ToastSuccess($"Playing as {name}");
        }

        /// <summary>
        /// Gives the guitar to a player on its first key press, making a profile if needed, so that
        /// it works without a trip through the profile menu.
        /// </summary>
        /// <param name="polybar">Whether the Polybar's keys were played, null if it can't be told.</param>
        private static void ConnectPlayer(bool? polybar)
        {
            var scene = GlobalVariables.Instance.CurrentScene;
            if (LoadingScreen.IsActive || scene is not (SceneIndex.Menu or SceneIndex.Gameplay))
            {
                return;
            }

            if (PlayerContainer.IsControllerTaken(_guitar))
            {
                if (polybar is { } keys)
                {
                    SwitchProfile(keys);
                }
                return;
            }

            // Somebody already playing guitar on the touch screen, or with nothing connected
            var player = PlayerContainer.Players.FirstOrDefault(p => !p.Profile.IsBot &&
                p.Profile.GameMode == GameMode.FiveFretGuitar &&
                p.DeviceInfo.Controllers.All(c => c is Gamepad && !c.native));

            // A song can hand its touch player a guitar, but not take in a new player
            if (player == null && scene == SceneIndex.Gameplay)
            {
                return;
            }

            if (player == null)
            {
                // The profile that used the guitar last, unless that is the one for the other keys
                var profile = PlayerContainer.GetProfileForDevice(_guitar);
                if (profile == null || (polybar != null && IsOwnProfile(profile)))
                {
                    profile = GetOrAddProfile(polybar == true ? POLYBAR_PROFILE : KEYBOARD_PROFILE);
                }

                player = PlayerContainer.CreatePlayerFromProfile(profile, true);
                if (player == null)
                {
                    YargLogger.LogError("Could not connect a profile for the keyboard");
                    return;
                }
            }

            // Does nothing if connecting the profile already picked the guitar up
            player.DeviceInfo.AddController(_guitar);

            // iOS can end the app without warning, so don't leave this for when it closes
            PlayerContainer.SaveProfiles();
            ToastManager.ToastSuccess($"Playing as {player.Profile.Name}");
        }
    }
}
#endif
