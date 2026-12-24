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
