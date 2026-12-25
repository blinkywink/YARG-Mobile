using System.Runtime.InteropServices;
using PlasticBand.Devices;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.Utilities;
using UnityEngine.Scripting;

namespace YARG.Input.Polybar
{
    [Preserve]
    [StructLayout(LayoutKind.Explicit, Size = 8)]
    public struct PolybarGuitarState : IInputStateTypeInfo
    {
        public FourCC format => new('P', 'L', 'B', 'R');

        [Preserve]
        [InputControl(name = "dpad", layout = "Dpad", format = "BIT", bit = 0, sizeInBits = 4)]
        [InputControl(name = "greenFret", layout = "Button", bit = PolybarKeyMap.GREEN)]
        [InputControl(name = "redFret", layout = "Button", bit = PolybarKeyMap.RED)]
        [InputControl(name = "yellowFret", layout = "Button", bit = PolybarKeyMap.YELLOW)]
        [InputControl(name = "blueFret", layout = "Button", bit = PolybarKeyMap.BLUE)]
        [InputControl(name = "orangeFret", layout = "Button", bit = PolybarKeyMap.ORANGE)]
        [InputControl(name = "startButton", layout = "Button", bit = PolybarKeyMap.START)]
        [InputControl(name = "selectButton", layout = "Button", bit = PolybarKeyMap.SELECT)]
        [FieldOffset(0)]
        public uint Buttons;

        [Preserve]
        [InputControl(name = "whammy", layout = "Axis")]
        [FieldOffset(4)]
        public byte Whammy;

        // Always 0: in keyboard mode the Polybar's tilt arrives as the star power key.
        [Preserve]
        [InputControl(name = "tilt", layout = "Axis", noisy = true)]
        [FieldOffset(5)]
        public byte Tilt;
    }

    /// <summary>
    /// The Polybar Mini in keyboard mode, shown to YARG as an ordinary five-fret guitar so that the
    /// default guitar bindings, menus and rules all apply. <see cref="PolybarInput"/> feeds it.
    /// </summary>
    [Preserve]
    [InputControlLayout(stateType = typeof(PolybarGuitarState), displayName = "Keyboard or Polybar (ready to play)")]
    public class PolybarGuitar : FiveFretGuitar
    {
    }
}
