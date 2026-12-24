using UnityEngine.InputSystem;

namespace YARG.Input.Polybar
{
    /// <summary>
    /// Which keyboard keys play which part of the guitar. Keys are USB HID keyboard usages.
    /// Several common layouts are accepted at once, so the Polybar's Santroller keyboard profile
    /// can use whichever is easiest: 1-5, numpad 1-5, F1-F5, Clone Hero's A S J K L,
    /// or D F J K L.
    /// Escape is left out because YARG handles it itself: pause in a song, back in the menus.
    /// </summary>
    public static class PolybarKeyMap
    {
        // Bits of PolybarGuitarState.Buttons. The d-pad has to come first, in this order.
        public const int STRUM_UP = 0;
        public const int STRUM_DOWN = 1;
        public const int LEFT = 2;
        public const int RIGHT = 3;
        public const int GREEN = 4;
        public const int RED = 5;
        public const int YELLOW = 6;
        public const int BLUE = 7;
        public const int ORANGE = 8;
        public const int START = 9;
        public const int SELECT = 10; // Star power

        public const int WHAMMY_KEY = 0x33; // Semicolon, YARG's own keyboard default

        /// <summary>
        /// Whether a fret key is one the Polybar sends (numbers and F1-F5) rather than one somebody
        /// plays on a normal keyboard (letters). Null for keys that are not frets.
        /// </summary>
        public static bool? IsPolybarFret(int key)
        {
            if (GetBit(key) is < GREEN or > ORANGE)
            {
                return null;
            }

            return key is >= 0x1E and <= 0x22 or >= 0x59 and <= 0x5D or >= 0x3A and <= 0x3E;
        }

        // Unity's names for the USB usages from 0x04 up to 0x63, in order
        private static readonly Key[] _unityKeys =
        {
            Key.A, Key.B, Key.C, Key.D, Key.E, Key.F, Key.G, Key.H, Key.I, Key.J, Key.K, Key.L, Key.M,
            Key.N, Key.O, Key.P, Key.Q, Key.R, Key.S, Key.T, Key.U, Key.V, Key.W, Key.X, Key.Y, Key.Z,
            Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5,
            Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9, Key.Digit0,
            Key.Enter, Key.Escape, Key.Backspace, Key.Tab, Key.Space, Key.Minus, Key.Equals,
            Key.LeftBracket, Key.RightBracket, Key.Backslash, Key.OEM1, Key.Semicolon, Key.Quote,
            Key.Backquote, Key.Comma, Key.Period, Key.Slash, Key.CapsLock,
            Key.F1, Key.F2, Key.F3, Key.F4, Key.F5, Key.F6, Key.F7, Key.F8, Key.F9, Key.F10, Key.F11, Key.F12,
            Key.PrintScreen, Key.ScrollLock, Key.Pause, Key.Insert, Key.Home, Key.PageUp,
            Key.Delete, Key.End, Key.PageDown, Key.RightArrow, Key.LeftArrow, Key.DownArrow, Key.UpArrow,
            Key.NumLock, Key.NumpadDivide, Key.NumpadMultiply, Key.NumpadMinus, Key.NumpadPlus, Key.NumpadEnter,
            Key.Numpad1, Key.Numpad2, Key.Numpad3, Key.Numpad4, Key.Numpad5,
            Key.Numpad6, Key.Numpad7, Key.Numpad8, Key.Numpad9, Key.Numpad0, Key.NumpadPeriod,
        };

        // From 0xE0 up to 0xE7
        private static readonly Key[] _unityModifiers =
        {
            Key.LeftCtrl, Key.LeftShift, Key.LeftAlt, Key.LeftMeta,
            Key.RightCtrl, Key.RightShift, Key.RightAlt, Key.RightMeta,
        };

        /// <summary>Unity's name for a key, or <see cref="Key.None"/> if it has none.</summary>
        public static Key ToUnityKey(int key)
        {
            if (key >= 0x04 && key - 0x04 < _unityKeys.Length)
            {
                return _unityKeys[key - 0x04];
            }

            return key is >= 0xE0 and <= 0xE7 ? _unityModifiers[key - 0xE0] : Key.None;
        }

        /// <summary>The bit a key sets, or -1 if the key does nothing.</summary>
        public static int GetBit(int key)
        {
            switch (key)
            {
                case 0x1E: case 0x59: case 0x3A: case 0x04: case 0x07: return GREEN; // 1, numpad 1, F1, A, D
                case 0x1F: case 0x5A: case 0x3B: case 0x16: case 0x09: return RED;   // 2, numpad 2, F2, S, F
                case 0x20: case 0x5B: case 0x3C: case 0x0D: return YELLOW; // 3, numpad 3, F3, J
                case 0x21: case 0x5C: case 0x3D: case 0x0E: return BLUE;   // 4, numpad 4, F4, K
                case 0x22: case 0x5D: case 0x3E: case 0x0F: return ORANGE; // 5, numpad 5, F5, L

                case 0x52: return STRUM_UP;   // Up arrow
                case 0x51: return STRUM_DOWN; // Down arrow
                case 0x50: return LEFT;
                case 0x4F: return RIGHT;

                case 0x28: case 0x58: return START;                        // Enter, numpad Enter
                case 0x2A: case 0x2C: case 0x0B: return SELECT;            // Backspace, Space, H

                default: return -1;
            }
        }
    }
}
