#if UNITY_IOS && !UNITY_EDITOR
using System;
using System.Linq;
using System.Runtime.InteropServices;
using UnityEngine.InputSystem;
using YARG.Core;
using YARG.Core.Game;
using YARG.Core.Logging;
using YARG.Input.Bindings;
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
                    if (silenced)
                    {
                        continue;
                    }

                    if (key.Key != PolybarKeyMap.WHAMMY_KEY && PolybarKeyMap.GetBit(key.Key) < 0)
                    {
                        continue;
                    }

                    anyPressed |= key.Pressed != 0;
                    double time = Math.Min(currentTime, Math.Max(currentTime - key.Age, lastUpdateTime));
                    InputSystem.QueueStateEvent(_guitar, BuildState(), time);
                }
            } while (count == _events.Length);

            if (!connected)
            {
                Array.Clear(_keys, 0, _keys.Length);
                var removed = _guitar;
                _guitar = null;
                InputSystem.RemoveDevice(removed);
                YargLogger.LogInfo("Bluetooth keyboard disconnected");
                return;
            }

            if (anyPressed)
            {
                ConnectPlayer();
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
        /// Gives the guitar to a player on its first key press, making a profile if needed, so that
        /// it works without a trip through the profile menu.
        /// </summary>
        private static void ConnectPlayer()
        {
            var scene = GlobalVariables.Instance.CurrentScene;
            if (LoadingScreen.IsActive || scene is not (SceneIndex.Menu or SceneIndex.Gameplay) ||
                PlayerContainer.IsControllerTaken(_guitar))
            {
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
                // The profile that used the Polybar last, then any free guitar profile
                var profile = PlayerContainer.GetProfileForDevice(_guitar) ??
                    PlayerContainer.Profiles.FirstOrDefault(p => !p.IsBot &&
                        p.GameMode == GameMode.FiveFretGuitar && !PlayerContainer.IsProfileTaken(p));

                if (profile == null)
                {
                    profile = new YargProfile
                    {
                        Name = "Polybar",
                        NoteSpeed = 5,
                        HighwayLength = 1,
                        GameMode = GameMode.FiveFretGuitar
                    };
                    PlayerContainer.AddProfile(profile);
                }

                player = PlayerContainer.CreatePlayerFromProfile(profile, true);
                if (player == null)
                {
                    YargLogger.LogError("Could not connect a profile for the Polybar");
                    return;
                }
            }

            // Does nothing if connecting the profile already picked the guitar up
            player.DeviceInfo.AddController(_guitar);

            // iOS can end the app without warning, so don't leave this for when it closes
            PlayerContainer.SaveProfiles();
            ToastManager.ToastSuccess($"Polybar connected to {player.Profile.Name}");
        }
    }
}
#endif
